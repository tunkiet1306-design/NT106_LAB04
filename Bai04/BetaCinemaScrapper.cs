#nullable enable
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HtmlAgilityPack;

namespace LAB04.Bai04
{
    public class BetaCinemaScraper
    {
        public const string TargetUrl = "https://betacinemas.vn/phim.htm";
        private const string BaseHost = "https://betacinemas.vn/";

        private static readonly HttpClient _http = CreateHttpClient();

        private static readonly JsonSerializerOptions _jsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private static readonly decimal[] StandardPrices = { 45000m, 70000m, 90000m, 100000m, 65000m };
        private static readonly int[][] RoomPresets =
        {
            new[] { 1, 2, 3 },
            new[] { 2, 3 },
            new[] { 1, 3 },
            new[] { 1, 2 }
        };

        public string JsonFilePath { get; }

        public BetaCinemaScraper()
        {
            JsonFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "movies.json");
        }

        private static HttpClient CreateHttpClient()
        {
            var handler = new SocketsHttpHandler
            {
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                AutomaticDecompression = DecompressionMethods.All,
                AllowAutoRedirect = true
            };

            var client = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(15)
            };

            client.DefaultRequestHeaders.TryAddWithoutValidation(
                "User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36");
            client.DefaultRequestHeaders.TryAddWithoutValidation(
                "Accept",
                "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
            client.DefaultRequestHeaders.TryAddWithoutValidation(
                "Accept-Language",
                "vi-VN,vi;q=0.9,en-US;q=0.8,en;q=0.7");

            return client;
        }

        public async Task<ScrapeResult> ScrapeMoviesAsync(
            IProgress<CrawlProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            var result = new ScrapeResult { JsonFilePath = JsonFilePath };
            List<Movie> movies = new List<Movie>();

            try
            {
                progress?.Report(new CrawlProgress(8, $"Đang kết nối tới {TargetUrl}..."));

                using HttpResponseMessage response = await _http.GetAsync(TargetUrl, cancellationToken);
                response.EnsureSuccessStatusCode();

                progress?.Report(new CrawlProgress(20, "Đang tải mã nguồn HTML từ Beta Cinemas..."));
                string html = await response.Content.ReadAsStringAsync(cancellationToken);

                progress?.Report(new CrawlProgress(30, "Đang phân tích cấu trúc DOM bằng HtmlAgilityPack..."));
                movies = await Task.Run(() => ParseMoviesFromHtml(html), cancellationToken);

                if (movies.Count == 0)
                {
                    throw new InvalidOperationException("Không tìm thấy dữ liệu phim trong trang HTML trả về.");
                }

                result.Message = $"Đã trích xuất thành công {movies.Count} bộ phim trực tiếp từ Beta Cinemas.";
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                result.UsedFallback = true;
                progress?.Report(new CrawlProgress(35, "Không thể lấy dữ liệu trực tuyến, đang kích hoạt chế độ dự phòng..."));

                List<Movie>? cached = LoadFromJson();
                if (cached != null && cached.Count > 0)
                {
                    movies = cached;
                    PatchMissingFallbackPosters(movies);
                    result.Message = $"Web không khả dụng ({ex.Message}). Đã nạp {movies.Count} phim từ movies.json.";
                }
                else
                {
                    movies = GetFallbackSampleMovies();
                    result.Message = $"Không thể kết nối betacinemas.vn ({ex.Message}). Đã nạp dữ liệu dự phòng và lưu movies.json.";
                }
            }

            progress?.Report(new CrawlProgress(42, "Đang lưu danh sách phim tóm tắt vào file movies.json..."));
            await SaveToJsonAsync(movies, cancellationToken);

            int total = movies.Count;
            for (int i = 0; i < total; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                Movie movie = movies[i];
                int percent = 45 + (int)Math.Round(((i + 1) / (double)total) * 53);
                progress?.Report(new CrawlProgress(percent, $"Đang tải poster ({i + 1}/{total}): {movie.Title}"));

                Image poster = await DownloadPosterSafeAsync(movie.PosterUrl, movie.Title, cancellationToken);
                result.Posters[movie.Id] = poster;
            }

            result.Movies = movies;
            progress?.Report(new CrawlProgress(100, $"Hoàn tất! Đã nạp {movies.Count} bộ phim và lưu vào movies.json."));
            return result;
        }

        private static void PatchMissingFallbackPosters(List<Movie> cachedMovies)
        {
            var sampleMap = GetFallbackSampleMovies()
                .ToDictionary(m => m.Title, m => m.PosterUrl, StringComparer.OrdinalIgnoreCase);

            foreach (var movie in cachedMovies)
            {
                if (string.IsNullOrWhiteSpace(movie.PosterUrl) &&
                    sampleMap.TryGetValue(movie.Title, out string? fallbackPoster))
                {
                    movie.PosterUrl = fallbackPoster;
                }
            }
        }

