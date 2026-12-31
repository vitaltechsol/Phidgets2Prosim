using Phidget22;
using ProSimSDK;
using System.Diagnostics;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Timers;

namespace Phidgets2Prosim
{
    internal class PhidgetsVoltageOutput : PhidgetDevice
    {
        // Existing single-channel output (kept)
        private readonly VoltageOutput voltageOutput = new VoltageOutput();

        // NEW: Optional COS output for SIN/COS mode
        private readonly VoltageOutput cosVoltageOutput = new VoltageOutput();

        public override System.Collections.Generic.IEnumerable<Phidget> GetChannels()
        {
            yield return voltageOutput;
            if (UseSinCos) yield return cosVoltageOutput;
        }

        // Set in Points mode, null when scaling. Replaced as a whole (never changed): ProSim's thread reads it while a save applies
        private volatile PhidgetsVoltageOutputInst _points;

        public double ScaleFactor { get; set; } = 1.0;
        public double Offset { get; set; } = 0.0;

        private int interval = 10;
        public int Interval
        {
            get => interval;
            set
            {
                interval = value > 0 ? value : 10;
                if (timer != null)
                    timer.Interval = interval;
            }
        }

        // In single-channel mode this is "volts per tick".
        public double SmoothFactor { get; set; } = 0.1;

        // ---------------------------
        // NEW: SIN/COS mode settings
        // ---------------------------

        /// <summary>
        /// If true, the class outputs SIN and COS voltages instead of single-channel voltage.
        /// Default is false so existing behavior is unchanged.
        /// </summary>
        public bool UseSinCos { get; set; } = false;

        /// <summary>
        /// Output amplitude for SIN/COS. usually 10V.
        /// </summary>
        public double AmplitudeVolts { get; set; } = 10.0;

        /// <summary>
        /// If true, angle is treated as degrees and wrapped 0..360 (use for heading).
        /// For pitch/roll set false.
        /// </summary>
        public bool WrapDegrees360 { get; set; } = false;

        /// <summary>
        /// Optional wiring helpers.
        /// </summary>
        public bool SwapSinCos { get; set; } = false;
        public bool InvertSin { get; set; } = false;
        public bool InvertCos { get; set; } = false;

        /// <summary>
        /// When in SIN/COS mode, how fast to move the ANGLE per timer tick.
        /// If <= 0, it will fall back to SmoothFactor (so you don't need new config).
        /// Units are degrees per tick (since your refs are degrees).
        /// </summary>
        public double SmoothAngleStep { get; set; } = 0.0;


        /// <summary>
        /// --- Smoothing / throttling for SIN/COS mode ---
        /// Even if ProSim sends many updates per second, we'll only "pull" the target at this cadence
        /// and low-pass filter it so the needle doesn't jitter.
        /// </summary>
        public int TargetUpdateIntervalMs { get; set; } = 50;     // 20 Hz target update
        public double TargetFilterAlpha { get; set; } = 0.15;     // 0..1 (higher = snappier)
        public double DeadbandDegrees { get; set; } = 0.05;       // ignore tiny changes (deg)

        /// <summary>
        /// COS output identity. For OUT1001 modules, Channel is typically 0 and you differentiate by Serial/HubPort.
        /// If not set, it defaults to the same Serial/HubPort as SIN (not useful for two separate OUT1001s),
        /// so you should set these for the second device.
        /// </summary>
        public int? CosSerial { get; set; } = null;
        public int? CosHubPort { get; set; } = null;

        /// <summary>
        /// For multi-channel devices you can set CosChannel=1 etc.
        /// OUT1001 is single-channel so keep 0.
        /// </summary>
        public int SinChannel { get; set; } = 0;
        public int CosChannel { get; set; } = 0;

        // ---------------------------
        // Internals
        // ---------------------------

        private double currentPosition = 0;   // used in single-channel mode (volts)
        private double targetPosition = 0;    // used in single-channel mode (volts)

        private double currentAngleDeg = 0;   // used in SIN/COS mode (degrees)
        private double targetAngleDeg = 0;    // used in SIN/COS mode (degrees)


