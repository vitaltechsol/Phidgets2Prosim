using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Phidgets2Prosim
{
    /// <summary>What a motor controller accepts, as Phidget22 reports it. Only known while its channel is attached.</summary>
    internal sealed class MotorLimits
    {
        public double MinAcceleration, MaxAcceleration;   // duty cycle per second
        public double MinVelocity, MaxVelocity;           // duty cycle (target velocity)
        public double? MinCurrentLimit, MaxCurrentLimit;  // amps; DC motors

        /// <summary>The limits of a BLDC or DC motor channel; null when it is not attached (or not a motor).</summary>
        public static MotorLimits Read(Phidget22.Phidget channel)
        {
            if (!PhidgetDevice.IsAttached(channel)) return null;
            try
            {
                switch (channel)
                {
                    case Phidget22.BLDCMotor b:
                        return new MotorLimits
                        {
                            MinAcceleration = b.MinAcceleration, MaxAcceleration = b.MaxAcceleration,
                            MinVelocity = b.MinVelocity, MaxVelocity = b.MaxVelocity,
                        };
                    case Phidget22.DCMotor d:
                        var l = new MotorLimits
                        {
                            MinAcceleration = d.MinAcceleration, MaxAcceleration = d.MaxAcceleration,
                            MinVelocity = d.MinVelocity, MaxVelocity = d.MaxVelocity,
                        };
                        try { l.MinCurrentLimit = d.MinCurrentLimit; l.MaxCurrentLimit = d.MaxCurrentLimit; } catch { /* no current limit */ }
                        return l;
                }
            }
            catch { }
            return null;
        }

        // Limits seen per hub serial and port, so the editor keeps them after the motor is closed
        private static readonly Dictionary<(int, int), MotorLimits> _seen = new Dictionary<(int, int), MotorLimits>();

        /// <summary>Remembers <paramref name="read"/> for this port, or returns what was seen there before (null if never).</summary>
        public static MotorLimits Remember(int serial, int hubPort, MotorLimits read)
        {
            lock (_seen)
            {
                if (read != null) _seen[(serial, hubPort)] = read;
                else _seen.TryGetValue((serial, hubPort), out read);
                return read;
            }
        }
    }

    /// <summary>
    /// The tuning of a motor's control loop as sliders (BL DC and DC motor editors). Each setting has a slider span that
    /// makes sense, hard limits for the number box, and its built-in default (a value left at the default is not saved).
    /// Settings in position units can follow the motor's position span (a DC motor's feedback curve).
    /// </summary>
    internal sealed class MotorTuningSliders
    {
        public struct Range
        {
            public string Prop;
            public double Min, Max, Step, HardMin, HardMax;
            /// <summary>Min / Max are fractions of the position span (see <see cref="SetPositionSpan"/>).</summary>
            public bool OfSpan;

            public Range(string prop, double min, double max, double step, double hardMin, double hardMax, bool ofSpan = false)
            {
                Prop = prop; Min = min; Max = max; Step = step; HardMin = hardMin; HardMax = hardMax; OfSpan = ofSpan;
            }
        }

        private readonly Range[] _ranges;
        private readonly MotorTuningOptions _defaults;
        private double _span = 1;

        public Dictionary<string, SettingSlider> Sliders { get; } = new Dictionary<string, SettingSlider>();

        /// <summary>Raised when any of the sliders changes.</summary>
        public event EventHandler Changed;

        public MotorTuningSliders(Range[] ranges, MotorTuningOptions defaults)
        {
            _ranges = ranges;
            _defaults = defaults;
        }

        public bool Has(string prop) => _ranges.Any(r => r.Prop == prop);

        /// <summary>Makes the slider for <paramref name="prop"/>.</summary>
        public SettingSlider Create(string prop)
        {
            var r = _ranges.First(x => x.Prop == prop);
            double def = DefaultOf(prop);
            double k = r.OfSpan ? _span : 1;
            var s = new SettingSlider(r.Min * k, r.Max * k, r.Step, def, r.HardMin, r.HardMax);
            s.ValueChanged += (o, e) => Changed?.Invoke(this, EventArgs.Empty);
            Sliders[prop] = s;
            return s;
        }

        private double DefaultOf(string prop)
        {
            var v = typeof(MotorTuningOptions).GetProperty(prop).GetValue(_defaults);
            return v == null ? 0 : Convert.ToDouble(v, CultureInfo.InvariantCulture);
        }

        /// <summary>The tuning on screen; values left at their default are null (not written to the config).</summary>
        public MotorTuningOptions Read(MotorTuningOptions into = null)
        {
            var opts = into ?? new MotorTuningOptions();
            foreach (var kv in Sliders)
            {
                var prop = typeof(MotorTuningOptions).GetProperty(kv.Key);
                double? v = kv.Value.ValueIfChanged;
                prop.SetValue(opts, v == null ? null : prop.PropertyType == typeof(int?) ? (object)(int)Math.Round(v.Value) : v.Value);
            }
            return opts;
        }

        /// <summary>Every slider back to its default and usual limits (a value loaded earlier may have widened them).</summary>
        public void Reset()
        {
            foreach (var r in _ranges)
            {
                if (!Sliders.TryGetValue(r.Prop, out var s)) continue;
                s.SetLimits(r.HardMin, r.HardMax);
                s.Value = s.Default;
            }
        }

        /// <summary>Shows saved tuning (null values: the default).</summary>
        public void Load(MotorTuningOptions opts)
        {
            Reset();
            if (opts == null) return;
            foreach (var kv in Sliders)
            {
                var val = typeof(MotorTuningOptions).GetProperty(kv.Key)?.GetValue(opts);
                if (val != null) LoadValue(kv.Value, Convert.ToDouble(val, CultureInfo.InvariantCulture));
            }
        }

        /// <summary>Fits the speed sliders (duty cycle) to what the controller accepts. Speeds are magnitudes: 0 and up.</summary>
        public void SetVelocityLimits(double min, double max)
        {
            min = Math.Max(0, min);
            max = Math.Max(min, max);
            foreach (var prop in new[] { "MaxVelocity", "MinVelocity" })
            {
                if (!Sliders.TryGetValue(prop, out var s)) continue;
                var r = _ranges.First(x => x.Prop == prop);
                s.SetLimits(min, max);
                s.SetRange(Math.Max(r.Min, min), Math.Min(r.Max, max));
            }
        }

        /// <summary>
        /// Scales the sliders in position units to the motor's position span (e.g. a DC motor's feedback mapped to
        /// 0–17): a deadband of 0.01 suits a 0–1 axis, not a 0–17 one. Values are kept.
        /// </summary>
        public void SetPositionSpan(double span)
        {
            if (!(span > 0) || double.IsInfinity(span)) span = 1;
            if (span == _span) return;
            _span = span;
            foreach (var r in _ranges.Where(x => x.OfSpan))
                if (Sliders.TryGetValue(r.Prop, out var s)) s.SetRange(r.Min * span, r.Max * span);
        }

        /// <summary>Shows a saved value; one beyond the usual limits widens what the box accepts, so saving keeps it.</summary>
        public static void LoadValue(SettingSlider s, double value)
        {
            if (value < s.HardMin || value > s.HardMax) s.SetLimits(Math.Min(s.HardMin, value), Math.Max(s.HardMax, value));
            s.Value = value;
        }
    }
}
