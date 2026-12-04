using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    /// <summary>
    /// The mapping list on the Devices page, shown as a grid (Hub / Port / Ch / DataRef).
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

            AddColumn("Hub", 58, false);
            AddColumn("Port", 42, false);
            AddColumn("Ch", 34, false);
            AddColumn("DataRef", 0, true);

            SelectionChanged += (s, e) => RaiseIfChanged();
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
                var parts = (item.Label ?? "").Split('\t');
                string[] cells = parts.Length >= 4 ? parts : new[] { "", "", "", item.Label ?? "" };
                _items.Add(item);
                int row = Rows.Add(cells[0], cells[1], cells[2], cells[3]);
                Rows[row].Cells[3].ToolTipText = cells[3];   // long DataRefs are cut off in the narrow column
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
