using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace OfficeDeployer
{
    internal sealed class OfficeLine
    {
        public string DisplayName;
        public string SuiteProductId;
        public string Channel;
        public string VisioProductId;
        public string ProjectProductId;
        public bool HasPublisher;
        public bool StandaloneVisioProjectOnly;

        public OfficeLine(string displayName, string suiteId, string channel, string visioId, string projectId, bool hasPublisher, bool standaloneOnly)
        {
            DisplayName = displayName;
            SuiteProductId = suiteId;
            Channel = channel;
            VisioProductId = visioId;
            ProjectProductId = projectId;
            HasPublisher = hasPublisher;
            StandaloneVisioProjectOnly = standaloneOnly;
        }

        public override string ToString() { return DisplayName; }
    }

    internal static class NativeMethods
    {
        public const uint DRIVE_FIXED = 3;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern uint GetDriveTypeW(string lpRootPathName);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetProcessDPIAware();
    }

    internal sealed class OfficeForm : Form
    {
        private const string FallbackOdtUrl = "https://download.microsoft.com/download/6c1eeb25-cf8b-41d9-8d0d-cc1dbc032140/officedeploymenttool_20527-20150.exe";
        private const string OdtDetailsPage = "https://www.microsoft.com/en-us/download/details.aspx?id=49117";

        private static readonly OfficeLine[] Lines = new OfficeLine[]
        {
            new OfficeLine("Office LTSC 2024 Professional Plus (Mới nhất)", "ProPlus2024Volume", "PerpetualVL2024", "VisioPro2024Volume", "ProjectPro2024Volume", false, false),
            new OfficeLine("Office LTSC 2021 Professional Plus (Ổn định, phổ biến nhất)", "ProPlus2021Volume", "PerpetualVL2021", "VisioPro2021Volume", "ProjectPro2021Volume", true, false),
            new OfficeLine("Microsoft 365 Apps for Enterprise (Doanh nghiệp)", "O365ProPlusRetail", "Current", "VisioProRetail", "ProjectProRetail", false, false),
            new OfficeLine("Microsoft 365 Apps for Business (Văn phòng)", "O365BusinessRetail", "Current", "VisioProRetail", "ProjectProRetail", false, false),
            new OfficeLine("Office 2019 Professional Plus", "ProPlus2019Volume", "PerpetualVL2019", "VisioPro2019Volume", "ProjectPro2019Volume", true, false),
            new OfficeLine("Chỉ cài thêm lẻ Visio / Project 2024 (cho máy đã có Office)", null, "PerpetualVL2024", "VisioPro2024Volume", "ProjectPro2024Volume", false, true),
            new OfficeLine("Chỉ cài thêm lẻ Visio / Project 2021 (cho máy đã có Office)", null, "PerpetualVL2021", "VisioPro2021Volume", "ProjectPro2021Volume", false, true)
        };

        private readonly string AdminAccount;
        private ComboBox cboEdition;
        private ComboBox cboArch;
        private ComboBox cboLang;

        private CheckBox cbWord, cbExcel, cbPowerPoint;
        private CheckBox cbOutlook, cbOneNote, cbAccess, cbOneDrive, cbTeams, cbPublisher, cbLync;
        private CheckBox cbVisio, cbProject;
        private Label lblDedicatedIds;
        private Label lblSummary;
        private Label lblStatus;
        private ProgressBar progressBar;
        private Button btnInstallNow;
        private Button btnDownloadOffline;
        private Button btnUninstallOld;
        private Button btnViewXml;
        private Panel footerBar;
        private Label lblFooter;
        private bool isBusy = false;

        public Button DebugViewXmlButton { get { return btnViewXml; } }
        public Button DebugInstallButton { get { return btnInstallNow; } }
        public Button DebugOfflineButton { get { return btnDownloadOffline; } }
        public Button DebugUninstallButton { get { return btnUninstallOld; } }
        public Panel DebugFooterBar { get { return footerBar; } }
        public Label DebugFooterLabel { get { return lblFooter; } }

        public OfficeForm(string adminAcc)
        {
            AdminAccount = adminAcc;
            BuildUi();
            ApplyEditionRules();
        }

        private void BuildUi()
        {
            this.SuspendLayout();
            this.Text = "OfficeDeployer — Cài Đặt Bộ Microsoft Office Chính Gốc (Administrator)";
            this.Size = new Size(960, 710);
            this.MinimumSize = new Size(900, 660);
            this.StartPosition = FormStartPosition.CenterScreen;
            this.BackColor = Color.FromArgb(244, 246, 250);
            this.Font = new Font("Segoe UI", 9.5f);

            // Header
            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 76;
            header.BackColor = Color.FromArgb(15, 23, 42);
            header.Padding = new Padding(20, 10, 20, 8);

            Label lblTitle = new Label();
            lblTitle.UseMnemonic = false;
            lblTitle.Text = "CÀI ĐẶT BỘ MICROSOFT OFFICE CHÍNH GỐC (3 NHÓM & VISIO / PROJECT)";
            lblTitle.Font = new Font("Segoe UI", 13.5f, FontStyle.Bold);
            lblTitle.ForeColor = Color.White;
            lblTitle.Dock = DockStyle.Top;
            lblTitle.Height = 30;

            Label lblInstalled = new Label();
            lblInstalled.UseMnemonic = false;
            lblInstalled.Text = "★ Office hiện có trên máy: " + DetectInstalledOffice() + "   •   Nguồn tải: 100% CDN Chính Chủ Microsoft";
            lblInstalled.Font = new Font("Segoe UI", 9f, FontStyle.Regular);
            lblInstalled.ForeColor = Color.FromArgb(251, 191, 36);
            lblInstalled.Dock = DockStyle.Fill;
            lblInstalled.TextAlign = ContentAlignment.MiddleLeft;

            header.Controls.Add(lblInstalled);
            header.Controls.Add(lblTitle);

            // Exclusive Copyright Footer Strip (Chân trang bản quyền)
            footerBar = new Panel();
            footerBar.Dock = DockStyle.Bottom;
            footerBar.Height = 32;
            footerBar.BackColor = Color.FromArgb(15, 23, 42);

            Panel footerAccent = new Panel();
            footerAccent.Dock = DockStyle.Top;
            footerAccent.Height = 2;
            footerAccent.BackColor = Color.FromArgb(245, 158, 11);

            lblFooter = new Label();
            lblFooter.UseMnemonic = false;
            lblFooter.Dock = DockStyle.Fill;
            lblFooter.TextAlign = ContentAlignment.MiddleCenter;
            lblFooter.Text = "© 2027 Nguyễn Duy Khánh. All rights reserved.";
            lblFooter.Font = new Font("Segoe UI", 8.8f, FontStyle.Regular);
            lblFooter.ForeColor = Color.FromArgb(226, 232, 240);
            footerBar.Controls.Add(lblFooter);
            footerBar.Controls.Add(footerAccent);

            // Top Config Card (Edition, Arch, Language + Quick Presets)
            Panel configPanel = new Panel();
            configPanel.Dock = DockStyle.Top;
            configPanel.Height = 114;
            configPanel.Padding = new Padding(18, 12, 18, 6);

            Panel configCard = new Panel();
            configCard.Dock = DockStyle.Fill;
            configCard.BackColor = Color.White;
            configCard.BorderStyle = BorderStyle.FixedSingle;

            Label l1 = new Label { Text = "Phiên bản Office:", Font = new Font("Segoe UI", 9f, FontStyle.Bold), Location = new Point(14, 15), AutoSize = true };
            cboEdition = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Font = new Font("Segoe UI", 9.5f), Location = new Point(126, 11), Width = 345 };
            for (int i = 0; i < Lines.Length; i++) cboEdition.Items.Add(Lines[i]);
            cboEdition.SelectedIndex = 0;
            cboEdition.SelectedIndexChanged += delegate { ApplyEditionRules(); };

            Label l2 = new Label { Text = "Kiến trúc:", Font = new Font("Segoe UI", 9f, FontStyle.Bold), Location = new Point(488, 15), AutoSize = true };
            cboArch = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Font = new Font("Segoe UI", 9.5f), Location = new Point(558, 11), Width = 115 };
            cboArch.Items.Add("64-bit");
            cboArch.Items.Add("32-bit");
            cboArch.SelectedIndex = 0;
            cboArch.SelectedIndexChanged += delegate { UpdateSummaryText(); };

            Label l3 = new Label { Text = "Ngôn ngữ:", Font = new Font("Segoe UI", 9f, FontStyle.Bold), Location = new Point(688, 15), AutoSize = true };
            cboLang = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Font = new Font("Segoe UI", 9.5f), Location = new Point(762, 11), Width = 122 };
            cboLang.Items.Add("Tiếng Anh");
            cboLang.Items.Add("Tiếng Việt");
            cboLang.Items.Add("Anh + Việt");
            cboLang.SelectedIndex = 0;
            cboLang.SelectedIndexChanged += delegate { UpdateSummaryText(); };

            // Quick Preset Row inside Config Card
            Label lPreset = new Label { Text = "Chọn nhanh:", Font = new Font("Segoe UI", 8.8f, FontStyle.Bold), ForeColor = Color.FromArgb(100, 116, 139), Location = new Point(14, 58), AutoSize = true };

            Button pCore = CreatePillButton("★ Chuẩn Văn phòng (Word, Excel, PPT)", 105, 52, 240);
            pCore.Click += delegate { SetPreset(true, false, false, false); };

            Button pMail = CreatePillButton("+ Văn phòng & Outlook", 353, 52, 175);
            pMail.Click += delegate { SetPreset(true, true, false, false); };

            Button pFull = CreatePillButton("+ Trọn bộ Office", 536, 52, 135);
            pFull.Click += delegate { SetPreset(true, true, true, false); };

            Button pAll = CreatePillButton("+ Kèm cả Visio & Project", 679, 52, 175);
            pAll.Click += delegate { SetPreset(true, true, false, true); };

            configCard.Controls.AddRange(new Control[] { l1, cboEdition, l2, cboArch, l3, cboLang, lPreset, pCore, pMail, pFull, pAll });
            configPanel.Controls.Add(configCard);

            // Bottom Action Bar (100% Dock + TableLayoutPanel so no button clips off-screen)
            Panel bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = 138;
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
            bottomTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 28f));
            bottomTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 20f));
            bottomTbl.RowStyles.Add(new RowStyle(SizeType.Absolute, 23f));
            bottomTbl.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            TableLayoutPanel summaryRow = new TableLayoutPanel();
            summaryRow.Dock = DockStyle.Fill;
            summaryRow.ColumnCount = 2;
            summaryRow.RowCount = 1;
            summaryRow.Margin = new Padding(0);
            summaryRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            summaryRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130f));
            summaryRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            lblSummary = new Label();
            lblSummary.UseMnemonic = false;
            lblSummary.Text = "» Sẽ cài đặt: ...";
            lblSummary.Font = new Font("Segoe UI", 9.6f, FontStyle.Bold);
            lblSummary.ForeColor = Color.FromArgb(5, 150, 105);
            lblSummary.Dock = DockStyle.Fill;
            lblSummary.TextAlign = ContentAlignment.MiddleLeft;

            btnViewXml = new Button();
            btnViewXml.UseMnemonic = false;
            btnViewXml.Text = "Xem mã XML";
            btnViewXml.Font = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            btnViewXml.Dock = DockStyle.Fill;
            btnViewXml.Margin = new Padding(6, 1, 0, 1);
            btnViewXml.FlatStyle = FlatStyle.Flat;
            btnViewXml.BackColor = Color.FromArgb(241, 245, 249);
            btnViewXml.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            btnViewXml.Cursor = Cursors.Hand;
            btnViewXml.Click += OnPreviewXmlClicked;

            summaryRow.Controls.Add(lblSummary, 0, 0);
            summaryRow.Controls.Add(btnViewXml, 1, 0);

            progressBar = new ProgressBar();
            progressBar.Dock = DockStyle.Fill;
            progressBar.Margin = new Padding(0, 2, 0, 2);

            lblStatus = new Label();
            lblStatus.UseMnemonic = false;
            lblStatus.Text = "Tích chọn các phần mềm cần cài đặt ở 3 cột phía trên rồi bấm nút [Tải & Cài Đặt Trực Tiếp].";
            lblStatus.Font = new Font("Segoe UI", 8.8f);
            lblStatus.ForeColor = Color.FromArgb(71, 85, 105);
            lblStatus.Dock = DockStyle.Fill;
            lblStatus.TextAlign = ContentAlignment.MiddleLeft;

            TableLayoutPanel btnRow = new TableLayoutPanel();
            btnRow.Dock = DockStyle.Fill;
            btnRow.ColumnCount = 3;
            btnRow.RowCount = 1;
            btnRow.Margin = new Padding(0, 2, 0, 0);
            btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43f));
            btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34f));
            btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 23f));
            btnRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            btnInstallNow = new Button();
            btnInstallNow.UseMnemonic = false;
            btnInstallNow.Text = "▶  TẢI & CÀI ĐẶT TRỰC TIẾP LÊN MÁY";
            btnInstallNow.Font = new Font("Segoe UI", 10.2f, FontStyle.Bold);
            btnInstallNow.Dock = DockStyle.Fill;
            btnInstallNow.Margin = new Padding(0, 2, 6, 0);
            btnInstallNow.FlatStyle = FlatStyle.Flat;
            btnInstallNow.BackColor = Color.FromArgb(16, 185, 129);
            btnInstallNow.ForeColor = Color.White;
            btnInstallNow.FlatAppearance.BorderSize = 0;
            btnInstallNow.Cursor = Cursors.Hand;
            btnInstallNow.Click += delegate { StartDeploy(false); };

            btnDownloadOffline = new Button();
            btnDownloadOffline.UseMnemonic = false;
            btnDownloadOffline.Text = "⬇  Tải bộ cài Offline ra ổ cứng / USB";
            btnDownloadOffline.Font = new Font("Segoe UI", 9.3f, FontStyle.Bold);
            btnDownloadOffline.Dock = DockStyle.Fill;
            btnDownloadOffline.Margin = new Padding(6, 2, 6, 0);
            btnDownloadOffline.FlatStyle = FlatStyle.Flat;
            btnDownloadOffline.BackColor = Color.FromArgb(224, 242, 254);
            btnDownloadOffline.ForeColor = Color.FromArgb(3, 105, 161);
            btnDownloadOffline.FlatAppearance.BorderColor = Color.FromArgb(125, 211, 252);
            btnDownloadOffline.Cursor = Cursors.Hand;
            btnDownloadOffline.Click += delegate { StartDeploy(true); };

            btnUninstallOld = new Button();
            btnUninstallOld.UseMnemonic = false;
            btnUninstallOld.Text = "✕  Gỡ sạch Office cũ";
            btnUninstallOld.Font = new Font("Segoe UI", 9f, FontStyle.Bold);
            btnUninstallOld.Dock = DockStyle.Fill;
            btnUninstallOld.Margin = new Padding(6, 2, 0, 0);
            btnUninstallOld.FlatStyle = FlatStyle.Flat;
            btnUninstallOld.BackColor = Color.FromArgb(254, 242, 242);
            btnUninstallOld.ForeColor = Color.FromArgb(185, 28, 28);
            btnUninstallOld.FlatAppearance.BorderColor = Color.FromArgb(252, 165, 165);
            btnUninstallOld.Cursor = Cursors.Hand;
            btnUninstallOld.Click += OnUninstallAllClicked;

            btnRow.Controls.Add(btnInstallNow, 0, 0);
            btnRow.Controls.Add(btnDownloadOffline, 1, 0);
            btnRow.Controls.Add(btnUninstallOld, 2, 0);

            bottomTbl.Controls.Add(summaryRow, 0, 0);
            bottomTbl.Controls.Add(progressBar, 0, 1);
            bottomTbl.Controls.Add(lblStatus, 0, 2);
            bottomTbl.Controls.Add(btnRow, 0, 3);

            bottom.Controls.Add(bottomTbl);
            bottom.Controls.Add(topBorder);

            // Center 3-Column Visual Groups
            Panel center = new Panel();
            center.Dock = DockStyle.Fill;
            center.Padding = new Padding(18, 6, 18, 10);

            TableLayoutPanel cols = new TableLayoutPanel();
            cols.Dock = DockStyle.Fill;
            cols.ColumnCount = 3;
            cols.RowCount = 1;
            cols.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 31f));
            cols.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36f));
            cols.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33f));
            cols.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

            // Group 1 Card
            GroupBox grp1 = CreateGroupCard("1. Nhóm Cốt Lõi (Phổ biến nhất)");
            cbWord = AddAppCheck(grp1, "Word  —  Soạn thảo văn bản", 34, true);
            cbExcel = AddAppCheck(grp1, "Excel  —  Bảng tính, số liệu", 74, true);
            cbPowerPoint = AddAppCheck(grp1, "PowerPoint  —  Thuyết trình", 114, true);

            Label tip1 = new Label();
            tip1.UseMnemonic = false;
            tip1.Text = "★ Mặc định tích sẵn 3 phần mềm văn phòng thiết yếu nhất giúp cài nhanh và nhẹ ổ cứng.";
            tip1.Font = new Font("Segoe UI", 8.5f);
            tip1.ForeColor = Color.FromArgb(100, 116, 139);
            tip1.Location = new Point(16, 168);
            tip1.Size = new Size(235, 60);
            grp1.Controls.Add(tip1);

            // Group 2 Card
            GroupBox grp2 = CreateGroupCard("2. Nhóm Mở Rộng (Tích thêm nếu cần)");
            cbOutlook   = AddAppCheck(grp2, "Outlook  —  Quản lý Email, Lịch", 30, false);
            cbOneNote   = AddAppCheck(grp2, "OneNote  —  Ghi chú điện tử", 61, false);
            cbAccess    = AddAppCheck(grp2, "Access  —  Cơ sở dữ liệu", 92, false);
            cbOneDrive  = AddAppCheck(grp2, "OneDrive  —  Lưu trữ đám mây", 123, false);
            cbTeams     = AddAppCheck(grp2, "Teams  —  Họp trực tuyến", 154, false);
            cbPublisher = AddAppCheck(grp2, "Publisher  —  Thiết kế ấn phẩm", 185, false);
            cbLync      = AddAppCheck(grp2, "Skype Business (Lync)", 216, false);

            // Group 3 Card
            GroupBox grp3 = CreateGroupCard("3. Nhóm Chuyên Dụng (Product riêng)");
            cbVisio   = AddAppCheck(grp3, "Visio Professional\n(Vẽ sơ đồ mạng, lưu đồ kỹ thuật)", 34, false);
            cbVisio.Height = 46;
            cbProject = AddAppCheck(grp3, "Project Professional\n(Quản lý dự án, biểu đồ Gantt)", 92, false);
            cbProject.Height = 46;

            lblDedicatedIds = new Label();
            lblDedicatedIds.Font = new Font("Segoe UI", 8.5f);
            lblDedicatedIds.ForeColor = Color.FromArgb(3, 105, 161);
            lblDedicatedIds.BackColor = Color.FromArgb(240, 249, 255);
            lblDedicatedIds.BorderStyle = BorderStyle.FixedSingle;
            lblDedicatedIds.Padding = new Padding(8);
            lblDedicatedIds.Location = new Point(16, 156);
            lblDedicatedIds.Size = new Size(255, 86);
            grp3.Controls.Add(lblDedicatedIds);

            cols.Controls.Add(grp1, 0, 0);
            cols.Controls.Add(grp2, 1, 0);
            cols.Controls.Add(grp3, 2, 0);
            center.Controls.Add(cols);

            this.Controls.Add(center);
            this.Controls.Add(configPanel);
            this.Controls.Add(header);
            this.Controls.Add(bottom);
            this.Controls.Add(footerBar);

            this.AutoScaleDimensions = new SizeF(96F, 96F);
            this.AutoScaleMode = AutoScaleMode.Dpi;
            this.ResumeLayout(false);
            this.PerformLayout();
        }

        private GroupBox CreateGroupCard(string title)
        {
            GroupBox g = new GroupBox();
            g.Text = " " + title + " ";
            g.Dock = DockStyle.Fill;
            g.Margin = new Padding(5, 2, 5, 2);
            g.BackColor = Color.White;
            g.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            g.ForeColor = Color.FromArgb(15, 23, 42);
            return g;
        }

        private CheckBox AddAppCheck(Control parent, string label, int top, bool defaultChecked)
        {
            CheckBox cb = new CheckBox();
            cb.UseMnemonic = false;
            cb.Text = " " + label;
            cb.Location = new Point(16, top);
            cb.Size = new Size(248, 26);
            cb.Checked = defaultChecked;
            cb.Cursor = Cursors.Hand;
            StyleCheckBox(cb);
            cb.CheckedChanged += delegate
            {
                StyleCheckBox(cb);
                UpdateSummaryText();
            };
            parent.Controls.Add(cb);
            return cb;
        }

        private Button CreatePillButton(string text, int x, int y, int w)
        {
            Button b = new Button();
            b.UseMnemonic = false;
            b.Text = text;
            b.Font = new Font("Segoe UI", 8.6f, FontStyle.Bold);
            b.Location = new Point(x, y);
            b.Size = new Size(w, 30);
            b.FlatStyle = FlatStyle.Flat;
            b.BackColor = Color.FromArgb(241, 245, 249);
            b.ForeColor = Color.FromArgb(30, 41, 59);
            b.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
            b.Cursor = Cursors.Hand;
            return b;
        }

        private static void StyleCheckBox(CheckBox cb)
        {
            if (!cb.Enabled)
            {
                cb.Font = new Font("Segoe UI", 9f, FontStyle.Strikeout);
                cb.ForeColor = Color.FromArgb(148, 163, 184);
            }
            else if (cb.Checked)
            {
                cb.Font = new Font("Segoe UI", 9.5f, FontStyle.Bold);
                cb.ForeColor = Color.FromArgb(5, 150, 105);
            }
            else
            {
                cb.Font = new Font("Segoe UI", 9.2f, FontStyle.Regular);
                cb.ForeColor = Color.FromArgb(71, 85, 105);
            }
        }

        private void ApplyEditionRules()
        {
            OfficeLine line = (OfficeLine)cboEdition.SelectedItem;
            bool suiteAvail = !line.StandaloneVisioProjectOnly;

            CheckBox[] suiteBoxes = new CheckBox[] { cbWord, cbExcel, cbPowerPoint, cbOutlook, cbOneNote, cbAccess, cbOneDrive, cbTeams, cbLync };
            for (int i = 0; i < suiteBoxes.Length; i++)
            {
                suiteBoxes[i].Enabled = suiteAvail;
                if (!suiteAvail) suiteBoxes[i].Checked = false;
                StyleCheckBox(suiteBoxes[i]);
            }

            if (suiteAvail && !cbWord.Checked && !cbExcel.Checked && !cbPowerPoint.Checked)
            {
                cbWord.Checked = true; cbExcel.Checked = true; cbPowerPoint.Checked = true;
            }

            cbPublisher.Enabled = suiteAvail && line.HasPublisher;
            if (!cbPublisher.Enabled) cbPublisher.Checked = false;
            cbPublisher.Text = line.HasPublisher ? " Publisher  —  Thiết kế ấn phẩm" : " Publisher  (Đã bỏ từ bản 2024)";
            StyleCheckBox(cbPublisher);

            if (line.StandaloneVisioProjectOnly && !cbVisio.Checked && !cbProject.Checked)
            {
                cbVisio.Checked = true;
            }

            lblDedicatedIds.Text = "Product ID tự động khai báo riêng:\n• Visio: " + line.VisioProductId + "\n• Project: " + line.ProjectProductId + "\n(Có thể tích cài chung hoặc cài lẻ)";
            UpdateSummaryText();
        }

        private void SetPreset(bool core, bool outlook, bool fullExtended, bool visioProject)
        {
            OfficeLine line = (OfficeLine)cboEdition.SelectedItem;
            if (!line.StandaloneVisioProjectOnly)
            {
                cbWord.Checked = core;
                cbExcel.Checked = core;
                cbPowerPoint.Checked = core;
                cbOutlook.Checked = outlook || fullExtended;
                cbOneNote.Checked = fullExtended;
                cbAccess.Checked = fullExtended;
                cbOneDrive.Checked = fullExtended;
                cbTeams.Checked = fullExtended;
                cbPublisher.Checked = fullExtended && line.HasPublisher;
                cbLync.Checked = fullExtended;
            }
            cbVisio.Checked = visioProject;
            cbProject.Checked = visioProject;
            UpdateSummaryText();
        }

        private List<string> GetSelectedAppNames()
        {
            List<string> names = new List<string>();
            if (cbWord.Enabled && cbWord.Checked) names.Add("Word");
            if (cbExcel.Enabled && cbExcel.Checked) names.Add("Excel");
            if (cbPowerPoint.Enabled && cbPowerPoint.Checked) names.Add("PowerPoint");
            if (cbOutlook.Enabled && cbOutlook.Checked) names.Add("Outlook");
            if (cbOneNote.Enabled && cbOneNote.Checked) names.Add("OneNote");
            if (cbAccess.Enabled && cbAccess.Checked) names.Add("Access");
            if (cbOneDrive.Enabled && cbOneDrive.Checked) names.Add("OneDrive");
            if (cbTeams.Enabled && cbTeams.Checked) names.Add("Teams");
            if (cbPublisher.Enabled && cbPublisher.Checked) names.Add("Publisher");
            if (cbLync.Enabled && cbLync.Checked) names.Add("Lync");
            if (cbVisio.Checked) names.Add("Visio Pro");
            if (cbProject.Checked) names.Add("Project Pro");
            return names;
        }

        private void UpdateSummaryText()
        {
            List<string> apps = GetSelectedAppNames();
            if (apps.Count == 0)
            {
                lblSummary.Text = "⚠️ Chưa chọn ứng dụng nào — Hãy tích chọn ít nhất 1 phần mềm!";
                lblSummary.ForeColor = Color.FromArgb(217, 119, 6);
            }
            else
            {
                lblSummary.Text = string.Format("» Sẽ cài ({0} phần mềm, {1}, {2}): {3}",
                    apps.Count, cboArch.SelectedItem, cboLang.SelectedItem, string.Join(" + ", apps.ToArray()));
                lblSummary.ForeColor = Color.FromArgb(5, 150, 105);
            }
        }

        private string BuildXml(string offlineSourceDir)
        {
            OfficeLine line = (OfficeLine)cboEdition.SelectedItem;
            string arch = cboArch.SelectedIndex == 1 ? "32" : "64";
            int langMode = cboLang.SelectedIndex + 1;

            bool hasSuite = (cbWord.Enabled && cbWord.Checked) || (cbExcel.Enabled && cbExcel.Checked) ||
                            (cbPowerPoint.Enabled && cbPowerPoint.Checked) || (cbOutlook.Enabled && cbOutlook.Checked) ||
                            (cbOneNote.Enabled && cbOneNote.Checked) || (cbAccess.Enabled && cbAccess.Checked) ||
                            (cbOneDrive.Enabled && cbOneDrive.Checked) || (cbTeams.Enabled && cbTeams.Checked) ||
                            (cbPublisher.Enabled && cbPublisher.Checked) || (cbLync.Enabled && cbLync.Checked);

            List<string> excludes = new List<string>();
            if (!cbWord.Checked) excludes.Add("Word");
            if (!cbExcel.Checked) excludes.Add("Excel");
            if (!cbPowerPoint.Checked) excludes.Add("PowerPoint");
            if (!cbOutlook.Checked) excludes.Add("Outlook");
            if (!cbOneNote.Checked) excludes.Add("OneNote");
            if (!cbAccess.Checked) excludes.Add("Access");
            if (!cbOneDrive.Checked) { excludes.Add("OneDrive"); excludes.Add("Groove"); }
            if (!cbTeams.Checked) excludes.Add("Teams");
            if (line.HasPublisher && !cbPublisher.Checked) excludes.Add("Publisher");
            if (!cbLync.Checked) excludes.Add("Lync");
            excludes.Add("Bing");

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("<Configuration>");
            if (!string.IsNullOrEmpty(offlineSourceDir))
                sb.AppendFormat("  <Add OfficeClientEdition=\"{0}\" Channel=\"{1}\" SourcePath=\"{2}\">", arch, line.Channel, EscapeXml(offlineSourceDir)).AppendLine();
            else
                sb.AppendFormat("  <Add OfficeClientEdition=\"{0}\" Channel=\"{1}\">", arch, line.Channel).AppendLine();

            if (hasSuite && !string.IsNullOrEmpty(line.SuiteProductId))
            {
                sb.AppendFormat("    <Product ID=\"{0}\">", line.SuiteProductId).AppendLine();
                AppendLang(sb, langMode);
                for (int i = 0; i < excludes.Count; i++) sb.AppendFormat("      <ExcludeApp ID=\"{0}\" />", excludes[i]).AppendLine();
                sb.AppendLine("    </Product>");
            }

            if (cbVisio.Checked)
            {
                sb.AppendFormat("    <Product ID=\"{0}\">", line.VisioProductId).AppendLine();
                AppendLang(sb, langMode);
                if (!cbOneDrive.Checked) { sb.AppendLine("      <ExcludeApp ID=\"OneDrive\" />"); sb.AppendLine("      <ExcludeApp ID=\"Groove\" />"); }
                sb.AppendLine("    </Product>");
            }

            if (cbProject.Checked)
            {
                sb.AppendFormat("    <Product ID=\"{0}\">", line.ProjectProductId).AppendLine();
                AppendLang(sb, langMode);
                if (!cbOneDrive.Checked) { sb.AppendLine("      <ExcludeApp ID=\"OneDrive\" />"); sb.AppendLine("      <ExcludeApp ID=\"Groove\" />"); }
                sb.AppendLine("    </Product>");
            }

            sb.AppendLine("  </Add>");
            sb.AppendLine("  <Updates Enabled=\"TRUE\" />");
            if (hasSuite && !line.StandaloneVisioProjectOnly) sb.AppendLine("  <RemoveMSI />");
            sb.AppendLine("  <Property Name=\"FORCEAPPSHUTDOWN\" Value=\"TRUE\" />");
            sb.AppendLine("  <Display Level=\"Full\" AcceptEULA=\"TRUE\" />");
            sb.AppendLine("</Configuration>");
            return sb.ToString();
        }

        private static void AppendLang(StringBuilder sb, int mode)
        {
            if (mode == 1 || mode == 3) sb.AppendLine("      <Language ID=\"en-us\" />");
            if (mode == 2 || mode == 3) sb.AppendLine("      <Language ID=\"vi-vn\" />");
        }

        private void OnPreviewXmlClicked(object sender, EventArgs e)
        {
            if (GetSelectedAppNames().Count == 0)
            {
                MessageBox.Show(this, "Vui lòng tích chọn ít nhất 1 phần mềm trước!", "Thông báo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            MessageBox.Show(this, BuildXml(null), "Cấu hình ODT configuration.xml sẽ chạy", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void StartDeploy(bool offlineOnly)
        {
            if (isBusy) return;
            List<string> apps = GetSelectedAppNames();
            if (apps.Count == 0)
            {
                MessageBox.Show(this, "Vui lòng tích chọn ít nhất 1 phần mềm cần cài!", "Chưa chọn phần mềm", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            OfficeLine line = (OfficeLine)cboEdition.SelectedItem;
            string offlineDir = null;

            if (offlineOnly)
            {
                using (FolderBrowserDialog fbd = new FolderBrowserDialog())
                {
                    fbd.Description = "Chọn thư mục trên ổ cứng máy để lưu bộ cài Office Offline:";
                    if (fbd.ShowDialog(this) != DialogResult.OK) return;
                    offlineDir = fbd.SelectedPath;
                }

                if (!IsLocalFixedPath(offlineDir))
                {
                    MessageBox.Show(this, "Chỉ cho phép lưu bộ cài trên ổ cứng vật lý của máy (không lưu trực tiếp lên File Server / ổ mạng)!",
                        "Chặn bảo vệ File Server", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
            }

            string xml = BuildXml(offlineDir);
            string confirmMsg = string.Format(
                "Xác nhận {0}:\n\n• Phiên bản: {1}\n• Kiến trúc & Ngôn ngữ: {2}, {3}\n• Các phần mềm được cài ({4}):\n  {5}",
                offlineOnly ? ("TẢI BỘ CÀI OFFLINE lưu vào:\n  " + offlineDir) : "TẢI & CÀI ĐẶT TRỰC TIẾP LÊN MÁY NÀY",
                line.DisplayName, cboArch.SelectedItem, cboLang.SelectedItem, apps.Count, string.Join(" + ", apps.ToArray()));

            if (MessageBox.Show(this, confirmMsg, "Xác nhận Cài đặt Microsoft Office [Yes / No]",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            SetBusy(true);
            string workDir = offlineOnly ? offlineDir : Path.Combine(GetLocalWorkRoot(), "ODT_Work");

            Thread t = new Thread(delegate()
            {
                try
                {
                    if (!Directory.Exists(workDir)) Directory.CreateDirectory(workDir);
                    string setupExe = EnsureOdtSetup(workDir);
                    string xmlPath = Path.Combine(workDir, "configuration.xml");
                    File.WriteAllText(xmlPath, xml, new UTF8Encoding(false));

                    if (offlineOnly)
                    {
                        SetUiProgress(50, "Đang tải trọn bộ gói Office Offline từ CDN Microsoft về " + workDir + " (vui lòng chờ)...", true);
                        int code = RunWait(setupExe, "/download \"" + xmlPath + "\"", workDir);
                        if (code == 0)
                        {
                            File.WriteAllText(Path.Combine(workDir, "Cai_Dat_Office_Offline.bat"),
                                "@echo off\r\nchcp 65001 >nul\r\necho Dang cai dat Microsoft Office Offline...\r\n\"%~dp0setup.exe\" /configure \"%~dp0configuration.xml\"\r\npause\r\n",
                                new UTF8Encoding(false));
                            FinishDeploy(true, "Đã tải xong bộ cài Office Offline tại:\n" + workDir + "\n\n(Đã tạo sẵn file Cai_Dat_Office_Offline.bat để bạn chép USB cài cho máy khác!)");
                        }
                        else FinishDeploy(false, "Tải bộ cài Offline kết thúc với mã lỗi: " + code);
                    }
                    else
                    {
                        SetUiProgress(65, "Đang chạy trình cài đặt chính chủ Microsoft Office (xem cửa sổ cài đặt màu cam của Microsoft)...", true);
                        int code = RunWait(setupExe, "/configure \"" + xmlPath + "\"", workDir);
                        if (code == 0) FinishDeploy(true, "Đã cài đặt thành công Microsoft Office:\n" + string.Join(" + ", apps.ToArray()));
                        else FinishDeploy(false, "Trình cài đặt trả về mã: " + code + "\n(Nếu máy vướng bản Office 32-bit/64-bit cũ, hãy bấm nút [Gỡ sạch Office cũ] trước).");
                    }
                }
                catch (Exception ex)
                {
                    FinishDeploy(false, "Lỗi thực thi: " + ex.Message);
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        private void OnUninstallAllClicked(object sender, EventArgs e)
        {
            if (isBusy) return;
            if (MessageBox.Show(this,
                "Bạn có chắc chắn muốn dùng công cụ chuẩn của Microsoft để GỠ SẠCH TOÀN BỘ các bản Microsoft Office cũ đang cài trên máy này không?",
                "Xác nhận Gỡ sạch Office cũ [Yes / No]", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes)
            {
                return;
            }

            SetBusy(true);
            string workDir = Path.Combine(GetLocalWorkRoot(), "ODT_Work");

            Thread t = new Thread(delegate()
            {
                try
                {
                    if (!Directory.Exists(workDir)) Directory.CreateDirectory(workDir);
                    string setupExe = EnsureOdtSetup(workDir);
                    string xmlPath = Path.Combine(workDir, "remove_all.xml");
                    File.WriteAllText(xmlPath,
                        "<Configuration>\r\n  <Remove All=\"TRUE\" />\r\n  <Display Level=\"Full\" AcceptEULA=\"TRUE\" />\r\n  <Property Name=\"FORCEAPPSHUTDOWN\" Value=\"TRUE\" />\r\n</Configuration>\r\n",
                        new UTF8Encoding(false));

                    SetUiProgress(60, "Đang gỡ cài đặt toàn bộ Microsoft Office trên máy...", true);
                    int code = RunWait(setupExe, "/configure \"" + xmlPath + "\"", workDir);
                    if (code == 0) FinishDeploy(true, "Đã gỡ sạch toàn bộ Microsoft Office cũ trên máy!");
                    else FinishDeploy(false, "Quá trình gỡ trả về mã: " + code);
                }
                catch (Exception ex)
                {
                    FinishDeploy(false, "Lỗi: " + ex.Message);
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        private string EnsureOdtSetup(string workDir)
        {
            string setupExe = Path.Combine(workDir, "setup.exe");
            if (File.Exists(setupExe)) return setupExe;

            SetUiProgress(15, "Đang lấy đường dẫn Office Deployment Tool (ODT) mới nhất từ Microsoft...", false);
            string url = DiscoverOdtUrl();
            string odtPkg = Path.Combine(workDir, "odt_pkg.exe");

            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";
            req.Timeout = 30000;
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (Stream net = resp.GetResponseStream())
            using (FileStream fs = new FileStream(odtPkg, FileMode.Create, FileAccess.Write))
            {
                long total = resp.ContentLength;
                byte[] buf = new byte[32768];
                long readSum = 0; int r;
                while ((r = net.Read(buf, 0, buf.Length)) > 0)
                {
                    fs.Write(buf, 0, r);
                    readSum += r;
                    if (total > 0)
                    {
                        int pct = (int)(readSum * 40 / total) + 15;
                        SetUiProgress(pct, string.Format("Đang tải công cụ ODT Microsoft ({0:0.0} MB / {1:0.0} MB)...", readSum / 1048576.0, total / 1048576.0), false);
                    }
                }
            }

            SetUiProgress(58, "Đang giải nén setup.exe chính chủ Microsoft...", false);
            RunWait(odtPkg, "/quiet /extract:\"" + workDir + "\"", workDir);
            try { File.Delete(odtPkg); } catch { }

            if (!File.Exists(setupExe)) throw new InvalidOperationException("Không giải nén được setup.exe từ gói ODT Microsoft.");
            return setupExe;
        }

        private static string DiscoverOdtUrl()
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(OdtDetailsPage);
                req.UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64)";
                req.Timeout = 8000;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream()))
                {
                    Match m = Regex.Match(sr.ReadToEnd(), @"https://download\.microsoft\.com/download/[^""'\s]+/officedeploymenttool_[^""'\s]+\.exe", RegexOptions.IgnoreCase);
                    if (m.Success) return m.Value;
                }
            }
            catch { }
            return FallbackOdtUrl;
        }

        private static string DetectInstalledOffice()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Office\ClickToRun\Configuration", false))
                {
                    if (k != null)
                    {
                        string ver = Convert.ToString(k.GetValue("VersionToReport", ""));
                        string plat = Convert.ToString(k.GetValue("Platform", "x64"));
                        string ids = Convert.ToString(k.GetValue("ProductReleaseIds", ""));
                        if (!string.IsNullOrEmpty(ver)) return (string.IsNullOrEmpty(ids) ? "Office Click-to-Run" : ids) + " (" + plat + ")";
                    }
                }
            }
            catch { }
            return "Chưa phát hiện Office";
        }

        private static int RunWait(string fn, string args, string dir)
        {
            ProcessStartInfo psi = new ProcessStartInfo(fn, args);
            psi.WorkingDirectory = dir;
            psi.UseShellExecute = false;
            using (Process p = Process.Start(psi)) { p.WaitForExit(); return p.ExitCode; }
        }

        private static string GetLocalWorkRoot()
        {
            string pub = Environment.GetEnvironmentVariable("PUBLIC");
            if (!string.IsNullOrEmpty(pub) && IsLocalFixedPath(pub)) return Path.Combine(pub, "RoyalIT");
            return @"C:\RoyalIT";
        }

        private static bool IsLocalFixedPath(string p)
        {
            if (string.IsNullOrEmpty(p) || p.StartsWith(@"\\", StringComparison.Ordinal)) return false;
            try
            {
                string r = Path.GetPathRoot(Path.GetFullPath(p));
                return !string.IsNullOrEmpty(r) && r.Length == 3 && new DriveInfo(r).DriveType == DriveType.Fixed && NativeMethods.GetDriveTypeW(r) == NativeMethods.DRIVE_FIXED;
            }
            catch { return false; }
        }

        private static string EscapeXml(string s) { return s.Replace("&", "&amp;").Replace("\"", "&quot;").Replace("<", "&lt;").Replace(">", "&gt;"); }

        private void SetBusy(bool busy)
        {
            isBusy = busy;
            btnInstallNow.Enabled = !busy;
            btnDownloadOffline.Enabled = !busy;
            btnUninstallOld.Enabled = !busy;
            cboEdition.Enabled = !busy;
        }

        private void SetUiProgress(int pct, string msg, bool marquee)
        {
            SafeUi(delegate
            {
                progressBar.Style = marquee ? ProgressBarStyle.Marquee : ProgressBarStyle.Continuous;
                if (!marquee) progressBar.Value = Math.Min(Math.Max(pct, 0), 100);
                lblStatus.Text = msg;
            });
        }

        private void FinishDeploy(bool ok, string msg)
        {
            SafeUi(delegate
            {
                progressBar.Style = ProgressBarStyle.Continuous;
                progressBar.Value = ok ? 100 : 0;
                lblStatus.Text = ok ? "Thao tác hoàn tất thành công!" : "Thao tác chưa hoàn tất.";
                SetBusy(false);
                MessageBox.Show(this, msg, ok ? "Hoàn tất" : "Thông báo", MessageBoxButtons.OK, ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            });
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

            string acc;
            bool isAdmin = CheckAdmin(out acc);
            if (!isAdmin && !allowTest)
            {
                if (!TryRelaunchAdmin(args))
                {
                    MessageBox.Show("Công cụ yêu cầu chạy bằng quyền Administrator / Domain Admin!",
                        "OfficeDeployer - Yêu cầu quyền Admin", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }
                return 0;
            }

            if (headlessTest)
            {
                using (OfficeForm f = new OfficeForm(acc))
                {
                    f.PerformLayout();
                    Rectangle xmlR = GetBoundsInForm(f, f.DebugViewXmlButton);
                    Rectangle insR = GetBoundsInForm(f, f.DebugInstallButton);
                    Rectangle offR = GetBoundsInForm(f, f.DebugOfflineButton);
                    Rectangle uniR = GetBoundsInForm(f, f.DebugUninstallButton);
                    bool xmlOk = xmlR.Left >= 0 && xmlR.Right <= f.ClientSize.Width && xmlR.Width >= 90;
                    bool insOk = insR.Left >= 0 && insR.Right <= f.ClientSize.Width && insR.Width >= 250;
                    bool offOk = offR.Left >= 0 && offR.Right <= f.ClientSize.Width && offR.Width >= 200;
                    bool uniOk = uniR.Left >= 0 && uniR.Right <= f.ClientSize.Width && uniR.Width >= 140;
                    bool footOk = f.DebugFooterBar.Bottom == f.ClientSize.Height && f.DebugFooterLabel.Text.Contains("2027 Nguyễn Duy Khánh");
                    Console.WriteLine(string.Format("OfficeDeployer GUI v3.1 OK | Form={0}x{1} | ViewXml=({2},{3},{4}x{5}) | Install=({6},{7},{8}x{9}) | FooterY={10}..{11}",
                        f.ClientSize.Width, f.ClientSize.Height,
                        xmlR.X, xmlR.Y, xmlR.Width, xmlR.Height,
                        insR.X, insR.Y, insR.Width, insR.Height,
                        f.DebugFooterBar.Top, f.DebugFooterBar.Bottom));
                    if (!xmlOk || !insOk || !offOk || !uniOk || !footOk) return 2;
                }
                return 0;
            }

            Application.Run(new OfficeForm(acc));
            return 0;
        }

        private static Rectangle GetBoundsInForm(Form root, Control c)
        {
            int x = 0, y = 0;
            for (Control cur = c; cur != null && cur != root; cur = cur.Parent) { x += cur.Left; y += cur.Top; }
            return new Rectangle(x, y, c.Width, c.Height);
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
