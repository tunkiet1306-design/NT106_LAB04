#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LAB04.Bai04
{
    public partial class Bai4 : Form
    {
        // ================= BẢNG MÀU HIỆN ĐẠI (MODERN CINEMA THEME) =================
        private static readonly Color ColorDarkHeader = Color.FromArgb(15, 23, 42);
        private static readonly Color ColorCanvasBg = Color.FromArgb(241, 245, 249);
        private static readonly Color ColorCardBg = Color.White;
        private static readonly Color ColorCardSelected = Color.FromArgb(255, 247, 237);
        private static readonly Color ColorCardHover = Color.FromArgb(248, 250, 252);
        private static readonly Color ColorAccentOrange = Color.FromArgb(234, 88, 12);
        private static readonly Color ColorAccentOrangeHover = Color.FromArgb(194, 65, 12);
        private static readonly Color ColorTextPrimary = Color.FromArgb(15, 23, 42);
        private static readonly Color ColorTextMuted = Color.FromArgb(100, 116, 139);
        private static readonly Color ColorBorderSoft = Color.FromArgb(226, 232, 240);

        private static readonly Color ColorSeatVot = Color.FromArgb(219, 234, 254);
        private static readonly Color ColorSeatVotBorder = Color.FromArgb(96, 165, 250);
        private static readonly Color ColorSeatThuong = Color.White;
        private static readonly Color ColorSeatThuongBorder = Color.FromArgb(203, 213, 225);
        private static readonly Color ColorSeatVip = Color.FromArgb(254, 243, 199);
        private static readonly Color ColorSeatVipBorder = Color.FromArgb(245, 158, 11);
        private static readonly Color ColorSeatSelected = Color.FromArgb(22, 163, 74);
        private static readonly Color ColorSeatSold = Color.FromArgb(148, 163, 184);

        private static readonly HashSet<string> SeatsVot = new HashSet<string> { "A1", "A5", "C1", "C5" };
        private static readonly HashSet<string> SeatsVip = new HashSet<string> { "B2", "B3", "B4" };

        private static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi-VN");

        // ================= TRẠNG THÁI DỮ LIỆU & NGHIỆP VỤ =================
        private readonly BetaCinemaScraper _scraper = new BetaCinemaScraper();
        private CancellationTokenSource? _crawlCts;

        private List<Movie> _allMovies = new List<Movie>();
        private readonly Dictionary<int, Image> _posterCache = new Dictionary<int, Image>();
        private readonly Dictionary<int, Panel> _movieCards = new Dictionary<int, Panel>();

        private readonly Dictionary<string, HashSet<string>> _gheDaBan = new Dictionary<string, HashSet<string>>();
        private readonly HashSet<string> _gheDangChon = new HashSet<string>();
        private readonly Dictionary<string, Button> _seatButtons = new Dictionary<string, Button>();

        private Movie? _selectedMovie;
        private readonly ToolTip _toolTip = new ToolTip();

        // ================= CÁC ĐIỀU KHIỂN GIAO DIỆN =================
        private Panel pnlHeader = null!;
        private Button btnReloadWeb = null!;
        private Button btnXemJson = null!;

        private TextBox txtTimKiem = null!;
        private Label lblSoLuongPhim = null!;
        private FlowLayoutPanel flpMovies = null!;

        private Label lblPhimDangChon = null!;
        private Label lblThongTinGia = null!;
        private TextBox txtHoTenKhach = null!;
        private ComboBox cbbPhongChieu = null!;
        private Panel pnlSeatGrid = null!;
        private Panel pnlSeatInner = null!;
        private Label lblTamTinh = null!;
        private Button btnDatVe = null!;
        private RichTextBox rtbBienLai = null!;

        private ProgressBar prgCrawl = null!;
        private Label lblTrangThai = null!;

        public Bai4()
        {
            InitializeComponent();
            KhoiTaoGiaoDien();

            this.Load += async (s, e) => await TaiDuLieuPhimAsync();
            this.FormClosing += Bai4_FormClosing;
        }

        // =========================================================================
        // 1. DỰNG GIAO DIỆN HIỆN ĐẠI & CÂN ĐỐI
        // =========================================================================
        private void KhoiTaoGiaoDien()
        {
            this.Text = "Quản Lý Phòng Vé (Phiên bản 4) - Beta Cinemas";
            this.Size = new Size(1280, 800);
            this.MinimumSize = new Size(1100, 700);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = ColorCanvasBg;
            this.Font = new Font("Segoe UI", 9.5F);
            this.DoubleBuffered = true;

            // --- HEADER ---
            pnlHeader = new Panel
            {
                Dock = DockStyle.Top,
                Height = 70,
                BackColor = ColorDarkHeader,
                Padding = new Padding(20, 10, 20, 10)
            };

            var lblAppTitle = new Label
            {
                Text = "🎬  BETA CINEMAS — QUẢN LÝ PHÒNG VÉ",
                Font = new Font("Segoe UI", 14.5F, FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(20, 10),
                AutoSize = true
            };

            var lblAppSub = new Label
            {
                Text = "Trích xuất dữ liệu phim từ betacinemas.vn  •  Lưu trữ JSON  •  Đặt vé trực quan",
                Font = new Font("Segoe UI", 8.8F),
                ForeColor = Color.FromArgb(148, 163, 184),
                Location = new Point(22, 40),
                AutoSize = true
            };

            btnReloadWeb = TaoNutHeader("↻ Crawl lại từ Web", ColorAccentOrange, ColorAccentOrangeHover, 160);
            btnReloadWeb.Click += async (s, e) => await TaiDuLieuPhimAsync();

            btnXemJson = TaoNutHeader("📄 Xem movies.json", Color.FromArgb(51, 65, 85), Color.FromArgb(71, 85, 105), 156);
            btnXemJson.Click += BtnXemJson_Click;

            var flpHeaderRight = new FlowLayoutPanel
            {
                Dock = DockStyle.Right,
                AutoSize = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(0, 6, 0, 0),
                BackColor = Color.Transparent
            };
            btnReloadWeb.Margin = new Padding(0, 0, 10, 0);
            flpHeaderRight.Controls.Add(btnReloadWeb);
            flpHeaderRight.Controls.Add(btnXemJson);

            pnlHeader.Controls.Add(lblAppTitle);
            pnlHeader.Controls.Add(lblAppSub);
            pnlHeader.Controls.Add(flpHeaderRight);

            // --- FOOTER ---
            var pnlFooter = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 44,
                BackColor = Color.White,
                Padding = new Padding(16, 10, 16, 10)
            };
            pnlFooter.Paint += (s, e) =>
            {
                using var pen = new Pen(ColorBorderSoft, 1);
                e.Graphics.DrawLine(pen, 0, 0, pnlFooter.Width, 0);
            };

            prgCrawl = new ProgressBar
            {
                Dock = DockStyle.Left,
                Width = 280,
                Minimum = 0,
                Maximum = 100,
                Style = ProgressBarStyle.Continuous
            };

            lblTrangThai = new Label
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(14, 2, 0, 0),
                ForeColor = ColorTextPrimary,
                Font = new Font("Segoe UI", 9F),
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                Text = "Đang chuẩn bị trích xuất dữ liệu phim..."
            };

            pnlFooter.Controls.Add(lblTrangThai);
            pnlFooter.Controls.Add(prgCrawl);

            // --- MAIN 2-COLUMN LAYOUT ---
            var mainLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Padding = new Padding(14, 12, 14, 12),
                BackColor = ColorCanvasBg
            };
            mainLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54F));
            mainLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46F));
            mainLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            mainLayout.Controls.Add(TaoKhungDanhSachPhim(), 0, 0);
            mainLayout.Controls.Add(TaoKhungDatVe(), 1, 0);

            this.Controls.Add(mainLayout);
            this.Controls.Add(pnlHeader);
            this.Controls.Add(pnlFooter);
        }

        private Button TaoNutHeader(string text, Color bg, Color hover, int width)
        {
            var btn = new Button
            {
                Text = text,
                Size = new Size(width, 38),
                BackColor = bg,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 9.3F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.FlatAppearance.MouseOverBackColor = hover;
            return btn;
        }

        private Panel TaoKhungDanhSachPhim()
        {
            var container = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = ColorCardBg,
                Margin = new Padding(0, 0, 10, 0),
                Padding = new Padding(16, 14, 16, 14)
            };
            container.Paint += VeVienMemPanel;

            var pnlTopBar = new Panel
            {
                Dock = DockStyle.Top,
                Height = 76,
                Padding = new Padding(0, 0, 0, 10),
                BackColor = ColorCardBg
            };

            var lblSectionTitle = new Label
            {
                Text = "PHIM ĐANG CHIẾU",
                Font = new Font("Segoe UI", 12.5F, FontStyle.Bold),
                ForeColor = ColorAccentOrange,
                Location = new Point(0, 0),
                AutoSize = true
            };

            lblSoLuongPhim = new Label
            {
                Text = "Nhấn vào Poster để xem chi tiết trên Website",
                Font = new Font("Segoe UI", 8.5F, FontStyle.Italic),
                ForeColor = ColorTextMuted,
                Location = new Point(170, 5),
                AutoSize = true
            };

            txtTimKiem = new TextBox
            {
                Dock = DockStyle.Bottom,
                Font = new Font("Segoe UI", 10F),
                BorderStyle = BorderStyle.FixedSingle,
                PlaceholderText = "🔍 Tìm kiếm tên phim hoặc thể loại..."
            };
            txtTimKiem.TextChanged += (s, e) => HienThiDanhSachPhim(txtTimKiem.Text);

            pnlTopBar.Controls.AddRange(new Control[] { lblSectionTitle, lblSoLuongPhim, txtTimKiem });

            flpMovies = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                BackColor = Color.FromArgb(248, 250, 252),
                Padding = new Padding(10, 10, 10, 10)
            };
            BatDoubleBuffered(flpMovies);
            flpMovies.SizeChanged += (s, e) => DieuChinhChieuRongCard();

            container.Controls.Add(flpMovies);
            container.Controls.Add(pnlTopBar);
            return container;
        }

        private Panel TaoKhungDatVe()
        {
            var container = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = ColorCardBg,
                Margin = new Padding(4, 0, 0, 0),
                Padding = new Padding(18, 14, 18, 14)
            };
            container.Paint += VeVienMemPanel;

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 9,
                BackColor = ColorCardBg
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));  // 0: Tiêu đề
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 64F));  // 1: Box phim đang chọn
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 62F));  // 2: Họ tên + Phòng
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));  // 3: Nhãn sơ đồ ghế
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 218F)); // 4: Sơ đồ 15 ghế
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32F));  // 5: Chú thích màu
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32F));  // 6: Tạm tính
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 48F));  // 7: Nút đặt vé
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));  // 8: Biên lai

            // Row 0: Tiêu đề
            var lblTitle = new Label
            {
                Text = "ĐẶT VÉ & THANH TOÁN",
                Font = new Font("Segoe UI", 12.5F, FontStyle.Bold),
                ForeColor = ColorDarkHeader,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            };
            layout.Controls.Add(lblTitle, 0, 0);

            // Row 1: Box phim đang chọn
            var pnlSelectedBox = new Panel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 4, 0, 6),
                BackColor = ColorCardSelected,
                Padding = new Padding(12, 6, 12, 6)
            };
            pnlSelectedBox.Paint += (s, e) =>
            {
                using var pen = new Pen(Color.FromArgb(253, 186, 116), 1.5F);
                e.Graphics.DrawRectangle(pen, 0, 0, pnlSelectedBox.Width - 1, pnlSelectedBox.Height - 1);
                using var bar = new SolidBrush(ColorAccentOrange);
                e.Graphics.FillRectangle(bar, 0, 0, 5, pnlSelectedBox.Height);
            };

            lblPhimDangChon = new Label
            {
                Text = "Chưa chọn phim (hãy chọn 1 phim ở danh sách bên trái)",
                Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
                ForeColor = ColorAccentOrange,
                Dock = DockStyle.Top,
                Height = 24,
                AutoEllipsis = true
            };

            lblThongTinGia = new Label
            {
                Text = "Giá vé chuẩn: -- VNĐ  |  Vé vớt: 25% • Thường: 100% • VIP: 200%",
                Font = new Font("Segoe UI", 8.5F),
                ForeColor = ColorTextMuted,
                Dock = DockStyle.Bottom,
                Height = 20,
                AutoEllipsis = true
            };

            pnlSelectedBox.Controls.Add(lblPhimDangChon);
            pnlSelectedBox.Controls.Add(lblThongTinGia);
            layout.Controls.Add(pnlSelectedBox, 0, 1);

            // Row 2: Thông tin khách & phòng
            var pnlCustomerRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 2,
                Margin = new Padding(0, 2, 0, 4)
            };
            pnlCustomerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65F));
            pnlCustomerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35F));
            pnlCustomerRow.RowStyles.Add(new RowStyle(SizeType.Absolute, 22F));
            pnlCustomerRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var lblKhach = new Label { Text = "Họ tên khách hàng:", Dock = DockStyle.Fill, Font = new Font("Segoe UI", 9F, FontStyle.Bold), ForeColor = ColorTextPrimary };
            var lblPhong = new Label { Text = "Phòng chiếu:", Dock = DockStyle.Fill, Font = new Font("Segoe UI", 9F, FontStyle.Bold), ForeColor = ColorTextPrimary, Margin = new Padding(10, 0, 0, 0) };

            txtHoTenKhach = new TextBox
            {
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 9.8F),
                PlaceholderText = "Ví dụ: Nguyễn Văn A"
            };

            cbbPhongChieu = new ComboBox
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(10, 3, 0, 0),
                Font = new Font("Segoe UI", 9.5F),
                DropDownStyle = ComboBoxStyle.DropDownList
            };
            cbbPhongChieu.SelectedIndexChanged += (s, e) =>
            {
                _gheDangChon.Clear();
                CapNhatSoDoGhe();
                CapNhatTamTinh();
            };

            pnlCustomerRow.Controls.Add(lblKhach, 0, 0);
            pnlCustomerRow.Controls.Add(lblPhong, 1, 0);
            pnlCustomerRow.Controls.Add(txtHoTenKhach, 0, 1);
            pnlCustomerRow.Controls.Add(cbbPhongChieu, 1, 1);
            layout.Controls.Add(pnlCustomerRow, 0, 2);

            // Row 3: Nhãn sơ đồ ghế
            var lblSoDo = new Label
            {
                Text = "Chọn chỗ ngồi (Nhấn trực tiếp vào ghế):",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                ForeColor = ColorTextPrimary,
                TextAlign = ContentAlignment.BottomLeft
            };
            layout.Controls.Add(lblSoDo, 0, 3);

            // Row 4: Khung sơ đồ 15 ghế CĂN GIỮA
            pnlSeatGrid = new Panel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 4, 0, 4),
                BackColor = Color.FromArgb(248, 250, 252)
            };
            pnlSeatGrid.Paint += VeVienMemPanel;
            KhoiTaoSoDo15Ghe();
            pnlSeatGrid.Resize += (s, e) => CanGiuaSoDoGhe();
            layout.Controls.Add(pnlSeatGrid, 0, 4);

            // Row 5: Chú thích màu ghế
            layout.Controls.Add(TaoChuThichMauGhe(), 0, 5);

            // Row 6: Tạm tính
            lblTamTinh = new Label
            {
                Text = "Ghế đang chọn: (chưa có)  |  Tạm tính: 0 VNĐ",
                Dock = DockStyle.Fill,
                Font = new Font("Segoe UI", 9.8F, FontStyle.Bold),
                ForeColor = ColorDarkHeader,
                TextAlign = ContentAlignment.MiddleLeft
            };
            layout.Controls.Add(lblTamTinh, 0, 6);

            // Row 7: Nút đặt vé
            btnDatVe = new Button
            {
                Text = "🎟  XÁC NHẬN ĐẶT VÉ",
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 4, 0, 6),
                BackColor = ColorAccentOrange,
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 10.5F, FontStyle.Bold),
                Cursor = Cursors.Hand
            };
            btnDatVe.FlatAppearance.BorderSize = 0;
            btnDatVe.FlatAppearance.MouseOverBackColor = ColorAccentOrangeHover;
            btnDatVe.Click += BtnDatVe_Click;
            layout.Controls.Add(btnDatVe, 0, 7);

            // Row 8: Biên lai giao dịch
            var pnlReceipt = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 0) };
            var lblBienLai = new Label
            {
                Text = "BIÊN LAI GIAO DỊCH",
                Dock = DockStyle.Top,
                Height = 20,
                Font = new Font("Segoe UI", 8.8F, FontStyle.Bold),
                ForeColor = ColorTextMuted
            };
            rtbBienLai = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BackColor = Color.FromArgb(248, 250, 252),
                BorderStyle = BorderStyle.FixedSingle,
                Font = new Font("Consolas", 9.2F),
                ForeColor = ColorTextPrimary,
                Text = "Chưa có giao dịch nào.\nVui lòng chọn phim, nhập tên khách hàng và chọn ghế để đặt vé."
            };
            pnlReceipt.Controls.Add(rtbBienLai);
            pnlReceipt.Controls.Add(lblBienLai);
            layout.Controls.Add(pnlReceipt, 0, 8);

            container.Controls.Add(layout);
            return container;
        }

        private void KhoiTaoSoDo15Ghe()
        {
            pnlSeatGrid.Controls.Clear();
            _seatButtons.Clear();

            // Khung bên trong có kích thước cố định để luôn căn giữa hoàn hảo
            pnlSeatInner = new Panel
            {
                Size = new Size(410, 194),
                BackColor = Color.Transparent
            };

            // Thanh MÀN HÌNH
            var lblManHinh = new Label
            {
                Text = "M À N   H Ì N H",
                Size = new Size(340, 24),
                Location = new Point(46, 8),
                BackColor = ColorDarkHeader,
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 8.8F, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleCenter
            };
            pnlSeatInner.Controls.Add(lblManHinh);

            string[] rows = { "A", "B", "C" };
            int btnW = 60, btnH = 40, gapX = 10, gapY = 10;
            int startX = 46, startY = 44;

            for (int r = 0; r < rows.Length; r++)
            {
                var lblRow = new Label
                {
                    Text = rows[r],
                    Size = new Size(28, btnH),
                    Location = new Point(10, startY + r * (btnH + gapY)),
                    Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                    ForeColor = ColorTextMuted,
                    TextAlign = ContentAlignment.MiddleCenter
                };
                pnlSeatInner.Controls.Add(lblRow);

                for (int c = 1; c <= 5; c++)
                {
                    string seatCode = $"{rows[r]}{c}";
                    var btn = new Button
                    {
                        Text = seatCode,
                        Tag = seatCode,
                        Size = new Size(btnW, btnH),
                        Location = new Point(startX + (c - 1) * (btnW + gapX), startY + r * (btnH + gapY)),
                        FlatStyle = FlatStyle.Flat,
                        Font = new Font("Segoe UI", 9.2F, FontStyle.Bold),
                        Cursor = Cursors.Hand
                    };
                    btn.FlatAppearance.BorderSize = 1;
                    btn.Click += SeatButton_Click;

                    string loai = SeatsVot.Contains(seatCode) ? "Vé vớt (25%)"
                                : SeatsVip.Contains(seatCode) ? "Vé VIP (200%)"
                                : "Vé thường (100%)";
                    _toolTip.SetToolTip(btn, $"Ghế {seatCode} — {loai}");

                    _seatButtons[seatCode] = btn;
                    pnlSeatInner.Controls.Add(btn);
                }
            }

            pnlSeatGrid.Controls.Add(pnlSeatInner);
            CanGiuaSoDoGhe();
            CapNhatSoDoGhe();
        }

        private void CanGiuaSoDoGhe()
        {
            if (pnlSeatInner == null || pnlSeatGrid == null) return;
            int x = Math.Max(0, (pnlSeatGrid.ClientSize.Width - pnlSeatInner.Width) / 2);
            int y = Math.Max(0, (pnlSeatGrid.ClientSize.Height - pnlSeatInner.Height) / 2);
            pnlSeatInner.Location = new Point(x, y);
        }

        private Panel TaoChuThichMauGhe()
        {
            var flp = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Padding = new Padding(0, 4, 0, 0),
                BackColor = Color.Transparent
            };

            void AddItem(string text, Color bg, Color border)
            {
                var box = new Panel
                {
                    Size = new Size(14, 14),
                    BackColor = bg,
                    Margin = new Padding(0, 4, 4, 0)
                };
                box.Paint += (s, e) =>
                {
                    using var p = new Pen(border, 1);
                    e.Graphics.DrawRectangle(p, 0, 0, box.Width - 1, box.Height - 1);
                };

                var lbl = new Label
                {
                    Text = text,
                    AutoSize = true,
                    Font = new Font("Segoe UI", 8.2F),
                    ForeColor = ColorTextPrimary,
                    Margin = new Padding(0, 3, 12, 0)
                };
                flp.Controls.Add(box);
                flp.Controls.Add(lbl);
            }

            AddItem("Vé vớt (25%)", ColorSeatVot, ColorSeatVotBorder);
            AddItem("Thường (100%)", ColorSeatThuong, ColorSeatThuongBorder);
            AddItem("VIP (200%)", ColorSeatVip, ColorSeatVipBorder);
            AddItem("Đang chọn", ColorSeatSelected, ColorSeatSelected);
            AddItem("Đã bán", ColorSeatSold, ColorSeatSold);

            return flp;
        }

        // =========================================================================
        // 2. TẢI DỮ LIỆU & HIỂN THỊ MOVIE CARDS
        // =========================================================================
        private async Task TaiDuLieuPhimAsync()
        {
            _crawlCts?.Cancel();
            _crawlCts?.Dispose();
            _crawlCts = new CancellationTokenSource();

            btnReloadWeb.Enabled = false;
            prgCrawl.Value = 0;

            var progress = new Progress<CrawlProgress>(p =>
            {
                if (this.IsDisposed) return;
                prgCrawl.Value = Math.Clamp(p.Percent, 0, 100);
                lblTrangThai.Text = p.Status;
            });

            try
            {
                ScrapeResult result = await _scraper.ScrapeMoviesAsync(progress, _crawlCts.Token);
                if (this.IsDisposed) return;

                _allMovies = result.Movies;

                // Gỡ và Dispose card cũ trước khi giải phóng ảnh để tránh lỗi GDI+ & Memory Leak
                DonSachDanhSachCard();
                GiaiPhongPosterCache();

                foreach (var kv in result.Posters)
                {
                    _posterCache[kv.Key] = kv.Value;
                }

                lblTrangThai.Text = result.Message;
                HienThiDanhSachPhim(txtTimKiem.Text);

                if (_allMovies.Count > 0)
                {
                    Movie toSelect = (_selectedMovie != null)
                        ? _allMovies.FirstOrDefault(m => m.Id == _selectedMovie.Id) ?? _allMovies[0]
                        : _allMovies[0];
                    ChonPhim(toSelect);
                }
            }
            catch (OperationCanceledException)
            {
                // Bỏ qua khi hủy tác vụ
            }
            catch (Exception ex)
            {
                if (!this.IsDisposed)
                {
                    lblTrangThai.Text = $"Lỗi tải dữ liệu: {ex.Message}";
                    MessageBox.Show($"Không thể tải danh sách phim:\n{ex.Message}", "Lỗi",
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
            finally
            {
                if (!this.IsDisposed) btnReloadWeb.Enabled = true;
            }
        }

        private void HienThiDanhSachPhim(string keyword)
        {
            flpMovies.SuspendLayout();
            DonSachDanhSachCard();

            string kw = (keyword ?? string.Empty).Trim();
            var filtered = string.IsNullOrEmpty(kw)
                ? _allMovies
                : _allMovies.Where(m =>
                    m.Title.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                    m.Genre.Contains(kw, StringComparison.OrdinalIgnoreCase)).ToList();

            lblSoLuongPhim.Text = $"({filtered.Count} phim • Nhấn vào Poster để xem trên Website)";

            if (filtered.Count == 0)
            {
                flpMovies.Controls.Add(new Label
                {
                    Text = "Không tìm thấy bộ phim nào phù hợp với từ khóa.",
                    ForeColor = ColorTextMuted,
                    Font = new Font("Segoe UI", 10F, FontStyle.Italic),
                    AutoSize = true,
                    Padding = new Padding(12)
                });
            }
            else
            {
                foreach (var movie in filtered)
                {
                    Panel card = TaoMovieCard(movie);
                    _movieCards[movie.Id] = card;
                    flpMovies.Controls.Add(card);
                }
            }

            DieuChinhChieuRongCard();
            CapNhatHighlightCard();
            flpMovies.ResumeLayout();
        }

        private Panel TaoMovieCard(Movie movie)
        {
            var card = new Panel
            {
                Height = 148,
                Width = Math.Max(420, flpMovies.ClientSize.Width - 38),
                BackColor = ColorCardBg,
                Margin = new Padding(0, 0, 0, 12),
                Padding = new Padding(12),
                Cursor = Cursors.Hand,
                Tag = movie
            };

            card.Paint += (s, e) =>
            {
                bool isSelected = _selectedMovie?.Id == movie.Id;
                Color borderColor = isSelected ? ColorAccentOrange : ColorBorderSoft;
                float borderWidth = isSelected ? 2F : 1F;
                using var pen = new Pen(borderColor, borderWidth);
                e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
            };

            // Poster bên trái
            var picPoster = new PictureBox
            {
                Size = new Size(88, 124),
                Location = new Point(12, 12),
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = ColorDarkHeader,
                Cursor = Cursors.Hand,
                Image = _posterCache.TryGetValue(movie.Id, out Image? img) ? img : null
            };
            _toolTip.SetToolTip(picPoster, "Nhấn để mở trang chi tiết phim trên Website");
            picPoster.Click += (s, e) => MoTrangChiTiet(movie.DetailUrl);

            // Thông tin bên phải
            int infoX = 114;
            int infoW = card.Width - infoX - 16;

            var lblTitle = new Label
            {
                Text = movie.Title,
                Font = new Font("Segoe UI", 11.2F, FontStyle.Bold),
                ForeColor = ColorTextPrimary,
                Location = new Point(infoX, 10),
                Size = new Size(infoW, 26),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                AutoEllipsis = true
            };

            var lblGenre = new Label
            {
                Text = $"🎭 Thể loại: {movie.Genre}",
                Font = new Font("Segoe UI", 9F),
                ForeColor = ColorTextMuted,
                Location = new Point(infoX, 39),
                Size = new Size(infoW, 20),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                AutoEllipsis = true
            };

            var lblDuration = new Label
            {
                Text = $"⏱ Thời lượng: {movie.Duration}   •   🚪 Phòng: {string.Join(", ", movie.Rooms.Select(r => "P" + r))}",
                Font = new Font("Segoe UI", 9F),
                ForeColor = ColorTextMuted,
                Location = new Point(infoX, 62),
                Size = new Size(infoW, 20),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                AutoEllipsis = true
            };

            var lblPrice = new Label
            {
                Text = $"Giá chuẩn: {movie.StandardPrice.ToString("N0", ViCulture)} VNĐ",
                Font = new Font("Segoe UI", 10.2F, FontStyle.Bold),
                ForeColor = ColorAccentOrange,
                Location = new Point(infoX, 94),
                AutoSize = true
            };

            var lnkDetail = new LinkLabel
            {
                Text = "Chi tiết web ↗",
                Font = new Font("Segoe UI", 8.8F, FontStyle.Bold),
                LinkColor = Color.FromArgb(37, 99, 235),
                ActiveLinkColor = ColorAccentOrange,
                AutoSize = true,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
                Location = new Point(card.Width - 105, 114)
            };
            lnkDetail.Click += (s, e) => MoTrangChiTiet(movie.DetailUrl);

            card.Controls.AddRange(new Control[] { picPoster, lblTitle, lblGenre, lblDuration, lblPrice, lnkDetail });

            void OnCardClick(object? s, EventArgs e) => ChonPhim(movie);
            void OnHoverEnter(object? s, EventArgs e)
            {
                if (_selectedMovie?.Id != movie.Id) card.BackColor = ColorCardHover;
            }
            void OnHoverLeave(object? s, EventArgs e)
            {
                if (_selectedMovie?.Id != movie.Id) card.BackColor = ColorCardBg;
            }

            card.Click += OnCardClick;
            card.MouseEnter += OnHoverEnter;
            card.MouseLeave += OnHoverLeave;

            foreach (Control ctrl in new Control[] { lblTitle, lblGenre, lblDuration, lblPrice })
            {
                ctrl.Click += OnCardClick;
                ctrl.MouseEnter += OnHoverEnter;
                ctrl.MouseLeave += OnHoverLeave;
            }

            return card;
        }

        private void DieuChinhChieuRongCard()
        {
            int targetWidth = Math.Max(360, flpMovies.ClientSize.Width - 36);
            foreach (Control ctrl in flpMovies.Controls)
            {
                if (ctrl is Panel p) p.Width = targetWidth;
            }
        }

        private void CapNhatHighlightCard()
        {
            foreach (var kv in _movieCards)
            {
                bool isSelected = _selectedMovie?.Id == kv.Key;
                kv.Value.BackColor = isSelected ? ColorCardSelected : ColorCardBg;
                kv.Value.Invalidate();
            }
        }

        // =========================================================================
        // 3. NGHIỆP VỤ CHỌN PHIM, CHỌN GHẾ & ĐẶT VÉ
        // =========================================================================
        private void ChonPhim(Movie movie)
        {
            _selectedMovie = movie;
            _gheDangChon.Clear();

            lblPhimDangChon.Text = $"🎬 {movie.Title}";
            lblThongTinGia.Text = $"Giá chuẩn: {movie.StandardPrice.ToString("N0", ViCulture)} VNĐ  |  Vé vớt: 25% • Thường: 100% • VIP: 200%";

            cbbPhongChieu.Items.Clear();
            foreach (int room in movie.Rooms)
            {
                cbbPhongChieu.Items.Add($"Phòng {room}");
            }
            if (cbbPhongChieu.Items.Count > 0)
            {
                cbbPhongChieu.SelectedIndex = 0;
            }

            CapNhatHighlightCard();
            CapNhatSoDoGhe();
            CapNhatTamTinh();
        }

        private string LayKhoaPhongHienTai()
        {
            if (_selectedMovie == null || cbbPhongChieu.SelectedItem == null) return string.Empty;
            return $"{_selectedMovie.Id}_{cbbPhongChieu.SelectedItem}";
        }

        private void SeatButton_Click(object? sender, EventArgs e)
        {
            if (_selectedMovie == null)
            {
                MessageBox.Show("Vui lòng chọn một bộ phim trước khi chọn ghế.", "Thông báo",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (sender is not Button btn || btn.Tag is not string seatCode) return;

            string key = LayKhoaPhongHienTai();
            if (_gheDaBan.TryGetValue(key, out var soldSet) && soldSet.Contains(seatCode))
            {
                return;
            }

            if (!_gheDangChon.Add(seatCode))
            {
                _gheDangChon.Remove(seatCode);
            }

            CapNhatSoDoGhe();
            CapNhatTamTinh();
        }

        private void CapNhatSoDoGhe()
        {
            string key = LayKhoaPhongHienTai();
            _gheDaBan.TryGetValue(key, out var soldSet);

            foreach (var kv in _seatButtons)
            {
                string code = kv.Key;
                Button btn = kv.Value;

                bool isSold = soldSet != null && soldSet.Contains(code);
                bool isSelected = _gheDangChon.Contains(code);

                if (isSold)
                {
                    btn.Enabled = false;
                    btn.BackColor = ColorSeatSold;
                    btn.ForeColor = Color.White;
                    btn.FlatAppearance.BorderColor = ColorSeatSold;
                }
                else if (isSelected)
                {
                    btn.Enabled = true;
                    btn.BackColor = ColorSeatSelected;
                    btn.ForeColor = Color.White;
                    btn.FlatAppearance.BorderColor = Color.FromArgb(21, 128, 61);
                }
                else if (SeatsVot.Contains(code))
                {
                    btn.Enabled = true;
                    btn.BackColor = ColorSeatVot;
                    btn.ForeColor = Color.FromArgb(30, 64, 175);
                    btn.FlatAppearance.BorderColor = ColorSeatVotBorder;
                }
                else if (SeatsVip.Contains(code))
                {
                    btn.Enabled = true;
                    btn.BackColor = ColorSeatVip;
                    btn.ForeColor = Color.FromArgb(146, 64, 14);
                    btn.FlatAppearance.BorderColor = ColorSeatVipBorder;
                }
                else
                {
                    btn.Enabled = true;
                    btn.BackColor = ColorSeatThuong;
                    btn.ForeColor = ColorTextPrimary;
                    btn.FlatAppearance.BorderColor = ColorSeatThuongBorder;
                }
            }
        }

        private decimal TinhGiaGhe(string seatCode, decimal standardPrice)
        {
            if (SeatsVot.Contains(seatCode)) return standardPrice * 0.25m;
            if (SeatsVip.Contains(seatCode)) return standardPrice * 2.0m;
            return standardPrice;
        }

        private void CapNhatTamTinh()
        {
            if (_selectedMovie == null || _gheDangChon.Count == 0)
            {
                lblTamTinh.Text = "Ghế đang chọn: (chưa có)  |  Tạm tính: 0 VNĐ";
                return;
            }

            var orderedSeats = _gheDangChon.OrderBy(s => s).ToList();
            decimal total = orderedSeats.Sum(s => TinhGiaGhe(s, _selectedMovie.StandardPrice));
            lblTamTinh.Text = $"Ghế: {string.Join(", ", orderedSeats)}  |  Tạm tính: {total.ToString("N0", ViCulture)} VNĐ";
        }

        private void BtnDatVe_Click(object? sender, EventArgs e)
        {
            if (_selectedMovie == null)
            {
                MessageBox.Show("Vui lòng chọn phim cần đặt vé!", "Thiếu thông tin", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string customerName = txtHoTenKhach.Text.Trim();
            if (string.IsNullOrWhiteSpace(customerName))
            {
                MessageBox.Show("Vui lòng nhập họ tên khách hàng!", "Thiếu thông tin", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                txtHoTenKhach.Focus();
                return;
            }

            if (cbbPhongChieu.SelectedItem == null)
            {
                MessageBox.Show("Vui lòng chọn phòng chiếu!", "Thiếu thông tin", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (_gheDangChon.Count == 0)
            {
                MessageBox.Show("Vui lòng chọn ít nhất 1 chỗ ngồi trên sơ đồ!", "Thiếu thông tin", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string key = LayKhoaPhongHienTai();
            if (!_gheDaBan.TryGetValue(key, out var soldSet))
            {
                soldSet = new HashSet<string>();
                _gheDaBan[key] = soldSet;
            }

            var bookedSeats = _gheDangChon.OrderBy(s => s).ToList();
            decimal total = 0;

            var sb = new StringBuilder();
            sb.AppendLine("============ BIÊN LAI ĐẶT VÉ BETA CINEMAS ============");
            sb.AppendLine($"Thời gian  : {DateTime.Now:dd/MM/yyyy HH:mm:ss}");
            sb.AppendLine($"Khách hàng : {customerName}");
            sb.AppendLine($"Phim       : {_selectedMovie.Title}");
            sb.AppendLine($"Phòng chiếu: {cbbPhongChieu.SelectedItem}");
            sb.AppendLine("------------------------------------------------------");

            foreach (string seat in bookedSeats)
            {
                decimal price = TinhGiaGhe(seat, _selectedMovie.StandardPrice);
                string loai = SeatsVot.Contains(seat) ? "Vé vớt"
                            : SeatsVip.Contains(seat) ? "VIP"
                            : "Thường";
                sb.AppendLine($"  • Ghế {seat,-3} ({loai,-6}) : {price.ToString("N0", ViCulture),12} VNĐ");
                total += price;
                soldSet.Add(seat);
            }

            sb.AppendLine("------------------------------------------------------");
            sb.AppendLine($"TỔNG THANH TOÁN    : {total.ToString("N0", ViCulture),12} VNĐ");
            sb.AppendLine("======================================================");

            rtbBienLai.Text = sb.ToString();

            _gheDangChon.Clear();
            CapNhatSoDoGhe();
            CapNhatTamTinh();

            MessageBox.Show(
                $"Đặt vé thành công cho khách hàng {customerName}!\nTổng tiền: {total.ToString("N0", ViCulture)} VNĐ",
                "Đặt vé thành công",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        // =========================================================================
        // 4. TIỆN ÍCH & DỌN DẸP TÀI NGUYÊN
        // =========================================================================
        private void BtnXemJson_Click(object? sender, EventArgs e)
        {
            if (!File.Exists(_scraper.JsonFilePath))
            {
                MessageBox.Show("Chưa tìm thấy file movies.json.", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo(_scraper.JsonFilePath) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Không thể mở file JSON:\n{ex.Message}", "Lỗi", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private static void MoTrangChiTiet(string url)
        {
            if (string.IsNullOrWhiteSpace(url)) return;
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch
            {
                // Bỏ qua nếu URL không hợp lệ
            }
        }

        private void VeVienMemPanel(object? sender, PaintEventArgs e)
        {
            if (sender is not Control ctrl) return;
            using var pen = new Pen(ColorBorderSoft, 1);
            e.Graphics.DrawRectangle(pen, 0, 0, ctrl.Width - 1, ctrl.Height - 1);
        }

        private static void BatDoubleBuffered(Control control)
        {
            typeof(Control).GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic)
                ?.SetValue(control, true, null);
        }

        private void DonSachDanhSachCard()
        {
            foreach (Control ctrl in flpMovies.Controls)
            {
                ctrl.Dispose();
            }
            flpMovies.Controls.Clear();
            _movieCards.Clear();
        }

        private void GiaiPhongPosterCache()
        {
            foreach (var img in _posterCache.Values)
            {
                img.Dispose();
            }
            _posterCache.Clear();
        }

        private void Bai4_FormClosing(object? sender, FormClosingEventArgs e)
        {
            _crawlCts?.Cancel();
            _crawlCts?.Dispose();
            _toolTip.Dispose();
            DonSachDanhSachCard();
            GiaiPhongPosterCache();
        }
    }
}