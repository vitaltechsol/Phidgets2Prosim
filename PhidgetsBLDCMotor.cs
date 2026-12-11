using Phidget22;
using ProSimSDK;
using System;
using System.Diagnostics;
using System.Timers;

namespace Phidgets2Prosim
{

    internal class PhidgetsBLDCMotor : PhidgetDevice, IDisposable
    {
        ///If true, reverses the motor direction logic (inverts sign of the error)
        public bool Reversed { get; set; } = false;

        ///Offset applied to the target position before computing the error
        public int Offset { get; set; } = 0;

        ///Maximum allowed motor velocity (0..1). Used when the error is large
        public double MaxVelocity { get; set; } = 0.70;

        ///Minimum velocity to overcome static friction when error is small
        public double MinVelocity { get; set; } = 0.03;

        ///Error distance (in position units) at which the motor reaches MaxVelocity
        public double VelocityBand { get; set; } = 250.0;

        ///Curve shaping factor for error-to-velocity mapping (0.5–1.0 = softer near zero)
        public double CurveGamma { get; set; } = 0.6;

        ///Distance threshold to enter the settled (stopped) zone.
        public double DeadbandEnter { get; set; } = 2.0;

        ///Distance threshold to exit the settled (stopped) zone (should be > DeadbandEnter)
        public double DeadbandExit { get; set; } = 4.0;

        ///Maximum allowed change in commanded velocity per control loop tick (slew limiter)
        public double MaxVelStepPerTick { get; set; } = 0.008;

        ///Proportional gain (optional) to reduce steady-state error
        public double Kp { get; set; } = 0.0;

        ///Integral gain (optional) to remove small bias error (start at 0.0)
        public double Ki { get; set; } = 0.0;

        ///Derivative gain (damping) on error rate to suppress oscillations
        public double Kd { get; set; } = 0.0;

        /// Only integrate when |error| ≤ this band (prevents wind-up and hunting).
        /// Tune ~6–12 in your position units.
        public double IOnBand { get; set; } = 8.0;

        ///Maximum absolute integral term value to prevent wind-up
        public double IntegralLimit { get; set; } = 0.3;

        ///Smoothing factor for low-pass filtering of position feedback (0..1, higher = less filtering)
        public double PositionFilterAlpha { get; set; } = 0.30;

        ///Interval (in milliseconds) for the control loop tick. Lower = faster updates
        public int TickMs { get; set; } = 20;

        // --- Internals ---
        private readonly BLDCMotor _motor = new BLDCMotor();
        public override System.Collections.Generic.IEnumerable<Phidget> GetChannels() { yield return _motor; }
        private readonly object _lock = new object();
        private readonly Timer _loop;

        private volatile bool _motorOn = false;
		private bool _turnOnState1 = false;
		private bool _turnOnState2 = false;
		private double _targetPos = 0.0;
        private double _currentPos = 0.0;

        private double _currentPosFiltered = 0.0;
        private double _velCmd = 0.0;
        private double _integral = 0.0;
        private double _lastError = 0.0;
        private bool _isSettled = true;
        private bool _disposed;
        private volatile bool _paused;