        private List<Movie> ParseMoviesFromHtml(string html)
        {
            var doc = new HtmlAgilityPack.HtmlDocument();
            doc.LoadHtml(html);

            var movies = new List<Movie>();
            var seenUrls = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            HtmlNode? scopeNode = doc.DocumentNode.SelectSingleNode("//div[@id='tab-1']") ?? doc.DocumentNode;
            var linkNodes = scopeNode.SelectNodes(".//a[contains(@href, 'chi-tiet-phim')]");

            if ((linkNodes == null || linkNodes.Count == 0) && scopeNode != doc.DocumentNode)
            {
                linkNodes = doc.DocumentNode.SelectNodes("//a[contains(@href, 'chi-tiet-phim')]");
            }

            if (linkNodes == null) return movies;

            int index = 0;
            foreach (HtmlNode link in linkNodes)
            {
                string rawHref = WebUtility.HtmlDecode(link.GetAttributeValue("href", string.Empty)).Trim();
                if (string.IsNullOrWhiteSpace(rawHref)) continue;

                string detailUrl = ResolveUrl(BaseHost, rawHref);
                if (!seenUrls.Add(detailUrl)) continue;

                HtmlNode cardNode = FindMovieCardContainer(link);

                string title = ExtractTitle(cardNode, link);
                if (string.IsNullOrWhiteSpace(title)) continue;

                string posterUrl = ExtractPosterUrl(cardNode);
                (string genre, string duration) = ExtractMetaInfo(cardNode);

                index++;
                movies.Add(new Movie
                {
                    Id = index,
                    Title = title,
                    DetailUrl = detailUrl,
                    PosterUrl = posterUrl,
                    Genre = genre,
                    Duration = duration,
                    StandardPrice = StandardPrices[(index - 1) % StandardPrices.Length],
                    Rooms = new List<int>(RoomPresets[(index - 1) % RoomPresets.Length])
                });
            }

            return movies;
        }

        private static HtmlNode FindMovieCardContainer(HtmlNode linkNode)
        {
            HtmlNode? current = linkNode.ParentNode;
            HtmlNode? bestContainer = linkNode.ParentNode ?? linkNode;
            int depth = 0;

            while (current != null && depth < 8)
            {
                var distinctLinks = current.SelectNodes(".//a[contains(@href, 'chi-tiet-phim')]")
                    ?.Select(n => n.GetAttributeValue("href", ""))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Count() ?? 0;

                if (distinctLinks > 1) break;

                if (distinctLinks == 1)
                {
                    bestContainer = current;
                    // Chỉ dừng khi đã tìm thấy container có chứa poster THẬT (không phải icon vé)
                    if (!string.IsNullOrWhiteSpace(ExtractPosterUrl(current)))
                    {
                        return current;
                    }
                }

                current = current.ParentNode;
                depth++;
            }

            return bestContainer;
        }

        private static string ExtractTitle(HtmlNode cardNode, HtmlNode fallbackLink)
        {
            HtmlNode? headingLink = cardNode.SelectSingleNode(".//h3//a") ?? cardNode.SelectSingleNode(".//h3");
            string rawTitle = headingLink?.InnerText ?? fallbackLink.InnerText;

            if (string.IsNullOrWhiteSpace(rawTitle))
                rawTitle = fallbackLink.GetAttributeValue("title", string.Empty);

            if (string.IsNullOrWhiteSpace(rawTitle))
            {
                HtmlNode? img = cardNode.SelectSingleNode(".//img");
                rawTitle = img?.GetAttributeValue("alt", string.Empty) ?? string.Empty;
            }

            return NormalizeWhitespace(WebUtility.HtmlDecode(rawTitle));
        }

        private static bool IsInvalidPosterUrl(string src)
        {
            if (string.IsNullOrWhiteSpace(src)) return true;
            string lower = src.ToLowerInvariant();
            return lower.StartsWith("data:") ||
                   lower.Contains("icon-ticket") ||
                   lower.Contains("ticket-icon") ||
                   lower.Contains("/icons/") ||
                   lower.Contains("label") ||
                   lower.Contains("sticker") ||
                   lower.Contains("logo");
        }

