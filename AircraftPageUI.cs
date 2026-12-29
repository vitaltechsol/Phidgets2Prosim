using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    /// <summary>
    /// The Aircraft page: for the aircraft in use, every ProSim ref of the cockpit and what it is on that aircraft. The list
    /// on the left shows what is still missing; the form on the right sets one of them.
    /// </summary>
    public partial class Form1
    {
        private Panel pnlPageAircraft;
        private ModernButton btnNavAircraft;

        // Header
        private Label lblAircraftTitle, lblAircraftProgress;
        private FlowLayoutPanel flowChoose;
        private bool _showRefs;                       // the list was asked for although nothing is missing
        private FoldHeader foldMapping;
        private bool _choosing;                       // "Add aircraft" was pressed
        private ModernButton btnAddAircraft, btnAircraftSdk, btnRemoveAircraft, btnRenameAircraft;
        private ModernTextBox txtAircraftName;
        private Control rowAircraftWork;

        // List
        private TabStrip tabsAircraftFilter;
        private ModernTextBox txtAircraftSearch;
        private DataGridView gridRefs;
        private ModernButton btnUseSuggestions;
        private string _refFilter = "To map";

        // Form
        private Label lblRefName, lblRefInfo, lblMappingStatus, lblRefLive, lblRefHint;
        private FormGrid gridMapping;
        private ProsimRefBox txtAircraftRef, txtAircraftRefDown, txtAircraftState;
        private FlowLayoutPanel flowSuggestions;
        private ModernComboBox cboWriteAction, cboReadMode;
        private DataGridView gridValues;
        private ModernTextBox txtMapScale, txtMapOffset;
        private ModernTextBox txtTestValue;
        private ModernButton btnSendTest, btnSaveMapping, btnIgnoreRef, btnClearMapping;
        private Control rowTest;
        private readonly Timer _liveTimer = new Timer { Interval = 300 };

        private RefUse _use;                          // the ref in the form
        private List<RefUse> _uses = new List<RefUse>();
        private DateTime _usesStamp = DateTime.MinValue;
        private Dictionary<string, string> _suggested = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private object _suggestedFor;                 // the catalog the suggestions were made with
        private bool _loadingMapping;

        private static readonly KeyValuePair<WriteAction, string>[] ActionTexts =
        {
            new KeyValuePair<WriteAction, string>(WriteAction.Position, "Set the position (switches, selectors, axes)"),
            new KeyValuePair<WriteAction, string>(WriteAction.Hold, "Hold the button while it is pressed"),
            new KeyValuePair<WriteAction, string>(WriteAction.Push, "One click per press"),
            new KeyValuePair<WriteAction, string>(WriteAction.Toggle, "Click until a variable has the position"),
            new KeyValuePair<WriteAction, string>(WriteAction.Wheel, "Turn the knob, one click per step (encoders)"),
        };
        private static readonly KeyValuePair<ReadMode, string>[] ModeTexts =
        {
            new KeyValuePair<ReadMode, string>(ReadMode.Value, "The value"),
            new KeyValuePair<ReadMode, string>(ReadMode.Rising, "On while the value goes up"),
            new KeyValuePair<ReadMode, string>(ReadMode.Falling, "On while the value goes down"),
        };

        // ══════════════════════════════════════════════════════════════════════
        //  Layout
        // ══════════════════════════════════════════════════════════════════════
        private void InitializeAircraftPage_Custom()
        {
            Theme.StylePage(pnlPageAircraft);
            var layout = NewLayout(2, 2);
            layout.MinimumSize = new Size(0, 520);
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54F));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 92F));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

            // ── Aircraft ─────────────────────────────────────────────────────
            var cardTop = NewCard(new Padding(16, 10, 12, 8), new Padding(0, 0, 0, 12));
            var top = NewLayout(5, 2);
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (int i = 0; i < 4; i++) top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            top.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            lblAircraftTitle = NewCardTitle("ProSim");
            txtAircraftName = new ModernTextBox { Visible = false, Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 0, 12, 0) };
            var titleHost = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0), BackColor = Color.Transparent };
            txtAircraftName.SetBounds(0, 5, 240, 24);
            txtAircraftName.Anchor = AnchorStyles.Left | AnchorStyles.Top;
            titleHost.Controls.Add(txtAircraftName);
            titleHost.Controls.Add(lblAircraftTitle);
            ModernButton TopButton(string text, int width, ButtonKind kind, string tip)
            {
                var b = new ModernButton { Text = text, Kind = kind, Size = new Size(width, 28), Anchor = AnchorStyles.Right, Margin = new Padding(8, 0, 0, 0) };
                _tips.SetToolTip(b, tip);
                return b;
            }
            btnRenameAircraft = TopButton("Rename", 76, ButtonKind.Secondary, "Give this aircraft another name.");
            btnAircraftSdk = TopButton("SDK file…", 84, ButtonKind.Secondary, "The PMDG_…_SDK.h file this aircraft's references come from.");
            btnRemoveAircraft = TopButton("Remove", 76, ButtonKind.Danger, "Take this aircraft off the list. Its file is kept in the aircraft folder.");
            btnAddAircraft = TopButton("+ Add aircraft", 112, ButtonKind.Primary, "Add a PMDG or another Flight Simulator aircraft.");
            top.Controls.Add(titleHost, 0, 0);
            top.Controls.Add(btnRenameAircraft, 1, 0);
            top.Controls.Add(btnAircraftSdk, 2, 0);
            top.Controls.Add(btnRemoveAircraft, 3, 0);
            top.Controls.Add(btnAddAircraft, 4, 0);
            lblAircraftProgress = new Label
            {
                AutoSize = false, Dock = DockStyle.Fill, Font = Theme.Body, ForeColor = Theme.Muted, UseMnemonic = false, AutoEllipsis = true,
                TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0),
            };
            top.Controls.Add(lblAircraftProgress, 0, 1);
            top.SetColumnSpan(lblAircraftProgress, 5);
            cardTop.Controls.Add(top);
            layout.Controls.Add(cardTop, 0, 0);
            layout.SetColumnSpan(cardTop, 2);

            // ── What do you fly? ─────────────────────────────────────────────
            flowChoose = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, BackColor = Theme.Page, Padding = new Padding(0, 4, 0, 0) };

            // ── Refs ─────────────────────────────────────────────────────────
            var cardList = NewCard(new Padding(12, 6, 12, 10), new Padding(0, 0, 14, 0));
            var list = NewLayout(1, 4);
            list.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            list.RowStyles.Add(new RowStyle(SizeType.Absolute, 40F));
            list.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            list.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            list.RowStyles.Add(new RowStyle(SizeType.Absolute, 40F));
            tabsAircraftFilter = new TabStrip { Dock = DockStyle.Fill };
            foreach (string f in new[] { "To map", "Mapped", "Skipped", "All" })
            {
                var tab = tabsAircraftFilter.AddTab(f, f);
                tab.Click += (s, e) => { _refFilter = f; Theme.Select(tabsAircraftFilter, tab); FillRefs(); };
                if (f == _refFilter) Theme.Select(tabsAircraftFilter, tab);
            }
            list.Controls.Add(tabsAircraftFilter, 0, 0);
            txtAircraftSearch = new ModernTextBox { Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0, 0, 0, 4) };
            list.Controls.Add(txtAircraftSearch, 0, 1);
            gridRefs = new DataGridView
            {
                Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect, MultiSelect = true, ScrollBars = ScrollBars.Vertical, Margin = new Padding(0),
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            };
            Theme.StyleGrid(gridRefs);
            gridRefs.Tag = "themed";
            gridRefs.ColumnHeadersHeight = 24;
            gridRefs.RowTemplate.Height = 24;
            gridRefs.Columns.Add(new DataGridViewTextBoxColumn { Name = "prosim", HeaderText = "In your mappings", FillWeight = 50 });
            gridRefs.Columns.Add(new DataGridViewTextBoxColumn { Name = "aircraft", HeaderText = "Aircraft reference", FillWeight = 50 });
            list.Controls.Add(gridRefs, 0, 2);
            btnUseSuggestions = new ModernButton { Text = "Use suggestion", Kind = ButtonKind.Secondary, Size = new Size(170, 28), Anchor = AnchorStyles.Left | AnchorStyles.Bottom, Margin = new Padding(0) };
            _tips.SetToolTip(btnUseSuggestions, "Maps the selected rows to the reference suggested for them. Select several rows with Ctrl or Shift; check each one first.");
            list.Controls.Add(btnUseSuggestions, 0, 3);
            cardList.Controls.Add(list);

            // ── One ref ──────────────────────────────────────────────────────
            var cardForm = NewCard(new Padding(16, 10, 14, 10));
            var form = NewLayout(1, 4);
            form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            form.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));
            form.RowStyles.Add(new RowStyle(SizeType.Absolute, 54F));
            form.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            form.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));
            var titleRow = NewLayout(2, 1);
            titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            titleRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            lblRefName = NewCardTitle("Select a reference");
            lblMappingStatus = new Label { AutoSize = true, Anchor = AnchorStyles.Right, Font = Theme.Semibold, ForeColor = Theme.Success, UseMnemonic = false };
            titleRow.Controls.Add(lblRefName, 0, 0);
            titleRow.Controls.Add(lblMappingStatus, 1, 0);
            form.Controls.Add(titleRow, 0, 0);
            lblRefInfo = new Label
            {
                AutoSize = false, Dock = DockStyle.Fill, Font = Theme.Small, ForeColor = Theme.Muted, UseMnemonic = false, AutoEllipsis = true, Margin = new Padding(0),
            };
            form.Controls.Add(lblRefInfo, 0, 1);

            var host = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = new Padding(0), Padding = new Padding(0, 0, 4, 0) };
            BuildMappingForm();
            host.Controls.Add(gridMapping);
            form.Controls.Add(host, 0, 2);

            btnIgnoreRef = new ModernButton { Text = "Skip", Kind = ButtonKind.Secondary, Size = new Size(76, 30) };
            _tips.SetToolTip(btnIgnoreRef, "This aircraft has nothing like it: do not list it as missing.");
            btnClearMapping = new ModernButton { Text = "Clear", Kind = ButtonKind.Danger, Size = new Size(76, 30), Margin = new Padding(8, 3, 0, 3) };
            _tips.SetToolTip(btnClearMapping, "Remove what is set for this reference.");
            btnSaveMapping = new ModernButton { Text = "Save", Kind = ButtonKind.Primary, Size = new Size(104, 32) };
            _tips.SetToolTip(btnSaveMapping, "Save and go on with the next one (Ctrl+S)");
            var left = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0), BackColor = Color.Transparent };
            left.Controls.Add(btnIgnoreRef);
            left.Controls.Add(btnClearMapping);
            form.Controls.Add(Theme.ActionBar(left, btnSaveMapping), 0, 3);
            cardForm.Controls.Add(form);

            var work = NewLayout(2, 1);
            work.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54F));
            work.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46F));
            work.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            work.Controls.Add(cardList, 0, 0);
            work.Controls.Add(cardForm, 1, 0);
            rowAircraftWork = work;
            var body = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0), BackColor = Theme.Page };
            body.Controls.Add(work);
            body.Controls.Add(flowChoose);
            layout.Controls.Add(body, 0, 1);
            layout.SetColumnSpan(body, 2);
            pnlPageAircraft.Controls.Add(layout);
        }

        private void BuildMappingForm()
        {
            var g = gridMapping = new FormGrid(_tips);
            txtAircraftRef = new ProsimRefBox { Source = (t, max) => AircraftChoices(t, _use != null && _use.Writes, _use?.Name, max) };
            g.Add("Aircraft ref", txtAircraftRef, "Type any part of the name or description. A: L: and K: are names of Flight Simulator itself; any one from its SDK can be typed in.", full: true);
            flowSuggestions = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Color.Transparent, Margin = new Padding(0) };
            g.AddFull(flowSuggestions, 0);

            foldMapping = new FoldHeader("Advanced");
            foldMapping.ExpandedChanged += (s, e) => { if (!_loadingMapping) PausePainting(gridMapping, ShowMappingRows); };
            g.AddFull(foldMapping, 4);
            cboWriteAction = new ModernComboBox();
            foreach (var a in ActionTexts) cboWriteAction.Items.Add(a.Value);
            g.Add("When it moves", cboWriteAction, "What happens in the aircraft when the control in the cockpit moves.", full: true);
            txtAircraftRefDown = new ProsimRefBox { Source = (t, max) => AircraftChoices(t, true, _use?.Name, max) };
            g.Add("Other direction", txtAircraftRefDown, "Flight Simulator has one event for each direction: the one for turning down.", full: true);
            txtAircraftState = new ProsimRefBox { Source = (t, max) => AircraftChoices(t, false, _use?.Name, max) };
            g.Add("Position is in", txtAircraftState, "The variable of the aircraft that tells which position the control is in.", full: true);

            cboReadMode = new ModernComboBox();
            foreach (var m in ModeTexts) cboReadMode.Items.Add(m.Value);
            g.Add("Use", cboReadMode, "The value itself, or whether it is moving (a trim motor follows the trim of the aircraft this way).", full: true);

            gridValues = new DataGridView
            {
                AllowUserToAddRows = false, AllowUserToDeleteRows = false, AllowUserToResizeRows = false, MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.CellSelect, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, ScrollBars = ScrollBars.None,
                EditMode = DataGridViewEditMode.EditOnEnter,
            };
            Theme.StyleGrid(gridValues);
            gridValues.Tag = "themed";
            gridValues.ColumnHeadersHeight = 24;
            gridValues.RowTemplate.Height = 24;
            gridValues.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "ProSim", ReadOnly = true, FillWeight = 42, SortMode = DataGridViewColumnSortMode.NotSortable });
            gridValues.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Value", FillWeight = 20, SortMode = DataGridViewColumnSortMode.NotSortable });
            gridValues.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Aircraft", ReadOnly = true, FillWeight = 38, SortMode = DataGridViewColumnSortMode.NotSortable });
            g.AddFull(gridValues, 6);

            txtMapScale = new ModernTextBox();
            txtMapOffset = new ModernTextBox();
            g.Add("Multiply by", txtMapScale, "The value is multiplied by this, then the offset is added.");
            g.Add("Then add", txtMapOffset, "Added after multiplying.");
            lblRefHint = g.AddHint("");

            lblRefLive = new Label { Font = Theme.Body, ForeColor = Theme.Text, UseMnemonic = false, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true };
            g.Add("Now", lblRefLive, "What the aircraft reports at this moment.", full: true);

            var test = NewLayout(3, 1);
            test.Height = 32;
            test.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 70F));
            test.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            test.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            test.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            txtTestValue = new ModernTextBox { Text = "1", Anchor = AnchorStyles.Left | AnchorStyles.Right, Margin = new Padding(0) };
            btnSendTest = new ModernButton { Text = "Send", Kind = ButtonKind.Secondary, Size = new Size(64, 26), Anchor = AnchorStyles.Left, Margin = new Padding(8, 0, 0, 0) };
            test.Controls.Add(txtTestValue, 0, 0);
            test.Controls.Add(btnSendTest, 1, 0);
            rowTest = test;
            g.Add("Try a value", test, "Sends what this mapping does for a value to the aircraft, without saving and without hardware.", full: true);
        }

        private void WireAircraftPage()
        {
            btnNavAircraft.Click += (s, e) => Navigate(pnlPageAircraft, btnNavAircraft, ShowAircraftPage);
            btnAddAircraft.Click += (s, e) => { _choosing = true; ShowAircraftPage(); };
            btnAircraftSdk.Click += (s, e) => ChangeSdkFile();
            btnRemoveAircraft.Click += (s, e) => RemoveAircraft();
            btnRenameAircraft.Click += (s, e) => BeginRename();
            txtAircraftName.KeyDown += (s, e) =>
            {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; EndRename(true); }
                else if (e.KeyCode == Keys.Escape) { e.SuppressKeyPress = true; EndRename(false); }
            };
            txtAircraftName.Leave += (s, e) => EndRename(true);

            txtAircraftSearch.HandleCreated += (s, e) => SendMessage(txtAircraftSearch.Handle, EM_SETCUEBANNER, (IntPtr)1, "Search…");
            txtAircraftSearch.TextChanged += (s, e) => FillRefs();
            gridRefs.SelectionChanged += (s, e) => { if (!_fillingRefs) OnRefSelected(); };
            btnUseSuggestions.Click += (s, e) => UseSuggestions();

            txtAircraftRef.RefPicked += (b, r) => ApplyDefaults();
            txtAircraftRef.Leave += (s, e) => ApplyDefaults();
            txtAircraftRef.HandleCreated += (s, e) => SendMessage(txtAircraftRef.Handle, EM_SETCUEBANNER, (IntPtr)1, "Select a reference…");
            cboWriteAction.SelectedIndexChanged += (s, e) => { if (!_loadingMapping) ShowMappingRows(); };
            cboReadMode.SelectedIndexChanged += (s, e) => { if (!_loadingMapping) ShowMappingRows(); };
            gridValues.CellEndEdit += (s, e) => ShowValueLabels();
            btnSaveMapping.Click += (s, e) => SaveMapping();
            btnClearMapping.Click += (s, e) => ClearMapping();
            btnIgnoreRef.Click += (s, e) => ToggleIgnore();
            btnSendTest.Click += (s, e) => SendTest();
            _liveTimer.Tick += (s, e) => ShowLive();
            pnlPageAircraft.VisibleChanged += (s, e) => _liveTimer.Enabled = pnlPageAircraft.Visible;
        }

        // ══════════════════════════════════════════════════════════════════════
        //  The page and the list
        // ══════════════════════════════════════════════════════════════════════

        private void ShowAircraftPage()
        {
            var p = _sim.Aircraft;
            bool choose = _choosing || p == null;
            lblAircraftTitle.Text = !_chosen ? "What do you fly?" : _choosing ? "Add an aircraft" : _sim.Name;
            btnRenameAircraft.Visible = btnRemoveAircraft.Visible = !choose;
            btnAircraftSdk.Visible = !choose && p.Kind == AircraftKind.Pmdg;
            btnAddAircraft.Visible = !choose;
            if (!choose) RefreshUses();
            // The list is for giving the mappings of one aircraft a meaning on another. References chosen for this
            // aircraft on I/O Mappings need nothing more.
            bool work = !choose && (_showRefs || _uses.Any(u => !OwnRef.Is(u.Name) || p.NeedsMapping(u)));
            rowAircraftWork.Visible = work;
            flowChoose.Visible = !work;
            if (choose)
            {
                lblAircraftProgress.ForeColor = Theme.Muted;
                lblAircraftProgress.Text = !_chosen ? "Choose the simulator or aircraft your cockpit connects to. You can add others and switch at any time."
                    : _choosing ? "It uses the hardware you have already set up." : "In use now. To fly something else with the same hardware, choose it here.";
                FillChoices();
                return;
            }
            if (!work) { ShowNextSteps(); return; }
            gridRefs.Columns["aircraft"].HeaderText = p.Name + " reference";
            FillRefs();
            FindSuggestions();
        }

        // The refs the cockpit uses now: read again when the config was written
        private void RefreshUses()
        {
            var stamp = _config.LastWriteUtc;
            if (stamp == _usesStamp && _uses.Count > 0) return;
            _uses = RefCollector.Collect(_config.Load());
            _usesStamp = stamp;
            _suggestedFor = null;
        }

        private static string ShortRef(string name)
        {
            if (OwnRef.Is(name)) return OwnRef.Show(name);
            string d = ProsimRefCatalog.IsLoaded ? "" : DescriptionOf(name);   // without ProSim its names say little
            return d.Length > 0 ? d : WithoutSystem(name);
        }

        private static string WithoutSystem(string name) => name.StartsWith("system.", StringComparison.OrdinalIgnoreCase) ? name.Substring("system.".Length) : name;
        private static string DescriptionOf(string prosimRef) => ProsimRefCatalog.Find(prosimRef)?.Description ?? "";

        private static string MappedTo(RefMapping m, RefUse use) => use.Writes ? m?.Write?.Ref : m?.Read?.Ref;

        private bool _fillingRefs;

        private void FillRefs(string select = null)
        {
            var p = _sim.Aircraft;
            if (p == null) return;
            select = select ?? _use?.Name;
            string search = txtAircraftSearch.Text.Trim();
            bool Has(string s) => s != null && s.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0;

            _fillingRefs = true;
            try
            {
                gridRefs.Rows.Clear();
                int todo = 0, mapped = 0, skipped = 0;
                var rows = new List<DataGridViewRow>();
                foreach (var use in _uses)
                {
                    var m = p.Find(use.Name);
                    bool needs = p.NeedsMapping(use), ignored = m?.Ignore == true;
                    if (needs) todo++; else if (ignored) skipped++; else mapped++;
                    if (_refFilter == "To map" && !needs || _refFilter == "Mapped" && (needs || ignored) || _refFilter == "Skipped" && !ignored) continue;
                    string to = MappedTo(m, use);
                    if (search.Length > 0 && !Has(use.Name) && !Has(to) && !Has(DescriptionOf(use.Name))) continue;
                    var row = new DataGridViewRow { Tag = use, Height = 24 };
                    row.CreateCells(gridRefs, ShortRef(use.Name), "");
                    row.Cells[0].ToolTipText = use.Name + "\n" + DescriptionOf(use.Name) + "\n" + string.Join("\n", use.UsedBy);
                    ShowMapped(row, to, needs, ignored);
                    rows.Add(row);
                }
                gridRefs.Rows.AddRange(rows.ToArray());
                gridRefs.ClearSelection();
                gridRefs.CurrentCell = null;
                int total = _uses.Count;
                lblAircraftProgress.ForeColor = todo > 0 ? Theme.Warning : Theme.Success;
                lblAircraftProgress.Text = total == 0 ? "Nothing to do here yet. Add your devices on I/O Mappings and choose their reference there."
                    : todo == 0 ? $"All {total} references are done: {mapped} mapped, {skipped} skipped."
                    : $"{todo} of {total} references still need a {p.Name} reference. {mapped} mapped, {skipped} skipped.";
                if (p.Kind == AircraftKind.Pmdg && _sim.Catalog?.Header == null)
                {
                    lblAircraftProgress.ForeColor = Theme.Danger;
                    lblAircraftProgress.Text = "The SDK file of this aircraft was not found or could not be read. Select it with SDK file… to see its references.";
                }
                var again = rows.FirstOrDefault(r => ((RefUse)r.Tag).Name == select) ?? rows.FirstOrDefault();
                if (again != null) { again.Selected = true; gridRefs.CurrentCell = again.Cells[0]; }
            }
            finally { _fillingRefs = false; }
            OnRefSelected();
        }

        private void ShowMapped(DataGridViewRow row, string to, bool needs, bool ignored)
        {
            var cell = row.Cells[1];
            string text, tip = "";
            Color color = Theme.Ink;
            if (ignored) { text = "skipped"; color = Theme.Disabled; }
            else if (!needs)
            {
                text = to;
                if (_sim.Catalog != null && !_sim.Catalog.IsKnown(to)) { color = Theme.Danger; tip = "The aircraft has no reference with this name."; }
                else tip = _sim.Catalog?.Find(to)?.Description ?? "";
            }
            else if (_suggested.TryGetValue(((RefUse)row.Tag).Name, out string s)) { text = "suggested: " + s; color = Theme.Muted; tip = _sim.Catalog?.Find(s)?.Description ?? ""; }
            else { text = "select a reference"; color = Theme.Warning; }
            if (!Equals(cell.Value, text)) cell.Value = text;
            cell.ToolTipText = tip;
            cell.Style.ForeColor = color;
        }

        // The best match for every ref, in the background (a cockpit has hundreds)
        private void FindSuggestions()
        {
            var catalog = _sim.Catalog;
            if (catalog == null || ReferenceEquals(_suggestedFor, catalog)) return;
            _suggestedFor = catalog;
            _suggested = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var uses = _uses.ToList();
            Task.Run(() =>
            {
                var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var u in uses)
                {
                    string best = catalog.SuggestBest(u.Name, DescriptionOf(u.Name), u.Writes)?.Ref;
                    if (best != null) found[u.Name] = best;
                }
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke(new Action(() =>
                {
                    if (!ReferenceEquals(_suggestedFor, catalog)) return;
                    _suggested = found;
                    var p = _sim.Aircraft;
                    if (p == null) return;
                    foreach (DataGridViewRow row in gridRefs.Rows)
                    {
                        var use = (RefUse)row.Tag;
                        var m = p.Find(use.Name);
                        ShowMapped(row, MappedTo(m, use), p.NeedsMapping(use), m?.Ignore == true);
                    }
                    UpdateSuggestionButton();
                    UpdateRefRow();
                }));
            });
        }

        private List<RefUse> SelectedWithSuggestion() =>
            _sim.Aircraft == null ? new List<RefUse>()
            : gridRefs.SelectedRows.Cast<DataGridViewRow>().Select(r => (RefUse)r.Tag).Where(u => _sim.Aircraft.NeedsMapping(u) && _suggested.ContainsKey(u.Name)).ToList();

        private void UpdateSuggestionButton()
        {
            int n = SelectedWithSuggestion().Count;
            btnUseSuggestions.Enabled = n > 0;
            btnUseSuggestions.Text = n > 1 ? $"Use {n} suggestions" : "Use suggestion";
        }

        private void UseSuggestions()
        {
            var p = _sim.Aircraft;
            var chosen = SelectedWithSuggestion();
            if (p == null || chosen.Count == 0) return;
            foreach (var use in chosen) SetDefaultMapping(p, _sim.Catalog, use, _suggested[use.Name]);
            StoreMappings();
            _use = null;
            FillRefs();
        }

        private static void SetDefaultMapping(AircraftProfile p, AircraftCatalog catalog, RefUse use, string aircraftRef)
        {
            var m = p.GetOrAdd(use.Name);
            m.Ignore = false;
            string d = DescriptionOf(use.Name);
            if (use.Writes) m.Write = catalog.NewWrite(use.Name, d, aircraftRef);
            else m.Read = catalog.NewRead(use.Name, d, aircraftRef);
        }

        private bool StoreMappings()
        {
            var p = _sim.Aircraft;
            if (p == null) return false;
            try { _aircraftStore.Save(p); }
            catch (Exception ex)
            {
                DisplayErrorLog($"Could not save {p.Name}: {ex.Message}");
                MessageBox.Show("The aircraft could not be saved:\n\n" + ex.Message, p.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            _sim.ApplyMappings();
            return true;
        }

        private List<ProsimRefInfo> AircraftChoices(string text, bool events, string name, int max) =>
            _sim.Catalog?.Choices(text, events, name, max) ?? new List<ProsimRefInfo>();

        // ══════════════════════════════════════════════════════════════════════
        //  The form
        // ══════════════════════════════════════════════════════════════════════

        private void OnRefSelected()
        {
            UpdateSuggestionButton();
            var use = gridRefs.SelectedRows.Count == 1 ? gridRefs.SelectedRows[0].Tag as RefUse : gridRefs.CurrentRow?.Tag as RefUse;
            LoadMapping(use);
        }

        private void LoadMapping(RefUse use)
        {
            _use = use;
            bool any = use != null && _sim.Aircraft != null;
            gridMapping.Visible = any;
            btnSaveMapping.Enabled = btnIgnoreRef.Enabled = any;
            if (!any)
            {
                btnClearMapping.Enabled = false;
                lblRefName.Text = _uses.Count == 0 ? "Nothing to map" : gridRefs.Rows.Count == 0 && _refFilter == "To map" ? "Nothing left to map" : "Select a reference";
                lblRefInfo.Text = "";
                return;
            }
            PausePainting(gridMapping, () =>
            {
                string description = DescriptionOf(use.Name);
                var m = _sim.Aircraft.Find(use.Name);
                lblRefName.Text = ShortRef(use.Name);
                lblRefInfo.Text = (description.Length > 0 ? description + "\n" : "") + (use.Writes ? "Cockpit to aircraft. " : "Aircraft to cockpit. ") +
                                  string.Join("; ", use.UsedBy.Take(3)) + (use.UsedBy.Count > 3 ? $"; and {use.UsedBy.Count - 3} more" : "");
                _tips.SetToolTip(lblRefInfo, lblRefInfo.Text);
                btnIgnoreRef.Text = m?.Ignore == true ? "Do not skip" : "Skip";
                btnIgnoreRef.Width = m?.Ignore == true ? 100 : 76;
                btnClearMapping.Enabled = m?.Write != null || m?.Read != null;
                ShowSuggestions(use, description, string.IsNullOrWhiteSpace(MappedTo(m, use)));
                ShowMap(use.Writes ? m?.Write : null, use.Writes ? null : m?.Read);
            });
        }

        private void ShowSuggestions(RefUse use, string description, bool show)
        {
            foreach (Control c in flowSuggestions.Controls.Cast<Control>().ToList()) c.Dispose();
            flowSuggestions.Controls.Clear();
            var items = show && _sim.Catalog != null ? _sim.Catalog.Suggest(use.Name, description, use.Writes, 4) : new List<AircraftItem>();
            flowSuggestions.Visible = items.Count > 0;
            foreach (var i in items)
            {
                var link = new LinkLabel
                {
                    Text = i.Ref + (i.Description.Length > 0 ? "   " + Shorten(i.Description, 50) : ""), AutoSize = true, Font = Theme.Small, UseMnemonic = false,
                    LinkColor = Theme.Accent, ActiveLinkColor = Theme.AccentDark, LinkBehavior = LinkBehavior.HoverUnderline, ForeColor = Theme.Muted,
                    LinkArea = new LinkArea(0, i.Ref.Length), Margin = new Padding(FormGrid.LabelWidth, 1, 0, 2),
                };
                link.LinkClicked += (s, e) => { txtAircraftRef.Text = i.Ref; ApplyDefaults(); };
                flowSuggestions.Controls.Add(link);
            }
        }

        private static string Shorten(string s, int max) => s.Length <= max ? s : s.Substring(0, max - 1) + "…";

        private string _defaultsFor;   // the aircraft ref the settings in the form belong to

        // Another reference was picked: start from the settings that suit it
        private void ApplyDefaults()
        {
            if (_use == null || _sim.Catalog == null) return;
            string r = txtAircraftRef.Text.Trim();
            if (r == (_defaultsFor ?? "")) return;
            string d = DescriptionOf(_use.Name);
            PausePainting(gridMapping, () =>
            {
                if (_use.Writes) ShowMap(r.Length == 0 ? null : _sim.Catalog.NewWrite(_use.Name, d, r), null);
                else ShowMap(null, r.Length == 0 ? null : _sim.Catalog.NewRead(_use.Name, d, r));
            });
        }

        private void ShowMap(WriteMap w, ReadMap r)
        {
            _loadingMapping = true;
            try
            {
                txtAircraftRef.Text = _defaultsFor = w?.Ref ?? r?.Ref ?? "";
                cboWriteAction.SelectedIndex = Array.FindIndex(ActionTexts, a => a.Key == (w?.Action ?? WriteAction.Position));
                txtAircraftRefDown.Text = w?.RefDown ?? "";
                txtAircraftState.Text = w?.State ?? "";
                cboReadMode.SelectedIndex = Array.FindIndex(ModeTexts, a => a.Key == (r?.Mode ?? ReadMode.Value));
                txtMapScale.Text = Num(w?.Scale ?? r?.Scale ?? 1);
                txtMapOffset.Text = Num(w?.Offset ?? r?.Offset ?? 0);
                // Open when the positions have to be looked at: their names differ between ProSim and the aircraft
                var item = w == null ? null : _sim.Catalog?.Find(w.Ref);
                if (item != null && w.Values == null && !_sim.Catalog.PositionsAgree(_use.Name, DescriptionOf(_use.Name), item)) foldMapping.Expanded = true;
                FillValues(w?.Values ?? r?.Values, w?.Scale ?? r?.Scale ?? 1, w?.Offset ?? r?.Offset ?? 0);
            }
            finally { _loadingMapping = false; }
            ShowMappingRows();
        }

        private static string Num(double v) => v.ToString("0.########", CultureInfo.InvariantCulture);
        private static bool TryNum(string s, out double v) => double.TryParse((s ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

        // What the values on both sides mean
        private void Labels(out Dictionary<int, string> prosim, out Dictionary<int, string> aircraft)
        {
            string d = DescriptionOf(_use.Name);
            if (OwnRef.Is(_use.Name))   // the values are those of the aircraft: nothing to translate
            {
                prosim = aircraft = new Dictionary<int, string>();
                return;
            }
            prosim = ProsimRefCatalog.ParseValueLabels(d);
            if (prosim.Count == 0 && SimRouter.StartsWith(_use.Name, ProsimRefCatalog.Indicators)) prosim = new Dictionary<int, string> { { 0, "off" }, { 1, "dim" }, { 2, "on" } };
            if (prosim.Count == 0 && (SimRouter.IsLamp(_use.Name) || SimRouter.StartsWith(_use.Name, ProsimRefCatalog.Switches))) prosim = new Dictionary<int, string> { { 0, "off" }, { 1, "on" } };
            var item = _sim.Catalog?.Find(txtAircraftRef.Text);
            if (_use.Writes && (item == null || item.Labels.Count == 0)) item = _sim.Catalog?.StateOf(_use.Name, d);
            aircraft = item?.Labels ?? new Dictionary<int, string>();
        }

        // One row per value the sending side can have
        private void FillValues(Dictionary<int, double> values, double scale, double offset)
        {
            gridValues.Rows.Clear();
            if (_use == null) return;
            Labels(out var prosim, out var aircraft);
            var from = _use.Writes ? prosim : aircraft;
            gridValues.Columns[0].HeaderText = _use.Writes ? "ProSim position" : "Aircraft value";
            gridValues.Columns[1].HeaderText = _use.Writes ? "Send" : "ProSim";
            gridValues.Columns[2].HeaderText = _use.Writes ? "In the aircraft" : "Meaning";
            foreach (int key in from.Keys.Union(values?.Keys ?? Enumerable.Empty<int>()).OrderBy(k => k))
            {
                double to = values != null && values.TryGetValue(key, out double v) ? v
                    : _use.Writes ? key * scale + offset
                    : Convert.ToDouble(MsfsService.ToProsim(_use.Name, new ReadMap { Scale = scale, Offset = offset }, key));
                int i = gridValues.Rows.Add(from.TryGetValue(key, out string label) ? key + ": " + label : key.ToString(), Num(to), "");
                gridValues.Rows[i].Tag = key;
            }
            gridValues.ClearSelection();
            gridValues.Height = gridValues.ColumnHeadersHeight + gridValues.Rows.Count * 24 + 2;
            gridValues.MinimumSize = new Size(0, gridValues.Height);
            ShowValueLabels();
        }

        private void ShowValueLabels()
        {
            if (_use == null) return;
            Labels(out var prosim, out var aircraft);
            var to = _use.Writes ? aircraft : prosim;
            foreach (DataGridViewRow row in gridValues.Rows)
            {
                bool ok = TryNum(Convert.ToString(row.Cells[1].Value), out double v);
                row.Cells[1].Style.ForeColor = ok ? Theme.Ink : Theme.Danger;
                row.Cells[2].Value = !ok ? "not a number" : v == Math.Floor(v) && to.TryGetValue((int)v, out string label) ? label : "";
            }
        }

        private WriteAction ActionInForm => ActionTexts[Math.Max(0, cboWriteAction.SelectedIndex)].Key;
        private ReadMode ModeInForm => ModeTexts[Math.Max(0, cboReadMode.SelectedIndex)].Key;

        private void ShowMappingRows()
        {
            if (_use == null) return;
            bool w = _use.Writes, any = txtAircraftRef.Text.Trim().Length > 0;
            foldMapping.Visible = any;
            bool set = any && foldMapping.Expanded;
            var kind = AircraftRef.Parse(txtAircraftRef.Text).Kind;
            var a = ActionInForm;
            gridMapping.SetVisible(cboWriteAction, set && w);
            gridMapping.SetVisible(txtAircraftRefDown, set && w && a == WriteAction.Wheel && kind == AircraftRefKind.SimEvent);
            gridMapping.SetVisible(txtAircraftState, set && w && a == WriteAction.Toggle);
            gridMapping.SetVisible(cboReadMode, set && !w);
            bool positions = w ? a == WriteAction.Position || a == WriteAction.Toggle : ModeInForm == ReadMode.Value;
            gridValues.Visible = set && positions && gridValues.Rows.Count > 0;
            bool numbers = set && positions && gridValues.Rows.Count == 0 || set && w && a == WriteAction.Wheel;
            gridMapping.SetVisible(txtMapScale, numbers);
            gridMapping.SetVisible(txtMapOffset, numbers && a != WriteAction.Wheel);
            gridMapping.SetVisible(lblRefLive, any && LiveRef() != null);
            gridMapping.SetVisible(rowTest, any && w);

            string hint = "";
            if (any && _sim.Catalog != null && !_sim.Catalog.IsKnown(txtAircraftRef.Text)) hint = _sim.Aircraft.Name + " has no reference with this name.";
            else if (any && w && kind == AircraftRefKind.PmdgVariable) hint = "This variable can only be read. Select an event (EVT_…) for a control.";
            else if (any && !w && (kind == AircraftRefKind.PmdgEvent || kind == AircraftRefKind.SimEvent)) hint = "Events can only be sent. Select a variable for a lamp, gauge or relay.";
            lblRefHint.Text = hint;
            lblRefHint.ForeColor = Theme.Danger;
            lblRefHint.Visible = hint.Length > 0;
            ShowLive();
        }

        // The variable to show live: what is read, or where the position of the control is
        private string LiveRef()
        {
            if (_use == null) return null;
            string r = !_use.Writes ? txtAircraftRef.Text : ActionInForm == WriteAction.Toggle ? txtAircraftState.Text : _sim.Catalog?.StateOf(_use.Name, DescriptionOf(_use.Name))?.Ref;
            return !string.IsNullOrWhiteSpace(r) && _sim.Catalog?.IsKnown(r) == true && !AircraftRef.Parse(r).IsEvent ? r.Trim() : null;
        }

        private void ShowLive()
        {
            if (!pnlPageAircraft.Visible || _use == null || !lblRefLive.Visible) return;
            string r = LiveRef();
            // (not while a name is being typed: Flight Simulator would be asked for every half of it)
            if (r == null || txtAircraftRef.Focused && _sim.Catalog?.Find(r) == null) return;
            string text;
            double? v = _sim.IsConnected && !_sim.UsesProSim ? _sim.Msfs.Peek(r) : null;
            if (!_sim.IsConnected) text = "not connected";
            else if (v == null) text = "no value yet";
            else
            {
                var labels = _sim.Catalog?.Find(r)?.Labels;
                text = Num(Math.Round(v.Value, 4)) + (labels != null && v == Math.Floor(v.Value) && labels.TryGetValue((int)v.Value, out string l) ? " (" + l + ")" : "");
            }
            if (_use.Writes) text += "   " + r;
            if (lblRefLive.Text != text) lblRefLive.Text = text;
            lblRefLive.ForeColor = v == null ? Theme.Muted : Theme.Ink;
        }

        // Reads the form. Null (and a message) when something in it cannot be used.
        private RefMapping ReadMapping()
        {
            if (_use == null) return null;
            ApplyDefaults();
            gridValues.EndEdit();
            string r = txtAircraftRef.Text.Trim();
            RefMapping Fail(string text, Control at) { Theme.Flash(lblMappingStatus, text, Theme.Danger); at.Focus(); return null; }
            if (r.Length == 0) return Fail("Select a reference", txtAircraftRef);
            if (!TryNum(txtMapScale.Text, out double scale)) return Fail("Not a number", txtMapScale);
            if (!TryNum(txtMapOffset.Text, out double offset)) return Fail("Not a number", txtMapOffset);

            Dictionary<int, double> values = null;
            if (gridValues.Rows.Count > 0 && (_use.Writes ? ActionInForm == WriteAction.Position || ActionInForm == WriteAction.Toggle : ModeInForm == ReadMode.Value))
            {
                values = new Dictionary<int, double>();
                foreach (DataGridViewRow row in gridValues.Rows)
                {
                    if (!TryNum(Convert.ToString(row.Cells[1].Value), out double v)) return Fail("Not a number", gridValues);
                    values[(int)row.Tag] = v;
                }
                // Not written when it is what happens anyway
                if (values.All(v => v.Value == (_use.Writes ? v.Key * scale + offset : Convert.ToDouble(MsfsService.ToProsim(_use.Name, new ReadMap { Scale = scale, Offset = offset }, v.Key))))) values = null;
            }
            var m = new RefMapping { ProsimRef = _use.Name };
            if (_use.Writes)
            {
                m.Write = new WriteMap { Ref = r, Action = ActionInForm, Values = values, Scale = scale, Offset = offset };
                if (m.Write.Action == WriteAction.Toggle)
                {
                    m.Write.State = txtAircraftState.Text.Trim();
                    if (m.Write.State.Length == 0) return Fail("Select the variable with the position", txtAircraftState);
                }
                if (ActionInForm == WriteAction.Wheel) m.Write.RefDown = txtAircraftRefDown.Text.Trim().NullIfEmpty();
            }
            else m.Read = new ReadMap { Ref = r, Mode = ModeInForm, Values = values, Scale = scale, Offset = offset };
            return m;
        }

        private void SaveMapping()
        {
            var made = ReadMapping();
            if (made == null) return;
            var m = _sim.Aircraft.GetOrAdd(_use.Name);
            m.Ignore = false;
            if (_use.Writes) m.Write = made.Write; else m.Read = made.Read;   // what a file has for the other side is kept
            FinishRef("✓ Saved");
        }

        private void ClearMapping()
        {
            if (_use == null) return;
            var m = _sim.Aircraft.Find(_use.Name);
            if (m == null) return;
            _sim.Aircraft.Mappings.Remove(m);
            FinishRef("Cleared");
        }

        private void ToggleIgnore()
        {
            if (_use == null) return;
            var m = _sim.Aircraft.GetOrAdd(_use.Name);
            m.Ignore = !m.Ignore;
            if (!m.Ignore && m.Read == null && m.Write == null) _sim.Aircraft.Mappings.Remove(m);
            FinishRef(m.Ignore ? "Skipped" : "");
        }

        // Saves, then shows the next ref when this one leaves the list
        private void FinishRef(string status)
        {
            if (!StoreMappings()) return;
            string done = _use.Name;
            var names = gridRefs.Rows.Cast<DataGridViewRow>().Select(r => ((RefUse)r.Tag).Name).ToList();
            int at = names.IndexOf(_use.Name);
            string next = _use.Name;
            if (_refFilter == "To map" && !_sim.Aircraft.NeedsMapping(_use) && at >= 0) next = names.Skip(at + 1).FirstOrDefault() ?? names.Take(at).LastOrDefault();
            FillRefs(next);
            if (status.Length > 0 && _use?.Name != done) status += ", next one";
            if (status.Length > 0) Theme.Flash(lblMappingStatus, status, Theme.Success);
        }

        private void SendTest()
        {
            var m = ReadMapping();
            if (m?.Write == null) return;
            if (!TryNum(txtTestValue.Text, out double v)) { Theme.Flash(lblMappingStatus, "Not a number", Theme.Danger); return; }
            if (!_sim.IsConnected) { Theme.Flash(lblMappingStatus, "Not connected", Theme.Danger); return; }
            _sim.Msfs.Test(m, v);
            if (m.Write.Action == WriteAction.Hold && v != 0)
            {
                // Let go again
                var release = new Timer { Interval = 400 };
                release.Tick += (s, e) => { release.Dispose(); _sim.Msfs.Test(m, 0); };
                release.Start();
            }
            Theme.Flash(lblMappingStatus, "Sent", Theme.Success);
        }

        // ══════════════════════════════════════════════════════════════════════
        //  Aircraft: add, rename, SDK file, remove
        // ══════════════════════════════════════════════════════════════════════

        private void ClearChoices()
        {
            foreach (Control c in flowChoose.Controls.Cast<Control>().ToList()) c.Dispose();
            flowChoose.Controls.Clear();
        }

        // A button with what it is for beside it
        private void Choice(string text, string info, Action pick)
        {
            var b = new ModernButton { Text = text, Kind = ButtonKind.Secondary, Size = new Size(230, 44), Margin = new Padding(0, 0, 14, 0) };
            b.Click += (s, e) => BeginInvoke(pick);   // (the button goes away when the choice changes the page)
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, 10), BackColor = Color.Transparent };
            row.Controls.Add(b);
            row.Controls.Add(new Label { Text = info, AutoSize = true, Font = Theme.Body, ForeColor = Theme.Muted, UseMnemonic = false, Margin = new Padding(0, 14, 0, 0), BackColor = Color.Transparent });
            flowChoose.Controls.Add(row);
        }

        private void ShowNextSteps()
        {
            var p = _sim.Aircraft;
            bool any = _uses.Count > 0;
            lblAircraftProgress.ForeColor = any ? Theme.Success : Theme.Muted;
            lblAircraftProgress.Text = any ? $"Ready: all {_uses.Count} references in your mappings are set." : "Now connect your hardware to it:";
            ClearChoices();
            Choice("Manage Hubs", any ? "add or change your Phidgets hubs" : "first, add your Phidgets hubs", btnNavHubs.PerformClick);
            Choice("I/O Mappings", (any ? "" : "then ") + $"add your switches, lights and gauges and choose what each one is in the {p.Name}", btnNavDevices.PerformClick);
            if (any) Choice("All references", "see or fine-tune the references you use", () => { _showRefs = true; _refFilter = "All"; SelectRefTab(); ShowAircraftPage(); });
            bool problem = p.Kind == AircraftKind.Pmdg && _sim.Catalog?.Header == null;
            if (p.Kind == AircraftKind.Pmdg)
                flowChoose.Controls.Add(new Label
                {
                    AutoSize = true, MaximumSize = new Size(700, 0), Font = Theme.Body, UseMnemonic = false, Margin = new Padding(0, 10, 0, 0), BackColor = Color.Transparent,
                    ForeColor = problem ? Theme.Danger : Theme.Text,
                    Text = problem ? "The SDK file of this aircraft was not found or could not be read. Select it with SDK file… to see its references."
                        : "Lights and gauges need one setting in the aircraft: with Flight Simulator closed, add these two lines to the end of its options file (737_Options.ini for the 737):\n\n[SDK]\nEnableDataBroadcast=1",
                });
        }

        private void SelectRefTab() => Theme.Select(tabsAircraftFilter, tabsAircraftFilter.Controls.OfType<ModernButton>().First(b => Equals(b.Tag, _refFilter)));

        // One button for everything that can be flown on this PC
        private void FillChoices()
        {
            ClearChoices();
            if (!_chosen || _choosing && !_sim.UsesProSim) Choice("ProSim", "ProSim-AR 737, on this PC or another one", () => SwitchAircraft(null));
            foreach (var a in _aircraft.Where(a => a != _sim.Aircraft)) Choice(a.Name, "already added", () => SwitchAircraft(a));
            foreach (var f in AircraftFinder.Find().Where(f => _aircraft.All(a => !string.Equals(a.SdkHeader, f.SdkHeader, StringComparison.OrdinalIgnoreCase))))
                Choice(f.Name, "found on this PC", () => AddAircraft(f.Name, AircraftKind.Pmdg, f.SdkHeader));
            Choice("Another PMDG aircraft…", "select the SDK file that comes with it", () =>
            {
                string file = AskSdkFile(null);
                if (file != null) AddAircraft(AircraftFinder.NameOf(file), AircraftKind.Pmdg, file);
            });
            Choice("Another aircraft", "any other aircraft in Microsoft Flight Simulator", () => { AddAircraft("MSFS aircraft", AircraftKind.Msfs, null); BeginRename(); });
            if (_choosing) Choice("Cancel", "", () => { _choosing = false; ShowAircraftPage(); });
        }

        private string FreeName(string name)
        {
            string free = name;
            for (int i = 2; AircraftStore.SameName(free, SimService.ProSimName) || _aircraft.Any(a => AircraftStore.SameName(a.Name, free)); i++) free = name + " " + i;
            return free;
        }

        private void AddAircraft(string name, AircraftKind kind, string sdkHeader)
        {
            var p = new AircraftProfile { Name = FreeName(name), Kind = kind, SdkHeader = sdkHeader };
            try { _aircraftStore.Save(p); }
            catch (Exception ex) { MessageBox.Show("The aircraft could not be saved:\n\n" + ex.Message, p.Name, MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
            _aircraft.Add(p);
            SwitchAircraft(p);
        }

        private string AskSdkFile(string current)
        {
            using (var d = new OpenFileDialog { Title = "SDK file of the PMDG aircraft (…\\Community\\pmdg-aircraft-…\\Documentation\\SDK)", Filter = "PMDG SDK header (*_SDK.h)|*_SDK.h|All files (*.*)|*.*" })
            {
                if (!string.IsNullOrEmpty(current) && Directory.Exists(Path.GetDirectoryName(current))) d.InitialDirectory = Path.GetDirectoryName(current);
                if (d.ShowDialog(this) != DialogResult.OK) return null;
                try { PmdgSdkHeader.Load(d.FileName); return d.FileName; }
                catch (Exception ex)
                {
                    MessageBox.Show("This file cannot be used:\n\n" + ex.Message, "SDK file", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return null;
                }
            }
        }

        private void ChangeSdkFile()
        {
            var p = _sim.Aircraft;
            string file = p == null ? null : AskSdkFile(p.SdkHeader);
            if (file == null) return;
            p.SdkHeader = file;
            if (!StoreMappings()) return;
            _sim.ReloadCatalog();
            ShowAircraftPage();
        }

        private void BeginRename()
        {
            if (_sim.Aircraft == null) return;
            txtAircraftName.Text = _sim.Aircraft.Name;
            txtAircraftName.Visible = true;
            txtAircraftName.BringToFront();
            txtAircraftName.Focus();
            txtAircraftName.SelectAll();
        }

        private void EndRename(bool keep)
        {
            if (!txtAircraftName.Visible) return;
            txtAircraftName.Visible = false;
            var p = _sim.Aircraft;
            string name = txtAircraftName.Text.Trim();
            if (!keep || p == null || name.Length == 0 || name == p.Name) return;
            if (AircraftStore.SameName(name, SimService.ProSimName) || _aircraft.Any(a => a != p && AircraftStore.SameName(a.Name, name)))
            {
                Theme.Flash(lblMappingStatus, "That name is in use", Theme.Danger);
                return;
            }
            p.Name = name;
            if (!StoreMappings()) return;
            _config.SaveAircraft(name);
            SimName.Current = name;
            FillAircraftList();
            ShowAircraftPage();
        }

        private void RemoveAircraft()
        {
            var p = _sim.Aircraft;
            if (p == null) return;
            if (MessageBox.Show($"Take {p.Name} off the list?\n\nThe app goes back to ProSim. The mappings are kept in the aircraft folder in a file that ends in .removed.",
                    "Remove aircraft", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            try { _aircraftStore.Remove(p); }
            catch (Exception ex) { MessageBox.Show("The aircraft could not be removed:\n\n" + ex.Message, p.Name, MessageBoxButtons.OK, MessageBoxIcon.Error); return; }
            _aircraft.Remove(p);
            SwitchAircraft(null);
        }
    }
}
