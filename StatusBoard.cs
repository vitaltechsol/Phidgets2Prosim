using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    /// <summary>
    /// The dashboard's status view: an overall banner, one tile per mapping type ("58 / 60 running") and one card per hub
    /// (reachable or not, its motors and voltage outputs one by one, and whatever on it is not detected).
    /// Painted in one pass that also measures, so the 1 s refresh never flickers; it sets its own height (host it in a
    /// scrolling panel).
    /// </summary>
    internal sealed class StatusBoard : Control
    {
        private StatusSnapshot _snap;
        private readonly List<KeyValuePair<Rectangle, string>> _hits = new List<KeyValuePair<Rectangle, string>>();

        private static readonly Font HeadlineFont = new Font("Segoe UI Semibold", 13F);
        private static readonly Font CountFont    = new Font("Segoe UI Semibold", 15F);
        private static readonly Font HubFont      = new Font("Segoe UI Semibold", 10.5F);
        private static readonly Font CapsFont     = new Font("Segoe UI Semibold", 8F);

        private const TextFormatFlags Line = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
        private const TextFormatFlags Wrap = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.WordBreak;

        private const int MaxProblemLines = 8;

        /// <summary>A device-type tile was clicked: "category:&lt;name&gt;". (Hub card headers open / close the card.)</summary>
        public event Action<string> Navigate;

        public StatusBoard()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Theme.Body;
            Height = 120;
        }

        public void SetSnapshot(StatusSnapshot snapshot)
        {
            // Called every second: measuring and drawing only when something it shows changed
            string print = snapshot?.Fingerprint();
            bool same = _snap != null && print == _fingerprint;
            _snap = snapshot;
            _fingerprint = print;
            if (same) return;
            UpdateHeight();
            Invalidate();
        }

        private string _fingerprint;

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            UpdateHeight();
        }

        private bool _measuring;
        private void UpdateHeight()
        {
            if (_measuring || Width <= 0) return;
            _measuring = true;
            try
            {
                using (var bmp = new Bitmap(1, 1))
                using (var g = Graphics.FromImage(bmp))
                {
                    int h = Render(g, false);
                    if (Height != h) Height = h;
                }
            }
            finally { _measuring = false; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.BackBehind(this));
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            Render(e.Graphics, true);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Cursor = HitAt(e.Location) != null ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            var target = HitAt(e.Location);
            if (target == null) return;
            if (target.StartsWith("hub:")) ToggleHub(int.Parse(target.Substring(4)));
            else Navigate?.Invoke(target);
        }

        private string HitAt(Point p)
        {
            foreach (var h in _hits) if (h.Key.Contains(p)) return h.Value;
            return null;
        }

        // ── Colours per state ─────────────────────────────────────────────────────

        // Per state: text / icon colour, soft fill, border
        private static readonly Dictionary<Health, Color[]> Palette = new Dictionary<Health, Color[]>
        {
            [Health.Ok]       = new[] { Theme.Success,  Theme.SuccessSoft,      Theme.SuccessBorder },
            [Health.Failed]   = new[] { Theme.Danger,   Theme.DangerSoft,       Theme.DangerBorder },
            [Health.Warning]  = new[] { Theme.Warning,  Theme.Hex(0xFFFBEB),    Theme.Hex(0xFCD34D) },
            [Health.Starting] = new[] { Theme.Accent,   Theme.Hex(0xEFF6FF),    Theme.Hex(0x93C5FD) },
            [Health.Waiting]  = new[] { Theme.Muted,    Theme.Hex(0xF8FAFC),    Theme.Border },
            [Health.Off]      = new[] { Theme.Disabled, Theme.Hex(0xF8FAFC),    Theme.Border },
        };

        private static Color Fore(Health h) => Palette[h][0];
        private static Color Soft(Health h) => Palette[h][1];
        private static Color Edge(Health h) => Palette[h][2];

        private static string DeviceStateText(Health h)
        {
            switch (h)
            {
                case Health.Ok:       return "Running";
                case Health.Failed:   return "Not detected";
                case Health.Starting: return "Starting…";
                case Health.Waiting:  return "Waits for " + SimName.Current;
                default:              return "";
            }
        }

        // ── Layout + paint (draw = false only measures) ───────────────────────────

        private int Render(Graphics g, bool draw)
        {
            _hits.Clear();
            int w = Width;
            int y = 0;

            if (_snap == null)
            {
                if (draw) TextRenderer.DrawText(g, "Loading status…", Theme.Body, new Rectangle(0, 8, w, 20), Theme.Muted, Line);
                return 40;
            }

            y = Banner(g, draw, y, w) + 18;

            if (_snap.Categories.Count > 0)
            {
                y = Section(g, draw, "Devices by type", y, w);
                y = Tiles(g, draw, y, w) + 18;
            }

            if (_snap.Hubs.Count > 0)
            {
                y = Section(g, draw, "Hubs", y, w);
                foreach (var hub in _snap.Hubs)
                    y = HubCard(g, draw, hub, y, w) + 6;
            }
            return y + 4;
        }

        private int Banner(Graphics g, bool draw, int top, int w)
        {
            const int pad = 18, icon = 40;
            int textX = pad + icon + 16;
            int textW = Math.Max(40, w - textX - pad);

            int y = top + pad;
            int headH = Measure(g, _snap.Headline, HeadlineFont, textW);
            var headRect = new Rectangle(textX, y, textW, headH);
            y += headH + 4;

            var detailRects = new List<Rectangle>();
            foreach (var d in _snap.Details)
            {
                int dh = Measure(g, d, Theme.Body, textW);
                detailRects.Add(new Rectangle(textX, y, textW, dh));
                y += dh + 3;
            }
            int bottom = Math.Max(y, top + pad + icon) + pad - 3;

            if (draw)
            {
                var card = new Rectangle(0, top, w - 1, bottom - top);
                using (var path = Theme.Round(card, 10))
                using (var br = new SolidBrush(Soft(_snap.Overall)))
                using (var pen = new Pen(Edge(_snap.Overall)))
                {
                    g.FillPath(br, path);
                    g.DrawPath(pen, path);
                }
                StatusIcon(g, new Rectangle(pad, top + pad, icon, icon), _snap.Overall);
                TextRenderer.DrawText(g, _snap.Headline, HeadlineFont, headRect, Theme.Ink, Wrap);
                for (int i = 0; i < detailRects.Count; i++)
                    TextRenderer.DrawText(g, _snap.Details[i], Theme.Body, detailRects[i], Theme.Text, Wrap);
            }
            return bottom;
        }

        private int Section(Graphics g, bool draw, string title, int top, int w)
        {
            if (draw)
            {
                string t = title.ToUpperInvariant();
                var sz = TextRenderer.MeasureText(g, t, CapsFont, new Size(int.MaxValue, 20), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                TextRenderer.DrawText(g, t, CapsFont, new Point(0, top + 4), Theme.Muted, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                using (var pen = new Pen(Theme.Border))
                    g.DrawLine(pen, sz.Width + 10, top + 4 + sz.Height / 2, w, top + 4 + sz.Height / 2);
            }
            return top + 28;
        }

        private int Tiles(Graphics g, bool draw, int top, int w)
        {
            const int minW = 150, h = 76, gap = 10;
            int cols = Math.Max(1, (w + gap) / (minW + gap));
            int count = _snap.Categories.Count;
            int tileW = count >= cols ? (w - (cols - 1) * gap) / cols : minW + 20;

            for (int i = 0; i < count; i++)
            {
                var c = _snap.Categories[i];
                var r = new Rectangle((i % cols) * (tileW + gap), top + (i / cols) * (h + gap), tileW - 1, h);
                _hits.Add(new KeyValuePair<Rectangle, string>(r, "category:" + c.Category));
                if (!draw) continue;

                using (var path = Theme.Round(r, 8))
                using (var br = new SolidBrush(Color.White))
                using (var pen = new Pen(c.Health == Health.Ok ? Theme.Border : Edge(c.Health)))
                {
                    g.FillPath(br, path);
                    g.DrawPath(pen, path);
                }
                using (var br = new SolidBrush(Fore(c.Health)))
                    g.FillRectangle(br, r.X + 1, r.Y + 10, 3, r.Height - 20);

                TextRenderer.DrawText(g, c.Category, Theme.Small, new Rectangle(r.X + 14, r.Y + 9, r.Width - 22, 16), Theme.Muted, Line);

                string big = c.Running.ToString();
                string of = " / " + c.Total;
                var bigSz = TextRenderer.MeasureText(g, big, CountFont, new Size(int.MaxValue, 30), TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, big, CountFont, new Point(r.X + 14, r.Y + 25), Fore(c.Health), TextFormatFlags.NoPadding);
                TextRenderer.DrawText(g, of, Theme.Semibold, new Point(r.X + 14 + bigSz.Width + 1, r.Y + 25 + bigSz.Height - 19), Theme.Muted, TextFormatFlags.NoPadding);

                string hint = c.Failed > 0 ? c.Failed + " not detected"
                            : c.Starting > 0 ? "Starting…"
                            : c.Waiting > 0 ? "Waits for " + SimName.Current
                            : "All running";
                TextRenderer.DrawText(g, hint, Theme.Small, new Rectangle(r.X + 14, r.Bottom - 22, r.Width - 22, 16), Fore(c.Health), Line);
            }
            int rows = (count + cols - 1) / cols;
            return top + rows * (h + gap) - gap;
        }

        // ── Hub cards: one compact header row; the details open on click (and by themselves when the hub has a problem) ──

        private const int HubHeaderH = 42;

        // The user's open/closed choice per hub serial, with whether the hub had a problem at the time. The choice is kept
        // until that changes, so a hub that breaks later opens itself again.
        private readonly Dictionary<int, KeyValuePair<bool, bool>> _userExpanded = new Dictionary<int, KeyValuePair<bool, bool>>();

        private static bool HasProblem(HubStatus h) => h.Health == Health.Failed || h.Health == Health.Warning;

        private static bool HasDetails(HubStatus h) =>
            h.Categories.Count > 0 || h.Drives.Count > 0 || h.Problems.Count > 0 || !string.IsNullOrEmpty(h.Hint);

        private bool IsExpanded(HubStatus h)
        {
            if (!HasDetails(h)) return false;
            bool problem = HasProblem(h);
            return _userExpanded.TryGetValue(h.Serial, out var choice) && choice.Value == problem ? choice.Key : problem;
        }

        private void ToggleHub(int serial)
        {
            var hub = _snap?.Hubs.FirstOrDefault(h => h.Serial == serial);
            if (hub == null || !HasDetails(hub)) return;
            _userExpanded[serial] = new KeyValuePair<bool, bool>(!IsExpanded(hub), HasProblem(hub));
            UpdateHeight();
            Invalidate();
        }

        private int HubCard(Graphics g, bool draw, HubStatus hub, int top, int w)
        {
            const int pad = 14;
            const TextFormatFlags measure = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
            bool expandable = HasDetails(hub);
            bool expanded = IsExpanded(hub);
            int nameX = pad + 28;
            int bodyW = w - nameX - pad;

            // ── Header: icon  name  serial ........ 8 of 11 running  [badge]  ⌄ ──
            var iconRect = new Rectangle(pad, top + (HubHeaderH - 18) / 2, 18, 18);
            var chevron = new Rectangle(w - pad - 10, top + HubHeaderH / 2 - 5, 10, 10);
            int right = expandable ? chevron.X - 12 : w - pad;

            string badge = hub.StateText ?? "";
            int badgeW = TextRenderer.MeasureText(g, badge, Theme.Small, new Size(int.MaxValue, 22), measure).Width + 18;
            var badgeRect = new Rectangle(right - badgeW, top + (HubHeaderH - 22) / 2, badgeW, 22);

            string summary = hub.Total == 0 ? "No mappings"
                           : hub.Health == Health.Starting ? $"{hub.Checked} of {hub.Total} checked"
                           : $"{hub.Running} of {hub.Total} running";
            int summaryW = TextRenderer.MeasureText(g, summary, Theme.Small, new Size(int.MaxValue, 20), measure).Width + 2;
            var summaryRect = new Rectangle(badgeRect.X - 12 - summaryW, top, summaryW, HubHeaderH);

            string serial = hub.Serial > 0 ? "Serial " + hub.Serial : "";
            int serialW = serial == "" ? 0 : TextRenderer.MeasureText(g, serial, Theme.Small, new Size(int.MaxValue, 20), measure).Width + 2;
            int room = Math.Max(30, summaryRect.X - 16 - nameX);
            int nameW = Math.Min(TextRenderer.MeasureText(g, hub.Name, HubFont, new Size(int.MaxValue, 24), measure).Width + 2, room);
            bool showSerial = serialW > 0 && nameW + 8 + serialW <= room;

            int y = top + HubHeaderH;

            // ── Details (only when open) ──
            Rectangle hintRect = Rectangle.Empty, moreRect = Rectangle.Empty;
            var chips = new List<Tuple<Rectangle, string, Health>>();
            var lines = new List<Tuple<Rectangle, DeviceLine>>();
            var subheads = new List<Tuple<Point, string, Color>>();
            if (expanded)
            {
                y += 8;
                if (!string.IsNullOrEmpty(hub.Hint))
                {
                    int hh = Measure(g, hub.Hint, Theme.Small, bodyW);
                    hintRect = new Rectangle(nameX, y, bodyW, hh);
                    y += hh + 6;
                }

                if (hub.Categories.Count > 0)
                {
                    int x = nameX;
                    foreach (var c in hub.Categories)
                    {
                        string text = $"{c.Category}  {c.Running}/{c.Total}";
                        int cw = TextRenderer.MeasureText(g, text, Theme.Small, new Size(int.MaxValue, 20), measure).Width + 18;
                        if (x + cw > w - pad && x > nameX) { x = nameX; y += 26; }
                        chips.Add(Tuple.Create(new Rectangle(x, y, cw, 22), text, c.Health));
                        x += cw + 6;
                    }
                    y += 22;
                }

                void Group(string title, Color color, IEnumerable<DeviceLine> items)
                {
                    y += 8;
                    subheads.Add(Tuple.Create(new Point(nameX, y), title, color));
                    y += 16;
                    foreach (var d in items) { lines.Add(Tuple.Create(new Rectangle(nameX, y, bodyW, 20), d)); y += 20; }
                }
                if (hub.Drives.Count > 0) Group("MOTORS & GAUGES", Theme.Muted, hub.Drives);
                if (hub.Problems.Count > 0) Group("NOT DETECTED", Theme.Danger, hub.Problems.Take(MaxProblemLines));
                if (hub.Problems.Count > MaxProblemLines)
                {
                    moreRect = new Rectangle(nameX + 22, y + 1, bodyW - 22, 18);
                    y += 20;
                }
                y += 10;
            }

            int bottom = y;
            if (expandable) _hits.Add(new KeyValuePair<Rectangle, string>(new Rectangle(0, top, w, HubHeaderH), "hub:" + hub.Serial));
            if (!draw) return bottom;

            var card = new Rectangle(0, top, w - 1, bottom - top - 1);
            using (var path = Theme.Round(card, 8))
            using (var br = new SolidBrush(Color.White))
            using (var pen = new Pen(HasProblem(hub) ? Edge(hub.Health) : Theme.Border))
            {
                g.FillPath(br, path);
                g.DrawPath(pen, path);
            }

            StatusIcon(g, iconRect, hub.Health);
            var headerFlags = Line | TextFormatFlags.VerticalCenter;
            TextRenderer.DrawText(g, hub.Name, HubFont, new Rectangle(nameX, top, nameW, HubHeaderH), Theme.Ink, headerFlags);
            if (showSerial)
                TextRenderer.DrawText(g, serial, Theme.Small, new Rectangle(nameX + nameW + 8, top + 1, serialW, HubHeaderH), Theme.Muted, headerFlags);
            TextRenderer.DrawText(g, summary, Theme.Small, summaryRect, hub.Running < hub.Total && HasProblem(hub) ? Fore(hub.Health) : Theme.Muted, headerFlags);
            Pill(g, badgeRect, badge, hub.Health, Theme.Small);
            if (expandable) Chevron(g, chevron, expanded);

            if (!expanded) return bottom;

            using (var pen = new Pen(Theme.Border))
                g.DrawLine(pen, pad, top + HubHeaderH, w - pad, top + HubHeaderH);
            if (hintRect != Rectangle.Empty)
                TextRenderer.DrawText(g, hub.Hint, Theme.Small, hintRect, Fore(hub.Health == Health.Ok ? Health.Waiting : hub.Health), Wrap);
            foreach (var chip in chips)
                Pill(g, chip.Item1, chip.Item2, chip.Item3, Theme.Small);
            foreach (var s in subheads)
                TextRenderer.DrawText(g, s.Item2, CapsFont, s.Item1, s.Item3, measure);
            foreach (var l in lines) DeviceRow(g, l.Item1, l.Item2);
            if (moreRect != Rectangle.Empty)
                TextRenderer.DrawText(g, $"+ {hub.Problems.Count - MaxProblemLines} more. Open I/O Mappings or the Console log for the full list.",
                    Theme.Small, moreRect, Theme.Muted, Line);
            return bottom;
        }

        // ⌄ when closed, ⌃ when open
        private static void Chevron(Graphics g, Rectangle r, bool open)
        {
            float midY = r.Y + r.Height / 2f, h = r.Height * 0.3f;
            using (var pen = new Pen(Theme.Muted, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(pen, open
                    ? new[] { new PointF(r.X, midY + h), new PointF(r.X + r.Width / 2f, midY - h), new PointF(r.Right, midY + h) }
                    : new[] { new PointF(r.X, midY - h), new PointF(r.X + r.Width / 2f, midY + h), new PointF(r.Right, midY - h) });
        }

        private static void DeviceRow(Graphics g, Rectangle r, DeviceLine d)
        {
            StatusIcon(g, new Rectangle(r.X, r.Y + (r.Height - 14) / 2, 14, 14), d.Health);
            string state = DeviceStateText(d.Health);
            var stateSz = TextRenderer.MeasureText(g, state, Theme.Small, new Size(int.MaxValue, 20), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            int stateX = r.Right - stateSz.Width;

            string where = d.HubPort < 0 ? "USB" : "port " + d.HubPort;
            if (d.Channel.HasValue) where += " · ch " + d.Channel.Value;
            string kind = DeviceCategories.Singular(d.Category);

            int x = r.X + 22;
            var kindSz = TextRenderer.MeasureText(g, kind, Theme.Semibold, new Size(int.MaxValue, 20), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, kind, Theme.Semibold, new Rectangle(x, r.Y, kindSz.Width + 2, r.Height), Theme.Ink, Line | TextFormatFlags.VerticalCenter);
            x += kindSz.Width + 8;
            var whereSz = TextRenderer.MeasureText(g, where, Theme.Small, new Size(int.MaxValue, 20), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, where, Theme.Small, new Rectangle(x, r.Y, whereSz.Width + 2, r.Height), Theme.Muted, Line | TextFormatFlags.VerticalCenter);
            x += whereSz.Width + 10;
            TextRenderer.DrawText(g, d.Name ?? "", Theme.Body, new Rectangle(x, r.Y, Math.Max(0, stateX - x - 12), r.Height), Theme.Text, Line | TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g, state, Theme.Small, new Rectangle(stateX, r.Y, stateSz.Width + 2, r.Height), Fore(d.Health), Line | TextFormatFlags.VerticalCenter);
        }

        private static void Pill(Graphics g, Rectangle r, string text, Health h, Font font = null)
        {
            font = font ?? Theme.Semibold;
            using (var path = Theme.Round(new Rectangle(r.X, r.Y, r.Width - 1, r.Height - 1), r.Height / 2))
            using (var br = new SolidBrush(Soft(h)))
            using (var pen = new Pen(Edge(h)))
            {
                g.FillPath(br, path);
                g.DrawPath(pen, path);
            }
            TextRenderer.DrawText(g, text, font, r, Fore(h),
                TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }

        /// <summary>A filled circle with a white glyph: ✓ running, ✕ failed, ! warning, … starting, ‖ waiting, – off.</summary>
        internal static void StatusIcon(Graphics g, Rectangle r, Health h)
        {
            var old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var br = new SolidBrush(Fore(h))) g.FillEllipse(br, r);

            float s = r.Width;
            float cx = r.X + s / 2f, cy = r.Y + s / 2f;
            using (var pen = new Pen(Color.White, Math.Max(1.6f, s / 9f)) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
            using (var white = new SolidBrush(Color.White))
            {
                switch (h)
                {
                    case Health.Ok:
                        g.DrawLines(pen, new[] { new PointF(cx - s * 0.22f, cy + s * 0.01f), new PointF(cx - s * 0.06f, cy + s * 0.17f), new PointF(cx + s * 0.23f, cy - s * 0.15f) });
                        break;
                    case Health.Failed:
                        g.DrawLine(pen, cx - s * 0.17f, cy - s * 0.17f, cx + s * 0.17f, cy + s * 0.17f);
                        g.DrawLine(pen, cx + s * 0.17f, cy - s * 0.17f, cx - s * 0.17f, cy + s * 0.17f);
                        break;
                    case Health.Warning:
                        g.DrawLine(pen, cx, cy - s * 0.22f, cx, cy + s * 0.04f);
                        float d = s * 0.13f;
                        g.FillEllipse(white, cx - d / 2, cy + s * 0.15f, d, d);
                        break;
                    case Health.Starting:
                        float dot = s * 0.13f;
                        for (int i = -1; i <= 1; i++)
                            g.FillEllipse(white, cx + i * s * 0.22f - dot / 2, cy - dot / 2, dot, dot);
                        break;
                    case Health.Waiting:
                        g.DrawLine(pen, cx - s * 0.09f, cy - s * 0.15f, cx - s * 0.09f, cy + s * 0.15f);
                        g.DrawLine(pen, cx + s * 0.09f, cy - s * 0.15f, cx + s * 0.09f, cy + s * 0.15f);
                        break;
                    default:
                        g.DrawLine(pen, cx - s * 0.17f, cy, cx + s * 0.17f, cy);
                        break;
                }
            }
            g.SmoothingMode = old;
        }

        private static int Measure(Graphics g, string text, Font font, int width)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            return TextRenderer.MeasureText(g, text, font, new Size(Math.Max(1, width), int.MaxValue), Wrap).Height;
        }
    }
}