        private static string ExtractPosterUrl(HtmlNode cardNode)
        {
            string fallbackCandidate = string.Empty;
            var images = cardNode.SelectNodes(".//img");
            if (images != null)
            {
                foreach (HtmlNode img in images)
                {
                    string src = img.GetAttributeValue("data-src", string.Empty);
                    if (string.IsNullOrWhiteSpace(src))
                        src = img.GetAttributeValue("data-original", string.Empty);
                    if (string.IsNullOrWhiteSpace(src))
                        src = img.GetAttributeValue("src", string.Empty);

                    if (IsInvalidPosterUrl(src)) continue;

                    string resolved = ResolveUrl(BaseHost, WebUtility.HtmlDecode(src).Trim());

                    // Ưu tiên ảnh poster thật nằm trong thư mục media/film của Beta Cinemas
                    if (resolved.Contains("media/film", StringComparison.OrdinalIgnoreCase) ||
                        resolved.Contains("files/media", StringComparison.OrdinalIgnoreCase))
                    {
                        return resolved;
                    }

                    if (string.IsNullOrEmpty(fallbackCandidate))
                    {
                        fallbackCandidate = resolved;
                    }
                }
            }

            if (!string.IsNullOrEmpty(fallbackCandidate))
                return fallbackCandidate;

            // Dự phòng: trường hợp web đặt poster qua CSS background-image
            var styledNode = cardNode.SelectSingleNode(".//*[@style[contains(., 'background-image')]]");
            if (styledNode != null)
            {
                string style = styledNode.GetAttributeValue("style", string.Empty);
                var match = Regex.Match(style, @"url\(['""]?(.*?)['""]?\)");
                if (match.Success && !IsInvalidPosterUrl(match.Groups[1].Value))
                {
                    return ResolveUrl(BaseHost, WebUtility.HtmlDecode(match.Groups[1].Value).Trim());
                }
            }

            return string.Empty;
        }

        private static (string Genre, string Duration) ExtractMetaInfo(HtmlNode cardNode)
        {
            string genre = "Đang cập nhật";
            string duration = "Đang cập nhật";

            var listItems = cardNode.SelectNodes(".//li");
            if (listItems == null) return (genre, duration);

            foreach (HtmlNode li in listItems)
            {
                string text = NormalizeWhitespace(WebUtility.HtmlDecode(li.InnerText));
                if (text.StartsWith("Thể loại:", StringComparison.OrdinalIgnoreCase))
                {
                    string val = text.Substring("Thể loại:".Length).Trim();
                    if (!string.IsNullOrWhiteSpace(val)) genre = val;
                }
                else if (text.StartsWith("Thời lượng:", StringComparison.OrdinalIgnoreCase))
                {
                    string val = text.Substring("Thời lượng:".Length).Trim();
                    if (!string.IsNullOrWhiteSpace(val)) duration = val;
                }
            }

            return (genre, duration);
        }

        private async Task<Image> DownloadPosterSafeAsync(string posterUrl, string movieTitle, CancellationToken token)
        {
            if (!string.IsNullOrWhiteSpace(posterUrl))
            {
                try
                {
                    string safeUrl = posterUrl.Trim().Replace(" ", "%20");

                    if (safeUrl.StartsWith("//"))
                        safeUrl = "https:" + safeUrl;
                    else if (safeUrl.StartsWith("/"))
                        safeUrl = BaseHost.TrimEnd('/') + safeUrl;

                    using var req = new HttpRequestMessage(HttpMethod.Get, safeUrl);
                    req.Headers.TryAddWithoutValidation("Accept", "image/jpeg, image/png, image/*;q=0.8");
                    req.Headers.Referrer = new Uri(BaseHost);

                    if (safeUrl.Contains("wikimedia.org", StringComparison.OrdinalIgnoreCase))
                    {
                        req.Headers.TryAddWithoutValidation("User-Agent", "LAB04BetaCinemaApp/1.0 (https://betacinemas.vn; educational-project)");
                    }
                    else
                    {
                        req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
                    }

                    using HttpResponseMessage resp = await _http.SendAsync(req, token);
                    if (resp.IsSuccessStatusCode)
                    {
                        byte[] bytes = await resp.Content.ReadAsByteArrayAsync(token);
                        if (bytes.Length > 0)
                        {
                            using var ms = new MemoryStream(bytes);
                            using var temp = Image.FromStream(ms);
                            return new Bitmap(temp);
                        }
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"[Poster Fallback] {movieTitle} ({posterUrl}): {ex.Message}");
                }
            }

            return CreateFallbackPoster(movieTitle);
        }

