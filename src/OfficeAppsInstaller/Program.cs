using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace OfficeAppsInstaller
{
    internal enum InstallKind
    {
        MsiSilent,
        ExeSilent,
        PerUserDesktopApp,
        ZipPortableToProgramFiles
    }

    internal sealed class AppCatalogItem
    {
        public int Id;
        public int GroupIndex; // 0..3
        public string ShortTitle;
        public string DetectKeyword;
        public string[] DetectPaths;
        public bool IsStandardCombo;

        public string FallbackUrl;
        public string ScrapePageUrl;
        public string ScrapeRegex;
        public string ScrapePrefix;
        public string FileName;
        public InstallKind Kind;
        public string SilentArgs;
        public string PortableFolderName;
        public string PortableMainExePattern;
        public string ShortcutName;

        public bool InstalledOnPc;
        public CheckBox UiCheck;
        public Label UiBadge;
    }

    internal static class NativeMethods
    {
        public const uint DRIVE_FIXED = 3;
        public const uint TOKEN_QUERY = 0x0008;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern uint GetDriveTypeW(string lpRootPathName);

        [DllImport("advapi32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseHandle(IntPtr hObject);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetProcessDPIAware();
    }

    internal sealed class AppsForm : Form
    {
        private readonly List<AppCatalogItem> Catalog;
        private readonly string AdminAccount;
        private readonly string DesktopAccount;

        private Label lblSelectionSummary;
        private Label lblStatus;
        private ProgressBar progressBar;
        private Button btnInstallSelected;
        private Button btnDownloadOnly;
        private Panel footerBar;
        private Label lblFooter;
        private bool isBusy = false;

        public Button DebugInstallButton { get { return btnInstallSelected; } }
        public Button DebugDownloadButton { get { return btnDownloadOnly; } }
        public Label DebugFirstBadge { get { return Catalog.Count > 0 ? Catalog[0].UiBadge : null; } }
        public Panel DebugFooterBar { get { return footerBar; } }
        public Label DebugFooterLabel { get { return lblFooter; } }

        public AppsForm(string adminAcc, string desktopAcc)
        {
            AdminAccount = adminAcc;
            DesktopAccount = desktopAcc;
            Catalog = CreateCatalog();
            BuildUi();
            RefreshInstalledBadges(true);
        }

        private static List<AppCatalogItem> CreateCatalog()
        {
            List<AppCatalogItem> list = new List<AppCatalogItem>();

            // Group 0: Trình duyệt & Nhắn tin
            list.Add(new AppCatalogItem
            {
                Id = 1, GroupIndex = 0, IsStandardCombo = true,
                ShortTitle = "Google Chrome 64-bit (Mọi User)",
                DetectKeyword = "Google Chrome",
                DetectPaths = new string[] { @"C:\Program Files\Google\Chrome\Application\chrome.exe", @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe" },
                FallbackUrl = "https://dl.google.com/dl/chrome/install/googlechromestandaloneenterprise64.msi",
                FileName = "GoogleChromeEnterprise64.msi",
                Kind = InstallKind.MsiSilent
            });

            list.Add(new AppCatalogItem
            {
                Id = 2, GroupIndex = 0, IsStandardCombo = true,
                ShortTitle = "Zalo PC (Bản mới nhất VNG)",
                DetectKeyword = "Zalo",
                DetectPaths = new string[] { @"AppData\Local\Programs\Zalo\Zalo.exe", @"AppData\Local\Zalo\Zalo.exe" },
                FallbackUrl = "https://zalo.me/download/zalo-pc",
                FileName = "ZaloSetup.exe",
                Kind = InstallKind.PerUserDesktopApp,
                SilentArgs = "/S"
            });

            list.Add(new AppCatalogItem
            {
                Id = 3, GroupIndex = 0, IsStandardCombo = false,
                ShortTitle = "Viber Desktop",
                DetectKeyword = "Viber",
                DetectPaths = new string[] { @"AppData\Local\Viber\Viber.exe" },
                FallbackUrl = "https://download.cdn.viber.com/desktop/windows/ViberSetup.exe",
                FileName = "ViberSetup.exe",
                Kind = InstallKind.PerUserDesktopApp,
                SilentArgs = "/install /quiet /norestart"
            });

            // Group 1: Gõ Tiếng Việt & Giải nén
            list.Add(new AppCatalogItem
            {
                Id = 4, GroupIndex = 1, IsStandardCombo = true,
                ShortTitle = "UniKey 4.6 RC2 (64-bit + Icon Desktop)",
                DetectKeyword = "UniKey",
                DetectPaths = new string[] { @"C:\Program Files\UniKey\UniKeyNT.exe", @"C:\Program Files (x86)\UniKey\UniKeyNT.exe" },
                ScrapePageUrl = "https://www.unikey.org/download.html",
                ScrapeRegex = @"https?://[^""'\s]+unikey[^""'\s]+win64\.zip",
                FallbackUrl = "https://www.unikey.org/assets/release/unikey46RC2-230919-win64.zip",
                FileName = "UniKey_win64.zip",
                Kind = InstallKind.ZipPortableToProgramFiles,
                PortableFolderName = "UniKey",
                PortableMainExePattern = "UniKeyNT.exe",
                ShortcutName = "UniKey"
            });

            list.Add(new AppCatalogItem
            {
                Id = 5, GroupIndex = 1, IsStandardCombo = false,
                ShortTitle = "EVKey 64-bit (Bản gốc + Icon Desktop)",
                DetectKeyword = "EVKey",
                DetectPaths = new string[] { @"C:\Program Files\EVKey\EVKey64.exe" },
                ScrapePageUrl = "https://api.github.com/repos/lamquangminh/EVKey/releases/latest",
                ScrapeRegex = @"https://github\.com/lamquangminh/EVKey/releases/download/[^""'\s]+\.zip",
                FallbackUrl = "https://github.com/lamquangminh/EVKey/releases/download/Release/EVKey.zip",
                FileName = "EVKey.zip",
                Kind = InstallKind.ZipPortableToProgramFiles,
                PortableFolderName = "EVKey",
                PortableMainExePattern = "EVKey64.exe",
                ShortcutName = "EVKey"
            });

            list.Add(new AppCatalogItem
            {
                Id = 6, GroupIndex = 1, IsStandardCombo = true,
                ShortTitle = "WinRAR 64-bit (rarlab.com)",
                DetectKeyword = "WinRAR",
                DetectPaths = new string[] { @"C:\Program Files\WinRAR\WinRAR.exe", @"C:\Program Files (x86)\WinRAR\WinRAR.exe" },
                ScrapePageUrl = "https://www.rarlab.com/download.htm",
                ScrapeRegex = @"/rar/winrar-x64-\d+\.exe",
                ScrapePrefix = "https://www.rarlab.com",
                FallbackUrl = "https://www.rarlab.com/rar/winrar-x64-723.exe",
                FileName = "WinRAR_x64_Setup.exe",
                Kind = InstallKind.ExeSilent,
                SilentArgs = "/S"
            });

            list.Add(new AppCatalogItem
            {
                Id = 7, GroupIndex = 1, IsStandardCombo = false,
                ShortTitle = "7-Zip 64-bit (Miễn phí 100%)",
                DetectKeyword = "7-Zip",
                DetectPaths = new string[] { @"C:\Program Files\7-Zip\7zFM.exe" },
                ScrapePageUrl = "https://api.github.com/repos/ip7z/7zip/releases/latest",
                ScrapeRegex = @"https://github\.com/ip7z/7zip/releases/download/[^""'\s]+-x64\.msi",
                FallbackUrl = "https://github.com/ip7z/7zip/releases/download/26.06/7z2606-x64.msi",
                FileName = "7Zip_x64.msi",
                Kind = InstallKind.MsiSilent
            });

            // Group 2: Đọc & Ký PDF
            list.Add(new AppCatalogItem
            {
                Id = 8, GroupIndex = 2, IsStandardCombo = true,
                ShortTitle = "Foxit PDF Reader (Đọc & ký PDF)",
                DetectKeyword = "Foxit",
                DetectPaths = new string[] { @"C:\Program Files (x86)\Foxit Software\Foxit PDF Reader\FoxitPDFReader.exe", @"C:\Program Files\Foxit Software\Foxit PDF Reader\FoxitPDFReader.exe" },
                FallbackUrl = "https://www.foxit.com/downloads/latest.html?product=Foxit-Reader&platform=Windows&language=English&package_type=exe",
                FileName = "FoxitPDFReader_Setup.exe",
                Kind = InstallKind.ExeSilent,
                SilentArgs = "/VERYSILENT /NORESTART"
            });

            list.Add(new AppCatalogItem
            {
                Id = 9, GroupIndex = 2, IsStandardCombo = false,
                ShortTitle = "SumatraPDF 64-bit (Mở siêu nhanh)",
                DetectKeyword = "SumatraPDF",
                DetectPaths = new string[] { @"C:\Program Files\SumatraPDF\SumatraPDF.exe", @"C:\Users\Public\SumatraPDF.exe" },
                ScrapePageUrl = "https://www.sumatrapdfreader.org/download-free-pdf-viewer",
                ScrapeRegex = @"/dl/rel/[\d\.]+/SumatraPDF-[\d\.]+-64-install\.exe",
                ScrapePrefix = "https://www.sumatrapdfreader.org",
                FallbackUrl = "https://www.sumatrapdfreader.org/dl/rel/3.6.1/SumatraPDF-3.6.1-64-install.exe",
                FileName = "SumatraPDF_64_Setup.exe",
                Kind = InstallKind.ExeSilent,
                SilentArgs = "-s -all-users"
            });

            list.Add(new AppCatalogItem
            {
                Id = 10, GroupIndex = 2, IsStandardCombo = false,
                ShortTitle = "Adobe Acrobat Reader DC (Ký số thuế)",
                DetectKeyword = "Adobe Acrobat",
                DetectPaths = new string[] { @"C:\Program Files\Adobe\Acrobat DC\Acrobat\Acrobat.exe", @"C:\Program Files (x86)\Adobe\Acrobat Reader DC\Reader\AcroRd32.exe" },
                FallbackUrl = "https://ardownload2.adobe.com/pub/adobe/reader/win/AcrobatDC/2400220857/AcroRdrDC2400220857_en_US.exe",
                FileName = "AdobeAcrobatReaderDC_Setup.exe",
                Kind = InstallKind.ExeSilent,
                SilentArgs = "/sAll /rs /rps /msi /norestart /quiet"
            });

            // Group 3: Điều khiển & Hỗ trợ từ xa
            list.Add(new AppCatalogItem
            {
                Id = 11, GroupIndex = 3, IsStandardCombo = true,
                ShortTitle = "UltraViewer (ultraviewer.net)",
                DetectKeyword = "UltraViewer",
                DetectPaths = new string[] { @"C:\Program Files (x86)\UltraViewer\UltraViewer_Desktop.exe", @"C:\Program Files\UltraViewer\UltraViewer_Desktop.exe" },
                ScrapePageUrl = "https://www.ultraviewer.net/vi/download.html",
                ScrapeRegex = @"https?://[^""'\s]+UltraViewer_setup[^""'\s]+\.exe",
                FallbackUrl = "https://dl2.ultraviewer.net/UltraViewer_setup_6.6.133_vi.exe",
                FileName = "UltraViewer_Setup.exe",
                Kind = InstallKind.ExeSilent,
                SilentArgs = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART"
            });

            list.Add(new AppCatalogItem
            {
                Id = 12, GroupIndex = 3, IsStandardCombo = false,
                ShortTitle = "TeamViewer 64-bit (teamviewer.com)",
                DetectKeyword = "TeamViewer",
                DetectPaths = new string[] { @"C:\Program Files\TeamViewer\TeamViewer.exe", @"C:\Program Files (x86)\TeamViewer\TeamViewer.exe" },
                FallbackUrl = "https://download.teamviewer.com/download/TeamViewer_Setup_x64.exe",
                FileName = "TeamViewer_Setup_x64.exe",
                Kind = InstallKind.ExeSilent,
                SilentArgs = "/S"
            });

            return list;
        }

        private void BuildUi()
        {
            this.SuspendLayout();
            this.Text = "OfficeAppsInstaller — Cài Nhanh Phần Mềm Văn Phòng Chính Hãng (Administrator)";
            this.Size = new Size(950, 690);
            this.MinimumSize = new Size(890, 640);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = Color.FromArgb(244, 246, 250);
            this.Font = new Font("Segoe UI", 9.5f);

            string userInfo = string.IsNullOrEmpty(DesktopAccount) ? AdminAccount : DesktopAccount;

            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 76;
            header.BackColor = Color.FromArgb(15, 23, 42);
            header.Padding = new Padding(20, 10, 20, 8);

            Label lblTitle = new Label();
            lblTitle.UseMnemonic = false;
            lblTitle.Text = "TẢI & CÀI TỰ ĐỘNG PHẦN MỀM VĂN PHÒNG THIẾT YẾU";
            lblTitle.Font = new Font("Segoe UI", 13.5f, FontStyle.Bold);
            lblTitle.ForeColor = Color.White;
            lblTitle.Dock = DockStyle.Top;
            lblTitle.Height = 30;

            Label lblSub = new Label();
            lblSub.UseMnemonic = false;
            lblSub.Text = "User đang dùng máy: " + userInfo + "   •   Nguồn tải: 100% Trang Chủ Chính Thức   •   Tự động báo phần mềm [✔ Đã có]";
            lblSub.Font = new Font("Segoe UI", 9f);
            lblSub.ForeColor = Color.FromArgb(196, 181, 253);
            lblSub.Dock = DockStyle.Fill;
            lblSub.TextAlign = ContentAlignment.MiddleLeft;

            header.Controls.Add(lblSub);
            header.Controls.Add(lblTitle);

            // Exclusive Copyright Footer Strip (Chân trang bản quyền)
            footerBar = new Panel();
            footerBar.Dock = DockStyle.Bottom;
            footerBar.Height = 32;
            footerBar.BackColor = Color.FromArgb(15, 23, 42);

            Panel footerAccent = new Panel();
            footerAccent.Dock = DockStyle.Top;
            footerAccent.Height = 2;
            footerAccent.BackColor = Color.FromArgb(167, 139, 250);

            lblFooter = new Label();
            lblFooter.UseMnemonic = false;
            lblFooter.Dock = DockStyle.Fill;
            lblFooter.TextAlign = ContentAlignment.MiddleCenter;
            lblFooter.Text = "© 2027 Nguyễn Duy Khánh. All rights reserved.";
            lblFooter.Font = new Font("Segoe UI", 8.8f, FontStyle.Regular);
            lblFooter.ForeColor = Color.FromArgb(226, 232, 240);
            footerBar.Controls.Add(lblFooter);
            footerBar.Controls.Add(footerAccent);

            // Top Preset Strip
            Panel presetBar = new Panel();
            presetBar.Dock = DockStyle.Top;
            presetBar.Height = 52;
            presetBar.Padding = new Padding(18, 10, 18, 6);

            Button btnCombo = CreateTopBtn("★ Chọn Combo Văn Phòng Chuẩn (Tự bỏ qua app đã cài)", 18, 10, 365, true);
            btnCombo.Click += delegate { SelectSmartOfficeCombo(); };

            Button btnAll = CreateTopBtn("Chọn tất cả", 393, 10, 115, false);
            btnAll.Click += delegate { SetAllChecks(true); };

            Button btnNone = CreateTopBtn("Bỏ chọn hết", 516, 10, 115, false);
            btnNone.Click += delegate { SetAllChecks(false); };

            Button btnRescan = CreateTopBtn("↻ Kiểm tra lại app đã cài", 639, 10, 195, false);
            btnRescan.Click += delegate { RefreshInstalledBadges(false); };

            presetBar.Controls.AddRange(new Control[] { btnCombo, btnAll, btnNone, btnRescan });

            // Bottom Action Bar (100% Dock + TableLayoutPanel)
            Panel bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = 132;
            bottom.BackColor = Color.White;
            bottom.Padding = new Padding(18, 6, 18, 10);

            Panel topBorder = new Panel();
            topBorder.Dock = DockStyle.Top;
            topBorder.Height = 1;
            topBorder.BackColor = Color.FromArgb(226, 232, 240);

            TableLayoutPanel bottomTbl = new TableLayoutPanel();
            bottomTbl.Dock = DockStyle.Fill;
            bottomTbl.ColumnCount = 1;
            bottomTbl.RowCount = 4;
            bottomTbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            bottomTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 24f));
            bottomTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 20f));
            bottomTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 22f));
            bottomTbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            lblSelectionSummary = new Label();
            lblSelectionSummary.UseMnemonic = false;
            lblSelectionSummary.Text = "Đang chọn: 0 phần mềm";
            lblSelectionSummary.Font = new Font("Segoe UI", 9.8f, FontStyle.Bold);
            lblSelectionSummary.ForeColor = Color.FromArgb(5, 150, 105);
            lblSelectionSummary.Dock = DockStyle.Fill;
            lblSelectionSummary.TextAlign = ContentAlignment.MiddleLeft;

            progressBar = new ProgressBar();
            progressBar.Dock = DockStyle.Fill;
            progressBar.Margin = new Padding(0, 2, 0, 2);

            lblStatus = new Label();
            lblStatus.UseMnemonic = false;
            lblStatus.Text = "Sẵn sàng. Các phần mềm màu xanh [✔ Đã có] là máy đã cài sẵn, bạn không cần cài lại.";
            lblStatus.Font = new Font("Segoe UI", 8.8f);
            lblStatus.ForeColor = Color.FromArgb(71, 85, 105);
            lblStatus.Dock = DockStyle.Fill;
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;

            TableLayoutPanel btnRow = new TableLayoutPanel();
            btnRow.Dock = DockStyle.Fill;
            btnRow.ColumnCount = 2;
            btnRow.RowCount = 1;
            btnRow.Margin = new Padding(0, 2, 0, 0);
            btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58f));
            btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42f));
            btnRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            btnInstallSelected = new Button();
            btnInstallSelected.UseMnemonic = false;
            btnInstallSelected.Text = "▶  TẢI & CÀI ĐẶT CÁC PHẦN MỀM ĐÃ TÍCH";
            btnInstallSelected.Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);
            btnInstallSelected.Dock = DockStyle.Fill;
            btnInstallSelected.Margin = new Padding(0, 2, 8, 0);
            btnInstallSelected.FlatStyle = FlatStyle.Flat;
            btnInstallSelected.BackColor = Color.FromArgb(16, 185, 129);
            btnInstallSelected.ForeColor = Color.White;
            btnInstallSelected.FlatAppearance.BorderSize = 0;
            btnInstallSelected.Cursor = Cursors.Hand;
            btnInstallSelected.Click += delegate { StartBatch(false); };

            btnDownloadOnly = new Button();
            btnDownloadOnly.UseMnemonic = false;
            btnDownloadOnly.Text = "⬇  Chỉ tải bộ cài lưu vào ổ cứng máy";
            btnDownloadOnly.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            btnDownloadOnly.Dock = DockStyle.Fill;
            btnDownloadOnly.Margin = new Padding(6, 2, 0, 0);
            btnDownloadOnly.FlatStyle = FlatStyle.Flat;
            btnDownloadOnly.BackColor = Color.FromArgb(241, 245, 249);
            btnDownloadOnly.ForeColor = Color.FromArgb(30, 41, 59);
            btnDownloadOnly.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            btnDownloadOnly.Cursor = Cursors.Hand;
            btnDownloadOnly.Click += delegate { StartBatch(true); };

            btnRow.Controls.Add(btnInstallSelected, 0, 0);
            btnRow.Controls.Add(btnDownloadOnly, 1, 0);

            bottomTbl.Controls.Add(lblSelectionSummary, 0, 0);
            bottomTbl.Controls.Add(progressBar, 0, 1);
            bottomTbl.Controls.Add(lblStatus, 0, 2);
            bottomTbl.Controls.Add(btnRow, 0, 3);

            bottom.Controls.Add(bottomTbl);
            bottom.Controls.Add(topBorder);

            // Center 2x2 Category Grid
            Panel center = new Panel();
            center.Dock = DockStyle.Fill;
            center.Padding = new Padding(18, 4, 18, 10);

            TableLayoutPanel grid = new TableLayoutPanel();
            grid.Dock = DockStyle.Fill;
            grid.ColumnCount = 2;
            grid.RowCount = 2;
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 53f));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 47f));

            GroupBox[] boxes = new GroupBox[]
            {
                CreateCategoryBox("1. Trình Duyệt && Nhắn Tin Văn Phòng"),
                CreateCategoryBox("2. Bộ Gõ Tiếng Việt && Giải Nén File"),
                CreateCategoryBox("3. Đọc, Chỉnh Sửa && Ký Số PDF"),
                CreateCategoryBox("4. Hỗ Trợ Điều Khiển Máy Từ Xa")
            };

            TableLayoutPanel[] boxTables = new TableLayoutPanel[4];
            for (int g = 0; g < 4; g++)
            {
                TableLayoutPanel tbl = new TableLayoutPanel();
                tbl.Dock = DockStyle.Fill;
                tbl.Padding = new Padding(8, 6, 8, 4);
                tbl.ColumnCount = 2;
                tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
                tbl.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 108f));
                boxes[g].Controls.Add(tbl);
                boxTables[g] = tbl;
            }

            int[] rowIdx = new int[] { 0, 0, 0, 0 };
            for (int i = 0; i < Catalog.Count; i++)
            {
                AppCatalogItem app = Catalog[i];
                TableLayoutPanel tbl = boxTables[app.GroupIndex];
                int r = rowIdx[app.GroupIndex]++;
                tbl.RowCount = r + 1;
                tbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 33f));

                CheckBox cb = new CheckBox();
                cb.UseMnemonic = false;
                cb.Text = " " + app.ShortTitle;
                cb.Dock = DockStyle.Fill;
                cb.Margin = new Padding(2, 2, 4, 2);
                cb.Cursor = Cursors.Hand;
                cb.CheckedChanged += delegate
                {
                    StyleAppRow(app);
                    UpdateSummaryLabel();
                };

                Label badge = new Label();
                badge.Text = "Chưa cài";
                badge.TextAlign = ContentAlignment.MiddleCenter;
                badge.Font = new Font("Segoe UI", 8.2f, FontStyle.Bold);
                badge.Dock = DockStyle.Fill;
                badge.Margin = new Padding(2, 5, 2, 5);

                app.UiCheck = cb;
                app.UiBadge = badge;
                tbl.Controls.Add(cb, 0, r);
                tbl.Controls.Add(badge, 1, r);
            }

            for (int g = 0; g < 4; g++)
            {
                TableLayoutPanel tbl = boxTables[g];
                tbl.RowCount = rowIdx[g] + 1;
                tbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            }

            grid.Controls.Add(boxes[0], 0, 0);
            grid.Controls.Add(boxes[1], 1, 0);
            grid.Controls.Add(boxes[2], 0, 1);
            grid.Controls.Add(boxes[3], 1, 1);
            center.Controls.Add(grid);

            this.Controls.Add(center);
            this.Controls.Add(presetBar);
            this.Controls.Add(header);
            this.Controls.Add(bottom);
            this.Controls.Add(footerBar);

            this.AutoScaleDimensions = new SizeF(96F, 96F);
            this.AutoScaleMode = AutoScaleMode.Dpi;
            this.ResumeLayout(false);
            this.PerformLayout();
        }

        private GroupBox CreateCategoryBox(string title)
        {
            GroupBox g = new GroupBox();
            g.Text = " " + title + " ";
            g.Dock = DockStyle.Fill;
            g.Margin = new Padding(5);
            g.BackColor = Color.White;
            g.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            g.ForeColor = Color.FromArgb(15, 23, 42);
            return g;
        }

        private Button CreateTopBtn(string text, int x, int y, int w, bool highlight)
        {
            Button b = new Button();
            b.Text = text;
            b.Font = new Font("Segoe UI", 8.8f, FontStyle.Bold);
            b.Location = new Point(x, y);
            b.Size = new Size(w, 32);
            b.FlatStyle = FlatStyle.Flat;
            b.Cursor = Cursors.Hand;
            if (highlight)
            {
                b.BackColor = Color.FromArgb(236, 253, 245);
                b.ForeColor = Color.FromArgb(4, 120, 87);
                b.FlatAppearance.BorderColor = Color.FromArgb(110, 231, 183);
            }
            else
            {
                b.BackColor = Color.White;
                b.ForeColor = Color.FromArgb(51, 65, 85);
                b.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            }
            return b;
        }

        private void RefreshInstalledBadges(bool autoSelectMissingCombo)
        {
            List<string> installedNames = CollectInstalledSoftwareNames();
            List<string> userDirs = GetLocalUserDirs();

            for (int i = 0; i < Catalog.Count; i++)
            {
                AppCatalogItem app = Catalog[i];
                app.InstalledOnPc = CheckIsAppInstalled(app, installedNames, userDirs);

                if (app.InstalledOnPc)
                {
                    app.UiBadge.Text = "✔ Đã có trên máy";
                    app.UiBadge.BackColor = Color.FromArgb(220, 252, 231);
                    app.UiBadge.ForeColor = Color.FromArgb(21, 128, 61);
                }
                else
                {
                    app.UiBadge.Text = "Chưa cài";
                    app.UiBadge.BackColor = Color.FromArgb(241, 245, 249);
                    app.UiBadge.ForeColor = Color.FromArgb(100, 116, 139);
                }

                if (autoSelectMissingCombo)
                {
                    app.UiCheck.Checked = (app.IsStandardCombo && !app.InstalledOnPc);
                }
                StyleAppRow(app);
            }
            UpdateSummaryLabel();
        }

        private void SelectSmartOfficeCombo()
        {
            for (int i = 0; i < Catalog.Count; i++)
            {
                Catalog[i].UiCheck.Checked = Catalog[i].IsStandardCombo && !Catalog[i].InstalledOnPc;
            }
            UpdateSummaryLabel();
        }

        private void SetAllChecks(bool state)
        {
            for (int i = 0; i < Catalog.Count; i++) Catalog[i].UiCheck.Checked = state;
            UpdateSummaryLabel();
        }

        private static void StyleAppRow(AppCatalogItem app)
        {
            if (app.UiCheck.Checked)
            {
                app.UiCheck.Font = new Font("Segoe UI", 9.3f, FontStyle.Bold);
                app.UiCheck.ForeColor = Color.FromArgb(5, 150, 105);
            }
            else
            {
                app.UiCheck.Font = new Font("Segoe UI", 9.1f, FontStyle.Regular);
                app.UiCheck.ForeColor = app.InstalledOnPc ? Color.FromArgb(30, 41, 59) : Color.FromArgb(71, 85, 105);
            }
        }

        private List<AppCatalogItem> GetCheckedItems()
        {
            List<AppCatalogItem> list = new List<AppCatalogItem>();
            for (int i = 0; i < Catalog.Count; i++) if (Catalog[i].UiCheck.Checked) list.Add(Catalog[i]);
            return list;
        }

        private void UpdateSummaryLabel()
        {
            List<AppCatalogItem> sel = GetCheckedItems();
            if (sel.Count == 0)
            {
                lblSelectionSummary.Text = "» Chưa chọn phần mềm nào (Tích vào các ô bên trên để chọn cài đặt).";
                lblSelectionSummary.ForeColor = Color.FromArgb(100, 116, 139);
            }
            else
            {
                List<string> names = new List<string>();
                for (int i = 0; i < sel.Count; i++) names.Add(sel[i].ShortTitle.Split('(')[0].Trim());
                lblSelectionSummary.Text = string.Format("» Sẽ thực hiện ({0} phần mềm): {1}", sel.Count, string.Join("  +  ", names.ToArray()));
                lblSelectionSummary.ForeColor = Color.FromArgb(5, 150, 105);
            }
        }

        private void StartBatch(bool downloadOnly)
        {
            if (isBusy) return;
            List<AppCatalogItem> selected = GetCheckedItems();
            if (selected.Count == 0)
            {
                MessageBox.Show(this, "Vui lòng tích chọn ít nhất 1 phần mềm cần tải/cài đặt!", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string saveDir = GetLocalDownloadDir();
            List<string> lines = new List<string>();
            for (int i = 0; i < selected.Count; i++) lines.Add("• " + selected[i].ShortTitle);

            string msg = string.Format("Xác nhận {0} cho {1} phần mềm sau:\n\n{2}\n\nThư mục lưu bộ cài cục bộ: {3}",
                downloadOnly ? "TẢI BỘ CÀI GỐC LƯU VÀO MÁY" : "TẢI & CÀI ĐẶT TỰ ĐỘNG",
                selected.Count, string.Join("\n", lines.ToArray()), saveDir);

            if (MessageBox.Show(this, msg, "Xác nhận Thực hiện [Yes / No]", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            isBusy = true;
            btnInstallSelected.Enabled = false;
            btnDownloadOnly.Enabled = false;
            progressBar.Value = 0;

            bool diffDesktopUser = !string.IsNullOrEmpty(DesktopAccount) && !string.Equals(AdminAccount, DesktopAccount, StringComparison.OrdinalIgnoreCase);

            Thread t = new Thread(delegate()
            {
                int ok = 0, fail = 0;
                if (!Directory.Exists(saveDir)) Directory.CreateDirectory(saveDir);

                for (int i = 0; i < selected.Count; i++)
                {
                    AppCatalogItem app = selected[i];
                    string prefix = string.Format("[{0}/{1}] {2}", i + 1, selected.Count, app.ShortTitle);

                    try
                    {
                        SetProgress((i * 100) / selected.Count, prefix + " — Đang lấy link tải chính hãng...");
                        string url = ResolveUrl(app);
                        string pkgPath = Path.Combine(saveDir, app.FileName);

                        DownloadWithProgress(url, pkgPath, i, selected.Count, prefix);

                        if (downloadOnly)
                        {
                            ok++;
                        }
                        else
                        {
                            SetProgress(((i * 100) + 80) / selected.Count, prefix + " — Đang cài đặt tự động...");
                            if (InstallOne(app, pkgPath, diffDesktopUser)) ok++;
                            else fail++;
                        }
                    }
                    catch
                    {
                        fail++;
                    }
                }

                SafeUi(delegate
                {
                    progressBar.Value = 100;
                    RefreshInstalledBadges(false);
                    isBusy = false;
                    btnInstallSelected.Enabled = true;
                    btnDownloadOnly.Enabled = true;
                    lblStatus.Text = string.Format("Hoàn tất! Thành công {0}/{1} phần mềm. Các bộ cài gốc lưu tại: {2}", ok, selected.Count, saveDir);

                    MessageBox.Show(this,
                        string.Format("ĐÃ HOÀN TẤT ({0}/{1} phần mềm thành công)!\n\nThư mục lưu bộ cài gốc:\n{2}", ok, selected.Count, saveDir),
                        "Kết quả cài đặt", MessageBoxButtons.OK, fail == 0 ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
                });
            });
            t.IsBackground = true;
            t.Start();
        }

        private void DownloadWithProgress(string url, string dst, int itemIdx, int itemTotal, string prefix)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";
            req.AllowAutoRedirect = true;
            req.Timeout = 30000;

            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (Stream net = resp.GetResponseStream())
            using (FileStream fs = new FileStream(dst, FileMode.Create, FileAccess.Write))
            {
                long total = resp.ContentLength;
                byte[] buf = new byte[32768];
                long sum = 0; int r;
                while ((r = net.Read(buf, 0, buf.Length)) > 0)
                {
                    fs.Write(buf, 0, r);
                    sum += r;
                    if (total > 0)
                    {
                        int subPct = (int)(sum * 75 / total);
                        int overall = ((itemIdx * 100) + subPct) / itemTotal;
                        SetProgress(overall, string.Format("{0} — Đang tải: {1:0.0} / {2:0.0} MB ({3}%)",
                            prefix, sum / 1048576.0, total / 1048576.0, (int)(sum * 100 / total)));
                    }
                }
            }
        }

        private static bool InstallOne(AppCatalogItem app, string pkgPath, bool diffDesktopUser)
        {
            if (app.Kind == InstallKind.MsiSilent)
            {
                int c = RunWait("msiexec.exe", "/i \"" + pkgPath + "\" /qn /norestart");
                return c == 0 || c == 3010;
            }
            if (app.Kind == InstallKind.ExeSilent)
            {
                int c = RunWait(pkgPath, app.SilentArgs);
                return c == 0 || c == 3010;
            }
            if (app.Kind == InstallKind.PerUserDesktopApp)
            {
                if (diffDesktopUser)
                {
                    Process.Start("explorer.exe", "\"" + pkgPath + "\"");
                    return true;
                }
                int c = RunWait(pkgPath, app.SilentArgs);
                if (c != 0) Process.Start(pkgPath);
                return true;
            }
            if (app.Kind == InstallKind.ZipPortableToProgramFiles)
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), app.PortableFolderName);
                if (Directory.Exists(dir)) { try { Directory.Delete(dir, true); } catch { } }
                Directory.CreateDirectory(dir);
                ZipFile.ExtractToDirectory(pkgPath, dir);

                string[] exes = Directory.GetFiles(dir, "*.exe", SearchOption.AllDirectories);
                string targetExe = exes.Length > 0 ? exes[0] : null;
                for (int i = 0; i < exes.Length; i++)
                    if (string.Equals(Path.GetFileName(exes[i]), app.PortableMainExePattern, StringComparison.OrdinalIgnoreCase)) targetExe = exes[i];

                if (!string.IsNullOrEmpty(targetExe))
                {
                    string desk = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
                    if (!string.IsNullOrEmpty(desk) && Directory.Exists(desk))
                        CreateShortcut(Path.Combine(desk, app.ShortcutName + ".lnk"), targetExe, Path.GetDirectoryName(targetExe), app.ShortTitle);
                    return true;
                }
            }
            return false;
        }

        private static string ResolveUrl(AppCatalogItem app)
        {
            if (!string.IsNullOrEmpty(app.ScrapePageUrl) && !string.IsNullOrEmpty(app.ScrapeRegex))
            {
                try
                {
                    HttpWebRequest req = (HttpWebRequest)WebRequest.Create(app.ScrapePageUrl);
                    req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) RoyalIT/3.0";
                    req.Timeout = 8000;
                    using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                    using (StreamReader sr = new StreamReader(resp.GetResponseStream()))
                    {
                        Match m = Regex.Match(sr.ReadToEnd(), app.ScrapeRegex, RegexOptions.IgnoreCase);
                        if (m.Success)
                        {
                            string v = m.Value;
                            return (!string.IsNullOrEmpty(app.ScrapePrefix) && v.StartsWith("/", StringComparison.Ordinal)) ? app.ScrapePrefix + v : v;
                        }
                    }
                }
                catch { }
            }
            return app.FallbackUrl;
        }

        private static bool CheckIsAppInstalled(AppCatalogItem app, List<string> regDisplayNames, List<string> userDirs)
        {
            if (app.DetectPaths != null)
            {
                for (int i = 0; i < app.DetectPaths.Length; i++)
                {
                    string p = app.DetectPaths[i];
                    if (p.IndexOf(':') == 1)
                    {
                        if (File.Exists(p)) return true;
                    }
                    else
                    {
                        for (int u = 0; u < userDirs.Count; u++)
                            if (File.Exists(Path.Combine(userDirs[u], p))) return true;
                    }
                }
            }

            if (!string.IsNullOrEmpty(app.DetectKeyword))
            {
                for (int i = 0; i < regDisplayNames.Count; i++)
                {
                    if (regDisplayNames[i].IndexOf(app.DetectKeyword, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                }
            }
            return false;
        }

        private static List<string> CollectInstalledSoftwareNames()
        {
            List<string> names = new List<string>();
            ReadUninstallBranch(names, Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall");
            ReadUninstallBranch(names, Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall");
            try
            {
                foreach (string sid in Registry.Users.GetSubKeyNames())
                {
                    if (sid.StartsWith("S-1-5-21-", StringComparison.OrdinalIgnoreCase) && !sid.EndsWith("_Classes", StringComparison.OrdinalIgnoreCase))
                        ReadUninstallBranch(names, Registry.Users, sid + @"\Software\Microsoft\Windows\CurrentVersion\Uninstall");
                }
            }
            catch { }
            return names;
        }

        private static void ReadUninstallBranch(List<string> names, RegistryKey root, string sub)
        {
            try
            {
                using (RegistryKey k = root.OpenSubKey(sub, false))
                {
                    if (k == null) return;
                    foreach (string s in k.GetSubKeyNames())
                    {
                        using (RegistryKey sk = k.OpenSubKey(s, false))
                        {
                            if (sk == null) continue;
                            string dn = Convert.ToString(sk.GetValue("DisplayName", ""));
                            if (!string.IsNullOrEmpty(dn)) names.Add(dn);
                        }
                    }
                }
            }
            catch { }
        }

        private static List<string> GetLocalUserDirs()
        {
            List<string> dirs = new List<string>();
            try
            {
                string users = Path.Combine(Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)), "Users");
                if (Directory.Exists(users)) dirs.AddRange(Directory.GetDirectories(users));
            }
            catch { }
            return dirs;
        }

        private static void CreateShortcut(string lnk, string exe, string workDir, string desc)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                object sh = Activator.CreateInstance(t);
                object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, sh, new object[] { lnk });
                Type st = sc.GetType();
                st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { exe });
                st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { workDir });
                st.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { desc });
                st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
            }
            catch { }
        }

        private static int RunWait(string fn, string args)
        {
            ProcessStartInfo psi = new ProcessStartInfo(fn, args);
            psi.UseShellExecute = false;
            using (Process p = Process.Start(psi)) { p.WaitForExit(); return p.ExitCode; }
        }

        private static string GetLocalDownloadDir()
        {
            string pub = Environment.GetEnvironmentVariable("PUBLIC");
            if (!string.IsNullOrEmpty(pub))
            {
                string r = Path.GetPathRoot(pub);
                if (!string.IsNullOrEmpty(r) && NativeMethods.GetDriveTypeW(r) == NativeMethods.DRIVE_FIXED)
                    return Path.Combine(Path.Combine(pub, "Downloads"), "RoyalIT_Apps");
            }
            return @"C:\RoyalIT_Apps";
        }

        private void SetProgress(int pct, string text)
        {
            SafeUi(delegate { progressBar.Value = Math.Min(Math.Max(pct, 0), 100); lblStatus.Text = text; });
        }

        private void SafeUi(MethodInvoker a)
        {
            if (this.IsDisposed || !this.IsHandleCreated) return;
            try { if (this.InvokeRequired) this.BeginInvoke(a); else a(); } catch { }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            try { NativeMethods.SetProcessDPIAware(); } catch { }
            try { ServicePointManager.SecurityProtocol = ServicePointManager.SecurityProtocol | (SecurityProtocolType)3072; } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool allowTest = HasArg(args, "--allow-non-admin-test");
            bool headlessTest = HasArg(args, "--headless-test");

            string adminAcc;
            bool isAdmin = CheckAdmin(out adminAcc);
            if (!isAdmin && !allowTest)
            {
                if (!TryRelaunchAdmin(args))
                {
                    MessageBox.Show("Công cụ yêu cầu chạy bằng quyền Administrator / Domain Admin!",
                        "OfficeAppsInstaller - Yêu cầu quyền Admin", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
                return 0;
            }

            string deskAcc = GetDesktopUser();
            if (headlessTest)
            {
                using (AppsForm f = new AppsForm(adminAcc, deskAcc))
                {
                    f.PerformLayout();
                    Rectangle insR = GetBoundsInForm(f, f.DebugInstallButton);
                    Rectangle dlR = GetBoundsInForm(f, f.DebugDownloadButton);
                    Rectangle bdgR = GetBoundsInForm(f, f.DebugFirstBadge);
                    bool insOk = insR.Left >= 0 && insR.Right <= f.ClientSize.Width && insR.Width >= 280;
                    bool dlOk = dlR.Left >= 0 && dlR.Right <= f.ClientSize.Width && dlR.Width >= 200;
                    bool bdgOk = bdgR.Left >= 0 && bdgR.Right <= f.ClientSize.Width && bdgR.Width >= 90;
                    bool footOk = f.DebugFooterBar.Bottom == f.ClientSize.Height && f.DebugFooterLabel.Text.Contains("2027 Nguyễn Duy Khánh");
                    Console.WriteLine(string.Format("OfficeAppsInstaller GUI v3.1 OK | Form={0}x{1} | Badge1=({2},{3},{4}x{5}) | Install=({6},{7},{8}x{9}) | FooterY={10}..{11}",
                        f.ClientSize.Width, f.ClientSize.Height,
                        bdgR.X, bdgR.Y, bdgR.Width, bdgR.Height,
                        insR.X, insR.Y, insR.Width, insR.Height,
                        f.DebugFooterBar.Top, f.DebugFooterBar.Bottom));
                    if (!insOk || !dlOk || !bdgOk || !footOk) return 2;
                }
                return 0;
            }

            Application.Run(new AppsForm(adminAcc, deskAcc));
            return 0;
        }

        private static Rectangle GetBoundsInForm(Form root, Control c)
        {
            int x = 0, y = 0;
            for (Control cur = c; cur != null && cur != root; cur = cur.Parent) { x += cur.Left; y += cur.Top; }
            return new Rectangle(x, y, c.Width, c.Height);
        }

        private static string GetDesktopUser()
        {
            try
            {
                Process[] exps = Process.GetProcessesByName("explorer");
                for (int i = 0; i < exps.Length; i++)
                {
                    IntPtr hTok = IntPtr.Zero;
                    try
                    {
                        if (NativeMethods.OpenProcessToken(exps[i].Handle, NativeMethods.TOKEN_QUERY, out hTok))
                        {
                            using (WindowsIdentity id = new WindowsIdentity(hTok))
                                if (!string.IsNullOrEmpty(id.Name)) return id.Name;
                        }
                    }
                    catch { }
                    finally
                    {
                        if (hTok != IntPtr.Zero) NativeMethods.CloseHandle(hTok);
                        try { exps[i].Dispose(); } catch { }
                    }
                }
            }
            catch { }
            return string.Empty;
        }

        private static bool CheckAdmin(out string name)
        {
            name = "Unknown";
            try { using (WindowsIdentity id = WindowsIdentity.GetCurrent()) { name = id.Name; return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); } }
            catch { return false; }
        }

        private static bool TryRelaunchAdmin(string[] args)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(Process.GetCurrentProcess().MainModule.FileName, args != null ? string.Join(" ", args) : "");
                psi.UseShellExecute = true; psi.Verb = "runas";
                Process.Start(psi);
                return true;
            }
            catch { return false; }
        }

        private static bool HasArg(string[] args, string flag)
        {
            if (args == null) return false;
            for (int i = 0; i < args.Length; i++) if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }
}