        private double rawAngleDeg = 0;       // latest angle from ProSim (degrees)
        private double filteredAngleDeg = 0;  // low-pass filtered target (degrees)
        private DateTime lastTargetPullUtc = DateTime.MinValue;

        private readonly Timer timer;

        internal const int RefIntervalMs = 5;
        private readonly DataRef _gauge;               // null: the editor test, which goes where it is told
        private readonly ChannelOpener _opener, _cosOpener;

        /// <summary><paramref name="followRef"/> false (the editor test): it only goes where <see cref="GotoValue"/> and <see cref="GotoVolts"/> say.</summary>
        public PhidgetsVoltageOutput(int deviceSerialN, int hubPort, string prosimDataRef, ProSimConnect connection, bool followRef = true)
        {
            _opener = new ChannelOpener(voltageOutput);
            _cosOpener = new ChannelOpener(cosVoltageOutput);
            timer = new Timer(Interval);
            timer.Elapsed += OnTimerElapsed;
            timer.AutoReset = true;

            Serial = deviceSerialN;
            HubPort = hubPort;
            ProsimDataRef = prosimDataRef;

            RestoreOnAttach(voltageOutput, $"Voltage output {ProsimDataRef}", () => WriteCurrentPosition(voltageOutput));
            RestoreOnAttach(cosVoltageOutput, $"Voltage output {ProsimDataRef} (cos)", () => WriteCurrentPosition(cosVoltageOutput));

            if (!followRef) return;
            try
            {
                _gauge = SharedRef(prosimDataRef, RefIntervalMs, connection);   // never disposed: see PhidgetDevice.SharedRef
                _gauge.onDataChange += DataRef_onDataChange;
            }
            catch (Exception ex)
            {
                SendErrorLog("PhidgetsVoltageOutput ERROR: " + ex);
            }
        }

        /// <summary>
        /// Takes every setting of <paramref name="s"/> (which must not change afterwards) and moves the needle to where they put it. Can be
        /// used while it runs, as long as the wiring stays the same (<see cref="WiringOf"/>): a save, the editor test.
        /// </summary>
        public void Apply(PhidgetsVoltageOutputInst s)
        {
            _points                = s.Mode == VoltageOutputMode.Points ? s : null;
            ScaleFactor            = s.ScaleFactor;
            Offset                 = s.Offset;
            Interval               = s.Interval;
            SmoothFactor           = s.SmoothFactor;
            UseSinCos              = UsesSinCos(s);
            AmplitudeVolts         = s.AmplitudeVolts;
            WrapDegrees360         = s.WrapDegrees360;
            SwapSinCos             = s.SwapSinCos;
            InvertSin              = s.InvertSin;
            InvertCos              = s.InvertCos;
            SmoothAngleStep        = s.SmoothAngleStep;
            TargetUpdateIntervalMs = s.TargetUpdateIntervalMs;
            TargetFilterAlpha      = s.TargetFilterAlpha;
            DeadbandDegrees        = s.DeadbandDegrees;
            CosSerial              = s.CosSerial;
            CosHubPort             = s.CosHubPort;
            SinChannel             = s.SinChannel;
            CosChannel             = s.CosChannel;
            GotoGauge();
        }

        // Points give volts, not an angle
        private static bool UsesSinCos(PhidgetsVoltageOutputInst s) => s.UseSinCos && s.Mode != VoltageOutputMode.Points;

        /// <summary>
        /// What it is connected to: the gauge and its channel(s). While this stays the same, new settings are applied to the running
        /// output (<see cref="Apply"/>) and its channel is not closed: the needle does not drop to 0 V.
        /// </summary>
        public static string WiringOf(PhidgetsVoltageOutputInst s)
            => string.Join("|", s.Serial, s.HubPort, s.SinChannel, ProsimRefCatalog.WithPrefix(s.ProsimDataRef, ProsimRefCatalog.Gauges),
                UsesSinCos(s) ? LinkNames.KeyOf(s.CosSerial ?? s.Serial, s.CosHubPort ?? s.HubPort, s.CosChannel) : "");

        /// <summary>The config entry it runs with, as text (set by the device service, to tell what a save changed).</summary>
        internal string SettingsText { get; set; }

