using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    // "Links" category: drives a named output from a named input (no ProSim). The two ends are Inputs / Voltage Ins and
    // Outputs / Voltage Outs set to Variable; all their settings are edited there, so this form only picks them.
    public partial class Form1
    {
        private const string LinkCategory = "Links";

        private Panel pnlAdvancedProperties_Links;
        private FormGrid pnlLinkGrid;
        private TextBox txtLinkName;
        private ComboBox cboLinkInput, cboLinkOutput;
        private Label lblLinkInInfo, lblLinkOutInfo;

        private ModernButton btnLinkTest;
        private Label lblLinkTestStatus;
        private PhidgetsLink _linkTest;
        private bool _linkTestStarting;

        // One entry in the Input / Output dropdowns
        private sealed class LinkChoice
        {
            public string Name;
            public PhidgetDevice Entry;   // null: the name the link has, but no entry carries it (any more)
            public override string ToString() => Entry == null
                ? Name + "  (not found)"
                : $"{Name}  ·  {LinkNames.KindOf(Entry)}";
        }

        private Panel BuildLinkEditor()
        {
            var host = NewEditorPanel();
            var grid = new FormGrid(_tips);
            pnlLinkGrid = grid;

            DcSection(grid, "How links work", "A link connects an input to an output by their variable names (bypassing ProSim)");
                    grid.AddHint("1.  Name the input. Under Inputs (a switch) or Voltage In (a pot), set Connect to = Variable (name) " +
                         "and type a Variable name, for example CabinDimmer. Save it.");
            grid.AddHint("2.  Name the output. Under Outputs or Voltage Out, set Connect to = Variable (name) " +
                         "and type a Variable name, for example CabinLights. Save it.");
            grid.AddHint("3.  Pick them here. Choose CabinDimmer as the Input and CabinLights as the Output below, then Save.");
            grid.AddHint("Tips: only mappings set to Variable with a name appear in the lists.");

            DcSection(grid, "Link", "Drive an output directly from an input (no ProSim)");
            txtLinkName = new ModernTextBox();
            DcRow(grid, "Name (optional)", txtLinkName, "A label for this link, e.g. Cabin light dimmer.", full: true);

            DcSection(grid, "Input", "An Input or Voltage In set to Variable");
            cboLinkInput = new ModernComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            DcRow(grid, "Input", cboLinkInput, "The input that controls the output, by its variable name. Its wiring, curve, range and timing are edited under Inputs or Voltage In.", full: true);
            lblLinkInInfo = grid.AddHint("");

            DcSection(grid, "Output", "An Output or Voltage Out set to Variable");
            cboLinkOutput = new ModernComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            DcRow(grid, "Output", cboLinkOutput, "The output to drive, by its variable name. Its wiring, on / off values, invert and PWM frequency are edited under Outputs or Voltage Out.", full: true);
            lblLinkOutInfo = grid.AddHint("");

            // ── Test ──
            DcSection(grid, "Test (not saved)", "Run this link live with the picked input and output");
            btnLinkTest = new ModernButton(); TestButtonStyle.Apply(btnLinkTest);
            lblLinkTestStatus = new Label { Text = "Stopped", ForeColor = Theme.Muted, Font = Theme.Small, UseMnemonic = false };
            grid.AddTestRow(btnLinkTest, lblLinkTestStatus, "Turn the potentiometer (or flip the switch) and watch the output follow. Stops when you switch item or page.");

            cboLinkInput.SelectedIndexChanged += (s, e) => UpdateLinkInfo();
            cboLinkOutput.SelectedIndexChanged += (s, e) => UpdateLinkInfo();
            btnLinkTest.Click += async (s, e) => { if (_linkTest == null) await StartLinkTest(); else StopLinkTest(); };
            grid.VisibleChanged += (s, e) => { if (!grid.Visible) StopLinkTest(); };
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

        private void FillLinkPickers(string input, string output)
        {
            var cfg = _config.Load();
            FillLinkChoices(cboLinkInput, LinkNames.Inputs(cfg), input);
            FillLinkChoices(cboLinkOutput, LinkNames.Outputs(cfg), output);
            UpdateLinkInfo();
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
            DescribePick(cboLinkInput, lblLinkInInfo, "input", "Input or Voltage In", "Inputs or Voltage In");
            DescribePick(cboLinkOutput, lblLinkOutInfo, "output", "Output or Voltage Out", "Outputs or Voltage Out");
        }

        // The hint under a picker: what the picked entry is, or what to do when there is none
        private void DescribePick(ComboBox cbo, Label lbl, string end, string kinds, string pages)
        {
            var pick = cbo.SelectedItem as LinkChoice;
            lbl.Text = pick?.Entry != null ? DescribeLinkEnd(pick.Entry)
                : pick != null ? $"No {kinds} is named '{pick.Name}' any more. Pick another one."
                : cbo.Items.Count == 0 ? $"No named {end}s yet. Under {pages}, set Connect to = Variable (name), type a Variable name and save; it then appears here."
                : $"Pick the {end}.";
            lbl.ForeColor = pick != null && pick.Entry == null ? Theme.Danger : Theme.Muted;
        }

        // ── List / editor wiring ──────────────────────────────────────────────────
        // Columns: the input's hub / port / channel, then the link
        private static string LinkLabel(Config cfg, PhidgetsLinkInst l)
        {
            var input = LinkNames.FindInput(cfg, l.Input);
            string ends = $"{l.Input ?? "?"} → {l.Output ?? "?"}";
            string text = !string.IsNullOrWhiteSpace(l.Name) ? $"{l.Name}  ({ends})" : ends;
            if (input == null || LinkNames.FindOutput(cfg, l.Output) == null) text += "  (not found)";
            return BuildDeviceListLabel(input?.Serial ?? 0, input?.HubPort ?? 0, input?.Channel, text);
        }

        private void ResetLinkEditor()
        {
            if (pnlAdvancedProperties_Links == null) return;
            StopLinkTest();
            txtLinkName.Text = "";
            cboLinkInput.Items.Clear();
            cboLinkOutput.Items.Clear();
            UpdateLinkInfo();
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
            FillLinkPickers(l.Input, l.Output);
            lblCardItemTitle.Text = "Edit Link";
            ShowLinkPanel();
        }

        // Fills `l` from the form; returns false (with a message) when something is missing
        private bool TryReadLinkEditor(PhidgetsLinkInst l)
        {
            var input = cboLinkInput.SelectedItem as LinkChoice;
            var output = cboLinkOutput.SelectedItem as LinkChoice;
            if (input == null || output == null)
            {
                MessageBox.Show("Pick both the input and the output. Only Inputs, Voltage Ins, Outputs and Voltage Outs set to Variable (with a name) can be picked.",
                    "Link", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            l.Name = txtLinkName.Text.NullIfEmpty();
            l.Input = input.Name;
            l.Output = output.Name;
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
                if (l.IsRunning && (l.InputKey == key || l.OutputKey == key)) { l.Disconnect(); Released(l.Reconnect); }
        }

        private async System.Threading.Tasks.Task StartLinkTest()
        {
            if (_linkTestStarting || _linkTest != null) return;
            var inst = new PhidgetsLinkInst();
            if (!TryReadLinkEditor(inst)) return;
            var cfg = _config.Load();
            var input = LinkNames.FindInput(cfg, inst.Input);
            var output = LinkNames.FindOutput(cfg, inst.Output);

            _linkTestStarting = true;
            btnLinkTest.Enabled = false;
            SetLinkTestStatus("Connecting…", Theme.Warning);
            var test = new PhidgetsLink(inst, input, output);
            try
            {
                // Free the two channels: running links that hold them, and the entries themselves when they run on their own
                await System.Threading.Tasks.Task.Run(() =>
                {
                    foreach (var key in new[] { test.InputKey, test.OutputKey }) ReleaseLinksOn(key);
                    ReleaseRunningDevicesOn(input);
                    ReleaseRunningDevicesOn(output);
                });

                test.Changed += (x, result) =>
                {
                    if (IsDisposed || !IsHandleCreated) return;
                    string reading = input is PhidgetsInputInst
                        ? (x >= 0.5 ? "ON" : "OFF")
                        : x.ToString("0.000") + ((input as PhidgetsVoltageInputInst)?.UseRange == true ? " V" : "");
                    string shown = test.IsVoltageOutput ? $"{result:0.00} V" : $"{result * 100:0.#}%";
                    BeginInvoke(new Action(() => SetLinkTestStatus($"Input {reading}  →  Output {shown}", Theme.Success)));
                };
                if (await test.Start())
                {
                    _linkTest = test;
                    TestButtonStyle.SetRunning(btnLinkTest, true);
                    SetLinkTestStatus("Running — waiting for input…", Theme.Success);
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

        private void StopLinkTest()
        {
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