        public static Bitmap CreateFallbackPoster(string movieTitle)
        {
            var bmp = new Bitmap(180, 250);
            using Graphics g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            using var bgBrush = new LinearGradientBrush(
                new Rectangle(0, 0, bmp.Width, bmp.Height),
                Color.FromArgb(30, 41, 59),
                Color.FromArgb(15, 23, 42),
                LinearGradientMode.ForwardDiagonal);
            g.FillRectangle(bgBrush, 0, 0, bmp.Width, bmp.Height);

            using var accentBrush = new SolidBrush(Color.FromArgb(234, 88, 12));
            g.FillRectangle(accentBrush, 0, 0, bmp.Width, 8);

            using var badgeFont = new Font("Segoe UI", 8.5F, FontStyle.Bold);
            using var titleFont = new Font("Segoe UI", 10.5F, FontStyle.Bold);
            using var whiteBrush = new SolidBrush(Color.White);
            using var mutedBrush = new SolidBrush(Color.FromArgb(251, 146, 60));

            var centerFmt = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center
            };

            g.DrawString("BETA CINEMAS", badgeFont, mutedBrush, new RectangleF(10, 28, 160, 24), centerFmt);
            g.DrawString(movieTitle, titleFont, whiteBrush, new RectangleF(12, 65, 156, 150), centerFmt);

            return bmp;
        }

        public async Task SaveToJsonAsync(List<Movie> movies, CancellationToken token = default)
        {
            string json = JsonSerializer.Serialize(movies, _jsonOptions);
            await File.WriteAllTextAsync(JsonFilePath, json, Encoding.UTF8, token);
        }

        public List<Movie>? LoadFromJson()
        {
            if (!File.Exists(JsonFilePath)) return null;

            try
            {
                string json = File.ReadAllText(JsonFilePath, Encoding.UTF8);
                return JsonSerializer.Deserialize<List<Movie>>(json, _jsonOptions);
            }
            catch
            {
                return null;
            }
        }

        private static string ResolveUrl(string baseUrl, string relativeOrAbsolute)
        {
            if (Uri.TryCreate(relativeOrAbsolute, UriKind.Absolute, out Uri? absUri))
                return absUri.AbsoluteUri;

            if (Uri.TryCreate(new Uri(baseUrl), relativeOrAbsolute, out Uri? resolved))
                return resolved.AbsoluteUri;

            return relativeOrAbsolute;
        }

        private static string NormalizeWhitespace(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return string.Empty;
            return string.Join(" ", input.Split(new[] { ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries));
        }

        private static List<Movie> GetFallbackSampleMovies()
        {
            return new List<Movie>
            {
                new Movie
                {
                    Id = 1,
                    Title = "Lật Mặt 7: Một Điều Ước",
                    DetailUrl = "https://betacinemas.vn/phim.htm",
                    PosterUrl = "https://upload.wikimedia.org/wikipedia/vi/d/d4/%C3%81p_ph%C3%ADch_ch%C3%ADnh_th%E1%BB%A9c_L%E1%BA%ADt_m%E1%BA%B7t_7.jpg",
                    Genre = "Tâm lý, Gia đình",
                    Duration = "138 phút",
                    StandardPrice = 70000m,
                    Rooms = new List<int> { 1, 2, 3 }
                },
                new Movie
                {
                    Id = 2,
                    Title = "Đào, Phở và Piano",
                    DetailUrl = "https://betacinemas.vn/phim.htm",
                    PosterUrl = "https://upload.wikimedia.org/wikipedia/vi/2/29/%C3%81p_ph%C3%ADch_%C4%90%C3%A0o%2C_ph%E1%BB%9F_v%C3%A0_piano.jpg",
                    Genre = "Lịch sử, Tâm lý",
                    Duration = "100 phút",
                    StandardPrice = 45000m,
                    Rooms = new List<int> { 1, 2, 3 }
                },
                new Movie
                {
                    Id = 3,
                    Title = "Mai",
                    DetailUrl = "https://betacinemas.vn/phim.htm",
                    PosterUrl = "https://upload.wikimedia.org/wikipedia/vi/3/36/Mai_2024_poster.jpg",
                    Genre = "Tình cảm, Tâm lý",
                    Duration = "131 phút",
                    StandardPrice = 100000m,
                    Rooms = new List<int> { 2, 3 }
                },
                new Movie
                {
                    Id = 4,
                    Title = "Cái Giá Của Hạnh Phúc",
                    DetailUrl = "https://betacinemas.vn/phim.htm",
                    PosterUrl = "https://upload.wikimedia.org/wikipedia/vi/f/fb/C%C3%A1i_gi%C3%A1_c%E1%BB%A7a_h%E1%BA%A1nh_ph%C3%BAc.jpg",
                    Genre = "Tâm lý, Gia đình",
                    Duration = "115 phút",
                    StandardPrice = 90000m,
                    Rooms = new List<int> { 1, 3 }
                }
            };
        }
    }
}