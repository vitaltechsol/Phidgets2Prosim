using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    /// <summary>
    /// A setting picked with a slider: [──────●──|────]  [ 0.80 ]  ↺
    /// The slider covers the range that makes sense; the number box takes an exact value anywhere within the hard limits
    /// (e.g. what the hardware accepts), the slider then rests at its end. The small mark on the track is the built-in
    /// default, ↺ goes back to it. A logarithmic slider suits a range that spans decades (an acceleration of 0.1–100).
    /// </summary>
    internal sealed class SettingSlider : UserControl
    {
        private readonly SliderTrack _track;
        private readonly ModernNumeric _box;
        private readonly Label _reset;
        private readonly bool _showReset;
        private double _value, _hardMin, _hardMax;
        private bool _sync;

        public event EventHandler ValueChanged;

        public SettingSlider(double min, double max, double step, double defaultValue,
            double? hardMin = null, double? hardMax = null, bool logarithmic = false, bool showReset = true, double? boxIncrement = null)
        {
            _showReset = showReset;
            Step = step;
            Default = defaultValue;
            BackColor = Theme.Card;
            Height = 28;
            Margin = new Padding(0);

            _track = new SliderTrack { Log = logarithmic, Step = step, Default = defaultValue, ShowDefault = showReset };
            _box = new ModernNumeric
            {
                DecimalPlaces = DecimalsOf(step), Increment = (decimal)(boxIncrement ?? step), TextAlign = HorizontalAlignment.Right,
                Font = Theme.Body, BorderStyle = BorderStyle.FixedSingle, Width = 76,
            };
            _reset = new Label
            {
                Text = "↺", Font = new Font("Segoe UI Symbol", 10F), AutoSize = false, Width = 22, TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.Hand, Visible = showReset,
            };

            SetRange(min, max);
            SetLimits(hardMin ?? Math.Min(min, defaultValue), hardMax ?? Math.Max(max, defaultValue));
            Set(defaultValue, raise: false);

            _track.ValueChanged += (s, e) => { if (!_sync) Set(_track.Value, raise: true); };
            _box.ValueChanged += (s, e) => { if (!_sync) Set((double)_box.Value, raise: true); };
            _reset.Click += (s, e) => { Set(Default, raise: true); _track.Focus(); };

            Controls.Add(_track);
            Controls.Add(_box);
            Controls.Add(_reset);
        }

        public double Step { get; private set; }

        /// <summary>Changes the step (and so the decimals shown), e.g. for a scale that changed. The value is rounded to it.</summary>
        public void SetStep(double step)
        {
            if (!(step > 0) || step == Step) return;
            Step = step;
            _track.Step = step;
            _sync = true;
            try { _box.DecimalPlaces = DecimalsOf(step); _box.Increment = (decimal)step; }
            finally { _sync = false; }
            SetLimits(_hardMin, _hardMax);   // re-rounded to the new decimals
            Set(_value, raise: true);
        }
        public double Default { get; }

        public double Value
        {
            get => _value;
            set => Set(value, raise: true);
        }

        /// <summary>Shows <paramref name="value"/> without raising <see cref="ValueChanged"/> (e.g. a test following the motor).</summary>
        public void SetQuietly(double value) => Set(value, raise: false);

        public bool IsDefault => Math.Abs(_value - Default) < Step / 2;

        /// <summary>The value, or null when it is the default (so a saved config only lists what was changed).</summary>
        public double? ValueIfChanged => IsDefault ? (double?)null : _value;

        /// <summary>
        /// The value, or <paramref name="saved"/> itself while the slider still shows it: a config value with more digits than the
        /// box has (or beyond the limits) is not changed by saving something else.
        /// </summary>
        public double ValueOr(double saved) => Shown(saved) == _value ? saved : _value;

        private double Shown(double v) => Math.Round(Math.Max(_hardMin, Math.Min(_hardMax, v)), _box.DecimalPlaces);

        /// <summary>The span of the slider itself.</summary>
        public void SetRange(double min, double max)
        {
            if (max <= min) max = min + Step;
            _track.Min = min;
            _track.Max = max;
            _track.Invalidate();
        }

        /// <summary>What the number box accepts (and the slider, where it reaches further). The value is kept inside.</summary>
        public void SetLimits(double hardMin, double hardMax)
        {
            if (hardMax < hardMin) hardMax = hardMin;
            _hardMin = hardMin;
            _hardMax = hardMax;
            _sync = true;
            try
            {
                _box.Minimum = (decimal)Math.Round(hardMin, _box.DecimalPlaces);
                _box.Maximum = (decimal)Math.Round(hardMax, _box.DecimalPlaces);
            }
            finally { _sync = false; }
            if (_track.Min < hardMin || _track.Max > hardMax) SetRange(Math.Max(_track.Min, hardMin), Math.Min(_track.Max, hardMax));
            if (_value < hardMin || _value > hardMax) Set(_value, raise: true);
        }

        public double RangeMin => _track.Min;
        public double RangeMax => _track.Max;
        public double HardMin => _hardMin;
        public double HardMax => _hardMax;

        private void Set(double v, bool raise)
        {
            if (double.IsNaN(v)) return;
            v = Shown(v);
            bool changed = v != _value;
            _value = v;
            _sync = true;
            try
            {
                _track.Value = v;
                decimal d = Math.Max(_box.Minimum, Math.Min(_box.Maximum, (decimal)v));
                if (_box.Value != d) _box.Value = d;
            }
            finally { _sync = false; }
            _track.Invalidate();
            _reset.ForeColor = IsDefault ? Theme.Disabled : Theme.Accent;
            _reset.Cursor = IsDefault ? Cursors.Default : Cursors.Hand;
            if (changed && raise) ValueChanged?.Invoke(this, EventArgs.Empty);
        }

        public void SetToolTip(ToolTip tip, string text)
        {
            if (tip == null) return;
            tip.SetToolTip(_track, text);
            tip.SetToolTip(_box, text);
            if (_showReset) tip.SetToolTip(_reset, $"Back to the default ({Format(Default)})");
        }

        public string Format(double v) => v.ToString("0." + new string('#', Math.Max(1, _box.DecimalPlaces)));

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (_track == null) return;   // (setting the size in the constructor lays out before the parts exist)
            int resetW = _reset.Width;   // (kept free without ↺ too, so the number boxes line up)
            int boxX = ClientSize.Width - resetW - _box.Width;
            _box.Location = new Point(boxX, (ClientSize.Height - _box.Height) / 2);
            _reset.SetBounds(ClientSize.Width - resetW, 0, resetW, ClientSize.Height);
            _track.SetBounds(0, 0, Math.Max(20, boxX - 10), ClientSize.Height);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            _track.Invalidate();
        }

        private static int DecimalsOf(double step)
        {
            int d = 0;
            while (d < 6 && Math.Abs(step * Math.Pow(10, d) - Math.Round(step * Math.Pow(10, d))) > 1e-9) d++;
            return d;
        }

        /// <summary>The drawn track: filled up to the thumb, a mark at the default; mouse and keyboard.</summary>
        private sealed class SliderTrack : Control
        {
            public double Min, Max = 1, Step = 0.01, Value, Default;
            public bool Log, ShowDefault = true;
            public event EventHandler ValueChanged;
            private bool _dragging;
            private const int Radius = 7;

            public SliderTrack()
            {
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                         ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
                TabStop = true;
                Cursor = Cursors.Hand;
            }

            private double Frac(double v)
            {
                if (Log && Min > 0)
                {
                    double lo = Math.Log(Min), hi = Math.Log(Max);
                    return Clamp01((Math.Log(Math.Max(v, 1e-12)) - lo) / (hi - lo));
                }
                return Clamp01((v - Min) / (Max - Min));
            }

            private double FromFrac(double f)
            {
                f = Clamp01(f);
                double v = Log && Min > 0 ? Math.Exp(Math.Log(Min) + f * (Math.Log(Max) - Math.Log(Min))) : Min + f * (Max - Min);
                if (Log) v = RoundSignificant(v, 2);   // 0.1, 0.25, 1.5, 12, 85: a few steps per decade
                return Math.Max(Min, Math.Min(Max, Math.Round(v / Step) * Step));
            }

            private static double RoundSignificant(double v, int digits)
            {
                if (v <= 0) return v;
                double scale = Math.Pow(10, Math.Floor(Math.Log10(v)) + 1 - digits);
                return Math.Round(v / scale) * scale;
            }

            private static double Clamp01(double f) => f < 0 ? 0 : (f > 1 ? 1 : f);

            private Rectangle Bar => new Rectangle(Radius + 2, Height / 2 - 2, Math.Max(1, Width - 2 * (Radius + 2)), 4);
            private int XOf(double v) => Bar.Left + (int)Math.Round(Frac(v) * Bar.Width);

            private void SetFromUser(double v)
            {
                if (v == Value) return;
                Value = v;
                Invalidate();
                ValueChanged?.Invoke(this, EventArgs.Empty);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.Clear(Theme.BackBehind(this));
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var bar = Bar;
                int x = XOf(Value);
                Color fill = Enabled ? Theme.Accent : Theme.Disabled;

                using (var p = Theme.Round(bar, 2)) using (var b = new SolidBrush(Theme.Border)) g.FillPath(b, p);
                if (x > bar.Left)
                    using (var p = Theme.Round(new Rectangle(bar.Left, bar.Top, x - bar.Left, bar.Height), 2))
                    using (var b = new SolidBrush(fill)) g.FillPath(b, p);

                if (ShowDefault && Default >= Min && Default <= Max)
                {
                    int dx = XOf(Default);
                    using (var pen = new Pen(Theme.Muted, 2)) g.DrawLine(pen, dx, bar.Top - 5, dx, bar.Bottom + 5);
                }

                var thumb = new Rectangle(x - Radius, Height / 2 - Radius, Radius * 2, Radius * 2);
                if (Focused)
                    using (var b = new SolidBrush(Theme.AccentSoft)) g.FillEllipse(b, Rectangle.Inflate(thumb, 3, 3));
                using (var b = new SolidBrush(Color.White)) g.FillEllipse(b, thumb);
                using (var pen = new Pen(fill, 2)) g.DrawEllipse(pen, thumb);
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) return;
                Focus();
                _dragging = true;
                Capture = true;
                SetFromUser(FromFrac((e.X - Bar.Left) / (double)Bar.Width));
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (_dragging) SetFromUser(FromFrac((e.X - Bar.Left) / (double)Bar.Width));
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                _dragging = false;
                Capture = false;
            }

            protected override bool IsInputKey(Keys keyData)
            {
                switch (keyData & Keys.KeyCode)
                {
                    case Keys.Left: case Keys.Right: case Keys.Up: case Keys.Down: return true;
                }
                return base.IsInputKey(keyData);
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                double f = Frac(Value);
                // Arrows: one step (1% of a logarithmic slider); Page Up/Down: a tenth of the slider
                double Nudge(int dir) => Log ? FromFrac(f + dir * 0.01) : Math.Max(Min, Math.Min(Max, Value + dir * Step));
                switch (e.KeyCode)
                {
                    case Keys.Left: case Keys.Down: SetFromUser(Nudge(-1)); break;
                    case Keys.Right: case Keys.Up: SetFromUser(Nudge(+1)); break;
                    case Keys.PageDown: SetFromUser(FromFrac(f - 0.1)); break;
                    case Keys.PageUp: SetFromUser(FromFrac(f + 0.1)); break;
                    case Keys.Home: SetFromUser(Min); break;
                    case Keys.End: SetFromUser(Max); break;
                    default: return;
                }
                e.Handled = true;
            }

            protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        }
    }
}
