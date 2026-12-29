using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    // DC motor editor: the position test (only with a position sensor). The motor runs its real chase loop toward a
    // target picked on the scale of the output points (e.g. 0–17), using the sensor, with the values on screen; tuning,
    // acceleration, current limit and direction apply while it runs.
    public partial class Form1
    {
        private SectionHeader _dcPosSection;
        private Control _dcPosLabel;
        private SettingSlider sldDcTestPosition;
        private ModernButton btnDcPosTest;
        private Label lblDcPosTestStatus;
        private LiveTest _dcPosTest;
        private PhidgetsDCMotor _dcPosTestMotor;   // set while the test runs
        private bool _dcPosTestMoved;

        private void BuildDcPositionTest(FormGrid grid)
        {
            _dcPosSection = grid.Section("Position test (not saved)");
            _tips.SetToolTip(_dcPosSection, "Move the motor to a position using the position sensor and the values above");
            sldDcTestPosition = new SettingSlider(0, 1, 0.01, 0.5, showReset: false);
            SliderRow(grid, "Target position", sldDcTestPosition,
                "Where the motor should go, on the scale of the output points. It gets there with the tuning above, using the position sensor.");
            _dcPosLabel = grid.LabelOf(sldDcTestPosition);
            btnDcPosTest = new ModernButton();
            lblDcPosTestStatus = new Label { Text = "Stopped", ForeColor = Theme.Muted, Font = Theme.Small, UseMnemonic = false };
            grid.AddTestRow(btnDcPosTest, lblDcPosTestStatus,
                "Starts/stops the motor following the slider with its position sensor. Tuning, acceleration, current limit and " +
                "direction apply live. It also stops when you switch motor or page, or change the sensor's points.");
            _dcPosTest = new LiveTest(btnDcPosTest, lblDcPosTestStatus);
            _dcPosTest.Refresh += ShowDcPositionTestState;
            _dcPosTest.StopWhenHidden(this, grid, pnlPageDevices);

            sldDcTestPosition.ValueChanged += (s, e) =>
            {
                if (_dcPosTestMotor == null) return;
                _dcPosTestMoved = true;
                _ = _dcPosTestMotor.OnTargetMoving(sldDcTestPosition.Value);
            };
            btnDcPosTest.Click += async (s, e) => { if (_dcPosTest.Running) StopDcPositionTest(); else await StartDcPositionTest(); };

            // Live tweaking
            _dcTuning.Changed += (s, e) => _dcPosTestMotor?.SetTuning(_dcTuning.Read());
            sldDcAccel.ValueChanged += (s, e) => _dcPosTestMotor?.SetAcceleration(sldDcAccel.Value);
            sldDcCurrentLimit.ValueChanged += (s, e) => _dcPosTestMotor?.SetCurrentLimit(sldDcCurrentLimit.Value);
            chkDcReversed.CheckedChanged += (s, e) => { if (_dcPosTestMotor != null) _dcPosTestMotor.Reversed = chkDcReversed.Checked; };

            ShowDcPositionTestRows(false);
        }

        private void StopDcPositionTest() => _dcPosTest?.Stop();

        private void ShowDcPositionTestRows(bool show)
        {
            if (_dcPosSection == null) return;
            foreach (var c in new Control[] { _dcPosSection, sldDcTestPosition, _dcPosLabel, btnDcPosTest, lblDcPosTestStatus })
                if (c != null) c.Visible = show;
        }

        /// <summary>
        /// The output points changed (or feedback was switched): the target slider takes their scale, and a running test
        /// stops (it was for the old points). Hidden without a sensor.
        /// </summary>
        private void UpdateDcPositionTestScale(List<double> outPts)
        {
            if (sldDcTestPosition == null) return;
            StopDcPositionTest();
            bool usable = chkDcFeedback.Checked && outPts != null && outPts.Count >= 2 && outPts.Max() > outPts.Min();
            ShowDcPositionTestRows(usable);
            if (!usable) return;

            double min = outPts.Min(), max = outPts.Max();
            sldDcTestPosition.SetStep(NiceStep(max - min));
            sldDcTestPosition.SetLimits(min, max);
            sldDcTestPosition.SetRange(min, max);
        }

        // About 200–500 steps over the scale: 0–17 moves by 0.1, 0–1 by 0.01, 0–255 by 1
        internal static double NiceStep(double span)
        {
            if (!(span > 0)) return 0.01;
            return Math.Pow(10, Math.Floor(Math.Log10(span / 100)));
        }

        private async System.Threading.Tasks.Task StartDcPositionTest()
        {
            var hub = SelectedHub();
            bool pointsOk = TryParseDoubleList(txtDcViInPts.Text, out var inPts) & TryParseDoubleList(txtDcViOutPts.Text, out var outPts)
                && inPts.Count >= 2 && inPts.Count == outPts.Count;
            double minChange = 0;
            string problem =
                hub == null ? "Select a Phidgets hub first." :
                !chkDcFeedback.Checked ? "The position test needs the position sensor (Position feedback)." :
                !pointsOk ? "Input points and output points must be comma-separated numbers, at least 2, with the same count." :
                !double.TryParse(txtDcViMinChange.Text.Trim(), System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out minChange) ? "Min change must be a number." : null;
            if (problem != null)
            {
                MessageBox.Show(problem, "Test", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            StopDcTest();   // one test at a time
            int port = DcHubPort;
            string hubText = HubText(hub);
            var saved = ((lstDevices.SelectedItem as DeviceListItem)?.Tag as DcMotorRef)?.Inst?.VoltageInput;   // settings the form does not show
            _dcPosTest.StillValid = () => cboDeviceHub.Text == hubText && DcHubPort == port;   // else: another motor
            await _dcPosTest.StartAsync(async undo =>
            {
                await _dcTestCleanup;
                // Free the channels: the running motor on this port (if any) lends its motor and its sensor
                var live = _devices?.DCMotors.FirstOrDefault(m => m != null && m.Serial == hub.Serial && m.HubPort == port);
                if (live != null)
                {
                    await System.Threading.Tasks.Task.Run(() => { live.Disconnect(); live.VoltageInput?.Close(); });
                    undo(() => QueueDcCleanup(() =>
                    {
                        if (_closing) return;
                        try { live.VoltageInput?.Reconnect(); } catch { }
                        live.Reconnect();
                    }));
                }

                var motor = new PhidgetsDCMotor(hub.Serial, port, _prosim.Connection, _dcTuning.Read())
                {
                    Reversed = chkDcReversed.Checked,
                    CurrentLimit = sldDcCurrentLimit.Value,
                    Acceleration = sldDcAccel.Value,
                    TargetBrakingStrength = 1,
                };
                motor.ErrorLog += DisplayErrorLog;
                var sensor = new PhidgetsVoltageInput(hub.Serial, (int)nudDcViHubPort.Value, (int)nudDcViChannel.Value, _prosim.Connection,
                    prosimDataRef: "", prosimDataRefOnOff: "", inputPoints: inPts.ToArray(), outputPoints: outPts.ToArray(),
                    interpolationMode: saved?.InterpolationMode ?? InterpolationMode.Linear, curvePower: saved?.CurvePower ?? 2.0,
                    dataInterval: saved?.DataInterval ?? 50, minChangeDetection: minChange, useRange: saved?.UseRange ?? false);
                sensor.ErrorLog += DisplayErrorLog;
                motor.VoltageInput = sensor;
                undo(() => EndDcPositionTest(motor, sensor));

                await motor.InitializeAsync();   // opens the motor (up to 5 s); the sensor opens on its own
                if (!motor.MotorAttached) throw new Exception("the motor did not answer");

                _dcPosTestMotor = motor;
                _dcPosTestMoved = false;
                ShowDcLimitsFor(hub.Serial, port, motor.ReadLimits());
            });
        }

        // Stops the motor at once. Closing the sensor can take seconds when it does not answer: that goes on in the background.
        private void EndDcPositionTest(PhidgetsDCMotor motor, PhidgetsVoltageInput sensor)
        {
            _dcPosTestMotor = null;
            motor.StopMoving();
            motor.Disconnect();
            QueueDcCleanup(() =>
            {
                motor.Dispose();
                sensor.Dispose();   // (its ProSim ref is shared and stays)
            });
        }

        // What the DC motor tests still have to do after they stopped: close the sensor, then hand the running motor its channels
        // back (opening waits up to 5 s for a motor that does not answer). One after the other, off the UI thread; the next test
        // and the app's exit wait for it. Call it on the UI thread.
        private System.Threading.Tasks.Task _dcTestCleanup = System.Threading.Tasks.Task.CompletedTask;

        private void QueueDcCleanup(Action work)
        {
            _dcTestCleanup = _dcTestCleanup.ContinueWith(_ =>
            {
                try { work(); }
                catch (Exception ex) { DisplayErrorLog("DC motor test: " + ex.Message); }
            }, System.Threading.Tasks.TaskScheduler.Default);
        }

        // Several times a second while the test runs: where the motor is and what it is doing
        private void ShowDcPositionTestState()
        {
            var m = _dcPosTestMotor;
            if (m == null) return;
            if (!m.MotorAttached) { _dcPosTest.SetStatus("Motor not attached (check its power supply)", Theme.Danger); return; }

            double? pos = m.Position;
            if (pos == null) { _dcPosTest.SetStatus("Waiting for the position sensor…", Theme.Warning); return; }

            var s = sldDcTestPosition;
            if (!_dcPosTestMoved)
            {
                // Start the slider where the motor is, so the first move is a small one
                s.SetQuietly(Math.Max(s.RangeMin, Math.Min(s.RangeMax, pos.Value)));
                _dcPosTest.SetStatus($"Ready: move the slider · position {s.Format(pos.Value)}", Theme.Success);
                return;
            }
            _dcPosTest.SetStatus($"Target {s.Format(s.Value)} · position {s.Format(pos.Value)} · speed {m.Velocity * 100:0}%", Theme.Success);
        }
    }
}
