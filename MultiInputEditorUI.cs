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
        private CheckedListBox clbMultiChannels;
        private DataGridView dgvMultiMappings;
        private Label lblMultiHelp;
        private Button btnMultiTest;
        private Label lblMultiTestSummary;
        private bool _suppressMultiChannelsChange = false;

        // ── Wiring (called once from the constructor, after InitializeComponent) ──
        private void InitMultiInputEditor()
        {
            clbMultiChannels.ItemCheck += ClbMultiChannels_ItemCheck;
            lstDevices.SelectedIndexChanged += (s, e) => StopMultiTest(); // switching entry
            btnAddDevice.Click += (s, e) => StopMultiTest();
            // commit the dropdown as soon as it changes so the value is stored right away
            dgvMultiMappings.CurrentCellDirtyStateChanged += (s, e) => { if (dgvMultiMappings.IsCurrentCellDirty) dgvMultiMappings.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            dgvMultiMappings.DataError += (s, e) => e.ThrowException = false;
            txtDeviceProsimRef.TextChanged += (s, e) => RefreshMultiValueLabels();
            InitMultiInputTest();
        }

        // ── Controls ─────────────────────────────────────────────────────────────
        private void InitializeMultiInputsFields_Custom()
        {
            // Hub, hub port and ProSim ref come from the common form (pnlGeneralProperties)
            Label lblInstr = new Label();
            lblInstr.Text = "1. Tick all the channels this switch is wired to.";
            lblInstr.Font = new System.Drawing.Font("Segoe UI", 8.25F);
            lblInstr.ForeColor = System.Drawing.Color.FromArgb(71, 85, 105);
            lblInstr.Location = new System.Drawing.Point(0, 0);
            lblInstr.Size = new System.Drawing.Size(390, 18);
            lblInstr.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            this.pnlAdvancedProperties_MultiInputs.Controls.Add(lblInstr);

            Label lblChannels = new Label(); lblExRefText(lblChannels, "Channels:", 20); lblChannels.Location = new System.Drawing.Point(0, 24); lblChannels.Font = new System.Drawing.Font("Segoe UI", 8.5F, System.Drawing.FontStyle.Bold);
            this.clbMultiChannels = new CheckedListBox(); this.clbMultiChannels.Location = new System.Drawing.Point(0, 44); this.clbMultiChannels.Size = new System.Drawing.Size(250, 76);
            this.clbMultiChannels.MultiColumn = true; this.clbMultiChannels.ColumnWidth = 48;
            this.clbMultiChannels.CheckOnClick = true;
            this.clbMultiChannels.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            for (int i = 0; i <= 15; i++) this.clbMultiChannels.Items.Add(i.ToString());

            Label lblInstr2 = new Label();
            lblInstr2.Text = "2. The table lists every possible combination of those inputs (ON = input active, off = inactive). It does not show the current live switch position (use test for that).\r\n" +
                             "3. For each combination, enter the ProSim value to send when the inputs match it.";
            lblInstr2.Font = lblInstr.Font;
            lblInstr2.ForeColor = lblInstr.ForeColor;
            lblInstr2.Location = new System.Drawing.Point(0, 130);
            lblInstr2.Size = new System.Drawing.Size(390, 70);
            lblInstr2.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            this.pnlAdvancedProperties_MultiInputs.Controls.Add(lblInstr2);

            this.dgvMultiMappings = new DataGridView();
            this.dgvMultiMappings.Location = new System.Drawing.Point(0, 204);
            this.dgvMultiMappings.Size = new System.Drawing.Size(390, 150);
            this.dgvMultiMappings.ScrollBars = ScrollBars.None;
            this.dgvMultiMappings.AllowUserToResizeColumns = false;
            this.dgvMultiMappings.AllowUserToResizeRows = false;
            this.dgvMultiMappings.BackgroundColor = System.Drawing.Color.White;
            this.dgvMultiMappings.BorderStyle = BorderStyle.FixedSingle;
            this.dgvMultiMappings.Anchor = AnchorStyles.Top | AnchorStyles.Left; // fixed compact size, set in RebuildMultiMappingsGrid
            this.dgvMultiMappings.AllowUserToAddRows = false;
            this.dgvMultiMappings.AllowUserToDeleteRows = false;
            this.dgvMultiMappings.RowHeadersVisible = false;
            this.dgvMultiMappings.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
            this.dgvMultiMappings.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            this.dgvMultiMappings.ColumnHeadersHeight = 24;
            this.dgvMultiMappings.RowTemplate.Height = 22;
            this.dgvMultiMappings.AllowUserToResizeColumns = false;
            this.dgvMultiMappings.SelectionMode = DataGridViewSelectionMode.CellSelect;
            this.dgvMultiMappings.MultiSelect = false;
            // columns are rebuilt per selected channel in RebuildMultiMappingsGrid
            this.dgvMultiMappings.Columns.Add(new DataGridViewTextBoxColumn { Name = "Combination", HeaderText = "Key", ReadOnly = true, Visible = false });
            var valueCombo = new DataGridViewComboBoxColumn
            {
                Name = "Value", HeaderText = "ProSim Value ▾", Width = 210, MinimumWidth = 30,
                DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox, FlatStyle = FlatStyle.Flat,
                SortMode = DataGridViewColumnSortMode.NotSortable
            };
            for (int i = 0; i <= 8; i++) valueCombo.Items.Add(i.ToString()); // re-filled with labels when a ProSim ref is chosen
            valueCombo.DefaultCellStyle.BackColor = System.Drawing.Color.FromArgb(239, 246, 255);
            this.dgvMultiMappings.Columns.Add(valueCombo);
            this.dgvMultiMappings.EditMode = DataGridViewEditMode.EditOnEnter;
            this.dgvMultiMappings.ReadOnly = false;

            Label lblHelp = this.lblMultiHelp = new Label();
            lblHelp.Text = "Combinations set to \"Not used\" are not stored and do not send a value to ProSim.";
            lblHelp.Font = new System.Drawing.Font("Segoe UI", 8.25F);
            lblHelp.ForeColor = System.Drawing.Color.FromArgb(100, 116, 139);
            lblHelp.Location = new System.Drawing.Point(0, 260);
            lblHelp.Size = new System.Drawing.Size(390, 18);
            lblHelp.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            lblHelp.Size = new System.Drawing.Size(390, 18);
            this.pnlAdvancedProperties_MultiInputs.AutoScroll = true;

            this.pnlAdvancedProperties_MultiInputs.Controls.Add(lblChannels); this.pnlAdvancedProperties_MultiInputs.Controls.Add(this.clbMultiChannels);
            this.pnlAdvancedProperties_MultiInputs.Controls.Add(this.dgvMultiMappings);
            this.pnlAdvancedProperties_MultiInputs.Controls.Add(lblHelp);

            this.btnMultiTest = new Button();
            this.btnMultiTest.Text = "Test";
            this.btnMultiTest.FlatStyle = FlatStyle.Flat;
            this.btnMultiTest.Location = new System.Drawing.Point(0, 290);
            this.btnMultiTest.Size = new System.Drawing.Size(110, 26);
            this.btnMultiTest.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            this.lblMultiTestSummary = new Label();
            this.lblMultiTestSummary.Font = new System.Drawing.Font("Segoe UI", 8.5F);
            this.lblMultiTestSummary.ForeColor = System.Drawing.Color.FromArgb(51, 65, 85);
            this.lblMultiTestSummary.Location = new System.Drawing.Point(0, 322);
            this.lblMultiTestSummary.Size = new System.Drawing.Size(390, 84);
            this.lblMultiTestSummary.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            this.lblMultiTestSummary.Visible = false;
            this.pnlAdvancedProperties_MultiInputs.Controls.Add(this.btnMultiTest);
            this.pnlAdvancedProperties_MultiInputs.Controls.Add(this.lblMultiTestSummary);
        }

        // ── Editor values / table ────────────────────────────────────────────────

        private void SetMultiInputEditorValues(PhidgetsMultiInputInst multi)
        {
            _suppressMultiChannelsChange = true;
            for (int i = 0; i < clbMultiChannels.Items.Count; i++)
                clbMultiChannels.SetItemChecked(i, false);

            if (multi.Channels != null)
            {
                foreach (var channel in multi.Channels)
                {
                    int idx = clbMultiChannels.Items.IndexOf(channel.ToString());
                    if (idx >= 0) clbMultiChannels.SetItemChecked(idx, true);
                }
            }
            _suppressMultiChannelsChange = false;

            RebuildMultiMappingsGrid(multi.Mappings);
        }

        private void ClbMultiChannels_ItemCheck(object sender, ItemCheckEventArgs e)
        {
            if (_suppressMultiChannelsChange) return;

            int checkedCount = clbMultiChannels.CheckedItems.Count + (e.NewValue == CheckState.Checked ? 1 : -1);
            if (checkedCount < 0) checkedCount = 0;
            if (checkedCount > 8)
            {
                e.NewValue = e.CurrentValue;
                MessageBox.Show("Select up to 8 channels to keep mappings manageable.", "Multi-Input", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            BeginInvoke(new Action(() => RebuildMultiMappingsGrid()));
        }

        private List<int> GetCheckedMultiChannelsOrdered()
        {
            var result = new List<int>();
            foreach (var item in clbMultiChannels.CheckedItems)
            {
                if (int.TryParse(item?.ToString(), out int channel))
                    result.Add(channel);
            }
            return result.OrderBy(x => x).ToList();
        }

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

        private void RebuildMultiMappingsGrid(Dictionary<string, int> existingMappings = null)
        {
            var channels = GetCheckedMultiChannelsOrdered();
            var currentValues = ReadMultiMappingsFromGrid();
            if (existingMappings != null)
            {
                foreach (var kv in existingMappings)
                    currentValues[kv.Key] = kv.Value;
            }

            // columns: hidden key | one read-only column per channel | value
            dgvMultiMappings.Rows.Clear();
            for (int c = dgvMultiMappings.Columns.Count - 1; c >= 0; c--)
            {
                string n = dgvMultiMappings.Columns[c].Name;
                if (n != "Combination" && n != "Value") dgvMultiMappings.Columns.RemoveAt(c);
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


        // compact grid: exactly as wide as its columns, as tall as its rows (capped, then scrolls vertically)
        private void SizeMultiGrid(int rows)
        {
            int w = 2;
            foreach (DataGridViewColumn col in dgvMultiMappings.Columns) if (col.Visible) w += col.Width;
            int contentH = 24 + rows * 22 + 2;
            int h = System.Math.Max(48, contentH); // no height cap: the editor panel scrolls instead of the grid
            dgvMultiMappings.Size = new System.Drawing.Size(w, h);
            if (lblMultiHelp != null) lblMultiHelp.Top = dgvMultiMappings.Bottom + 6;
            LayoutMultiTestControls();
        }

        private bool TryGetMultiInputMappings(out List<int> channels, out Dictionary<string, int> mappings)
        {
            channels = GetCheckedMultiChannelsOrdered();
            mappings = ReadMultiMappingsFromGrid();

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

            if (mappings.Count == 0)
            {
                MessageBox.Show("Set a ProSim value for at least one input combination (the rest can stay Not used).", "Validation", MessageBoxButtons.OK, MessageBoxIcon.Warning);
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
            clbMultiChannels.ItemCheck += (s, e) => StopMultiTest();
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
            var hub = _hubs.GetAll().FirstOrDefault(h => HubText(h) == cboDeviceHub.Text);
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
            if (_configsInsLoaded)
            {
                await Task.Run(() => _devices.UnloadInputDevices());
                _configsInsLoaded = false;
                _testPausedInputs = true;
            }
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
            btnMultiTest.Text = "Stop Test";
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
            Action stop = () => { wasPaused = _testPausedInputs; StopMultiTest(restoreInputs: false); };
            if (InvokeRequired) Invoke(stop); else stop();
            return wasPaused;
        }

        private void CleanupMultiTest(bool restoreInputs)
        {
            if (!_testRunning && _testInputs.Count == 0 && !_testPausedInputs) return;
            _testRunning = false;
            _testTimer?.Stop();
            foreach (var di in _testInputs) { try { di.Close(); } catch { } }
            _testInputs.Clear();
            _testDataRef = null;
            if (btnMultiTest != null)
            {
                btnMultiTest.Enabled = true;
                btnMultiTest.Text = "Test";
                lblMultiTestSummary.Visible = false;
            }
            HighlightMultiRow(null);
            LayoutMultiTestControls();

            if (_testPausedInputs)
            {
                _testPausedInputs = false;
                if (restoreInputs && _prosim.IsConnected)
                {
                    Task.Run(() =>
                    {
                        try
                        {
                            _devices.LoadInputDevices(_config.Load());
                            _configsInsLoaded = true;
                            if (!IsDisposed) BeginInvoke(new Action(UpdateTelemetryPanel));
                        }
                        catch (Exception ex) { DisplayErrorLog("Error restoring inputs after test: " + ex.Message); }
                    });
                }
            }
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

            string rowValue = null;
            foreach (DataGridViewRow row in dgvMultiMappings.Rows)
                if (row.Cells["Combination"].Value?.ToString() == k) { rowValue = row.Cells["Value"].Value?.ToString(); break; }

            var sb = new StringBuilder();
            if (_testError != null) sb.AppendLine(_testError);
            sb.AppendLine("Inputs:  " + string.Join("   ", inputs));
            sb.AppendLine("Matching row:  " + (rowValue == null || rowValue == NotUsedText
                ? "Not used (nothing is sent for this combination)"
                : "sends " + rowValue));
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

        // Test button + summary sit under the table's help note; called whenever the table is resized
        private void LayoutMultiTestControls()
        {
            if (btnMultiTest == null || lblMultiHelp == null) return;
            btnMultiTest.Top = lblMultiHelp.Bottom + 8;
            lblMultiTestSummary.Top = btnMultiTest.Bottom + 8;
        }
    }
}
