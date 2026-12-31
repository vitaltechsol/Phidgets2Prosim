using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    /// <summary>
    /// The scale of a gauge as a graph: ProSim's gauge value across; what drives the needle (a servo position, volts) up. Points are
    /// moved with their arrows, typed, or set from the live gauge value (<see cref="SetPoint"/>).
    /// There are always two at least: the first and the last give the gauge's range. What goes up has limits of its own.
    /// </summary>
    internal sealed class GaugeScaleEditor : UserControl
    {
        private const int HitRadius = 9;
        private static readonly Color Orange = Color.FromArgb(234, 88, 12);
        private static readonly Color Grid = Color.FromArgb(235, 237, 240);

        private readonly List<double> _xs = new List<double>(), _ys = new List<double>();
        private double _yMin = 0, _yMax = 180;
        private double _axisMin, _axisMax = 180;      // across; not moved while a point is dragged
        private double? _live, _output;
        private int _selected = -1, _drag = -1, _hover = -1;
        private readonly PointArrows _arrows = new PointArrows();     // of the selected point
        private bool _updating;
        private Rectangle _plot;

        private readonly Label _lblGauge, _lblOutput;
        private readonly ModernNumeric _nudX, _nudY;
        private readonly ModernButton _btnAdd, _btnRemove, _btnReset;

        /// <summary>The points were changed by the user or by <see cref="SetPoint"/> (not by <see cref="ShowPoints"/>).</summary>
        public event EventHandler PointsChanged;

        /// <summary>A point was picked or moved: its position, so a running test can go there.</summary>
        public event Action<double> PositionPicked;

        private readonly string _outputName, _emptyNote;

        private static readonly double[] DefaultEnds = { 0, 64 };
        private string _gauge;
        private double[] _marks;                      // of that gauge, when known
        // The ends of a new scale nobody chose: gone once Set point gave two marks (the gauge may only go from 0 to 1)
        private readonly HashSet<double> _spare = new HashSet<double>();

        /// <param name="outputName">What goes up: "Servo", "Volts".</param>
        /// <param name="emptyNote">Shown for a saved mapping without points: the gauge value itself is the position (dashed line).</param>
        public GaugeScaleEditor(string outputName, string emptyNote = null)
        {
            _outputName = outputName;
            _emptyNote = emptyNote;
            DoubleBuffered = true;
            SetStyle(ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
            TabStop = true;
            BackColor = Theme.Card;
            Font = Theme.Small;
            Size = new Size(385, 270);

            Label L(string text) => new Label { Text = text, AutoSize = true, ForeColor = Theme.Muted, Font = Theme.Small, UseMnemonic = false };
            ModernNumeric N(int decimals) => new ModernNumeric
                { Width = 72, DecimalPlaces = decimals, Minimum = -1000000, Maximum = 1000000, BorderStyle = BorderStyle.FixedSingle, Font = Theme.Small };
            ModernButton B(string text, int width) => new ModernButton { Text = text, Kind = ButtonKind.Secondary, Size = new Size(width, 24), Font = Theme.Small };
            _lblGauge = L("Gauge");
            _nudX = N(3);
            _lblOutput = L(outputName);
            _nudY = N(2);
            _btnAdd = B("+ Add", 54);
            _btnRemove = B("Remove", 62);
            _btnReset = B("Reset", 50);
            Controls.AddRange(new Control[] { _lblGauge, _nudX, _lblOutput, _nudY, _btnAdd, _btnRemove, _btnReset });

            _nudX.ValueChanged += (s, e) => { if (!_updating && Selected) { MoveX(_selected, (double)_nudX.Value); Changed(); } };
            _nudY.ValueChanged += (s, e) => { if (!_updating && Selected) { _ys[_selected] = Math.Max(_yMin, Math.Min(_yMax, (double)_nudY.Value)); Changed(); Pick(); } };
            _btnAdd.Click += (s, e) => AddInLargestGap();
            _btnRemove.Click += (s, e) => RemovePoint(_selected);
            _btnReset.Click += (s, e) => { StartNew(); PointsChanged?.Invoke(this, EventArgs.Empty); };
            Relayout();
            StartNew();
        }

        // ── Points ───────────────────────────────────────────────────────────────

        public double[] GaugeValues => _xs.ToArray();
        public double[] Positions => _ys.ToArray();
        public int Count => _xs.Count;
        /// <summary>The scale a new mapping starts with, not touched yet.</summary>
        public bool IsNew { get; private set; }
        private bool Selected => _selected >= 0 && _selected < _xs.Count;

        /// <summary>Shows a saved scale (null or empty: none), exactly as saved, and forgets the live values seen so far.</summary>
        public void ShowPoints(IList<double> gauge, IList<double> positions)
        {
            _xs.Clear();
            _ys.Clear();
            _spare.Clear();
            IsNew = false;
            if (gauge != null && positions != null)
                foreach (var p in gauge.Zip(positions, (x, y) => (x, y)).OrderBy(p => p.x)) { _xs.Add(p.x); _ys.Add(p.y); }
            _selected = _hover = _drag = -1;
            ForgetLive();
        }

        /// <summary>
        /// A new scale: points at the marks of the gauge, else two at its likely ends, spread evenly over the output's range. A start to
        /// adjust from; it follows the gauge and the output's range until it is edited.
        /// </summary>
        public void StartNew()
        {
            var at = _marks ?? DefaultEnds;
            double lo = at[0], span = at[at.Length - 1] - lo;
            _xs.Clear();
            _ys.Clear();
            _spare.Clear();
            _xs.AddRange(at);
            _ys.AddRange(at.Select(m => RoundY(_yMin + (m - lo) / span * (_yMax - _yMin))));
            if (_marks == null) _spare.UnionWith(at);
            _selected = _hover = _drag = -1;
            IsNew = true;
            Sync();
        }

        /// <summary>The gauge was picked: a new scale starts at its marks, when known. What was seen of another one is not its range.</summary>
        public void SetGauge(string name)
        {
            if (name == _gauge) return;
            _gauge = name;
            _marks = GaugeMarks.TryGet(name, out var marks) ? marks : null;
            ForgetLive();
            if (IsNew || (_xs.Count == 0 && _marks != null)) StartNew();
        }

        // Of a saved mapping without points: on the dashed line, so the output does not move for it
        private void AddEnds()
        {
            _xs.AddRange(new[] { _yMin, _yMax });
            _ys.AddRange(new[] { _yMin, _yMax });
        }

        /// <summary>The output's range (the graph's height). Points keep their positions.</summary>
        public void SetPositionRange(double min, double max)
        {
            if (!(min < max) || (min == _yMin && max == _yMax)) return;
            _yMin = min;
            _yMax = max;
            if (IsNew) StartNew(); else Sync();
        }

        /// <summary>
        /// Says that the needle is right for gauge value <paramref name="gauge"/> with the output at <paramref name="position"/>: moves the
        /// point that is there already (ProSim rarely stops on the exact value again), or adds one.
        /// </summary>
        public void SetPoint(double gauge, double position)
        {
            if (_xs.Count == 0)
            {
                AddEnds();
                _spare.UnionWith(_xs);
            }
            var set = _xs.Where(x => !_spare.Contains(x)).ToList();
            double near = set.Count > 1 ? (set[set.Count - 1] - set[0]) * 0.01 : 1e-3;
            int at = -1;
            for (int i = 0; i < _xs.Count; i++)
                if (Math.Abs(_xs[i] - gauge) <= (_spare.Contains(_xs[i]) ? 1e-3 : near) && (at < 0 || Math.Abs(_xs[i] - gauge) < Math.Abs(_xs[at] - gauge))) at = i;
            if (at < 0) at = Insert(Math.Round(gauge, 3), position);
            _ys[at] = position;
            double mark = _xs[at];
            _spare.Remove(mark);
            if (_xs.Count - _spare.Count >= 2)
            {
                for (int i = _xs.Count - 1; i >= 0; i--)
                    if (_spare.Contains(_xs[i])) { _xs.RemoveAt(i); _ys.RemoveAt(i); }
                _spare.Clear();
            }
            _selected = _xs.IndexOf(mark);
            _hover = -1;
            IsNew = false;
            Sync();
            PointsChanged?.Invoke(this, EventArgs.Empty);
        }

        private int Insert(double x, double y)
        {
            int at = _xs.FindIndex(v => v >= x);
            if (at < 0) at = _xs.Count;
            else if (_xs[at] == x) return at;
            _xs.Insert(at, x);
            _ys.Insert(at, y);
            return at;
        }

        public void RemovePoint(int i)
        {
            if (i < 0 || i >= _xs.Count || _xs.Count <= 2) return;     // the two ends stay
            _xs.RemoveAt(i);
            _ys.RemoveAt(i);
            _selected = _hover = -1;
            Changed();
        }

        // Without points: the two ends, which change nothing yet. Else halfway the widest gap, on the line.
        private void AddInLargestGap()
        {
            if (_xs.Count == 0)
            {
                AddEnds();
                _selected = 1;
            }
            else if (_xs.Count < 2)
            {
                double x = _xs.Count == 0 || _xs[0] > (_axisMin + _axisMax) / 2 ? _axisMin : _axisMax;
                _selected = Insert(RoundX(x), RoundY(x == _axisMin ? _yMin : _yMax));
            }
            else
            {
                int gap = Enumerable.Range(1, _xs.Count - 1).OrderByDescending(i => _xs[i] - _xs[i - 1]).First();
                double x = (_xs[gap - 1] + _xs[gap]) / 2;
                _selected = Insert(x, RoundY(Eval(x)));
            }
            Changed();
            Pick();
        }

        // Kept between its neighbours
        private void MoveX(int i, double x)
        {
            const double gap = 0.001;
            if (i > 0) x = Math.Max(x, _xs[i - 1] + gap);
            if (i < _xs.Count - 1) x = Math.Min(x, _xs[i + 1] - gap);
            _xs[i] = Math.Round(x, 6);
        }

        private void Pick() { if (Selected) PositionPicked?.Invoke(_ys[_selected]); }

        private void Changed()
        {
            _spare.Clear();     // edited by hand: every point is meant
            IsNew = false;
            Sync();
            PointsChanged?.Invoke(this, EventArgs.Empty);
        }

        private double Eval(double x) => Math.Max(_yMin, Math.Min(_yMax, VoltageInterpolator.Linear(x, _xs, _ys)));

        // ── Live values ──────────────────────────────────────────────────────────

        /// <summary>Lowest and highest gauge value received since the mapping was loaded; null before the first.</summary>
        public double? SeenMin { get; private set; }
        public double? SeenMax { get; private set; }

        /// <summary>The gauge's value in ProSim now; null hides the marker.</summary>
        public void SetLive(double? gauge)
        {
            if (gauge == _live) return;
            _live = gauge;
            if (gauge != null && (SeenMin == null || gauge < SeenMin || gauge > SeenMax))
            {
                SeenMin = Math.Min(gauge.Value, SeenMin ?? gauge.Value);
                SeenMax = Math.Max(gauge.Value, SeenMax ?? gauge.Value);
                Sync();   // the graph widens to show it
            }
            Invalidate();
        }

        public void ForgetLive()
        {
            SeenMin = SeenMax = _live = null;
            Sync();
        }

        /// <summary>Where a running test holds the output; null hides the line.</summary>
        public void SetOutput(double? position)
        {
            if (position == _output) return;
            _output = position;
            Invalidate();
        }

        // ── Layout ───────────────────────────────────────────────────────────────

        protected override void OnResize(EventArgs e) { base.OnResize(e); Relayout(); }

        private void Relayout()
        {
            if (_btnReset == null) return;
            _plot = new Rectangle(44, 8, Math.Max(40, Width - 44 - 14), Math.Max(60, Height - 8 - 20 - 34));
            int y = _plot.Bottom + 26, x = 0;
            void Place(Control c, int gap, int dy = 0) { c.Location = new Point(x, y + dy); x += (c is Label ? c.PreferredSize.Width : c.Width) + gap; }
            Place(_lblGauge, 2, 4);
            Place(_nudX, 6);
            Place(_lblOutput, 2, 4);
            Place(_nudY, 8);
            Place(_btnAdd, 4, -1);
            Place(_btnRemove, 4, -1);
            Place(_btnReset, 0, -1);
            Invalidate();
        }

        private void Sync()
        {
            if (_drag < 0) FitAxis();
            _updating = true;
            try
            {
                _nudX.Enabled = _nudY.Enabled = Selected;
                _btnRemove.Enabled = Selected && _xs.Count > 2;
                _nudX.Increment = (decimal)Math.Max(0.001, Step(_axisMax - _axisMin));
                _nudY.Increment = (decimal)Math.Max(0.01, Step(_yMax - _yMin));
                Show(_nudX, Selected ? _xs[_selected] : 0);
                Show(_nudY, Selected ? _ys[_selected] : 0);
            }
            finally { _updating = false; }
            Invalidate();
        }

        private static void Show(NumericUpDown nud, double v)
            => nud.Value = Math.Max(nud.Minimum, Math.Min(nud.Maximum, (decimal)Math.Round(Math.Max(-1e6, Math.Min(1e6, v)), nud.DecimalPlaces)));

        // Across: every point and every value seen, with some room to drag the end points outwards
        private void FitAxis()
        {
            var shown = new List<double>(_xs);
            if (SeenMin != null) { shown.Add(SeenMin.Value); shown.Add(SeenMax.Value); }
            if (shown.Count == 0) { _axisMin = _yMin; _axisMax = _yMax; return; }
            double lo = shown.Min(), hi = shown.Max(), room = hi > lo ? (hi - lo) * 0.08 : Math.Max(1, Math.Abs(lo) * 0.5);
            _axisMin = lo - room;
            _axisMax = hi + room;
        }

        // 1/1000 to 1/100 of the span, as a round number
        private static double Step(double span) => Form1.NiceStep(span) / 10;
        private static double RoundTo(double v, double step) => Math.Round(Math.Round(v / step) * step, 6);
        private double RoundX(double x) => RoundTo(x, Step(_axisMax - _axisMin));
        private double RoundY(double y) => RoundTo(y, Step(_yMax - _yMin));

        // ── Mouse ────────────────────────────────────────────────────────────────

        private float XToPx(double x) => (float)(_plot.Left + (x - _axisMin) / (_axisMax - _axisMin) * _plot.Width);
        private float YToPx(double y) => (float)(_plot.Bottom - (Math.Max(_yMin, Math.Min(_yMax, y)) - _yMin) / (_yMax - _yMin) * _plot.Height);
        private double PxToX(int px) => _axisMin + (Math.Max(_plot.Left, Math.Min(_plot.Right, px)) - _plot.Left) / (double)_plot.Width * (_axisMax - _axisMin);
        private double PxToY(int py) => _yMin + (_plot.Bottom - Math.Max(_plot.Top, Math.Min(_plot.Bottom, py))) / (double)_plot.Height * (_yMax - _yMin);

        private int HitPoint(Point p)
        {
            int best = -1;
            double bestD = HitRadius;
            for (int i = 0; i < _xs.Count; i++)
            {
                double dx = XToPx(_xs[i]) - p.X, dy = YToPx(_ys[i]) - p.Y, d = Math.Sqrt(dx * dx + dy * dy);
                if (d <= bestD) { bestD = d; best = i; }
            }
            return best;
        }

        private PointF PointPx(int i) => new PointF(XToPx(_xs[i]), YToPx(_ys[i]));
        private PointArrow ArrowAt(Point p) => Selected && HitPoint(p) < 0 ? PointArrows.At(p, PointPx(_selected), _plot) : PointArrow.None;

        // A click adds a point on the line (a single saved point has none: anywhere)
        private bool CanAddAt(Point p) => _plot.Contains(p) && (_xs.Count == 1 || Math.Abs(YToPx(Eval(PxToX(p.X))) - p.Y) <= 10);

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            int hit = HitPoint(e.Location);
            if (e.Button == MouseButtons.Right) { RemovePoint(hit); return; }
            if (e.Button != MouseButtons.Left) return;
            var arrow = ArrowAt(e.Location);
            if (arrow != PointArrow.None)
            {
                _drag = _selected;      // (the graph holds still from here)
                if (PointArrows.IsVertical(arrow)) _arrows.Grab(arrow, e.Location, _ys[_drag], _yMin, _yMax);
                else _arrows.Grab(arrow, e.Location, _xs[_drag], _axisMin, _axisMax);
                Sync();
                Pick();
                return;
            }
            // On a point: only selects it. On the line: a new point
            bool add = hit < 0 && CanAddAt(e.Location);
            if (add)
            {
                double x = RoundX(PxToX(e.X)), y = RoundY(PxToY(e.Y));
                if (_xs.Count == 0) AddEnds();
                hit = Insert(x, y);
            }
            _selected = hit;
            if (add) Changed(); else Sync();
            Pick();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_drag >= 0)
            {
                bool up = PointArrows.IsVertical(_arrows.Dragged);
                double v = _arrows.ValueAt(e.Location, _plot, up ? (Func<double, double>)RoundY : RoundX);
                if (v == (up ? _ys[_drag] : _xs[_drag])) return;
                if (up) _ys[_drag] = v; else MoveX(_drag, v);
                Changed();
                if (up) Pick();
                return;
            }
            int hit = HitPoint(e.Location);
            var arrow = ArrowAt(e.Location);
            Cursor = hit >= 0 ? Cursors.Hand : arrow != PointArrow.None ? PointArrows.CursorOf(arrow) : CanAddAt(e.Location) ? Cursors.Cross : Cursors.Default;
            if (hit != _hover || arrow != _arrows.Hot) { _hover = hit; _arrows.Hot = arrow; Invalidate(); }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _arrows.Release();
            if (_drag < 0) return;
            _drag = -1;
            Sync();
        }

        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (_hover >= 0 || _arrows.Hot != PointArrow.None) { _hover = -1; _arrows.Hot = PointArrow.None; Invalidate(); } }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Delete) RemovePoint(_selected);
        }

        // ── Painting ─────────────────────────────────────────────────────────────

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillRectangle(Brushes.White, _plot);
            using (var grid = new Pen(Grid))
            using (var text = new SolidBrush(Theme.Muted))
            using (var right = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center })
            using (var center = new StringFormat { Alignment = StringAlignment.Center })
            {
                for (int i = 0; i <= 4; i++)
                {
                    double yv = _yMin + (_yMax - _yMin) * i / 4;
                    float y = YToPx(yv);
                    g.DrawLine(grid, _plot.Left, y, _plot.Right, y);
                    g.DrawString(yv.ToString("0.##"), Font, text, new RectangleF(0, y - 8, _plot.Left - 4, 16), right);
                }
                // Across: the points themselves are what matters, so the marks are at their values (where there is room)
                float free = float.MinValue;
                foreach (double xv in _xs.Count > 0 ? (IEnumerable<double>)_xs : Enumerable.Range(0, 5).Select(i => _axisMin + (_axisMax - _axisMin) * i / 4))
                {
                    float x = XToPx(xv);
                    g.DrawLine(grid, x, _plot.Top, x, _plot.Bottom);
                    string s = xv.ToString("0.##");
                    float w = g.MeasureString(s, Font).Width;
                    if (x - w / 2 < free) continue;
                    g.DrawString(s, Font, text, new RectangleF(x - 40, _plot.Bottom + 3, 80, 16), center);
                    free = x + w / 2;
                }
            }
            using (var border = new Pen(Theme.Border)) g.DrawRectangle(border, _plot);

            var clip = g.Save();
            g.SetClip(_plot);
            var line = new List<PointF> { new PointF(_plot.Left, YToPx(Eval(_axisMin))) };
            if (_xs.Count > 0) line.AddRange(_xs.Select((x, i) => new PointF(XToPx(x), YToPx(_ys[i]))));
            else line.AddRange(new[] { _yMin, _yMax }.Where(v => v > _axisMin && v < _axisMax).Select(v => new PointF(XToPx(v), YToPx(v))));
            line.Add(new PointF(_plot.Right, YToPx(Eval(_axisMax))));
            using (var pen = new Pen(_xs.Count >= 2 ? Theme.Accent : Theme.Disabled, 2.5f) { LineJoin = LineJoin.Round, DashStyle = _xs.Count >= 2 ? DashStyle.Solid : DashStyle.Dash })
                g.DrawLines(pen, line.ToArray());

            using (var output = new Pen(Theme.Success, 1.5f) { DashStyle = DashStyle.Dash })
                if (_output != null) g.DrawLine(output, _plot.Left, YToPx(_output.Value), _plot.Right, YToPx(_output.Value));
            if (_live != null)
                using (var pen = new Pen(Orange, 1.5f) { DashStyle = DashStyle.Dash })
                    g.DrawLine(pen, XToPx(_live.Value), _plot.Top, XToPx(_live.Value), _plot.Bottom);
            g.Restore(clip);

            if (Selected) _arrows.Draw(g, PointPx(_selected), _plot);
            for (int i = 0; i < _xs.Count; i++)
            {
                bool hot = i == _hover || i == _drag || i == _selected;
                float r = hot ? 7 : 6, x = XToPx(_xs[i]), y = YToPx(_ys[i]);
                using (var b = new SolidBrush(i == _selected ? Theme.Accent : Color.White)) g.FillEllipse(b, x - r, y - r, r * 2, r * 2);
                using (var pen = new Pen(Theme.Accent, 2f)) g.DrawEllipse(pen, x - r, y - r, r * 2, r * 2);
            }

            int shown = _drag >= 0 ? _drag : _hover >= 0 ? _hover : _selected;
            string note = shown >= 0 && shown < _xs.Count ? $"Gauge {_xs[shown]:0.###}  →  {_outputName.ToLowerInvariant()} {_ys[shown]:0.##}"
                : _xs.Count == 0 ? _emptyNote
                : _xs.Count == 1 ? "Add at least one more point." : null;
            if (note != null)
                using (var text = new SolidBrush(Theme.Muted)) g.DrawString(note, Font, text, _plot.Left + 6, _plot.Top + 4);
        }
    }
}
