using System;
using System.Collections.Generic;
using System.Drawing;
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
        private Timer _dcPosTestTimer;
        private PhidgetsDCMotor _dcPosTestMotor;
        private PhidgetsDCMotor _dcPosTestReleased;   // the running motor on that port, lending its motor and sensor
        private bool _dcPosTestStarting, _dcPosTestCancelled, _dcPosTestMoved, _dcPosTestSnapping;
        private string _dcPosTestHubText;

        private void BuildDcPositionTest(FormGrid grid)
        {
            _dcPosSection = grid.Section("Position test (not saved)");
            _tips.SetToolTip(_dcPosSection, "Move the motor to a position using the position sensor and the values above");
            sldDcTestPosition = new SettingSlider(0, 1, 0.01, 0.5, showReset: false);
            SliderRow(grid, "Target position", sldDcTestPosition,
                "Where the motor should go, on the scale of the output points. It gets there with the tuning above, using the position sensor.");
            _dcPosLabel = grid.LabelOf(sldDcTestPosition);
            btnDcPosTest = new ModernButton(); TestButtonStyle.Apply(btnDcPosTest);
            lblDcPosTestStatus = new Label { Text = "Stopped", ForeColor = Theme.Muted, Font = Theme.Small, UseMnemonic = false };
            grid.AddTestRow(btnDcPosTest, lblDcPosTestStatus,
                "Starts/stops the motor following the slider with its position sensor. Tuning, acceleration, current limit and " +
                "direction apply live. It also stops when you switch motor or page, or change the sensor's points.");

            sldDcTestPosition.ValueChanged += (s, e) =>
            {
                if (_dcPosTestSnapping || _dcPosTestMotor == null) return;
                _dcPosTestMoved = true;
                _ = _dcPosTestMotor.OnTargetMoving(sldDcTestPosition.Value);
            };
            btnDcPosTest.Click += async (s, e) => { if (_dcPosTestMotor == null) await StartDcPositionTest(); else StopDcPositionTest(); };
            grid.VisibleChanged += (s, e) => { if (!grid.Visible) StopDcPositionTest(); };
            FormClosing += (s, e) => StopDcPositionTest();

            // Live tweaking
            _dcTuning.Changed += (s, e) => _dcPosTestMotor?.SetTuning(_dcTuning.Read());
            sldDcAccel.ValueChanged += (s, e) => _dcPosTestMotor?.SetAcceleration(sldDcAccel.Value);
            sldDcCurrentLimit.ValueChanged += (s, e) => _dcPosTestMotor?.SetCurrentLimit(sldDcCurrentLimit.Value);
            chkDcReversed.CheckedChanged += (s, e) => { if (_dcPosTestMotor != null) _dcPosTestMotor.Reversed = chkDcReversed.Checked; };

            _dcPosTestTimer = new Timer { Interval = 200 };
            _dcPosTestTimer.Tick += (s, e) => ShowDcPositionTestState();
            ShowDcPositionTestRows(false);
        }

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
            if (_dcPosTestStarting || _dcPosTestMotor != null) return;
            var hub = _hubs.GetAll().FirstOrDefault(h => HubText(h) == cboDeviceHub.Text);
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
            _dcPosTestStarting = true;
            _dcPosTestCancelled = false;
            btnDcPosTest.Enabled = false;
            SetDcPositionTestStatus("Connecting…", Theme.Warning);

            int port = DcHubPort;
            var saved = ((lstDevices.SelectedItem as DeviceListItem)?.Tag as DcMotorRef)?.Inst?.VoltageInput;   // settings the form does not show
            var motor = new PhidgetsDCMotor(hub.Serial, port, _prosim.Connection, _dcTuning.Read())
            {
                Reversed = chkDcReversed.Checked,
                CurrentLimit = sldDcCurrentLimit.Value,
                Acceleration = sldDcAccel.Value,
                TargetBrakingStrength = 1,
            };
            motor.ErrorLog += DisplayErrorLog;
            try
            {
                // Free the channels: the running motor on this port (if any) lends its motor and its sensor
                var live = _devices?.DCMotors.FirstOrDefault(m => m != null && m.Serial == hub.Serial && m.HubPort == port);
                if (live != null)
                {
                    _dcPosTestReleased = live;
                    await System.Threading.Tasks.Task.Run(() => { live.Disconnect(); live.VoltageInput?.Close(); });
                }

                var sensor = new PhidgetsVoltageInput(hub.Serial, (int)nudDcViHubPort.Value, (int)nudDcViChannel.Value, _prosim.Connection,
                    prosimDataRef: "", prosimDataRefOnOff: "", inputPoints: inPts.ToArray(), outputPoints: outPts.ToArray(),
                    interpolationMode: saved?.InterpolationMode ?? InterpolationMode.Linear, curvePower: saved?.CurvePower ?? 2.0,
                    dataInterval: saved?.DataInterval ?? 50, minChangeDetection: minChange, useRange: saved?.UseRange ?? false);
                sensor.ErrorLog += DisplayErrorLog;
                motor.VoltageInput = sensor;

                await motor.InitializeAsync();   // opens the motor (up to 5 s); the sensor opens on its own
                if (!motor.MotorAttached) throw new Exception("the motor did not answer");
                if (_dcPosTestCancelled) throw new OperationCanceledException();   // switched away while it was connecting

                _dcPosTestMotor = motor;
                _dcPosTestHubText = HubText(hub);
                _dcPosTestMoved = false;
                ShowDcLimitsFor(hub.Serial, port, motor.ReadLimits());
                TestButtonStyle.SetRunning(btnDcPosTest, true);
                _dcPosTestTimer.Start();
                ShowDcPositionTestState();
            }
            catch (Exception ex)
            {
                EndDcPositionMotor(motor);
                ReconnectDcPositionLive();
                if (ex is OperationCanceledException) SetDcPositionTestStatus("Stopped", Theme.Muted);
                else SetDcPositionTestStatus("Could not open motor: " + ex.Message, Theme.Danger);
            }
            finally
            {
                _dcPosTestStarting = false;
                if (!btnDcPosTest.IsDisposed) btnDcPosTest.Enabled = true;
            }
        }

        private void StopDcPositionTest()
        {
            if (_dcPosTestStarting) _dcPosTestCancelled = true;
            _dcPosTestTimer?.Stop();
            var motor = _dcPosTestMotor;
            _dcPosTestMotor = null;
            if (motor != null) EndDcPositionMotor(motor);
            ReconnectDcPositionLive();
            if (btnDcPosTest != null && !btnDcPosTest.IsDisposed)
            {
                TestButtonStyle.SetRunning(btnDcPosTest, false);
                if (motor != null) SetDcPositionTestStatus("Stopped", Theme.Muted);
            }
        }

        // Stops the chase loop and closes the sensor, then stops and closes the motor
        private static void EndDcPositionMotor(PhidgetsDCMotor m)
        {
            try { m.Dispose(); } catch { }
            try { m.Disconnect(); } catch { }
        }

        // Hand the motor and its sensor back to the running motor once the test is done (in the background: opening the
        // motor waits up to 5 s for it)
        private void ReconnectDcPositionLive()
        {
            var live = _dcPosTestReleased;
            _dcPosTestReleased = null;
            if (live == null) return;
            System.Threading.Tasks.Task.Run(() =>
            {
                try { live.VoltageInput?.Reconnect(); } catch { }
                live.Reconnect();
            });
        }

        // Several times a second while the test runs: where the motor is and what it is doing
        private void ShowDcPositionTestState()
        {
            var m = _dcPosTestMotor;
            if (m == null) return;
            if (cboDeviceHub.Text != _dcPosTestHubText || DcHubPort != m.HubPort) { StopDcPositionTest(); return; }   // another motor picked
            if (!m.MotorAttached) { SetDcPositionTestStatus("Motor not attached (check its power supply)", Theme.Danger); return; }

            double? pos = m.Position;
            if (pos == null) { SetDcPositionTestStatus("Waiting for the position sensor…", Theme.Warning); return; }

            var s = sldDcTestPosition;
            if (!_dcPosTestMoved)
            {
                // Start the slider where the motor is, so the first move is a small one
                _dcPosTestSnapping = true;
                try { s.Value = Math.Max(s.RangeMin, Math.Min(s.RangeMax, pos.Value)); }
                finally { _dcPosTestSnapping = false; }
                SetDcPositionTestStatus($"Ready: move the slider · position {s.Format(pos.Value)}", Theme.Success);
                return;
            }
            SetDcPositionTestStatus($"Target {s.Format(s.Value)} · position {s.Format(pos.Value)} · speed {m.Velocity * 100:0}%", Theme.Success);
        }

        private void SetDcPositionTestStatus(string text, Color color)
        {
            if (lblDcPosTestStatus == null || lblDcPosTestStatus.IsDisposed) return;
            if (lblDcPosTestStatus.Text != text) lblDcPosTestStatus.Text = text;
            lblDcPosTestStatus.ForeColor = color;
        }
    }
}