        // To the value ProSim has now: the ref is shared and may have had it for long, so no change event would come
        private void GotoGauge()
        {
            object now = null;
            try { now = _gauge?.value; }
            catch { }   // ProSim has not sent it yet
            if (now != null) Follow(now);
            if (_hasValue && !_closed && !_exiting) timer.Start();   // written again, also when the target is the same
        }

        /// <summary>What is wrong with the settings, for the user; null when they can be used.</summary>
        public static string ProblemWith(PhidgetsVoltageOutputInst s)
        {
            if (s.Mode != VoltageOutputMode.Points) return null;
            string range = RangeProblem(s);
            if (range != null) return range;
            int ins = s.InputPoints?.Count ?? 0, outs = s.OutputPoints?.Count ?? 0;
            if (ins != outs) return "The points need as many gauge values as volts.";
            if (ins < 2) return "Points mode needs at least 2 points. Add them to the graph, or set Mode to Scaling.";
            for (int i = 1; i < ins; i++)
                if (!(s.InputPoints[i] > s.InputPoints[i - 1])) return "Gauge values must go up from left to right.";
            return null;
        }

        /// <summary>What is wrong with Min / Max voltage alone (a test needs no points yet); null when they can be used.</summary>
        public static string RangeProblem(PhidgetsVoltageOutputInst s)
            => !(s.MinVoltage < s.MaxVoltage) ? "Min voltage must be smaller than Max voltage."
             : s.MinVoltage < -10 || s.MaxVoltage > 10 ? "Min and Max voltage must be between -10 and 10 V."
             : null;

        /// <summary>The channels it uses, as <see cref="LinkNames.KeyOf(int, int, int)"/>.</summary>
        public IEnumerable<string> ChannelKeys
        {
            get
            {
                yield return LinkNames.KeyOf(Serial, HubPort, SinChannel);
                if (UseSinCos) yield return LinkNames.KeyOf(CosSerial ?? Serial, CosHubPort ?? HubPort, CosChannel);
            }
        }

        /// <summary>
        /// Puts the gauge at 0 V and closes its channels on purpose (its mapping changed, an editor test borrows them); it no longer follows
        /// ProSim. Can take seconds: not for the UI thread.
        /// </summary>
        public void Close()
        {
            _closed = true;
            if (_gauge != null) _gauge.onDataChange -= DataRef_onDataChange;
            timer.Stop();
            foreach (var ch in new[] { voltageOutput, cosVoltageOutput })
                try { if (IsAttached(ch)) ch.Voltage = 0; } catch { }
            CloseChannels();
        }

        /// <summary>Opens it again after <see cref="Close"/>, at the value ProSim has now.</summary>
        public void Reconnect()
        {
            if (!_closed || _exiting) return;
            _closed = false;
            if (_gauge != null) _gauge.onDataChange += DataRef_onDataChange;
            GotoGauge();
            _ = Open();
        }

        private void CloseChannels()
        {
            foreach (var opener in new[] { _opener, _cosOpener })
                try { opener.Close(); }
                catch (Exception ex) { SendErrorLog($"Voltage output {ProsimDataRef}: close failed: {ex.Message}"); }
        }

        /// <summary>Opens its channel(s); errors are logged.</summary>
        public Task Open() => UseSinCos ? Task.WhenAll(OpenSin(), OpenCos()) : OpenSin();

        public override bool ReopenMissing(Func<int, int, bool> isBack)
        {
            if (_closed || _exiting) return false;
            bool any = false;
            if (isBack(Serial, HubPort) && NeedsReopen(voltageOutput)) { _ = OpenSin(); any = true; }
            if (UseSinCos && isBack(CosSerial ?? Serial, CosHubPort ?? HubPort) && NeedsReopen(cosVoltageOutput)) { _ = OpenCos(); any = true; }
            return any;
        }

        private volatile bool _exiting, _closed;

        public override void CloseForExit()
        {
            _exiting = true;
            timer.Stop();
            CloseChannels();
        }

