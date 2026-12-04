using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    /// <summary>
    /// The layout every editor uses: "label | input   label | input" rows. Short fields are packed two per row,
    /// wide ones (<c>full: true</c>, e.g. ProSim refs) take the whole row, so forms stay short and look the same
    /// everywhere. Rows size themselves, hiding a field (and its label) closes the gap.
    /// </summary>
    internal class FormGrid : TableLayoutPanel
    {
        public const int LabelWidth = 124;
        public const int Label2Width = 116;

        private readonly ToolTip _tip;
        private readonly Dictionary<Control, Control> _labelOf = new Dictionary<Control, Control>();
        private int _rows;
        private int _open = -1; // row whose right-hand cell is still free (-1 = none)

        public FormGrid(ToolTip tip = null)
        {
            _tip = tip;
            Dock = DockStyle.Top;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            ColumnCount = 4;
            ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, LabelWidth));
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Label2Width));
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            Margin = new Padding(0);
            Padding = new Padding(0, 0, 0, 4);
        }

        // The panel around a grid sizes itself to the grid; when the grid grows later (a table gets more rows, a hint wraps)
        // that panel must follow, or the scroll area ends too early and the last row is cut off.
        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            FitParent();
        }

        protected override void OnParentChanged(EventArgs e)
        {
            base.OnParentChanged(e);
            FitParent();
        }

        // Editor panels are tagged "fit": they are exactly as tall as the grid inside them (see Form1.NewEditorPanel)
        private void FitParent()
        {
            var p = Parent;
            if (p != null && p.Tag is string s && s == "fit" && p.Height != Height) p.Height = Height;
        }

        private int NewRow()
        {
            RowCount = ++_rows;
            RowStyles.Add(new RowStyle(SizeType.AutoSize));
            return _rows - 1;
        }

        /// <summary>Starts a titled group. The next field begins a new row.</summary>
        public SectionHeader Section(string title)
        {
            var h = new SectionHeader(title);
            if (_rows == 0) h.Margin = new Padding(0, 0, 0, 2);
            int row = NewRow();
            Controls.Add(h, 0, row);
            SetColumnSpan(h, 4);
            _open = -1;
            return h;
        }

        /// <summary>Forces the next field onto a new row.</summary>
        public void Break() { _open = -1; }

        /// <summary>Adds "label | input". Compact fields share a row; <paramref name="full"/> spans all columns.</summary>
        public T Add<T>(string label, T input, string tip = null, bool full = false) where T : Control
        {
            int row, col;
            if (full || _open < 0)
            {
                row = NewRow(); col = 0;
                _open = full ? -1 : row;
            }
            else { row = _open; col = 2; _open = -1; }

            var lbl = new Label
            {
                Text = label ?? "", AutoSize = false, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                Font = Theme.Body, ForeColor = Theme.Text, AutoEllipsis = true, UseMnemonic = false,
                Margin = new Padding(0, 2, 6, 2), MinimumSize = new Size(0, 24),
            };
            Controls.Add(lbl, col, row);

            bool compactControl = input is CheckBox || input is Button;
            input.Dock = compactControl ? DockStyle.None : DockStyle.Fill;
            if (compactControl) input.Anchor = AnchorStyles.Left;
            input.Margin = new Padding(0, 2, col == 0 && !full ? 16 : 0, 2);
            Controls.Add(input, col + 1, row);
            if (full) SetColumnSpan(input, 3);

            _labelOf[input] = lbl;
            if (!string.IsNullOrEmpty(tip) && _tip != null) { _tip.SetToolTip(lbl, tip); _tip.SetToolTip(input, tip); }
            return input;
        }

        /// <summary>
        /// Adds a check box with no separate label. It takes the free half of the current row (or starts one);
        /// <paramref name="full"/> gives it the whole row for long captions.
        /// </summary>
        public T AddCheck<T>(T check, string tip = null, bool full = false) where T : CheckBox
        {
            int row, col;
            if (full || _open < 0)
            {
                row = NewRow(); col = 0;
                _open = full ? -1 : row;
            }
            else { row = _open; col = 2; _open = -1; }

            check.AutoSize = true;
            check.Anchor = AnchorStyles.Left;
            check.Margin = new Padding(0, 4, 8, 4);
            Controls.Add(check, col, row);
            SetColumnSpan(check, full ? 4 : 2);
            if (!string.IsNullOrEmpty(tip) && _tip != null) _tip.SetToolTip(check, tip);
            return check;
        }

        /// <summary>Adds a control that spans the whole row without a label (tables, curve editors, hints).</summary>
        public T AddFull<T>(T control, int topGap = 2, bool fill = true) where T : Control
        {
            int row = NewRow();
            _open = -1;
            control.Margin = new Padding(0, topGap, 0, 2);
            if (fill) control.Dock = DockStyle.Fill;
            Controls.Add(control, 0, row);
            SetColumnSpan(control, 4);
            return control;
        }

        /// <summary>Muted helper text under a field or section.</summary>
        public Label AddHint(string text)
        {
            var l = new Label
            {
                Text = text, AutoSize = true, MaximumSize = new Size(560, 0), Font = Theme.Small, ForeColor = Theme.Muted,
                UseMnemonic = false, Margin = new Padding(0, 2, 0, 2),
            };
            return AddFull(l, 2, false);
        }

        /// <summary>One "[▶ Test]  status text" row, the same in every editor that can test live.</summary>
        public void AddTestRow(Button button, Label status, string tip = null)
        {
            int row = NewRow();
            _open = -1;
            button.Anchor = AnchorStyles.Left;
            button.Margin = new Padding(0, 4, 0, 4);
            status.AutoSize = false; status.Dock = DockStyle.Fill; status.TextAlign = ContentAlignment.MiddleLeft;
            status.Margin = new Padding(8, 0, 0, 0);
            Controls.Add(button, 0, row);
            Controls.Add(status, 1, row);
            SetColumnSpan(status, 3);
            if (!string.IsNullOrEmpty(tip) && _tip != null) _tip.SetToolTip(button, tip);
        }

        /// <summary>Shows or hides a field together with its label (the row closes up when nothing in it is visible).</summary>
        public void SetVisible(Control input, bool visible)
        {
            input.Visible = visible;
            if (_labelOf.TryGetValue(input, out var lbl)) lbl.Visible = visible;
        }

        public Control LabelOf(Control input) => _labelOf.TryGetValue(input, out var l) ? l : null;
    }
}