        public PhidgetsBLDCMotor(
            int serial,
            int hubPort,
            ProSimConnect connection,
            bool reversed,
            int offset,
            string refTurnOn,
            string refCurrentPos,
            string refTargetPos,
            double acceleration,
			MotorTuningOptions options = null,
			string refTurnOn2 = null
		)
        {
            try
            {
                // Apply optional overrides if provided

                if (options != null)
                {
                    if (options.MaxVelocity.HasValue) MaxVelocity = options.MaxVelocity.Value;
                    if (options.MinVelocity.HasValue) MinVelocity = options.MinVelocity.Value;
                    if (options.VelocityBand.HasValue) VelocityBand = options.VelocityBand.Value;
                    if (options.CurveGamma.HasValue) CurveGamma = options.CurveGamma.Value;
                    if (options.DeadbandEnter.HasValue) DeadbandEnter = options.DeadbandEnter.Value;
                    if (options.DeadbandExit.HasValue) DeadbandExit = options.DeadbandExit.Value;
                    if (options.MaxVelStepPerTick.HasValue) MaxVelStepPerTick = options.MaxVelStepPerTick.Value;
                    if (options.Kp.HasValue) Kp = options.Kp.Value;
                    if (options.Ki.HasValue) Ki = options.Ki.Value;
                    if (options.Kd.HasValue) Kd = options.Kd.Value;
                    if (options.IOnBand.HasValue) IOnBand = options.IOnBand.Value;
                    if (options.IntegralLimit.HasValue) IntegralLimit = options.IntegralLimit.Value;
                    if (options.PositionFilterAlpha.HasValue) PositionFilterAlpha = options.PositionFilterAlpha.Value;
                    if (options.TickMs.HasValue) TickMs = options.TickMs.Value;
                }

                Reversed = reversed;
                Offset = offset;
                Serial = serial;
                HubPort = hubPort;
                _acceleration = acceleration;

                if (hubPort >= 0)
                {
                    _motor.HubPort = hubPort;
                    _motor.IsRemote = true;
                }

                _motor.DeviceSerialNumber = serial;
                // A controller that comes back after losing power has default acceleration and braking (the control loop
                // sends the target velocity again on its next tick)
                RestoreOnAttach(_motor, $"BLDC motor {serial} [{hubPort}]", () =>
                {
                    _motor.Acceleration = _acceleration;
                    _motor.TargetBrakingStrength = 1.0;
                });
                // The channel is opened by OpenAsync (in the background, so a motor that does not answer holds up nothing).
                // Until it attaches the control loop does nothing.

                var drCurrent = new DataRef(refCurrentPos, 100, connection);
                var drTurnOn = new DataRef(refTurnOn, 100, connection);
                var drTarget = new DataRef(refTargetPos, 100, connection);

                drCurrent.onDataChange += DataRef_onCurrentPosChanged;
                drTurnOn.onDataChange += DataRef_onTurnOnChanged;
                drTarget.onDataChange += DataRef_onTargetChanged;

				if (!string.IsNullOrWhiteSpace(refTurnOn2))
				{
					var drTurnOn2 = new DataRef(refTurnOn2, 100, connection);
					drTurnOn2.onDataChange += DataRef_onTurnOn2Changed;
				}

				_loop = new Timer(TickMs) { AutoReset = true, Enabled = true };
                _loop.Elapsed += ControlTick;
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                // Nobody can be subscribed to ErrorLog while the constructor runs; keep the reason so the loader can report it
                StartupError = ex.Message;
            }
        }

        /// <summary>Why the motor failed to start (construction or opening its channel), or null when it started normally.</summary>
        public string StartupError { get; private set; }

        private readonly double _acceleration;

        /// <summary>
        /// Opens the motor channel in the background (up to 5 s) and applies its hardware settings once attached.
        /// A failure is logged through ErrorLog, so subscribe before calling this. Never throws.
        /// </summary>
        /// <summary>Shows the motor as "opening" on the dashboard until <see cref="OpenAsync"/> runs.</summary>
        public void MarkQueued() => SetQueued(_motor);

        public async System.Threading.Tasks.Task OpenAsync()
        {
            if (StartupError != null) { SetOpening(_motor, false); return; }   // construction already failed (and was reported)
            try
            {
                await OpenInBackground(_motor, 5000, () =>
                {
                    _motor.Acceleration = _acceleration; // keep Phidgets HW acceleration too
                    _motor.TargetBrakingStrength = 1.0;
                });
                if (_disposed) { try { _motor.Close(); } catch { } }   // disposed (config reloaded) while opening
            }
            catch (Exception ex)
            {
                StartupError = ex.Message;
                SendErrorLog($"BLDC motor {Serial} port {HubPort} failed to start: {ex.Message}");
            }
        }

        public override bool ReopenMissing(Func<int, int, bool> isBack)
        {
            // Only a failed open marks the channel, never a failed construction (that one is never opened)
            if (_disposed || !isBack(Serial, HubPort) || !NeedsReopen(_motor)) return false;
            StartupError = null;
            _ = OpenAsync();
            return true;
        }

        private void DataRef_onCurrentPosChanged(DataRef dataRef)
        {
            if (!_motorOn) return;
            double v = SafeToDouble(dataRef.value);
            lock (_lock) { _currentPos = v; }
        }

		private void DataRef_onTurnOnChanged(DataRef dataRef)
		{
			_turnOnState1 = SafeToBool(dataRef.value);
			ApplyTurnOnState();
		}

		private void DataRef_onTurnOn2Changed(DataRef dataRef)
		{
			_turnOnState2 = SafeToBool(dataRef.value);
			ApplyTurnOnState();
		}

