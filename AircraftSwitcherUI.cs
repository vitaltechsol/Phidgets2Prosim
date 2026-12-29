using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    /// <summary>
    /// Which aircraft the cockpit is connected to: the list in the sidebar and switching between them, and the row in the
    /// I/O Mappings form that shows what a ProSim ref is on the aircraft in use.
    /// </summary>
    public partial class Form1
    {
        private readonly AircraftStore _aircraftStore = new AircraftStore();
        private List<AircraftProfile> _aircraft = new List<AircraftProfile>();
        private volatile bool _waitingForMsfs;      // connects (again) by itself until the user stops it
        private bool _fillingAircraft;

        private ModernComboBox cboAircraft;
        private Label lblAircraftList;
        private ModernComboBox cboControlType;
        private bool _chosen;                       // false until the user says what they fly (the first start)
        private LinkLabel lnkDeviceAircraft;

        private void InitializeAircraftSwitcher(int top)
        {
            lblAircraftList = new Label
            {
                Text = "AIRCRAFT", Font = new Font("Segoe UI Semibold", 7F), ForeColor = Theme.SidebarText, AutoSize = true,
                Location = new Point(17, top), BackColor = Color.Transparent,
            };
            cboAircraft = new ModernComboBox { Location = new Point(18, top + 16), Width = 132 };
            _tips.SetToolTip(cboAircraft, "The simulator and aircraft the cockpit is connected to. The hardware settings are the same for all of them.");
            pnlSidebar.Controls.Add(lblAircraftList);
            pnlSidebar.Controls.Add(cboAircraft);
        }

        // Before the simulator is connected and before any device is made
        private void InitAircraft()
        {
            _aircraftStore.ErrorLog += DisplayErrorLog;
            _aircraft = _aircraftStore.LoadAll();
            string name = _config.LoadAircraft();
            _chosen = name.Length > 0 || IsInUse(_config.Load());
            var chosen = _aircraft.FirstOrDefault(a => AircraftStore.SameName(a.Name, name));
            if (chosen == null && name.Length > 0 && !AircraftStore.SameName(name, SimService.ProSimName))
                DisplayErrorLog($"The aircraft '{name}' was not found in the aircraft folder. Using ProSim.");
            _sim.Select(chosen);
            AircraftRefs.Sim = _sim;
            if (!_chosen) SimName.Current = "the simulator";

            ShowMsfsAddress(_config.LoadMsfsAddress());
            _sim.Msfs.NotMapped += moved => _lastNotMapped = moved;
            FillAircraftList();
            cboAircraft.SelectedIndexChanged += (s, e) =>
            {
                if (_fillingAircraft) return;
                int i = cboAircraft.SelectedIndex - (_chosen ? 0 : 1);
                if (i < 0) return;
                if (i <= _aircraft.Count) { SwitchAircraft(i <= 0 ? null : _aircraft[i - 1]); return; }
                // "Add aircraft…"
                FillAircraftList();
                _choosing = true;
                btnNavAircraft.PerformClick();
            };
            WireAircraftPage();
            txtDeviceProsimRef.TextChanged += (s, e) => UpdateRefRow();
            txtDeviceProsimRef.KeyShown += UpdateRefRow;
            lnkDeviceAircraft.LinkClicked += (s, e) => OnAircraftLink();
            txtInputValue.ValueChanged += (s, e) => { _refRowFor = null; UpdateRefRow(); };
            txtOffInputValue.ValueChanged += (s, e) => { _refRowFor = null; UpdateRefRow(); };
            ShowConnectionBar();
            ShowSourceNames();
        }

        // A config from before there was a choice belongs to ProSim; a blank one belongs to nobody yet
        private static bool IsInUse(Config cfg)
        {
            string ip = cfg?.GeneralConfig?.ProSimIP;
            return cfg != null && (RefCollector.Collect(cfg).Count > 0 || cfg.PhidgetsHubsInstances?.Count > 0 || !string.IsNullOrWhiteSpace(ip) && ip.Trim() != "127.0.0.1");
        }

        private void FillAircraftList()
        {
            _fillingAircraft = true;
            try
            {
                cboAircraft.Items.Clear();
                if (!_chosen) cboAircraft.Items.Add("Choose…");
                cboAircraft.Items.Add(SimService.ProSimName);
                foreach (var a in _aircraft) cboAircraft.Items.Add(a.Name);
                cboAircraft.Items.Add("Add aircraft…");
                cboAircraft.SelectedIndex = !_chosen || _sim.Aircraft == null ? 0 : _aircraft.IndexOf(_sim.Aircraft) + 1;
            }
            finally { _fillingAircraft = false; }
        }

        // ProSim has an IP address, Flight Simulator an IP address (empty: this PC) and a port
        private void ShowConnectionBar()
        {
            bool prosim = _chosen && _sim.UsesProSim;
            bool msfs = !_sim.UsesProSim;
            txtProsimIP.Visible = prosim;
            txtMsfsIP.Visible = lblMsfsPort.Visible = txtMsfsPort.Visible = msfs;
            btnSaveProsimIP.Visible = prosim || msfs;
            lblProsimIPLabelOnDash.Text = prosim ? "ProSim IP" : msfs ? "MSFS IP" : "No aircraft chosen";
        }

        private void ShowNothingChosen()
        {
            connectionStatusLabel.Text = "● NOT CONNECTED";
            connectionStatusLabel.ForeColor = Theme.Disabled;
            btnConnectProsim.Text = "Choose aircraft";
            btnConnectProsim.Kind = ButtonKind.Primary;
            btnConnectProsim.Enabled = true;
        }

        // ── Connecting to Flight Simulator ───────────────────────────────────────

        // The address typed on the dashboard, or null after telling what is wrong with it
        private SimConnectAddress ReadMsfsAddress()
        {
            if (SimConnectAddress.TryParse(txtMsfsIP.Text, txtMsfsPort.Text, out var a, out string problem)) return a;
            MessageBox.Show(problem, "Flight Simulator", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return null;
        }

        private void ShowMsfsAddress(SimConnectAddress a)
        {
            txtMsfsIP.Text = a.Host;
            txtMsfsPort.Text = a.Port.ToString();
        }

        // Saves the address and uses it right away
        private void SaveMsfsAddress()
        {
            var a = ReadMsfsAddress();
            if (a == null) return;
            _config.SaveMsfsAddress(a);
            ShowMsfsAddress(a);
            if (a.ToString() == _sim.Msfs.Address.ToString() || !_sim.IsConnected && !_waitingForMsfs) return;
            DisconnectSim();
            ConnectSim();
        }

        private void ConnectMsfs()
        {
            var address = ReadMsfsAddress();
            if (address == null) { UpdateStatusLabel(); return; }
            _sim.Msfs.Address = address;
            _waitingForMsfs = true;
            ShowWaitingForMsfs();
            _ = _sim.ConnectAsync(null);
        }

        private void ShowWaitingForMsfs()
        {
            connectionStatusLabel.Text = "● WAITING FOR MSFS";
            connectionStatusLabel.ForeColor = Color.FromArgb(14, 165, 233);
            btnConnectProsim.Text = "Stop";
            btnConnectProsim.Kind = ButtonKind.Secondary;
            btnConnectProsim.Enabled = true;
        }

        // ── Switching ────────────────────────────────────────────────────────────

        /// <summary>Uses another aircraft (null = ProSim). The Phidgets stay open; only the inputs are read again.</summary>
        private void SwitchAircraft(AircraftProfile aircraft)
        {
            _choosing = _showRefs = false;
            if (!_chosen || !ReferenceEquals(aircraft, _sim.Aircraft))
            {
                bool first = !_chosen;
                _chosen = true;
                bool loading = btnConnectProsim.Text == "Loading...";   // still starting up: it connects when the outputs are open
                bool connect = first || _sim.IsConnected || btnConnectProsim.Text != "Connect";
                DisconnectSim();
                _sim.Select(aircraft);
                _config.SaveAircraft(_sim.Name);
                DisplayInfoLog("Aircraft: " + _sim.Name);
                ShowConnectionBar();
                if (loading) { btnConnectProsim.Text = "Loading..."; btnConnectProsim.Enabled = false; }
                else if (connect) ConnectSim();
            }
            FillAircraftList();
            _use = null;
            _suggestedFor = null;
            _suggested = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (pnlPageAircraft.Visible) PausePainting(pnlPageAircraft, ShowAircraftPage);
            ShowSourceNames();
            foreach (var box in RefBoxes()) box.ShowKey();
            _refRowFor = null;
            UpdateRefRow();
            ShowFailedRows();
            RefreshStatusBoard();
        }

        // ── I/O Mappings: the reference of the aircraft in use ───────────────────

        // How a mapping category turns the DataRef box into a full ProSim name (as PhidgetsDeviceService does)
        internal static string FullRef(string category, string text)
        {
            text = (text ?? "").Trim();
            if (text.Length == 0 || text == "test") return null;
            string prefix;
            switch (category)
            {
                case "Outputs":     prefix = ProsimRefCatalog.Indicators; break;
                case "Inputs":
                case "Multi-Input": prefix = ProsimRefCatalog.Switches; break;
                case "Gates":       prefix = ProsimRefCatalog.Gates; break;
                case "Audio":       prefix = ProsimRefCatalog.Audio; break;
                case "Voltage In":  prefix = ProsimRefCatalog.Analog; break;
                case "Voltage Out": prefix = ProsimRefCatalog.Gauges; break;
                case "Encoders":    prefix = "system.encoders."; break;
                case "Buttons":     return PhidgetsButton.FullRef(text);
                default:            return null;
            }
            return text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? text : prefix + text;
        }

        private static bool WritesRef(string category) =>
            category == "Inputs" || category == "Multi-Input" || category == "Voltage In" || category == "Encoders" || category == "Buttons";

        private IEnumerable<ProsimRefBox> RefBoxes() => new[]
        {
            txtDeviceProsimRef, txtInputRef2, txtInputRef3, txtOutputRefOff, txtOutputRef2, txtDcRefTarget, txtDcRefFwd, txtDcRefBwd,
            txtBldcRefTurnOn, txtBldcRefTurnOn2, txtBldcRefCurrentPos, txtBldcRefTargetPos,
        }.Where(b => b != null);

        // "ProSim DataRef" or "PMDG 737 ref"
        private void ShowSourceNames()
        {
            string source = _sim.UsesProSim ? "ProSim DataRef" : _sim.Name;
            if (!Equals(cboDeviceSource.Items[0], source)) cboDeviceSource.Items[0] = source;
            pnlGeneralProperties.LabelOf(txtDeviceProsimRef).Text = _sim.UsesProSim ? source : source + " ref";
        }

        // What most people need to choose from; the others can be set on the Aircraft page
        internal static readonly KeyValuePair<WriteAction, string>[] ControlTexts =
        {
            new KeyValuePair<WriteAction, string>(WriteAction.Position, "Switch, selector or axis: sends its position"),
            new KeyValuePair<WriteAction, string>(WriteAction.Hold, "Push button: held while it is pressed"),
            new KeyValuePair<WriteAction, string>(WriteAction.Push, "Push button: one click"),
            new KeyValuePair<WriteAction, string>(WriteAction.Toggle, "Clicks until the aircraft has the position"),
            new KeyValuePair<WriteAction, string>(WriteAction.Wheel, "Knob: one click per step"),
        };

        private string _refRowFor;   // the ref the rows under the box show

        // What the reference means: the control type, its positions, and the ProSim name when the mapping has one
        private void UpdateRefRow()
        {
            if (cboControlType == null || pnlGeneralProperties == null) return;
            string key = txtDeviceProsimRef.Key, text = txtDeviceProsimRef.Text.Trim();
            string full = VariableSource || !AircraftRefs.Active ? null : FullRef(_activeDeviceCategory, key);
            string state = full + "|" + text;
            if (state == _refRowFor) return;
            _refRowFor = state;

            bool writes = WritesRef(_activeDeviceCategory);
            bool ownLeft = !AircraftRefs.Active && !VariableSource && text.Length == 0 && OwnRef.Is(key);
            bool prosimNamed = full != null && !OwnRef.Is(key);
            pnlGeneralProperties.SetVisible(cboControlType, full != null && text.Length > 0 && writes && _activeDeviceCategory != "Encoders" && _activeDeviceCategory != "Voltage In");
            string info = "", link = "";
            Color color = Theme.Muted;
            if (full != null)
            {
                var catalog = _sim.Catalog;
                if (text.Length == 0)
                {
                    _valuesSetFor = null;
                    string s = catalog?.SuggestBest(full, DescriptionOf(full), writes)?.Ref;
                    info = (prosimNamed ? "ProSim: " + key + ". " : "") + $"Select a {_sim.Name} reference. ";
                    link = s != null ? "Use " + s : "";
                    color = Theme.Warning;
                }
                else
                {
                    var m = _sim.Aircraft.Find(full);
                    bool saved = MappedTo(m, new RefUse { Name = full, Writes = writes }) == text;
                    if (writes) cboControlType.SelectedIndex = Array.FindIndex(ControlTexts, t => t.Key == (saved ? m.Write : catalog?.NewWrite(full, DescriptionOf(full), text))?.Action);
                    if (catalog != null && !catalog.IsKnown(text)) { info = _sim.Name + " has no reference with this name."; color = Theme.Danger; }
                    else
                    {
                        var labels = catalog?.LabelsFor(text);
                        if (prosimNamed) { info = "ProSim: " + key + ". "; link = "Values"; }
                        else if (labels?.Count > 0 && _activeDeviceCategory == "Inputs")
                        {
                            if (lstDevices.SelectedItem == null && _valuesSetFor != text) { _valuesSetFor = text; SetOnOffValues(labels); }
                            string Meaning(decimal v) => v + (labels.TryGetValue((int)v, out string l) ? " (" + l + ")" : "");
                            info = $"On sends {Meaning(txtInputValue.Value)}, off sends {Meaning(txtOffInputValue.Value)}. ";
                            link = "Change";
                        }
                        else if (labels?.Count > 0) info = "Values: " + string.Join(", ", labels.OrderBy(l => l.Key).Select(l => l.Key + " " + l.Value));
                        else info = catalog?.Find(text)?.Description ?? "";
                    }
                }
            }
            else if (ownLeft) { info = $"Made for {OwnRef.Show(key)}. Select a ProSim reference to use it with ProSim too."; color = Theme.Warning; }

            lnkDeviceAircraft.Text = info + link;
            lnkDeviceAircraft.LinkArea = new LinkArea(info.Length, link.Length);
            lnkDeviceAircraft.ForeColor = color;
            lnkDeviceAircraft.Visible = lnkDeviceAircraft.Text.Length > 0;
        }

        private string _valuesSetFor;   // the ref the on and off values were filled in for

        // The numbers of ON and OFF are not 1 and 0 for every switch. Only for an input that still has the usual ones.
        private void SetOnOffValues(Dictionary<int, string> labels)
        {
            if (txtInputValue.Value != 1 || txtOffInputValue.Value != 0) return;
            int? Number(string label) => labels.Where(l => string.Equals(l.Value.Trim(), label, StringComparison.OrdinalIgnoreCase)).Select(l => (int?)l.Key).FirstOrDefault();
            int? on = Number("on"), off = Number(Pmdg737Controls.Center) ?? Number("off");   // (a spring-loaded switch goes back to its center)
            if (on == null || off == null) return;
            txtInputValue.Value = on.Value;
            txtOffInputValue.Value = off.Value;
        }

        private void OnAircraftLink()
        {
            string link = lnkDeviceAircraft.Text.Substring(lnkDeviceAircraft.LinkArea.Start);
            if (link.StartsWith("Use ")) txtDeviceProsimRef.Text = link.Substring(4);
            else if (link == "Change")
            {
                SetAdvancedOpen(true);   // shows the values and their meaning
                txtInputValue.Focus();
                _tips.Show(string.Join("\n", ValueLabels().OrderBy(l => l.Key).Select(l => l.Key + "  " + l.Value)), txtInputValue, 0, txtInputValue.Height + 4, 8000);
            }
            else ShowRefOnAircraftPage(FullRef(_activeDeviceCategory, txtDeviceProsimRef.Key));
        }

        /// <summary>What the values of the reference in the form mean ({0:"Off", 1:"On"}).</summary>
        private Dictionary<int, string> ValueLabels()
        {
            string key = txtDeviceProsimRef.Key;
            return AircraftRefs.Active && (key.Length == 0 || OwnRef.Is(key))
                ? _sim.Catalog?.LabelsFor(txtDeviceProsimRef.Text) ?? new Dictionary<int, string>()
                : ProsimRefCatalog.ParseValueLabels(ProsimRefCatalog.Find(key)?.Description);
        }

        private void ShowRefOnAircraftPage(string name)
        {
            txtAircraftSearch.Clear();
            _refFilter = "All";
            SelectRefTab();
            _showRefs = true;
            _use = new RefUse { Name = name };   // selected when the list is filled
            btnNavAircraft.PerformClick();
        }

        // ── Saving references ────────────────────────────────────────────────────

        // BL DC motors work with the 0 - 255 of ProSim's throttle; a lever of Flight Simulator has 0 - 100
        private static readonly Action<ReadMap, AircraftItem> MotorRange = (map, item) =>
        {
            if (AircraftCatalog.TryRange(item?.Description, out double min, out double max) && map.Scale == 1 && map.Offset == 0)
            {
                map.Scale = Math.Round(255 / (max - min), 6);
                map.Offset = Math.Round(-min * map.Scale, 6);
            }
        };

        private void SaveDeviceRefs()
        {
            if (VariableSource) return;
            var action = cboControlType.Visible && cboControlType.SelectedIndex >= 0 ? ControlTexts[cboControlType.SelectedIndex].Key : (WriteAction?)null;
            string full = txtDeviceProsimRef.FullName(txtDeviceProsimRef.Key);
            var boxes = new List<ProsimRefBox> { txtDeviceProsimRef };
            if (_activeDeviceCategory == "Inputs") { boxes.Add(txtInputRef2); boxes.Add(txtInputRef3); }
            if (IsOutputCategory(_activeDeviceCategory)) boxes.Add(txtOutputRefOff);
            if (_activeDeviceCategory == "Gates") boxes.Add(txtOutputRef2);
            SaveRefs(null, action, full, boxes);
        }

        private void SaveRefs(Action<ReadMap, AircraftItem> adjust, params ProsimRefBox[] boxes) => SaveRefs(adjust, null, null, boxes);

        // Keeps what the boxes show for the aircraft in use. Settings made on the Aircraft page stay while the reference stays the same.
        private void SaveRefs(Action<ReadMap, AircraftItem> adjust, WriteAction? action, string actionFor, IEnumerable<ProsimRefBox> boxes)
        {
            var p = _sim.Aircraft;
            bool changed = false;
            foreach (var box in boxes)
            {
                string key = box.Key, full = box.FullName(key), text = box.Text.Trim();
                if (full == null) continue;
                if (p == null) { KeepForOtherAircraft(box, full); continue; }
                string now = AircraftRefs.Get(full, box.Writes) ?? "";
                if (text != now)
                {
                    if (text.Length > 0)
                    {
                        SetDefaultMapping(p, _sim.Catalog, new RefUse { Name = full, Writes = box.Writes }, text);
                        if (!box.Writes && OwnRef.Is(full)) adjust?.Invoke(p.Find(full).Read, _sim.Catalog?.Find(text));
                    }
                    else
                    {
                        var m = p.Find(full);
                        if (box.Writes) m.Write = null; else m.Read = null;
                        if (m.Write == null && m.Read == null) p.Mappings.Remove(m);
                    }
                    changed = true;
                }
                var w = box.Writes ? p.Find(full)?.Write : null;
                if (action != null && full == actionFor && w != null && w.Action != action) { w.Action = action.Value; changed = true; }
            }
            if (changed) StoreMappings();
        }

        // A mapping made for an aircraft gets its ProSim name: the aircraft keep working with the new name
        private void KeepForOtherAircraft(ProsimRefBox box, string full)
        {
            string old = box.FullName(box.LoadedKey);
            if (!OwnRef.Is(old) || OwnRef.Is(full)) return;
            foreach (var p in _aircraft)
            {
                var m = p.Find(old);
                string to = box.Writes ? m?.Write?.Ref : m?.Read?.Ref;
                if (to == null || p.Find(full) != null) continue;
                SetDefaultMapping(p, AircraftCatalog.Load(p, out _), new RefUse { Name = full, Writes = box.Writes }, to);
                try { _aircraftStore.Save(p); }
                catch (Exception ex) { DisplayErrorLog($"Could not save {p.Name}: {ex.Message}"); }
            }
        }

        private volatile string _lastNotMapped;   // the last control that was moved without having a reference

        // Tells on the dashboard why some controls do nothing in the aircraft
        private void AddNotMapped(StatusSnapshot snapshot, Config cfg)
        {
            var p = _sim.Aircraft;
            if (_sim.UsesProSim || p == null || cfg == null) return;
            int n = RefCollector.Collect(cfg).Count(u => u.Writes && p.NeedsMapping(u));
            if (n == 0) return;
            string last = _lastNotMapped;
            if (last != null && p.NeedsMapping(new RefUse { Name = last, Writes = true }))
                snapshot.Details.Add($"You moved {OwnRef.Show(last).Split('.').Last()}: it has no {p.Name} reference, so nothing was sent.");
            snapshot.Details.Add((n == 1 ? "1 input does" : n + " inputs do") + $" nothing in the {p.Name} yet: no reference is selected. See the Aircraft page for suggestions.");
        }

        // The rows on the I/O Mappings list that still need a reference for the aircraft in use
        private bool NeedsAircraftRef(DeviceListItem item)
        {
            if (!(item.Tag is PhidgetDevice d)) return false;
            string name = FullRef(_activeDeviceCategory, d.ProsimDataRef);
            if (_sim.UsesProSim) return OwnRef.Is(name);
            return name != null && _sim.Aircraft.NeedsMapping(new RefUse { Name = name, Writes = WritesRef(_activeDeviceCategory) });
        }
    }
}
