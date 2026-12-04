using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    // "Links" category: direct input -> PWM output mapping (no ProSim)
    public partial class Form1
    {
        private const string LinkCategory = "Links";

        private Panel pnlAdvancedProperties_Links;
        private FormGrid pnlLinkGrid;
        private TextBox txtLinkName, txtLinkFreq;
        private ComboBox cboLinkSource, cboLinkInHub, cboLinkOutHub;
        private HubPortComboBox nudLinkInPort, nudLinkOutPort;
        private NumericUpDown nudLinkInChannel, nudLinkOutChannel;
        private CheckBox chkLinkUseRange, chkLinkInvert;
        private NumericUpDown nudLinkInMin, nudLinkInMax, nudLinkOutMin, nudLinkOutMax, nudLinkCurve, nudLinkMinChange, nudLinkInterval;
        private readonly List<Control> _linkVoltageOnly = new List<Control>();
        private Label lblLinkInHint;

        private ModernButton btnLinkTest;
        private Label lblLinkTestStatus;
        private PhidgetsLink _linkTest;
        private bool _linkTestStarting;
        private readonly List<PhidgetsLink> _linkReleased = new List<PhidgetsLink>();

        private bool LinkIsVoltage => cboLinkSource.SelectedIndex != 1;

        private Panel BuildLinkEditor()
        {
            var host = NewEditorPanel();
            var grid = new FormGrid(_tips);
            pnlLinkGrid = grid;

            DcSection(grid, "Link", "Drive an output directly from an input (no ProSim)");
            txtLinkName = new ModernTextBox();
            DcRow(grid, "Name (optional)", txtLinkName, "A label for this link, e.g. Cabin light dimmer.", full: true);

            // ── Input ──
            DcSection(grid, "Input", "What controls the output");
            cboLinkSource = new ModernComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            cboLinkSource.Items.AddRange(new object[] { "Voltage Input (potentiometer / sensor)", "Digital Input (switch)" });
            cboLinkSource.SelectedIndex = 0;
            DcRow(grid, "Input type", cboLinkSource, "Voltage Input gives a smooth range; Digital Input is on/off.");
            cboLinkInHub = new ModernComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            DcRow(grid, "Hub", cboLinkInHub, "Phidgets hub the input is connected to.");
            nudLinkInPort = new HubPortComboBox();
            nudLinkInChannel = DcNumber(0, 63, 0, 0);
            DcRow(grid, "Hub port", nudLinkInPort, "Hub port of the input.");
            DcRow(grid, "Channel", nudLinkInChannel, "Channel of the input.");

            chkLinkUseRange = new CheckBox { Text = "Read volts instead of ratio (0–1)" };
            AddLinkVoltageRow(grid, null, chkLinkUseRange, "Check to use real volts (VoltageInput) instead of the 0–1 ratio.", true);
            nudLinkInMin = new ModernNumeric { Minimum = -100, Maximum = 100, DecimalPlaces = 3, Increment = 0.01M, Value = 0 };
            AddLinkVoltageRow(grid, "Input at min", nudLinkInMin, "Input reading that should give the minimum output (e.g. pot fully down).");
            nudLinkInMax = new ModernNumeric { Minimum = -100, Maximum = 100, DecimalPlaces = 3, Increment = 0.01M, Value = 1 };
            AddLinkVoltageRow(grid, "Input at max", nudLinkInMax, "Input reading that should give the maximum output (e.g. pot fully up).");
            nudLinkCurve = new ModernNumeric { Minimum = 0.1M, Maximum = 10, DecimalPlaces = 2, Increment = 0.1M, Value = 1 };
            AddLinkVoltageRow(grid, "Response curve", nudLinkCurve, "1 = linear. Above 1 the output starts slowly; below 1 it starts fast.");
            lblLinkInHint = new Label { Text = "Ratio: 0 – 1", AutoSize = true, ForeColor = Theme.Muted, Font = Theme.Small, UseMnemonic = false };
            lblLinkInHint.Margin = new Padding(0, 6, 0, 0);
            AddLinkVoltageRow(grid, "Range", lblLinkInHint, "Unit of the two values above.");

            chkLinkInvert = new CheckBox { Text = "Invert (high input = low output)" };
            DcRow(grid, null, chkLinkInvert, "Swap which end of the input gives the minimum output.", full: true);

            // ── Output ──
            DcSection(grid, "Output (PWM)", "Digital output driven by duty cycle");
            cboLinkOutHub = new ModernComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            DcRow(grid, "Hub", cboLinkOutHub, "Phidgets hub the output is connected to.");
            nudLinkOutPort = new HubPortComboBox();
            nudLinkOutChannel = DcNumber(0, 63, 0, 0);
            DcRow(grid, "Hub port", nudLinkOutPort, "Hub port of the output.");
            DcRow(grid, "Channel", nudLinkOutChannel, "Channel of the output.");
            nudLinkOutMin = new ModernNumeric { Minimum = 0, Maximum = 100, DecimalPlaces = 1, Value = 0 };
            DcRow(grid, "Output at min (%)", nudLinkOutMin, "PWM duty cycle at the minimum input (0 = off).");
            nudLinkOutMax = new ModernNumeric { Minimum = 0, Maximum = 100, DecimalPlaces = 1, Value = 100 };
            DcRow(grid, "Output at max (%)", nudLinkOutMax, "PWM duty cycle at the maximum input (100 = fully on).");
            txtLinkFreq = new ModernTextBox();
            DcRow(grid, "Frequency (Hz)", txtLinkFreq, "Optional. PWM frequency, set once when the link starts and never changed. Empty keeps the device default.");
            txtLinkFreq.HandleCreated += (s, e) => SendMessage(txtLinkFreq.Handle, EM_SETCUEBANNER, (IntPtr)1, "optional");

            // ── Tuning (voltage only) ──
            _linkVoltageOnly.Add(grid.Section("Tuning"));
            nudLinkMinChange = new ModernNumeric { Minimum = 0, Maximum = 10, DecimalPlaces = 4, Increment = 0.001M, Value = 0.002M };
            AddLinkVoltageRow(grid, "Min change", nudLinkMinChange, "Ignore input changes smaller than this.");
            nudLinkInterval = DcNumber(8, 10000, 0, 50);
            AddLinkVoltageRow(grid, "Interval (ms)", nudLinkInterval, "How often the input is sampled.");

            // ── Test ──
            DcSection(grid, "Test (not saved)", "Run this link live using the values above");
            btnLinkTest = new ModernButton(); TestButtonStyle.Apply(btnLinkTest);
            lblLinkTestStatus = new Label { Text = "Stopped", ForeColor = Theme.Muted, Font = Theme.Small, UseMnemonic = false };
            grid.AddTestRow(btnLinkTest, lblLinkTestStatus, "Turn the potentiometer (or flip the switch) and watch the output follow. Stops when you switch item or page.");

            cboLinkSource.SelectedIndexChanged += (s, e) => UpdateLinkSourceVisibility();
            chkLinkUseRange.CheckedChanged += (s, e) => UpdateLinkSourceVisibility();
            btnLinkTest.Click += async (s, e) => { if (_linkTest == null) await StartLinkTest(); else StopLinkTest(); };
            grid.VisibleChanged += (s, e) => { if (!grid.Visible) StopLinkTest(); };
            FormClosing += (s, e) => StopLinkTest();

            host.Controls.Add(grid);
            grid.Visible = false;
            pnlAdvancedProperties_Links = host;
            return host;
        }

        // Adds a field and remembers it so it can be hidden for digital inputs
        private void AddLinkVoltageRow(FormGrid grid, string label, Control input, string tip, bool full = false)
        {
            DcRow(grid, label, input, tip, full ? (bool?)true : null);
            _linkVoltageOnly.Add(input);
        }

        private void UpdateLinkSourceVisibility()
        {
            bool voltage = LinkIsVoltage;
            foreach (var c in _linkVoltageOnly) pnlLinkGrid.SetVisible(c, voltage);
            if (voltage)
            {
                chkLinkInvert.Text = "Invert (high input = low output)";
                lblLinkInHint.Text = chkLinkUseRange.Checked ? "Volts" : "Ratio: 0 – 1";
            }
            else
            {
                chkLinkInvert.Text = "Invert (switch on = minimum output)";
            }
        }

        // ── List / editor wiring ──────────────────────────────────────────────────
        private static string LinkLabel(PhidgetsLinkInst l)
        {
            string src = l.SourceType == LinkSourceType.DigitalInput ? "D" : "V";
            string text = !string.IsNullOrWhiteSpace(l.Name) ? l.Name : $"{src}{l.Channel} → {l.OutChannel}";
            return string.Join("\t", x_Short(l.Serial), PortText(l.HubPort), l.Channel.ToString(), text);
        }

        private void ResetLinkEditor()
        {
            if (pnlAdvancedProperties_Links == null) return;
            StopLinkTest();
            txtLinkName.Text = "";
            cboLinkSource.SelectedIndex = 0;
            nudLinkInPort.Value = 0; nudLinkInChannel.Value = 0;
            nudLinkOutPort.Value = 0; nudLinkOutChannel.Value = 0;
            chkLinkUseRange.Checked = false;
            chkLinkInvert.Checked = false;
            nudLinkInMin.Value = 0; nudLinkInMax.Value = 1;
            nudLinkCurve.Value = 1;
            nudLinkOutMin.Value = 0; nudLinkOutMax.Value = 100;
            txtLinkFreq.Text = "";
            nudLinkMinChange.Value = 0.002M;
            nudLinkInterval.Value = 50;
            UpdateLinkSourceVisibility();
            pnlLinkGrid.Visible = false;
            pnlAdvancedProperties_Links.Visible = false;
        }

        private void SelectHub(ComboBox cbo, int serial)
        {
            var hub = _hubs.GetAll().FirstOrDefault(h => h.Serial == serial);
            if (hub != null) cbo.Text = HubText(hub);
        }

        private void ShowLinkPanel()
        {
            SetGeneralPropertiesVisibility(false); // Links have their own input + output hub selectors
            ShowEditorPanel(pnlAdvancedProperties_Links);
            pnlLinkGrid.Visible = true;
            UpdateLinkSourceVisibility();
        }

        private void NewLinkEditor()
        {
            var hubs = _hubs.GetAll();
            ResetLinkEditor();
            PopulateHubDropdown(cboLinkInHub, hubs);
            PopulateHubDropdown(cboLinkOutHub, hubs);
            lblCardItemTitle.Text = "New Link";
            ShowLinkPanel();
        }

        private void LoadLinkEditor(PhidgetsLinkInst l)
        {
            var hubs = _hubs.GetAll();
            ResetLinkEditor();
            PopulateHubDropdown(cboLinkInHub, hubs);
            PopulateHubDropdown(cboLinkOutHub, hubs);
            SelectHub(cboLinkInHub, l.Serial);
            SelectHub(cboLinkOutHub, l.OutSerial);

            txtLinkName.Text = l.Name ?? "";
            cboLinkSource.SelectedIndex = l.SourceType == LinkSourceType.DigitalInput ? 1 : 0;
            nudLinkInPort.Value = ClampToRange(l.HubPort, nudLinkInPort.Minimum, nudLinkInPort.Maximum);
            nudLinkInChannel.Value = ClampToRange(l.Channel, nudLinkInChannel.Minimum, nudLinkInChannel.Maximum);
            nudLinkOutPort.Value = ClampToRange(l.OutHubPort, nudLinkOutPort.Minimum, nudLinkOutPort.Maximum);
            nudLinkOutChannel.Value = ClampToRange(l.OutChannel, nudLinkOutChannel.Minimum, nudLinkOutChannel.Maximum);
            chkLinkUseRange.Checked = l.UseRange;
            chkLinkInvert.Checked = l.InvertInput;
            SetNud(nudLinkInMin, l.InputMin);
            SetNud(nudLinkInMax, l.InputMax);
            SetNud(nudLinkCurve, l.CurvePower > 0 ? l.CurvePower : 1);
            SetNud(nudLinkOutMin, l.OutputMin * 100);
            SetNud(nudLinkOutMax, l.OutputMax * 100);
            txtLinkFreq.Text = l.Frequency?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
            SetNud(nudLinkMinChange, l.MinChangeTriggerValue);
            SetNud(nudLinkInterval, l.DataInterval > 0 ? l.DataInterval : 50);
            lblCardItemTitle.Text = "Edit Link";
            ShowLinkPanel();
        }

        // Fills `l` from the form; returns false (with a message) when something is invalid
        private bool TryReadLinkEditor(PhidgetsLinkInst l)
        {
            var hubs = _hubs.GetAll();
            var inHub = hubs.FirstOrDefault(h => HubText(h) == cboLinkInHub.Text);
            var outHub = hubs.FirstOrDefault(h => HubText(h) == cboLinkOutHub.Text);
            if (inHub == null || outHub == null)
            {
                MessageBox.Show("Select a Phidgets hub for both the input and the output.", "Link", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            if (LinkIsVoltage && nudLinkInMin.Value == nudLinkInMax.Value)
            {
                MessageBox.Show("Input at minimum and maximum must be different.", "Link", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            double? freq = null;
            string freqText = txtLinkFreq.Text.Trim();
            if (freqText != "")
            {
                if (!double.TryParse(freqText, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double hz) || hz <= 0)
                {
                    MessageBox.Show("Frequency must be a positive number of Hz, or empty.", "Link", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    txtLinkFreq.Focus();
                    return false;
                }
                freq = hz;
            }

            l.Name = txtLinkName.Text.NullIfEmpty();
            l.Frequency = freq;
            l.SourceType = LinkIsVoltage ? LinkSourceType.VoltageInput : LinkSourceType.DigitalInput;
            l.Serial = inHub.Serial;
            l.HubPort = (int)nudLinkInPort.Value;
            l.Channel = (int)nudLinkInChannel.Value;
            l.UseRange = LinkIsVoltage && chkLinkUseRange.Checked;
            l.InvertInput = chkLinkInvert.Checked;
            l.InputMin = (double)nudLinkInMin.Value;
            l.InputMax = (double)nudLinkInMax.Value;
            l.CurvePower = (double)nudLinkCurve.Value;
            l.MinChangeTriggerValue = (double)nudLinkMinChange.Value;
            l.DataInterval = (int)nudLinkInterval.Value;
            l.OutSerial = outHub.Serial;
            l.OutHubPort = (int)nudLinkOutPort.Value;
            l.OutChannel = (int)nudLinkOutChannel.Value;
            l.OutputMin = (double)nudLinkOutMin.Value / 100.0;
            l.OutputMax = (double)nudLinkOutMax.Value / 100.0;
            return true;
        }

        private void SaveLink()
        {
            try
            {
                var cfg = _config.Load() ?? new Config();
                cfg.PhidgetsLinkInstances = cfg.PhidgetsLinkInstances ?? new List<PhidgetsLinkInst>();
                int idx = (lstDevices.SelectedItem as DeviceListItem)?.Index ?? -1;
                var l = EditTarget(cfg.PhidgetsLinkInstances, idx, out int at, out bool isNew);
                if (!TryReadLinkEditor(l))
                {
                    return; // nothing is written; the unsaved target is discarded with this config copy
                }
                StopLinkTest(); // release the test's channels before the link is (re)started
                WriteConfig(cfg);
                DisplayInfoLog("Link saved.");
                ShowEditorStatus("✓ Saved");
                ApplyDeviceChanges(LinkCategory);

                LoadDeviceListForCategory(LinkCategory);
                for (int i = 0; i < lstDevices.Items.Count; i++)
                {
                    if ((lstDevices.Items[i] as DeviceListItem)?.Index == at) { lstDevices.SelectedIndex = i; break; }
                }
            }
            catch (Exception ex) { DisplayErrorLog("Save error: " + ex.Message); }
        }

        // ── Live test ─────────────────────────────────────────────────────────────
        private async System.Threading.Tasks.Task StartLinkTest()
        {
            if (_linkTestStarting || _linkTest != null) return;
            var inst = new PhidgetsLinkInst();
            if (!TryReadLinkEditor(inst)) return;

            _linkTestStarting = true;
            btnLinkTest.Enabled = false;
            SetLinkTestStatus("Connecting…", Theme.Warning);
            var test = new PhidgetsLink(inst);
            try
            {
                // Release running links that use the same input or output channel so the test can open them
                var live = _devices?.Links.Where(l => l.IsRunning && (l.InputKey == test.InputKey || l.OutputKey == test.OutputKey
                                                                     || l.InputKey == test.OutputKey || l.OutputKey == test.InputKey)).ToList()
                           ?? new List<PhidgetsLink>();
                await System.Threading.Tasks.Task.Run(() => { foreach (var l in live) { l.Disconnect(); _linkReleased.Add(l); } });

                test.Changed += (x, duty) =>
                {
                    if (IsDisposed || !IsHandleCreated) return;
                    string input = inst.SourceType == LinkSourceType.DigitalInput
                        ? (x >= 0.5 ? "ON" : "OFF")
                        : x.ToString("0.000") + (inst.UseRange ? " V" : "");
                    BeginInvoke(new Action(() => SetLinkTestStatus($"Input {input}  →  Output {duty * 100:0.#}%", Theme.Success)));
                };
                if (await test.Start())
                {
                    _linkTest = test;
                    TestButtonStyle.SetRunning(btnLinkTest, true);
                    SetLinkTestStatus("Running — waiting for input…", Theme.Success);
                }
                else
                {
                    ReconnectLinksLive();
                    SetLinkTestStatus("Could not open: " + test.LastError, Theme.Danger);
                }
            }
            catch (Exception ex)
            {
                test.Stop();
                ReconnectLinksLive();
                SetLinkTestStatus("Test error: " + ex.Message, Theme.Danger);
            }
            finally
            {
                _linkTestStarting = false;
                btnLinkTest.Enabled = true;
            }
        }

        private void StopLinkTest()
        {
            var t = _linkTest;
            _linkTest = null;
            t?.Stop();
            ReconnectLinksLive();
            if (btnLinkTest != null && !btnLinkTest.IsDisposed)
            {
                TestButtonStyle.SetRunning(btnLinkTest, false);
                if (t != null) SetLinkTestStatus("Stopped", Theme.Muted);
            }
        }

        // Hand the channels back to the running links once the test is done
        private void ReconnectLinksLive()
        {
            var released = _linkReleased.ToList();
            _linkReleased.Clear();
            foreach (var l in released) l.Reconnect();
        }

        private void SetLinkTestStatus(string text, Color color)
        {
            if (lblLinkTestStatus == null || lblLinkTestStatus.IsDisposed) return;
            lblLinkTestStatus.Text = text;
            lblLinkTestStatus.ForeColor = color;
        }
    }
}