		private void ApplyTurnOnState()
		{
			var newOn = !_paused && (_turnOnState1 || _turnOnState2);
			if (_motorOn && !newOn) StopMotor();
			_motorOn = newOn;
		}

		private void DataRef_onTargetChanged(DataRef dataRef)
        {
            if (!_motorOn) return;
            double t = SafeToDouble(dataRef.value) - Offset;
            lock (_lock) { _targetPos = t; }
        }

        private void ControlTick(object sender, ElapsedEventArgs e)
        {
            if (!_motorOn) return;

            double cur, tgt;
            lock (_lock)
            {
                cur = _currentPos;
                tgt = _targetPos;
            }

            // filter current position
            _currentPosFiltered = PositionFilterAlpha * cur + (1.0 - PositionFilterAlpha) * _currentPosFiltered;

            // signed error (apply reverse if needed)
            double error = tgt - _currentPosFiltered;
            if (Reversed) error = -error;

            // hysteretic settle detection
            if (_isSettled)
            {
                // (exit must not be below enter, otherwise the two thresholds flip-flop around a constant error)
                if (Math.Abs(error) > Math.Max(DeadbandExit, DeadbandEnter)) _isSettled = false;
            }
            else
            {
                if (Math.Abs(error) < DeadbandEnter) _isSettled = true;
            }

            double desiredVel = 0.0;
            double dt = TickMs / 1000.0;

            if (!_isSettled)
            {
                // base non-linear mapping (gentle near zero)
                double norm = Math.Min(1.0, Math.Abs(error) / VelocityBand);
                double shaped = Math.Pow(norm, CurveGamma);
                desiredVel = Math.Sign(error) * (MinVelocity + (MaxVelocity - MinVelocity) * shaped);

                // simple PID-like terms (mostly PD by default)
                if (Kp != 0.0 || Ki != 0.0 || Kd != 0.0)
                {
                    double p = Kp * error;

                    // integrate only when close to the target; otherwise reset
                    if (Math.Abs(error) <= IOnBand)
                    {
                        _integral += Ki * error * dt;
                        _integral = Clamp(_integral, -IntegralLimit, +IntegralLimit);
                    }
                    else
                    {
                        _integral = 0.0;
                    }

                    // optional derivative (usually keep Kd = 0 for now)
                    if (Kd != 0.0)
                    {
                        double errorRate = (error - _lastError) / Math.Max(1e-6, dt);
                        desiredVel += -Kd * errorRate; // negative for damping
                    }

                    desiredVel += p + _integral;
                    _lastError = error;
                }

                desiredVel = Clamp(desiredVel, -1.0, 1.0);
            }
            else
            {
                _integral = 0.0;
                _lastError = 0.0;
            }

            // software slew limiting on the command
            double step = desiredVel - _velCmd;
            step = Clamp(step, -MaxVelStepPerTick, +MaxVelStepPerTick);
            _velCmd += step;

            // fully stop when settled and nearly zero
            if (_isSettled && Math.Abs(_velCmd) < MinVelocity * 0.5)
                _velCmd = 0.0;

            // Not open (yet) or detached: skip the write rather than throw 50 times a second
            if (IsAttached(_motor))
                try { _motor.TargetVelocity = _velCmd; } catch { /* ignore transient Phidgets errors */ }
        }

        private void StopMotor()
        {
            _velCmd = 0;
            _integral = 0;
            _lastError = 0;
            _isSettled = true;
            try { _motor.TargetVelocity = 0; } catch { }
        }

        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);
        private static double SafeToDouble(object o) { try { return Convert.ToDouble(o); } catch { return 0; } }
        private static bool SafeToBool(object o) { try { return Convert.ToBoolean(o); } catch { return false; } }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            ForgetGaveUp();
            _loop?.Stop();
            _loop?.Dispose();
            try { _motor.TargetVelocity = 0; _motor.Close(); _motor.Dispose(); } catch { }
        }

        ///Pause or resume the motor. If paused, sets velocity to 0
        public void Pause(bool isPaused)
        {
            _paused = isPaused;
            // Un-pausing restores whatever the turn-on refs say; it must not enable a motor whose refs are false
            _motorOn = !isPaused && (_turnOnState1 || _turnOnState2);
            if (isPaused)
            {
                try { _motor.TargetVelocity = 0; } catch { }
            }
        }
    }
}