        private Task OpenSin() => OpenChannel(_opener, voltageOutput, "", Serial, HubPort, SinChannel);
        private Task OpenCos() => OpenChannel(_cosOpener, cosVoltageOutput, " (cos)", CosSerial ?? Serial, CosHubPort ?? HubPort, CosChannel);

        private async Task OpenChannel(ChannelOpener opener, VoltageOutput output, string which, int serial, int hubPort, int channel)
        {
            if (_closed || _exiting) return;
            try
            {
                await opener.Open(() =>
                {
                    output.DeviceSerialNumber = serial;
                    output.Channel = channel;
                    if (hubPort >= 0)
                    {
                        output.HubPort = hubPort;
                        output.IsRemote = true;
                    }
                }, 5000);   // (the position is written on attach)
            }
            catch (Exception ex)
            {
                SendErrorLog($"Voltage output{which} Open failed - {ProsimDataRef} to {serial} [{hubPort}]");
                SendErrorLog(ex.Message);
                Debug.WriteLine(ex);
            }
        }

        private void DataRef_onDataChange(DataRef dataRef)
        {
            Follow(dataRef.value);
        }

        private void Follow(object value) => GotoValue(Math.Round(Convert.ToDouble(value), 3), ProsimDataRef);

        // Set by the first value from ProSim; until then a channel that attaches is set to 0 V
        private volatile bool _hasValue;

        /// <summary>
        /// Writes where the needle is now to <paramref name="channel"/>: on open, and whenever the channel re-attaches (the
        /// device comes back at 0 V after losing power, and the timer only writes while the needle is moving).
        /// </summary>
        private void WriteCurrentPosition(VoltageOutput channel)
        {
            if (!_hasValue) { channel.Voltage = 0; return; }
            if (!UseSinCos)
            {
                if (ReferenceEquals(channel, voltageOutput)) channel.Voltage = ClampToDevice(channel, currentPosition);
                return;
            }
            SinCosVolts(currentAngleDeg, out double sinV, out double cosV);
            channel.Voltage = ClampToDevice(channel, ReferenceEquals(channel, voltageOutput) ? sinV : cosV);
        }

        /// <summary>A ProSim value as volts (single-channel mode): value ÷ scale + offset; a value of 0 or less gives the offset.</summary>
        internal static double ToVolts(double value, double scaleFactor, double offset)
            => (value > 0 ? Math.Round(value / scaleFactor, 2) : 0) + offset;

        /// <summary>The volts these settings give for a value, on one channel (how a Link drives it).</summary>
        internal static double VoltsFor(double value, PhidgetsVoltageOutputInst s)
        {
            if (s.Mode == VoltageOutputMode.Points)
                return ProblemWith(s) == null ? Clamp(VoltageInterpolator.Linear(value, s.InputPoints, s.OutputPoints), s.MinVoltage, s.MaxVoltage) : 0;
            return s.ScaleFactor != 0 ? ToVolts(value, s.ScaleFactor, s.Offset) : s.Offset;   // (a zero scale gives just the offset)
        }

        /// <summary>Moves the needle to a voltage, whatever the gauge value for it is (the editor test). One channel only.</summary>
        public void GotoVolts(double volts)
        {
            if (_exiting || _closed) return;
            _hasValue = true;
            MoveTo(Clamp(volts, -10, 10));
        }

        private void MoveTo(double volts)
        {
            if (targetPosition == volts) return;
            targetPosition = volts;
            if (!timer.Enabled)
                timer.Start();
        }

        // ── For the editor test ──
        public bool Attached => IsAttached(this);
        /// <summary>The voltage written last (one channel), as the module can give it.</summary>
        public double CurrentVolts => ClampToDevice(voltageOutput, currentPosition);
        /// <summary>The voltage it is moving to (one channel); the module may not reach it.</summary>
        public double TargetVolts => targetPosition;
        /// <summary>SIN/COS mode: the angle now, and the voltages for it.</summary>
        public (double Angle, double Sin, double Cos) CurrentAngle
        {
            get { SinCosVolts(currentAngleDeg, out double s, out double c); return (currentAngleDeg, s, c); }
        }
        /// <summary>The voltages the module can give; null while it is not attached.</summary>
        public (double Min, double Max)? ModuleRange
        {
            get
            {
                try { return IsAttached(voltageOutput) ? (voltageOutput.MinVoltage, voltageOutput.MaxVoltage) : ((double, double)?)null; }
                catch { return null; }
            }
        }

