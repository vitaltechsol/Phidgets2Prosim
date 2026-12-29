using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    // "BL DC Motors" category of the I/O Mappings page (PhidgetsBLDCMotorInstances)
    public partial class Form1
    {
        private const string BldcMotorCategory = "BL DC Motors";

        private Panel pnlAdvancedProperties_BLDCMotors;
        private ProsimRefBox txtBldcRefTurnOn, txtBldcRefTurnOn2, txtBldcRefCurrentPos, txtBldcRefTargetPos;
        private SettingSlider sldBldcAccel, sldBldcOffset;
        private CheckBox chkBldcReversed;
        private Label lblBldcLimits;
        private MotorTuningSliders _bldcTuning;

        // Slider span (what makes sense for a throttle-style axis, positions 0–254) and what the number box accepts.
        // Speeds are duty cycles: their hard limits come from the controller (see ApplyBldcLimits).
        private static readonly MotorTuningSliders.Range[] BldcTuningRanges =
        {
            new MotorTuningSliders.Range("MaxVelocity",         0.05,  1.0,  0.01,   0,     1),
            new MotorTuningSliders.Range("MinVelocity",         0,     0.3,  0.005,  0,     1),
            new MotorTuningSliders.Range("VelocityBand",        5,     254,  1,      1,     10000),
            new MotorTuningSliders.Range("CurveGamma",          0.2,   2.0,  0.05,   0.05,  5),
            new MotorTuningSliders.Range("MaxVelStepPerTick",   0.001, 0.1,  0.001,  0.001, 1),
            new MotorTuningSliders.Range("Kp",                  0,     0.05, 0.0005, 0,     1),
            new MotorTuningSliders.Range("Ki",                  0,     0.5,  0.005,  0,     10),
            new MotorTuningSliders.Range("Kd",                  0,     0.01, 0.0001, 0,     1),
            new MotorTuningSliders.Range("IOnBand",             0,     50,   0.5,    0,     1000),
            new MotorTuningSliders.Range("IntegralLimit",       0,     1,    0.01,   0,     1),
            new MotorTuningSliders.Range("DeadbandEnter",       0,     20,   0.1,    0,     1000),
            new MotorTuningSliders.Range("DeadbandExit",        0,     30,   0.1,    0,     1000),
            new MotorTuningSliders.Range("PositionFilterAlpha", 0.05,  1,    0.01,   0.01,  1),
            new MotorTuningSliders.Range("TickMs",              10,    100,  1,      5,     1000),
        };

        // Until a controller reports its own: the BLDC1000's limits
        private static readonly MotorLimits TypicalBldcLimits = new MotorLimits
        {
            MinAcceleration = 0.1, MaxAcceleration = 100, MinVelocity = 0, MaxVelocity = 1,
        };

        // ── UI construction ───────────────────────────────────────────────────────
        private Panel BuildBldcMotorEditor()
        {
            var host = NewEditorPanel();
            var grid = new FormGrid(_tips);

            // Hub and hub port come from the common form above (cboDeviceHub / nudDeviceHubPort)

            DcSection(grid, "Simulator", "What drives the motor");
            txtBldcRefTurnOn = new ProsimRefBox { Prefixes = new[] { ProsimRefCatalog.Gates } };
            DcRow(grid, "Turn-on", txtBldcRefTurnOn, "Reference that activates the motor (RefTurnOn), e.g. system.gates.B_THROTTLE_SERVO_POWER_RIGHT.");
            txtBldcRefTurnOn2 = new ProsimRefBox { Prefixes = new[] { ProsimRefCatalog.Gates } };
            DcRow(grid, "Turn-on 2 (optional)", txtBldcRefTurnOn2, "Second ref that can also activate the motor (RefTurnOn2). The motor moves when either ref is true.");
            txtBldcRefCurrentPos = new ProsimRefBox { Prefixes = new[] { ProsimRefCatalog.Analog } };
            DcRow(grid, "Current position", txtBldcRefCurrentPos, "Reference holding the current position (RefCurrentPos), e.g. system.analog.A_THROTTLE_RIGHT.");
            txtBldcRefTargetPos = new ProsimRefBox { Prefixes = new[] { ProsimRefCatalog.Gauges } };
            DcRow(grid, "Target position", txtBldcRefTargetPos, "Reference the motor follows (RefTargetPos), e.g. system.gauge.G_THROTTLE_RIGHT.");

            DcSection(grid, "Motor", "Direction, offset and acceleration");
            sldBldcOffset = new SettingSlider(-50, 50, 1, 0, hardMin: -1000, hardMax: 1000);
            SliderRow(grid, "Offset", sldBldcOffset, "Position offset. If one motor is not in sync with another, a small offset can even them out.");
            sldBldcAccel = new SettingSlider(TypicalBldcLimits.MinAcceleration, TypicalBldcLimits.MaxAcceleration, 0.01,
                PhidgetsBLDCMotor.DefaultAcceleration, TypicalBldcLimits.MinAcceleration, TypicalBldcLimits.MaxAcceleration, logarithmic: true);
            SliderRow(grid, "Acceleration", sldBldcAccel, "How fast the controller ramps the speed (duty cycle per second). " +
                "The slider is logarithmic and spans what the controller accepts.");
            chkBldcReversed = new CheckBox { Text = "Reverse motor direction" };
            DcRow(grid, null, chkBldcReversed, "Invert the motor direction (Reversed).");
            lblBldcLimits = grid.AddHint("");

            // Tuning (optional): same keys as the manual's PID section
            _bldcTuning = new MotorTuningSliders(BldcTuningRanges, PhidgetsBLDCMotor.Defaults);
            AddTuningSliders(grid, _bldcTuning);
            ApplyBldcLimits(null);

            // Test
            DcSection(grid, "Test (not saved)", "Run the motor with the values above; changes apply while it runs");
            sldBldcTestTarget = new SettingSlider(0, 254, 1, 127, showReset: false);
            SliderRow(grid, "Target", sldBldcTestTarget, "Stands in for the target ref (0–254): the motor follows it, using the current position from ProSim.");
            var btnBldcTest = new ModernButton();
            var lblBldcTestStatus = new Label { Text = "Stopped", ForeColor = Theme.Muted, Font = Theme.Small, UseMnemonic = false };
            grid.AddTestRow(btnBldcTest, lblBldcTestStatus,
                "Starts/stops the motor following the slider. Needs ProSim connected (the current position is its feedback). " +
                "Acceleration, offset, direction and tuning apply live. It also stops when you switch motor or page.");
            _bldcTest = new LiveTest(btnBldcTest, lblBldcTestStatus);
            _bldcTest.Refresh += ShowBldcTestState;
            _bldcTest.StopWhenHidden(grid, this);

            sldBldcTestTarget.ValueChanged += (s, e) =>
            {
                if (_bldcTestMotor == null) return;
                _bldcTestMoved = true;
                _bldcTestMotor.SetTestTarget(sldBldcTestTarget.Value);
            };
            btnBldcTest.Click += async (s, e) => { if (_bldcTest.Running) StopBldcTest(); else await StartBldcTest(); };
            _sim.Disconnected += () => { if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(StopBldcTest)); };
            // Live tweaking: every setting above goes to the running test straight away
            sldBldcAccel.ValueChanged += (s, e) => _bldcTestMotor?.SetAcceleration(sldBldcAccel.Value);
            sldBldcOffset.ValueChanged += (s, e) => { if (_bldcTestMotor != null) _bldcTestMotor.Offset = (int)sldBldcOffset.Value; };
            chkBldcReversed.CheckedChanged += (s, e) => { if (_bldcTestMotor != null) _bldcTestMotor.Reversed = chkBldcReversed.Checked; };
            _bldcTuning.Changed += (s, e) => _bldcTestMotor?.ApplyTuning(_bldcTuning.Read());

            host.Controls.Add(grid);
            pnlAdvancedProperties_BLDCMotors = host;   // (the panel itself is shown / hidden by ShowEditorPanel)
            return host;
        }

        // ── Hardware limits ───────────────────────────────────────────────────────
        // Phidget22 reports them once the controller is attached: from the running motor on that port, or the test.

        private void ShowBldcLimitsFor(int serial, int port, MotorLimits read = null)
        {
            if (read == null)
                read = _devices?.BLDCMotors.FirstOrDefault(m => m != null && m.Serial == serial && m.HubPort == port)?.ReadLimits();
            ApplyBldcLimits(MotorLimits.Remember(serial, port, read));
        }

        /// <summary>Fits the acceleration and speed sliders to the controller (<paramref name="hw"/>; null = not known yet).</summary>
        private void ApplyBldcLimits(MotorLimits hw)
        {
            var l = hw ?? TypicalBldcLimits;
            ApplyAccelerationLimits(sldBldcAccel, l);
            _bldcTuning.SetVelocityLimits(l.MinVelocity, l.MaxVelocity);
            lblBldcLimits.Text = LimitsText(sldBldcAccel, l, hw != null, "BLDC1000");
        }

        // ── Manual test ───────────────────────────────────────────────────────────
        // Runs its own motor with the values on screen (the running one on that port lends its channel meanwhile). The
        // slider stands in for the target ref; the position comes from ProSim, as in the sim.
        private SettingSlider sldBldcTestTarget;
        private LiveTest _bldcTest;
        private PhidgetsBLDCMotor _bldcTestMotor;   // set while the test runs
        private bool _bldcTestMoved;

        private void StopBldcTest() => _bldcTest?.Stop();

        private async System.Threading.Tasks.Task StartBldcTest()
        {
            var hub = SelectedHub();
            string refCurrent = txtBldcRefCurrentPos.Key.Trim();
            string problem =
                hub == null ? "Select a Phidgets hub first." :
                refCurrent == "" ? "Set the Current position ref first: it is how the motor knows where it is." :
                !_sim.IsConnected ? $"Connect to {_sim.Name} first: the motor needs its current position to follow the slider." : null;
            if (problem != null)
            {
                MessageBox.Show(problem, "Test", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            int port = (int)nudDeviceHubPort.Value;
            string hubText = HubText(hub);
            _bldcTest.StillValid = () => cboDeviceHub.Text == hubText && (int)nudDeviceHubPort.Value == port;   // else: another motor
            await _bldcTest.StartAsync(async undo =>
            {
                // Free the channel: the running motor on this port (if any) lends it until the test stops
                var live = _devices?.BLDCMotors.FirstOrDefault(m => m != null && m.Serial == hub.Serial && m.HubPort == port);
                if (live != null)
                {
                    await System.Threading.Tasks.Task.Run(() => live.Release());
                    undo(live.Reacquire);
                }

                var motor = new PhidgetsBLDCMotor(hub.Serial, port, _sim.Connection, chkBldcReversed.Checked, (int)sldBldcOffset.Value,
                    null, refCurrent, null, sldBldcAccel.Value, _bldcTuning.Read());
                motor.ErrorLog += DisplayErrorLog;
                undo(() => { _bldcTestMotor = null; motor.Dispose(); });   // stops the motor, closes the channel, unhooks it from its refs
                if (motor.StartupError != null) throw new Exception(motor.StartupError);

                motor.BeginTest();
                await motor.OpenAsync();
                if (!motor.Attached) throw new Exception(motor.StartupError ?? "the motor did not answer");

                _bldcTestMotor = motor;
                _bldcTestMoved = false;
                ShowBldcLimitsFor(hub.Serial, port, motor.ReadLimits());   // now the controller can say what it accepts
            });
        }

        // Several times a second while the test runs: where the motor is and what it is doing
        private void ShowBldcTestState()
        {
            var m = _bldcTestMotor;
            if (m == null) return;
            if (!m.Attached) { _bldcTest.SetStatus("Motor not attached (check its power supply)", Theme.Danger); return; }

            double? pos = m.Position;
            if (pos == null) { _bldcTest.SetStatus("Waiting for the current position from " + _sim.Name + "…", Theme.Warning); return; }

            if (!_bldcTestMoved)
            {
                // Start the slider where the motor is, so the first move is a small one
                sldBldcTestTarget.SetQuietly(Math.Max(0, Math.Min(254, Math.Round(pos.Value + m.Offset))));
                _bldcTest.SetStatus($"Ready: move the slider · position {pos.Value:0.0}", Theme.Success);
                return;
            }
            _bldcTest.SetStatus($"Target {sldBldcTestTarget.Value:0} · position {pos.Value:0.0} · speed {m.Velocity * 100:0}%", Theme.Success);
        }

        // ── List / editor wiring ──────────────────────────────────────────────────
        private void ResetBldcMotorEditor()
        {
            if (pnlAdvancedProperties_BLDCMotors == null) return;
            StopBldcTest();
            txtBldcRefTurnOn.Key = txtBldcRefTurnOn2.Key = txtBldcRefCurrentPos.Key = txtBldcRefTargetPos.Key = "";
            chkBldcReversed.Checked = false;
            ResetBldcSliders();
            pnlAdvancedProperties_BLDCMotors.Visible = false;
        }

        // Every slider back to its default and usual limits (a value loaded earlier may have widened them)
        private void ResetBldcSliders()
        {
            sldBldcOffset.SetLimits(-1000, 1000);
            sldBldcOffset.Value = 0;
            _bldcTuning.Reset();
            ApplyBldcLimits(null);
            sldBldcAccel.Value = sldBldcAccel.Default;
        }

        private void ShowBldcMotorPanel()
        {
            SetGeneralPropertiesVisibility(true); // common hub / hub port form
            ShowEditorPanel(pnlAdvancedProperties_BLDCMotors);
        }

        private void NewBldcMotorEditor()
        {
            var hubs = Hubs();
            ResetBldcMotorEditor();
            PopulateHubDropdown(cboDeviceHub, hubs);
            SetHubAndPortChannel(0, 0, 0, hubs);
            lblCardItemTitle.Text = "New BL DC Motor";
            ShowBldcMotorPanel();
        }

        private void LoadBldcMotorEditor(PhidgetsBLDCMotorInst m, List<PhidgetsHubInst> hubs)
        {
            StopBldcTest();   // (another motor: its values are loaded below)
            PopulateHubDropdown(cboDeviceHub, hubs);
            SetHubAndPortChannel(m.Serial, m.HubPort, 0, hubs);
            txtBldcRefTurnOn.Key = m.RefTurnOn ?? "";
            txtBldcRefTurnOn2.Key = m.RefTurnOn2 ?? "";
            txtBldcRefCurrentPos.Key = m.RefCurrentPos ?? "";
            txtBldcRefTargetPos.Key = m.RefTargetPos ?? "";
            chkBldcReversed.Checked = m.Reversed;

            ResetBldcSliders();
            _bldcTuning.Load(m.Options);
            ShowBldcLimitsFor(m.Serial, m.HubPort);   // the controller's own limits when it is running (or was seen)
            MotorTuningSliders.LoadValue(sldBldcOffset, m.Offset);
            MotorTuningSliders.LoadValue(sldBldcAccel, m.Acceleration > 0 ? m.Acceleration : PhidgetsBLDCMotor.DefaultAcceleration);

            lblCardItemTitle.Text = "Edit BL DC Motor";
            ShowBldcMotorPanel();
        }

        // ── Save ──────────────────────────────────────────────────────────────────
        private void SaveBldcMotor()
        {
            var hub = SelectedHub();
            if (hub == null)
            {
                MessageBox.Show("Select a Phidgets hub for this motor.", "BL DC Motor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            if (string.IsNullOrWhiteSpace(txtBldcRefTurnOn.Key) || string.IsNullOrWhiteSpace(txtBldcRefCurrentPos.Key) || string.IsNullOrWhiteSpace(txtBldcRefTargetPos.Key))
            {
                MessageBox.Show("Turn-on ref, Current position ref and Target position ref are required.", "BL DC Motor", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var selected = lstDevices.SelectedItem as DeviceListItem;
            var existing = selected?.Tag as PhidgetsBLDCMotorInst;

            // Start from the existing options so values the form does not expose are kept; ones left at the default are
            // not written
            var opts = _bldcTuning.Read(existing?.Options ?? new MotorTuningOptions());

            try
            {
                var cfg = _config.Load() ?? new Config();
                cfg.PhidgetsBLDCMotorInstances = cfg.PhidgetsBLDCMotorInstances ?? new List<PhidgetsBLDCMotorInst>();
                var list = cfg.PhidgetsBLDCMotorInstances;

                int index = selected != null && selected.Index >= 0 && selected.Index < list.Count ? selected.Index : -1;
                var inst = index >= 0 ? list[index] : new PhidgetsBLDCMotorInst();

                inst.Serial = hub.Serial;
                inst.HubPort = (int)nudDeviceHubPort.Value;
                inst.Reversed = chkBldcReversed.Checked;
                inst.Offset = (int)sldBldcOffset.Value;
                inst.RefTurnOn = txtBldcRefTurnOn.Key.Trim();
                inst.RefTurnOn2 = txtBldcRefTurnOn2.Key.NullIfEmpty()?.Trim();
                inst.RefCurrentPos = txtBldcRefCurrentPos.Key.Trim();
                inst.RefTargetPos = txtBldcRefTargetPos.Key.Trim();
                inst.Acceleration = sldBldcAccel.Value;
                inst.Options = opts;

                if (index < 0) { list.Add(inst); index = list.Count - 1; }

                WriteConfig(cfg);
                SaveRefs(MotorRange, txtBldcRefTurnOn, txtBldcRefTurnOn2, txtBldcRefCurrentPos, txtBldcRefTargetPos);
                DisplayInfoLog("BL DC motor saved. Restart the app to apply it.");
                ShowEditorStatus("✓ Saved (restart to apply)");

                // Reload the list and re-select the saved motor so further edits update it instead of adding a duplicate
                LoadDeviceListForCategory(BldcMotorCategory);
                for (int i = 0; i < lstDevices.Items.Count; i++)
                {
                    if ((lstDevices.Items[i] as DeviceListItem)?.Index == index)
                    {
                        lstDevices.SelectedIndex = i;
                        break;
                    }
                }
            }
            catch (Exception ex) { DisplayErrorLog("Save error: " + ex.Message); }
        }
    }
}
