using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    /// <summary>
    /// The mapping list on the Devices page, shown as a grid (Hub / Pt / Ch / DataRef).
    /// Sorted by DataRef name by default; clicking the Hub header sorts by hub, port, then channel.
    /// Exposes the small part of the ListBox API the page code uses (Items, SelectedItem, SelectedIndex,
    /// ClearSelected, IndexFromPoint, SelectedIndexChanged) so it is a drop-in replacement.
    /// Row text comes from <see cref="DeviceListItem.Label"/> split on tabs: hub, port, channel, value
    /// (a label without tabs is shown whole in the last column).
    /// </summary>
    internal class DeviceGridList : DataGridView
    {
        private readonly List<DeviceListItem> _items = new List<DeviceListItem>();
        private bool _suppress;
        private int _lastIndex = -1;
        private SortMode _sort = SortMode.Ref;   // default: alphabetical by ProSim ref

        private enum SortMode { Ref, Hub }
        private const int ColHub = 0, ColPort = 1, ColCh = 2, ColRef = 3;

        public event EventHandler SelectedIndexChanged;
        public ItemCollection Items { get; }

        public DeviceGridList()
        {
            Items = new ItemCollection(this);

            AllowUserToAddRows = false;
            AllowUserToDeleteRows = false;
            AllowUserToResizeRows = false;
            AllowUserToOrderColumns = false;
            ReadOnly = true;
            MultiSelect = false;
            SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            Theme.StyleGrid(this);          // same look as every other table
            Tag = "themed";                 // (so Theme.StyleInputs leaves these compact sizes alone)
            ColumnHeadersHeight = 24;
            RowTemplate.Height = 24;
            AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None;
            ScrollBars = ScrollBars.Vertical;
            ShowCellToolTips = true;

            AddColumn("Hub", 54, false);
            AddColumn("Port", 16, false);       // "Port", abbreviated; values are 0-5 or "USB"
            AddColumn("Channel", 24, false);
            AddColumn("Reference", 0, true);

            // Tight padding for the short columns (the theme's default is 6px on the left)
            foreach (int i in new[] { ColPort, ColCh })
            {
                var tight = new Padding(3, 0, 0, 0);
                Columns[i].MinimumWidth = 20;
                Columns[i].DefaultCellStyle.Padding = tight;
                Columns[i].HeaderCell.Style = new DataGridViewCellStyle(ColumnHeadersDefaultCellStyle) { Padding = tight };
            }

            // Click Hub to sort by hub, port, channel; click DataRef to sort alphabetically by ref name
            Columns[ColHub].SortMode = DataGridViewColumnSortMode.Programmatic;
            Columns[ColRef].SortMode = DataGridViewColumnSortMode.Programmatic;
            UpdateSortGlyphs();
            ColumnHeaderMouseClick += (s, e) =>
            {
                if (e.ColumnIndex == ColHub) SetSort(SortMode.Hub);
                else if (e.ColumnIndex == ColRef) SetSort(SortMode.Ref);
            };

            SelectionChanged += (s, e) => RaiseIfChanged();
        }

        private void SetSort(SortMode mode)
        {
            if (mode == _sort) return;
            _sort = mode;
            UpdateSortGlyphs();

            // Rebuild the rows in the new order, keeping the same entry selected
            var selected = SelectedItem as DeviceListItem;
            _suppress = true;
            try
            {
                var sorted = _items.OrderBy(i => i, Comparer<DeviceListItem>.Create(Compare)).ToList();   // OrderBy is stable
                _items.Clear(); Rows.Clear();
                foreach (var item in sorted) InsertRow(_items.Count, item);
                ClearSelection(); CurrentCell = null;
                if (selected != null)
                {
                    int i = _items.IndexOf(selected);
                    if (i >= 0) { Rows[i].Selected = true; CurrentCell = Rows[i].Cells[Columns.Count - 1]; }
                }
            }
            finally { _suppress = false; }
            _lastIndex = SelectedIndex;
        }

        private void UpdateSortGlyphs()
        {
            Columns[ColHub].HeaderCell.SortGlyphDirection = _sort == SortMode.Hub ? SortOrder.Ascending : SortOrder.None;
            Columns[ColRef].HeaderCell.SortGlyphDirection = _sort == SortMode.Ref ? SortOrder.Ascending : SortOrder.None;
        }

        private static string[] CellsOf(DeviceListItem item)
        {
            var parts = (item.Label ?? "").Split('\t');
            return parts.Length >= 4 ? parts : new[] { "", "", "", item.Label ?? "" };
        }

        // Hub is a serial ("?" = unknown), port is 0-5 or "USB", channel may be blank: all compared numerically
        private static int Num(string text, int fallback) => int.TryParse(text, out int n) ? n : fallback;

        private int Compare(DeviceListItem a, DeviceListItem b)
        {
            var x = CellsOf(a); var y = CellsOf(b);
            int c = 0;
            if (_sort == SortMode.Ref) c = string.Compare(x[ColRef], y[ColRef], StringComparison.OrdinalIgnoreCase);
            if (c == 0) c = Num(x[ColHub], 0).CompareTo(Num(y[ColHub], 0));
            if (c == 0) c = Num(x[ColPort], -1).CompareTo(Num(y[ColPort], -1));
            if (c == 0) c = Num(x[ColCh], -1).CompareTo(Num(y[ColCh], -1));
            if (c == 0 && _sort == SortMode.Hub) c = string.Compare(x[ColRef], y[ColRef], StringComparison.OrdinalIgnoreCase);
            return c;
        }

        private void InsertRow(int at, DeviceListItem item)
        {
            var cells = CellsOf(item);
            _items.Insert(at, item);
            Rows.Insert(at, cells[0], cells[1], cells[2], cells[3]);
            Rows[at].Cells[ColRef].ToolTipText = cells[3];   // long DataRefs are cut off in the narrow column
            StyleRow(at);
        }

        // ── Rows whose device is not detected ─────────────────────────────────────

        private Func<DeviceListItem, bool> _isFailed;

        private static readonly DataGridViewCellStyle FailedStyle = new DataGridViewCellStyle
        {
            BackColor = Theme.Hex(0xFEE2E2),
            ForeColor = Theme.Danger,
            SelectionBackColor = Theme.Hex(0xFECACA),
            SelectionForeColor = Theme.DangerDark,
        };

        /// <summary>
        /// Shows in red the rows for which <paramref name="isFailed"/> is true (their device is not detected), the others
        /// normally. Cheap to call every second: only rows whose state changed are restyled. Kept for rows added later.
        /// </summary>
        public void ShowFailed(Func<DeviceListItem, bool> isFailed)
        {
            _isFailed = isFailed;
            for (int i = 0; i < _items.Count && i < Rows.Count; i++) StyleRow(i);
        }

        // ── Rows without a reference for the aircraft in use ──────────────────────

        private Func<DeviceListItem, bool> _isUnmapped;
        private string _aircraft;

        /// <summary>Marks the DataRef of the rows for which <paramref name="isUnmapped"/> is true: it still needs a reference for <paramref name="aircraft"/>.</summary>
        public void ShowUnmapped(Func<DeviceListItem, bool> isUnmapped, string aircraft)
        {
            _isUnmapped = isUnmapped;
            _aircraft = aircraft;   // (drawn by the ShowFailed that follows)
        }

        private void StyleRow(int i)
        {
            bool failed = false, unmapped = false;
            try { failed = _isFailed != null && _isFailed(_items[i]); } catch { }
            try { unmapped = _isUnmapped != null && _isUnmapped(_items[i]); } catch { }
            var row = Rows[i];
            string state = failed + "|" + (unmapped ? _aircraft : "");
            if (Equals(row.Tag, state)) return;
            row.Tag = state;
            row.Cells[ColRef].Style = unmapped && !failed ? new DataGridViewCellStyle { ForeColor = Theme.Warning, SelectionForeColor = Theme.Warning } : new DataGridViewCellStyle();
            row.DefaultCellStyle = failed ? FailedStyle : new DataGridViewCellStyle();   // empty: back to the grid's style
            string dataRef = CellsOf(_items[i])[ColRef];
            row.Cells[ColRef].ToolTipText = dataRef + (failed ? "\nNot detected: see the Dashboard for its hub." : "") + (unmapped ? $"\nNo {_aircraft} reference yet." : "");
        }

        private void AddColumn(string header, int width, bool fill)
        {
            var c = new DataGridViewTextBoxColumn { HeaderText = header, SortMode = DataGridViewColumnSortMode.NotSortable };
            if (fill) { c.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill; c.MinimumWidth = 60; }
            else { c.AutoSizeMode = DataGridViewAutoSizeColumnMode.None; c.Width = width; }
            c.DefaultCellStyle.WrapMode = DataGridViewTriState.False;
            Columns.Add(c);
        }

        private void RaiseIfChanged()
        {
            if (_suppress) return;
            int now = SelectedIndex;
            if (now == _lastIndex) return;
            _lastIndex = now;
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }

        public int SelectedIndex
        {
            get => SelectedRows.Count > 0 ? SelectedRows[0].Index : -1;
            set
            {
                if (value < 0 || value >= Rows.Count) { ClearSelected(); return; }
                Rows[value].Selected = true;
                CurrentCell = Rows[value].Cells[Columns.Count - 1];
                RaiseIfChanged();
            }
        }

        public object SelectedItem
        {
            get { int i = SelectedIndex; return i >= 0 && i < _items.Count ? _items[i] : null; }
        }

        public void ClearSelected()
        {
            _suppress = true;
            try { ClearSelection(); CurrentCell = null; }
            finally { _suppress = false; }
            _lastIndex = -1;
        }

        public int IndexFromPoint(Point p)
        {
            var hit = HitTest(p.X, p.Y);
            return hit.Type == DataGridViewHitTestType.Cell || hit.Type == DataGridViewHitTestType.RowHeader ? hit.RowIndex : -1;
        }

        private void AddItem(DeviceListItem item)
        {
            _suppress = true;
            try
            {
                // Insert at its sorted position (after equal entries, so config order breaks ties)
                int at = _items.Count;
                while (at > 0 && Compare(_items[at - 1], item) > 0) at--;
                InsertRow(at, item);
                ClearSelection();
                CurrentCell = null;
            }
            finally { _suppress = false; }
            _lastIndex = -1;
        }

        private void ClearItems()
        {
            _suppress = true;
            try { _items.Clear(); Rows.Clear(); }
            finally { _suppress = false; }
            _lastIndex = -1;
        }

        /// <summary>The slice of ListBox.ObjectCollection the page code uses.</summary>
        public sealed class ItemCollection
        {
            private readonly DeviceGridList _owner;
            internal ItemCollection(DeviceGridList owner) { _owner = owner; }
            public int Count => _owner._items.Count;
            public object this[int index] => _owner._items[index];
            public void Add(DeviceListItem item) => _owner.AddItem(item);
            public void Clear() => _owner.ClearItems();
        }
    }
}
