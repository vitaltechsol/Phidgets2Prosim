using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    // "Links" category: drives named outputs from a named input (no ProSim). The ends are Inputs / Voltage Ins and
    // Outputs / Voltage Outs set to Variable; all their settings are edited there, so this form only picks them.
    public partial class Form1
    {
        private const string LinkCategory = "Links";

        private Panel pnlAdvancedProperties_Links;
        private FormGrid pnlLinkGrid;
        private TextBox txtLinkName;
        private ComboBox cboLinkInput;
        private Label lblLinkInInfo;

        // Outputs: one dropdown per output (with its hint under it), then [+ Add output]
        private sealed class LinkOutputRow
        {
            public Label Label, Hint;
            public ComboBox Combo;
            public ModernButton Remove;
        }
        private TableLayoutPanel pnlLinkOutputs;
        private ModernButton btnLinkAddOutput;
        private readonly List<LinkOutputRow> _linkOutputRows = new List<LinkOutputRow>();
        private List<LinkChoice> _linkOutputChoices = new List<LinkChoice>();   // every named output, with who uses it
        private bool _fillingLinkOutputs;

        private ModernButton btnLinkTest;
        private Label lblLinkTestStatus;
        private PhidgetsLink _linkTest;
        private bool _linkTestStarting;

        // One entry in the Input dropdown / Outputs list
        private sealed class LinkChoice
        {
            public string Name;
            public PhidgetDevice Entry;   // null: the name the link has, but no entry carries it (any more)
            public string UsedBy;         // another link that already uses this entry (it cannot be used twice)
            public override string ToString() => (Entry == null
                ? Name + "  (not found)"
                : $"{Name}  ·  {LinkNames.KindOf(Entry)}") + (UsedBy != null ? $"  (used by {UsedBy})" : "");
        }

        private Panel BuildLinkEditor()
        {
            var host = NewEditorPanel();
            var grid = new FormGrid(_tips);
            pnlLinkGrid = grid;

            DcSection(grid, "How links work", "A link connects an input to one or more outputs by their variable names (bypassing ProSim)");
                    grid.AddHint("1.  Name the input. Under Inputs (a switch) or Voltage In (a pot), set Connect to = Variable (name) " +
                         "and type a Variable name, for example CabinDimmer. Save it.");
            grid.AddHint("2.  Name the outputs. Under Outputs or Voltage Out, set Connect to = Variable (name) " +
                         "and type a Variable name, for example CabinLights. Save it.");
            grid.AddHint("3.  Pick them here. Choose CabinDimmer as the Input and CabinLights as the Output below (+ Add output for more), then Save.");
            grid.AddHint("Tips: only mappings set to Variable with a name appear in the lists. An input or output can belong to one link only.");

            DcSection(grid, "Link", "Drive outputs directly from an input (no ProSim)");
            txtLinkName = new ModernTextBox();
            DcRow(grid, "Name (optional)", txtLinkName, "A label for this link, e.g. Cabin light dimmer.", full: true);

            DcSection(grid, "Input", "An Input or Voltage In set to Variable");
            cboLinkInput = new ModernComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            DcRow(grid, "Input", cboLinkInput, "The input that controls the outputs, by its variable name. Its wiring, curve, range and timing are edited under Inputs or Voltage In.", full: true);
            lblLinkInInfo = grid.AddHint("");

            DcSection(grid, "Outputs", "Outputs or Voltage Outs set to Variable");
            pnlLinkOutputs = new TableLayoutPanel
            {
                ColumnCount = 3, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0), Padding = new Padding(0),
            };
            pnlLinkOutputs.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, FormGrid.LabelWidth));
            pnlLinkOutputs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            pnlLinkOutputs.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 36));
            grid.AddFull(pnlLinkOutputs, 0);
            btnLinkAddOutput = new ModernButton { Text = "+ Add output", Kind = ButtonKind.Secondary, Size = new Size(110, 28) };
            _tips.SetToolTip(btnLinkAddOutput, "Drive one more output from the same input.");
            btnLinkAddOutput.Click += (s, e) =>
            {
                var names = LinkOutputSelections();
                names.Add(null);
                BuildLinkOutputRows(names);
                _linkOutputRows.Last().Combo.Focus();
            };

            // ── Test ──
            DcSection(grid, "Test (not saved)", "Run this link live with the picked input and outputs");
            btnLinkTest = new ModernButton(); TestButtonStyle.Apply(btnLinkTest);
            lblLinkTestStatus = new Label { Text = "Stopped", ForeColor = Theme.Muted, Font = Theme.Small, UseMnemonic = false };
            grid.AddTestRow(btnLinkTest, lblLinkTestStatus, "Turn the potentiometer (or flip the switch) and watch the outputs follow. Stops when you switch item or page.");

            cboLinkInput.SelectedIndexChanged += (s, e) => UpdateLinkInfo();
            btnLinkTest.Click += async (s, e) => { if (_linkTest == null) await StartLinkTest(); else StopLinkTest(); };
            WhenEditorHidden(grid, StopLinkTest);
            FormClosing += (s, e) => StopLinkTest();

            host.Controls.Add(grid);
            grid.Visible = false;
            pnlAdvancedProperties_Links = host;
            return host;
        }

        // ── Pickers ───────────────────────────────────────────────────────────────
        private static void FillLinkChoices(ComboBox cbo, IEnumerable<PhidgetDevice> entries, string selected)
        {
            cbo.Items.Clear();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in entries)
            {
                string name = LinkNames.VariableOf(e).Trim();
                if (seen.Add(name)) cbo.Items.Add(new LinkChoice { Name = name, Entry = e });   // a Link takes the first one
            }
            if (string.IsNullOrWhiteSpace(selected)) { cbo.SelectedIndex = -1; return; }
            selected = selected.Trim();
            int at = cbo.Items.Cast<LinkChoice>().ToList().FindIndex(c => c.Name == selected);
            if (at < 0) { cbo.Items.Insert(0, new LinkChoice { Name = selected }); at = 0; }   // keep it so it is not lost on save
            cbo.SelectedIndex = at;
        }

        // The link being edited (its index in the config), -1 for a new one
        private int EditedLinkIndex => _activeDeviceCategory == LinkCategory ? (lstDevices.SelectedItem as DeviceListItem)?.Index ?? -1 : -1;

        // The other link (by title) that already reads `entry` as its input or drives it as an output, or null
        private static string OtherLinkUsing(Config cfg, PhidgetDevice entry, int self)
        {
            var links = cfg?.PhidgetsLinkInstances ?? new List<PhidgetsLinkInst>();
            var users = entry is PhidgetsInputInst || entry is PhidgetsVoltageInputInst
                ? LinkNames.LinksReading(cfg, entry) : LinkNames.LinksDriving(cfg, entry);
            var other = users.FirstOrDefault(l => links.IndexOf(l) != self);
            return other == null ? null : LinkNames.TitleOf(other);
        }

        private void FillLinkPickers(string input, IList<string> outputs)
        {
            var cfg = _config.Load();
            int self = EditedLinkIndex;
            FillLinkChoices(cboLinkInput, LinkNames.Inputs(cfg), input);
            foreach (LinkChoice c in cboLinkInput.Items) c.UsedBy = c.Entry == null ? null : OtherLinkUsing(cfg, c.Entry, self);
            cboLinkInput.Invalidate();

            // Every named output can be picked; one dropdown per output the link lists (one empty one for a new link)
            _linkOutputChoices = new List<LinkChoice>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in LinkNames.Outputs(cfg))
            {
                string name = LinkNames.VariableOf(e).Trim();
                if (seen.Add(name)) _linkOutputChoices.Add(new LinkChoice { Name = name, Entry = e, UsedBy = OtherLinkUsing(cfg, e, self) });   // a Link takes the first one
            }
            var names = (outputs ?? new List<string>()).Select(n => n?.Trim()).Where(n => !string.IsNullOrEmpty(n)).Distinct().ToList();
            BuildLinkOutputRows(names.Count > 0 ? names : new List<string> { null });
        }

        // The name each output dropdown holds, in order (null: nothing picked yet)
        private List<string> LinkOutputSelections()
            => _linkOutputRows.Select(r => (r.Combo.SelectedItem as LinkChoice)?.Name).ToList();

        // The outputs picked, in order, each once
        private List<LinkChoice> PickedLinkOutputs()
        {
            var picked = new List<LinkChoice>();
            foreach (var c in _linkOutputRows.Select(r => r.Combo.SelectedItem as LinkChoice))
                if (c != null && !picked.Any(p => p.Name == c.Name)) picked.Add(c);
            return picked;
        }

        // Rebuilds the output rows for `names` (one dropdown each), then the [+ Add output] button
        private void BuildLinkOutputRows(List<string> names)
        {
            pnlLinkOutputs.SuspendLayout();
            try
            {
                var old = pnlLinkOutputs.Controls.Cast<Control>().Where(c => c != btnLinkAddOutput).ToList();
                pnlLinkOutputs.Controls.Clear();
                foreach (var c in old) c.Dispose();
                pnlLinkOutputs.RowStyles.Clear();
                _linkOutputRows.Clear();

                int row = 0;
                for (int i = 0; i < names.Count; i++)
                {
                    var r = new LinkOutputRow
                    {
                        Label = new Label
                        {
                            Text = names.Count == 1 ? "Output" : $"Output {i + 1}", AutoSize = false, Dock = DockStyle.Fill,
                            TextAlign = ContentAlignment.MiddleLeft, Font = Theme.Body, ForeColor = Theme.Text, UseMnemonic = false,
                            Margin = new Padding(0, 2, 6, 2), MinimumSize = new Size(0, 24),
                        },
                        Combo = new ModernComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 2) },
                        // a single output has nothing to remove
                        Remove = names.Count < 2 ? null : new ModernButton { Text = "✕", Kind = ButtonKind.Secondary, Size = new Size(28, 24), Anchor = AnchorStyles.Right, Margin = new Padding(6, 2, 0, 2) },
                        Hint = new Label
                        {
                            AutoSize = true, MaximumSize = new Size(560, 0), Font = Theme.Small, ForeColor = Theme.Muted, UseMnemonic = false,
                            Margin = new Padding(0, 2, 0, 4),
                        },
                    };
                    _tips.SetToolTip(r.Combo, "An output this input drives, by its variable name. Its wiring, on / off values, invert and PWM frequency are edited under Outputs or Voltage Out.");
                    if (r.Remove != null) _tips.SetToolTip(r.Remove, "Remove this output from the link.");

                    pnlLinkOutputs.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    pnlLinkOutputs.Controls.Add(r.Label, 0, row);
                    pnlLinkOutputs.Controls.Add(r.Combo, 1, row);
                    if (r.Remove != null) pnlLinkOutputs.Controls.Add(r.Remove, 2, row);
                    else pnlLinkOutputs.SetColumnSpan(r.Combo, 2);   // nothing to remove: as wide as the other dropdowns
                    row++;
                    pnlLinkOutputs.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                    pnlLinkOutputs.Controls.Add(r.Hint, 0, row);
                    pnlLinkOutputs.SetColumnSpan(r.Hint, 3);
                    row++;

                    _linkOutputRows.Add(r);
                    FillLinkOutputCombo(r, names[i]);
                    r.Combo.DropDown += (s, e) => FillLinkOutputCombo(r, (r.Combo.SelectedItem as LinkChoice)?.Name);
                    r.Combo.SelectedIndexChanged += (s, e) => { if (!_fillingLinkOutputs) UpdateLinkInfo(); };
                    if (r.Remove != null) r.Remove.Click += (s, e) =>
                    {
                        var keep = LinkOutputSelections();
                        keep.RemoveAt(_linkOutputRows.IndexOf(r));
                        BuildLinkOutputRows(keep);
                    };
                }

                pnlLinkOutputs.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                btnLinkAddOutput.Anchor = AnchorStyles.Left;
                btnLinkAddOutput.Margin = new Padding(0, 2, 0, 4);
                pnlLinkOutputs.Controls.Add(btnLinkAddOutput, 1, row);
                pnlLinkOutputs.RowCount = row + 1;
            }
            finally { pnlLinkOutputs.ResumeLayout(true); }
            UpdateLinkInfo();
        }

        // A row's dropdown: every named output the other rows have not picked, with `selected` picked (kept even when no
        // output has that name any more, so it is not lost on save)
        private void FillLinkOutputCombo(LinkOutputRow r, string selected)
        {
            var others = new HashSet<string>(_linkOutputRows.Where(x => x != r)
                .Select(x => (x.Combo.SelectedItem as LinkChoice)?.Name).Where(n => n != null), StringComparer.Ordinal);
            _fillingLinkOutputs = true;
            try
            {
                r.Combo.Items.Clear();
                foreach (var c in _linkOutputChoices.Where(c => !others.Contains(c.Name))) r.Combo.Items.Add(c);
                if (string.IsNullOrEmpty(selected)) { r.Combo.SelectedIndex = -1; return; }
                int at = r.Combo.Items.Cast<LinkChoice>().ToList().FindIndex(c => c.Name == selected);
                if (at < 0) { r.Combo.Items.Insert(0, new LinkChoice { Name = selected }); at = 0; }
                r.Combo.SelectedIndex = at;
            }
            finally { _fillingLinkOutputs = false; }
        }

        private string DescribeLinkEnd(PhidgetDevice d)
        {
            string where = $"{HubSerialText(Hubs(), d.Serial)}, port {PortText(d.HubPort)}, channel {LinkNames.ChannelOf(d)}";
            switch (d)
            {
                case PhidgetsInputInst i:
                    return $"Switch on {where}. Active value {i.InputValue}, inactive {i.OffInputValue} (any value but 0 is on).";
                case PhidgetsVoltageInputInst v:
                    double top = v.OutputPoints != null && v.OutputPoints.Count > 0 ? v.OutputPoints.Max() : 0;
                    return $"Voltage input on {where}. {(v.UseRange ? "Volts" : "Ratio")} through its {v.InterpolationMode.ToString().ToLowerInvariant()} curve, 0 – {top:0.##}.";
                case PhidgetsOutputInst o:
                    string hz = o.Frequency.HasValue ? $", {o.Frequency:0.##} Hz" : "";
                    return $"PWM output on {where}. {o.ValueOff * 100:0.#}% – {o.ValueOn * 100:0.#}%{(o.Inverse == true ? ", inverted" : "")}{hz}.";
                case PhidgetsVoltageOutputInst vo:
                    return $"Voltage output on {where}. Volts = value ÷ {vo.ScaleFactor:0.###} + {vo.Offset:0.###}.";
                default:
                    return "";
            }
        }

        private void UpdateLinkInfo()
        {
            if (lblLinkInInfo == null) return;
            var pick = cboLinkInput.SelectedItem as LinkChoice;
            lblLinkInInfo.Text = pick?.UsedBy != null ? $"Link {pick.UsedBy} already reads this input. Add the outputs to that link instead."
                : pick?.Entry != null ? DescribeLinkEnd(pick.Entry)
                : pick != null ? $"No Input or Voltage In is named '{pick.Name}' any more. Pick another one."
                : cboLinkInput.Items.Count == 0 ? "No named inputs yet. Under Inputs or Voltage In, set Connect to = Variable (name), type a Variable name and save; it then appears here."
                : "Pick the input.";
            lblLinkInInfo.ForeColor = pick != null && (pick.Entry == null || pick.UsedBy != null) ? Theme.Danger : Theme.Muted;

            // The hint under each output: what it is, or what is wrong with it
            foreach (var r in _linkOutputRows)
            {
                var c = r.Combo.SelectedItem as LinkChoice;
                r.Hint.Text = c?.UsedBy != null ? $"Link {c.UsedBy} already drives this output. Pick another one, or remove it from that link first."
                    : c?.Entry != null ? DescribeLinkEnd(c.Entry)
                    : c != null ? $"No Output or Voltage Out is named '{c.Name}' any more. Pick another one."
                    : _linkOutputChoices.Count == 0 ? "No named outputs yet. Under Outputs or Voltage Out, set Connect to = Variable (name), type a Variable name and save; it then appears here."
                    : "Pick the output.";
                r.Hint.ForeColor = c != null && (c.Entry == null || c.UsedBy != null) ? Theme.Danger : Theme.Muted;
            }
            // Another dropdown only helps while some output is left to pick
            if (btnLinkAddOutput != null)
                btnLinkAddOutput.Enabled = _linkOutputRows.All(r => r.Combo.SelectedItem != null) &&
                                           _linkOutputChoices.Any(c => !LinkOutputSelections().Contains(c.Name));
        }

        // ── List / editor wiring ──────────────────────────────────────────────────
        // Columns: the input's hub / port / channel, then the link
        private static string LinkLabel(Config cfg, PhidgetsLinkInst l)
        {
            var input = LinkNames.FindInput(cfg, l.Input);
            string ends = LinkNames.Ends(l);
            string text = !string.IsNullOrWhiteSpace(l.Name) ? $"{l.Name}  ({ends})" : ends;
            var outs = LinkNames.OutputNames(l);
            if (input == null || outs.Count == 0 || outs.Any(n => LinkNames.FindOutput(cfg, n) == null)) text += "  (not found)";
            return BuildDeviceListLabel(input?.Serial ?? 0, input?.HubPort ?? 0, input?.Channel, text);
        }

        private void ResetLinkEditor()
        {
            if (pnlAdvancedProperties_Links == null) return;
            StopLinkTest();
            txtLinkName.Text = "";
            cboLinkInput.Items.Clear();
            _linkOutputChoices = new List<LinkChoice>();
            BuildLinkOutputRows(new List<string> { null });   // updates the hints too
            pnlLinkGrid.Visible = false;
            pnlAdvancedProperties_Links.Visible = false;
        }

        private void ShowLinkPanel()
        {
            SetGeneralPropertiesVisibility(false); // a Link has no hub of its own: its ends carry the wiring
            ShowEditorPanel(pnlAdvancedProperties_Links);
            pnlLinkGrid.Visible = true;
        }

        private void NewLinkEditor()
        {
            ResetLinkEditor();
            FillLinkPickers(null, null);
            lblCardItemTitle.Text = "New Link";
            ShowLinkPanel();
        }

        private void LoadLinkEditor(PhidgetsLinkInst l)
        {
            ResetLinkEditor();
            txtLinkName.Text = l.Name ?? "";
            FillLinkPickers(l.Input, l.Outputs);
            lblCardItemTitle.Text = "Edit Link";
            ShowLinkPanel();
        }

        // Fills `l` from the form; returns false (with a message) when something is missing, or when an input or output
        // already belongs to another link (a channel can only be opened once; a test borrows it from that link instead)
        private bool TryReadLinkEditor(PhidgetsLinkInst l, bool forTest = false)
        {
            var input = cboLinkInput.SelectedItem as LinkChoice;
            var outputs = PickedLinkOutputs();
            if (input == null || outputs.Count == 0)
            {
                MessageBox.Show("Pick the input and at least one output. Only Inputs, Voltage Ins, Outputs and Voltage Outs set to Variable (with a name) can be picked.",
                    "Link", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            var taken = new List<string>();
            if (input.UsedBy != null) taken.Add($"The input {input.Name} is already read by link {input.UsedBy}. Add these outputs to that link instead.");
            foreach (var o in outputs.Where(c => c.UsedBy != null))
                taken.Add($"The output {o.Name} is already driven by link {o.UsedBy}. Pick another one here, or remove it from that link first.");
            if (taken.Count > 0 && !forTest)
            {
                MessageBox.Show(string.Join(Environment.NewLine + Environment.NewLine, taken) + Environment.NewLine + Environment.NewLine +
                    "An input or output can belong to one link only.", "Link", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            l.Name = txtLinkName.Text.NullIfEmpty();
            l.Input = input.Name;
            l.Outputs = outputs.Select(c => c.Name).ToList();
            return true;
        }

        private void SaveLink()
        {
            try
            {
                var cfg = _config.Load() ?? new Config();
                cfg.PhidgetsLinkInstances = cfg.PhidgetsLinkInstances ?? new List<PhidgetsLinkInst>();
                int idx = (lstDevices.SelectedItem as DeviceListItem)?.Index ?? -1;
                var l = EditTarget(cfg.PhidgetsLinkInstances, idx, out int at, out bool isNew);
                if (!TryReadLinkEditor(l))
                {
                    return; // nothing is written; the unsaved target is discarded with this config copy
                }
                StopLinkTest(); // release the test's channels before the link is (re)started
                WriteConfig(cfg);
                DisplayInfoLog("Link saved.");
                ShowEditorStatus("✓ Saved");
                ApplyDeviceChanges(LinkCategory);

                LoadDeviceListForCategory(LinkCategory);
                for (int i = 0; i < lstDevices.Items.Count; i++)
                {
                    if ((lstDevices.Items[i] as DeviceListItem)?.Index == at) { lstDevices.SelectedIndex = i; break; }
                }
            }
            catch (Exception ex) { DisplayErrorLog("Save error: " + ex.Message); }
        }

        // ── Live test ─────────────────────────────────────────────────────────────
        // What a test closed to free its channels, and how to open each again (ReconnectLinksLive runs them)
        private readonly List<Action> _linkTestReconnect = new List<Action>();

        private void Released(Action reopen) { lock (_linkTestReconnect) _linkTestReconnect.Add(reopen); }

        // Frees a channel a running link holds, for an editor test
        private void ReleaseLinksOn(string key)
        {
            if (_devices == null) return;
            foreach (var l in _devices.Links.ToArray())
                if (l.IsRunning && (l.InputKey == key || l.OutputKeys.Contains(key))) { l.Disconnect(); Released(l.Reconnect); }
        }

        private async System.Threading.Tasks.Task StartLinkTest()
        {
            if (_linkTestStarting || _linkTest != null) return;
            var inst = new PhidgetsLinkInst();
            if (!TryReadLinkEditor(inst, forTest: true)) return;
            var cfg = _config.Load();
            var input = LinkNames.FindInput(cfg, inst.Input);

            _linkTestStarting = true;
            _linkTestCancelled = false;
            btnLinkTest.Enabled = false;
            SetLinkTestStatus("Connecting…", Theme.Warning);
            var test = PhidgetsLink.For(inst, cfg);
            var outputs = test.Outputs;
            try
            {
                // Free the channels: running links that hold them, and the entries themselves when they run on their own
                await System.Threading.Tasks.Task.Run(() =>
                {
                    foreach (var key in new[] { test.InputKey }.Concat(test.OutputKeys)) ReleaseLinksOn(key);
                    ReleaseRunningDevicesOn(input);
                    foreach (var o in outputs) ReleaseRunningDevicesOn(o.Entry);
                });

                test.Changed += (x, results) =>
                {
                    if (IsDisposed || !IsHandleCreated) return;
                    string reading = input is PhidgetsInputInst
                        ? (x >= 0.5 ? "ON" : "OFF")
                        : x.ToString("0.000") + ((input as PhidgetsVoltageInputInst)?.UseRange == true ? " V" : "");
                    var shown = new List<string>();
                    for (int i = 0; i < results.Length && i < outputs.Count; i++)
                    {
                        if (outputs[i].Entry == null || outputs[i].Error != null) continue;   // not found / did not open
                        string v = outputs[i].IsVoltage ? $"{results[i]:0.00} V" : $"{results[i] * 100:0.#}%";
                        shown.Add(outputs.Count == 1 ? $"Output {v}" : $"{outputs[i].Name} {v}");
                    }
                    BeginInvoke(new Action(() => SetLinkTestStatus($"Input {reading}  →  {string.Join(", ", shown)}", Theme.Success)));
                };
                if (await test.Start())
                {
                    _linkTest = test;
                    TestButtonStyle.SetRunning(btnLinkTest, true);
                    if (test.LastError != null) SetLinkTestStatus("Running, but not every output: " + test.LastError, Theme.Warning);
                    else SetLinkTestStatus("Running — waiting for input…", Theme.Success);
                }
                else
                {
                    ReconnectLinksLive();
                    SetLinkTestStatus("Could not open: " + test.LastError, Theme.Danger);
                }
            }
            catch (Exception ex)
            {
                test.Stop();
                ReconnectLinksLive();
                SetLinkTestStatus("Test error: " + ex.Message, Theme.Danger);
            }
            finally
            {
                _linkTestStarting = false;
                btnLinkTest.Enabled = true;
            }
            if (_linkTestCancelled) StopLinkTest();
        }

        // A named Input or Output that no link owns runs on its own (following / setting its variable): close it for the test
        private void ReleaseRunningDevicesOn(PhidgetDevice entry)
        {
            if (_devices == null || entry == null) return;
            string key = LinkNames.KeyOf(entry);
            bool Same(PhidgetDevice d) => d != null && LinkNames.KeyOf(d.Serial, d.HubPort, d.Channel) == key;
            if (entry is PhidgetsOutputInst)
                foreach (var o in _devices.Outputs.Where(Same).ToList()) { o.Disconnect(); Released(o.Reconnect); }
            if (entry is PhidgetsInputInst)
                foreach (var i in _devices.Inputs.Where(Same).ToList()) { i.Close(); Released(i.Open); }
        }

        private bool _linkTestCancelled;   // stopped while still connecting

        private void StopLinkTest()
        {
            if (_linkTestStarting) { _linkTestCancelled = true; return; }   // StartLinkTest stops it once it has opened
            var t = _linkTest;
            _linkTest = null;
            t?.Stop();
            ReconnectLinksLive();
            if (btnLinkTest != null && !btnLinkTest.IsDisposed)
            {
                TestButtonStyle.SetRunning(btnLinkTest, false);
                if (t != null) SetLinkTestStatus("Stopped", Theme.Muted);
            }
        }

        // Hand the channels back to the running links (and devices) once a test is done
        private void ReconnectLinksLive()
        {
            List<Action> reopen;
            lock (_linkTestReconnect) { reopen = _linkTestReconnect.ToList(); _linkTestReconnect.Clear(); }
            foreach (var r in reopen) { try { r(); } catch { } }
        }

        private void SetLinkTestStatus(string text, Color color) => LiveTest.SetStatus(lblLinkTestStatus, text, color);
    }
}
