using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    // Text boxes, number boxes and drop-downs that all share one border colour and a blue border while focused.
    // They behave exactly like the standard controls; only the painting differs.

    internal static class NativeBorder
    {
        public const int WM_PAINT = 0x000F;
        public const int WM_NCPAINT = 0x0085;
        public const int WM_ERASEBKGND = 0x0014;

        [DllImport("user32.dll")] public static extern IntPtr GetWindowDC(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        private const int EM_SETMARGINS = 0x00D3;
        private const int EC_LEFTMARGIN = 1, EC_RIGHTMARGIN = 2;

        /// <summary>Inner left/right padding of an edit control so the text does not touch the border.</summary>
        public static void SetTextMargins(IntPtr editHandle, int left, int right)
        {
            if (editHandle == IntPtr.Zero) return;
            SendMessage(editHandle, EM_SETMARGINS, (IntPtr)(EC_LEFTMARGIN | EC_RIGHTMARGIN), (IntPtr)((right << 16) | (left & 0xFFFF)));
        }

        public static Color ColorFor(bool focused, bool enabled) =>
            focused ? Theme.Accent : enabled ? Theme.BorderStrong : Theme.Border;

        public const int WM_PRINT = 0x0317;

        /// <summary>Same overlay, onto a device context handed to us by WM_PRINT (DrawToBitmap, screenshots).</summary>
        public static void DrawOverHdc(IntPtr hdc, Control c, Color color)
        {
            if (hdc == IntPtr.Zero) return;
            using (var g = Graphics.FromHdc(hdc))
            using (var pen = new Pen(color))
                g.DrawRectangle(pen, 0, 0, c.Width - 1, c.Height - 1);
        }

        /// <summary>Draws a 1px rectangle over the outermost pixels of the window (non-client border included).</summary>
        public static void DrawOverWindow(Control c, Color color)
        {
            if (!c.IsHandleCreated) return;
            IntPtr dc = GetWindowDC(c.Handle);
            if (dc == IntPtr.Zero) return;
            try
            {
                using (var g = Graphics.FromHdc(dc))
                using (var pen = new Pen(color))
                    g.DrawRectangle(pen, 0, 0, c.Width - 1, c.Height - 1);
            }
            finally { ReleaseDC(c.Handle, dc); }
        }
    }

    public class ModernTextBox : TextBox
    {
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            NativeBorder.SetTextMargins(Handle, 4, 4);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if ((m.Msg == NativeBorder.WM_NCPAINT || m.Msg == NativeBorder.WM_PAINT) && BorderStyle == BorderStyle.FixedSingle)
                NativeBorder.DrawOverWindow(this, NativeBorder.ColorFor(Focused, Enabled));
            else if (m.Msg == NativeBorder.WM_PRINT && BorderStyle == BorderStyle.FixedSingle)
                NativeBorder.DrawOverHdc(m.WParam, this, NativeBorder.ColorFor(Focused, Enabled));
        }

        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); if (BorderStyle == BorderStyle.FixedSingle) NativeBorder.DrawOverWindow(this, Theme.Accent); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); if (BorderStyle == BorderStyle.FixedSingle) NativeBorder.DrawOverWindow(this, NativeBorder.ColorFor(false, Enabled)); }
    }

    public class ModernNumeric : NumericUpDown
    {
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            foreach (Control child in Controls)               // the inner edit box of the up/down control
                if (child is TextBox) NativeBorder.SetTextMargins(child.Handle, 4, 2);
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if ((m.Msg == NativeBorder.WM_PAINT || m.Msg == NativeBorder.WM_NCPAINT) && BorderStyle == BorderStyle.FixedSingle)
                NativeBorder.DrawOverWindow(this, NativeBorder.ColorFor(ContainsFocus, Enabled));
            else if (m.Msg == NativeBorder.WM_PRINT && BorderStyle == BorderStyle.FixedSingle)
                NativeBorder.DrawOverHdc(m.WParam, this, NativeBorder.ColorFor(ContainsFocus, Enabled));
        }

        protected override void OnEnter(EventArgs e) { base.OnEnter(e); Invalidate(true); }
        protected override void OnLeave(EventArgs e) { base.OnLeave(e); Invalidate(true); }
    }

    /// <summary>Drop-down list drawn flat: white field, thin border, chevron. (Always a list: the text cannot be typed.)</summary>
    public class ModernComboBox : ComboBox
    {
        private bool _hover;

        public ModernComboBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            DropDownStyle = ComboBoxStyle.DropDownList;
            DrawMode = DrawMode.OwnerDrawFixed;
            ItemHeight = 17;            // closed height = 23, the same as the text boxes
            FlatStyle = FlatStyle.Flat;
            Font = Theme.Body;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeBorder.WM_ERASEBKGND) { m.Result = (IntPtr)1; return; }
            base.WndProc(ref m);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnDropDown(EventArgs e) { Invalidate(); base.OnDropDown(e); }
        protected override void OnDropDownClosed(EventArgs e) { Invalidate(); base.OnDropDownClosed(e); }
        protected override void OnSelectedIndexChanged(EventArgs e) { Invalidate(); base.OnSelectedIndexChanged(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var parentBack = Theme.BackBehind(this);
            g.Clear(Enabled ? Color.White : Theme.Hex(0xF1F5F9));

            Color border = !Enabled ? Theme.Border : (Focused || DroppedDown) ? Theme.Accent : _hover ? Theme.Disabled : Theme.BorderStrong;
            using (var pen = new Pen(border)) g.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);

            string text = SelectedIndex >= 0 ? GetItemText(SelectedItem) : (Text ?? "");
            var rect = new Rectangle(6, 0, Math.Max(0, Width - 28), Height);
            TextRenderer.DrawText(g, text, Font, rect, Enabled ? Theme.Ink : Theme.Disabled,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);

            // chevron
            int cx = Width - 14, cy = Height / 2;
            using (var pen = new Pen(Enabled ? Theme.Muted : Theme.Disabled, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
            {
                g.DrawLine(pen, cx - 3.5f, cy - 1.5f, cx, cy + 2f);
                g.DrawLine(pen, cx, cy + 2f, cx + 3.5f, cy - 1.5f);
            }
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index < 0) return;
            bool hot = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
            using (var br = new SolidBrush(hot ? Theme.AccentSoft : Color.White))
                e.Graphics.FillRectangle(br, e.Bounds);
            TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font,
                new Rectangle(e.Bounds.X + 4, e.Bounds.Y, e.Bounds.Width - 4, e.Bounds.Height), hot ? Theme.Hex(0x1E3A8A) : Theme.Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
    }
}

