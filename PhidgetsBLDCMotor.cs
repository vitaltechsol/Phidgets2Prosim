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
        public double MaxVelocity { get; set; }

        ///Minimum velocity to overcome static friction when error is small
        public double MinVelocity { get; set; }

        ///Error distance (in position units) at which the motor reaches MaxVelocity
        public double VelocityBand { get; set; }

        ///Curve shaping factor for error-to-velocity mapping (0.5–1.0 = softer near zero)
        public double CurveGamma { get; set; }

        ///Distance threshold to enter the settled (stopped) zone.
        public double DeadbandEnter { get; set; }

        ///Distance threshold to exit the settled (stopped) zone (should be > DeadbandEnter)
        public double DeadbandExit { get; set; }

        ///Maximum allowed change in commanded velocity per control loop tick (slew limiter)
        public double MaxVelStepPerTick { get; set; }

        ///Proportional gain (optional) to reduce steady-state error
        public double Kp { get; set; }

        ///Integral gain (optional) to remove small bias error (start at 0.0)
        public double Ki { get; set; }

        ///Derivative gain (damping) on error rate to suppress oscillations
        public double Kd { get; set; }

        /// Only integrate when |error| ≤ this band (prevents wind-up and hunting).
        /// Tune ~6–12 in your position units.
        public double IOnBand { get; set; }

        ///Maximum absolute integral term value to prevent wind-up
        public double IntegralLimit { get; set; }

        ///Smoothing factor for low-pass filtering of position feedback (0..1, higher = less filtering)
        public double PositionFilterAlpha { get; set; }

        ///Interval (in milliseconds) for the control loop tick. Lower = faster updates
        public int TickMs { get; set; }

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
                ApplyTuning(options);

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

                // The refs are shared and never disposed (that crashes the SDK: see PhidgetDevice.SharedRef). Dispose unhooks
                // this motor's handlers, so an editor test's old motor stops reacting and is not kept alive by them.
                var drCurrent = SharedRef(refCurrentPos, 100, connection);
                drCurrent.onDataChange += DataRef_onCurrentPosChanged;
                _release.Add(() => drCurrent.onDataChange -= DataRef_onCurrentPosChanged);
                _drCurrent = drCurrent;

                // (the editor test drives the motor without these two: see BeginTest)
                if (!string.IsNullOrWhiteSpace(refTurnOn))
                {
                    var drTurnOn = SharedRef(refTurnOn, 100, connection);
                    drTurnOn.onDataChange += DataRef_onTurnOnChanged;
                    _release.Add(() => drTurnOn.onDataChange -= DataRef_onTurnOnChanged);
                }
                if (!string.IsNullOrWhiteSpace(refTargetPos))
                {
                    var drTarget = SharedRef(refTargetPos, 100, connection);
                    drTarget.onDataChange += DataRef_onTargetChanged;
                    _release.Add(() => drTarget.onDataChange -= DataRef_onTargetChanged);
                }
				if (!string.IsNullOrWhiteSpace(refTurnOn2))
				{
					var drTurnOn2 = SharedRef(refTurnOn2, 100, connection);
					drTurnOn2.onDataChange += DataRef_onTurnOn2Changed;
					_release.Add(() => drTurnOn2.onDataChange -= DataRef_onTurnOn2Changed);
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

        private double _acceleration;
        private readonly DataRef _drCurrent;

        /// <summary>
        /// Sets the tuning; a value left null gets its built-in default (so clearing a field in the editor test goes back to
        /// the default). Takes effect on the next control tick.
        /// </summary>
        public void ApplyTuning(MotorTuningOptions o)
        {
            var d = Defaults;
            MaxVelocity         = o?.MaxVelocity         ?? d.MaxVelocity.Value;
            MinVelocity         = o?.MinVelocity         ?? d.MinVelocity.Value;
            VelocityBand        = o?.VelocityBand        ?? d.VelocityBand.Value;
            CurveGamma          = o?.CurveGamma          ?? d.CurveGamma.Value;
            DeadbandEnter       = o?.DeadbandEnter       ?? d.DeadbandEnter.Value;
            DeadbandExit        = o?.DeadbandExit        ?? d.DeadbandExit.Value;
            MaxVelStepPerTick   = o?.MaxVelStepPerTick   ?? d.MaxVelStepPerTick.Value;
            Kp                  = o?.Kp                  ?? d.Kp.Value;
            Ki                  = o?.Ki                  ?? d.Ki.Value;
            Kd                  = o?.Kd                  ?? d.Kd.Value;
            IOnBand             = o?.IOnBand             ?? d.IOnBand.Value;
            IntegralLimit       = o?.IntegralLimit       ?? d.IntegralLimit.Value;
            PositionFilterAlpha = o?.PositionFilterAlpha ?? d.PositionFilterAlpha.Value;
            int tick = o?.TickMs ?? d.TickMs.Value;
            TickMs = tick > 0 ? tick : d.TickMs.Value;
            try { if (_loop != null) _loop.Interval = TickMs; } catch { }
        }

        /// <summary>The built-in tuning, used for every value a config leaves out.</summary>
        public static MotorTuningOptions Defaults => new MotorTuningOptions
        {
            MaxVelocity = 0.70, MinVelocity = 0.03, VelocityBand = 250.0, CurveGamma = 0.6,
            DeadbandEnter = 2.0, DeadbandExit = 4.0, MaxVelStepPerTick = 0.008,
            Kp = 0.0, Ki = 0.0, Kd = 0.0, IOnBand = 8.0, IntegralLimit = 0.3,
            PositionFilterAlpha = 0.30, TickMs = 20,
        };

        public const double DefaultAcceleration = 0.8;

        /// <summary>The controller's limits from Phidget22, or null while it is not attached.</summary>
        public MotorLimits ReadLimits() => MotorLimits.Read(_motor);

        /// <summary>Sets the controller's hardware acceleration (also re-applied when it re-attaches).</summary>
        public void SetAcceleration(double acceleration)
        {
            _acceleration = acceleration;
            if (!IsAttached(_motor)) return;
            try { _motor.Acceleration = Math.Max(_motor.MinAcceleration, Math.Min(_motor.MaxAcceleration, acceleration)); }
            catch (Exception ex) { SendErrorLog($"BLDC motor {Serial} port {HubPort}: could not set the acceleration: {ex.Message}"); }
        }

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
            if (_disposed || _released || !isBack(Serial, HubPort) || !NeedsReopen(_motor)) return false;
            StartupError = null;
            _ = OpenAsync();
            return true;
        }

        // ── Editor test ───────────────────────────────────────────────────────────
        // The editor runs its own instance with the values on screen: the slider stands in for the target ref and the
        // turn-on refs are ignored. The position still comes from ProSim (RefCurrentPos): it is the only feedback.

        private volatile bool _testing;
        private double? _testTarget;      // the slider's value (target ref units); null = not moved yet: hold still
        private volatile bool _hasCurrentPos;

        /// <summary>
        /// Switches this instance to the editor test: on, following <see cref="SetTestTarget"/> instead of the target and
        /// turn-on refs. It holds still until the slider moved and a position came from ProSim. Call before OpenAsync.
        /// </summary>
        public void BeginTest()
        {
            _testing = true;
            _testTarget = null;
            StopMotor();
            try { if (_drCurrent != null) OnCurrentPos(SafeToDouble(_drCurrent.value)); } catch { /* no value from ProSim yet */ }
            _motorOn = true;
        }

        /// <summary>The target as ProSim would send it (the offset is applied as for the real ref).</summary>
        public void SetTestTarget(double value) { lock (_lock) _testTarget = value; }

        /// <summary>The filtered position the control loop works with; null until ProSim sent one.</summary>
        public double? Position => _hasCurrentPos ? _currentPosFiltered : (double?)null;

        /// <summary>The velocity the control loop is commanding (-1..1).</summary>
        public double Velocity => _velCmd;

        /// <summary>True while the motor channel is attached.</summary>
        public bool Attached => IsAttached(_motor);

        // ── Lending the channel to the editor test ───────────────────────────────

        private volatile bool _released;

        /// <summary>Stops the motor and closes its channel so the editor test can open it. Undo with <see cref="Reacquire"/>.</summary>
        public void Release()
        {
            if (_disposed) return;
            _released = true;
            StopMotor();
            ForgetGaveUp();
            try { _motor.Close(); } catch { }
        }

        public override void StopForExit()
        {
            _released = true;   // the control loop holds still from here on
            StopMotor();
        }

        public override void CloseForExit() => CloseSettled(_motor);

        /// <summary>Opens the channel again after <see cref="Release"/>. Never throws.</summary>
        public void Reacquire()
        {
            if (!_released || _disposed) return;
            _released = false;
            StartupError = null;
            _ = OpenAsync();
        }

        private void DataRef_onCurrentPosChanged(DataRef dataRef)
        {
            if (!_motorOn) return;
            OnCurrentPos(SafeToDouble(dataRef.value));
        }

        private void OnCurrentPos(double v)
        {
            lock (_lock)
            {
                _currentPos = v;
                // The filter starts from the first reading, not from 0 (which would read as a big error for a few ticks)
                if (!_hasCurrentPos) _currentPosFiltered = v;
                _hasCurrentPos = true;
            }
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
			if (_testing) return;   // the editor test keeps it on
			var newOn = !_paused && (_turnOnState1 || _turnOnState2);
			if (_motorOn && !newOn) StopMotor();
			_motorOn = newOn;
		}

		private void DataRef_onTargetChanged(DataRef dataRef)
        {
            if (!_motorOn || _testing) return;
            double t = SafeToDouble(dataRef.value) - Offset;
            lock (_lock) { _targetPos = t; }
        }

        private void ControlTick(object sender, ElapsedEventArgs e)
        {
            if (!_motorOn || _released) return;

            double cur, tgt;
            lock (_lock)
            {
                if (_testing)
                {
                    // Hold still until the slider moved and ProSim sent the position (no feedback = no idea where it is)
                    if (_testTarget == null || !_hasCurrentPos) return;
                    _targetPos = _testTarget.Value - Offset;   // the offset can be changed while the test runs
                }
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
            foreach (var release in _release) { try { release(); } catch { } }
            _release.Clear();
        }

        // Unsubscribes and unregisters each ProSim ref (see the constructor)
        private readonly System.Collections.Generic.List<Action> _release = new System.Collections.Generic.List<Action>();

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