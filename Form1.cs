namespace Phidgets2Prosim
{
    using System;
    using System.Diagnostics;
    using System.Windows.Forms;
    using System.Drawing;
    using System.Collections.Generic;
    using System.IO;
    using System.ComponentModel;
    using System.Linq;
    using System.Threading.Tasks;

    public partial class Form1 : Form
    {
        // ── Services ──────────────────────────────────────────────────────────────
        private readonly ConfigRepository     _config  = new ConfigRepository();
        private readonly ProSimService        _prosim  = new ProSimService();
        private readonly HubManager           _hubs;
        private readonly PhidgetsDeviceService _devices;

        // ── Retained for special / custom devices ────────────────────────────────
        private Custom_TrimWheel    trimWheel    => _devices?.TrimWheel;
        private Custom_ParkingBrake customParkingBrake => _devices?.ParkingBrake;

        // ── UI state ──────────────────────────────────────────────────────────────
        private volatile bool _configsInsLoaded = false;   // changed in QueueDeviceWork only
        private string _activeDeviceCategory  = "Outputs";
        private readonly HubWorkflowService _hubWorkflow = new HubWorkflowService();
        private List<DiscoveredHubInfo> _discoveredHubs = new List<DiscoveredHubInfo>();
        private bool _isLoadingHubsGrid = false;
        private bool _hubsScanned = false;
        private bool _isScanningHubs = false;
        private object _currentEditingDeviceTag = null;
        private readonly UiLog _log = new UiLog();   // created first: services log into it before the controls exist
        private TaskbarBadge _badge;
        private readonly WindowPlacement _placement;
        private readonly ErrorBadgeState _badgeState = new ErrorBadgeState();
        private readonly HubPresenceMonitor _hubMonitor = new HubPresenceMonitor();
        private readonly Timer _statusTimer = new Timer { Interval = 1000 };
        private Config _statusCfg;                      // config.yaml as last read for the status board
        private DateTime _statusCfgStamp = DateTime.MinValue;

        // ── Constructor ──────────────────────────────────────────────────────────
        public Form1()
        {
            _config.EnsureExists(); // first run: start from a blank config.yaml so saving works

            _hubs    = new HubManager(_config);
            _devices = new PhidgetsDeviceService(_prosim.Connection);

            // Wire service logging to UI
            _config.InfoLog  += DisplayInfoLog;
            _config.ErrorLog += DisplayErrorLog;
            _prosim.InfoLog  += DisplayInfoLog;
            _prosim.ErrorLog += DisplayErrorLog;
            _hubs.InfoLog    += DisplayInfoLog;
            _hubs.ErrorLog   += DisplayErrorLog;
            _devices.InfoLog  += DisplayInfoLog;
            _devices.ErrorLog += DisplayErrorLog;

            // Wire ProSim events
            _prosim.Connected    += OnProSimConnected;
            _prosim.Disconnected += OnProSimDisconnected;
            _prosim.SimPauseChanged += OnSimPauseChanged;

            ProsimRefCatalog.LoadCache(); // offline suggestions until ProSim connects and refreshes the list
            InitializeComponent();
            InitShortcutsSidebar();
            _log.Attach(txtLog);
            this.Icon = Properties.Resources.ph2pr;
            // Voltage In: picking a DataRef whose description ends in "[0 - 1024]" sets the curve's max output to 1024
            txtDeviceProsimRef.RefPicked += (box, r) =>
            {
                if (_activeDeviceCategory == "Voltage In" && ProsimRefCatalog.TryParseMax(r.Description, out double max))
                    txtVoltageMax.Value = Math.Max(txtVoltageMax.Minimum, Math.Min(txtVoltageMax.Maximum, (decimal)max));
            };
            _placement = new WindowPlacement(this, DisplayErrorLog);   // opens where it was last time
            btnResetWindow.Click += (s, e) => _placement.Reset();
            InitUpdates();
            this.Shown     += new EventHandler(Form1_Shown);
            this.FormClosed += new FormClosedEventHandler(Form1_Closed);

            // Wire sidebar navigation
            btnNavDashboard.Click += (s, e) => Navigate(pnlPageDashboard, btnNavDashboard, RefreshStatusBoard);
            btnNavHubs.Click      += (s, e) => Navigate(pnlPageHubs,      btnNavHubs);
            btnNavDevices.Click   += (s, e) => Navigate(pnlPageDevices,   btnNavDevices, OnDevicesPageShown);
            btnNavSpecial.Click   += (s, e) => Navigate(pnlPageSpecial,   btnNavSpecial, OnSpecialPageShown);
            WireSpecialPage();
            btnNavSettings.Click  += (s, e) => Navigate(pnlPageSettings,  btnNavSettings);

            // The sidebar shows the ProSim status on every page: mirror the dashboard label
            connectionStatusLabel.TextChanged      += (s, e) => lblSidebarStatus.Text = connectionStatusLabel.Text;
            connectionStatusLabel.ForeColorChanged += (s, e) => lblSidebarStatus.ForeColor = connectionStatusLabel.ForeColor;

            // Wire log buttons
            btnLogClear.Click += (s, e) => _log.Clear();
            btnLogOk.Click    += (s, e) => _log.Acknowledge();

            // Dashboard: Status is the default tab, the console log sits behind the second one
            btnTabStatus.Click += (s, e) => ShowDashboardTab(false);
            btnTabLog.Click    += (s, e) => ShowDashboardTab(true);
            _badge = new TaskbarBadge(this);   // red dot on the taskbar button while the log has unseen errors
            _log.UnseenErrorsChanged += UpdateLogTabText;
            statusBoard.Navigate += OnStatusBoardNavigate;
            _hubMonitor.ErrorLog += DisplayErrorLog;
            _hubMonitor.Appeared += OnDevicesAppeared;
            _statusTimer.Tick += (s, e) => RefreshStatusBoard();
            ShowDashboardTab(false);

            // Wire Dashboard – ProSim connection
            btnSaveProsimIP.Click    += BtnSaveProsimIP_Click;
            btnConnectProsim.Click   += BtnConnectProsim_Click;

            // A Phidget known to be on USB has no hub port: its mappings always use "USB"
            LinkPortToHub(cboDeviceHub, nudDeviceHubPort);
            LinkPortToHub(cboDeviceHub, nudDcViHubPort);   // the DC motor's sensor is on the same Phidget as the motor
            LinkPortToHub(cboTrimHub, nudTrimHubPort);
            LinkPortToHub(cboTrimEncHub, nudTrimEncHubPort);

            // Wire Phidgets page
            btnDeleteHub.Click        += BtnDeleteHub_Click;
            btnScan.Click             += BtnScan_Click;
            btnAddFromDiscovered.Click += BtnAddFromDiscovered_Click;
            btnAddManually.Click      += (s, e) => ShowManualPhidgetForm(true);
            lvDiscoveredHubs.SelectedIndexChanged += (s, e) => UpdateHubButtons();
            lvDiscoveredHubs.DoubleClick += (s, e) => BtnAddFromDiscovered_Click(s, e);
            dgvConfiguredHubs.SelectionChanged += (s, e) => UpdateHubButtons();
            dgvConfiguredHubs.KeyDown += DgvConfiguredHubs_KeyDown;
            dgvConfiguredHubs.CurrentCellDirtyStateChanged += DgvConfiguredHubs_CurrentCellDirtyStateChanged;
            dgvConfiguredHubs.CellValueChanged += DgvConfiguredHubs_CellValueChanged;
            // Enabled connects to a hub's network server; a USB Phidget has none, so there is nothing to untick
            dgvConfiguredHubs.CellBeginEdit += (s, e) => e.Cancel = dgvConfiguredHubs.Rows[e.RowIndex].DataBoundItem is PhidgetsHubInst h && h.Usb;

            // Wire Devices page category filter
            foreach (Control c in flowCategories.Controls)
                if (c is Button catBtn)
                    catBtn.Click += CatBtn_Click;

            // Wire device list & editor buttons
            lstDevices.SelectedIndexChanged += LstDevices_SelectedIndexChanged;
            btnAddDevice.Click    += BtnAddDevice_Click;
            btnDeleteDevice.Click += BtnDeleteDevice_Click;
            btnSaveDevice.Click   += BtnSaveDevice_Click;
            txtDeviceSearch.TextChanged += TxtDeviceSearch_TextChanged;
            txtDeviceSearch.HandleCreated += (s, e) => SendMessage(txtDeviceSearch.Handle, EM_SETCUEBANNER, (IntPtr)1, "Search mappings…");
            txtDeviceSearch.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { txtDeviceSearch.Clear(); e.SuppressKeyPress = true; } };
            lstDevices.KeyDown += (s, e) => { if (e.KeyCode == Keys.Delete) { BtnDeleteDevice_Click(s, EventArgs.Empty); e.Handled = true; } };
            UpdateEditorButtons();
            InitMultiInputEditor();
            InitInputTest();

            // Show Dashboard first
            ShowPage(pnlPageDashboard, btnNavDashboard);
        }

        // ── Navigation ────────────────────────────────────────────────────────────
        private ModernButton _activeNavBtn = null;

        // A sidebar click: swap the page and fill it with painting paused, so the old page, an empty area or a
        // half-filled page never flash by; the content area repaints once with the finished page
        private void Navigate(Panel page, ModernButton navBtn, Action shown = null)
        {
            PausePainting(pnlMainContent, () =>
            {
                ShowPage(page, navBtn);
                shown?.Invoke();
            });
        }

        private void ShowPage(Panel page, ModernButton navBtn)
        {
            // Hide all pages
            pnlPageDashboard.Visible = false;
            pnlPageHubs.Visible      = false;
            pnlPageDevices.Visible   = false;
            pnlPageSpecial.Visible   = false;
            pnlPageSettings.Visible  = false;

            // Highlight active nav button
            Theme.Select(pnlSidebar, navBtn);
            _activeNavBtn = navBtn;

            page.Visible = true;
            page.BringToFront();

            // Lazy-populate on first visit
            if (page == pnlPageHubs)
            {
                LoadHubsGrid();
                // Phidgets are mostly added from the search, so look for them as soon as the page is first opened
                if (!_hubsScanned) BtnScan_Click(null, EventArgs.Empty);
            }
            if (page == pnlPageDevices) LoadDeviceListForCategory(_activeDeviceCategory);
            if (page == pnlPageSettings) LoadSettingsPage();
        }

        // ── ProSim Connection ─────────────────────────────────────────────────────
        private void BtnSaveProsimIP_Click(object sender, EventArgs e)
        {
            string ip = txtProsimIP.Text.Trim();
            if (string.IsNullOrWhiteSpace(ip)) return;
            _config.SaveProSimIP(ip);
        }

        private void BtnConnectProsim_Click(object sender, EventArgs e)
        {
            if (_prosim.IsConnected)
            {
                DisconnectProsim();
                return;
            }

            ConnectProsim();
        }

        private void ConnectProsim()
        {
            string ip = txtProsimIP.Text.Trim();
            if (string.IsNullOrWhiteSpace(ip)) ip = "127.0.0.1";
            connectionStatusLabel.Text = "● CONNECTING TO " + ip;
            connectionStatusLabel.ForeColor = Color.FromArgb(14, 165, 233);
            btnConnectProsim.Text = "Connecting...";
            btnConnectProsim.Kind = ButtonKind.Primary;
            btnConnectProsim.Enabled = false;
            _ = _prosim.ConnectAsync(ip);
        }

        private void DisconnectProsim()
        {
            QueueDeviceWork("unloading inputs", () =>
            {
                UnloadInputs();
                DisplayInfoLog("ProSim input devices unloaded (disconnect requested).");
            });
            _prosim.Disconnect();
            UpdateStatusLabel();   // logs "ProSim DISCONNECTED" and switches the button to Connect
        }

        private void OnProSimConnected()
        {
            BeginInvoke(new MethodInvoker(UpdateStatusLabel));
            Task.Run(() =>
            {
                try
                {
                    int n = ProsimRefCatalog.Load(_prosim.Connection);
                    DisplayInfoLog($"Loaded {n} ProSim DataRefs for auto-complete.");
                }
                catch (Exception ex) { DisplayErrorLog("Could not load ProSim DataRef list: " + ex.Message); }
            });
            BeginInvoke(new MethodInvoker(() =>
            {
                StopInputTests();   // the saved config takes priority over a running test
                QueueDeviceWork("loading inputs", LoadInputs)
                    .ContinueWith(_ => StartMotorsWhenDevicesSettle(), TaskScheduler.Default);
            }));
        }

        // ── Device work ───────────────────────────────────────────────────────────
        // Opening and closing devices can take seconds: it runs off the UI thread, one piece after the other, in the order it was
        // asked for (so the last save wins, and a disconnect is never overtaken by a load). Call it on the UI thread.
        private Task _deviceWork = Task.CompletedTask;
        private volatile bool _closing;   // the app is closing: nothing is opened any more, only ShutDown runs

        private Task QueueDeviceWork(string what, Action work)
        {
            return _deviceWork = _deviceWork.ContinueWith(_ =>
            {
                if (_closing) return;
                try { work(); }
                catch (Exception ex) { DisplayErrorLog("Error " + what + ": " + ex.Message); }
            }, TaskScheduler.Default);
        }

        // Opens the inputs of the saved config, unless they are open or ProSim is not connected (any more). In QueueDeviceWork only.
        private void LoadInputs()
        {
            if (_configsInsLoaded || !_prosim.IsConnected) return;
            _devices.LoadInputDevices(_config.Load());
            _configsInsLoaded = true;
            if (!IsDisposed) BeginInvoke(new Action(RefreshStatusBoard));
        }

        // In QueueDeviceWork only
        private void UnloadInputs()
        {
            if (!_configsInsLoaded) return;
            _devices.UnloadInputDevices();
            _configsInsLoaded = false;
        }

        // Motors open last: one that does not answer holds up the Phidget library for ~10 s per attempt, and every other
        // channel waiting to open (on any hub) waits with it. Wait (up to 15 s) for the inputs to finish opening first.
        private async Task StartMotorsWhenDevicesSettle()
        {
            try
            {
                await PhidgetDevice.WaitForOpensToSettle(15000);
                _devices.StartMotors();   // no-op when they were already started
            }
            catch (Exception ex) { DisplayErrorLog("Error starting motors: " + ex.Message); }
        }

        // A hub became visible (it came back after losing power or its network, or was switched on late), or a device came
        // back on a port of a hub that stayed (a motor controller whose own power supply was switched back on): whatever
        // there gave up opening is opened again. Driven by the Phidget22 Manager's attach events, so nothing is polled; the
        // hubs that are there at startup arrive here too, which costs nothing (no open has given up yet).
        private async void OnDevicesAppeared(Arrivals back)
        {
            try
            {
                if (IsDisposed) return;
                int n = await _devices.ReopenMissing(back);
                if (n > 0 && !IsDisposed) BeginInvoke(new Action(RefreshStatusBoard));
            }
            catch (Exception ex) { DisplayErrorLog("Re-opening devices after a hub came back failed: " + ex.Message); }
        }

        private void OnProSimDisconnected()
        {
            BeginInvoke(new MethodInvoker(UpdateStatusLabel));
            BeginInvoke(new MethodInvoker(() => QueueDeviceWork("unloading inputs", UnloadInputs)));
        }

        private void OnSimPauseChanged(bool paused)
        {
            trimWheel?.Pause(paused);
            BeginInvoke(new MethodInvoker(UpdatePauseLabel));
        }

        void UpdateStatusLabel()
        {
            UpdateShortcutsEnabled();
            if (_prosim.IsConnected)
            {
                UpdatePauseLabel();
                btnConnectProsim.Text = "Disconnect";
                btnConnectProsim.Kind = ButtonKind.Danger;
                btnConnectProsim.Enabled = true;
            }
            else
            {
                DisplayInfoLog("ProSim DISCONNECTED");
                connectionStatusLabel.Text      = "● DISCONNECTED";
                connectionStatusLabel.ForeColor = Color.FromArgb(239, 68, 68);
                btnConnectProsim.Text = "Connect";
                btnConnectProsim.Kind = ButtonKind.Primary;
                btnConnectProsim.Enabled = true;
                RefreshStatusBoard();
            }
        }

        void UpdatePauseLabel()
        {
            if (!_prosim.IsConnected) return;
            if (_prosim.IsPaused)
            {
                DisplayInfoLog("ProSim Paused");
                connectionStatusLabel.Text      = "● PAUSED";
                connectionStatusLabel.ForeColor = Color.OrangeRed;
            }
            else
            {
                connectionStatusLabel.Text      = "● CONNECTED";
                connectionStatusLabel.ForeColor = Color.FromArgb(16, 185, 129);
            }
            RefreshStatusBoard();
        }

        // ── Dashboard: Status / Console log ───────────────────────────────────────
        private void ShowDashboardTab(bool log)
        {
            Theme.Select(flowDashboardTabs, log ? btnTabLog : btnTabStatus);
            cardLogs.Visible = log;
            pnlStatusView.Visible = !log;
            if (!log) RefreshStatusBoard();
        }

        // "Console log (3)" while there are errors nobody has acknowledged yet
        private void UpdateLogTabText()
        {
            int n = _log.UnseenErrors;
            _badge?.Show(_badgeState.OnLogErrors(n));   // a new error sets it; clearing / acknowledging the log clears it
            string text = n > 0 ? $"Console log ({(n > 99 ? "99+" : n.ToString())})" : "Console log";
            if (btnTabLog.Text == text) return;
            btnTabLog.Text = text;
            int w = TextRenderer.MeasureText(text, Theme.Semibold, new Size(int.MaxValue, 32), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
            btnTabLog.Width = w + 26;
        }

        private void OnStatusBoardNavigate(string target)
        {
            if (!target.StartsWith("category:")) return;
            string category = target.Substring("category:".Length);
            if (category == DeviceCategories.TrimWheel) { btnNavSpecial.PerformClick(); return; }
            btnNavDevices.PerformClick();
            var tab = flowCategories.Controls.OfType<Button>().FirstOrDefault(b => (b.Tag?.ToString() ?? b.Text) == category);
            tab?.PerformClick();
        }

        // Rebuilds the status board from the running devices (cheap: the timer calls it every second while it is visible)
        private void RefreshStatusBoard()
        {
            if (IsDisposed) return;
            if (InvokeRequired) { BeginInvoke(new Action(RefreshStatusBoard)); return; }

            try
            {
                var stamp = _config.LastWriteUtc;
                if (_statusCfg == null || stamp != _statusCfgStamp)
                {
                    _statusCfg = _config.Load();
                    _statusCfgStamp = stamp;
                }

                // Evaluated on every tick, also when another page is shown: the taskbar badge follows it
                bool watching = _hubMonitor.StartedAt.HasValue;
                var snapshot = StatusBuilder.Build(
                    _devices.GetStatusEntries(_statusCfg),
                    _statusCfg?.PhidgetsHubsInstances,
                    watching ? (Func<int, bool>)_hubMonitor.IsPresent : null,
                    _hubMonitor.StartedAt,
                    _prosim.IsConnected,
                    DateTime.Now);
                _badge?.Show(_badgeState.OnStatus(snapshot.Overall == Health.Failed));
                _lastSnapshot = snapshot;

                if (pnlPageDashboard.Visible && pnlStatusView.Visible)
                    statusBoard.SetSnapshot(snapshot);
                if (pnlPageDevices.Visible)
                    ShowFailedRows();
            }
            catch (Exception ex)
            {
                _statusTimer.Stop();   // don't repeat the same error every second
                DisplayErrorLog("Status view failed: " + ex.Message);
            }
        }
        // The latest status (null until the first tick); the I/O Mappings grid colours its rows from it
        private StatusSnapshot _lastSnapshot;

        // Rows whose device is not detected (Failed on the dashboard) show in red on the I/O Mappings grid
        private void ShowFailedRows()
        {
            var health = _lastSnapshot?.HealthByKey;
            lstDevices.ShowFailed(item =>
                health != null && item.StatusKey != null &&
                health.TryGetValue(item.StatusKey, out var h) && h == Health.Failed);
        }

        // ── Logging ────────────────────────────────────────────────────────────────
        private void DisplayErrorLog(string message) => _log.Error(message);
        private void DisplayInfoLog(string message)  => _log.Info(message);

        // ── Form lifecycle ────────────────────────────────────────────────────────
        private void Form1_Load_1(object sender, EventArgs e) { /* layout already handled */ }

        private void Form1_Shown(object sender, EventArgs e)
        {
            string ip = _config.LoadProSimIP();
            if (!string.IsNullOrWhiteSpace(ip)) txtProsimIP.Text = ip;

            bool configReady = CheckAndMigrateConfig();
            if (configReady)
            {
                RefreshShortcuts();
                btnConnectProsim.Text = "Loading...";
                btnConnectProsim.Enabled = false;

                Task.Run(async () =>
                {
                    try
                    {
                        var cfg = _config.Load();
                        _hubs.RegisterHubs(cfg?.PhidgetsHubsInstances);
                        _hubMonitor.Start();   // tells "hub not reachable" apart from "device not detected" on the dashboard
                        int totalOuts = CountStartupOutputDevices(cfg);
                        string prosimIp = string.IsNullOrWhiteSpace(cfg?.GeneralConfig?.ProSimIP) ? "127.0.0.1" : cfg.GeneralConfig.ProSimIP;

                        DisplayInfoLog("Prosim IP: " + prosimIp);
                        DisplayInfoLog("Opening outputs: " + totalOuts);

                        _devices.LoadOutputDevices(cfg);
                        BeginInvoke(new Action(RefreshStatusBoard));

                        // Wait for the outputs to actually attach instead of a fixed delay per device (was (n+10)*40 ms).
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        await Task.Delay(200); // let the constructors queue their opens
                        bool allAttached = await PhidgetDevice.WaitForPendingAttach(8000);
                        DisplayInfoLog(allAttached
                            ? $"Outputs loaded successfully ({sw.ElapsedMilliseconds} ms)"
                            : $"Outputs loaded; {PhidgetDevice.PendingAttachCount} not attached yet (will attach when found)");
                        DisplayInfoLog("Connecting to Prosim");

                        if (!IsDisposed)
                            BeginInvoke(new Action(ConnectProsim));

                        // Normally the motors open once the inputs have (see OnProSimConnected). If ProSim does not
                        // connect, open them anyway after a while.
                        await Task.Delay(30000);
                        if (!_configsInsLoaded && !IsDisposed) await StartMotorsWhenDevicesSettle();
                    }
                    catch (Exception ex)
                    {
                        DisplayErrorLog("Error loading config: " + ex.Message);
                        if (!IsDisposed)
                            BeginInvoke(new Action(() =>
                            {
                                btnConnectProsim.Text = "Connect";
                                btnConnectProsim.Kind = ButtonKind.Primary;
                                btnConnectProsim.Enabled = true;
                            }));
                    }
                });
            }
            else
            {
                DisplayErrorLog("Config is still schema 1.0 – migration was not completed. Please restart and complete the hub migration before connecting.");
            }

            _prosim.SubscribePause();
            LoadSettingsPage();
            _statusTimer.Start();
            RefreshStatusBoard();
        }

        private int CountStartupOutputDevices(Config cfg)
        {
            if (cfg == null) return 0;

            int total = 0;
            total += cfg.PhidgetsOutputInstances?.Count ?? 0;
            total += cfg.PhidgetsAudioInstances?.Count ?? 0;
            total += cfg.PhidgetsGateInstances?.Count ?? 0;
            total += cfg.PhidgetsVoltageOutputInstances?.Count ?? 0;
            total += cfg.PhidgetsBLDCMotorInstances?.Count ?? 0;
            total += cfg.PhidgetsDCMotorInstances?.Count ?? 0;
            total += cfg.PhidgetsServoInstances?.Count ?? 0;
            total += cfg.PhidgetsEncoderInstances?.Count ?? 0;
            total += cfg.PhidgetsButtonInstances?.Count ?? 0;
            total += cfg.PhidgetsLinkInstances?.Count ?? 0;
            if (cfg.CustomTrimWheelInstance != null) total++;
            if (cfg.CustomParkingBrakeInstance != null) total++;

            return total;
        }

        // Before the FormClosing handlers: they stop the running test, which must not re-open what it borrowed
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _closing = true;
            base.OnFormClosing(e);
            if (e.Cancel) _closing = false;
        }

        private void Form1_Closed(object sender, EventArgs e)
        {
            _statusTimer.Stop();
            _statusTimer.Dispose();
            _hubMonitor.Dispose();
            _badge?.Dispose();
            // Let the channels close properly (a few seconds, more when they are still attaching)
            Hide();
            try
            {
                // The motors stop now; the closing waits for a DC motor test to have closed its sensor (closing channels in
                // parallel is harder on the hubs)
                var stopped = Task.Run(() => _devices.StopMotors());
                if (!Task.WhenAll(stopped, _dcTestCleanup).ContinueWith(_ => _devices.ShutDown(), TaskScheduler.Default).Wait(20000)) DisplayErrorLog("Closing: some devices did not close in time.");
            }
            catch (AggregateException ex) { DisplayErrorLog("Error closing the devices: " + ex.GetBaseException().Message); }
            _log.Dispose();
            Debug.WriteLine("closed");
        }

        // ── Phidgets page (hubs and USB Phidgets) ──────────────────────────────────────────────────────────────
        private void LoadHubsGrid()
        {
            try
            {
                _isLoadingHubsGrid = true;
                var hubs = (_hubs.GetAll() ?? new List<PhidgetsHubInst>())
                    .OrderBy(h => h.Name, NaturalComparer.Instance).ThenBy(h => h.Serial).ToList();

                dgvConfiguredHubs.AutoGenerateColumns = false;
                dgvConfiguredHubs.AllowUserToDeleteRows = false;
                dgvConfiguredHubs.AllowUserToResizeRows = false;
                dgvConfiguredHubs.DataSource = null;

                if (dgvConfiguredHubs.Columns.Count == 0)
                {
                    dgvConfiguredHubs.Columns.Add(new DataGridViewTextBoxColumn { Name = "colName", HeaderText = "Name", DataPropertyName = "Name", FillWeight = 50, ReadOnly = true });
                    dgvConfiguredHubs.Columns.Add(new DataGridViewTextBoxColumn { Name = "colSerial", HeaderText = "Serial", DataPropertyName = "Serial", AutoSizeMode = DataGridViewAutoSizeColumnMode.None, Width = 72, ReadOnly = true });
                    dgvConfiguredHubs.Columns.Add(new DataGridViewCheckBoxColumn { Name = "colEnabled", HeaderText = "Enabled", DataPropertyName = "Enabled", AutoSizeMode = DataGridViewAutoSizeColumnMode.None, Width = 72, ReadOnly = false });
                }

                dgvConfiguredHubs.DataSource = new BindingList<PhidgetsHubInst>(hubs);

                dgvConfiguredHubs.ClearSelection();
                lblNoHubs.Visible = hubs.Count == 0;
                dgvConfiguredHubs.Visible = hubs.Count > 0;

                UpdateDiscoveredHubsDisplay();
                UpdateHubButtons();
            }
            catch (Exception ex) { DisplayErrorLog("Error loading the Phidgets list: " + ex.Message); }
            finally { _isLoadingHubsGrid = false; }
        }

        private void DgvConfiguredHubs_CurrentCellDirtyStateChanged(object sender, EventArgs e)
        {
            if (dgvConfiguredHubs.IsCurrentCellDirty)
                dgvConfiguredHubs.CommitEdit(DataGridViewDataErrorContexts.Commit);
        }

        private void DgvConfiguredHubs_CellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (_isLoadingHubsGrid || e.RowIndex < 0 || e.ColumnIndex < 0) return;
            if (dgvConfiguredHubs.Columns[e.ColumnIndex].Name != "colEnabled") return;

            var bound = dgvConfiguredHubs.DataSource as BindingList<PhidgetsHubInst>;
            if (bound == null) return;

            _hubs.SaveAll(bound.ToList());
        }

        // Remove is only possible with a hub selected; Add only with a not-yet-added hub selected
        private void UpdateHubButtons()
        {
            btnDeleteHub.Enabled = dgvConfiguredHubs.SelectedRows.Count > 0;

            var configured = _hubWorkflow.GetConfiguredSerials(_hubs.GetAll());
            btnAddFromDiscovered.Enabled = lvDiscoveredHubs.SelectedItems.Cast<ListViewItem>()
                .Any(i => i.Tag is DiscoveredHubInfo h && !configured.Contains(h.Serial));
        }

        private void BtnDeleteHub_Click(object sender, EventArgs e)
        {
            if (dgvConfiguredHubs.SelectedRows.Count == 0) return;
            if (!(dgvConfiguredHubs.SelectedRows[0].DataBoundItem is PhidgetsHubInst hub)) return;
            if (MessageBox.Show($"Remove '{HubText(hub)}'?\n\nMappings that use it keep their serial number; you can add it again later.",
                    "Remove Phidget", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            _hubs.Delete(hub.Name, hub.Serial);
            LoadHubsGrid();
        }

        private void DgvConfiguredHubs_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Delete) return;
            BtnDeleteHub_Click(sender, EventArgs.Empty);
            e.Handled = true;
            e.SuppressKeyPress = true;
        }

        private async void BtnScan_Click(object sender, EventArgs e)
        {
            if (_isScanningHubs) return;
            _isScanningHubs = true;
            _hubsScanned = true;
            btnScan.Enabled = false;
            btnScan.Text = "Searching…";
            lblScanStatus.ForeColor = Theme.Muted;
            lblScanStatus.Text = "Searching USB and the network… this takes a few seconds.";
            lvDiscoveredHubs.Items.Clear();
            _discoveredHubs = new List<DiscoveredHubInfo>();
            bool failed = false;

            try
            {
                _discoveredHubs = await _hubWorkflow.ScanAsync();
                var listed = _hubs.GetAll();
                if (_hubWorkflow.MarkUsb(listed, _discoveredHubs))
                {
                    _hubs.SaveAll(listed);
                    LoadHubsGrid();
                }
            }
            catch (Exception ex)
            {
                failed = true;
                DisplayErrorLog("Error searching for Phidgets: " + ex.Message);
            }

            _isScanningHubs = false;
            btnScan.Enabled = true;
            btnScan.Text = "Find Phidgets";
            UpdateDiscoveredHubsDisplay();

            if (failed)
            {
                lblScanStatus.ForeColor = Theme.Danger;
                lblScanStatus.Text = "The search failed. Check the console log, then try again.";
            }
            else if (_discoveredHubs.Count == 0)
            {
                lblScanStatus.Text = "Nothing found. Check the USB cable, or the hub's power and network, then search again or add it manually.";
            }
            else
            {
                var configured = _hubWorkflow.GetConfiguredSerials(_hubs.GetAll());   // (once, not once per hub found)
                int fresh = _discoveredHubs.Count(h => !configured.Contains(h.Serial));
                lblScanStatus.Text = fresh == 0
                    ? "All Phidgets found are already in your list."
                    : $"{_discoveredHubs.Count} found. Select one and press Add selected (or double-click it).";
            }
        }

        private void UpdateDiscoveredHubsDisplay()
        {
            if (lvDiscoveredHubs.InvokeRequired) { lvDiscoveredHubs.Invoke(new Action(UpdateDiscoveredHubsDisplay)); return; }

            lvDiscoveredHubs.BeginUpdate();
            lvDiscoveredHubs.Items.Clear();
            var configuredSerials = _hubWorkflow.GetConfiguredSerials(_hubs.GetAll());

            foreach (var hub in _discoveredHubs.OrderBy(h => h.Connection, NaturalComparer.Instance).ThenBy(h => h.Serial))
            {
                var item = new ListViewItem(hub.Serial.ToString());
                item.SubItems.Add(hub.DeviceName);
                item.SubItems.Add(hub.Connection);
                bool added = configuredSerials.Contains(hub.Serial);
                item.SubItems.Add(added ? "✓ Added" : "New");
                item.Tag = hub;
                if (added)
                    item.ForeColor = Color.Gray;
                lvDiscoveredHubs.Items.Add(item);
            }

            lvDiscoveredHubs.EndUpdate();
            UpdateHubButtons();
        }

        private void BtnAddFromDiscovered_Click(object sender, EventArgs e)
        {
            // Already-added hubs are skipped silently: the Status column and the disabled button already say so
            bool anyAdded = false;
            var configuredHubs = _hubs.GetAll();

            foreach (ListViewItem item in lvDiscoveredHubs.SelectedItems)
            {
                var hub = item.Tag as DiscoveredHubInfo;
                if (hub != null && _hubWorkflow.TryAddDiscoveredHub(configuredHubs, hub))
                    anyAdded = true;
            }

            if (!anyAdded) return;

            _hubs.SaveAll(configuredHubs);
            DisplayInfoLog("Phidget(s) added to your list.");
            LoadHubsGrid();
            var nowConfigured = _hubWorkflow.GetConfiguredSerials(configuredHubs);
            if (_discoveredHubs.All(h => nowConfigured.Contains(h.Serial)))
                lblScanStatus.Text = "All Phidgets found are already in your list.";
        }

        // ── Devices / Mapping Studio page ─────────────────────────────────────────
        private bool _devicesPageInitialized;

        private void OnDevicesPageShown()
        {
            if (!_devicesPageInitialized)
            {
                // First visit: open the first category on its empty "new instance" form
                _devicesPageInitialized = true;
                (flowCategories.Controls.OfType<Button>().FirstOrDefault())?.PerformClick();
                return;
            }

            // Hubs are app-wide and may have changed on the Phidgets page: refresh the shared dropdown, keep the selection
            string selected = cboDeviceHub.Text;
            PopulateHubDropdown(cboDeviceHub, Hubs());
            if (cboDeviceHub.Items.Contains(selected)) cboDeviceHub.Text = selected;
        }

        private void CatBtn_Click(object sender, EventArgs e)
        {
            if (!(sender is Button btn)) return;
            _activeDeviceCategory = btn.Tag?.ToString() ?? btn.Text;

            PausePainting(pnlPageDevices, () =>
            {
                // Highlight active category
                Theme.Select(flowCategories, btn);

                LoadDeviceListForCategory(_activeDeviceCategory);

                // Every category opens on the empty "new instance" form
                BtnAddDevice_Click(this, EventArgs.Empty);
            });
        }

        private void LoadDeviceListForCategory(string category)
        {
            lstDevices.Items.Clear();
            lblCardItemTitle.Text = category + " — select or add";
            try
            {
                var cfg = _config.Load();
                if (cfg == null) return;
                var search = txtDeviceSearch.Text.ToLower();

                // Index = position in the config list, so edits/deletes target the right entry
                void Fill<T>(List<T> list, Func<T, string> key, Func<T, string> label)
                {
                    if (list == null) return;
                    for (int i = 0; i < list.Count; i++)
                    {
                        if (search != "" && key(list[i])?.ToLower().Contains(search) != true) continue;
                        lstDevices.Items.Add(new DeviceListItem
                        {
                            Label = label(list[i]), Tag = list[i], Index = i,
                            StatusKey = StatusEntry.KeyOf(list[i]),
                        });
                    }
                }

                switch (category)
                {
                    case "Outputs":
                        Fill(cfg.PhidgetsOutputInstances, x => RefOrVariable(x), x => BuildDeviceListLabel(x.Serial, x.HubPort, x.Channel, RefOrVariable(x)));
                        break;
                    case "Inputs":
                        Fill(cfg.PhidgetsInputInstances, x => RefOrVariable(x), x => BuildDeviceListLabel(x.Serial, x.HubPort, x.Channel, RefOrVariable(x)));
                        break;
                    case "Encoders":
                        Fill(cfg.PhidgetsEncoderInstances, x => x.ProsimDataRef, x => BuildDeviceListLabel(x.Serial, x.HubPort, x.Channel, ProsimRefCatalog.WithoutPrefix(x.ProsimDataRef, ProsimRefCatalog.Encoders)));
                        break;
                    case "Gates":
                        Fill(cfg.PhidgetsGateInstances, x => x.ProsimDataRef, x => BuildDeviceListLabel(x.Serial, x.HubPort, x.Channel, x.ProsimDataRef));
                        break;
                    case "Audio":
                        Fill(cfg.PhidgetsAudioInstances, x => x.ProsimDataRef, x => BuildDeviceListLabel(x.Serial, x.HubPort, x.Channel, x.ProsimDataRef));
                        break;
                    case "Voltage Out":
                        Fill(cfg.PhidgetsVoltageOutputInstances, x => RefOrVariable(x), x => BuildDeviceListLabel(x.Serial, x.HubPort, null, RefOrVariable(x)));
                        break;
                    case "Voltage In":
                        Fill(cfg.PhidgetsVoltageInputInstances, x => RefOrVariable(x), x => BuildDeviceListLabel(x.Serial, x.HubPort, x.Channel, RefOrVariable(x)));
                        break;
                    case "Multi-Input":
                        Fill(cfg.PhidgetsMultiInputInstances, x => x.ProsimDataRef, x => BuildDeviceListLabel(x.Serial, x.HubPort, null, x.ProsimDataRef));
                        break;
                    case DcMotorCategory:
                        LoadDcMotorList(cfg, search);
                        break;
                    case BldcMotorCategory:
                        Fill(cfg.PhidgetsBLDCMotorInstances, x => x.RefTargetPos, x => BuildDeviceListLabel(x.Serial, x.HubPort, null, x.RefTargetPos));
                        break;
                    case ServoCategory:
                        Fill(cfg.PhidgetsServoInstances, x => x.RefTargetPos, x => BuildDeviceListLabel(x.Serial, x.HubPort, x.Channel, ProsimRefCatalog.WithoutPrefix(x.RefTargetPos, ProsimRefCatalog.Gauges)));
                        break;
                    case LinkCategory:
                        Fill(cfg.PhidgetsLinkInstances, x => x.Name ?? x.Input, x => LinkLabel(cfg, x));
                        break;
                    case "Buttons":
                        Fill(cfg.PhidgetsButtonInstances, x => ButtonLabel(x), x => "\t\t\t" + (ButtonLabel(x)?.Trim() ?? "-"));   // no hub, port or channel
                        break;
                }

                int n = lstDevices.Items.Count;
                lblDeviceCount.Text = n > 0 ? n + (n == 1 ? " mapping" : " mappings")
                    : search != "" ? "No matches" : "No mappings yet. Fill in the form and Save.";
                ShowFailedRows();   // right away, not on the next status tick
            }
            catch (Exception ex) { DisplayErrorLog("Error loading device list: " + ex.Message); }
        }

        // Editor titles use the singular ("New Output", not "New Outputs")
        private static string CategoryNoun(string category)
        {
            switch (category)
            {
                case "Outputs":       return "Output";
                case "Gates":         return "Gate";
                case "Inputs":        return "Input";
                case "Encoders":      return "Encoder";
                case "DC Motors":     return "DC Motor";
                case "BL DC Motors":  return "BL DC Motor";
                case ServoCategory:   return "Servo";
                case "Links":         return "Link";
                case "Buttons":       return "Button";
                default:              return category; // Audio, Multi-Input, Voltage Out/In
            }
        }

        // Delete only makes sense while a saved mapping is selected
        private void UpdateEditorButtons()
        {
            btnDeleteDevice.Enabled = lstDevices.SelectedItem is DeviceListItem;
        }

        private void ShowEditorStatus(string text, bool ok = true)
        {
            if (InvokeRequired) { BeginInvoke(new Action(() => ShowEditorStatus(text, ok))); return; }
            Theme.Flash(lblEditorStatus, text, ok ? Theme.Success : Theme.Danger);
        }

        private void ShowSpecialStatus(string text, bool ok = true)
        {
            if (InvokeRequired) { BeginInvoke(new Action(() => ShowSpecialStatus(text, ok))); return; }
            Theme.Flash(lblSpecialStatus, text, ok ? Theme.Success : Theme.Danger);
        }

        // Ctrl+S saves and Ctrl+N starts a new mapping on the page that is showing
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == (Keys.Control | Keys.S))
            {
                if (pnlPageDevices.Visible) { btnSaveDevice.Focus(); btnSaveDevice.PerformClick(); return true; } // Focus() commits a half-typed number first
                if (pnlPageSpecial.Visible) { btnSaveSpecial.Focus(); btnSaveSpecial.PerformClick(); return true; }
            }
            if (keyData == (Keys.Control | Keys.N) && pnlPageDevices.Visible) { btnAddDevice.PerformClick(); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private static string x_Short(int serial) => serial == 0 ? "?" : serial.ToString();

        private static string BuildDeviceListLabel(int serial, int hubPort, int? channel, string value)
        {
            // tab-separated columns for the grid: hub, port, channel, value
            return string.Join("\t", x_Short(serial), PortText(hubPort), channel?.ToString() ?? "",
                string.IsNullOrWhiteSpace(value) ? "-" : value.Trim());
        }

        private static string PortText(int hubPort) => hubPort < 0 ? "USB" : hubPort.ToString();

        // A Button in the list: its name, else its DataRef or the switch it holds
        private static string ButtonLabel(PhidgetsButtonInst b)
            => !string.IsNullOrWhiteSpace(b.Name) ? b.Name : LinkNames.IsVariableMode(b) ? "switch: " + b.UserVariable.Trim() : b.ProsimDataRef;

        // The Button editor's switch picker: the switch Inputs that Links read
        private void FillButtonSwitches(string selected)
        {
            FillLinkChoices(cboButtonSwitch, LinkNames.LinkedSwitches(_config.Load()), selected);
            UpdateButtonSwitchInfo();
        }

        private void UpdateButtonSwitchInfo()
        {
            if (lblButtonSwitchInfo == null) return;
            var pick = cboButtonSwitch.SelectedItem as LinkChoice;
            if (pick?.Entry is PhidgetsInputInst sw)
            {
                var cfg = _config.Load();   // a new copy: find the switch in it again
                var links = LinkNames.LinksReading(cfg, LinkNames.FindInput(cfg, pick.Name))
                    .Select(LinkNames.TitleOf).ToList();
                lblButtonSwitchInfo.Text = $"While {(ButtonTypePicked == ButtonType.Toggle ? "on" : "held")}, {(links.Count == 1 ? "the Link" : "the Links")} {string.Join(", ", links)} " +
                                           $"{(links.Count == 1 ? "works" : "work")} as if this switch were on (active value {sw.InputValue}). Works without ProSim.";
                lblButtonSwitchInfo.ForeColor = Theme.Muted;
                return;
            }
            lblButtonSwitchInfo.Text = pick != null ? $"No Link reads a switch named '{pick.Name}' any more. Pick another one."
                : cboButtonSwitch.Items.Count == 0 ? "No Link reads a switch yet. Under Inputs, set Connect to = Variable and give it a name, then pick it in a Link."
                : "Pick the switch.";
            lblButtonSwitchInfo.ForeColor = pick != null ? Theme.Danger : Theme.Muted;
        }

        // The list's value column: the DataRef, or "var: <name>" for an entry set to Variable
        private static string RefOrVariable(PhidgetDevice d)
            => LinkNames.IsVariableMode(d) ? "var: " + LinkNames.VariableOf(d).Trim() : d.ProsimDataRef;

        private static string ShortDeviceValue(string value, int maxLength)
        {
            if (string.IsNullOrWhiteSpace(value)) return "-";
            value = value.Trim();
            return value.Length <= maxLength ? value : value.Substring(0, maxLength - 1) + "…";
        }

        private void TxtDeviceSearch_TextChanged(object sender, EventArgs e) => LoadDeviceListForCategory(_activeDeviceCategory);

        private void LstDevices_SelectedIndexChanged(object sender, EventArgs e)
        {
            LoadSelectedDeviceEditor();
            UpdateEditorButtons();
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
        private const int WM_SETREDRAW = 0x000B;

        private bool _loadingEditor;

        // The grid raises SelectedIndexChanged once per real change; that is the only trigger (no extra click handlers).
        // Loading hides every panel and then shows the right one, so painting is paused until the form is complete.
        private void LoadSelectedDeviceEditor()
        {
            if (_loadingEditor || !(lstDevices.SelectedItem is DeviceListItem item)) return;
            _loadingEditor = true;
            try { PausePainting(pnlDeviceEditorCard, () => LoadDeviceEditorFromItem(item)); }
            finally { _loadingEditor = false; }
        }

        // Runs `work` with painting and layout of `c` suspended, then repaints once: no half-built forms flash by.
        // Nested calls on the same control only pause once (the outermost one resumes).
        private readonly HashSet<Control> _paintPaused = new HashSet<Control>();
        private void PausePainting(Control c, Action work)
        {
            if (!c.IsHandleCreated || !_paintPaused.Add(c)) { work(); return; }
            SendMessage(c.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
            c.SuspendLayout();
            try { work(); }
            finally
            {
                _paintPaused.Remove(c);
                c.ResumeLayout(true);
                FlushRowHeights();   // final layout before the repaint, not just after it
                SendMessage(c.Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
                c.Invalidate(true);
            }
        }

        private void LoadDeviceEditorFromItem(DeviceListItem item)
        {
            _currentEditingDeviceTag = item?.Tag;
            ClearDeviceEditor();
            var hubs = Hubs();
            PopulateHubDropdown(cboDeviceHub, hubs);

            switch (item.Tag)
            {
                case PhidgetsAudioInst a: // must precede PhidgetsOutputInst (base class)
                    lblCardItemTitle.Text = "Edit Audio";
                    SetHubAndPortChannel(a.Serial, a.HubPort, a.Channel, hubs);
                    txtDeviceProsimRef.Text = a.ProsimDataRef ?? "";
                    ShowAdvancedPanel(pnlAdvancedProperties_Outputs);
                    LoadAudioFields(a);
                    break;
                case PhidgetsOutputInst o:
                    lblCardItemTitle.Text = "Edit Output";
                    SetHubAndPortChannel(o.Serial, o.HubPort, o.Channel, hubs);
                    txtDeviceProsimRef.Text = o.ProsimDataRef ?? "";
                    SetSource(o.ProsimDataRef, o.UserVariable);
                    ShowAdvancedPanel(pnlAdvancedProperties_Outputs);
                    LoadOutputFields(o);
                    break;
                case PhidgetsInputInst i:
                    lblCardItemTitle.Text = "Edit Input";
                    ShowAdvancedPanel(pnlAdvancedProperties_Inputs);
                    SetHubAndPortChannel(i.Serial, i.HubPort, i.Channel, hubs);
                    txtDeviceProsimRef.Text = i.ProsimDataRef ?? "";
                    SetSource(i.ProsimDataRef, i.UserVariable);
                    txtInputValue.Value = i.InputValue;
                    txtOffInputValue.Value = i.OffInputValue;
                    txtInputRef2.Text = i.ProsimDataRef2 ?? "";
                    txtInputRef3.Text = i.ProsimDataRef3 ?? "";
                    LoadInputApiCalls(i);
                    break;
                case PhidgetsMultiInputInst m:
                    lblCardItemTitle.Text = "Edit Multi-Input";
                    ShowAdvancedPanel(pnlAdvancedProperties_MultiInputs);
                    SetHubAndPortChannel(m.Serial, m.HubPort, 0, hubs);
                    txtDeviceProsimRef.Text = m.ProsimDataRef ?? "";
                    SetMultiInputEditorValues(m);
                    break;
                case PhidgetsEncoderInst enc:
                    lblCardItemTitle.Text = "Edit Encoder";
                    SetHubAndPortChannel(enc.Serial, enc.HubPort, enc.Channel, hubs);
                    txtDeviceProsimRef.Text = ProsimRefCatalog.WithoutPrefix(enc.ProsimDataRef, ProsimRefCatalog.Encoders);
                    ShowAdvancedPanel(pnlAdvancedProperties_Simple);
                    double speed = PhidgetsEncoder.SpeedOf(enc);   // a negative ScaleFactor (older configs) shows as reversed
                    sldEncoderSpeed.Value = Math.Abs(speed);
                    chkEncoderReversed.Checked = speed < 0;
                    sldEncoderRate.Value = enc.UpdateRate ?? sldEncoderRate.Default;
                    break;
                case PhidgetsGateInst g:
                    lblCardItemTitle.Text = "Edit Gate";
                    SetHubAndPortChannel(g.Serial, g.HubPort, g.Channel, hubs);
                    txtDeviceProsimRef.Text = g.ProsimDataRef ?? "";
                    ShowAdvancedPanel(pnlAdvancedProperties_Outputs);
                    LoadGateFields(g);
                    break;
                case PhidgetsVoltageOutputInst v:
                    lblCardItemTitle.Text = "Edit Voltage Output";
                    SetHubAndPortChannel(v.Serial, v.HubPort, 0, hubs);
                    txtDeviceProsimRef.Text = ProsimRefCatalog.WithoutPrefix(v.ProsimDataRef, ProsimRefCatalog.Gauges);
                    SetSource(v.ProsimDataRef, v.UserVariable);
                    ShowVoltageOut(v);
                    ShowAdvancedPanel(pnlAdvancedProperties_VoltageOut);
                    break;
                case PhidgetsVoltageInputInst vi:
                    lblCardItemTitle.Text = "Edit Voltage Input";
                    SetHubAndPortChannel(vi.Serial, vi.HubPort, vi.Channel, hubs);
                    txtDeviceProsimRef.Text = vi.ProsimDataRef ?? "";
                    SetSource(vi.ProsimDataRef, vi.UserVariable);
                    ShowAdvancedPanel(pnlAdvancedProperties_Voltages);
                    LoadVoltageInputFields(vi);
                    break;
                case DcMotorRef dc:
                    LoadDcMotorEditor(dc.Inst, hubs);
                    break;
                case PhidgetsBLDCMotorInst bl:
                    LoadBldcMotorEditor(bl, hubs);
                    break;
                case PhidgetsServoInst sv:
                    lblCardItemTitle.Text = "Edit Servo";
                    SetHubAndPortChannel(sv.Serial, sv.HubPort, sv.Channel, hubs);
                    ShowServo(sv);
                    ShowAdvancedPanel(pnlAdvancedProperties_Servos);
                    break;
                case PhidgetsLinkInst lk:
                    LoadLinkEditor(lk);
                    break;
                case PhidgetsButtonInst bt:
                    lblCardItemTitle.Text = "Edit Button";
                    SetHubAndPortChannel(bt.Serial, bt.HubPort, bt.Channel, hubs);
                    txtDeviceProsimRef.Text = bt.ProsimDataRef ?? "";
                    FillButtonSwitches(bt.UserVariable);
                    SetSource(bt.ProsimDataRef, bt.UserVariable);
                    ShowAdvancedPanel(pnlAdvancedProperties_Simple);
                    txtButtonName.Text      = bt.Name ?? "";
                    cboButtonType.SelectedIndex = (int)PhidgetsButton.TypeOf(bt);
                    txtButtonOnValue.Value  = bt.InputValue;
                    txtButtonOffValue.Value = bt.OffInputValue;
                    break;
            }
        }

        // Every type-specific block of the editor; exactly one is visible at a time
        private IEnumerable<Panel> EditorPanels()
        {
            yield return pnlAdvancedProperties_Inputs;
            yield return pnlAdvancedProperties_MultiInputs;
            yield return pnlAdvancedProperties_Outputs;
            yield return pnlAdvancedProperties_Voltages;
            yield return pnlAdvancedProperties_VoltageOut;
            yield return pnlAdvancedProperties_Simple;
            yield return pnlAdvancedProperties_DCMotors;
            yield return pnlAdvancedProperties_BLDCMotors;
            yield return pnlAdvancedProperties_Servos;
            yield return pnlAdvancedProperties_Links;
        }

        private void ShowEditorPanel(Panel panel)
        {
            foreach (var p in EditorPanels())
                if (p != null) p.Visible = ReferenceEquals(p, panel);
        }

        private void ShowAdvancedPanel(Panel panel)
        {
            SetGeneralPropertiesVisibility(true);
            ShowEditorPanel(panel);
            ApplyCategoryFieldVisibility();
        }

        // Inputs / Outputs / Gates / Audio show hub, port, channel, Connect to, the DataRef and Test; the rest is under "Advanced".
        // One state for all of them, kept while the user switches mapping or category (closed when the app starts).
        private bool _advancedOpen;

        private void SetAdvancedOpen(bool open)
        {
            if (_advancedOpen == open) return;
            _advancedOpen = open;
            PausePainting(pnlDeviceEditorCard, () =>
            {
                foreach (var fold in new[] { foldInputsAdvanced, foldOutputsAdvanced }) fold.Expanded = open;
                gridInputs.Visible = open;
                gridOutputs.Visible = open;
            });
        }

        // Shows the rows the active category uses on its panel, minus the ProSim-only ones while it is set to Variable
        private void ApplyCategoryFieldVisibility()
        {
            string cat = _activeDeviceCategory;
            bool variable = VariableSource;
            if (cat == "Voltage In") ReflowVoltageFields();
            if (cat == VoltageOutCategory) ShowVoltageOutRows();
            if (IsOutputCategory(cat)) ApplyOutputFieldVisibility(cat == "Gates", cat == "Audio", variable);
            if (cat == "Inputs")
            {
                sectionInputAlso.Visible = !variable;
                gridInputs.SetVisible(txtInputRef2, !variable);
                gridInputs.SetVisible(txtInputRef3, !variable);
            }
            if (cat == "Encoders" || cat == "Buttons")
            {
                gridSimple.SetVisible(sldEncoderSpeed, cat == "Encoders");
                gridSimple.SetVisible(sldEncoderRate, cat == "Encoders");
                gridSimple.SetVisible(chkEncoderReversed, cat == "Encoders");
                sectionEncoderTest.Visible = btnEncoderTest.Visible = lblEncoderTestStatus.Visible = cat == "Encoders";
                ApplyButtonFields();
            }
        }

        // The Button editor's picked type
        private ButtonType ButtonTypePicked => (ButtonType)Math.Max(0, cboButtonType.SelectedIndex);

        // The Button editor's rows: what the picked type and Connect to use
        private void ApplyButtonFields()
        {
            if (lblButtonSwitchInfo == null || txtButtonOffValue == null) return;   // still being built
            bool button = _activeDeviceCategory == "Buttons", variable = VariableSource;

            // A Link switch is on or off, with no value to send once
            const int sendOnce = (int)ButtonType.SendOnce;
            if (button && variable)
            {
                if (cboButtonType.SelectedIndex == sendOnce) cboButtonType.SelectedIndex = (int)ButtonType.Momentary;
                if (cboButtonType.Items.Count > sendOnce) cboButtonType.Items.RemoveAt(sendOnce);
            }
            else if (cboButtonType.Items.Count == sendOnce) cboButtonType.Items.Add("Send Once");

            bool once = ButtonTypePicked == ButtonType.SendOnce;
            gridSimple.SetVisible(txtButtonName, button);
            gridSimple.SetVisible(cboButtonType, button);
            gridSimple.SetVisible(txtButtonOnValue, button && !variable);    // a Link switch uses the switch's own values
            gridSimple.SetVisible(txtButtonOffValue, button && !variable && !once);
            gridSimple.LabelOf(txtButtonOnValue).Text = once ? "Value" : "On value";
            gridSimple.SetVisible(cboButtonSwitch, button && variable);
            lblButtonSwitchInfo.Visible = button && variable;
            if (button && variable) UpdateButtonSwitchInfo();
        }

        // ── ProSim DataRef or Variable ──────────────────────────────────────────────
        // Inputs, Outputs, Voltage In and Voltage Out talk either to ProSim (a DataRef) or to a variable: a name that Links
        // use to pick their input and output. A Button talks to ProSim or holds a Link's switch on (picked by its name).
        private static bool HasSourceToggle(string category) =>
            category == "Inputs" || category == "Outputs" || category == "Voltage In" || category == "Voltage Out" || category == "Buttons";

        private bool VariableSource => HasSourceToggle(_activeDeviceCategory) && cboDeviceSource.SelectedIndex == 1;

        /// <summary>The variable name to save (a Button: the switch it holds): the trimmed name in Variable mode, null otherwise.</summary>
        private string VariableName()
        {
            if (!VariableSource) return null;
            if (_activeDeviceCategory == "Buttons") return (cboButtonSwitch.SelectedItem as LinkChoice)?.Name;
            return txtDeviceVariable.Text.NullIfEmpty();
        }

        // Variable mode is an entry with a variable name and no DataRef; anything else opens as ProSim DataRef
        private void SetSource(string prosimRef, string variable)
        {
            txtDeviceVariable.Text = variable ?? "";
            cboDeviceSource.SelectedIndex = string.IsNullOrWhiteSpace(prosimRef) && !string.IsNullOrWhiteSpace(variable) ? 1 : 0;   // a change re-applies the layout
        }

        // The DataRef (none for motors) or the variable name
        private void ApplySourceRows()
        {
            bool variable = VariableSource;
            bool isMotor = _activeDeviceCategory == DcMotorCategory || _activeDeviceCategory == BldcMotorCategory || _activeDeviceCategory == ServoCategory;
            bool button = _activeDeviceCategory == "Buttons";
            string second = button ? "Link switch" : "Variable (name)";
            if (!Equals(cboDeviceSource.Items[1], second)) cboDeviceSource.Items[1] = second;
            pnlGeneralProperties.SetVisible(cboDeviceSource, HasSourceToggle(_activeDeviceCategory));
            pnlGeneralProperties.SetVisible(txtDeviceProsimRef, !isMotor && !variable);
            pnlGeneralProperties.SetVisible(txtDeviceVariable, variable && !button);   // a Button picks its switch below instead
        }

        private void ApplySourceMode()
        {
            if (pnlDeviceEditorCard == null || pnlGeneralProperties == null || gridOutputs == null || gridInputs == null || gridVoltage == null || gridSimple == null) return;
            // Many rows appear / disappear: repaint once at the end instead of after each one (no flicker)
            PausePainting(pnlDeviceEditorCard, () =>
            {
                ApplySourceRows();
                ApplyCategoryFieldVisibility();
            });
        }

        private void ClearDeviceEditor()
        {
            _currentEditingDeviceTag = null;
            SetGeneralPropertiesVisibility(true);
            lblCardItemTitle.Text = _activeDeviceCategory + " — select or add";
            cboDeviceChannel.Items.Clear();
            txtDeviceProsimRef.Text = "";
            nudDeviceHubPort.Value = 0;

            txtInputValue.Value = 1;
            txtOffInputValue.Value = 0;
            txtInputRef2.Text = "";
            txtInputRef3.Text = "";
            txtInputApiCall.Text = "";
            txtInputOffApiCall.Text = "";
            cboDeviceSource.SelectedIndex = 0;
            txtDeviceVariable.Text = "";
            sldEncoderSpeed.Value = sldEncoderSpeed.Default;
            sldEncoderRate.Value = sldEncoderRate.Default;
            chkEncoderReversed.Checked = false;
            ResetOutputFields();
            txtButtonName.Text = "";
            cboButtonType.SelectedIndex = 0;
            txtButtonOnValue.Value = 1;
            txtButtonOffValue.Value = 0;
            ResetVoltageFields();

            clbMultiChannels.ClearAll();
            dgvMultiMappings.Rows.Clear();

            ShowEditorPanel(null);
            ResetDcMotorEditor();
            ResetBldcMotorEditor();
            ResetServoEditor();
            ResetVoltageOutEditor();
            ResetLinkEditor();
        }

        private static string HubText(PhidgetsHubInst h) => $"{h.Name} ({h.Serial})";

        // The hubs for the editors (to read, not to change): config.yaml is parsed again only after it was written. The Hubs
        // page, which edits hubs, reads them with _hubs.GetAll().
        private List<PhidgetsHubInst> _hubsCache;
        private DateTime _hubsCacheStamp;

        private List<PhidgetsHubInst> Hubs()
        {
            var stamp = _config.LastWriteUtc;
            if (_hubsCache == null || stamp != _hubsCacheStamp)
            {
                _hubsCache = _hubs.GetAll() ?? new List<PhidgetsHubInst>();
                _hubsCacheStamp = stamp;
            }
            return new List<PhidgetsHubInst>(_hubsCache);
        }

        // While a USB device is picked in the hub dropdown, its port dropdown is "USB" and nothing else
        private void LinkPortToHub(ComboBox hub, HubPortComboBox port) =>
            hub.SelectedIndexChanged += (s, e) => port.UsbOnly = hub.SelectedIndex >= 0 && Hubs().Any(h => h.IsUsbDevice && HubText(h) == hub.Text);

        /// <summary>The hub picked in the mapping editor's hub dropdown, or null.</summary>
        private PhidgetsHubInst SelectedHub() => Hubs().FirstOrDefault(h => HubText(h) == cboDeviceHub.Text);

        // Hub list (USB Phidgets included) is app-wide, configured on the Phidgets page; every category shares the same dropdown
        private void PopulateHubDropdown(ComboBox cbo, List<PhidgetsHubInst> hubs)
        {
            cbo.Items.Clear();
            foreach (var h in hubs) cbo.Items.Add(HubText(h));
            if (cbo.Items.Count > 0) cbo.SelectedIndex = 0;
        }

        // Shared form at the top of the editor: hub + hub port always; channel and ProSim ref only where the type uses them
        private void SetGeneralPropertiesVisibility(bool visible)
        {
            // each mapping type only suggests DataRefs under its own prefix (null = no filter)
            string[] refPrefixes = null;
            switch (_activeDeviceCategory)
            {
                case "Outputs":   refPrefixes = new[] { ProsimRefCatalog.Indicators }; break;
                case "Inputs":
                case "Multi-Input": refPrefixes = new[] { ProsimRefCatalog.Switches };   break;
                case "Gates":     refPrefixes = new[] { ProsimRefCatalog.Gates };      break;
                case "Audio":     refPrefixes = new[] { ProsimRefCatalog.Audio };      break;
                case "Voltage In": refPrefixes = new[] { ProsimRefCatalog.Analog };    break;
                case VoltageOutCategory: refPrefixes = new[] { ProsimRefCatalog.Gauges }; break;
                case "Encoders":  refPrefixes = new[] { ProsimRefCatalog.Encoders };   break;
            }
            txtDeviceProsimRef.Prefixes = refPrefixes;
            if (IsOutputCategory(_activeDeviceCategory))
                txtOutputRefOff.Prefixes = txtOutputRef2.Prefixes = refPrefixes; // output panel is shared by both
            if (_activeDeviceCategory == LinkCategory) visible = false; // a Link has no hub of its own: its input and output carry the wiring
            pnlGeneralProperties.Visible = visible;

            bool isMotor = _activeDeviceCategory == DcMotorCategory || _activeDeviceCategory == BldcMotorCategory;
            bool isButton = _activeDeviceCategory == "Buttons";   // a sidebar button: no hardware
            bool showChannel = !isMotor && !isButton
                            && _activeDeviceCategory != "Voltage Out"
                            && _activeDeviceCategory != "Multi-Input";

            // hub + port (not for a Button); the channel and the ProSim ref (or the variable name) only where the type uses them
            pnlGeneralProperties.SetVisible(cboDeviceHub, !isButton);
            pnlGeneralProperties.SetVisible(nudDeviceHubPort, !isButton);
            pnlGeneralProperties.SetVisible(cboDeviceChannel, showChannel);
            ApplySourceRows();
        }

        private static decimal ClampToRange(decimal value, decimal min, decimal max) => value < min ? min : value > max ? max : value;

        private static decimal ClampToRange(int value, decimal min, decimal max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private void SetHubAndPortChannel(int serial, int hubPort, int channel, List<PhidgetsHubInst> hubs)
        {
            var hub = hubs.FirstOrDefault(h => h.Serial == serial);
            if (hub != null) cboDeviceHub.Text = HubText(hub);

            nudDeviceHubPort.Value = ClampToRange(hubPort, nudDeviceHubPort.Minimum, nudDeviceHubPort.Maximum);

            cboDeviceChannel.Items.Clear();
            // a stored channel outside 0-63 (e.g. -1) must stay selectable, or saving would silently change it
            if (channel < 0 || channel > 63) cboDeviceChannel.Items.Add(channel.ToString());
            for (int i = 0; i <= 63; i++) cboDeviceChannel.Items.Add(i.ToString());
            cboDeviceChannel.Text = channel.ToString();
        }

        // Opens the empty "new instance" form for the active category (also the default view when a category is selected)
        private void BtnAddDevice_Click(object sender, EventArgs e) => PausePainting(pnlDeviceEditorCard, NewMapping);

        private void NewMapping()
        {
            var hubs = Hubs();
            lstDevices.ClearSelected();
            ClearDeviceEditor();
            PopulateHubDropdown(cboDeviceHub, hubs);
            SetHubAndPortChannel(0, 0, 0, hubs);
            lblCardItemTitle.Text = "New " + CategoryNoun(_activeDeviceCategory);
            UpdateEditorButtons();

            switch (_activeDeviceCategory)
            {
                case DcMotorCategory:
                    NewDcMotorEditor();
                    break;
                case BldcMotorCategory:
                    NewBldcMotorEditor();
                    break;
                case ServoCategory:
                    ShowAdvancedPanel(pnlAdvancedProperties_Servos);
                    break;
                case LinkCategory:
                    NewLinkEditor();
                    break;
                case "Outputs":
                case "Gates":
                case "Audio":
                    ShowAdvancedPanel(pnlAdvancedProperties_Outputs);
                    break;
                case VoltageOutCategory:
                    ShowAdvancedPanel(pnlAdvancedProperties_VoltageOut);
                    break;
                case "Voltage In":
                    ShowAdvancedPanel(pnlAdvancedProperties_Voltages);
                    break;
                case "Multi-Input":
                    ShowAdvancedPanel(pnlAdvancedProperties_MultiInputs);
                    RebuildMultiMappingsGrid();
                    break;
                case "Buttons":
                    FillButtonSwitches(null);
                    ShowAdvancedPanel(pnlAdvancedProperties_Simple);
                    break;
                case "Encoders":
                    ShowAdvancedPanel(pnlAdvancedProperties_Simple);
                    break;
                default: // Inputs
                    ShowAdvancedPanel(pnlAdvancedProperties_Inputs);
                    break;
            }
        }

        private void BtnDeleteDevice_Click(object sender, EventArgs e)
        {
            if (!(lstDevices.SelectedItem is DeviceListItem item)) return;
            if (MessageBox.Show("Delete this device mapping?", "Confirm", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            DeleteDeviceFromConfig(item);
            DisplayInfoLog("Device mapping deleted.");
            ApplyDeviceChanges(_activeDeviceCategory);
            LoadDeviceListForCategory(_activeDeviceCategory);
            BtnAddDevice_Click(this, EventArgs.Empty);
            ShowEditorStatus("Deleted");
        }

        private void BtnSaveDevice_Click(object sender, EventArgs e)
        {
            if (_activeDeviceCategory == DcMotorCategory) { SaveDcMotor(); return; }
            if (_activeDeviceCategory == BldcMotorCategory) { SaveBldcMotor(); return; }
            if (_activeDeviceCategory == LinkCategory) { SaveLink(); return; }

            // Common fields (shared form)
            var hub = SelectedHub();
            int serial  = hub?.Serial ?? 0;
            int hubPort = (int)nudDeviceHubPort.Value;
            int channel = int.TryParse(cboDeviceChannel.Text, out int ch) ? ch : 0;
            string prosimRef = txtDeviceProsimRef.Text.Trim();
            if (VariableSource)
            {
                // Variable mode: a name instead of the DataRef
                prosimRef = null;
                if (VariableName() == null)
                {
                    bool button = _activeDeviceCategory == "Buttons";
                    MessageBox.Show(button ? "Pick the switch, or set Connect to back to ProSim DataRef."
                                           : "Enter a variable name, or set Connect to back to ProSim DataRef.",
                        CategoryNoun(_activeDeviceCategory), MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    if (button) cboButtonSwitch.Focus(); else txtDeviceVariable.Focus();
                    return;
                }
            }

            if (_activeDeviceCategory == "Multi-Input")
            {
                if (!TryGetMultiInputMappings(out _, out _))
                    return;
            }
            if (_activeDeviceCategory == "Inputs" && (!CheckApiCallUrl(txtInputApiCall) || !CheckApiCallUrl(txtInputOffApiCall)))
                return;

            // Route to type-specific save
            SaveDeviceToConfig(serial, hubPort, channel, prosimRef);
            if (_lastSavedIndex < 0) return; // validation failed or nothing saved

            LoadDeviceListForCategory(_activeDeviceCategory);
            DisplayInfoLog("Device mapping saved.");
            ShowEditorStatus("✓ Saved");
            ApplyDeviceChanges(_activeDeviceCategory);

            // Re-select the saved entry so the next save updates it instead of adding a new one
            for (int i = 0; i < lstDevices.Items.Count; i++)
            {
                if ((lstDevices.Items[i] as DeviceListItem)?.Index == _lastSavedIndex)
                {
                    lstDevices.SelectedIndex = i;
                    break;
                }
            }
        }

        private int _lastSavedIndex = -1;

        // ── Input API calls: the editor shows one URL for the active value and one for the inactive value ──

        // The two entries the editor shows: the first for the active value, the first other one for the inactive value
        private static (ApiCallInst on, ApiCallInst off) ShownApiCalls(PhidgetsInputInst i)
        {
            var calls = i.ApiCalls?.Where(c => c != null && !string.IsNullOrWhiteSpace(c.Url)).ToList() ?? new List<ApiCallInst>();
            var on = calls.FirstOrDefault(c => c.Value == i.InputValue);
            var off = calls.FirstOrDefault(c => c.Value == i.OffInputValue && !ReferenceEquals(c, on));
            return (on, off);
        }

        private void LoadInputApiCalls(PhidgetsInputInst i)
        {
            var (on, off) = ShownApiCalls(i);
            txtInputApiCall.Text = on?.Url ?? "";
            txtInputOffApiCall.Text = off?.Url ?? "";
        }

        // The two fields, plus every entry of the YAML the editor did not show (more URLs for one value), which are kept.
        // `shown` is taken before the entry's values change.
        private List<ApiCallInst> ReadInputApiCalls(PhidgetsInputInst i, (ApiCallInst on, ApiCallInst off) shown)
        {
            var calls = new List<ApiCallInst>();
            string on = txtInputApiCall.Text.Trim(), off = txtInputOffApiCall.Text.Trim();
            if (on.Length > 0) calls.Add(new ApiCallInst { Value = i.InputValue, Url = on });
            if (off.Length > 0) calls.Add(new ApiCallInst { Value = i.OffInputValue, Url = off });
            if (i.ApiCalls != null)
                calls.AddRange(i.ApiCalls.Where(c => c != null && !string.IsNullOrWhiteSpace(c.Url) && !ReferenceEquals(c, shown.on) && !ReferenceEquals(c, shown.off)));
            return calls.Count > 0 ? calls : null;
        }

        // An API call field is empty or an http(s) URL; otherwise say so, open "Advanced" so the field shows, and focus it
        private bool CheckApiCallUrl(TextBox box)
        {
            string url = box.Text.Trim();
            if (url.Length == 0 || ApiCaller.IsValidUrl(url)) return true;
            SetAdvancedOpen(true);
            MessageBox.Show(ApiCaller.InvalidUrlMessage, "API call", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            box.Focus();
            return false;
        }

        // The latest change per category: an older one still waiting is skipped, since the newer config has it too
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, int> _latestApply = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();

        // Applies a saved / deleted mapping to the running devices (no restart) for categories that support it
        private void ApplyDeviceChanges(string category)
        {
            if (category == "Buttons")
            {
                RefreshShortcuts();   // the sidebar shortcuts are all there is to a Buttons mapping: applied now
                DisplayInfoLog("Buttons applied.");
                return;
            }
            // A running test yields to the saved mapping, which needs its channel (the input tests give back all the inputs)
            var lentEncoders = category == "Encoders" ? StopEncoderTestForReload() : null;
            if (category == ServoCategory) StopServoTestForReload();
            if (category == VoltageOutCategory) StopVoTestForReload();
            StopInputTests();
            int apply = _latestApply.AddOrUpdate(category, 1, (k, n) => n + 1);
            QueueDeviceWork("applying " + category, () =>
            {
                if (_latestApply[category] != apply) return;
                var cfg = _config.Load();
                if (cfg == null) return;
                bool applied = _devices.ReloadCategory(category, cfg, _configsInsLoaded);
                DisplayInfoLog(applied ? category + " applied." : category + " saved. Restart the app to apply it.");
                if (applied && !IsDisposed) BeginInvoke(new Action(RefreshStatusBoard));
            });
            GiveBack(lentEncoders);
        }

        // Returns the entry being edited (index into the config list) or appends a new one. Editing in place keeps
        // every property the form does not expose.
        private static T EditTarget<T>(List<T> list, int index, out int at, out bool isNew) where T : new()
        {
            if (index >= 0 && index < list.Count) { at = index; isNew = false; return list[index]; }
            var created = new T();
            list.Add(created);
            at = list.Count - 1;
            isNew = true;
            return created;
        }

        private void SaveDeviceToConfig(int serial, int hubPort, int channel, string prosimRef)
        {
            _lastSavedIndex = -1;
            try
            {
                var cfg = _config.Load() ?? new Config();
                int idx = (lstDevices.SelectedItem as DeviceListItem)?.Index ?? -1;
                int at;
                bool isNew;

                switch (_activeDeviceCategory)
                {
                    case "Outputs":
                    {
                        if (!TryReadOutputFrequency(out double? hz)) return;
                        cfg.PhidgetsOutputInstances = cfg.PhidgetsOutputInstances ?? new List<PhidgetsOutputInst>();
                        var o = EditTarget(cfg.PhidgetsOutputInstances, idx, out at, out isNew);
                        o.Serial = serial; o.HubPort = hubPort; o.Channel = channel; o.ProsimDataRef = prosimRef;
                        ReadOutputFields(o, hz);
                        break;
                    }
                    case "Inputs":
                    {
                        cfg.PhidgetsInputInstances = cfg.PhidgetsInputInstances ?? new List<PhidgetsInputInst>();
                        var i = EditTarget(cfg.PhidgetsInputInstances, idx, out at, out isNew);
                        i.Serial = serial; i.HubPort = hubPort; i.Channel = channel; i.ProsimDataRef = prosimRef;
                        var shownApiCalls = ShownApiCalls(i);   // before the values change
                        i.InputValue = (int)txtInputValue.Value;
                        i.OffInputValue = (int)txtOffInputValue.Value;
                        i.ProsimDataRef2 = VariableSource ? null : txtInputRef2.Text.NullIfEmpty();
                        i.ProsimDataRef3 = VariableSource ? null : txtInputRef3.Text.NullIfEmpty();
                        i.UserVariable = VariableName();
                        i.ApiCalls = ReadInputApiCalls(i, shownApiCalls);
                        break;
                    }
                    case "Encoders":
                    {
                        cfg.PhidgetsEncoderInstances = cfg.PhidgetsEncoderInstances ?? new List<PhidgetsEncoderInst>();
                        var enc = EditTarget(cfg.PhidgetsEncoderInstances, idx, out at, out isNew);
                        enc.Serial = serial; enc.HubPort = hubPort; enc.Channel = channel;
                        enc.ProsimDataRef = ProsimRefCatalog.WithoutPrefix(prosimRef, ProsimRefCatalog.Encoders);   // the prefix is added when it is loaded
                        enc.ScaleFactor = sldEncoderSpeed.ValueOr(Math.Abs(PhidgetsEncoder.SpeedOf(enc)));
                        enc.Reversed = chkEncoderReversed.Checked;
                        enc.UpdateRate = sldEncoderRate.ValueIfChanged;
                        break;
                    }
                    case ServoCategory:
                    {
                        cfg.PhidgetsServoInstances = cfg.PhidgetsServoInstances ?? new List<PhidgetsServoInst>();
                        var sv = EditTarget(cfg.PhidgetsServoInstances, idx, out at, out isNew);
                        if (!TryReadServo(sv)) return;   // (cfg is only a copy until it is written)
                        sv.Serial = serial; sv.HubPort = hubPort; sv.Channel = channel;
                        break;
                    }
                    case "Gates":
                    {
                        cfg.PhidgetsGateInstances = cfg.PhidgetsGateInstances ?? new List<PhidgetsGateInst>();
                        var g = EditTarget(cfg.PhidgetsGateInstances, idx, out at, out isNew);
                        g.Serial = serial; g.HubPort = hubPort; g.Channel = channel; g.ProsimDataRef = prosimRef;
                        ReadGateFields(g);
                        break;
                    }
                    case "Audio":
                    {
                        cfg.PhidgetsAudioInstances = cfg.PhidgetsAudioInstances ?? new List<PhidgetsAudioInst>();
                        var a = EditTarget(cfg.PhidgetsAudioInstances, idx, out at, out isNew);
                        a.Serial = serial; a.HubPort = hubPort; a.Channel = channel; a.ProsimDataRef = prosimRef;
                        ReadAudioFields(a);
                        break;
                    }
                    case "Buttons":
                    {
                        cfg.PhidgetsButtonInstances = cfg.PhidgetsButtonInstances ?? new List<PhidgetsButtonInst>();
                        var b = EditTarget(cfg.PhidgetsButtonInstances, idx, out at, out isNew);
                        b.Serial = 0; b.HubPort = 0; b.Channel = 0; b.ProsimDataRef = prosimRef;   // no hardware
                        b.Name = txtButtonName.Text.NullIfEmpty();
                        b.UserVariable = VariableName();
                        b.Type          = ButtonTypePicked;
                        b.InputValue    = (int)txtButtonOnValue.Value;
                        b.OffInputValue = b.Type == ButtonType.SendOnce ? 0 : (int)txtButtonOffValue.Value;   // it has none
                        break;
                    }
                    case "Multi-Input":
                    {
                        if (!TryGetMultiInputMappings(out List<int> channels, out Dictionary<string, int> mappings, out Dictionary<string, string> apiCalls))
                            return;
                        cfg.PhidgetsMultiInputInstances = cfg.PhidgetsMultiInputInstances ?? new List<PhidgetsMultiInputInst>();
                        var m = EditTarget(cfg.PhidgetsMultiInputInstances, idx, out at, out isNew);
                        m.Serial = serial; m.HubPort = hubPort; m.ProsimDataRef = prosimRef;
                        m.Channels = channels;
                        m.Mappings = mappings;
                        m.ApiCalls = apiCalls.Count > 0 ? apiCalls : null;
                        break;
                    }
                    case "Voltage Out":
                    {
                        cfg.PhidgetsVoltageOutputInstances = cfg.PhidgetsVoltageOutputInstances ?? new List<PhidgetsVoltageOutputInst>();
                        var v = EditTarget(cfg.PhidgetsVoltageOutputInstances, idx, out at, out isNew);
                        if (!TryReadVoltageOut(v)) return;   // (cfg is only a copy until it is written)
                        v.Serial = serial; v.HubPort = hubPort;
                        v.ProsimDataRef = prosimRef == null ? null : ProsimRefCatalog.WithoutPrefix(prosimRef, ProsimRefCatalog.Gauges);   // the prefix is added when it is loaded
                        v.UserVariable = VariableName();
                        break;
                    }
                    case "Voltage In":
                    {
                        if (!TryParseVoltageInputFields(out var vf)) return;
                        cfg.PhidgetsVoltageInputInstances = cfg.PhidgetsVoltageInputInstances ?? new List<PhidgetsVoltageInputInst>();
                        var vi = EditTarget(cfg.PhidgetsVoltageInputInstances, idx, out at, out isNew);
                        vi.Serial = serial; vi.HubPort = hubPort; vi.Channel = channel; vi.ProsimDataRef = prosimRef;
                        ApplyVoltageInputFields(vi, vf);
                        vi.UserVariable = VariableName();
                        break;
                    }
                    default:
                        return;
                }

                _lastSavedIndex = at;
                WriteConfig(cfg);
            }
            catch (Exception ex) { DisplayErrorLog("Save error: " + ex.Message); }
        }

        private void DeleteDeviceFromConfig(DeviceListItem item)
        {
            try
            {
                if (item.Tag is DcMotorRef dcRef) { DeleteDcMotor(dcRef); return; }

                var cfg = _config.Load();
                if (cfg == null) return;
                int i = item.Index;

                void Remove<T>(List<T> list) { if (list != null && i >= 0 && i < list.Count) list.RemoveAt(i); }

                switch (_activeDeviceCategory)
                {
                    case "Outputs":     Remove(cfg.PhidgetsOutputInstances); break;
                    case "Inputs":      Remove(cfg.PhidgetsInputInstances); break;
                    case "Encoders":    Remove(cfg.PhidgetsEncoderInstances); break;
                    case "Gates":       Remove(cfg.PhidgetsGateInstances); break;
                    case "Audio":       Remove(cfg.PhidgetsAudioInstances); break;
                    case "Buttons":     Remove(cfg.PhidgetsButtonInstances); break;
                    case LinkCategory:  Remove(cfg.PhidgetsLinkInstances); break;
                    case BldcMotorCategory: Remove(cfg.PhidgetsBLDCMotorInstances); break;
                    case ServoCategory: Remove(cfg.PhidgetsServoInstances); break;
                    case "Multi-Input": Remove(cfg.PhidgetsMultiInputInstances); break;
                    case "Voltage Out": Remove(cfg.PhidgetsVoltageOutputInstances); break;
                    case "Voltage In":  Remove(cfg.PhidgetsVoltageInputInstances); break;
                }
                WriteConfig(cfg);
            }
            catch (Exception ex) { DisplayErrorLog("Delete error: " + ex.Message); }
        }

        // ── Settings page ─────────────────────────────────────────────────────────
        private void LoadSettingsPage()
        {
            try
            {
                var cfg = _config.Load();
                if (cfg?.GeneralConfig == null) return;

                var gc = cfg.GeneralConfig;
                txtBlinkFast.Value   = gc.OutputBlinkFastIntervalMs > 0 ? gc.OutputBlinkFastIntervalMs : 300;
                txtBlinkSlow.Value   = gc.OutputBlinkSlowIntervalMs > 0 ? gc.OutputBlinkSlowIntervalMs : 600;
                txtDefaultDim.Value  = gc.OutputDefaultDimValue > 0 ? (decimal)gc.OutputDefaultDimValue : 70;

                // Wire save on change (attach once)
                txtBlinkFast.ValueChanged  -= NudSettings_ValueChanged;
                txtBlinkSlow.ValueChanged  -= NudSettings_ValueChanged;
                txtDefaultDim.ValueChanged -= NudSettings_ValueChanged;
                txtBlinkFast.ValueChanged  += NudSettings_ValueChanged;
                txtBlinkSlow.ValueChanged  += NudSettings_ValueChanged;
                txtDefaultDim.ValueChanged += NudSettings_ValueChanged;
            }
            catch (Exception ex) { DisplayErrorLog("Error loading settings: " + ex.Message); }
        }

        private void NudSettings_ValueChanged(object sender, EventArgs e)
        {
            try
            {
                var cfg = _config.Load();
                if (cfg?.GeneralConfig == null) return;
                cfg.GeneralConfig.OutputBlinkFastIntervalMs = (int)txtBlinkFast.Value;
                cfg.GeneralConfig.OutputBlinkSlowIntervalMs = (int)txtBlinkSlow.Value;
                cfg.GeneralConfig.OutputDefaultDimValue     = (double)txtDefaultDim.Value;
                _config.Save(cfg);
                _devices.BlinkFastIntervalMs = cfg.GeneralConfig.OutputBlinkFastIntervalMs;
                _devices.BlinkSlowIntervalMs = cfg.GeneralConfig.OutputBlinkSlowIntervalMs;
                _devices.DefaultDimValue     = cfg.GeneralConfig.OutputDefaultDimValue;
            }
            catch (Exception ex) { DisplayErrorLog("Error saving settings: " + ex.Message); }
        }

        // ── YAML helpers (thin shims for device-editor methods still using WriteConfig) ──
        private void WriteConfig(Config cfg) => _config.Save(cfg);

        // ── Schema migration (delegate to ConfigRepository) ───────────────────────
        private bool CheckAndMigrateConfig()
        {
            return _config.CheckAndMigrate(stubs =>
            {
                var workingHubs = _hubWorkflow.CloneConfiguredHubs(stubs);

                if (workingHubs.Any(h => h.Serial <= 0))
                {
                    try
                    {
                        var discovered = _hubWorkflow.ScanAsync().GetAwaiter().GetResult();
                        foreach (var hub in discovered.Where(d => !d.Usb))   // (old lists only have network names)
                        {
                            var match = workingHubs.FirstOrDefault(h => h.Serial <= 0 &&
                                string.Equals(h.Name, hub.ServerName, StringComparison.OrdinalIgnoreCase));
                            if (match != null)
                            {
                                match.Serial = hub.Serial;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        DisplayErrorLog("Error scanning hubs during migration: " + ex.Message);
                    }
                }

                return workingHubs;
            });
        }
    }

    internal class DeviceListItem
    {
        public string Label { get; set; }
        public object Tag   { get; set; }
        public int Index    { get; set; } = -1;
        /// <summary>The mapping's <see cref="StatusEntry.Key"/>, to show whether it is running; null for rows without one.</summary>
        public string StatusKey { get; set; }
        public override string ToString() => Label ?? "";
    }

    // ── String extension helper ───────────────────────────────────────────────────
    internal static class StringExtensions
    {
        public static string NullIfEmpty(this string s) => string.IsNullOrWhiteSpace(s) ? null : s;
    }
}