namespace Phidgets2Prosim
{
    internal class ChannelToggledEventArgs : EventArgs
    {
        public int Channel { get; set; }
        public bool Checked { get; set; }
        /// <summary>Set by a handler to undo the change.</summary>
        public bool Cancel { get; set; }
    }

    /// <summary>Channels 0-15 as two rows of eight check boxes: always fully visible, never scrolls.</summary>
    internal class ChannelPicker : TableLayoutPanel
    {
        private readonly CheckBox[] _boxes = new CheckBox[16];
        private bool _suppress;

        public event EventHandler<ChannelToggledEventArgs> Toggled;

        public ChannelPicker()
        {
            ColumnCount = 8; RowCount = 2; AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
            BackColor = Theme.Hex(0xF8FAFC);
            Padding = new Padding(8, 4, 8, 4);
            for (int c = 0; c < 8; c++) ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 12.5F));
            RowStyles.Add(new RowStyle(SizeType.AutoSize));
            RowStyles.Add(new RowStyle(SizeType.AutoSize));
            for (int ch = 0; ch < 16; ch++)
            {
                int channel = ch;
                var box = new CheckBox { Text = ch.ToString(), AutoSize = true, Font = Theme.Body, ForeColor = Theme.Text, Margin = new Padding(0, 3, 0, 3), UseMnemonic = false };
                box.CheckedChanged += (s, e) =>
                {
                    if (_suppress) return;
                    var args = new ChannelToggledEventArgs { Channel = channel, Checked = box.Checked };
                    Toggled?.Invoke(this, args);
                    if (args.Cancel) { _suppress = true; try { box.Checked = !box.Checked; } finally { _suppress = false; } }
                };
                _boxes[ch] = box;
                Controls.Add(box, ch % 8, ch / 8);
            }
        }

        public System.Collections.Generic.List<int> CheckedChannels
        {
            get
            {
                var l = new System.Collections.Generic.List<int>();
                for (int i = 0; i < 16; i++) if (_boxes[i].Checked) l.Add(i);
                return l;
            }
        }

        /// <summary>Sets one channel without raising <see cref="Toggled"/>.</summary>
        public void SetChecked(int channel, bool value)
        {
            if (channel < 0 || channel > 15) return;
            _suppress = true;
            try { _boxes[channel].Checked = value; } finally { _suppress = false; }
        }

        public void ClearAll() { for (int i = 0; i < 16; i++) SetChecked(i, false); }
    }
}
