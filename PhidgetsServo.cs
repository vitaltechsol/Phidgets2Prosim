using Phidget22;
using ProSimSDK;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Phidgets2Prosim
{
    /// <summary>
    /// One RC servo on a Phidgets servo controller, following a ProSim gauge. The servo has its own position control, so there
    /// is no sensor and no chase loop: the gauge value is turned into a position and the controller moves the servo there.
    /// It stays released (no signal) until the first value arrives, so it does not jump to a made-up position at startup.
    /// </summary>
    internal sealed class PhidgetsServo : PhidgetDevice
    {
        internal const int RefIntervalMs = 50;

        private readonly RCServo _servo = new RCServo();
        private readonly ChannelOpener _opener;
        private readonly DataRef _target;                      // null: no gauge configured (or the editor test)
        private readonly object _io = new object();            // held to send commands to the controller
        private readonly object _sync = new object();          // held for the fields below
        private readonly Timer _releaseTimer;

        private volatile PhidgetsServoInst _settings;
        private double _position;                              // where it should be (settings' units, not reversed)
        private bool _hasPosition, _writing;
        private bool _engaged, _wasEngaged;                    // since the last attach; under _io
        private volatile bool _released, _exiting;

        public override IEnumerable<Phidget> GetChannels() { yield return _servo; }

        /// <summary><paramref name="followRef"/> false (the editor test): it only goes where <see cref="GoToPosition"/> says.</summary>
        public PhidgetsServo(PhidgetsServoInst settings, ProSimConnect connection, bool followRef = true)
        {
            string problem = ProblemWith(settings);
            if (problem != null) throw new ArgumentException(problem);

            _settings = settings;
            Serial = settings.Serial;
            HubPort = settings.HubPort;
            Channel = settings.Channel;
            Connection = connection;
            ProsimDataRef = ProsimRefCatalog.WithPrefix(settings.RefTargetPos, ProsimRefCatalog.Gauges);
            _opener = new ChannelOpener(_servo);
            _releaseTimer = new Timer(_ => ReleaseWhenArrived());

            RestoreOnAttach(_servo, What, () =>
            {
                lock (_io)
                {
                    _engaged = _wasEngaged = false;   // a controller that lost power comes back released
                    Configure();
                }
                Write();
            });

            if (followRef && ProsimDataRef.Length > 0)
            {
                _target = SharedRef(ProsimDataRef, RefIntervalMs, Connection);   // never disposed: see PhidgetDevice.SharedRef
                Follow();
            }
        }

        private string What => $"Servo {ProsimDataRef} on {Serial} [{HubPort}] Ch:{Channel}";

        /// <summary>What is wrong with the settings, for the user; null when they can be used.</summary>
        public static string ProblemWith(PhidgetsServoInst s)
        {
            if (!(s.MinPosition < s.MaxPosition)) return "Min position must be smaller than Max position.";
            if (!(s.MinPulseWidth < s.MaxPulseWidth)) return "Min pulse width must be smaller than Max pulse width.";
            int ins = s.InputPoints?.Count ?? 0, outs = s.OutputPoints?.Count ?? 0;
            if (ins == 0 && outs == 0) return null;
            if (ins != outs || ins < 2) return "Gauge values and Servo positions need the same count, at least 2 (or leave both empty).";
            for (int i = 1; i < ins; i++)
                if (!(s.InputPoints[i] > s.InputPoints[i - 1])) return "Gauge values must go up from left to right.";
            return null;
        }

        /// <summary>
        /// The servo position for a gauge value: straight lines between the points, held at the first / last one beyond them.
        /// Without points the value is the position. Always within Min / Max position.
        /// </summary>
        public static double PositionFor(double value, PhidgetsServoInst s)
        {
            double y = value;
            var x = s.InputPoints;
            if (x != null && x.Count > 0)
            {
                int last = x.Count - 1;
                if (value <= x[0]) y = s.OutputPoints[0];
                else if (value >= x[last]) y = s.OutputPoints[last];
                else
                {
                    int i = 1;
                    while (value > x[i]) i++;
                    y = s.OutputPoints[i - 1] + (s.OutputPoints[i] - s.OutputPoints[i - 1]) * (value - x[i - 1]) / (x[i] - x[i - 1]);
                }
            }
            return Clamp(y, s.MinPosition, s.MaxPosition);
        }

        /// <summary>A position as the controller gets it (and back): mirrored within the range when the servo is reversed.</summary>
        public static double Mirror(double position, PhidgetsServoInst s)
            => s.Reversed ? s.MinPosition + s.MaxPosition - position : position;

        private static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);

        // ── Opening and closing ──────────────────────────────────────────────────

        /// <summary>Shows the servo as "opening" on the dashboard until <see cref="OpenAsync()"/> runs.</summary>
        public void MarkQueued() => SetQueued(_servo);

        public Task OpenAsync() => OpenAsync(15000);

        /// <summary>Opens the channel; errors are logged. Does nothing once it was closed (a save can replace a queued servo).</summary>
        public async Task OpenAsync(int maxMs)
        {
            if (_released || _exiting) return;
            try
            {
                bool attached = await _opener.Open(() =>
                {
                    _servo.DeviceSerialNumber = Serial;
                    _servo.Channel = Channel;
                    if (HubPort >= 0)
                    {
                        _servo.HubPort = HubPort;
                        _servo.IsRemote = true;
                    }
                }, maxMs);   // (its settings are applied on attach)
                if (attached) SendInfoLog($"{What} connected.");
            }
            catch (Exception ex)
            {
                SendErrorLog($"{What} did not open: {ex.Message}");
            }
        }

        public override bool ReopenMissing(Func<int, int, bool> isBack)
        {
            if (_released || !isBack(Serial, HubPort) || !NeedsReopen(_servo)) return false;
            _ = OpenAsync();
            return true;
        }

        /// <summary>Releases the servo and closes its channel on purpose. Can take seconds: not for the UI thread.</summary>
        public void Close()
        {
            _released = true;
            if (_target != null) _target.onDataChange -= Target_onDataChange;
            _releaseTimer.Change(Timeout.Infinite, Timeout.Infinite);
            try
            {
                Release();
                _opener.Close();
                SendInfoLog($"{What} closed.");
            }
            catch (Exception ex) { SendErrorLog($"{What}: close failed: {ex.Message}"); }
        }

        /// <summary>Opens it again after <see cref="Close"/> (an editor test had borrowed the channel).</summary>
        public void Reconnect()
        {
            if (!_released) return;
            _released = false;
            if (_target != null) Follow();
            _ = OpenAsync();
        }

        public override void StopForExit()
        {
            _exiting = true;
            Release();
        }

        public override void CloseForExit() => Close();

        // ── Target ───────────────────────────────────────────────────────────────

        private void Follow()
        {
            _target.onDataChange += Target_onDataChange;
            // The ref is shared and may have had its value for long (a save re-created this servo): no change event would come
            object now;
            try { now = _target.value; }
            catch { return; }   // ProSim has not sent it yet
            if (now != null) GoToValue(now);
        }

        private void Target_onDataChange(DataRef dataRef)
        {
            try { GoToValue(dataRef.value); }
            catch (Exception ex) { SendErrorLog($"{What}: {ex.Message}"); }
        }

        private void GoToValue(object value)
        {
            double v = Convert.ToDouble(value);
            if (!double.IsNaN(v)) GoToPosition(PositionFor(v, _settings));
        }

        /// <summary>Moves the servo to a position (in the units of Min / Max position). Returns at once.</summary>
        public void GoToPosition(double position)
        {
            lock (_sync)
            {
                _position = position;
                _hasPosition = true;
                if (_writing) return;   // the running write picks it up
                _writing = true;
            }
            Task.Run(() => WriteLatest());
        }

        /// <summary>Where the servo was last told to go; null before the first target.</summary>
        public double? Target { get { lock (_sync) return _hasPosition ? _position : (double?)null; } }

        // Off ProSim's thread, and only the latest target: a write waits for the controller, a gauge can change faster than that
        private void WriteLatest()
        {
            double sent;
            do
            {
                lock (_sync) sent = _position;
                Write();
                lock (_sync) if (sent == _position) { _writing = false; return; }
            } while (true);
        }

        private void Write()
        {
            try
            {
                lock (_io)
                {
                    double? target = Target;
                    if (target == null || _released || _exiting || !IsAttached(_servo)) return;
                    var s = _settings;
                    double position = Mirror(Clamp(target.Value, s.MinPosition, s.MaxPosition), s);

                    // Engaging snaps the servo to the controller's target. The first time that must be the new one; after a
                    // release it is where the servo already is, so engaging before moving keeps the speed limit.
                    if (!_engaged && _wasEngaged) _servo.Engaged = true;
                    _servo.TargetPosition = position;
                    if (!_wasEngaged) _servo.Engaged = true;
                    _engaged = _wasEngaged = true;
                    ArmRelease();
                }
            }
            catch (Exception ex) { SendErrorLog($"{What}: could not move: {ex.Message}"); }
        }

        // ── Releasing when idle ──────────────────────────────────────────────────

        private void ArmRelease()
        {
            int ms = _settings.ReleaseAfterMs;
            _releaseTimer.Change(ms > 0 ? ms : Timeout.Infinite, Timeout.Infinite);
        }

        private void ReleaseWhenArrived()
        {
            lock (_io)
            {
                if (!_engaged || _settings.ReleaseAfterMs <= 0) return;
                bool moving;
                try { moving = _servo.IsMoving; } catch { moving = false; }
                if (moving) { ArmRelease(); return; }
            }
            Release();
        }

        // Stops the signal: the servo no longer holds its position
        private void Release()
        {
            lock (_io)
            {
                if (!_engaged) return;
                _engaged = false;
                try { if (IsAttached(_servo)) _servo.Engaged = false; }
                catch (Exception ex) { SendErrorLog($"{What}: could not release: {ex.Message}"); }
            }
        }

        // ── Settings ─────────────────────────────────────────────────────────────

        /// <summary>Replaces the settings while it runs (the editor test); the wiring stays as it was opened.</summary>
        public void Apply(PhidgetsServoInst settings)
        {
            if (ProblemWith(settings) != null) return;
            _settings = settings;
            try
            {
                lock (_io)
                {
                    if (_released || !IsAttached(_servo)) return;
                    Configure();
                }
                Write();
            }
            catch (Exception ex) { SendErrorLog($"{What}: could not apply its settings: {ex.Message}"); }
        }

        // Under _io, while attached. The pulse and position ranges come first: they set the units, and so the limits, of the rest.
        private void Configure()
        {
            var s = _settings;
            double minPulse = Clamp(s.MinPulseWidth, _servo.MinPulseWidthLimit, _servo.MaxPulseWidthLimit);
            double maxPulse = Clamp(s.MaxPulseWidth, _servo.MinPulseWidthLimit, _servo.MaxPulseWidthLimit);
            SetSpan(minPulse, maxPulse, _servo.MaxPulseWidth, v => _servo.MinPulseWidth = v, v => _servo.MaxPulseWidth = v);
            SetSpan(s.MinPosition, s.MaxPosition, _servo.MaxPosition, v => _servo.MinPosition = v, v => _servo.MaxPosition = v);

            _servo.SpeedRampingState = s.SpeedRamping;
            _servo.VelocityLimit = Clamp(s.VelocityLimit, _servo.MinVelocityLimit, _servo.MaxVelocityLimit);
            _servo.Acceleration = Clamp(s.Acceleration, _servo.MinAcceleration, _servo.MaxAcceleration);

            // Not every controller has these: only sent when set, and a refusal does not stop the servo from working
            if (s.Voltage.HasValue) Optional("servo voltage", () => _servo.Voltage = VoltageOf(s.Voltage.Value));
            if (s.Torque.HasValue) Optional("torque", () => _servo.Torque = Clamp(s.Torque.Value, _servo.MinTorque, _servo.MaxTorque));
        }

        /// <summary>Sets both ends of a range in the order that never leaves the lower end above the upper one.</summary>
        internal static void SetSpan(double min, double max, double currentMax, Action<double> setMin, Action<double> setMax)
        {
            if (min < currentMax) { setMin(min); setMax(max); }
            else { setMax(max); setMin(min); }
        }

        private void Optional(string what, Action set)
        {
            try { set(); }
            catch (Exception ex) { SendErrorLog($"{What}: this controller did not take the {what}: {ex.Message}"); }
        }

        /// <summary>The controller's voltage choice nearest to <paramref name="volts"/>.</summary>
        public static RCServoVoltage VoltageOf(double volts)
            => volts < 5.5 ? RCServoVoltage.Volts_5_0 : volts < 6.7 ? RCServoVoltage.Volts_6_0 : RCServoVoltage.Volts_7_4;

        // ── For the editor test ──────────────────────────────────────────────────

        public bool Attached => IsAttached(_servo);

        /// <summary>The position the controller reports it is driving the servo to right now; null while released.</summary>
        public double? Position
        {
            get
            {
                try { return IsAttached(_servo) ? Mirror(_servo.Position, _settings) : (double?)null; }
                catch { return null; }
            }
        }

        /// <summary>What the controller accepts with the current ranges; null while it is not attached.</summary>
        public string LimitsText()
        {
            try
            {
                if (!IsAttached(_servo)) return null;
                return $"Controller limits: pulse width {_servo.MinPulseWidthLimit:0.##}–{_servo.MaxPulseWidthLimit:0.##} µs, " +
                       $"speed up to {_servo.MaxVelocityLimit:0.##}, acceleration up to {_servo.MaxAcceleration:0.##}.";
            }
            catch { return null; }
        }
    }
}
