using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    /// <summary>
    /// The one place that defines how the app looks: palette, fonts and the small set of custom controls
    /// (buttons, cards, section headers, stat chips) every page is built from.
    /// </summary>
    internal static class Theme
    {
        public static Color Hex(int rgb) => Color.FromArgb((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255);

        // ── Palette ───────────────────────────────────────────────────────────────
        public static readonly Color Page         = Hex(0xF1F5F9);
        public static readonly Color Card         = Color.White;
        public static readonly Color Border       = Hex(0xE2E8F0);
        public static readonly Color BorderStrong = Hex(0xCBD5E1);
        public static readonly Color Ink          = Hex(0x0F172A);   // headings
        public static readonly Color Text         = Hex(0x334155);   // body / labels
        public static readonly Color Muted        = Hex(0x64748B);   // hints, secondary text
        public static readonly Color Disabled     = Hex(0x94A3B8);

        public static readonly Color Accent       = Hex(0x2563EB);
        public static readonly Color AccentHover  = Hex(0x1D4ED8);
        public static readonly Color AccentDark   = Hex(0x1E40AF);
        public static readonly Color AccentSoft   = Hex(0xDBEAFE);

        public static readonly Color Success      = Hex(0x059669);
        public static readonly Color SuccessHover = Hex(0x047857);
        public static readonly Color SuccessDark  = Hex(0x065F46);
        public static readonly Color SuccessSoft  = Hex(0xECFDF5);
        public static readonly Color SuccessBorder= Hex(0xA7F3D0);

        public static readonly Color Danger       = Hex(0xDC2626);
        public static readonly Color DangerHover  = Hex(0xB91C1C);
        public static readonly Color DangerDark   = Hex(0x991B1B);
        public static readonly Color DangerSoft   = Hex(0xFEF2F2);
        public static readonly Color DangerBorder = Hex(0xFCA5A5);

        public static readonly Color Warning      = Hex(0xD97706);

        public static readonly Color Sidebar       = Hex(0x0F172A);
        public static readonly Color SidebarHover  = Hex(0x1E293B);
        public static readonly Color SidebarActive = Hex(0x1E293B);
        public static readonly Color SidebarText   = Hex(0x94A3B8);

        // ── Fonts (shared instances: never dispose) ───────────────────────────────
        public static readonly Font Body     = new Font("Segoe UI", 9F);
        public static readonly Font Small    = new Font("Segoe UI", 8.25F);
        public static readonly Font Semibold = new Font("Segoe UI Semibold", 9F);
        public static readonly Font Title    = new Font("Segoe UI Semibold", 11F);
        public static readonly Font Mono     = new Font("Consolas", 9F);

        // Rounded-rectangle outline for a rectangle given as (0, 0, Width - 1, Height - 1)
        public static GraphicsPath Round(Rectangle r, int radius)
        {
            var p = new GraphicsPath();
            if (radius <= 0) { p.AddRectangle(r); return p; }
            int d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>The colour visible behind a control (first opaque ancestor), so rounded edges blend in.</summary>
        public static Color BackBehind(Control c)
        {
            for (var p = c.Parent; p != null; p = p.Parent)
                if (p.BackColor.A == 255) return p.BackColor;
            return Page;
        }

        // ── Shared styling ────────────────────────────────────────────────────────

        /// <summary>One look for every input in the tree: same font, flat dropdowns, thin borders.</summary>
        public static void StyleInputs(Control root)
        {
            foreach (Control c in root.Controls)
            {
                switch (c)
                {
                    case ModernButton _:
                        break;
                    case ComboBox cbo:
                        cbo.Font = Body;
                        cbo.FlatStyle = FlatStyle.Flat;
                        cbo.BackColor = Color.White;
                        break;
                    case NumericUpDown nud:
                        nud.Font = Body;
                        nud.BorderStyle = BorderStyle.FixedSingle;
                        break;
                    case TextBox tb when tb.Name != "txtLog":
                        tb.Font = Body;
                        if (tb.BorderStyle != BorderStyle.None) tb.BorderStyle = BorderStyle.FixedSingle;
                        break;
                    case CheckBox chk:
                        chk.Font = Body;
                        chk.ForeColor = Text;
                        break;
                    case DataGridView dgv when !(dgv.Tag is string s && s == "themed"):
                        StyleGrid(dgv);
                        break;
                }
                if (c.HasChildren) StyleInputs(c);
            }
        }

        /// <summary>Light, borderless grid used by every table in the app.</summary>
        public static void StyleGrid(DataGridView g)
        {
            g.BorderStyle = BorderStyle.None;
            g.BackgroundColor = Color.White;
            g.GridColor = Hex(0xEEF1F5);
            g.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            g.RowHeadersVisible = false;
            g.EnableHeadersVisualStyles = false;
            g.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            g.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            g.ColumnHeadersHeight = 26;
            g.Font = Body;
            g.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = Hex(0xF8FAFC), ForeColor = Muted, Font = new Font("Segoe UI Semibold", 8.25F),
                SelectionBackColor = Hex(0xF8FAFC), SelectionForeColor = Muted, Padding = new Padding(6, 0, 0, 0),
            };
            g.DefaultCellStyle = new DataGridViewCellStyle
            {
                BackColor = Color.White, ForeColor = Hex(0x1E293B), Padding = new Padding(6, 0, 0, 0),
                SelectionBackColor = AccentSoft, SelectionForeColor = Hex(0x1E3A8A),
            };
            g.RowTemplate.Height = 24;
        }

        /// <summary>Marks the active button of a strip of <see cref="ModernButton"/> tabs / nav items.</summary>
        public static void Select(Control strip, Control active)
        {
            foreach (Control c in strip.Controls)
                if (c is ModernButton b) b.Selected = ReferenceEquals(b, active);
        }

        /// <summary>
        /// The footer every editor ends with: destructive action on the left, the view's main action on the right.
        /// </summary>
        public static TableLayoutPanel ActionBar(Control left, Control right)
        {
            var bar = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = new Padding(0), Padding = new Padding(0, 10, 0, 0),
            };
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bar.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            if (left != null) { left.Anchor = AnchorStyles.Left; left.Margin = new Padding(0); bar.Controls.Add(left, 0, 0); }
            if (right != null) { right.Anchor = AnchorStyles.Right; right.Margin = new Padding(0); bar.Controls.Add(right, 2, 0); }
            bar.Paint += (s, e) => { using (var pen = new Pen(Border)) e.Graphics.DrawLine(pen, 0, 0, bar.Width, 0); };
            return bar;
        }

        /// <summary>Shows <paramref name="text"/> in <paramref name="label"/> for a few seconds ("✓ Saved").</summary>
        public static void Flash(Label label, string text, Color color)
        {
            if (label == null || label.IsDisposed) return;
            label.Text = text;
            label.ForeColor = color;
            var t = new Timer { Interval = 3500 };
            t.Tick += (s, e) =>
            {
                t.Stop(); t.Dispose();
                if (!label.IsDisposed && label.Text == text) label.Text = "";
            };
            t.Start();
        }

        /// <summary>Standard page frame: same padding and background on every page.</summary>
        public static void StylePage(Panel page)
        {
            page.Dock = DockStyle.Fill;
            page.BackColor = Page;
            page.Padding = new Padding(20, 16, 20, 16);
            page.AutoScroll = true;
        }
    }

    internal enum ButtonKind
    {
        /// <summary>Main action of a view (Save, Add, Connect).</summary>
        Primary,
        /// <summary>Everything else (New, Scan, Clear).</summary>
        Secondary,
        /// <summary>Start of a test.</summary>
        Success,
        /// <summary>Destructive action (Delete, Disconnect): outlined until hovered.</summary>
        Danger,
        /// <summary>A running test's Stop button.</summary>
        DangerSolid,
        /// <summary>Text tab with an underline when selected.</summary>
        Tab,
        /// <summary>Sidebar navigation item.</summary>
        Nav,
        /// <summary>Small button on the sidebar (ProSim Shortcuts): lights up while held, or while Selected (a toggle that is on).</summary>
        Shortcut,
    }

    /// <summary>Flat rounded button; <see cref="Kind"/> picks the colours so all views look the same.</summary>
    internal class ModernButton : Button
    {
        private ButtonKind _kind = ButtonKind.Secondary;
        private bool _selected, _hover, _down;

        public ModernButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            UseVisualStyleBackColor = false;
            Font = Theme.Semibold;
            Cursor = Cursors.Hand;
            Size = new Size(96, 30);
        }

        public ButtonKind Kind { get => _kind; set { _kind = value; Invalidate(); } }
        public bool Selected { get => _selected; set { if (_selected == value) return; _selected = value; Invalidate(); } }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { _hover = _down = false; Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs pe)
        {
            var g = pe.Graphics;
            g.Clear(Theme.BackBehind(this));
            g.SmoothingMode = SmoothingMode.AntiAlias;

            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill = Color.Empty, border = Color.Empty, fore = Theme.Text;
            int radius = 6;

            switch (_kind)
            {
                case ButtonKind.Primary:
                    fill = border = _down ? Theme.AccentDark : _hover ? Theme.AccentHover : Theme.Accent; fore = Color.White; break;
                case ButtonKind.Success:
                    fill = border = _down ? Theme.SuccessDark : _hover ? Theme.SuccessHover : Theme.Success; fore = Color.White; break;
                case ButtonKind.DangerSolid:
                    fill = border = _down ? Theme.DangerDark : _hover ? Theme.DangerHover : Theme.Danger; fore = Color.White; break;
                case ButtonKind.Danger:
                    fill = _hover || _down ? Theme.DangerSoft : Color.White;
                    border = _hover || _down ? Theme.Danger : Theme.DangerBorder;
                    fore = Theme.Danger; break;
                case ButtonKind.Tab:
                    radius = 0;
                    fore = _selected ? Theme.Accent : _hover ? Theme.Ink : Theme.Muted; break;
                case ButtonKind.Nav:
                    radius = 0;
                    fill = _selected || _down ? Theme.SidebarActive : _hover ? Theme.SidebarHover : Theme.Sidebar;
                    fore = _selected ? Color.White : _hover ? Hex(0xE2E8F0) : Theme.SidebarText; break;
                case ButtonKind.Shortcut:
                    radius = 4;
                    fill = _selected && _hover && !_down ? Theme.AccentHover : _down || _selected ? Theme.Accent : _hover ? Hex(0x334155) : Theme.SidebarHover;
                    border = _down || _selected ? Theme.Accent : Hex(0x334155);
                    fore = _down || _selected || _hover ? Color.White : Hex(0xE2E8F0); break;
                default: // Secondary
                    fill = _down ? Theme.Hex(0xF1F5F9) : _hover ? Theme.Hex(0xF8FAFC) : Color.White;
                    border = _hover ? Theme.Disabled : Theme.BorderStrong;
                    fore = Theme.Text; break;
            }

            if (!Enabled)
            {
                fore = Theme.Disabled;
                if (_kind == ButtonKind.Shortcut) { fore = Hex(0x475569); fill = Theme.Sidebar; border = Theme.SidebarHover; }
                else if (_kind != ButtonKind.Tab && _kind != ButtonKind.Nav) { fill = Theme.Hex(0xF1F5F9); border = Theme.Border; }
            }

            if (!fill.IsEmpty)
                using (var path = Theme.Round(rect, radius))
                using (var br = new SolidBrush(fill))
                    g.FillPath(br, path);
            if (!border.IsEmpty)
                using (var path = Theme.Round(rect, radius))
                using (var pen = new Pen(border))
                    g.DrawPath(pen, path);

            if (_kind == ButtonKind.Tab && _selected)
                using (var br = new SolidBrush(Theme.Accent))
                    g.FillRectangle(br, 0, Height - 3, Width, 3);
            if (_kind == ButtonKind.Nav && _selected)
                using (var br = new SolidBrush(Theme.Accent))
                    g.FillRectangle(br, 0, 6, 3, Height - 12);

            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            var textRect = new Rectangle(Padding.Left, 0, Width - Padding.Horizontal, Height);
            if (_kind == ButtonKind.Nav) { flags |= TextFormatFlags.Left; textRect = new Rectangle(20, 0, Width - 24, Height); }
            else flags |= TextFormatFlags.HorizontalCenter;
            TextRenderer.DrawText(g, Text, Font, textRect, fore, flags);

            if (Focused && ShowFocusCues && _kind != ButtonKind.Nav)
                using (var path = Theme.Round(new Rectangle(1, 1, Width - 3, Height - 3), Math.Max(0, radius - 1)))
                using (var pen = new Pen(Color.FromArgb(120, Theme.Accent)) { DashStyle = DashStyle.Dot })
                    g.DrawPath(pen, path);
        }

        private static Color Hex(int rgb) => Theme.Hex(rgb);
    }

    /// <summary>The tab strip above the editors: a row of Tab buttons with a hairline underneath.</summary>
    internal class TabStrip : FlowLayoutPanel
    {
        public TabStrip()
        {
            DoubleBuffered = true;
            FlowDirection = FlowDirection.LeftToRight;
            WrapContents = true;
            Padding = new Padding(0);
            Margin = new Padding(0, 0, 0, 10);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (var pen = new Pen(Theme.BorderStrong))
                e.Graphics.DrawLine(pen, 0, Height - 1, Width, Height - 1);
        }

        public ModernButton AddTab(string text, object tag)
        {
            // sized from the text (not AutoSize): a fixed height keeps the strip's row height predictable
            int w = TextRenderer.MeasureText(text, Theme.Semibold, new Size(int.MaxValue, 32), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
            var b = new ModernButton
            {
                Text = text, Tag = tag, Kind = ButtonKind.Tab, Size = new Size(w + 26, 32), Margin = new Padding(0, 0, 2, 0),
            };
            Controls.Add(b);
            return b;
        }
    }

    /// <summary>A table drawn off screen first: without that each cell goes to the screen by itself, which is slow while the window is resized.</summary>
    internal class BufferedGrid : DataGridView
    {
        public BufferedGrid() { DoubleBuffered = true; }
    }

    /// <summary>A white rounded panel with a hairline border: the container every view's content sits in.</summary>
    internal class Card : Panel
    {
        public Card()
        {
            DoubleBuffered = true;
            BackColor = Color.White;
            Padding = new Padding(16);
            SetStyle(ControlStyles.ResizeRedraw, true);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.BackBehind(this));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = Theme.Round(r, 8))
            using (var br = new SolidBrush(BackColor))
            using (var pen = new Pen(Theme.Border))
            {
                g.FillPath(br, path);
                g.DrawPath(pen, path);
            }
        }
    }

    /// <summary>Small caps heading with a hairline: groups the fields of a form.</summary>
    internal class SectionHeader : Control
    {
        public SectionHeader(string text)
        {
            Text = text;
            Height = 22;
            Dock = DockStyle.Fill;
            Margin = new Padding(0, 10, 0, 2);
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = new Font("Segoe UI Semibold", 8F);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.BackBehind(this));
            string t = (Text ?? "").ToUpperInvariant();
            var sz = TextRenderer.MeasureText(e.Graphics, t, Font, new Size(int.MaxValue, Height), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(e.Graphics, t, Font, new Point(0, (Height - sz.Height) / 2), Theme.Accent, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            using (var pen = new Pen(Theme.Border))
                e.Graphics.DrawLine(pen, sz.Width + 8, Height / 2, Width, Height / 2);
        }
    }

    /// <summary>
    /// A section header that folds: a chevron, the title and a hairline. Clicking it (or Space / Enter when focused)
    /// flips <see cref="Expanded"/>; the owner shows or hides the fields it governs on <see cref="ExpandedChanged"/>.
    /// </summary>
    internal class FoldHeader : Control
    {
        private bool _expanded, _hover;

        public event EventHandler ExpandedChanged;

        public FoldHeader(string text)
        {
            Text = text;
            Height = 24;
            Dock = DockStyle.Fill;
            Margin = new Padding(0, 10, 0, 2);
            Cursor = Cursors.Hand;
            TabStop = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                   | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Font = new Font("Segoe UI Semibold", 8F);
        }

        public bool Expanded
        {
            get => _expanded;
            set
            {
                if (_expanded == value) return;
                _expanded = value;
                Invalidate();
                ExpandedChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        protected override void OnClick(EventArgs e) { base.OnClick(e); Focus(); Expanded = !Expanded; }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { Expanded = !Expanded; e.Handled = true; }
        }

        protected override bool IsInputKey(Keys keyData) => keyData == Keys.Enter || keyData == Keys.Space || base.IsInputKey(keyData);

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.BackBehind(this));
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Color fore = _hover ? Theme.AccentHover : Theme.Accent;

            // chevron: pointing right when folded, down when open
            float cx = 5, cy = Height / 2f, s = 3.5f;
            using (var pen = new Pen(fore, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(pen, _expanded
                    ? new[] { new PointF(cx - s, cy - s / 2), new PointF(cx, cy + s / 2), new PointF(cx + s, cy - s / 2) }
                    : new[] { new PointF(cx - s / 2, cy - s), new PointF(cx + s / 2, cy), new PointF(cx - s / 2, cy + s) });
            g.SmoothingMode = SmoothingMode.None;

            const int textX = 16;
            string t = (Text ?? "").ToUpperInvariant();
            var sz = TextRenderer.MeasureText(g, t, Font, new Size(int.MaxValue, Height), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            var textPos = new Point(textX, (Height - sz.Height) / 2);
            TextRenderer.DrawText(g, t, Font, textPos, fore, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g, new Rectangle(textX - 2, textPos.Y - 1, sz.Width + 4, sz.Height + 2));
            using (var pen = new Pen(Theme.Border))
                g.DrawLine(pen, textX + sz.Width + 8, Height / 2, Width, Height / 2);
        }
    }
}