        public void GotoValue(double value, string name)
        {
            if (_exiting || _closed) return;
            bool first = !_hasValue;
            _hasValue = true;
            // Keep existing behavior when NOT using Sin/Cos:
            // - value <= 0 becomes 0V
            // - value > 0 -> (value / ScaleFactor) + Offset
            if (!UseSinCos)
            {
                var points = _points;
                if (points != null)
                {
                    MoveTo(VoltsFor(value, points));
                    return;
                }

                var convertedValue = ToVolts(value, ScaleFactor, Offset);

                if (convertedValue > 10 + 1e-9 || convertedValue < -10 - 1e-9)   // (10 V may come out as 10.000000000000002)
                {
                    SendErrorLog($"Voltage invalid: {name} | value: {value} | Converted {convertedValue} | ScaleFactor: {ScaleFactor} | Offset {Offset}");
                    convertedValue = 0;
                }

                MoveTo(convertedValue);
                return;
            }

            // SIN/COS mode:
            // Angle is in degrees (you clarified pitch/roll = -90..+90, heading = 1..360).
            // We keep ScaleFactor/Offset as a generic mapping:
            // angleDeg = (value / ScaleFactor) + Offset
            double angleDeg = (ScaleFactor == 0) ? 0 : (value / ScaleFactor);
            angleDeg = Math.Round(angleDeg, 4) + Offset;

            if (WrapDegrees360)
                angleDeg = NormalizeDegrees360(angleDeg);

            // Deadband: ignore tiny changes to reduce jitter (not the first value: 0 degrees must be written too)
            if (first) { }
            else if (WrapDegrees360)
            {
                if (Math.Abs(ShortestDeltaDegrees(rawAngleDeg, angleDeg)) < DeadbandDegrees)
                    return;
            }
            else
            {
                if (Math.Abs(angleDeg - rawAngleDeg) < DeadbandDegrees)
                    return;
            }

            rawAngleDeg = angleDeg;

            // Ensure timer is running so we can pull/filter the target at a steady cadence
            if (!timer.Enabled)
                timer.Start();
        }

        // ---------------------------
        // Single-channel output (existing)
        // ---------------------------
        private void UpdateNeedlePosition(double convertedValue)
        {
            try
            {
                // IsOpen is true as soon as Open() is called; only write once the device is really attached
                if (voltageOutput.IsOpen && voltageOutput.Attached)
                    voltageOutput.Voltage = ClampToDevice(voltageOutput, Convert.ToDouble(convertedValue));
            }
            catch (Exception ex)
            {
                SendErrorLog("ERROR: " + convertedValue + " to " + targetPosition);
                SendErrorLog(ex.ToString());
            }
        }

