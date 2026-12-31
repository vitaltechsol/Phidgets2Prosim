using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    // "Servos" category of the I/O Mappings page (PhidgetsServoInstances): RC servos that follow a ProSim gauge.
    // Hub, port and channel come from the common form above.
    public partial class Form1
    {
        private const string ServoCategory = DeviceCategories.Servos;

        private Panel pnlAdvancedProperties_Servos;
        private ProsimRefBox txtServoRefTarget;
        private GaugeScaleEditor servoScale;
        private ModernButton btnServoSetPoint;
        private Label lblServoLive;
        private readonly Timer _servoLiveTimer = new Timer { Interval = 100 };
        private NumericUpDown nudServoMinPos, nudServoMaxPos, nudServoMinPulse, nudServoMaxPulse, nudServoRelease;
        private ComboBox cboServoVoltage;
        private CheckBox chkServoReversed, chkServoRamping;
        private SettingSlider sldServoVelocity, sldServoAccel, sldServoTorque, sldServoTest;
        private Label lblServoLimits;
        private bool _servoLoading;

        // null = leave the controller as it is
        private static readonly (string Text, double? Volts)[] ServoVoltages =
            { ("Not set", null), ("5.0 V", 5.0), ("6.0 V", 6.0), ("7.4 V", 7.4) };

        private Panel BuildServoEditor()
        {
            var host = NewEditorPanel();
            var grid = new FormGrid(_tips);
            var def = new PhidgetsServoInst();

            DcSection(grid, "ProSim", "The gauge the servo follows");
            txtServoRefTarget = new ProsimRefBox { Prefixes = new[] { ProsimRefCatalog.Gauges }, OmitPrefix = true };
            DcRow(grid, "Target position", txtServoRefTarget, "ProSim gauge the servo follows (config key: RefTargetPos), e.g. G_PED_ELEV_TRIM.");
            txtServoRefTarget.TextChanged += (s, e) => { if (!_servoLoading) ServoGaugeChanged(); };

            DcSection(grid, "Servo", "Range and wiring of the servo");
            nudServoMinPos = DcNumber(-100000, 100000, 2, (decimal)def.MinPosition);
            DcRow(grid, "Min position", nudServoMinPos, "Position at the min pulse width. The units are yours: degrees, or the scale of the gauge.");
            nudServoMaxPos = DcNumber(-100000, 100000, 2, (decimal)def.MaxPosition);
            DcRow(grid, "Max position", nudServoMaxPos, "Position at the max pulse width.");
            nudServoMinPulse = DcNumber(1, 10000, 1, (decimal)def.MinPulseWidth);
            DcRow(grid, "Min pulse (µs)", nudServoMinPulse, "Pulse width at one end of the travel, from the servo's data sheet. 1000 suits most servos; go lower in small steps for more travel, and stop before the servo hits its end stop.");
            nudServoMaxPulse = DcNumber(1, 10000, 1, (decimal)def.MaxPulseWidth);
            DcRow(grid, "Max pulse (µs)", nudServoMaxPulse, "Pulse width at the other end of the travel, from the servo's data sheet. 2000 suits most servos.");
            nudServoMinPulse.Increment = nudServoMaxPulse.Increment = 10;
            cboServoVoltage = new ModernComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            cboServoVoltage.Items.AddRange(ServoVoltages.Select(v => (object)v.Text).ToArray());
            cboServoVoltage.SelectedIndex = 0;
            DcRow(grid, "Servo voltage", cboServoVoltage, "Supply voltage of the servos, on controllers that can set it. It is shared by every servo on the controller: use the same on all of them, and no more than the servos are rated for.", full: false);
            chkServoReversed = new CheckBox { Text = "Reverse direction" };
            DcRow(grid, null, chkServoReversed, "Turn the other way within the same range.");

            DcSection(grid, "Gauge scale", "Which servo position goes with which gauge value");
            servoScale = grid.AddFull(new GaugeScaleEditor("Servo", "No points: the gauge value is the position. Click to add one.", valueIsPosition: true), 4);
            _tips.SetToolTip(servoScale, "Gauge value across, servo position up. Drag a point, click the line to add one, right-click to remove it.");
            servoScale.PositionPicked += p => { if (_servoTestServo != null) sldServoTest.Value = p; };
            sldServoTest = new SettingSlider(def.MinPosition, def.MaxPosition, 1, (def.MinPosition + def.MaxPosition) / 2, showReset: false);
            SliderRow(grid, "Servo position", sldServoTest, "Moves the servo while the test runs, between Min and Max position. Not saved by itself: Set point puts it in the graph.");
            var button = new ModernButton();
            var status = new Label { Text = "Stopped", ForeColor = Theme.Muted, Font = Theme.Small, UseMnemonic = false };
            grid.AddTestRow(button, status, "Starts/stops the servo following the slider and the point you pick in the graph. The servo and motion settings apply live. It also stops when you switch servo or page.");
            _servoTest = new LiveTest(button, status);
            _servoTest.Refresh += ShowServoTestState;
            _servoTest.StopWhenHidden(this, grid, pnlPageDevices);
            button.Click += async (s, e) => { if (_servoTest.Running) _servoTest.Stop(); else await StartServoTest(); };
            sldServoTest.ValueChanged += (s, e) => { if (!_servoLoading) MoveTestServo(); };
            btnServoSetPoint = new ModernButton { Text = "Set point", Kind = ButtonKind.Primary, Size = TestButtonStyle.ButtonSize, Enabled = false };
            lblServoLive = new Label { ForeColor = Theme.Muted, Font = Theme.Small, UseMnemonic = false };
            grid.AddTestRow(btnServoSetPoint, lblServoLive, "The needle is right: the servo position now belongs to the gauge value ProSim shows now.");
            btnServoSetPoint.Click += (s, e) => { var gauge = ServoGaugeNow(); if (gauge != null) servoScale.SetPoint(gauge.Value, sldServoTest.Value); };
            grid.AddHint("With ProSim connected: press Test, move the gauge in the simulator to a mark, move the servo until the needle is on the same mark, and press Set point. Repeat for each mark, then Save.");
            _servoLiveTimer.Tick += (s, e) => { if (host.Visible && pnlPageDevices.Visible) ShowServoGauge(ServoGaugeNow()); };
            _servoLiveTimer.Start();
            host.Disposed += (s, e) => _servoLiveTimer.Dispose();

            DcSection(grid, "Motion", "How the controller moves the servo");
            chkServoRamping = new CheckBox { Text = "Limit speed and acceleration (smooth motion)" };
            DcRow(grid, null, chkServoRamping, "Off: the servo goes to each new position as fast as it can.", full: true);
            sldServoVelocity = new SettingSlider(1, 2000, 0.1, def.VelocityLimit, 0, 10000000, logarithmic: true);
            SliderRow(grid, "Max speed", sldServoVelocity, "Top speed in position units per second, kept within what the controller accepts.");
            sldServoAccel = new SettingSlider(10, 20000, 0.1, def.Acceleration, 0, 100000000, logarithmic: true);
            SliderRow(grid, "Acceleration", sldServoAccel, "How quickly it gets to speed, in position units per second squared, kept within what the controller accepts.");
            sldServoTorque = new SettingSlider(0, 1, 0.01, 1, 0, 1);
            SliderRow(grid, "Torque", sldServoTorque, "Share of the available torque, on controllers that can set it. Left at 1 it is not sent.");
            nudServoRelease = DcNumber(0, 600000, 0, 0);
            nudServoRelease.Increment = 100;
            DcRow(grid, "Release after (ms)", nudServoRelease, "Stop driving the servo this long after it arrived, so it does not buzz or heat up. It no longer holds its position then, and is driven again at the next change. 0 = always hold.");
            lblServoLimits = grid.AddHint("");
            chkServoRamping.CheckedChanged += (s, e) => sldServoVelocity.Enabled = sldServoAccel.Enabled = chkServoRamping.Checked;

            foreach (var n in new[] { nudServoMinPos, nudServoMaxPos, nudServoMinPulse, nudServoMaxPulse, nudServoRelease })
                n.ValueChanged += (s, e) => ServoSettingChanged();
            foreach (var c in new[] { chkServoReversed, chkServoRamping }) c.CheckedChanged += (s, e) => ServoSettingChanged();
            foreach (var c in new[] { sldServoVelocity, sldServoAccel, sldServoTorque }) c.ValueChanged += (s, e) => ServoSettingChanged();
            cboServoVoltage.SelectedIndexChanged += (s, e) => ServoSettingChanged();

            host.Controls.Add(grid);
            pnlAdvancedProperties_Servos = host;   // (shown / hidden by ShowEditorPanel)
            ShowServo(def);
            return host;
        }

        // ── Fields ────────────────────────────────────────────────────────────────

        private void ResetServoEditor()
        {
            if (pnlAdvancedProperties_Servos == null) return;
            _servoTest.Stop();
            ShowServo(new PhidgetsServoInst());
        }

        private void ShowServo(PhidgetsServoInst s)
        {
            _servoLoading = true;
            try
            {
                txtServoRefTarget.Text = ProsimRefCatalog.WithoutPrefix(s.RefTargetPos, ProsimRefCatalog.Gauges);
                SetNud(nudServoMinPos, s.MinPosition);
                SetNud(nudServoMaxPos, s.MaxPosition);
                SetNud(nudServoMinPulse, s.MinPulseWidth);
                SetNud(nudServoMaxPulse, s.MaxPulseWidth);
                SetNud(nudServoRelease, s.ReleaseAfterMs);
                cboServoVoltage.SelectedIndex = s.Voltage == null ? 0
                    : Array.FindIndex(ServoVoltages, v => v.Volts != null && PhidgetsServo.VoltageOf(v.Volts.Value) == PhidgetsServo.VoltageOf(s.Voltage.Value));
                chkServoReversed.Checked = s.Reversed;
                chkServoRamping.Checked = s.SpeedRamping;
                sldServoVelocity.Enabled = sldServoAccel.Enabled = s.SpeedRamping;
                sldServoVelocity.Value = s.VelocityLimit;
                sldServoAccel.Value = s.Acceleration;
                sldServoTorque.Value = s.Torque ?? sldServoTorque.Default;
                lblServoLimits.Text = "Speed and acceleration are in position units, so they follow the range you set above.";
            }
            finally { _servoLoading = false; }
            UpdateServoTestScale();
            servoScale.ShowPoints(s.InputPoints, s.OutputPoints);
            sldServoTest.SetQuietly((s.MinPosition + s.MaxPosition) / 2);
        }

        /// <summary>Puts the form into <paramref name="s"/> (values the form shows rounded are kept). Returns what is wrong, or null.</summary>
        private string ReadServoFields(PhidgetsServoInst s)
        {
            s.RefTargetPos = ProsimRefCatalog.WithoutPrefix(txtServoRefTarget.Text, ProsimRefCatalog.Gauges);   // the prefix is added when it is loaded
            s.InputPoints = servoScale.Count > 0 ? servoScale.GaugeValues.ToList() : null;
            s.OutputPoints = servoScale.Count > 0 ? servoScale.Positions.ToList() : null;
            s.MinPosition = (double)nudServoMinPos.Value;
            s.MaxPosition = (double)nudServoMaxPos.Value;
            s.MinPulseWidth = (double)nudServoMinPulse.Value;
            s.MaxPulseWidth = (double)nudServoMaxPulse.Value;
            s.ReleaseAfterMs = (int)nudServoRelease.Value;
            s.Voltage = ServoVoltages[Math.Max(0, cboServoVoltage.SelectedIndex)].Volts;
            s.Reversed = chkServoReversed.Checked;
            s.SpeedRamping = chkServoRamping.Checked;
            s.VelocityLimit = sldServoVelocity.ValueOr(s.VelocityLimit);
            s.Acceleration = sldServoAccel.ValueOr(s.Acceleration);
            s.Torque = sldServoTorque.ValueIfChanged;

            string problem = PhidgetsServo.ProblemWith(s);
            if (problem == null && s.OutputPoints != null && s.OutputPoints.Any(p => p < s.MinPosition || p > s.MaxPosition))
                problem = "A point of the gauge scale is outside Min / Max position: move it, or widen the range.";
            return problem;
        }

        // For the shared save: everything is checked before the config is touched
        private bool TryReadServo(PhidgetsServoInst into)
        {
            string problem = SelectedHub() == null ? "Select a Phidget for this servo." : ReadServoFields(into);
            if (problem == null && into.RefTargetPos.Length == 0) problem = "Set the Target position: the ProSim gauge the servo follows.";
            if (problem == null) return true;
            MessageBox.Show(problem, "Servo", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        // ── The gauge in ProSim ───────────────────────────────────────────────────

        private string ServoGaugeName => ProsimRefCatalog.WithPrefix(txtServoRefTarget.Text, ProsimRefCatalog.Gauges);

        // Another gauge was picked: what was seen of the old one is not its range; a new scale starts at the marks, when known
        private void ServoGaugeChanged()
        {
            servoScale.ForgetLive();
            if (servoScale.Count == 0 && GaugeMarks.TryGet(ServoGaugeName, out var marks)) servoScale.StartFrom(marks);
        }

        /// <summary>The gauge's value in ProSim now; null when it is not connected, or has no such gauge or no value yet.</summary>
        private double? ServoGaugeNow() => GaugeNow(ServoGaugeName);

        private double? GaugeNow(string name)
        {
            // Only names ProSim lists: a ref stays registered for good, so not one for every letter typed
            if (!_prosim.IsConnected || ProsimRefCatalog.Find(name) == null) return null;
            try
            {
                object value = PhidgetDevice.SharedRef(name, PhidgetsServo.RefIntervalMs, _prosim.Connection).value;
                return value == null ? (double?)null : Convert.ToDouble(value);
            }
            catch { return null; }   // not received yet, or not a number
        }

        private void ShowServoGauge(double? now)
        {
            servoScale.SetLive(now);
            servoScale.SetOutput(_servoTestServo?.Target);
            btnServoSetPoint.Enabled = now != null && _servoTestServo?.Target != null;
            ShowGaugeText(lblServoLive, servoScale, ServoGaugeName, now, "Pick the Target position first.");
        }

        // The line under a gauge scale: the value in ProSim now, or why there is none
        private void ShowGaugeText(Label label, GaugeScaleEditor scale, string gauge, double? now, string noGauge)
        {
            string text = now != null ? $"ProSim gauge now: {now:0.###}  (seen {scale.SeenMin:0.###} to {scale.SeenMax:0.###})"
                : gauge.Length == 0 ? noGauge
                : !_prosim.IsConnected ? "Connect to ProSim to see the gauge value here."
                : "Waiting for this gauge's value from ProSim…";
            LiveTest.SetStatus(label, text, now != null ? Theme.Text : Theme.Muted);
        }

        // ── Manual test ───────────────────────────────────────────────────────────
        // Runs its own servo with the values on screen (the running one on that channel lends it meanwhile)
        private LiveTest _servoTest;
        private PhidgetsServo _servoTestServo;          // set while the test runs
        private List<PhidgetDevice> _servoTestLent;

        // The position slider takes the scale of Min / Max position
        private void UpdateServoTestScale()
        {
            double min = (double)nudServoMinPos.Value, max = (double)nudServoMaxPos.Value;
            if (!(min < max)) return;
            servoScale.SetPositionRange(min, max);
            sldServoTest.SetStep(NiceStep(max - min) / 10);   // fine enough to put a needle on a mark
            sldServoTest.SetRange(min, max);
            sldServoTest.SetLimits(min, max);
            sldServoTest.SetRange(min, max);   // (the limits may have cut it to the old scale)
        }

        private void ServoSettingChanged()
        {
            if (_servoLoading) return;
            UpdateServoTestScale();
            if (_servoTestServo == null) return;
            var s = new PhidgetsServoInst();
            ReadServoFields(s);
            s.InputPoints = s.OutputPoints = null;   // the test goes by position: a scale still being made does not matter
            _servoTestServo.Apply(s);                 // (ignores a range that makes no sense yet)
        }

        private void MoveTestServo() => _servoTestServo?.GoToPosition(sldServoTest.Value);

        // Servos are about to be re-created from the config, the lent one too: do not re-open it first
        private void StopServoTestForReload()
        {
            if (_servoTest.Running) _servoTestLent = null;
            _servoTest.Stop();
        }

        private async System.Threading.Tasks.Task StartServoTest()
        {
            var hub = SelectedHub();
            var settings = new PhidgetsServoInst();
            int channel = 0;
            string problem = hub == null ? "Select a Phidget first."
                : !int.TryParse(cboDeviceChannel.Text, out channel) ? "Select a channel first."
                : null;
            if (problem == null)
            {
                ReadServoFields(settings);
                settings.InputPoints = settings.OutputPoints = null;   // the scale may not be there yet: this is how it is made
                problem = PhidgetsServo.ProblemWith(settings);
            }
            if (problem != null)
            {
                MessageBox.Show(problem, "Test", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            int serial = hub.Serial, port = (int)nudDeviceHubPort.Value;
            settings.Serial = serial; settings.HubPort = port; settings.Channel = channel;
            string hubText = HubText(hub), channelText = cboDeviceChannel.Text;
            _servoTest.StillValid = () => cboDeviceHub.Text == hubText && (int)nudDeviceHubPort.Value == port && cboDeviceChannel.Text == channelText;
            await _servoTest.StartAsync(async undo =>
            {
                await _deviceWork;   // the previous test may still be closing its channel
                _servoTestLent = await System.Threading.Tasks.Task.Run(() => _devices.Lend(_devices.Servos, LinkNames.KeyOf(serial, port, channel)));
                undo(() => { var lent = _servoTestLent; _servoTestLent = null; GiveBack(lent); });

                var servo = new PhidgetsServo(settings, _prosim.Connection, followRef: false);
                servo.ErrorLog += DisplayErrorLog;
                undo(() =>
                {
                    _servoTestServo = null;
                    // Closing can take seconds: in the background, before the lent servo is opened again (or the app exits)
                    if (_closing) QueueDcCleanup(servo.Close);
                    else QueueDeviceWork("closing the servo test", servo.Close);
                });
                await servo.OpenAsync(5000);
                if (!servo.Attached) throw new Exception("no servo controller answered on this port and channel");

                _servoTestServo = servo;
                lblServoLimits.Text = servo.LimitsText() ?? lblServoLimits.Text;
                ServoSettingChanged();   // what was changed while it connected
            }, "Could not open servo");
        }

        // Several times a second while the test runs
        private void ShowServoTestState()
        {
            var servo = _servoTestServo;
            if (servo == null) return;
            if (!servo.Attached) { _servoTest.SetStatus("Servo controller not attached (check its power supply)", Theme.Danger); return; }
            // A servo does not report where it is, so nothing moves until the slider does
            if (servo.Target == null) { _servoTest.SetStatus("Ready: move the slider (the first move is at full speed)", Theme.Success); return; }
            double? at = servo.Position;
            _servoTest.SetStatus($"Target {sldServoTest.Format(servo.Target.Value)}" +
                (at.HasValue ? $" · position {sldServoTest.Format(at.Value)}" : " · released"), Theme.Success);
        }
    }
}
