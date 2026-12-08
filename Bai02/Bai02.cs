using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using HtmlAgilityPack;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using HtmlDocument = HtmlAgilityPack.HtmlDocument;

namespace LAB04.Bai02
{
    public partial class Bai02 : Form
    {
        // Giới hạn tối đa 15 MB cho mỗi file tài nguyên lẻ để tránh tràn RAM khi trang nhúng video quá lớn
        private const int MaxAssetBytes = 15 * 1024 * 1024;
        private const int MaxConcurrentDownloads = 6;
        private const int MaxCssImportDepth = 3;

        private static readonly Regex CssUrlRegex = new(
            @"url\(\s*(?<quote>['""]?)(?<url>[^)'""]+?)\k<quote>\s*\)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex CssImportRegex = new(
            @"@import\s+(?:url\(\s*)?(?<quote>['""]?)(?<url>[^'""\);\r\n]+)\k<quote>\s*\)?(?<tail>[^;\r\n]*);",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // Token quản lý hủy tác vụ tải xuống bất đồng bộ khi Form đóng hoặc khi bắt đầu lượt tải mới
        private CancellationTokenSource? _downloadCts;

        // =====================================================================
        // CỤM 1: KHỞI TẠO FORM, CẤU HÌNH BẢO MẬT TLS & ĐƯỜNG DẪN LƯU MẶC ĐỊNH
        // =====================================================================
        public Bai02()
        {
            InitializeComponent();

#pragma warning disable SYSLIB0014
            // Giữ giao thức mặc định hệ thống và bật thêm TLS 1.2 / 1.3 cho các website HTTPS hiện đại
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12 | SecurityProtocolType.Tls13;
#pragma warning restore SYSLIB0014

            // Kiểm tra ổ đĩa của đường dẫn mặc định (E:\): nếu máy không có ổ đĩa này
            // thì tự động chuyển đường dẫn mặc định về thư mục Desktop để tránh lỗi khi chạy
            string defaultPath = txtFilePath.Text.Trim();
            string? rootDrive = Path.GetPathRoot(defaultPath);
            if (string.IsNullOrEmpty(rootDrive) || !Directory.Exists(rootDrive))
            {
                string desktopPath = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
                string fallbackDir = Directory.Exists(desktopPath)
                    ? desktopPath
                    : AppDomain.CurrentDomain.BaseDirectory;
                txtFilePath.Text = Path.Combine(fallbackDir, "uit.html");
            }

            // Gắn sự kiện nhấp đúp chuột vào ô đường dẫn để người dùng mở hộp thoại chọn nơi lưu file
            txtFilePath.DoubleClick += TxtFilePath_DoubleClick;
        }

        // =====================================================================
        // CỤM 2: MỞ HỘP THOẠI SAVE FILE DIALOG ĐỂ CHỌN VỊ TRÍ LƯU FILE HTML
        // =====================================================================
        private void TxtFilePath_DoubleClick(object? sender, EventArgs e)
        {
            using SaveFileDialog saveDialog = new SaveFileDialog
            {
                Filter = "HTML Files (*.html;*.htm)|*.html;*.htm|All Files (*.*)|*.*",
                DefaultExt = "html",
                AddExtension = true,
                FileName = "uit.html",
                Title = "Chọn vị trí lưu file HTML"
            };

            if (saveDialog.ShowDialog(this) == DialogResult.OK)
            {
                txtFilePath.Text = saveDialog.FileName;
            }
        }

        // =====================================================================
        // CỤM 3: XỬ LÝ SỰ KIỆN NÚT DOWNLOAD (VALIDATE -> TẢI HTML & TÀI NGUYÊN -> LƯU)
        // =====================================================================
        private async void btnDownload_Click(object? sender, EventArgs e)
        {
            string url = txtUrl.Text.Trim();
            string rawFilePath = txtFilePath.Text.Trim();

            // -----------------------------------------------------------------
            // Cụm 3.1: Kiểm tra và chuẩn hóa địa chỉ URL đầu vào
            // -----------------------------------------------------------------
            if (string.IsNullOrWhiteSpace(url))
            {
                MessageBox.Show("Vui lòng nhập địa chỉ URL trang web.", "Thiếu thông tin", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtUrl.Focus();
                return;
            }

            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                url = "https://" + url;
                txtUrl.Text = url;
            }

            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? validUri) ||
                (validUri.Scheme != Uri.UriSchemeHttp && validUri.Scheme != Uri.UriSchemeHttps))
            {
                MessageBox.Show("Địa chỉ URL không đúng định dạng.", "Lỗi URL", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            // -----------------------------------------------------------------
            // Cụm 3.2: Kiểm tra đường dẫn lưu, ổ đĩa và tự tạo thư mục nếu thiếu
            // -----------------------------------------------------------------
            if (string.IsNullOrWhiteSpace(rawFilePath))
            {
                MessageBox.Show("Vui lòng nhập đường dẫn lưu file.", "Thiếu thông tin", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtFilePath.Focus();
                return;
            }

            string fileUrl;
            try
            {
                if (rawFilePath.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
                {
                    throw new ArgumentException("Đường dẫn chứa ký tự không hợp lệ.");
                }

                fileUrl = Path.GetFullPath(rawFilePath);
                txtFilePath.Text = fileUrl;

                string? rootDrive = Path.GetPathRoot(fileUrl);
                if (string.IsNullOrEmpty(rootDrive) || !Directory.Exists(rootDrive))
                {
                    MessageBox.Show($"Ổ đĩa '{rootDrive}' không tồn tại trên máy.\nHãy nhấp đúp chuột vào ô đường dẫn để chọn thư mục lưu hợp lệ.",
                        "Lỗi đường dẫn", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }

                string? directory = Path.GetDirectoryName(fileUrl);
                if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Đường dẫn lưu file không hợp lệ:\n{ex.Message}", "Lỗi đường dẫn", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            // -----------------------------------------------------------------
            // Cụm 3.3: Thiết lập cơ chế hủy an toàn & khóa nút tránh bấm nhiều lần
            // -----------------------------------------------------------------
            _downloadCts?.Cancel();
            _downloadCts?.Dispose();
            _downloadCts = new CancellationTokenSource();
            CancellationToken token = _downloadCts.Token;

            btnDownload.Enabled = false;
            btnDownload.Text = "Đang tải...";
            rtbHtmlContent.Clear();

            try
            {
                // -------------------------------------------------------------
                // Cụm 3.4: Tải HTML (WebClient + dự phòng WebView2 nếu bị chặn/JS)
                // -------------------------------------------------------------
                CookieContainer sharedCookies = new CookieContainer();
                var (htmlContent, effectiveUri, usedBrowserEngine) =
                    await FetchPageHtmlAsync(validUri, fileUrl, sharedCookies, token);

                if (IsDisposed || !IsHandleCreated) return;

                // -------------------------------------------------------------
                // Cụm 3.5: Tải toàn bộ tài nguyên (CSS, Font, JS, Ảnh, Icon, Media)
                // và viết lại đường dẫn cục bộ để mở offline đầy đủ như trình duyệt
                // -------------------------------------------------------------
                DownloadStats stats = await DownloadAllPageResourcesAsync(
                    htmlContent, effectiveUri, fileUrl, sharedCookies, token);

                if (IsDisposed || !IsHandleCreated) return;

                // Ghi file HTML hoàn chỉnh (UTF-8) đã gắn lại toàn bộ đường dẫn tài nguyên cục bộ
                await File.WriteAllTextAsync(fileUrl, stats.UpdatedHtml, Encoding.UTF8, token);

                rtbHtmlContent.Text = stats.UpdatedHtml;

                string engineNote = usedBrowserEngine ? " (qua WebView2 Render DOM)" : string.Empty;
                string resourceSummary = stats.TotalFound > 0
                    ? $"\nTài nguyên (CSS/JS/Ảnh/Font/Icon): {stats.Downloaded}/{stats.TotalFound} tải thành công (Lỗi: {stats.Failed})\nThư mục tài nguyên: {stats.AssetFolder}"
                    : "\nTrang không có tài nguyên liên kết ngoài.";

                MessageBox.Show(
                    $"Tải toàn bộ trang web thành công{engineNote}!\nFile HTML: {fileUrl}{resourceSummary}",
                    "Hoàn tất",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            // -----------------------------------------------------------------
            // Cụm 3.6: Xử lý ngoại lệ và khôi phục trạng thái giao diện
            // -----------------------------------------------------------------
            catch (WebException webEx) when (webEx.Status == WebExceptionStatus.RequestCanceled || token.IsCancellationRequested)
            {
                // Bỏ qua thông báo lỗi nếu người dùng chủ động đóng Form khi đang tải
            }
            catch (OperationCanceledException)
            {
                // Bỏ qua nếu tác vụ tải bị hủy khi đóng Form
            }
            catch (WebException webEx)
            {
                if (!IsDisposed)
                {
                    string detail = webEx.InnerException != null ? $"\nChi tiết: {webEx.InnerException.Message}" : string.Empty;
                    MessageBox.Show($"Không thể tải dữ liệu từ Web Server:\n{webEx.Message}{detail}", "Lỗi kết nối / Ghi file", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            catch (Exception ex)
            {
                if (!IsDisposed)
                {
                    MessageBox.Show($"Đã xảy ra lỗi:\n{ex.Message}", "Lỗi hệ thống", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            finally
            {
                if (!IsDisposed && IsHandleCreated)
                {
                    btnDownload.Enabled = true;
                    btnDownload.Text = "Download";
                }
            }
        }

        // =====================================================================
        // CỤM 4: TẢI HTML QUA WEBCLIENT & DỰ PHÒNG TRÌNH DUYỆT WEBVIEW2 (JS/ANTI-BOT)
        // =====================================================================
#pragma warning disable SYSLIB0014
        /// <summary>
        /// WebClient tùy biến hoạt động giống trình duyệt: hỗ trợ Cookie, tự giải nén gzip/deflate/br,
        /// theo dõi redirect và thiết lập timeout tránh treo kết nối.
        /// </summary>
        private sealed class BrowserWebClient : WebClient
        {
            private readonly CookieContainer _cookies;
            private readonly int _timeoutMs;

            public Uri? ResponseUri { get; private set; }

            public BrowserWebClient(CookieContainer? cookies = null, int timeoutMs = 15000)
            {
                _cookies = cookies ?? new CookieContainer();
                _timeoutMs = timeoutMs;
                Encoding = Encoding.UTF8;
                Headers.Add(HttpRequestHeader.UserAgent,
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36");
                Headers.Add(HttpRequestHeader.Accept,
                    "text/html,application/xhtml+xml,application/xml;q=0.9,image/avif,image/webp,*/*;q=0.8");
                Headers.Add(HttpRequestHeader.AcceptLanguage, "vi-VN,vi;q=0.9,en-US;q=0.8,en;q=0.7");
            }

            protected override WebRequest GetWebRequest(Uri address)
            {
                WebRequest request = base.GetWebRequest(address);
                if (request is HttpWebRequest httpReq)
                {
                    httpReq.CookieContainer = _cookies;
                    httpReq.AutomaticDecompression = DecompressionMethods.All;
                    httpReq.AllowAutoRedirect = true;
                    httpReq.Timeout = _timeoutMs;
                    httpReq.ReadWriteTimeout = _timeoutMs;
                }
                return request;
            }

            protected override WebResponse GetWebResponse(WebRequest request)
            {
                WebResponse response = base.GetWebResponse(request);
                ResponseUri = response.ResponseUri;
                return response;
            }

            protected override WebResponse GetWebResponse(WebRequest request, IAsyncResult result)
            {
                WebResponse response = base.GetWebResponse(request, result);
                ResponseUri = response.ResponseUri;
                return response;
            }
        }
#pragma warning restore SYSLIB0014

        /// <summary>
        /// Tải mã nguồn HTML bằng WebClient (DownloadFile + OpenRead). Nếu bị chặn (403/503/TLS)
        /// hoặc trang phụ thuộc JavaScript để hiển thị nội dung (SPA/Cloudflare), tự động dùng WebView2.
        /// </summary>
        private async Task<(string Html, Uri EffectiveUri, bool UsedBrowser)> FetchPageHtmlAsync(
            Uri targetUri,
            string filePath,
            CookieContainer cookies,
            CancellationToken token)
        {
#pragma warning disable SYSLIB0014
            try
            {
                using BrowserWebClient myClient = new BrowserWebClient(cookies);
                using CancellationTokenRegistration registration = token.Register(() => myClient.CancelAsync());

                // Bước 1: Dùng DownloadFileTaskAsync của WebClient để tải và ghi file HTML ban đầu
                await myClient.DownloadFileTaskAsync(targetUri, filePath);

                // Bước 2: Dùng OpenReadTaskAsync đọc nội dung trang web vào Stream rồi giải mã UTF-8
                using Stream response = await myClient.OpenReadTaskAsync(targetUri);
                using StreamReader reader = new StreamReader(response, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                string htmlContent = await reader.ReadToEndAsync();

                Uri effectiveUri = myClient.ResponseUri ?? targetUri;

                // Nếu HTML trả về chỉ là trang chờ Cloudflare hoặc khung SPA rỗng cần JS render, chuyển sang WebView2
                if (LooksLikeBlockedOrJsOnlyPage(htmlContent))
                {
                    return await FetchRenderedPageViaWebView2Async(effectiveUri, cookies, token);
                }

                return (htmlContent, effectiveUri, false);
            }
            catch (WebException webEx) when (ShouldFallbackToBrowser(webEx) && !token.IsCancellationRequested)
            {
                // Nếu WebClient bị chặn HTTP (403/401/429/503) hoặc lỗi bắt tay TLS, thử mở bằng WebView2 như trình duyệt thật
                return await FetchRenderedPageViaWebView2Async(targetUri, cookies, token);
            }
#pragma warning restore SYSLIB0014
        }

        private static bool ShouldFallbackToBrowser(WebException ex)
        {
            if (ex.Status == WebExceptionStatus.NameResolutionFailure)
            {
                return false;
            }

            if (ex.Response is HttpWebResponse resp)
            {
                int code = (int)resp.StatusCode;
                return code is 401 or 403 or 429 or 503;
            }

            return ex.Status is WebExceptionStatus.TrustFailure
                or WebExceptionStatus.SecureChannelFailure
                or WebExceptionStatus.ConnectionClosed
                or WebExceptionStatus.KeepAliveFailure;
        }

        private static bool LooksLikeBlockedOrJsOnlyPage(string html)
        {
            if (string.IsNullOrWhiteSpace(html))
            {
                return true;
            }

            string lower = html.ToLowerInvariant();
            if (lower.Contains("just a moment...") ||
                lower.Contains("cf-browser-verification") ||
                lower.Contains("enable javascript and cookies to continue") ||
                lower.Contains("checking your browser before accessing"))
            {
                return true;
            }

            HtmlDocument doc = new HtmlDocument();
            doc.LoadHtml(html);

            bool hasSpaRoot = doc.DocumentNode.SelectSingleNode(
                "//*[@id='root' or @id='app' or @id='__next' or @id='__nuxt']") != null;
            if (!hasSpaRoot)
            {
                return false;
            }

            string bodyText = WebUtility.HtmlDecode(doc.DocumentNode.SelectSingleNode("//body")?.InnerText ?? string.Empty).Trim();
            return bodyText.Length < 150;
        }

        /// <summary>
        /// Khởi chạy trình duyệt Microsoft Edge WebView2 ẩn để tải trang web hoàn chỉnh sau khi chạy JS,
        /// trích xuất toàn bộ DOM đã render và đồng bộ Cookie cho các bước tải tài nguyên tiếp theo.
        /// </summary>
        private async Task<(string Html, Uri EffectiveUri, bool UsedBrowser)> FetchRenderedPageViaWebView2Async(
            Uri targetUri,
            CookieContainer cookies,
            CancellationToken token)
        {
            string userDataFolder = Path.Combine(Path.GetTempPath(), "LAB04_WebView2_Downloader");
            WebView2 tempWebView = new WebView2
            {
                Location = new Point(-32000, -32000),
                Size = new Size(1280, 720),
                TabStop = false
            };

            Controls.Add(tempWebView);

            try
            {
                CoreWebView2Environment env = await CoreWebView2Environment.CreateAsync(null, userDataFolder);
                await tempWebView.EnsureCoreWebView2Async(env);

                CoreWebView2 core = tempWebView.CoreWebView2
                    ?? throw new InvalidOperationException("Không thể khởi tạo nhân CoreWebView2.");

                var navTcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                using CancellationTokenRegistration cancelReg = token.Register(() => navTcs.TrySetCanceled(token));

                void OnNavigationCompleted(object? s, CoreWebView2NavigationCompletedEventArgs args)
                {
                    navTcs.TrySetResult(args.IsSuccess);
                }

                core.NavigationCompleted += OnNavigationCompleted;
                try
                {
                    core.Navigate(targetUri.AbsoluteUri);
                    await navTcs.Task;
                }
                finally
                {
                    core.NavigationCompleted -= OnNavigationCompleted;
                }

                // Chờ thêm một khoảng ngắn để các script lazy-load / fetch API hoàn tất render DOM
                await Task.Delay(1200, token);

                string jsonOuterHtml = await core.ExecuteScriptAsync("document.documentElement.outerHTML");
                string? outerHtml = JsonSerializer.Deserialize<string>(jsonOuterHtml);
                if (string.IsNullOrWhiteSpace(outerHtml))
                {
                    throw new InvalidOperationException("WebView2 không trích xuất được nội dung HTML của trang.");
                }

                Uri finalUri = Uri.TryCreate(core.Source, UriKind.Absolute, out Uri? parsedSource)
                    ? parsedSource
                    : targetUri;

                // Đồng bộ Cookie từ phiên WebView2 sang CookieContainer để tải CSS/Ảnh bảo mật không bị 403
                IReadOnlyList<CoreWebView2Cookie> wvCookies = await core.CookieManager.GetCookiesAsync(finalUri.AbsoluteUri);
                foreach (CoreWebView2Cookie c in wvCookies)
                {
                    try
                    {
                        cookies.Add(new Cookie(c.Name, c.Value, c.Path, c.Domain));
                    }
                    catch
                    {
                        // Bỏ qua cookie có định dạng domain không tương thích
                    }
                }

                return ($"<!DOCTYPE html>\n{outerHtml}", finalUri, true);
            }
            finally
            {
                if (!IsDisposed)
                {
                    Controls.Remove(tempWebView);
                }
                tempWebView.Dispose();
            }
        }

        // =====================================================================
        // CỤM 5: BÓC TÁCH VÀ TẢI TOÀN BỘ TÀI NGUYÊN TRANG WEB (WEBPAGE COMPLETE)
        // =====================================================================
        private sealed record DownloadStats(string UpdatedHtml, int TotalFound, int Downloaded, int Failed, string AssetFolder);

        private sealed class AssetEntry
        {
            public required Uri SourceUri { get; init; }
            public Uri? FinalUri { get; set; }
            public required bool IsStylesheet { get; set; }
            public string? RelativeLocalPath { get; set; }
            public string? LocalFileName { get; set; }
            public bool Success { get; set; }
        }

        /// <summary>
        /// Tải toàn bộ tài nguyên mà trình duyệt cần để hiển thị đầy đủ trang web:
        /// CSS (kèm @import và url(...) bên trong CSS như font, ảnh nền), JS, ảnh (&lt;img&gt;, srcset, data-src,
        /// &lt;picture&gt;), favicon/icon, inline style="url(...)", &lt;style&gt;, SVG &lt;image&gt;, &lt;video&gt;/&lt;audio&gt;.
        /// </summary>
        private static async Task<DownloadStats> DownloadAllPageResourcesAsync(
            string htmlContent,
            Uri pageUri,
            string htmlFilePath,
            CookieContainer cookies,
            CancellationToken token)
        {
            HtmlDocument doc = new HtmlDocument();
            doc.LoadHtml(htmlContent);

            // Nếu HTML có thẻ <base href="...">, dùng làm gốc phân giải URL tương đối rồi xóa sau khi tải xong
            Uri resolveBaseUri = pageUri;
            HtmlNode? baseNode = doc.DocumentNode.SelectSingleNode("//base[@href]");
            if (baseNode != null)
            {
                string baseHref = WebUtility.HtmlDecode(baseNode.GetAttributeValue("href", string.Empty).Trim());
                if (Uri.TryCreate(pageUri, baseHref, out Uri? parsedBase) &&
                    (parsedBase.Scheme == Uri.UriSchemeHttp || parsedBase.Scheme == Uri.UriSchemeHttps))
                {
                    resolveBaseUri = parsedBase;
                }
            }

            string parentDir = Path.GetDirectoryName(htmlFilePath) ?? AppDomain.CurrentDomain.BaseDirectory;
            string htmlBaseName = SanitizeFileName(Path.GetFileNameWithoutExtension(htmlFilePath), "page");
            string assetFolderName = $"{htmlBaseName}_files";
            string assetFolder = Path.Combine(parentDir, assetFolderName);

            var assets = new ConcurrentDictionary<string, AssetEntry>(StringComparer.OrdinalIgnoreCase);
            var usedFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            object nameLock = new object();

            // Giai đoạn 1: Thu thập toàn bộ URL tài nguyên từ DOM HTML
            CollectDomAssetUrls(doc, resolveBaseUri, assets);

            if (assets.IsEmpty)
            {
                return new DownloadStats(htmlContent, 0, 0, 0, string.Empty);
            }

            Directory.CreateDirectory(assetFolder);

            // Giai đoạn 2: Tải song song có kiểm soát (tối đa 6 luồng) toàn bộ CSS, JS, Ảnh, Media...
            await DownloadAssetBatchAsync(
                assets.Values.ToList(),
                assets,
                assetFolder,
                assetFolderName,
                cookies,
                usedFileNames,
                nameLock,
                cssDepth: 0,
                token);

            // Giai đoạn 3: Viết lại toàn bộ đường dẫn trong HTML về file cục bộ trong <tên_file>_files/
            RewriteDomUrls(doc, resolveBaseUri, assets);

            if (baseNode != null)
            {
                baseNode.Remove();
            }

            int total = assets.Count;
            int downloaded = assets.Values.Count(a => a.Success);
            int failed = total - downloaded;

            return new DownloadStats(doc.DocumentNode.OuterHtml, total, downloaded, failed, assetFolder);
        }

        private static void CollectDomAssetUrls(
            HtmlDocument doc,
            Uri baseUri,
            ConcurrentDictionary<string, AssetEntry> assets)
        {
            // 1. Thẻ <link> (stylesheet, icon, shortcut icon, apple-touch-icon, preload style/image/font)
            var linkNodes = doc.DocumentNode.SelectNodes("//link[@href]");
            if (linkNodes != null)
            {
                foreach (HtmlNode node in linkNodes)
                {
                    string rel = node.GetAttributeValue("rel", string.Empty).ToLowerInvariant();
                    string asAttr = node.GetAttributeValue("as", string.Empty).ToLowerInvariant();
                    bool isCss = rel.Contains("stylesheet") || (rel.Contains("preload") && asAttr == "style");
                    bool isIconOrAsset = rel.Contains("icon") || rel.Contains("apple-touch-icon") ||
                                         (rel.Contains("preload") && asAttr is "image" or "font" or "script");

                    if (isCss || isIconOrAsset)
                    {
                        QueueAssetUrl(node.GetAttributeValue("href", string.Empty), baseUri, isCss, assets);
                    }
                }
            }

            // 2. Thẻ <script src="...">
            var scriptNodes = doc.DocumentNode.SelectNodes("//script[@src]");
            if (scriptNodes != null)
            {
                foreach (HtmlNode node in scriptNodes)
                {
                    QueueAssetUrl(node.GetAttributeValue("src", string.Empty), baseUri, false, assets);
                }
            }

            // 3. Thẻ <img> (src, data-src, data-lazy-src, data-original, srcset)
            var imgNodes = doc.DocumentNode.SelectNodes("//img");
            if (imgNodes != null)
            {
                foreach (HtmlNode node in imgNodes)
                {
                    string primarySrc = GetFirstValidAttr(node, "src", "data-src", "data-lazy-src", "data-original");
                    QueueAssetUrl(primarySrc, baseUri, false, assets);
                    QueueSrcsetUrls(node.GetAttributeValue("srcset", string.Empty), baseUri, assets);
                    QueueSrcsetUrls(node.GetAttributeValue("data-srcset", string.Empty), baseUri, assets);
                }
            }

            // 4. Thẻ <source> trong <picture>, <video>, <audio> và poster/src trên <video>, <audio>
            var mediaNodes = doc.DocumentNode.SelectNodes("//picture//source | //video | //audio | //video//source | //audio//source");
            if (mediaNodes != null)
            {
                foreach (HtmlNode node in mediaNodes)
                {
                    QueueAssetUrl(node.GetAttributeValue("poster", string.Empty), baseUri, false, assets);
                    QueueAssetUrl(node.GetAttributeValue("src", string.Empty), baseUri, false, assets);
                    QueueSrcsetUrls(node.GetAttributeValue("srcset", string.Empty), baseUri, assets);
                }
            }

            // 5. Thẻ <image> bên trong SVG inline
            var svgImgNodes = doc.DocumentNode.SelectNodes("//image");
            if (svgImgNodes != null)
            {
                foreach (HtmlNode node in svgImgNodes)
                {
                    QueueAssetUrl(node.GetAttributeValue("href", string.Empty), baseUri, false, assets);
                    QueueAssetUrl(node.GetAttributeValue("xlink:href", string.Empty), baseUri, false, assets);
                }
            }

            // 6. Các block <style>...</style> và thuộc tính inline style="background-image: url(...)"
            var styleTags = doc.DocumentNode.SelectNodes("//style");
            if (styleTags != null)
            {
                foreach (HtmlNode styleTag in styleTags)
                {
                    CollectCssUrls(styleTag.InnerText, baseUri, assets, allowImport: true);
                }
            }

            var styledNodes = doc.DocumentNode.SelectNodes("//*[@style]");
            if (styledNodes != null)
            {
                foreach (HtmlNode node in styledNodes)
                {
                    string styleVal = WebUtility.HtmlDecode(node.GetAttributeValue("style", string.Empty));
                    CollectCssUrls(styleVal, baseUri, assets, allowImport: false);
                }
            }
        }

        private static void CollectCssUrls(
            string cssText,
            Uri cssBaseUri,
            ConcurrentDictionary<string, AssetEntry> assets,
            bool allowImport)
        {
            if (string.IsNullOrWhiteSpace(cssText))
            {
                return;
            }

            if (allowImport)
            {
                foreach (Match m in CssImportRegex.Matches(cssText))
                {
                    QueueAssetUrl(m.Groups["url"].Value, cssBaseUri, isStylesheet: true, assets);
                }
            }

            foreach (Match m in CssUrlRegex.Matches(cssText))
            {
                QueueAssetUrl(m.Groups["url"].Value, cssBaseUri, isStylesheet: false, assets);
            }
        }

        private static void QueueSrcsetUrls(
            string srcset,
            Uri baseUri,
            ConcurrentDictionary<string, AssetEntry> assets)
        {
            if (string.IsNullOrWhiteSpace(srcset))
            {
                return;
            }

            foreach (string candidate in srcset.Split(','))
            {
                string trimmed = candidate.Trim();
                if (string.IsNullOrEmpty(trimmed)) continue;

                int spaceIdx = trimmed.IndexOfAny(new[] { ' ', '\t', '\r', '\n' });
                string urlPart = spaceIdx > 0 ? trimmed[..spaceIdx] : trimmed;
                QueueAssetUrl(urlPart, baseUri, false, assets);
            }
        }

        private static void QueueAssetUrl(
            string? rawUrl,
            Uri baseUri,
            bool isStylesheet,
            ConcurrentDictionary<string, AssetEntry> assets)
        {
            if (!TryResolveHttpUri(rawUrl, baseUri, out Uri? resolvedUri))
            {
                return;
            }

            assets.TryAdd(resolvedUri.AbsoluteUri, new AssetEntry
            {
                SourceUri = resolvedUri,
                IsStylesheet = isStylesheet
            });
        }

        private static async Task DownloadAssetBatchAsync(
            List<AssetEntry> batch,
            ConcurrentDictionary<string, AssetEntry> allAssets,
            string assetFolder,
            string assetFolderName,
            CookieContainer cookies,
            HashSet<string> usedFileNames,
            object nameLock,
            int cssDepth,
            CancellationToken token)
        {
            if (batch.Count == 0)
            {
                return;
            }

            using SemaphoreSlim throttler = new SemaphoreSlim(MaxConcurrentDownloads);
            var discoveredFromCss = new ConcurrentDictionary<string, AssetEntry>(StringComparer.OrdinalIgnoreCase);

            Task[] tasks = batch.Select(async entry =>
            {
                await throttler.WaitAsync(token);
                try
                {
                    token.ThrowIfCancellationRequested();

#pragma warning disable SYSLIB0014
                    using BrowserWebClient client = new BrowserWebClient(cookies, timeoutMs: 15000);
                    using CancellationTokenRegistration reg = token.Register(() => client.CancelAsync());

                    using Stream stream = await client.OpenReadTaskAsync(entry.SourceUri);
                    byte[] bytes = await ReadStreamCappedAsync(stream, MaxAssetBytes, token);
                    if (bytes.Length == 0)
                    {
                        return;
                    }

                    string? contentType = client.ResponseHeaders?[HttpResponseHeader.ContentType];
                    bool isCss = entry.IsStylesheet ||
                                 (contentType?.Contains("text/css", StringComparison.OrdinalIgnoreCase) ?? false);
                    entry.IsStylesheet = isCss;
                    entry.FinalUri = client.ResponseUri ?? entry.SourceUri;

                    string fileName = AllocateUniqueFileName(
                        entry.SourceUri, contentType, isCss, usedFileNames, nameLock);
                    string fullSavePath = Path.Combine(assetFolder, fileName);

                    entry.LocalFileName = fileName;
                    entry.RelativeLocalPath = $"{assetFolderName}/{fileName}";

                    if (isCss && cssDepth < MaxCssImportDepth)
                    {
                        string cssText = Encoding.UTF8.GetString(bytes);
                        Uri cssBase = entry.FinalUri;

                        // Tìm thêm các font, ảnh nền hoặc @import nằm bên trong file CSS
                        var localCssRefs = new ConcurrentDictionary<string, AssetEntry>(StringComparer.OrdinalIgnoreCase);
                        CollectCssUrls(cssText, cssBase, localCssRefs, allowImport: true);

                        foreach (var kv in localCssRefs)
                        {
                            if (allAssets.TryAdd(kv.Key, kv.Value))
                            {
                                discoveredFromCss.TryAdd(kv.Key, kv.Value);
                            }
                        }

                        // Tạm ghi file CSS gốc; sẽ viết lại url(...) bên trong sau khi tải xong tài nguyên con
                        await File.WriteAllTextAsync(fullSavePath, cssText, Encoding.UTF8, token);
                        entry.Success = true;
                        return;
                    }

                    await File.WriteAllBytesAsync(fullSavePath, bytes, token);
                    entry.Success = true;
#pragma warning restore SYSLIB0014
                }
                catch (WebException webEx) when (webEx.Status == WebExceptionStatus.RequestCanceled || token.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // Bỏ qua tài nguyên đơn lẻ lỗi (404/CORS/quá dung lượng) để trang vẫn tải đầy đủ phần còn lại
                }
                finally
                {
                    throttler.Release();
                }
            }).ToArray();

            await Task.WhenAll(tasks);

            // Đệ quy tải các tài nguyên phát hiện bên trong file CSS (font chữ, ảnh nền, @import)
            if (!discoveredFromCss.IsEmpty && cssDepth < MaxCssImportDepth)
            {
                await DownloadAssetBatchAsync(
                    discoveredFromCss.Values.ToList(),
                    allAssets,
                    assetFolder,
                    assetFolderName,
                    cookies,
                    usedFileNames,
                    nameLock,
                    cssDepth + 1,
                    token);
            }

            // Viết lại url(...) và @import bên trong từng file CSS đã tải về
            foreach (AssetEntry entry in batch)
            {
                if (!entry.Success || !entry.IsStylesheet || string.IsNullOrEmpty(entry.LocalFileName))
                {
                    continue;
                }

                string fullCssPath = Path.Combine(assetFolder, entry.LocalFileName);
                if (!File.Exists(fullCssPath))
                {
                    continue;
                }

                string cssText = await File.ReadAllTextAsync(fullCssPath, Encoding.UTF8, token);
                string rewrittenCss = RewriteCssContent(cssText, entry.FinalUri ?? entry.SourceUri, allAssets, relativeToAssetFolder: true);
                await File.WriteAllTextAsync(fullCssPath, rewrittenCss, Encoding.UTF8, token);
            }
        }

        private static void RewriteDomUrls(
            HtmlDocument doc,
            Uri baseUri,
            ConcurrentDictionary<string, AssetEntry> assets)
        {
            // 1. Cập nhật <link> (CSS, icon) và xóa integrity/crossorigin để trình duyệt không chặn file cục bộ
            var linkNodes = doc.DocumentNode.SelectNodes("//link[@href]");
            if (linkNodes != null)
            {
                foreach (HtmlNode node in linkNodes)
                {
                    if (TryGetLocalPath(node.GetAttributeValue("href", string.Empty), baseUri, assets, out string localPath))
                    {
                        node.SetAttributeValue("href", localPath);
                        node.Attributes.Remove("integrity");
                        node.Attributes.Remove("crossorigin");
                    }
                }
            }

            // 2. Cập nhật <script src="...">
            var scriptNodes = doc.DocumentNode.SelectNodes("//script[@src]");
            if (scriptNodes != null)
            {
                foreach (HtmlNode node in scriptNodes)
                {
                    if (TryGetLocalPath(node.GetAttributeValue("src", string.Empty), baseUri, assets, out string localPath))
                    {
                        node.SetAttributeValue("src", localPath);
                        node.Attributes.Remove("integrity");
                        node.Attributes.Remove("crossorigin");
                    }
                }
            }

            // 3. Cập nhật <img> (src, srcset)
            var imgNodes = doc.DocumentNode.SelectNodes("//img");
            if (imgNodes != null)
            {
                foreach (HtmlNode node in imgNodes)
                {
                    string primarySrc = GetFirstValidAttr(node, "src", "data-src", "data-lazy-src", "data-original");
                    if (TryGetLocalPath(primarySrc, baseUri, assets, out string localPath))
                    {
                        node.SetAttributeValue("src", localPath);
                    }

                    RewriteSrcsetAttribute(node, "srcset", baseUri, assets);
                    RewriteSrcsetAttribute(node, "data-srcset", baseUri, assets);
                }
            }

            // 4. Cập nhật <picture><source>, <video>, <audio>
            var mediaNodes = doc.DocumentNode.SelectNodes("//picture//source | //video | //audio | //video//source | //audio//source");
            if (mediaNodes != null)
            {
                foreach (HtmlNode node in mediaNodes)
                {
                    if (TryGetLocalPath(node.GetAttributeValue("poster", string.Empty), baseUri, assets, out string posterPath))
                    {
                        node.SetAttributeValue("poster", posterPath);
                    }
                    if (TryGetLocalPath(node.GetAttributeValue("src", string.Empty), baseUri, assets, out string mediaPath))
                    {
                        node.SetAttributeValue("src", mediaPath);
                    }
                    RewriteSrcsetAttribute(node, "srcset", baseUri, assets);
                }
            }

            // 5. Cập nhật SVG <image>
            var svgImgNodes = doc.DocumentNode.SelectNodes("//image");
            if (svgImgNodes != null)
            {
                foreach (HtmlNode node in svgImgNodes)
                {
                    if (TryGetLocalPath(node.GetAttributeValue("href", string.Empty), baseUri, assets, out string hrefPath))
                    {
                        node.SetAttributeValue("href", hrefPath);
                    }
                    if (TryGetLocalPath(node.GetAttributeValue("xlink:href", string.Empty), baseUri, assets, out string xHrefPath))
                    {
                        node.SetAttributeValue("xlink:href", xHrefPath);
                    }
                }
            }

            // 6. Cập nhật URL trong thẻ <style> và thuộc tính inline style="..."
            var styleTags = doc.DocumentNode.SelectNodes("//style");
            if (styleTags != null)
            {
                foreach (HtmlNode styleTag in styleTags)
                {
                    styleTag.InnerHtml = RewriteCssContent(
                        styleTag.InnerHtml, baseUri, assets, relativeToAssetFolder: false);
                }
            }

            var styledNodes = doc.DocumentNode.SelectNodes("//*[@style]");
            if (styledNodes != null)
            {
                foreach (HtmlNode node in styledNodes)
                {
                    string styleVal = WebUtility.HtmlDecode(node.GetAttributeValue("style", string.Empty));
                    string updatedStyle = RewriteCssContent(
                        styleVal, baseUri, assets, relativeToAssetFolder: false);
                    node.SetAttributeValue("style", WebUtility.HtmlEncode(updatedStyle));
                }
            }
        }

        private static string RewriteCssContent(
            string cssText,
            Uri cssBaseUri,
            ConcurrentDictionary<string, AssetEntry> assets,
            bool relativeToAssetFolder)
        {
            if (string.IsNullOrWhiteSpace(cssText))
            {
                return cssText;
            }

            string result = CssImportRegex.Replace(cssText, m =>
            {
                string raw = m.Groups["url"].Value;
                if (TryGetLocalCssTarget(raw, cssBaseUri, assets, relativeToAssetFolder, out string target))
                {
                    return $"@import url(\"{target}\"){m.Groups["tail"].Value};";
                }
                return m.Value;
            });

            result = CssUrlRegex.Replace(result, m =>
            {
                string raw = m.Groups["url"].Value;
                if (TryGetLocalCssTarget(raw, cssBaseUri, assets, relativeToAssetFolder, out string target))
                {
                    return $"url(\"{target}\")";
                }
                return m.Value;
            });

            return result;
        }

        private static void RewriteSrcsetAttribute(
            HtmlNode node,
            string attrName,
            Uri baseUri,
            ConcurrentDictionary<string, AssetEntry> assets)
        {
            string srcset = node.GetAttributeValue(attrName, string.Empty);
            if (string.IsNullOrWhiteSpace(srcset))
            {
                return;
            }

            var rewrittenParts = new List<string>();
            foreach (string candidate in srcset.Split(','))
            {
                string trimmed = candidate.Trim();
                if (string.IsNullOrEmpty(trimmed)) continue;

                int spaceIdx = trimmed.IndexOfAny(new[] { ' ', '\t', '\r', '\n' });
                string urlPart = spaceIdx > 0 ? trimmed[..spaceIdx] : trimmed;
                string descriptor = spaceIdx > 0 ? trimmed[spaceIdx..] : string.Empty;

                if (TryGetLocalPath(urlPart, baseUri, assets, out string localPath))
                {
                    rewrittenParts.Add(localPath + descriptor);
                }
                else
                {
                    rewrittenParts.Add(trimmed);
                }
            }

            if (rewrittenParts.Count > 0)
            {
                node.SetAttributeValue(attrName, string.Join(", ", rewrittenParts));
            }
        }

        private static bool TryGetLocalCssTarget(
            string rawUrl,
            Uri baseUri,
            ConcurrentDictionary<string, AssetEntry> assets,
            bool relativeToAssetFolder,
            out string localTarget)
        {
            localTarget = string.Empty;
            if (!TryResolveHttpUri(rawUrl, baseUri, out Uri? resolved) ||
                !assets.TryGetValue(resolved.AbsoluteUri, out AssetEntry? entry) ||
                !entry.Success)
            {
                return false;
            }

            string? path = relativeToAssetFolder ? entry.LocalFileName : entry.RelativeLocalPath;
            if (string.IsNullOrEmpty(path))
            {
                return false;
            }

            localTarget = path;
            return true;
        }

        private static bool TryGetLocalPath(
            string? rawUrl,
            Uri baseUri,
            ConcurrentDictionary<string, AssetEntry> assets,
            out string localPath)
        {
            localPath = string.Empty;
            if (!TryResolveHttpUri(rawUrl, baseUri, out Uri? resolved) ||
                !assets.TryGetValue(resolved.AbsoluteUri, out AssetEntry? entry) ||
                !entry.Success ||
                string.IsNullOrEmpty(entry.RelativeLocalPath))
            {
                return false;
            }

            localPath = entry.RelativeLocalPath;
            return true;
        }

        private static bool TryResolveHttpUri(string? rawUrl, Uri baseUri, out Uri resolvedUri)
        {
            resolvedUri = null!;
            if (string.IsNullOrWhiteSpace(rawUrl))
            {
                return false;
            }

            string trimmed = WebUtility.HtmlDecode(rawUrl.Trim());
            if (trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("blob:", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("#"))
            {
                return false;
            }

            if (Uri.TryCreate(baseUri, trimmed, out Uri? candidate) &&
                (candidate.Scheme == Uri.UriSchemeHttp || candidate.Scheme == Uri.UriSchemeHttps))
            {
                resolvedUri = candidate;
                return true;
            }

            return false;
        }

        private static string GetFirstValidAttr(HtmlNode node, params string[] attrNames)
        {
            foreach (string attr in attrNames)
            {
                string val = node.GetAttributeValue(attr, string.Empty);
                if (!string.IsNullOrWhiteSpace(val) && !val.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                {
                    return val;
                }
            }
            return string.Empty;
        }

        private static async Task<byte[]> ReadStreamCappedAsync(Stream stream, int maxBytes, CancellationToken token)
        {
            using MemoryStream ms = new MemoryStream();
            byte[] buffer = new byte[16384];
            int totalRead = 0;

            while (true)
            {
                int read = await stream.ReadAsync(buffer, token);
                if (read == 0)
                {
                    break;
                }

                totalRead += read;
                if (totalRead > maxBytes)
                {
                    return Array.Empty<byte>();
                }

                ms.Write(buffer, 0, read);
            }

            return ms.ToArray();
        }

        private static string AllocateUniqueFileName(
            Uri uri,
            string? contentType,
            bool forceCssExtension,
            HashSet<string> usedNames,
            object nameLock)
        {
            string rawName = Path.GetFileName(uri.LocalPath);
            string baseName = SanitizeFileName(Path.GetFileNameWithoutExtension(rawName), "asset");
            if (baseName.Length > 60)
            {
                baseName = baseName[..60];
            }

            string ext = Path.GetExtension(rawName);
            if (forceCssExtension)
            {
                ext = ".css";
            }
            else if (string.IsNullOrWhiteSpace(ext) || ext.Length > 10 || ext.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                ext = InferExtensionFromContentType(contentType);
            }

            lock (nameLock)
            {
                string candidate = $"{baseName}{ext}";
                int suffix = 1;
                while (!usedNames.Add(candidate))
                {
                    candidate = $"{baseName}_{suffix}{ext}";
                    suffix++;
                }
                return candidate;
            }
        }

        private static string InferExtensionFromContentType(string? contentType)
        {
            string? mediaType = contentType?.Split(';')[0].Trim().ToLowerInvariant();
            return mediaType switch
            {
                "text/css" => ".css",
                "application/javascript" or "text/javascript" or "application/x-javascript" => ".js",
                "image/jpeg" or "image/jpg" => ".jpg",
                "image/png" => ".png",
                "image/gif" => ".gif",
                "image/webp" => ".webp",
                "image/avif" => ".avif",
                "image/svg+xml" => ".svg",
                "image/bmp" => ".bmp",
                "image/x-icon" or "image/vnd.microsoft.icon" => ".ico",
                "font/woff2" => ".woff2",
                "font/woff" or "application/font-woff" => ".woff",
                "font/ttf" or "application/x-font-ttf" => ".ttf",
                "font/otf" => ".otf",
                "application/vnd.ms-fontobject" => ".eot",
                "video/mp4" => ".mp4",
                "video/webm" => ".webm",
                "audio/mpeg" => ".mp3",
                _ => ".bin"
            };
        }

        private static string SanitizeFileName(string name, string fallback)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                return fallback;
            }

            char[] invalid = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder(name.Length);
            foreach (char c in name)
            {
                sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            }

            string cleaned = sb.ToString().Trim();
            return string.IsNullOrWhiteSpace(cleaned) ? fallback : cleaned;
        }

        // =====================================================================
        // CỤM 6: DỌN DẸP TÀI NGUYÊN & HỦY TÁC VỤ TẢI KHI ĐÓNG FORM
        // =====================================================================
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _downloadCts?.Cancel();
            _downloadCts?.Dispose();
            _downloadCts = null;
            base.OnFormClosing(e);
        }
    }
}
