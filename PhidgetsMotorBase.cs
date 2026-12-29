using Phidget22;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Phidgets2Prosim
{
    internal abstract class MotorBase : PhidgetDevice, IDisposable
    {
        /// <summary>Milliseconds between safety ticks that keep the loop responsive even if no input events fire.</summary>
        public int TickMsSafety { get; set; } = 25;

        /// <summary>Optional tuning knobs.</summary>
        public MotorTuningOptions Tuning { get; set; } = DefaultTuning;

        /// <summary>The built-in tuning (a fresh copy): what a config leaves out. Positions are in the feedback's output units.</summary>
        public static MotorTuningOptions DefaultTuning => new MotorTuningOptions
        {
            MaxVelocity = 0.7,
            MinVelocity = 0.4,          // helps overcome static friction near target
            VelocityBand = 0.5,         // shrink velocity as we get close
            CurveGamma = 1.0,           // 1 = linear
            DeadbandEnter = 0.01,       // consider "on target" when |error| <= 1%
            DeadbandExit = 0.015,       // exit deadband when |error| > 1.5%
            MaxVelStepPerTick = 0.20,   // slew limit per tick
            Kp = 0.05,
            Ki = 0.0,
            Kd = 0.0,
            IOnBand = 0.10,
            IntegralLimit = 0.5,
            TickMs = 20,
            PositionFilterAlpha = 0.15,
            SetpointSlewPerTick = 0.10  // rate-limiter for the target value that the motor controller is chasing. Only move the target this much per control tick
        };

        /// <summary>Acceleration to apply to the concrete motor (if supported).</summary>
        public double Acceleration { get; set; } = 100;

        public PhidgetsVoltageInput VoltageInput;

        // Loop state
        private readonly object _lock = new object();
        private double _latestMappedTarget = 0.0;   // 0..1
        private double _smoothedRatio = 0.0;        // 0..1 measured (smoothed)
        private double _rawRatio = 0.0;             // 0..1 measured (raw)
        private bool _loopRunning = false;
        private CancellationTokenSource _cts;
        private double _integral = 0.0;
        private double _prevErr = 0.0;
        private double _currentVelCmd = 0.0;        // last velocity sent, [-1..1]
        private bool _inDeadband = false;
        private double _tgtSlewed = 0.0;
        private bool _tgtInit = false;

        protected MotorBase(MotorTuningOptions options = null)
        {
            ApplyTuning(options);
        }

        protected void ApplyTuning(MotorTuningOptions options) => Merge(Tuning, options);

        /// <summary>
        /// Replaces the tuning: <paramref name="options"/> over the built-in defaults (a null value is the default, so a
        /// setting put back to its default in the editor test goes back). The chase loop picks it up on its next tick.
        /// </summary>
        public void SetTuning(MotorTuningOptions options)
        {
            var t = DefaultTuning;
            Merge(t, options);
            Tuning = t;
        }

        private static void Merge(MotorTuningOptions into, MotorTuningOptions options)
        {
            if (options == null) return;
            if (options.MaxVelocity.HasValue) into.MaxVelocity = options.MaxVelocity.Value;
            if (options.MinVelocity.HasValue) into.MinVelocity = options.MinVelocity.Value;
            if (options.VelocityBand.HasValue) into.VelocityBand = options.VelocityBand.Value;
            if (options.CurveGamma.HasValue) into.CurveGamma = options.CurveGamma.Value;
            if (options.DeadbandEnter.HasValue) into.DeadbandEnter = options.DeadbandEnter.Value;
            if (options.DeadbandExit.HasValue) into.DeadbandExit = options.DeadbandExit.Value;
            if (options.MaxVelStepPerTick.HasValue) into.MaxVelStepPerTick = options.MaxVelStepPerTick.Value;
            if (options.Kp.HasValue) into.Kp = options.Kp.Value;
            if (options.Ki.HasValue) into.Ki = options.Ki.Value;
            if (options.Kd.HasValue) into.Kd = options.Kd.Value;
            if (options.IOnBand.HasValue) into.IOnBand = options.IOnBand.Value;
            if (options.IntegralLimit.HasValue) into.IntegralLimit = options.IntegralLimit.Value;
            if (options.PositionFilterAlpha.HasValue) into.PositionFilterAlpha = options.PositionFilterAlpha.Value;
            if (options.TickMs.HasValue) into.TickMs = options.TickMs.Value;
            if (options.SetpointSlewPerTick.HasValue) into.SetpointSlewPerTick = options.SetpointSlewPerTick.Value;
        }

        // ---- Lifecycle ------------------------------------------------------

        /// <summary>Open the VoltageRatioInput and wire events. Call this before commanding motion.</summary>
        public virtual async Task InitializeAsync()
        {
            if (VoltageInput != null)
            {
                SendInfoLog("DC Motor paired to Voltage Input");
                VoltageInput.onScaledValueChanged += PhidgetsVoltageInput_onScaledValueChanged;
            }
            await Task.CompletedTask;
        }

        private void PhidgetsVoltageInput_onScaledValueChanged(double obj)
        {
            // Debug.WriteLine($"[VIN] ScaledValueChanged: {obj}");
            // Treat 'obj' as engineering units (e.g., 0..17) coming from your mapping
            var alpha = Tuning.PositionFilterAlpha ?? 0.15;
            lock (_lock)
            {
                _rawRatio = obj;
                // The filter starts from the first reading, not from 0 (which would read as a big error at first)
                _smoothedRatio = _hasPosition ? _smoothedRatio + alpha * (obj - _smoothedRatio) : obj;
                _hasPosition = true;
            }
            // Debug.WriteLine($"[VIN] scaled={obj:F4} smoothed={_smoothedRatio:F4}");
        }

        private bool _hasPosition;

        /// <summary>
        /// True once the position sensor reported (or there is none). Until then the chase loop holds still: it has no idea
        /// where the motor is.
        /// </summary>
        protected bool HasPosition
        {
            get
            {
                if (VoltageInput == null) return true;
                lock (_lock)
                {
                    // A first reading equal to the starting value raises no change event: take it from the sensor
                    if (!_hasPosition && VoltageInput.HasValue) { _rawRatio = _smoothedRatio = VoltageInput.ScaledValue; _hasPosition = true; }
                    return _hasPosition;
                }
            }
        }

        /// <summary>The filtered position from the sensor (output-point units); null until it reported.</summary>
        public double? Position => VoltageInput != null && HasPosition ? _smoothedRatio : (double?)null;

        /// <summary>The velocity the chase loop is commanding (-1..1).</summary>
        public double Velocity => _currentVelCmd;

        /// <summary>Ends the chase loop, which stops the motor; the next target starts it again. Returns at once.</summary>
        public void StopMoving()
        {
            try { _cts?.Cancel(); } catch (ObjectDisposedException) { }
        }

        private volatile bool _exiting;

        /// <summary>True once <see cref="StopForExit"/> was called: only a velocity of 0 is sent from then on.</summary>
        protected bool Exiting => _exiting;

        public override void StopForExit()
        {
            lock (_lock) _exiting = true;   // (no new chase loop from here on)
            StopMoving();
            ApplyVelocity(0);
        }

        public virtual void Dispose()
        {
            StopMoving();   // first: closing the sensor can take seconds
            _cts?.Dispose();
            VoltageInput?.Close();
        }

        // ---- Target API -----------------------------------------------------

        /// <summary>
        /// Main entry point: caller provides a normalized/engineered target (already in 0..1 or scaled).
        /// Safe to call frequently (e.g., from your DataRef change handler).
        /// </summary>
        public Task OnTargetMoving(double movingTo)
        {
            lock (_lock)
            {
                if (_exiting) return Task.CompletedTask;
                _latestMappedTarget = movingTo;
                // Debug.WriteLine($"[Target] movingTo={movingTo:F3}");
                // If a new target arrives while in deadband, force “wake up” by marking out-of-band
                if (_inDeadband && Math.Abs(_latestMappedTarget - _smoothedRatio) > Math.Max((Tuning.DeadbandEnter ?? 0.01) + 1e-6, Tuning.DeadbandExit ?? 0.015))
                    _inDeadband = false;

                if (!_loopRunning)
                {
                    _loopRunning = true;
                    _cts?.Cancel();
                    _cts?.Dispose();
                    _cts = new CancellationTokenSource();
                    _ = Task.Run(() => RunChaseLoopAsync(_cts.Token));
                }
            }

            return Task.CompletedTask;
        }

        // ---- Control loop ---------------------------------------------------

        private async Task RunChaseLoopAsync(CancellationToken ct)
        {
            _integral = 0.0;
            _prevErr = 0.0;
            bool holding = true;

            var sw = Stopwatch.StartNew();
            long lastTs = sw.ElapsedMilliseconds;

            try
            {
                while (!ct.IsCancellationRequested)
                {
                    // Read every tick, so a change (the editor test) applies straight away
                    var tuning = Tuning;
                    var tickMs = tuning.TickMs ?? 20;
                    var kp = tuning.Kp ?? 0.0;
                    var ki = tuning.Ki ?? 0.0;
                    var kd = tuning.Kd ?? 0.0;
                    var velBand = tuning.VelocityBand ?? 0.3;
                    var dbEnter = tuning.DeadbandEnter ?? 0.01;
                    var dbExit = Math.Max(dbEnter + 1e-6, tuning.DeadbandExit ?? 0.015);   // exit below enter would flip-flop around a constant error (the sample config had 0.10 / 0.08)
                    var maxStep = tuning.MaxVelStepPerTick ?? 0.2;
                    var vMax = Clamp01(tuning.MaxVelocity ?? 1.0);
                    var vMin = Clamp01(tuning.MinVelocity ?? 0.0);
                    var gamma = Math.Max(0.1, tuning.CurveGamma ?? 1.0);
                    var iLimit = tuning.IntegralLimit ?? 0.5;
                    var iOnBand = tuning.IOnBand ?? 0.15;

                    long ts = sw.ElapsedMilliseconds;
                    double dt = Math.Max(1e-3, (ts - lastTs) / 1000.0); // seconds
                    lastTs = ts;

                    // No reading from the position sensor yet: hold still (it would chase from 0). The same while the motor is
                    // not attached (the target comes before the motors open; an editor test borrows it): a velocity is only sent
                    // when it changes, so one that never reached the motor would not be sent again once it is there.
                    // (Without a sensor nothing would stop it: that one waits for a command that differs, as before.)
                    if (!HasPosition || (VoltageInput != null && !CanDrive))
                    {
                        holding = true;
                        _currentVelCmd = 0;
                        _integral = 0.0;
                        await Task.Delay(Math.Max(1, Math.Min(tickMs, TickMsSafety)), ct);
                        continue;
                    }

                    double target, pos;
                    lock (_lock)
                    {
                        target = _latestMappedTarget;
                        pos = _smoothedRatio;
                    }

                    if (holding)
                    {
                        holding = false;
                        SendInfoLog($"DC motor {Serial} port {HubPort}: following its target (target {target:0.###}, position {pos:0.###})");
                    }

                    // Optional setpoint slew (smooth target steps)
                    double __slewStep = 0.0;
                    if (Tuning.SetpointSlewPerTick.HasValue && Tuning.SetpointSlewPerTick.Value > 0.0)
                        __slewStep = Tuning.SetpointSlewPerTick.Value;
                    if (!_tgtInit) { _tgtSlewed = target; _tgtInit = true; }
                    if (__slewStep > 0.0)
                    {
                        double __dSlew = target - _tgtSlewed;
                        if (Math.Abs(__dSlew) > __slewStep)
                            _tgtSlewed += Math.Sign(__dSlew) * __slewStep;
                        else
                            _tgtSlewed = target;
                        target = _tgtSlewed;
                    }

                    double err = target - pos;
                    double aerr = Math.Abs(err);

                    // Deadband logic (enter/exit with hysteresis)
                    if (_inDeadband)
                    {
                        if (aerr > dbExit) _inDeadband = false;
                    }
                    else
                    {
                        if (aerr <= dbEnter) _inDeadband = true;
                    }

                    if (_inDeadband)
                    {
                        if (Math.Abs(_currentVelCmd) > 1e-6)
                        {
                            _currentVelCmd = 0;
                            ApplyVelocity(0);
                        }

                        _integral = 0.0; // reset windup when stable
                        // Stay in the loop; respond instantly if new target moves us out of deadband
                        await Task.Delay(Math.Max(1, Math.Min(tickMs, TickMsSafety)), ct);
                        // Debug.WriteLine($"[Loop] In deadband at pos={pos:F3} target={target:F3}");
                        continue;
                    }
                    else
                    {
                        // PID
                        if (aerr < iOnBand) _integral += err * dt;
                        _integral = Clamp(_integral, -iLimit, iLimit);
                        double deriv = (err - _prevErr) / dt;
                        _prevErr = err;

                        double pid = kp * err + ki * _integral + kd * deriv;

                        // --- Velocity taper near target (shapes how fast we go when close) ---
                        double taper = (aerr < velBand)
                            ? Math.Pow(aerr / Math.Max(1e-6, velBand), gamma)
                            : 1.0;

                        // --- Direction: if PID is tiny (e.g., kp=0), keep sign from the error ---
                        double dirSource = (Math.Abs(pid) > 1e-6) ? pid : err;

                        // --- Magnitude: taper PID magnitude
                        double pidMag = Math.Min(vMax, Math.Abs(pid)) * taper;

                        // ---- HARD FLOOR: never below MinVelocity when moving (outside deadband)
                        double floor = _inDeadband ? 0.0 : vMin;

                        double cmdMag = Math.Max(floor, pidMag);
                        cmdMag = Math.Min(cmdMag, vMax);

                        double cmd = (dirSource >= 0) ? cmdMag : -cmdMag;

                        // Ensure command respects the floor even if pidMag goes tiny
                        if (!_inDeadband && Math.Abs(cmd) > 1e-12 && Math.Abs(cmd) < floor)
                            cmd = Math.Sign(cmd) * floor;

                        // If we were stopped or below the floor and new command wants to move, snap to floor
                        if (!_inDeadband && Math.Abs(_currentVelCmd) < (floor - 1e-6) && Math.Abs(cmd) >= floor)
                        {
                            _currentVelCmd = (cmd >= 0 ? 1 : -1) * floor;
                            ApplyVelocity(_currentVelCmd);
                        }
                        else
                        {
                            // Slew-limit normally
                            var slewed = Slew(_currentVelCmd, cmd, maxStep);
                            if (Math.Abs(slewed - _currentVelCmd) > 1e-6)
                            {
                                _currentVelCmd = slewed;
                                ApplyVelocity(slewed);
                            }
                        }
                    }

                    // Safety tick — loop still runs even if no VIN events
                    await Task.Delay(Math.Max(1, Math.Min(tickMs, TickMsSafety)), ct);
                }
                SendInfoLog("DC Motor stopped");
            }
            catch (TaskCanceledException) { /* normal */ }
            catch (Exception ex)
            {
                SendErrorLog($"Chase loop error: {ex}");
            }
            finally
            {
                // stop motor on exit
                try { ApplyVelocity(0); } catch { /* ignore */ }
                _currentVelCmd = 0;   // (else the next loop would take the motor to be running already)
                lock (_lock) { _loopRunning = false; }
            }
        }

        // ---- Abstract for concrete motors ----------------------------------

        /// <summary>False while a velocity would not reach the motor (it is not attached).</summary>
        protected virtual bool CanDrive => true;

        /// <summary>Send a velocity command in [-1..1] to the hardware.</summary>
        public abstract void ApplyVelocity(double velocity);

        // ---- Mapping / Math helpers ----------------------------------------

        protected static double Clamp01(double v) => v < 0 ? 0 : (v > 1 ? 1 : v);
        protected static double Clamp(double v, double lo, double hi) => v < lo ? lo : (v > hi ? hi : v);
        protected static double Slew(double from, double to, double maxStep)
        {
            double d = to - from;
            if (Math.Abs(d) <= maxStep) return to;
            return from + Math.Sign(d) * maxStep;
        }
    }


    public class MotorTuningOptions
    {
        public double? MaxVelocity { get; set; }
        public double? MinVelocity { get; set; }
        public double? VelocityBand { get; set; }
        public double? CurveGamma { get; set; }
        public double? DeadbandEnter { get; set; }
        public double? DeadbandExit { get; set; }
        public double? MaxVelStepPerTick { get; set; }
        public double? Kp { get; set; }
        public double? Ki { get; set; }
        public double? Kd { get; set; }
        public double? IOnBand { get; set; }
        public double? IntegralLimit { get; set; }
        public double? PositionFilterAlpha { get; set; }
        public int? TickMs { get; set; }

        public double? SetpointSlewPerTick { get; set; }
    }
}