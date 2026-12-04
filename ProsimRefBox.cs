using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    /// <summary>
    /// Text box for a ProSim DataRef name with auto-complete from <see cref="ProsimRefCatalog"/>.
    /// It is still a plain TextBox: type to filter (any part of the name matches), pick with the mouse or
    /// Up/Down + Enter/Tab, or just paste a name. Text that is not in the list is accepted as-is.
    /// Set <see cref="Prefixes"/> to limit the suggestions to the DataRefs a mapping can use.
    /// </summary>
    public class ProsimRefBox : ModernTextBox
    {
        private const int MaxItems = 100;
        private const int VisibleRows = 10;

        private readonly ListBox _list;
        private readonly ToolStripDropDown _drop;
        private readonly ToolStripControlHost _host;
        private List<ProsimRefInfo> _items = new List<ProsimRefInfo>();
        private bool _suppress;
        private bool _navigated; // the user picked an item with the arrow keys, so Enter/Tab should accept it

        /// <summary>Only DataRefs whose name starts with one of these are suggested (null/empty = all).</summary>
        public string[] Prefixes { get; set; }

        /// <summary>True: picking a suggestion inserts the name without its prefix (how most mappings are stored in config.yaml).
        /// False: the full DataRef name is inserted (motors).</summary>
        public bool OmitPrefix { get; set; }

        /// <summary>Raised when the user picks a suggestion from the list.</summary>
        public event Action<ProsimRefBox, ProsimRefInfo> RefPicked;

        public ProsimRefBox()
        {
            _list = new ListBox
            {
                BorderStyle = BorderStyle.FixedSingle, IntegralHeight = false, DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = 20, TabStop = false,
            };
            _list.DrawItem += DrawItem;
            _list.MouseDown += (s, e) =>
            {
                int i = _list.IndexFromPoint(e.Location);
                if (i >= 0) Commit(i);
            };
            _host = new ToolStripControlHost(_list) { Margin = Padding.Empty, Padding = Padding.Empty, AutoSize = false };
            _drop = new ToolStripDropDown { AutoClose = false, Padding = Padding.Empty, Margin = Padding.Empty };
            _drop.Items.Add(_host);
        }

        // ── Popup ────────────────────────────────────────────────────────────────

        private void RefreshPopup(bool showAll)
        {
            if (!IsHandleCreated || !ProsimRefCatalog.IsLoaded) { ClosePopup(); return; }
            string text = Text.Trim();
            if (text.Length == 0 && !showAll) { ClosePopup(); return; }

            _items = ProsimRefCatalog.Query(text, Prefixes, MaxItems);
            // already typed/pasted a complete name and nothing else matches: nothing to suggest
            if (_items.Count == 0 || (_items.Count == 1 && string.Equals(InsertValue(_items[0]), text, StringComparison.OrdinalIgnoreCase)))
            { ClosePopup(); return; }

            _list.Font = Font;
            _list.ItemHeight = Font.Height * 2 + 8; // name line + description line
            _list.BeginUpdate();
            _list.Items.Clear();
            foreach (var r in _items) _list.Items.Add(r);
            _list.SelectedIndex = -1;
            _list.EndUpdate();
            _navigated = false;

            int rows = Math.Min(_items.Count, VisibleRows);
            var size = new Size(Width, rows * _list.ItemHeight + 2);
            _list.Size = size;
            _host.Size = size;
            if (_drop.Visible) _drop.Size = size;
            else _drop.Show(this, new Point(0, Height));
        }

        private void ClosePopup()
        {
            _navigated = false;
            if (_drop.Visible) _drop.Close();
        }

        private void Commit(int index)
        {
            if (index < 0 || index >= _items.Count) return;
            _suppress = true;
            Text = InsertValue(_items[index]);
            SelectionStart = Text.Length;
            _suppress = false;
            RefPicked?.Invoke(this, _items[index]);
            ClosePopup();
            Focus();
        }

        private void DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _list.Items.Count) return;
            var r = (ProsimRefInfo)_list.Items[e.Index];
            bool sel = (e.State & DrawItemState.Selected) != 0;
            e.DrawBackground();
            var fore = sel ? SystemColors.HighlightText : SystemColors.WindowText;
            var grey = sel ? SystemColors.HighlightText : SystemColors.GrayText;
            var b = e.Bounds;
            int line = e.Font.Height + 2;
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            // line 1: name without the filter prefix (the full name is still what gets inserted); line 2: description
            TextRenderer.DrawText(e.Graphics, DisplayName(r), e.Font,
                new Rectangle(b.X + 2, b.Y + 2, b.Width - 6, line), fore, flags);
            if (!string.IsNullOrWhiteSpace(r.Description))
                TextRenderer.DrawText(e.Graphics, r.Description, e.Font,
                    new Rectangle(b.X + 2, b.Y + 2 + line, b.Width - 6, line), grey, flags);
        }

        private string InsertValue(ProsimRefInfo r) => OmitPrefix ? DisplayName(r) : r.Name;

        // Name shown in the list: the mapping's own prefix (e.g. system.switches.) is dropped as it is the same for every row.
        private string DisplayName(ProsimRefInfo r)
        {
            if (Prefixes != null)
                foreach (var p in Prefixes)
                    if (r.Name.StartsWith(p, StringComparison.OrdinalIgnoreCase) && r.Name.Length > p.Length)
                        return r.Name.Substring(p.Length);
            return r.Name;
        }

        // ── TextBox events ───────────────────────────────────────────────────────

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            if (!_suppress && Focused) RefreshPopup(false);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (Text.Length == 0 && !_drop.Visible) RefreshPopup(true); // click an empty box to browse
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            bool open = _drop.Visible;
            switch (e.KeyCode)
            {
                case Keys.Down:
                case Keys.Up:
                    if (!open) RefreshPopup(true);
                    if (_drop.Visible && _list.Items.Count > 0)
                    {
                        int i = _list.SelectedIndex + (e.KeyCode == Keys.Down ? 1 : -1);
                        _list.SelectedIndex = Math.Max(0, Math.Min(_list.Items.Count - 1, i));
                        _navigated = true;
                    }
                    e.Handled = e.SuppressKeyPress = true;
                    return;
                case Keys.Enter:
                case Keys.Tab:
                    if (open && _navigated && _list.SelectedIndex >= 0)
                    {
                        Commit(_list.SelectedIndex);
                        e.Handled = e.SuppressKeyPress = true;
                        return;
                    }
                    ClosePopup();
                    break;
                case Keys.Escape:
                    if (open) { ClosePopup(); e.Handled = e.SuppressKeyPress = true; return; }
                    break;
            }
            base.OnKeyDown(e);
        }

        protected override void OnLeave(EventArgs e) { ClosePopup(); base.OnLeave(e); }
        protected override void OnVisibleChanged(EventArgs e) { if (!Visible) ClosePopup(); base.OnVisibleChanged(e); }
        protected override void OnParentChanged(EventArgs e) { ClosePopup(); base.OnParentChanged(e); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _drop.Dispose(); _list.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
