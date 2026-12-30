using System.Drawing;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    partial class Form1
    {
        private System.ComponentModel.IContainer components = null;

        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        // Shared by the editors: one tooltip instance explains fields everywhere
        private readonly ToolTip _tips = new ToolTip { AutoPopDelay = 12000, InitialDelay = 400 };

        #region Windows Form Designer generated code

        private void InitializeComponent()
        {
            this.SuspendLayout();

            this.pnlSidebar = new System.Windows.Forms.Panel();
            this.pnlMainContent = new System.Windows.Forms.Panel();
            this.pnlPageDashboard = new System.Windows.Forms.Panel();
            this.pnlPageHubs = new System.Windows.Forms.Panel();
            this.pnlPageDevices = new System.Windows.Forms.Panel();
            this.pnlPageSpecial = new System.Windows.Forms.Panel();
            this.pnlPageSettings = new System.Windows.Forms.Panel();

            InitializeSidebar_Custom();

            // ── Main content: five pages stacked, one visible at a time ──────
            this.pnlMainContent.Dock = DockStyle.Fill;
            this.pnlMainContent.BackColor = Theme.Page;
            this.pnlMainContent.Controls.Add(this.pnlPageDashboard);
            this.pnlMainContent.Controls.Add(this.pnlPageHubs);
            this.pnlMainContent.Controls.Add(this.pnlPageDevices);
            this.pnlMainContent.Controls.Add(this.pnlPageSpecial);
            this.pnlMainContent.Controls.Add(this.pnlPageSettings);

            InitializeDashboardPage_Custom();
            InitializeHubsPage_Custom();
            InitializeDevicesPage_Custom();
            InitializeSpecialPage_Custom();
            InitializeSettingsPage_Custom();

            // ── Form ─────────────────────────────────────────────────────────
            this.AutoScaleDimensions = new System.Drawing.SizeF(6F, 13F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.Font = Theme.Body;
            this.ClientSize = new System.Drawing.Size(1024, 760);
            this.MinimumSize = new System.Drawing.Size(1024, 700);
            this.Controls.Add(this.pnlMainContent);
            this.Controls.Add(this.pnlSidebar);
            this.Name = "Form1";
            this.Text = "Phidgets2Prosim - Interface Manager";
            this.Load += new System.EventHandler(this.Form1_Load_1);

            Theme.StyleInputs(this);   // one font / border / dropdown style for every input in every page

            this.ResumeLayout(false);
        }

        // ══════════════════════════════════════════════════════════════════════
        //  Sidebar
        // ══════════════════════════════════════════════════════════════════════
        private void InitializeSidebar_Custom()
        {
            this.pnlSidebar.BackColor = Theme.Sidebar;
            this.pnlSidebar.Dock = DockStyle.Left;
            this.pnlSidebar.Width = 168;

            this.lblLogo = new Label
            {
                Text = "Phidgets2Prosim", Font = new Font("Segoe UI Semibold", 11.5F), ForeColor = Color.White,
                AutoSize = true, Location = new Point(18, 20), UseMnemonic = false, BackColor = Color.Transparent,
            };
            this.lblLogoSub = new Label
            {
                Text = "INTERFACE MANAGER", Font = new Font("Segoe UI Semibold", 7F), ForeColor = Theme.SidebarText,
                AutoSize = true, Location = new Point(19, 44), BackColor = Color.Transparent,
            };

            int y = 84;
            this.btnNavDashboard = CreateNavButton("Dashboard", y); y += 40;
            this.btnNavHubs      = CreateNavButton("Phidgets", y); y += 40;
            this.btnNavDevices   = CreateNavButton("I/O Mappings", y); y += 40;
            this.btnNavSpecial   = CreateNavButton("Special Drives", y); y += 40;
            this.btnNavSettings  = CreateNavButton("Settings", y);

            // ProSim status stays visible on every page (mirrors the dashboard status, see Form1 constructor)
            this.lblSidebarStatus = new Label
            {
                Dock = DockStyle.Bottom, Height = 26, Text = "● DISCONNECTED", Font = new Font("Segoe UI Semibold", 7.5F),
                ForeColor = Theme.Danger, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(18, 0, 0, 0),
                AutoEllipsis = true, UseMnemonic = false, BackColor = Color.Transparent,
            };
            this.lblSidebarVersion = new Label
            {
                Dock = DockStyle.Bottom, Height = 24, Text = "v2.1.0", Font = Theme.Small, ForeColor = Hex(0x475569),
                TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(18, 0, 0, 0), BackColor = Color.Transparent,
            };

            this.pnlSidebar.Controls.Add(this.lblLogo);
            this.pnlSidebar.Controls.Add(this.lblLogoSub);
            this.pnlSidebar.Controls.Add(this.btnNavDashboard);
            this.pnlSidebar.Controls.Add(this.btnNavHubs);
            this.pnlSidebar.Controls.Add(this.btnNavDevices);
            this.pnlSidebar.Controls.Add(this.btnNavSpecial);
            this.pnlSidebar.Controls.Add(this.btnNavSettings);
            this.pnlSidebar.Controls.Add(this.lblSidebarStatus);
            this.pnlSidebar.Controls.Add(this.lblSidebarVersion);   // added last = docks closest to the bottom edge
        }

        private static Color Hex(int rgb) => Theme.Hex(rgb);

        // A table row that sizes itself to its content (tab strips wrap, chips wrap). Changing a row style from inside the
        // table's own layout pass leaves it with stale sizes, so the change is applied right after the pass.
        private static void SetRowHeight(TableLayoutPanel table, int row, int height)
        {
            if ((int)table.RowStyles[row].Height == height) return;
            if (!table.IsHandleCreated) { table.RowStyles[row].Height = height; return; }
            System.Action apply = () =>
            {
                if (!table.IsDisposed && (int)table.RowStyles[row].Height != height) table.RowStyles[row].Height = height;
            };
            // Deferred: this runs inside a layout pass, which must not resize rows. A paused page applies it before it
            // repaints (FlushRowHeights), so the page does not show once and then jump to the new height.
            lock (_pendingRowHeights) _pendingRowHeights.Add(apply);
            table.BeginInvoke(new System.Action(() =>
            {
                lock (_pendingRowHeights) _pendingRowHeights.Remove(apply);
                apply();
            }));
        }

        private static readonly System.Collections.Generic.List<System.Action> _pendingRowHeights = new System.Collections.Generic.List<System.Action>();

        /// <summary>Applies the row heights waiting for the next message loop turn now (outside any layout pass).</summary>
        private static void FlushRowHeights()
        {
            for (int pass = 0; pass < 3; pass++)   // a new height can lay out a strip again, which may ask for another one
            {
                System.Action[] pending;
                lock (_pendingRowHeights)
                {
                    if (_pendingRowHeights.Count == 0) return;
                    pending = _pendingRowHeights.ToArray();
                    _pendingRowHeights.Clear();
                }
                foreach (var a in pending) a();
            }
        }

        private ModernButton CreateNavButton(string text, int top)
        {
            return new ModernButton
            {
                Kind = ButtonKind.Nav, Text = text, Location = new Point(0, top), Size = new Size(168, 38),
            };
        }

        // Small helpers so every page builds its cards the same way
        private static Card NewCard(Padding? padding = null, Padding? margin = null)
        {
            var c = new Card { Dock = DockStyle.Fill };
            if (padding.HasValue) c.Padding = padding.Value;
            c.Margin = margin ?? new Padding(0);
            return c;
        }

        private static Label NewCardTitle(string text)
        {
            return new Label
            {
                Text = text, Font = Theme.Title, ForeColor = Theme.Ink, AutoSize = false, Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false, AutoEllipsis = true,
            };
        }

        private static TableLayoutPanel NewLayout(int cols, int rows)
        {
            // No transparent background: each control that moves would then repaint the card behind it, and resizing the window lags
            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = cols, RowCount = rows, Margin = new Padding(0) };
            return t;
        }

        // ══════════════════════════════════════════════════════════════════════
        //  Dashboard
        // ══════════════════════════════════════════════════════════════════════
        private void InitializeDashboardPage_Custom()
        {
            Theme.StylePage(this.pnlPageDashboard);

            var layout = NewLayout(1, 3);
            layout.MinimumSize = new Size(0, 480);
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 60F));    // connection
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));    // Status | Console log tabs
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));    // the selected tab

            // ── Connection bar ───────────────────────────────────────────────
            this.cardProsimConn = NewCard(new Padding(16, 8, 12, 8), new Padding(0, 0, 0, 12));
            var bar = NewLayout(5, 1);
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170F));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bar.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            this.lblProsimIPLabelOnDash = new Label
            {
                Text = "ProSim IP", Font = Theme.Semibold, ForeColor = Theme.Text, AutoSize = true,
                Anchor = AnchorStyles.Left, Margin = new Padding(0, 0, 10, 0), UseMnemonic = false,
            };
            this.txtProsimIP = new ModernTextBox { Text = "127.0.0.1", Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0) };
            this.btnSaveProsimIP = new ModernButton { Text = "Save", Kind = ButtonKind.Secondary, Size = new Size(64, 28), Anchor = AnchorStyles.Left, Margin = new Padding(8, 0, 0, 0) };
            this.connectionStatusLabel = new Label
            {
                Text = "● DISCONNECTED", ForeColor = Theme.Danger, Font = new Font("Segoe UI Semibold", 10F),
                AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(18, 0, 0, 0), UseMnemonic = false,
            };
            this.btnConnectProsim = new ModernButton { Text = "Connect", Kind = ButtonKind.Primary, Size = new Size(112, 32), Anchor = AnchorStyles.Right, Margin = new Padding(0) };
            _tips.SetToolTip(this.btnSaveProsimIP, "Remember this IP address in config.yaml");

            bar.Controls.Add(this.lblProsimIPLabelOnDash, 0, 0);
            bar.Controls.Add(this.txtProsimIP, 1, 0);
            bar.Controls.Add(this.btnSaveProsimIP, 2, 0);
            bar.Controls.Add(this.connectionStatusLabel, 3, 0);
            bar.Controls.Add(this.btnConnectProsim, 4, 0);
            this.cardProsimConn.Controls.Add(bar);
            layout.Controls.Add(this.cardProsimConn, 0, 0);

            // ── Tabs: Status (default) | Console log ─────────────────────────
            var tabs = new TabStrip { Dock = DockStyle.Fill };
            this.flowDashboardTabs = tabs;
            this.btnTabStatus = tabs.AddTab("Status", "status");
            this.btnTabLog = tabs.AddTab("Console log", "log");
            _tips.SetToolTip(this.btnTabLog, "Everything the app has logged this session (also saved to the log file)");
            layout.Controls.Add(tabs, 0, 1);

            var tabHost = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0), BackColor = Theme.Page };
            layout.Controls.Add(tabHost, 0, 2);

            // ── Status view ──────────────────────────────────────────────────
            this.pnlStatusView = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Page, Padding = new Padding(0, 0, 6, 0) };
            this.statusBoard = new StatusBoard { Dock = DockStyle.Top };
            this.pnlStatusView.Controls.Add(this.statusBoard);
            tabHost.Controls.Add(this.pnlStatusView);

            // ── Log ──────────────────────────────────────────────────────────
            this.cardLogs = NewCard(new Padding(16, 10, 16, 14));
            this.cardLogs.Visible = false;
            var logLayout = NewLayout(1, 2);
            logLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            logLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36F));
            logLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var logHeader = NewLayout(3, 1);
            logHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            logHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            logHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            logHeader.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            this.lblLogsTitle = NewCardTitle("Console log");
            this.btnLogClear = new ModernButton { Text = "Clear", Kind = ButtonKind.Secondary, Size = new Size(70, 28), Anchor = AnchorStyles.Right, Margin = new Padding(0, 0, 8, 0) };
            this.btnLogOk = new ModernButton { Text = "Acknowledge", Kind = ButtonKind.Secondary, Size = new Size(106, 28), Anchor = AnchorStyles.Right, Margin = new Padding(0) };
            _tips.SetToolTip(this.btnLogClear, "Empty the on-screen log (the log file is kept)");
            _tips.SetToolTip(this.btnLogOk, "Mark errors as seen: clears the count on the tab and the taskbar dot (errors stay red in the log)");
            logHeader.Controls.Add(this.lblLogsTitle, 0, 0);
            logHeader.Controls.Add(this.btnLogClear, 1, 0);
            logHeader.Controls.Add(this.btnLogOk, 2, 0);

            this.txtLog = new LogView
            {
                Name = "txtLog", Font = Theme.Mono,
                BackColor = Hex(0x0F172A), ForeColor = Hex(0x38BDF8), BorderStyle = BorderStyle.None, Dock = DockStyle.Fill,
                Margin = new Padding(0),
            };
            logLayout.Controls.Add(logHeader, 0, 0);
            logLayout.Controls.Add(this.txtLog, 0, 1);
            this.cardLogs.Controls.Add(logLayout);
            tabHost.Controls.Add(this.cardLogs);

            this.pnlPageDashboard.Controls.Add(layout);
        }

        // ══════════════════════════════════════════════════════════════════════
        //  Phidgets (hubs and USB Phidgets)
        // ══════════════════════════════════════════════════════════════════════
        private void InitializeHubsPage_Custom()
        {
            Theme.StylePage(this.pnlPageHubs);

            var content = NewLayout(2, 1);
            content.MinimumSize = new Size(0, 480);
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46F));
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54F));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            // ── Your Phidgets ──────────────────────────────────────────────
            var cardConfigured = NewCard(new Padding(16, 12, 16, 12), new Padding(0, 0, 14, 0));
            var cl = NewLayout(1, 4);
            cl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            cl.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            cl.RowStyles.Add(new RowStyle(SizeType.Absolute, 22F));
            cl.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            cl.RowStyles.Add(new RowStyle(SizeType.Absolute, 48F));

            cl.Controls.Add(NewCardTitle("Your Phidgets"), 0, 0);
            cl.Controls.Add(new Label
            {
                Text = "Untick a network hub to keep it but not use it.", Font = Theme.Small, ForeColor = Theme.Muted,
                AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false,
            }, 0, 1);

            this.dgvConfiguredHubs = new BufferedGrid
            {
                AllowUserToAddRows = false, AllowUserToResizeRows = false, SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                MultiSelect = false, Dock = DockStyle.Fill, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                Margin = new Padding(0, 0, 0, 8),
            };
            this.lblNoHubs = new Label
            {
                Text = "No Phidgets yet.\nUse “Find Phidgets” on the right to add one.", Font = Theme.Body, ForeColor = Theme.Muted,
                AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, UseMnemonic = false, Visible = false,
            };
            var hubHost = NewLayout(1, 1);
            hubHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            hubHost.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            hubHost.Controls.Add(this.dgvConfiguredHubs, 0, 0);
            hubHost.Controls.Add(this.lblNoHubs, 0, 0);
            cl.Controls.Add(hubHost, 0, 2);

            this.btnDeleteHub = new ModernButton { Text = "Remove selected", Kind = ButtonKind.Danger, Size = new Size(140, 32), Enabled = false };
            cl.Controls.Add(Theme.ActionBar(this.btnDeleteHub, null), 0, 3);
            cardConfigured.Controls.Add(cl);
            content.Controls.Add(cardConfigured, 0, 0);

            // ── USB and network search ─────────────────────────────────────────────────
            var cardDiscovery = NewCard(new Padding(16, 12, 16, 12));
            var dl = NewLayout(1, 4);
            dl.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            dl.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            dl.RowStyles.Add(new RowStyle(SizeType.Absolute, 22F));
            dl.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            dl.RowStyles.Add(new RowStyle(SizeType.Absolute, 48F));

            var dh = NewLayout(2, 1);
            dh.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            dh.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            dh.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            this.btnScan = new ModernButton { Text = "Find Phidgets", Kind = ButtonKind.Secondary, Size = new Size(120, 28), Anchor = AnchorStyles.Right, Margin = new Padding(0) };
            _tips.SetToolTip(this.btnScan, "Search again for Phidgets on USB and hubs on the network");
            dh.Controls.Add(NewCardTitle("Found on USB and network"), 0, 0);
            dh.Controls.Add(this.btnScan, 1, 0);
            dl.Controls.Add(dh, 0, 0);

            this.lblScanStatus = new Label
            {
                Text = "", Font = Theme.Small, ForeColor = Theme.Muted,
                AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false,
            };
            dl.Controls.Add(this.lblScanStatus, 0, 1);

            this.lvDiscoveredHubs = new ListView
            {
                View = View.Details, FullRowSelect = true, GridLines = false, BorderStyle = BorderStyle.None, Dock = DockStyle.Fill,
                HeaderStyle = ColumnHeaderStyle.Nonclickable, Font = Theme.Body, Margin = new Padding(0, 0, 0, 8),
                SmallImageList = new ImageList { ImageSize = new Size(1, 26) },   // taller rows
            };
            this.lvDiscoveredHubs.Columns.Add("Serial", 72);
            this.lvDiscoveredHubs.Columns.Add("Model", 190);
            this.lvDiscoveredHubs.Columns.Add("Connection", 140);
            this.lvDiscoveredHubs.Columns.Add("Status", 80);
            dl.Controls.Add(this.lvDiscoveredHubs, 0, 2);

            this.btnAddFromDiscovered = new ModernButton { Text = "Add selected", Kind = ButtonKind.Primary, Size = new Size(120, 32), Enabled = false };
            this.btnAddManually = new ModernButton { Text = "Add manually", Kind = ButtonKind.Secondary, Size = new Size(120, 32) };
            _tips.SetToolTip(this.btnAddManually, "Enter a hub or USB Phidget the search does not find");
            dl.Controls.Add(Theme.ActionBar(this.btnAddManually, this.btnAddFromDiscovered), 0, 3);
            cardDiscovery.Controls.Add(dl);
            // Takes the place of the search results while it is open
            this.pnlFoundPhidgets = dl;
            this.pnlManualPhidget = BuildManualPhidgetForm();
            cardDiscovery.Controls.Add(this.pnlManualPhidget);
            content.Controls.Add(cardDiscovery, 1, 0);

            this.pnlPageHubs.Controls.Add(content);
        }

        // ══════════════════════════════════════════════════════════════════════
        //  I/O Mappings
        // ══════════════════════════════════════════════════════════════════════
        private void InitializeDevicesPage_Custom()
        {
            Theme.StylePage(this.pnlPageDevices);

            var devicesLayout = NewLayout(2, 2);
            devicesLayout.MinimumSize = new Size(0, 520);
            devicesLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300F));
            devicesLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            devicesLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F)); // resized to the rows of tabs that fit
            devicesLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            // ── Category tabs ────────────────────────────────────────────────
            var strip = new TabStrip { Dock = DockStyle.Fill };
            this.flowCategories = strip;
            this.flowCategories.Layout += (s, e) =>
            {
                int w = this.flowCategories.Width;
                if (w <= 0) return;
                int h = this.flowCategories.GetPreferredSize(new Size(w, 0)).Height + this.flowCategories.Margin.Vertical;
                SetRowHeight(devicesLayout, 0, h);
            };
            string[] categories = { "Outputs", "Gates", "Audio", "Inputs", "Multi-Input", "Encoders", "Voltage Out", "Voltage In", "DC Motors", "BL DC Motors", "Servos", "Links", "Buttons" };
            foreach (var cat in categories) strip.AddTab(cat, cat);
            devicesLayout.Controls.Add(this.flowCategories, 0, 0);
            devicesLayout.SetColumnSpan(this.flowCategories, 2);

            // ── Left: the mappings of the category ───────────────────────────
            var cardNav = NewCard(new Padding(12), new Padding(0, 0, 14, 0));
            var nav = NewLayout(1, 3);
            nav.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            nav.RowStyles.Add(new RowStyle(SizeType.Absolute, 36F));
            nav.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            nav.RowStyles.Add(new RowStyle(SizeType.Absolute, 22F));

            var toolbar = NewLayout(2, 1);
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            toolbar.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            this.txtDeviceSearch = new ModernTextBox { Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 0, 8, 0) };
            this.btnAddDevice = new ModernButton { Text = "+ New", Kind = ButtonKind.Secondary, Size = new Size(72, 28), Anchor = AnchorStyles.Right, Margin = new Padding(0) };
            _tips.SetToolTip(this.btnAddDevice, "Start a new mapping (Ctrl+N)");
            toolbar.Controls.Add(this.txtDeviceSearch, 0, 0);
            toolbar.Controls.Add(this.btnAddDevice, 1, 0);
            nav.Controls.Add(toolbar, 0, 0);

            this.lstDevices = new DeviceGridList { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 4) };
            nav.Controls.Add(this.lstDevices, 0, 1);

            this.lblDeviceCount = new Label
            {
                Font = Theme.Small, ForeColor = Theme.Muted, AutoSize = false, Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false,
            };
            nav.Controls.Add(this.lblDeviceCount, 0, 2);
            cardNav.Controls.Add(nav);
            devicesLayout.Controls.Add(cardNav, 0, 1);

            // ── Right: the editor ────────────────────────────────────────────
            this.pnlDeviceEditorCard = NewCard(new Padding(16, 12, 16, 12));
            var editor = NewLayout(1, 4);
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));   // title
            editor.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // hub / port / channel / ProSim ref
            editor.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));   // type-specific fields (scrolls)
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 48F));   // Delete ... Save
            this.pnlDeviceEditorCard.Controls.Add(editor);

            var titleRow = NewLayout(2, 1);
            titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            titleRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            this.lblCardItemTitle = NewCardTitle("Configure hardware mapping");
            this.lblEditorStatus = new Label
            {
                AutoSize = true, Anchor = AnchorStyles.Right, Font = Theme.Semibold, ForeColor = Theme.Success, UseMnemonic = false,
                Margin = new Padding(8, 0, 0, 0),
            };
            titleRow.Controls.Add(this.lblCardItemTitle, 0, 0);
            titleRow.Controls.Add(this.lblEditorStatus, 1, 0);
            editor.Controls.Add(titleRow, 0, 0);

            BuildGeneralProperties();
            editor.Controls.Add(this.pnlGeneralProperties, 0, 1);

            var host = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = new Padding(0, 4, 0, 6), Padding = new Padding(0, 0, 4, 0) };

            this.pnlAdvancedProperties_Inputs = NewEditorPanel();
            InitializeInputsFields_Custom();
            host.Controls.Add(this.pnlAdvancedProperties_Inputs);

            this.pnlAdvancedProperties_MultiInputs = NewEditorPanel();
            InitializeMultiInputsFields_Custom();
            host.Controls.Add(this.pnlAdvancedProperties_MultiInputs);

            this.pnlAdvancedProperties_Outputs = NewEditorPanel();
            InitializeOutputsFields_Custom();
            host.Controls.Add(this.pnlAdvancedProperties_Outputs);

            this.pnlAdvancedProperties_Voltages = NewEditorPanel();
            InitializeVoltagesFields_Custom();
            host.Controls.Add(this.pnlAdvancedProperties_Voltages);

            this.pnlAdvancedProperties_Simple = NewEditorPanel();
            InitializeSimpleFields_Custom();
            host.Controls.Add(this.pnlAdvancedProperties_Simple);

            host.Controls.Add(BuildDCMotorEditor());
            host.Controls.Add(BuildBldcMotorEditor());
            host.Controls.Add(BuildServoEditor());
            host.Controls.Add(BuildLinkEditor());
            editor.Controls.Add(host, 0, 2);

            this.btnDeleteDevice = new ModernButton { Text = "Delete", Kind = ButtonKind.Danger, Size = new Size(88, 32) };
            this.btnSaveDevice = new ModernButton { Text = "Save", Kind = ButtonKind.Primary, Size = new Size(104, 32) };
            _tips.SetToolTip(this.btnSaveDevice, "Save this mapping (Ctrl+S)");
            _tips.SetToolTip(this.btnDeleteDevice, "Delete the selected mapping (Del in the list)");
            editor.Controls.Add(Theme.ActionBar(this.btnDeleteDevice, this.btnSaveDevice), 0, 3);

            devicesLayout.Controls.Add(this.pnlDeviceEditorCard, 1, 1);
            this.pnlPageDevices.Controls.Add(devicesLayout);
        }

        // An "Advanced" fold header on `outer` and, below it, the grid its fields go in (hidden while folded).
        // Every fold header on the page shares one open/closed state (_advancedOpen), so it stays as the user left it
        // when they switch mapping or category.
        private FormGrid NewAdvancedGrid(FormGrid outer, out FoldHeader fold)
        {
            var header = fold = outer.AddFull(new FoldHeader("Advanced"), 0);
            _tips.SetToolTip(header, "Show or hide the less common settings of this mapping.");
            var inner = outer.AddFull(new FormGrid(_tips), 0);
            inner.Visible = header.Expanded = _advancedOpen;
            header.ExpandedChanged += (s, e) => SetAdvancedOpen(header.Expanded);
            return inner;
        }

        // Each type-specific block is a panel that is exactly as tall as its fields, so the host scrolls only when needed
        private static Panel NewEditorPanel()
        {
            return new Panel { Dock = DockStyle.Top, Tag = "fit", Visible = false, Margin = new Padding(0) };   // height follows its FormGrid
        }

        // Hub, then port + channel side by side, then the ProSim DataRef: the same top of every mapping form
        private void BuildGeneralProperties()
        {
            var g = new FormGrid(_tips) { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 4) };
            this.cboDeviceHub = new ModernComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            this.nudDeviceHubPort = new HubPortComboBox();
            this.cboDeviceChannel = new ModernComboBox();
            this.txtDeviceProsimRef = new ProsimRefBox { OmitPrefix = true };
            this.cboDeviceSource = new ModernComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            this.cboDeviceSource.Items.AddRange(new object[] { "ProSim DataRef", "Variable (name)" });
            this.cboDeviceSource.SelectedIndex = 0;
            this.txtDeviceVariable = new ModernTextBox();

            g.Add("Phidget", this.cboDeviceHub, "Hub the device is plugged into, or the USB Phidget itself (managed on the Phidgets page).", full: true);
            g.Add("Port", this.nudDeviceHubPort, "Hub port, or USB for a device connected straight to the PC (chosen for you when the Phidget is a USB one).");
            g.Add("Channel", this.cboDeviceChannel, "Channel on the device.");
            g.Add("Connect to", this.cboDeviceSource, "ProSim DataRef: the mapping talks to ProSim. Variable: no ProSim; the mapping gets a name, which Links use to pick their input and output.", full: true);
            g.Add("ProSim DataRef", this.txtDeviceProsimRef, "ProSim DataRef. Start typing to search; any part of the name matches.", full: true);
            g.Add("Variable name", this.txtDeviceVariable, "Name of this mapping. Links pick their input and output by this name; an Input also sets this variable and an Output follows it.", full: true);
            this.cboDeviceSource.SelectedIndexChanged += (s, e) => ApplySourceMode();
            this.pnlGeneralProperties = g;
        }

        // ── Type-specific blocks ────────────────────────────────────────────────

        private void InitializeInputsFields_Custom()
        {
            // Hub, hub port, channel and ProSim ref come from the common form (pnlGeneralProperties).
            // Everything else folds away under "Advanced"; the Test row stays visible below it.
            var outer = new FormGrid(_tips);
            var grid = this.gridInputs = NewAdvancedGrid(outer, out this.foldInputsAdvanced);
            this.txtInputValue = new ModernNumeric { Minimum = -2147483648, Maximum = 2147483647 };
            this.txtOffInputValue = new ModernNumeric { Minimum = -2147483648, Maximum = 2147483647 };
            this.txtInputRef2 = new ProsimRefBox { OmitPrefix = true, Prefixes = new[] { ProsimRefCatalog.Switches } };
            this.txtInputRef3 = new ProsimRefBox { OmitPrefix = true, Prefixes = new[] { ProsimRefCatalog.Switches } };

            this.txtInputApiCall = new ModernTextBox();
            this.txtInputOffApiCall = new ModernTextBox();

            grid.Section("Values");
            grid.Add("Active value", ValueWithApiCall(this.txtInputValue, this.txtInputApiCall, "when the input turns active"),
                "Value sent (to ProSim, or to its variable) when the input is active. A Link turns its output on for any value but 0.", full: true);
            grid.Add("Inactive value", ValueWithApiCall(this.txtOffInputValue, this.txtInputOffApiCall, "when the input turns inactive"),
                "Value sent (to ProSim, or to its variable) when the input is inactive.", full: true);
            this.sectionInputAlso = grid.Section("Also drive");
            grid.Add("DataRef 2", this.txtInputRef2, "Optional second DataRef that receives the same value.", full: true);
            grid.Add("DataRef 3", this.txtInputRef3, "Optional third DataRef that receives the same value.", full: true);
            InitializeInputTestControls(outer);
            this.pnlAdvancedProperties_Inputs.Controls.Add(outer);
        }

        // "[value]  API call [url ...........]": a compact value box with its optional URL beside it, on one row
        private Control ValueWithApiCall(NumericUpDown value, TextBox apiCall, string when)
        {
            var row = new TableLayoutPanel { ColumnCount = 3, RowCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0) };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96F));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            row.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var lbl = new Label
            {
                Text = "API call", AutoSize = true, Anchor = AnchorStyles.Left, Font = Theme.Body, ForeColor = Theme.Text,
                UseMnemonic = false, Margin = new Padding(16, 0, 8, 0),
            };
            value.Dock = DockStyle.Fill; value.Margin = new Padding(0);
            apiCall.Dock = DockStyle.Fill; apiCall.Margin = new Padding(0);
            apiCall.HandleCreated += (s, e) => SendMessage(apiCall.Handle, EM_SETCUEBANNER, (System.IntPtr)1, "optional  http://…");
            row.Controls.Add(value, 0, 0);
            row.Controls.Add(lbl, 1, 0);
            row.Controls.Add(apiCall, 2, 0);
            string tip = "Optional URL called with an HTTP GET " + when + " and stays so for 250 ms (e.g. a home-automation or web hook). Empty = no call.";
            _tips.SetToolTip(lbl, tip);
            _tips.SetToolTip(apiCall, tip);
            return row;
        }

        private void InitializeSimpleFields_Custom()
        {
            // Encoders (speed) and Buttons (name) extras
            this.gridSimple = new FormGrid(_tips);
            this.sldEncoderSpeed = new SettingSlider(0.05, 10, 0.0001, 1, hardMin: 0.0001, hardMax: 100000, logarithmic: true, boxIncrement: 0.1);   // saved as ScaleFactor
            this.sldEncoderRate = new SettingSlider(1, 20, 1, PhidgetsEncoder.DefaultUpdateRate, hardMin: 1, hardMax: 100);
            this.chkEncoderReversed = new CheckBox { Text = "Reverse direction" };
            this.txtButtonName = new ModernTextBox();
            SliderRow(this.gridSimple, "Speed", this.sldEncoderSpeed, "How fast ProSim follows the encoder: steps sent per encoder count. 1 = one step per count, " +
                "0.25 = one step every 4 counts. Applies live during the test.");
            SliderRow(this.gridSimple, "Update rate (/s)", this.sldEncoderRate, "How many times per second the encoder reports while it turns. Higher = smoother. " +
                "An encoder that can't go that fast uses its maximum; the test shows the rate in use.");
            this.gridSimple.AddCheck(this.chkEncoderReversed, "Turning the encoder one way moves ProSim the other way. Applies live during the test.", full: true);
            this.gridSimple.Add("Button name", this.txtButtonName, "A label for this button, shown in the list and on its ProSim Shortcuts button.", full: true);
            this.cboButtonType = new ModernComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            this.cboButtonType.Items.AddRange(new object[] { "Momentary", "Toggle", "Send Once" });   // in the order of ButtonType
            this.cboButtonType.SelectedIndex = 0;
            this.gridSimple.Add("Type", this.cboButtonType, "Momentary: on while held down, off when released. Toggle: click for on, it stays on, click again for off. " +
                "Send Once: each click sends one value, nothing is sent when released.", full: true);
            this.cboButtonType.SelectedIndexChanged += (s, e) => ApplyButtonFields();
            this.cboButtonSwitch = new ModernComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            this.gridSimple.Add("Switch", this.cboButtonSwitch, "A switch Input that a Link reads, by its variable name. While the shortcut button is on, it is the same as that switch being on.", full: true);
            this.lblButtonSwitchInfo = this.gridSimple.AddHint("");
            this.cboButtonSwitch.SelectedIndexChanged += (s, e) => UpdateButtonSwitchInfo();
            this.txtButtonOnValue  = new ModernNumeric { Minimum = -2147483648, Maximum = 2147483647, Value = 1 };
            this.txtButtonOffValue = new ModernNumeric { Minimum = -2147483648, Maximum = 2147483647, Value = 0 };
            this.gridSimple.Add("On value", this.txtButtonOnValue, "Value sent to ProSim when the shortcut button is pressed (Toggle: turned on).");
            this.gridSimple.Add("Off value", this.txtButtonOffValue, "Value sent to ProSim when the shortcut button is released (Toggle: turned off).");
            InitializeEncoderTestControls(this.gridSimple);
            this.pnlAdvancedProperties_Simple.Controls.Add(this.gridSimple);
        }

        private void InitializeOutputsFields_Custom()
        {
            // Hub, port, channel and ProSim ref come from the common form; the rest folds away under "Advanced"
            var outer = new FormGrid(_tips);
            var grid = this.gridOutputs = NewAdvancedGrid(outer, out this.foldOutputsAdvanced);
            this.chkOutputInverse = new CheckBox { Text = "Invert signal logic" };
            this.txtOutputDelayOn = new ModernNumeric { Maximum = 600000 };
            this.txtOutputMaxTimeOn = new ModernNumeric { Maximum = 600000 };
            this.txtOutputRefOff = new ProsimRefBox { OmitPrefix = true };
            this.txtOutputFreq = new ModernTextBox();
            this.cboGateOperator = new ModernComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            this.cboGateOperator.Items.Add("OR"); this.cboGateOperator.Items.Add("AND");
            this.txtOutputRef2 = new ProsimRefBox { OmitPrefix = true };
            this.txtValueOn = new ModernNumeric { DecimalPlaces = 2, Increment = 0.1M, Value = 1.0M };
            this.txtValueOff = new ModernNumeric { DecimalPlaces = 2, Increment = 0.1M, Value = 0.0M };
            this.txtValueDim = new ModernNumeric { DecimalPlaces = 2, Increment = 0.1M, Value = 0.7M };

            grid.Section("Behaviour");
            grid.Add("Turn-on delay (ms)", this.txtOutputDelayOn, "Wait this long before switching on (0 = no delay).");
            grid.Add("Max on (ms)", this.txtOutputMaxTimeOn, "Switch off again after this long (0 = stay on).");
            grid.AddCheck(this.chkOutputInverse, "Swap on and off.");
            grid.Add("Operator", this.cboGateOperator, "How the DataRef and the alternative DataRef combine.");
            this.sectionOutputRefs = grid.Section("DataRefs");
            grid.Add("Off trigger ref", this.txtOutputRefOff, "Optional DataRef that switches the output off when it is active.", full: true);
            grid.Add("Alternative ref 2", this.txtOutputRef2, "Gates: second DataRef combined with the first using the operator.", full: true);
            this.sectionOutputBrightness = grid.Section("Brightness");
            grid.Add("On (0–1)", this.txtValueOn, "Voltage ratio used when the output is on. A Link uses it at the top of its input.");
            grid.Add("Off (0–1)", this.txtValueOff, "Voltage ratio used when the output is off. A Link uses it at the bottom of its input.");
            grid.Add("Dim (0–1)", this.txtValueDim, "Voltage ratio used when the output is dimmed.");
            grid.Add("Frequency (Hz)", this.txtOutputFreq, "Optional PWM frequency, set whenever the output opens. Empty keeps the device default.");
            this.txtOutputFreq.HandleCreated += (s, e) => SendMessage(this.txtOutputFreq.Handle, EM_SETCUEBANNER, (System.IntPtr)1, "optional");
            InitializeOutputTestControls(outer);
            this.pnlAdvancedProperties_Outputs.Controls.Add(outer);
        }

        // ══════════════════════════════════════════════════════════════════════
        //  Voltage In / Out (one grid; rows are shown per category)
        // ══════════════════════════════════════════════════════════════════════
        private void InitializeVoltagesFields_Custom()
        {
            this.gridVoltage = new FormGrid(_tips);
            var grid = this.gridVoltage;

            this.chkVoltageUseSinCos = new CheckBox { Text = "SIN/COS vector outputs" };
            this.chkVoltageUseRange = new CheckBox { Text = "Use 1–5 V range" };
            this.chkVoltageWrap360 = new CheckBox { Text = "Wrap 360° (gauges)" };

            // The raw point lists are the storage behind the curve editor; they are never shown
            this.txtVoltageInputPoints = new ModernTextBox { Text = "0,1" };
            this.txtVoltageOutputPoints = new ModernTextBox { Text = "0,255" };

            this.txtVoltageMax = new ModernNumeric { Minimum = 1, Maximum = 65535, Value = 255 };
            this.cboVoltageInterpolation = new ModernComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            this.cboVoltageInterpolation.Items.Add("Linear"); this.cboVoltageInterpolation.Items.Add("Curve"); this.cboVoltageInterpolation.Items.Add("Spline");
            this.cboVoltageInterpolation.SelectedIndex = 0;
            this.txtVoltageMinChange = new ModernNumeric { DecimalPlaces = 4, Increment = 0.001M, Value = 0.002M };
            this.txtVoltageInterval = new ModernNumeric { Maximum = 10000M, Value = 50M };
            this.txtVoltageCurvePower = new ModernNumeric { DecimalPlaces = 2, Increment = 0.1M, Minimum = 0.1M, Value = 2.0M };
            this.txtVoltageScale = new ModernNumeric { Maximum = 10000, Value = 500M };
            this.txtVoltageOffset = new ModernNumeric { Minimum = -24, Value = 0M };
            this.txtVoltageAmplitude = new ModernNumeric { DecimalPlaces = 1, Value = 10M };

            grid.Section("Sampling");
            grid.Add("Interval (ms)", this.txtVoltageInterval, "How often the value is updated.");
            grid.Add("Min change", this.txtVoltageMinChange, "Ignore sensor changes smaller than this.");

            // Voltage In
            grid.Add("Max output", this.txtVoltageMax, "Top of the output range: 255, 1024, … Picking a DataRef that ends in [0 - 1024] sets it for you.");
            grid.AddCheck(this.chkVoltageUseRange, "Read volts (1–5 V) instead of the 0–1 ratio.");
            grid.Add("Interpolation", this.cboVoltageInterpolation, "Linear: straight line between points. Curve: power curve. Spline: smooth curve through the points.");
            grid.Add("Power", this.txtVoltageCurvePower, "Curve mode only. 1 = straight line, above 1 = slow start, below 1 = fast start.");

            // Voltage Out
            grid.Add("Scale factor", this.txtVoltageScale, "Multiplies the ProSim value before it becomes a voltage.");
            grid.Add("Offset", this.txtVoltageOffset, "Added to the scaled value.");
            grid.Add("Amplitude (V)", this.txtVoltageAmplitude, "Peak voltage of the output.");
            grid.AddCheck(this.chkVoltageWrap360, "Wrap angles at 360° (for gauges).");
            grid.AddCheck(this.chkVoltageUseSinCos, "Drive two outputs with the sine and cosine of the value.");

            InitializeVoltageCurveEditor();
            InitializeVoltagePreviewControls();
            this.pnlAdvancedProperties_Voltages.Controls.Add(grid);
        }

        // ══════════════════════════════════════════════════════════════════════
        //  Special Drives
        // ══════════════════════════════════════════════════════════════════════
        private void InitializeSpecialPage_Custom()
        {
            Theme.StylePage(this.pnlPageSpecial);

            var layout = NewLayout(1, 2);
            layout.MinimumSize = new Size(0, 520);
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            var strip = new TabStrip { Dock = DockStyle.Fill };
            this.flowSpecialTabs = strip;
            this.flowSpecialTabs.Layout += (s, e) =>
            {
                int w = this.flowSpecialTabs.Width;
                if (w <= 0) return;
                int h = this.flowSpecialTabs.GetPreferredSize(new Size(w, 0)).Height + this.flowSpecialTabs.Margin.Vertical;
                SetRowHeight(layout, 0, h);
            };
            foreach (var tab in new[] { "Trim Wheel", "Parking Brake" }) strip.AddTab(tab, tab);
            layout.Controls.Add(this.flowSpecialTabs, 0, 0);

            var card = NewCard(new Padding(16, 12, 16, 12));
            var editor = NewLayout(1, 3);
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            editor.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 48F));
            card.Controls.Add(editor);

            var titleRow = NewLayout(2, 1);
            titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            titleRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            this.lblSpecialTitle = NewCardTitle("Trim Wheel");
            this.lblSpecialStatus = new Label
            {
                AutoSize = true, Anchor = AnchorStyles.Right, Font = Theme.Semibold, ForeColor = Theme.Success, UseMnemonic = false,
                Margin = new Padding(8, 0, 0, 0),
            };
            titleRow.Controls.Add(this.lblSpecialTitle, 0, 0);
            titleRow.Controls.Add(this.lblSpecialStatus, 1, 0);
            editor.Controls.Add(titleRow, 0, 0);

            var host = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = new Padding(0, 4, 0, 6), Padding = new Padding(0, 0, 4, 0) };
            editor.Controls.Add(host, 0, 1);

            // ── Trim Wheel (CustomTrimWheelInstance) ──
            this.pnlSpecialTrim = NewEditorPanel();
            this.pnlSpecialTrim.Visible = true;
            var t = new FormGrid(_tips);
            this.cboTrimHub = new ModernComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            this.nudTrimHubPort = new HubPortComboBox { Value = 1 };
            this.chkTrimReversed = new CheckBox { Text = "Reverse motor direction" };
            this.chkTrimAccelerate = new CheckBox { Text = "Accelerate as the wheel spins", Checked = true };
            this.sldTrimAccelerate = new SettingSlider(0, 100, 1, 50);
            this.chkTrimReverseStop = new CheckBox { Text = "Reverse on stop", Checked = true };
            this.sldTrimReverseStop = new SettingSlider(0, Custom_TrimWheel.MaxReverseOnStopMs, 1, 250, boxIncrement: 10);
            this.txtTrimDirtyUp = SpecialNud(0, 1, 2, 0.05M);
            this.txtTrimDirtyDown = SpecialNud(0, 1, 2, 0.05M);
            this.txtTrimCleanUp = SpecialNud(0, 1, 2, 0.05M);
            this.txtTrimCleanDown = SpecialNud(0, 1, 2, 0.05M);
            this.txtTrimAPClean = SpecialNud(0, 1, 2, 0.05M);
            this.txtTrimAPDirty = SpecialNud(0, 1, 2, 0.05M);
            this.nudTrimRangeMin = SpecialNud(-1, 1, 2, 0.05M);
            this.nudTrimRangeMax = SpecialNud(-1, 1, 2, 0.05M);
            this.chkTrimEncoder = new CheckBox { Text = "Use an encoder for the manual trim wheel position" };
            this.cboTrimEncHub = new ModernComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            this.nudTrimEncHubPort = new HubPortComboBox { Value = 1 };
            this.nudTrimEncChannel = SpecialNud(0, 63, 0, 1);
            this.nudTrimEncScale = SpecialNud(-100000, 100000, 4, 0.1M);

            t.Section("Motor");
            t.Add("Phidget", this.cboTrimHub, "Hub the trim motor is connected to, or its USB controller.", full: true);
            t.Add("Hub port", this.nudTrimHubPort);
            t.AddCheck(this.chkTrimReversed);
            t.AddCheck(this.chkTrimAccelerate, "Speed up the longer the wheel keeps turning.", full: true);
            SliderRow(t, "Acceleration", this.sldTrimAccelerate, "How quickly the wheel gets to full speed: from about 15 seconds (0) to 1 second (100). 50 takes about 4 seconds.");
            t.AddCheck(this.chkTrimReverseStop, "Drive the motor the other way for a moment when the trim stops, so the wheel does not coast on.", full: true);
            SliderRow(t, "Reverse time (ms)", this.sldTrimReverseStop, "How long the motor is driven the other way. Longer stops a heavy wheel better; too long turns it back.");
            this.chkTrimAccelerate.CheckedChanged += (s, e) => t.SetVisible(this.sldTrimAccelerate, this.chkTrimAccelerate.Checked);
            this.chkTrimReverseStop.CheckedChanged += (s, e) => t.SetVisible(this.sldTrimReverseStop, this.chkTrimReverseStop.Checked);
            t.Section("Speeds (0–1)");
            t.Add("Dirty up", this.txtTrimDirtyUp);
            t.Add("Dirty down", this.txtTrimDirtyDown);
            t.Add("Clean up", this.txtTrimCleanUp);
            t.Add("Clean down", this.txtTrimCleanDown);
            t.Add("Autopilot clean", this.txtTrimAPClean, "Speed with the autopilot on, clean configuration.");
            t.Add("Autopilot dirty", this.txtTrimAPDirty, "Speed with the autopilot on, dirty configuration.");
            t.Section("Range (-1 to 1)");
            t.Add("Minimum", this.nudTrimRangeMin);
            t.Add("Maximum", this.nudTrimRangeMax);
            t.Section("Encoder (optional)");
            t.AddCheck(this.chkTrimEncoder, null, full: true);
            t.Add("Phidget", this.cboTrimEncHub, "Hub the encoder is connected to, or the USB Phidget it is on.", full: true);
            t.Add("Hub port", this.nudTrimEncHubPort);
            t.Add("Channel", this.nudTrimEncChannel);
            t.Add("Scale factor", this.nudTrimEncScale);
            this.chkTrimEncoder.CheckedChanged += (s, e) =>
            {
                bool on = this.chkTrimEncoder.Checked;
                this.cboTrimEncHub.Enabled = this.nudTrimEncHubPort.Enabled = this.nudTrimEncChannel.Enabled = this.nudTrimEncScale.Enabled = on;
            };
            this.pnlSpecialTrim.Controls.Add(t);
            host.Controls.Add(this.pnlSpecialTrim);

            // ── Parking Brake (CustomParkingBrakeInstance) ──
            this.pnlSpecialBrake = NewEditorPanel();
            var b = new FormGrid(_tips);
            this.txtBrakeSwitchVar = new ModernTextBox();
            this.txtBrakeRelayVar = new ModernTextBox();
            this.txtBrakeReleaseVar = new ModernTextBox();
            this.txtBrakeToeThresh = SpecialNud(0, 65535, 0, 10);
            this.txtBrakeReleaseThresh = SpecialNud(0, 65535, 0, 10);
            this.txtBrakeReleaseDelay = SpecialNud(0, 600000, 0, 10);
            this.txtBrakeReleaseMaxTime = SpecialNud(0, 600000, 0, 100);

            b.Section("Variables");
            b.AddHint("These are variable names, not ProSim DataRefs. Under I/O Mappings, set Connect to = Variable (name) " +
                      "on an Input for the switch, and on an Output for the relay and for the release, then type the same names here " +
                      "(capitals and spaces count).");
            b.Add("Switch", this.txtBrakeSwitchVar, "Variable name of the Input wired to the parking brake switch (its Active value must be 1).", full: true);
            b.Add("Relay", this.txtBrakeRelayVar, "Variable name of the Output that drives the brake relay.", full: true);
            b.Add("Release", this.txtBrakeReleaseVar, "Variable name of the Output that drives the release solenoid. Leave empty to never drive a release.", full: true);
            b.Section("Toe brakes");
            b.Add("Engage threshold", this.txtBrakeToeThresh, "The relay turns on when both toe brakes are pressed past this, the switch is on and ProSim's parking brake is not set yet.");
            b.Add("Release threshold", this.txtBrakeReleaseThresh, "Not used at the moment: the release follows ProSim's own parking brake release.");
            b.Section("Release timing");
            b.Add("Delay (ms)", this.txtBrakeReleaseDelay, "Wait this long after ProSim releases the parking brake before driving the release.");
            b.Add("Max on time (ms)", this.txtBrakeReleaseMaxTime, "Stop driving the release after this long (0 = leave it on).");
            this.pnlSpecialBrake.Controls.Add(b);
            host.Controls.Add(this.pnlSpecialBrake);

            this.btnDeleteSpecial = new ModernButton { Text = "Delete", Kind = ButtonKind.Danger, Size = new Size(88, 32) };
            this.btnSaveSpecial = new ModernButton { Text = "Save", Kind = ButtonKind.Primary, Size = new Size(104, 32) };
            _tips.SetToolTip(this.btnSaveSpecial, "Save (Ctrl+S)");
            editor.Controls.Add(Theme.ActionBar(this.btnDeleteSpecial, this.btnSaveSpecial), 0, 2);

            layout.Controls.Add(card, 0, 1);
            this.pnlPageSpecial.Controls.Add(layout);
        }

        private static NumericUpDown SpecialNud(decimal min, decimal max, int decimals, decimal increment)
        {
            return new ModernNumeric { Minimum = min, Maximum = max, DecimalPlaces = decimals, Increment = increment };
        }

        // ══════════════════════════════════════════════════════════════════════
        //  Settings
        // ══════════════════════════════════════════════════════════════════════
        private void InitializeSettingsPage_Custom()
        {
            Theme.StylePage(this.pnlPageSettings);

            var card = new Card { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(16, 12, 16, 12), Margin = new Padding(0) };
            var stack = NewLayout(1, 3);
            stack.Dock = DockStyle.Top;
            stack.AutoSize = true;
            stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            stack.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            stack.Controls.Add(NewCardTitle("Dimmable and blinking outputs"), 0, 0);

            this.txtBlinkFast = new ModernNumeric { Minimum = 0, Maximum = 65535, Value = 300 };
            this.txtBlinkSlow = new ModernNumeric { Minimum = 0, Maximum = 65535, Value = 600 };
            this.txtDefaultDim = new ModernNumeric { Minimum = 0, Maximum = 65535, Value = 0 };
            var grid = new FormGrid(_tips);
            grid.Add("Fast blink (ms)", this.txtBlinkFast, "Interval of outputs configured to blink fast.");
            grid.Add("Slow blink (ms)", this.txtBlinkSlow, "Interval of outputs configured to blink slowly.");
            grid.Add("Default dim", this.txtDefaultDim, "Voltage ratio used by dimmed outputs that do not set their own.");
            stack.Controls.Add(grid, 0, 1);
            stack.Controls.Add(new Label
            {
                Text = "Changes on this page are saved automatically.", Font = Theme.Small, ForeColor = Theme.Muted,
                AutoSize = true, Margin = new Padding(0, 8, 0, 0), UseMnemonic = false,
            }, 0, 2);

            card.Controls.Add(stack);

            this.btnResetWindow = new ModernButton { Text = "Reset window position", Kind = ButtonKind.Secondary, Size = new Size(170, 32), Margin = new Padding(0) };
            _tips.SetToolTip(this.btnResetWindow, "Go back to the default size, centered on the main monitor.");
            var windowCard = NewSettingsCard("Window", NewSettingsNote("The window opens where you left it, with the same size. If you can't see it, hold Shift, " +
                "right-click its taskbar button and choose \"Reset window position\"."), this.btnResetWindow);

            this.btnCheckUpdates = new ModernButton { Text = "Check for updates", Kind = ButtonKind.Secondary, Size = new Size(170, 32), Margin = new Padding(0) };
            _tips.SetToolTip(this.btnCheckUpdates, "Look on GitHub for a newer version. It asks before it installs anything.");
            this.lblUpdateStatus = NewSettingsNote("");
            var updatesCard = NewSettingsCard("Updates", this.lblUpdateStatus, this.btnCheckUpdates);

            // added last = docks on top, so from the bottom up
            this.pnlPageSettings.Controls.Add(updatesCard);
            this.pnlPageSettings.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 12 });
            this.pnlPageSettings.Controls.Add(windowCard);
            this.pnlPageSettings.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 12 });
            this.pnlPageSettings.Controls.Add(card);
        }

        // A card with a title, a line of text and a button
        private static Card NewSettingsCard(string title, Label note, ModernButton button)
        {
            var card = new Card { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(16, 12, 16, 12), Margin = new Padding(0) };
            var stack = NewLayout(1, 3);
            stack.Dock = DockStyle.Top;
            stack.AutoSize = true;
            stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            stack.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            stack.Controls.Add(NewCardTitle(title), 0, 0);
            stack.Controls.Add(note, 0, 1);
            stack.Controls.Add(button, 0, 2);
            card.Controls.Add(stack);
            return card;
        }

        private static Label NewSettingsNote(string text)
        {
            return new Label { Text = text, Font = Theme.Small, ForeColor = Theme.Muted, AutoSize = true, Margin = new Padding(0, 0, 0, 8), UseMnemonic = false };
        }

        #endregion

        // ── Sidebar Controls ──────────────────────────────────────────────
        private Panel pnlSidebar;
        private Label lblLogo;
        private Label lblLogoSub;
        private ModernButton btnNavDashboard;
        private ModernButton btnNavHubs;
        private ModernButton btnNavDevices;
        private ModernButton btnNavSpecial;
        private ModernButton btnNavSettings;
        private Label lblSidebarVersion;
        private Label lblSidebarStatus;

        // Content panel
        private Panel pnlMainContent;

        // ── Pages Panels ──────────────────────────────────────────────────
        private Panel pnlPageDashboard;
        private Panel pnlPageHubs;
        private Panel pnlPageDevices;
        private Panel pnlPageSpecial;
        private Panel pnlPageSettings;
        private ModernButton btnResetWindow;

        // (Dashboard Page Controls)
        private Panel cardProsimConn;
        private Label lblProsimIPLabelOnDash;
        private TextBox txtProsimIP;
        private ModernButton btnConnectProsim;
        private ModernButton btnSaveProsimIP;
        private Label connectionStatusLabel; // Preserve name

        private TabStrip flowDashboardTabs;
        private ModernButton btnTabStatus;
        private ModernButton btnTabLog;
        private Panel pnlStatusView;
        private StatusBoard statusBoard;

        private Panel cardLogs;
        private Label lblLogsTitle;
        private LogView txtLog; // Preserve name
        private ModernButton btnLogClear; // Preserve name
        private ModernButton btnLogOk; // Preserve name

        // (Hubs Page Controls)
        private DataGridView dgvConfiguredHubs;
        private ListView lvDiscoveredHubs;
        private ModernButton btnScan;
        private ModernButton btnDeleteHub;
        private ModernButton btnAddFromDiscovered;
        private ModernButton btnAddManually;
        private Label lblNoHubs;
        private Label lblScanStatus;

        // (Devices Page Controls)
        private TabStrip flowCategories;
        private DeviceGridList lstDevices;
        private TextBox txtDeviceSearch;
        private Label lblDeviceCount;
        private Panel pnlDeviceEditorCard;
        private ModernButton btnAddDevice;
        private ModernButton btnDeleteDevice;
        private ModernButton btnSaveDevice;

        // Core fields for Device Editor
        private Label lblCardItemTitle;
        private Label lblEditorStatus;
        private ComboBox cboDeviceHub;
        private HubPortComboBox nudDeviceHubPort;
        private ComboBox cboDeviceChannel;
        private ProsimRefBox txtDeviceProsimRef;
        private ComboBox cboDeviceSource;
        private TextBox txtDeviceVariable;

        // Type-specific blocks (shown per category)
        private FormGrid pnlGeneralProperties;
        private Panel pnlAdvancedProperties_Inputs;
        private Panel pnlAdvancedProperties_MultiInputs;
        private Panel pnlAdvancedProperties_Outputs;
        private Panel pnlAdvancedProperties_Voltages;
        private Panel pnlAdvancedProperties_Simple;
        private FormGrid gridOutputs, gridVoltage, gridSimple, gridInputs;   // gridOutputs / gridInputs hold only the "Advanced" rows
        private FoldHeader foldInputsAdvanced, foldOutputsAdvanced;
        private Control sectionOutputBrightness;

        // Specific editor fields (Inputs)
        private NumericUpDown txtInputValue;
        private NumericUpDown txtOffInputValue;
        private TextBox txtInputApiCall;
        private TextBox txtInputOffApiCall;
        private Control sectionInputAlso;
        private TextBox txtInputRef2;
        private TextBox txtInputRef3;

        // Specific editor fields (Outputs & Gates)
        private CheckBox chkOutputInverse;
        private NumericUpDown txtOutputDelayOn;
        private NumericUpDown txtOutputMaxTimeOn;
        private ProsimRefBox txtOutputRefOff;
        private ProsimRefBox txtOutputRef2;
        private ComboBox cboGateOperator;
        private NumericUpDown txtValueOn;
        private NumericUpDown txtValueOff;
        private NumericUpDown txtValueDim;
        private TextBox txtOutputFreq;
        private Control sectionOutputRefs;

        // Specific editor fields (Voltages In & Out)
        private NumericUpDown txtVoltageMax;
        private TextBox txtVoltageInputPoints;
        private TextBox txtVoltageOutputPoints;
        private ComboBox cboVoltageInterpolation;
        private NumericUpDown txtVoltageMinChange;
        private NumericUpDown txtVoltageInterval;
        private NumericUpDown txtVoltageCurvePower;
        private CheckBox chkVoltageUseRange;
        private NumericUpDown txtVoltageScale;
        private NumericUpDown txtVoltageOffset;
        private CheckBox chkVoltageUseSinCos;
        private NumericUpDown txtVoltageAmplitude;
        private CheckBox chkVoltageWrap360;

        // Specific editor fields (Encoders & Buttons)
        private SettingSlider sldEncoderSpeed;
        private SettingSlider sldEncoderRate;
        private CheckBox chkEncoderReversed;
        private TextBox txtButtonName;
        private ComboBox cboButtonType;
        private ComboBox cboButtonSwitch;
        private Label lblButtonSwitchInfo;
        private ModernNumeric txtButtonOnValue, txtButtonOffValue;

        // Special settings tabs controls
        private TabStrip flowSpecialTabs;
        private Label lblSpecialTitle;
        private Label lblSpecialStatus;
        private Panel pnlSpecialTrim;
        private Panel pnlSpecialBrake;
        private ModernButton btnSaveSpecial;
        private ModernButton btnDeleteSpecial;
        private ComboBox cboTrimHub;
        private HubPortComboBox nudTrimHubPort;
        private NumericUpDown nudTrimRangeMin;
        private NumericUpDown nudTrimRangeMax;
        private CheckBox chkTrimEncoder;
        private ComboBox cboTrimEncHub;
        private HubPortComboBox nudTrimEncHubPort;
        private NumericUpDown nudTrimEncChannel;
        private NumericUpDown nudTrimEncScale;
        private CheckBox chkTrimReversed;
        private CheckBox chkTrimAccelerate;
        private SettingSlider sldTrimAccelerate;
        private CheckBox chkTrimReverseStop;
        private SettingSlider sldTrimReverseStop;
        private NumericUpDown txtTrimDirtyUp;
        private NumericUpDown txtTrimDirtyDown;
        private NumericUpDown txtTrimCleanUp;
        private NumericUpDown txtTrimCleanDown;
        private NumericUpDown txtTrimAPClean;
        private NumericUpDown txtTrimAPDirty;

        private TextBox txtBrakeSwitchVar;
        private TextBox txtBrakeRelayVar;
        private TextBox txtBrakeReleaseVar;
        private NumericUpDown txtBrakeToeThresh;
        private NumericUpDown txtBrakeReleaseThresh;
        private NumericUpDown txtBrakeReleaseDelay;
        private NumericUpDown txtBrakeReleaseMaxTime;

        private NumericUpDown txtBlinkFast;
        private NumericUpDown txtBlinkSlow;
        private NumericUpDown txtDefaultDim;
    }
}
