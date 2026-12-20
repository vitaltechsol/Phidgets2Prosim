namespace Phidgets2Prosim
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Linq;
    using System.Text;
    using System.Threading.Tasks;
    using System.Windows.Forms;
    using Phidget22;
    using ProSimSDK;

    // "Multi-Input" category of the I/O Mappings page (PhidgetsMultiInputInstances):
    // channel picker, truth table of input combinations -> ProSim value, and a live Test.
    public partial class Form1
    {
        // ── Editor fields ────────────────────────────────────────────────────────
        private ChannelPicker clbMultiChannels;
        private DataGridView dgvMultiMappings;
        private Label lblMultiHelp;
        private ModernButton btnMultiTest;
        private Label lblMultiTestSummary;

        // ── Wiring (called once from the constructor, after InitializeComponent) ──
        private void InitMultiInputEditor()
        {
            clbMultiChannels.Toggled += ClbMultiChannels_Toggled;
            lstDevices.SelectedIndexChanged += (s, e) => StopMultiTest(); // switching entry
            btnAddDevice.Click += (s, e) => StopMultiTest();
            // commit the dropdown as soon as it changes so the value is stored right away
            // (the dropdown only: an API call URL is committed when the user leaves the cell, not on every key)
            dgvMultiMappings.CurrentCellDirtyStateChanged += (s, e) =>
            {
                if (dgvMultiMappings.IsCurrentCellDirty && dgvMultiMappings.CurrentCell is DataGridViewComboBoxCell)
                    dgvMultiMappings.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            // the API column takes the rest of the row: follow the editor's width
            dgvMultiMappings.Parent.SizeChanged += (s, e) => SizeMultiGrid(dgvMultiMappings.Rows.Count);
            dgvMultiMappings.DataError += (s, e) => e.ThrowException = false;
            txtDeviceProsimRef.TextChanged += (s, e) => RefreshMultiValueLabels();
            InitMultiInputTest();
        }

        // ── Controls ─────────────────────────────────────────────────────────────
        private void InitializeMultiInputsFields_Custom()
        {
            // Hub, hub port and ProSim ref come from the common form (pnlGeneralProperties)
            var grid = new FormGrid(_tips);

            // 16 channels as two rows of eight check boxes: no scrolling, everything always visible
            this.clbMultiChannels = new ChannelPicker();

            this.dgvMultiMappings = new DataGridView
            {
                ScrollBars = ScrollBars.None, AllowUserToResizeColumns = false, AllowUserToResizeRows = false,
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None, ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                SelectionMode = DataGridViewSelectionMode.CellSelect, MultiSelect = false, EditMode = DataGridViewEditMode.EditOnEnter,
                Size = new Size(390, 150), Anchor = AnchorStyles.Top | AnchorStyles.Left, // fixed compact size, set in RebuildMultiMappingsGrid
            };
            Theme.StyleGrid(this.dgvMultiMappings);
            this.dgvMultiMappings.BorderStyle = BorderStyle.None;
            this.dgvMultiMappings.ColumnHeadersHeight = 24;
            this.dgvMultiMappings.RowTemplate.Height = 22;
            this.dgvMultiMappings.Tag = "themed";
            // columns are rebuilt per selected channel in RebuildMultiMappingsGrid
            this.dgvMultiMappings.Columns.Add(new DataGridViewTextBoxColumn { Name = "Combination", HeaderText = "Key", ReadOnly = true, Visible = false });
            var valueCombo = new DataGridViewComboBoxColumn
            {
                Name = "Value", HeaderText = "ProSim value", Width = 210, MinimumWidth = 30,
                DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox, FlatStyle = FlatStyle.Flat,
                SortMode = DataGridViewColumnSortMode.NotSortable
            };
            for (int i = 0; i <= 8; i++) valueCombo.Items.Add(i.ToString()); // re-filled with labels when a ProSim ref is chosen
            valueCombo.DefaultCellStyle.BackColor = Theme.Hex(0xEFF6FF);
            this.dgvMultiMappings.Columns.Add(valueCombo);
            // URL called with an HTTP GET when the inputs reach this combination (width: the rest of the row, see SizeMultiGrid)
            var apiCol = new DataGridViewTextBoxColumn
            {
                Name = "ApiCall", HeaderText = "API call (optional)", Width = ApiColumnMinWidth, MinimumWidth = 30,
                SortMode = DataGridViewColumnSortMode.NotSortable,
                ToolTipText = "Optional URL called with an HTTP GET when the inputs stay in this combination for 250 ms. Empty = no call.",
            };
            this.dgvMultiMappings.Columns.Add(apiCol);
            this.dgvMultiMappings.ReadOnly = false;

            grid.Section("1 · Channels");
            grid.AddHint("Tick every channel this switch is wired to in this hub/port");
            grid.AddFull(this.clbMultiChannels, 2);
            grid.Section("2 · ProSim value per combination");
            this.lblMultiHelp = grid.AddHint("Each row is one combination of the inputs (ON = active). Pick the value to send for it; rows left on \"Not used\" send nothing. " +
                                             "An API call (optional) is a URL called with an HTTP GET when the switch stays on that row for 250 ms. " +
                                             "The table does not follow the switch: use Test for that.");
            grid.AddFull(this.dgvMultiMappings, 4, false);

            this.btnMultiTest = new ModernButton();
            TestButtonStyle.Apply(this.btnMultiTest);
            this.lblMultiTestSummary = new Label { Font = Theme.Small, ForeColor = Theme.Text, Height = 70, Visible = false, UseMnemonic = false };
            grid.Section("Test (not saved)");
            grid.AddTestRow(this.btnMultiTest, this.lblMultiTestSummary, "Reads the ticked channels live and highlights the matching row.");
            this.pnlAdvancedProperties_MultiInputs.Controls.Add(grid);
        }

        // ── Editor values / table ────────────────────────────────────────────────

        private void SetMultiInputEditorValues(PhidgetsMultiInputInst multi)
        {
            clbMultiChannels.ClearAll();
            if (multi.Channels != null)
                foreach (var channel in multi.Channels)
                    clbMultiChannels.SetChecked(channel, true);

            RebuildMultiMappingsGrid(multi.Mappings, multi.ApiCalls);
        }

        private void ClbMultiChannels_Toggled(object sender, ChannelToggledEventArgs e)
        {
            if (clbMultiChannels.CheckedChannels.Count > 8)
            {
                e.Cancel = true; // the picker undoes the tick
                MessageBox.Show("Select up to 8 channels to keep mappings manageable.", "Multi-Input", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            BeginInvoke(new Action(() => RebuildMultiMappingsGrid()));
        }

        private List<int> GetCheckedMultiChannelsOrdered() => clbMultiChannels.CheckedChannels;

        private Dictionary<string, int> ReadMultiMappingsFromGrid()
        {
            var mappings = new Dictionary<string, int>();
            foreach (DataGridViewRow row in dgvMultiMappings.Rows)
            {
                if (row.IsNewRow) continue;
                var key = row.Cells["Combination"].Value?.ToString();
                if (string.IsNullOrWhiteSpace(key)) continue;
                int? value = ParseMultiValue(row.Cells["Value"].Value);
                if (value == null) continue; // "Not used": combination is not stored
                mappings[key.Trim()] = value.Value;
            }
            return mappings;
        }

        // combination -> API call URL, for the rows that have one
        private Dictionary<string, string> ReadMultiApiCallsFromGrid()
        {
            var calls = new Dictionary<string, string>();
            foreach (DataGridViewRow row in dgvMultiMappings.Rows)
            {
                if (row.IsNewRow) continue;
                var key = row.Cells["Combination"].Value?.ToString();
                var url = row.Cells["ApiCall"].Value?.ToString()?.Trim();
                if (string.IsNullOrWhiteSpace(key) || string.IsNullOrEmpty(url)) continue;
                calls[key.Trim()] = url;
            }
            return calls;
        }

        private void RebuildMultiMappingsGrid(Dictionary<string, int> existingMappings = null, Dictionary<string, string> existingApiCalls = null)
        {
            var channels = GetCheckedMultiChannelsOrdered();
            var currentValues = ReadMultiMappingsFromGrid();
            var currentApiCalls = ReadMultiApiCallsFromGrid();
            if (existingMappings != null)
            {
                foreach (var kv in existingMappings)
                    currentValues[kv.Key] = kv.Value;
            }
            if (existingApiCalls != null)
            {
                foreach (var kv in existingApiCalls)
                    currentApiCalls[kv.Key] = kv.Value;
            }

            // columns: hidden key | one read-only column per channel | value | API call
            dgvMultiMappings.Rows.Clear();
            for (int c = dgvMultiMappings.Columns.Count - 1; c >= 0; c--)
            {
                string n = dgvMultiMappings.Columns[c].Name;
                if (n != "Combination" && n != "Value" && n != "ApiCall") dgvMultiMappings.Columns.RemoveAt(c);
            }
            if (channels.Count == 0) { SizeMultiGrid(0); return; }

            var valueCol = dgvMultiMappings.Columns["Value"];
            for (int c = 0; c < channels.Count; c++)
            {
                var col = new DataGridViewTextBoxColumn
                {
                    Name = "Ch" + channels[c],
                    HeaderText = "Ch " + channels[c],
                    ReadOnly = true,
                    Width = 52,
                    MinimumWidth = 30,
                    SortMode = DataGridViewColumnSortMode.NotSortable
                };
                col.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
                dgvMultiMappings.Columns.Insert(valueCol.Index, col);
            }

            int combinations = 1 << channels.Count;
            var labels = GetMultiValueLabels();
            SetMultiValueItems(labels, currentValues.Values);
            // order: all off, then exactly one input ON (channel order), then two ON, and so on
            var orderedKeys = Enumerable.Range(0, combinations)
                .Select(n => Convert.ToString(n, 2).PadLeft(channels.Count, '0'))
                .OrderBy(k => k.Count(ch => ch == '1'))
                .ThenByDescending(k => k, StringComparer.Ordinal)
                .ToList();
            foreach (string key in orderedKeys)
            {
                int? value = currentValues.ContainsKey(key) ? currentValues[key] : (int?)null;
                int r = dgvMultiMappings.Rows.Add();
                var row = dgvMultiMappings.Rows[r];
                row.Cells["Combination"].Value = key;
                for (int c = 0; c < channels.Count; c++)
                {
                    bool on = key[c] == '1';
                    var cell = row.Cells["Ch" + channels[c]];
                    cell.Value = on ? "ON" : "off";
                    cell.Style.ForeColor = on ? System.Drawing.Color.FromArgb(22, 101, 52) : System.Drawing.Color.FromArgb(148, 163, 184);
                    cell.Style.Font = on ? new System.Drawing.Font(dgvMultiMappings.Font, System.Drawing.FontStyle.Bold) : dgvMultiMappings.Font;
                }
                row.Cells["Value"].Value = MultiValueText(value, labels);
                row.Cells["ApiCall"].Value = currentApiCalls.TryGetValue(key, out string url) ? url : "";
            }
            SizeMultiGrid(combinations);
        }

        // ── Value dropdown: "1 – Test" = number (what is stored) + label from the ProSim ref description ──

        private Dictionary<int, string> GetMultiValueLabels() =>
            ProsimRefCatalog.ParseValueLabels(ProsimRefCatalog.Find(txtDeviceProsimRef.Text)?.Description);

        private const string NotUsedText = "Not used";

        private static string MultiValueText(int? v, Dictionary<int, string> labels) =>
            v == null ? NotUsedText : MultiValueTextNum(v.Value, labels);

        private static string MultiValueTextNum(int v, Dictionary<int, string> labels) =>
            labels != null && labels.TryGetValue(v, out string l) ? v + " – " + l : v.ToString();

        private static int? ParseMultiValue(object cellValue)
        {
            var m = System.Text.RegularExpressions.Regex.Match(cellValue?.ToString() ?? "", @"^\s*(-?\d+)");
            return m.Success && int.TryParse(m.Groups[1].Value, out int v) ? v : (int?)null;
        }

        // dropdown shows 0-8 (plus any larger value already saved)
        private void SetMultiValueItems(Dictionary<int, string> labels, IEnumerable<int> extraValues)
        {
            var col = (DataGridViewComboBoxColumn)dgvMultiMappings.Columns["Value"];
            var values = new SortedSet<int>(Enumerable.Range(0, 9));
            foreach (var v in extraValues) values.Add(v);
            col.Items.Clear();
            col.Items.Add(NotUsedText);
            foreach (var v in values) col.Items.Add(MultiValueTextNum(v, labels));
        }

        // The selected ProSim ref changed: relabel the dropdown and keep each row's number
        private bool _refreshingMultiLabels;
        private void RefreshMultiValueLabels()
        {
            if (_refreshingMultiLabels || dgvMultiMappings == null || !dgvMultiMappings.Columns.Contains("Value")) return;
            _refreshingMultiLabels = true;
            try
            {
                var numbers = dgvMultiMappings.Rows.Cast<DataGridViewRow>().Select(r => ParseMultiValue(r.Cells["Value"].Value)).ToList();
                var labels = GetMultiValueLabels();
                SetMultiValueItems(labels, numbers.Where(n => n.HasValue).Select(n => n.Value));
                for (int i = 0; i < numbers.Count; i++)
                    dgvMultiMappings.Rows[i].Cells["Value"].Value = MultiValueText(numbers[i], labels);
            }
            finally { _refreshingMultiLabels = false; }
        }


        private const int ApiColumnMinWidth = 170;
        private const int ChannelColumnWidth = 52, ChannelColumnMinWidth = 38;

        // grid: channel and value columns at their size, the API call column takes the rest of the editor's width.
        // With many channels the channel columns narrow first so the API column keeps a usable width.
        private void SizeMultiGrid(int rows)
        {
            var chCols = dgvMultiMappings.Columns.Cast<DataGridViewColumn>().Where(c => c.Name.StartsWith("Ch", StringComparison.Ordinal)).ToList();
            var apiCol = dgvMultiMappings.Columns["ApiCall"];
            var valueCol = dgvMultiMappings.Columns["Value"];
            int available = (dgvMultiMappings.Parent?.ClientSize.Width ?? 0) - dgvMultiMappings.Margin.Horizontal - 2;
            if (chCols.Count > 0)
            {
                int chW = ChannelColumnWidth;
                if (available > 0 && valueCol.Width + ApiColumnMinWidth + chCols.Count * chW > available)
                    chW = Math.Max(ChannelColumnMinWidth, (available - valueCol.Width - ApiColumnMinWidth) / chCols.Count);
                foreach (var c in chCols) if (c.Width != chW) c.Width = chW;
            }
            int others = 0;
            foreach (DataGridViewColumn col in dgvMultiMappings.Columns) if (col.Visible && col != apiCol) others += col.Width;
            int apiW = Math.Max(ApiColumnMinWidth, available - others);
            if (apiCol.Width != apiW) apiCol.Width = apiW;

            int w = 2;
            foreach (DataGridViewColumn col in dgvMultiMappings.Columns) if (col.Visible) w += col.Width;
            int contentH = 24 + rows * 22 + 2;
            int h = System.Math.Max(48, contentH); // no height cap: the editor panel scrolls instead of the grid
            if (dgvMultiMappings.Size != new System.Drawing.Size(w, h)) dgvMultiMappings.Size = new System.Drawing.Size(w, h);
        }

        private bool TryGetMultiInputMappings(out List<int> channels, out Dictionary<string, int> mappings) =>
            TryGetMultiInputMappings(out channels, out mappings, out _);

        private bool TryGetMultiInputMappings(out List<int> channels, out Dictionary<string, int> mappings, out Dictionary<string, string> apiCalls)
        {
            dgvMultiMappings.EndEdit();   // a URL still being typed in the grid counts
            channels = GetCheckedMultiChannelsOrdered();
            mappings = ReadMultiMappingsFromGrid();
            apiCalls = ReadMultiApiCallsFromGrid();

            if (channels.Count < 2)
            {
                MessageBox.Show("Select at least 2 channels for Multi-Input.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            if (string.IsNullOrWhiteSpace(txtDeviceProsimRef.Text))
            {
                MessageBox.Show("ProSim DataRef is required for Multi-Input.", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            if (mappings.Count == 0 && apiCalls.Count == 0)
            {
                MessageBox.Show("Set a ProSim value (or an API call) for at least one input combination (the rest can stay Not used).", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            foreach (DataGridViewRow row in dgvMultiMappings.Rows)
            {
                string url = row.Cells["ApiCall"].Value?.ToString()?.Trim();
                if (string.IsNullOrEmpty(url) || ApiCaller.IsValidUrl(url)) continue;
                MessageBox.Show(ApiCaller.InvalidUrlMessage, "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                dgvMultiMappings.CurrentCell = row.Cells["ApiCall"];
                dgvMultiMappings.Focus();
                return false;
            }

            return true;
        }

        // ── Live test ────────────────────────────────────────────────────────────

        private readonly List<DigitalInput> _testInputs = new List<DigitalInput>();
        private readonly Dictionary<int, bool> _testStates = new Dictionary<int, bool>();
        private List<int> _testChannels = new List<int>();
        private DataRef _testDataRef;
        private string _testRefName;
        private Timer _testTimer;
        private bool _testRunning;
        private string _testError;
        private bool _testPausedInputs; // running input devices were released so the test can open the same channels
        private string _testOpenError;
        private int _testSession;
        private bool _testStarting;
        private bool _testRestoreRequested = true;

        private void InitMultiInputTest()
        {
            btnMultiTest.Click += async (s, e) => { if (_testRunning) StopMultiTest(); else await StartMultiTest(); };
            pnlAdvancedProperties_MultiInputs.VisibleChanged += (s, e) => { if (!pnlAdvancedProperties_MultiInputs.Visible) StopMultiTest(); };
            clbMultiChannels.Toggled += (s, e) => StopMultiTest();
            cboDeviceHub.SelectedIndexChanged += (s, e) => StopMultiTest();
            nudDeviceHubPort.SelectedIndexChanged += (s, e) => StopMultiTest();
            FormClosing += (s, e) => StopMultiTest(restoreInputs: false); // app is exiting: nothing to restore
            _testTimer = new Timer { Interval = 300 };
            _testTimer.Tick += (s, e) => UpdateMultiTestDisplay();
        }

        private async Task StartMultiTest()
        {
            var channels = GetCheckedMultiChannelsOrdered();
            if (channels.Count < 2)
            {
                MessageBox.Show("Tick at least 2 channels first.", "Test", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            var hub = SelectedHub();
            if (hub == null)
            {
                MessageBox.Show("Select a hub first.", "Test", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            int session = ++_testSession;
            _testStarting = true;
            _testRestoreRequested = true;
            int serial = hub.Serial;
            int hubPort = (int)nudDeviceHubPort.Value;
            btnMultiTest.Enabled = false;
            btnMultiTest.Text = "Connecting...";

            // A channel can only be opened once: release the running input devices (from the saved config) while testing.
            // They are re-created from the config when the test stops.
            await PauseInputDevicesForTestAsync(nameof(StartMultiTest));
            if (session != _testSession) { _testStarting = false; CleanupMultiTest(_testRestoreRequested); return; }
            _testError = null; _testOpenError = null;
            _testChannels = channels;
            _testStates.Clear();

            var failed = new List<int>();
            foreach (int ch in channels)
            {
                int channel = ch;
                try
                {
                    var di = new DigitalInput { DeviceSerialNumber = serial, Channel = channel };
                    if (hubPort >= 0) { di.HubPort = hubPort; di.IsRemote = true; } // same as the running mapping; -1 = USB
                    di.StateChange += (s, e) =>
                    {
                        _testStates[channel] = e.State;
                        if (IsHandleCreated) BeginInvoke(new Action(UpdateMultiTestDisplay));
                    };
                    await Task.Run(() => di.Open(3000));
                    if (session != _testSession) { try { di.Close(); } catch { } break; }
                    _testStates[channel] = di.State;
                    _testInputs.Add(di);
                }
                catch (Exception ex) { failed.Add(channel); _testOpenError = ex.Message; }
            }
            if (failed.Count > 0) _testError = "Could not open channel(s): " + string.Join(", ", failed) + " (check hub and port"+ (string.IsNullOrEmpty(_testOpenError) ? "" : "; " + _testOpenError) + ").";

            _testRefName = null; _testDataRef = null;
            string refText = txtDeviceProsimRef.Text.Trim();
            if (refText.Length > 0 && _prosim.IsConnected)
            {
                _testRefName = refText.StartsWith("system.", StringComparison.OrdinalIgnoreCase) ? refText : ProsimRefCatalog.Switches + refText;
                try { _testDataRef = new DataRef(_testRefName, 100, _prosim.Connection); } catch { _testDataRef = null; }
            }

            _testStarting = false;
            if (session != _testSession) { CleanupMultiTest(_testRestoreRequested); return; }
            _testRunning = true;
            btnMultiTest.Enabled = true;
            TestButtonStyle.SetRunning(btnMultiTest, true);
            lblMultiTestSummary.Visible = true;
            _testTimer.Start();
            UpdateMultiTestDisplay();
        }

        private void StopMultiTest(bool restoreInputs = true)
        {
            _testSession++; // cancels a test that is still connecting
            _testRestoreRequested = restoreInputs;
            if (_testStarting) return; // StartMultiTest sees the new session and cleans up itself
            CleanupMultiTest(restoreInputs);
        }

        // The saved config is about to (re)load input devices and must win: stop the test and do not restore anything.
        // Returns true when the test had released the running input devices (the caller then loads them all fresh).
        // Safe to call from any thread.
        internal bool StopMultiTestForConfig()
        {
            if (!IsHandleCreated || IsDisposed) return false;
            bool wasPaused = false;
            Action stop = () => { wasPaused = _testPausedInputs; StopMultiTest(restoreInputs: false); StopInputTest(restoreInputs: false); };
            if (InvokeRequired) Invoke(stop); else stop();
            return wasPaused;
        }

        private void CleanupMultiTest(bool restoreInputs)
        {
            // nothing of this test to clean up (a pause started by the Input test is that test's to restore)
            if (!_testRunning && _testInputs.Count == 0 && _testPauseOwner != nameof(StartMultiTest)) return;
            _testRunning = false;
            _testTimer?.Stop();
            foreach (var di in _testInputs) { try { di.Close(); } catch { } }
            _testInputs.Clear();
            _testDataRef = null;
            if (btnMultiTest != null)
            {
                btnMultiTest.Enabled = true;
                TestButtonStyle.SetRunning(btnMultiTest, false);
                lblMultiTestSummary.Visible = false;
            }
            HighlightMultiRow(null);

            RestoreInputDevicesAfterTest(nameof(StartMultiTest), restoreInputs);
        }

        // Shared by the Multi-Input and Input tests: a channel can only be opened once, so the running input
        // devices (from the saved config) are released while a test runs and re-created from the config afterwards.
        // Only the test that released them (the owner) gives them back.
        private string _testPauseOwner;
        private async Task PauseInputDevicesForTestAsync(string owner)
        {
            if (!_configsInsLoaded) return;
            await Task.Run(() => _devices.UnloadInputDevices());
            _configsInsLoaded = false;
            _testPausedInputs = true;
            _testPauseOwner = owner;
        }

        private void RestoreInputDevicesAfterTest(string owner, bool restoreInputs)
        {
            if (!_testPausedInputs || _testPauseOwner != owner) return;
            _testPausedInputs = false;
            _testPauseOwner = null;
            if (!restoreInputs || !_prosim.IsConnected) return;
            Task.Run(() =>
            {
                try
                {
                    _devices.LoadInputDevices(_config.Load());
                    _configsInsLoaded = true;
                    if (!IsDisposed) BeginInvoke(new Action(RefreshStatusBoard));
                }
                catch (Exception ex) { DisplayErrorLog("Error restoring inputs after test: " + ex.Message); }
            });
        }

        private void HighlightMultiRow(string key)
        {
            foreach (DataGridViewRow row in dgvMultiMappings.Rows)
                row.DefaultCellStyle.BackColor = key != null && row.Cells["Combination"].Value?.ToString() == key
                    ? Color.FromArgb(254, 240, 138) : Color.Empty;
        }

        private void UpdateMultiTestDisplay()
        {
            if (!_testRunning) return;

            var key = new StringBuilder();
            var inputs = new List<string>();
            foreach (int ch in _testChannels)
            {
                bool on = _testStates.TryGetValue(ch, out bool s) && s;
                key.Append(on ? '1' : '0');
                inputs.Add("Ch " + ch + ": " + (on ? "ON" : "off"));
            }
            string k = key.ToString();
            HighlightMultiRow(k);

            string rowValue = null, rowApi = null;
            foreach (DataGridViewRow row in dgvMultiMappings.Rows)
                if (row.Cells["Combination"].Value?.ToString() == k)
                {
                    rowValue = row.Cells["Value"].Value?.ToString();
                    rowApi = row.Cells["ApiCall"].Value?.ToString()?.Trim().NullIfEmpty();
                    break;
                }

            var sb = new StringBuilder();
            if (_testError != null) sb.AppendLine(_testError);
            sb.AppendLine("Inputs:  " + string.Join("   ", inputs));
            sb.AppendLine("Matching row:  " + (rowValue == null || rowValue == NotUsedText
                ? "Not used (nothing is sent for this combination)"
                : "sends " + rowValue));
            if (rowApi != null) sb.AppendLine("API call (not made by the test):  " + rowApi);
            if (_testDataRef != null)
            {
                string live;
                try { live = Convert.ToString(_testDataRef.value, System.Globalization.CultureInfo.InvariantCulture); }
                catch { live = "unavailable"; }
                sb.Append("ProSim live value (" + _testRefName + "):  " + live);
            }
            else sb.Append(_prosim.IsConnected ? "ProSim live value:  pick a ProSim ref to see it" : "ProSim live value:  not connected");
            lblMultiTestSummary.Text = sb.ToString();
        }
    }
}