        // ---------------------------
        // Timer tick: either single-channel OR sin/cos
        // ---------------------------
        private void OnTimerElapsed(object sender, ElapsedEventArgs e)
        {
            if (_exiting || _closed) { timer.Stop(); return; }
            if (!UseSinCos)
            {
                // Existing voltage smoothing logic (kept)
                if (targetPosition > currentPosition)
                {
                    currentPosition += SmoothFactor;
                    if (currentPosition >= targetPosition)
                    {
                        currentPosition = targetPosition;
                        timer.Stop();
                    }
                }
                else
                {
                    currentPosition -= SmoothFactor;
                    if (currentPosition <= targetPosition)
                    {
                        currentPosition = targetPosition;
                        timer.Stop();
                    }
                }

                UpdateNeedlePosition(currentPosition);
                return;
            }

            // SIN/COS smoothing: move angle toward target, then output sin/cos

            // Pull/low-pass filter the raw target at a controlled rate (throttling)
            var nowUtc = DateTime.UtcNow;
            if (lastTargetPullUtc == DateTime.MinValue)
            {
                filteredAngleDeg = rawAngleDeg;
                targetAngleDeg = rawAngleDeg;
                lastTargetPullUtc = nowUtc;
            }

            if ((nowUtc - lastTargetPullUtc).TotalMilliseconds >= TargetUpdateIntervalMs)
            {
                // Update filtered target toward the latest raw angle
                if (WrapDegrees360)
                {
                    double d = ShortestDeltaDegrees(filteredAngleDeg, rawAngleDeg);
                    filteredAngleDeg = NormalizeDegrees360(filteredAngleDeg + (TargetFilterAlpha * d));
                }
                else
                {
                    filteredAngleDeg = filteredAngleDeg + (TargetFilterAlpha * (rawAngleDeg - filteredAngleDeg));
                }

                targetAngleDeg = filteredAngleDeg;
                lastTargetPullUtc = nowUtc;
            }

            double step = SmoothAngleStep > 0 ? SmoothAngleStep : Math.Abs(SmoothFactor);
            if (step <= 0) step = 0.1;

            if (WrapDegrees360)
            {
                double delta = ShortestDeltaDegrees(currentAngleDeg, targetAngleDeg);
                if (Math.Abs(delta) <= step)
                {
                    currentAngleDeg = targetAngleDeg;
                    timer.Stop();
                }
                else
                {
                    currentAngleDeg = NormalizeDegrees360(currentAngleDeg + Math.Sign(delta) * step);
                }
            }
            else
            {
                if (Math.Abs(targetAngleDeg - currentAngleDeg) <= step)
                {
                    currentAngleDeg = targetAngleDeg;
                    timer.Stop();
                }
                else
                {
                    currentAngleDeg += Math.Sign(targetAngleDeg - currentAngleDeg) * step;
                }
            }

            SinCosVolts(currentAngleDeg, out double sinV, out double cosV);

            try
            {
                if (voltageOutput.IsOpen && voltageOutput.Attached)
                    voltageOutput.Voltage = ClampToDevice(voltageOutput, sinV);

                if (cosVoltageOutput.IsOpen && cosVoltageOutput.Attached)
                    cosVoltageOutput.Voltage = ClampToDevice(cosVoltageOutput, cosV);
            }
            catch (Exception ex)
            {
                SendErrorLog($"ERROR writing SIN/COS: sin={sinV:0.000} cos={cosV:0.000} angleDeg={currentAngleDeg:0.###}");
                SendErrorLog(ex.ToString());
            }
        }

        // ---------------------------
        // Helpers
        // ---------------------------
        private static double Clamp(double v, double min, double max) => v < min ? min : (v > max ? max : v);

        // The SIN and COS voltages for an angle, after the wiring options (invert / swap) and clamped to ±10 V
        private void SinCosVolts(double angleDeg, out double sinV, out double cosV)
        {
            double rad = angleDeg * (Math.PI / 180.0);
            sinV = AmplitudeVolts * Math.Sin(rad);
            cosV = AmplitudeVolts * Math.Cos(rad);

            if (InvertSin) sinV = -sinV;
            if (InvertCos) cosV = -cosV;

            if (SwapSinCos)
            {
                double tmp = sinV;
                sinV = cosV;
                cosV = tmp;
            }

            sinV = Clamp(sinV, -10.0, 10.0);
            cosV = Clamp(cosV, -10.0, 10.0);
        }

        // Phidget throws 0x10 "Not enough space" when the requested voltage is outside the device's range
        // (e.g. a negative value on a 0..10V output), so clamp to what the attached device reports.
        internal static double ClampToDevice(VoltageOutput output, double v)
        {
            try { return Clamp(v, output.MinVoltage, output.MaxVoltage); }
            catch { return v; }
        }

        private static double NormalizeDegrees360(double deg)
        {
            deg %= 360.0;
            if (deg < 0) deg += 360.0;
            return deg;
        }

        // signed shortest delta current->target in degrees in [-180, +180]
        private static double ShortestDeltaDegrees(double currentDeg, double targetDeg)
        {
            double c = NormalizeDegrees360(currentDeg);
            double t = NormalizeDegrees360(targetDeg);
            double d = t - c;
            if (d > 180) d -= 360;
            if (d < -180) d += 360;
            return d;
        }
    }
}
