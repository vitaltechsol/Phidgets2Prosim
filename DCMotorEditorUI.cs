using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    /// <summary>List-item payload for the DC Motors category: the instance plus its index in the config list.</summary>
    internal class DcMotorRef
    {
        public int Index { get; set; }
        public PhidgetsDCMotorInst Inst { get; set; }
    }

    public partial class Form1
    {
        private const string DcMotorCategory = "DC Motors";

        private Panel pnlAdvancedProperties_DCMotors;
        private FormGrid pnlDcGrid;
        private int DcHubPort => (int)nudDeviceHubPort.Value;
        private TextBox txtDcRefTarget, txtDcRefFwd, txtDcRefBwd;
        private NumericUpDown nudDcAccel, nudDcCurrentLimit;
        private CheckBox chkDcReversed, chkDcFeedback;
        private HubPortComboBox nudDcViHubPort;
        private NumericUpDown nudDcViChannel;
        private TextBox txtDcViInPts, txtDcViOutPts, txtDcViMinChange;
        private readonly Dictionary<string, TextBox> _dcTuning = new Dictionary<string, TextBox>();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);
        private const int EM_SETCUEBANNER = 0x1501;

        // Tuning fields grouped by section: property name -> friendly label + tooltip
        private static readonly (string Section, (string Prop, string Label, string Tip)[] Fields)[] DcTuningLayout =
        {
            ("Speed & Motion", new[]
            {
                ("MaxVelocity",         "Max velocity",        "Top speed, 0–1 (fraction of full power)."),
                ("MinVelocity",         "Min velocity",        "Lowest speed that still moves the motor, 0–1."),
                ("VelocityBand",        "Slow-down band",      "Distance from the target where the motor starts to slow down."),
                ("CurveGamma",          "Curve gamma",         "Shapes the slow-down curve. Lower = brakes later."),
                ("MaxVelStepPerTick",   "Max speed step/tick", "Limits how fast the speed can change each tick (smoothness)."),
                ("SetpointSlewPerTick", "Target slew/tick",    "Limits how fast the target moves each tick."),
            }),
            ("PID & Accuracy", new[]
            {
                ("Kp",                  "Kp (proportional)",   "Proportional gain."),
                ("Ki",                  "Ki (integral)",       "Integral gain."),
                ("Kd",                  "Kd (derivative)",     "Derivative gain."),
                ("IOnBand",             "Integral on-band",    "Integral only accumulates within this distance of the target."),
                ("IntegralLimit",       "Integral limit",      "Clamp for the integral term."),
                ("DeadbandEnter",       "Deadband enter",      "Stop when this close to the target."),
                ("DeadbandExit",        "Deadband exit",       "Restart moving when farther than this from the target."),
                ("PositionFilterAlpha", "Position filter",     "Smoothing of the sensor reading, 0–1 (1 = no smoothing)."),
                ("TickMs",              "Control tick (ms)",   "Control loop period in milliseconds."),
            }),
        };

        // ── UI construction ───────────────────────────────────────────────────────
        private Panel BuildDCMotorEditor()
        {
            var host = NewEditorPanel();
            var grid = new FormGrid(_tips);

            // Hub and hub port come from the common form above (cboDeviceHub / nudDeviceHubPort)

            // ProSim
            DcSection(grid, "ProSim", "DataRefs that drive the motor");
            txtDcRefTarget = new ProsimRefBox { Prefixes = new[] { ProsimRefCatalog.Gauges } };
            DcRow(grid, "Target position", txtDcRefTarget, "ProSim DataRef the motor follows (config key: RefTargetPos), e.g. system.gauge.G_PED_ELEV_TRIM.");
            txtDcRefFwd = new ProsimRefBox();
            DcRow(grid, "Forward (optional)", txtDcRefFwd, "Optional DataRef that drives the motor forward.");
            txtDcRefBwd = new ProsimRefBox();
            DcRow(grid, "Backward (optional)", txtDcRefBwd, "Optional DataRef that drives the motor backward.");

            // Motor
            DcSection(grid, "Motor", "Electrical limits and direction");
            nudDcAccel = DcNumber(1, 100, 0, 50);
            DcRow(grid, "Acceleration", nudDcAccel, "How quickly the controller ramps speed up/down (1–100).");
            nudDcCurrentLimit = DcNumber(0.1M, 20, 1, 4);
            nudDcCurrentLimit.Increment = 0.5M;
            DcRow(grid, "Current limit (A)", nudDcCurrentLimit, "Maximum motor current in amps.");
            chkDcReversed = new CheckBox { Text = "Reverse motor direction" };
            DcRow(grid, null, chkDcReversed, "Flip the motor's rotation direction.");

            // Feedback
            DcSection(grid, "Position feedback", "Optional potentiometer / sensor on a Voltage Input");
            chkDcFeedback = new CheckBox { Text = "Use a voltage input as position sensor" };
            DcRow(grid, null, chkDcFeedback, "Required for closed-loop positioning to the target ref.", full: true);

            nudDcViHubPort = new HubPortComboBox();
            nudDcViChannel = DcNumber(0, 63, 0, 0);
            txtDcViInPts = new ModernTextBox();
            txtDcViOutPts = new ModernTextBox();
            txtDcViMinChange = new ModernTextBox { Text = "0.005" };
            DcRow(grid, "Sensor hub port", nudDcViHubPort, "Hub port of the voltage input (same hub as the motor).");
            DcRow(grid, "Sensor channel", nudDcViChannel, "Channel of the voltage input.");
            DcRow(grid, "Input points", txtDcViInPts, "Sensor readings, comma separated (e.g. 0.164,0.292,0.411).", full: true);
            DcRow(grid, "Output points", txtDcViOutPts, "Position values matching each input point (e.g. 0,5,10).", full: true);
            DcRow(grid, "Min change", txtDcViMinChange, "Ignore sensor changes smaller than this.");
            var feedbackFields = new Control[] { nudDcViHubPort, nudDcViChannel, txtDcViInPts, txtDcViOutPts, txtDcViMinChange };
            chkDcFeedback.CheckedChanged += (s, e) => { foreach (var c in feedbackFields) c.Enabled = chkDcFeedback.Checked; };
            foreach (var c in feedbackFields) c.Enabled = false;

            // Tuning
            _dcTuning.Clear();
            foreach (var group in DcTuningLayout)
            {
                DcSection(grid, group.Section, "Leave a field empty to use the built-in default");
                foreach (var f in group.Fields)
                {
                    var tb = new ModernTextBox();
                    DcRow(grid, f.Label, tb, f.Tip);
                    _dcTuning[f.Prop] = tb;
                    tb.HandleCreated += (s, e) => SendMessage(tb.Handle, EM_SETCUEBANNER, (IntPtr)1, "default");
                }
            }

            // Test
            DcSection(grid, "Test (not saved)", "Run the motor manually using the values above");
            trkDcTestSpeed = new TrackBar { Minimum = -100, Maximum = 100, Value = 30, TickFrequency = 25, SmallChange = 5, LargeChange = 10 };
            DcRow(grid, "Speed 30%", trkDcTestSpeed, "Negative = backward. Moves live while the test is running.");
            btnDcTest = new ModernButton(); TestButtonStyle.Apply(btnDcTest);
            lblDcTestStatus = new Label { Text = "Stopped", ForeColor = Theme.Muted, Font = Theme.Small, UseMnemonic = false };
            grid.AddTestRow(btnDcTest, lblDcTestStatus, "Starts/stops the motor at the selected speed. It also stops when you switch motor or page.");

            trkDcTestSpeed.ValueChanged += (s, e) => { grid.LabelOf(trkDcTestSpeed).Text = "Speed " + trkDcTestSpeed.Value + "%"; ApplyDcTestVelocity(); };
            chkDcReversed.CheckedChanged += (s, e) => ApplyDcTestVelocity();
            btnDcTest.Click += async (s, e) => { if (_dcTestMotor == null) await StartDcTest(); else StopDcTest(); };
            grid.VisibleChanged += (s, e) => { if (!grid.Visible) StopDcTest(); };
            FormClosing += (s, e) => StopDcTest();

            pnlDcGrid = grid;
            host.Controls.Add(grid);
            grid.Visible = false;
            pnlAdvancedProperties_DCMotors = host;
            return host;
        }

        private static NumericUpDown DcNumber(decimal min, decimal max, int decimals, decimal value)
        {
            return new ModernNumeric { Minimum = min, Maximum = max, DecimalPlaces = decimals, Value = value };
        }

        // The editors share one grid (see FormGrid): sections group the fields, the subtitle becomes a tooltip
        private void DcSection(FormGrid grid, string title, string subtitle)
        {
            var h = grid.Section(title);
            if (!string.IsNullOrEmpty(subtitle)) _tips.SetToolTip(h, subtitle);
        }

        /// <summary>
        /// Adds one field. Check boxes carry their own caption; ProSim refs, dropdowns and sliders take a whole row;
        /// everything else is packed two to a row. Pass <paramref name="full"/> to override.
        /// </summary>
        private void DcRow(FormGrid grid, string label, Control input, string tip, bool? full = null)
        {
            if (input is CheckBox chk) { grid.AddCheck(chk, tip, full ?? false); return; }
            bool wide = full ?? (input is ProsimRefBox || input is TrackBar || (input is ComboBox && !(input is HubPortComboBox)));
            grid.Add(label ?? "", input, tip, wide);
        }

        // ── Manual test ───────────────────────────────────────────────────────────
        private TrackBar trkDcTestSpeed;
        private Label lblDcTestStatus;
        private ModernButton btnDcTest;
        private Phidget22.DCMotor _dcTestMotor;
        private bool _dcTestStarting;

        private async System.Threading.Tasks.Task StartDcTest()
        {
            if (_dcTestStarting || _dcTestMotor != null) return;
            var hub = _hubs.GetAll().FirstOrDefault(h => HubText(h) == cboDeviceHub.Text);
            if (hub == null)
            {
                MessageBox.Show("Select a Phidgets hub first.", "Test", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _dcTestStarting = true;
            btnDcTest.Enabled = false;
            SetDcTestStatus("Connecting…", Theme.Warning);
            int port = DcHubPort;
            double accel = (double)nudDcAccel.Value, limit = (double)nudDcCurrentLimit.Value;
            var motor = new Phidget22.DCMotor();
            try
            {
                // Release the running instance (if any) so the channel is free for the test
                var live = _devices?.DCMotors.FirstOrDefault(m => m != null && m.Serial == hub.Serial && m.HubPort == port);
                await System.Threading.Tasks.Task.Run(() =>
                {
                    if (live != null) { live.Disconnect(); _dcTestReleased = live; }
                    motor.DeviceSerialNumber = hub.Serial;
                    motor.HubPort = port;
                    motor.Channel = 0;
                    if (port >= 0) motor.IsRemote = true;
                    motor.Open(5000);
                    motor.Acceleration = Math.Max(motor.MinAcceleration, Math.Min(motor.MaxAcceleration, accel));
                    motor.CurrentLimit = Math.Max(motor.MinCurrentLimit, Math.Min(motor.MaxCurrentLimit, limit));
                });
                _dcTestMotor = motor;
                TestButtonStyle.SetRunning(btnDcTest, true);
                ApplyDcTestVelocity();
            }
            catch (Exception ex)
            {
                try { motor.Close(); } catch { }
                ReconnectDcLive();
                SetDcTestStatus("Could not open motor: " + ex.Message, Theme.Danger);
            }
            finally
            {
                _dcTestStarting = false;
                btnDcTest.Enabled = true;
            }
        }

        private void ApplyDcTestVelocity()
        {
            if (_dcTestMotor == null) return;
            try
            {
                double v = trkDcTestSpeed.Value / 100.0;
                if (chkDcReversed.Checked) v = -v;
                _dcTestMotor.TargetVelocity = v;
                SetDcTestStatus($"Running at {trkDcTestSpeed.Value}%" + (chkDcReversed.Checked ? " (reversed)" : ""), Theme.Success);
            }
            catch (Exception ex) { SetDcTestStatus("Error: " + ex.Message, Theme.Danger); }
        }

        private void StopDcTest()
        {
            var motor = _dcTestMotor;
            _dcTestMotor = null;
            if (motor != null)
            {
                try { motor.TargetVelocity = 0; } catch { }
                try { motor.Close(); } catch { }
            }
            ReconnectDcLive();
            if (btnDcTest != null && !btnDcTest.IsDisposed)
            {
                TestButtonStyle.SetRunning(btnDcTest, false);
                if (motor != null) SetDcTestStatus("Stopped", Theme.Muted);
            }
        }

        private PhidgetsDCMotor _dcTestReleased;

        // Hand the channel back to the running motor once the test is done
        private void ReconnectDcLive()
        {
            var live = _dcTestReleased;
            _dcTestReleased = null;
            live?.Reconnect();
        }

        private void SetDcTestStatus(string text, Color color)
        {
            if (lblDcTestStatus == null || lblDcTestStatus.IsDisposed) return;
            lblDcTestStatus.Text = text;
            lblDcTestStatus.ForeColor = color;
        }

        // ── List / editor wiring ──────────────────────────────────────────────────
        private void LoadDcMotorList(Config cfg, string search)
        {
            var list = cfg.PhidgetsDCMotorInstances ?? new List<PhidgetsDCMotorInst>();
            for (int i = 0; i < list.Count; i++)
            {
                var m = list[i];
                if (search != "" && !((m.RefTargetPos ?? "").ToLower().Contains(search) || m.Serial.ToString().Contains(search)))
                    continue;
                lstDevices.Items.Add(new DeviceListItem
                {
                    Label = BuildDeviceListLabel(m.Serial, m.HubPort, null, m.RefTargetPos),
                    Tag = new DcMotorRef { Index = i, Inst = m },
                    StatusKey = StatusEntry.KeyOf(m),
                });
            }
        }

        private void ResetDcMotorEditor()
        {
            if (pnlAdvancedProperties_DCMotors == null) return;
            StopDcTest();
            txtDcRefTarget.Text = txtDcRefFwd.Text = txtDcRefBwd.Text = "";
            nudDcAccel.Value = 50;
            nudDcCurrentLimit.Value = 4;
            chkDcReversed.Checked = false;
            chkDcFeedback.Checked = false;
            nudDcViHubPort.Value = 0;
            nudDcViChannel.Value = 0;
            txtDcViInPts.Text = "";
            txtDcViOutPts.Text = "";
            txtDcViMinChange.Text = "0.005";
            foreach (var tb in _dcTuning.Values) tb.Text = "";
            pnlDcGrid.Visible = false;
            pnlAdvancedProperties_DCMotors.Visible = false;
        }

        private void LoadDcMotorEditor(PhidgetsDCMotorInst m, List<PhidgetsHubInst> hubs)
        {
            PopulateHubDropdown(cboDeviceHub, hubs);
            SetHubAndPortChannel(m.Serial, m.HubPort, 0, hubs);
            txtDcRefTarget.Text = m.RefTargetPos ?? "";
            txtDcRefFwd.Text = m.prosimDataRefFwd ?? "";
            txtDcRefBwd.Text = m.prosimDataRefBwd ?? "";
            nudDcAccel.Value = (decimal)Math.Min(100, Math.Max(1, m.Acceleration > 0 ? m.Acceleration : 50));
            nudDcCurrentLimit.Value = (decimal)Math.Min(20, Math.Max(0.1, m.CurrentLimit > 0 ? m.CurrentLimit : 4));
            chkDcReversed.Checked = m.Reversed;

            var vi = m.VoltageInput;
            chkDcFeedback.Checked = vi != null;
            if (vi != null)
            {
                nudDcViHubPort.Value = ClampToRange(vi.HubPort, nudDcViHubPort.Minimum, nudDcViHubPort.Maximum);
                nudDcViChannel.Value = ClampToRange(vi.Channel, nudDcViChannel.Minimum, nudDcViChannel.Maximum);
                txtDcViInPts.Text = string.Join(", ", (vi.InputPoints ?? new List<double>()).Select(d => d.ToString(CultureInfo.InvariantCulture)));
                txtDcViOutPts.Text = string.Join(", ", (vi.OutputPoints ?? new List<double>()).Select(d => d.ToString(CultureInfo.InvariantCulture)));
                txtDcViMinChange.Text = vi.MinChangeTriggerValue.ToString(CultureInfo.InvariantCulture);
            }

            var opts = m.Options ?? new MotorTuningOptions();
            foreach (var kv in _dcTuning)
            {
                var val = typeof(MotorTuningOptions).GetProperty(kv.Key)?.GetValue(opts);
                kv.Value.Text = val == null ? "" : Convert.ToString(val, CultureInfo.InvariantCulture);
            }

            lblCardItemTitle.Text = "Edit DC Motor";
            ShowDcMotorPanel();
        }

        private void ShowDcMotorPanel()
        {
            SetGeneralPropertiesVisibility(true); // common hub / hub port form
            ShowEditorPanel(pnlAdvancedProperties_DCMotors);
            pnlDcGrid.Visible = true;
        }

        private void NewDcMotorEditor()
        {
            var hubs = _hubs.GetAll();
            ResetDcMotorEditor();
            PopulateHubDropdown(cboDeviceHub, hubs);
            SetHubAndPortChannel(0, 0, 0, hubs);
            lblCardItemTitle.Text = "New DC Motor";
            ShowDcMotorPanel();
        }

        // ── Save / delete ─────────────────────────────────────────────────────────
        private static bool TryParseDoubleList(string text, out List<double> result)
        {
            result = new List<double>();
            foreach (var part in text.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!double.TryParse(part.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return false;
                result.Add(d);
            }
            return true;
        }

        private bool TryBuildDcMotorFromEditor(PhidgetsDCMotorInst existing, out PhidgetsDCMotorInst inst)
        {
            inst = null;
            var hubs = _hubs.GetAll();
            var hub = hubs.FirstOrDefault(h => HubText(h) == cboDeviceHub.Text);
            if (hub == null)
            {
                MessageBox.Show("Select a Phidgets hub for this motor.", "DC Motor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            // Tuning options (blank = default)
            var opts = new MotorTuningOptions();
            foreach (var kv in _dcTuning)
            {
                string txt = kv.Value.Text.Trim();
                if (txt == "") continue;
                var prop = typeof(MotorTuningOptions).GetProperty(kv.Key);
                bool isInt = prop.PropertyType == typeof(int?);
                if (isInt && int.TryParse(txt, NumberStyles.Integer, CultureInfo.InvariantCulture, out int iv))
                    prop.SetValue(opts, iv);
                else if (!isInt && double.TryParse(txt, NumberStyles.Float, CultureInfo.InvariantCulture, out double dv))
                    prop.SetValue(opts, dv);
                else
                {
                    MessageBox.Show($"'{txt}' is not a valid number for \"{kv.Key}\".", "DC Motor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    kv.Value.Focus();
                    return false;
                }
            }

            PhidgetsVoltageInputInst vi = null;
            if (chkDcFeedback.Checked)
            {
                if (!TryParseDoubleList(txtDcViInPts.Text, out var inPts) || !TryParseDoubleList(txtDcViOutPts.Text, out var outPts)
                    || inPts.Count < 2 || inPts.Count != outPts.Count)
                {
                    MessageBox.Show("Input points and output points must be comma-separated numbers, at least 2, with the same count.",
                        "DC Motor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
                if (!double.TryParse(txtDcViMinChange.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double minChange))
                {
                    MessageBox.Show("Min change must be a number.", "DC Motor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return false;
                }
                vi = existing?.VoltageInput ?? new PhidgetsVoltageInputInst();
                vi.Serial = hub.Serial;
                vi.HubPort = (int)nudDcViHubPort.Value;
                vi.Channel = (int)nudDcViChannel.Value;
                vi.InputPoints = inPts;
                vi.OutputPoints = outPts;
                vi.MinChangeTriggerValue = minChange;
            }

            inst = new PhidgetsDCMotorInst
            {
                Serial = hub.Serial,
                HubPort = DcHubPort,
                Channel = existing?.Channel ?? 0,
                ProsimDataRef = existing?.ProsimDataRef,
                RefTargetPos = txtDcRefTarget.Text.Trim(),
                prosimDataRefFwd = txtDcRefFwd.Text.Trim(),
                prosimDataRefBwd = txtDcRefBwd.Text.Trim(),
                Acceleration = (double)nudDcAccel.Value,
                CurrentLimit = (double)nudDcCurrentLimit.Value,
                Reversed = chkDcReversed.Checked,
                VoltageInput = vi,
                Options = opts,
            };
            return true;
        }

        private void SaveDcMotor()
        {
            var selected = (lstDevices.SelectedItem as DeviceListItem)?.Tag as DcMotorRef;
            if (!TryBuildDcMotorFromEditor(selected?.Inst, out var inst)) return;

            try
            {
                var cfg = _config.Load() ?? new Config();
                cfg.PhidgetsDCMotorInstances = cfg.PhidgetsDCMotorInstances ?? new List<PhidgetsDCMotorInst>();
                int index;
                if (selected != null && selected.Index >= 0 && selected.Index < cfg.PhidgetsDCMotorInstances.Count)
                {
                    index = selected.Index;
                    cfg.PhidgetsDCMotorInstances[index] = inst;
                }
                else
                {
                    cfg.PhidgetsDCMotorInstances.Add(inst);
                    index = cfg.PhidgetsDCMotorInstances.Count - 1;
                }
                WriteConfig(cfg);
                DisplayInfoLog("DC motor saved.");
                ShowEditorStatus("✓ Saved");

                // Reload the list and re-select the saved motor so further edits update it instead of adding a duplicate
                LoadDeviceListForCategory(DcMotorCategory);
                for (int i = 0; i < lstDevices.Items.Count; i++)
                {
                    if (((lstDevices.Items[i] as DeviceListItem)?.Tag as DcMotorRef)?.Index == index)
                    {
                        lstDevices.SelectedIndex = i;
                        break;
                    }
                }
            }
            catch (Exception ex) { DisplayErrorLog("Save error: " + ex.Message); }
        }

        private void DeleteDcMotor(DcMotorRef r)
        {
            var cfg = _config.Load();
            var list = cfg?.PhidgetsDCMotorInstances;
            if (list == null || r.Index < 0 || r.Index >= list.Count) return;
            list.RemoveAt(r.Index);
            WriteConfig(cfg);
        }
    }
}
