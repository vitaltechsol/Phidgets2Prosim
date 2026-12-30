using System;
using System.Collections.Generic;
using System.Linq;

namespace Phidgets2Prosim
{
    /// <summary>Mapping categories, named as on the I/O Mappings page (plus the trim wheel).</summary>
    internal static class DeviceCategories
    {
        public const string Outputs    = "Outputs";
        public const string Gates      = "Gates";
        public const string Audio      = "Audio";
        public const string Inputs     = "Inputs";
        public const string MultiInput = "Multi-Input";
        public const string Encoders   = "Encoders";
        public const string VoltageOut = "Voltage Out";
        public const string VoltageIn  = "Voltage In";
        public const string DCMotors   = "DC Motors";
        public const string BLDCMotors = "BL DC Motors";
        public const string Servos     = "Servos";
        public const string TrimWheel  = "Trim Wheel";
        public const string Links      = "Links";

        /// <summary>Dashboard order.</summary>
        public static readonly string[] All =
            { Outputs, Gates, Audio, Inputs, MultiInput, Encoders, VoltageOut, VoltageIn, DCMotors, BLDCMotors, Servos, TrimWheel, Links };

        /// <summary>Input-side devices are only opened once ProSim is connected.</summary>
        public static bool NeedsProSim(string category) => category == Inputs || category == MultiInput || category == VoltageIn;

        /// <summary>Few but important devices: each hub card lists them one by one.</summary>
        public static bool IsDrive(string category) =>
            category == DCMotors || category == BLDCMotors || category == Servos || category == VoltageOut || category == TrimWheel;

        public static string Singular(string category)
        {
            switch (category)
            {
                case Outputs:    return "Output";
                case Gates:      return "Gate";
                case Inputs:     return "Input";
                case Encoders:   return "Encoder";
                case DCMotors:   return "DC Motor";
                case BLDCMotors: return "BL DC Motor";
                case Servos:     return "Servo";
                case Links:      return "Link";
                default:         return category;
            }
        }
    }

    internal enum Health
    {
        /// <summary>Running.</summary>
        Ok,
        /// <summary>Just opened: still waiting for the device to attach.</summary>
        Starting,
        /// <summary>Not started yet on purpose (inputs wait for ProSim).</summary>
        Waiting,
        /// <summary>Reachable, but something on it is missing.</summary>
        Warning,
        /// <summary>Not detected / not reachable.</summary>
        Failed,
        /// <summary>Disabled or nothing to show.</summary>
        Off,
    }

    /// <summary>One physical connection of a mapping: where it lives and whether it is attached right now.</summary>
    internal sealed class StatusPart
    {
        public StatusPart(int serial, int hubPort, Func<bool> isAttached, Func<bool> isOpening = null)
        {
            Serial = serial;
            HubPort = hubPort;
            IsAttached = isAttached ?? (() => false);
            IsOpening = isOpening ?? (() => false);
        }

        /// <summary>True while the channel's open is still running (queued, opening or retrying): it is not missing yet.</summary>
        public Func<bool> IsOpening { get; }

        public int Serial { get; }
        public int HubPort { get; }
        public Func<bool> IsAttached { get; }
    }

    /// <summary>One configured mapping, as the dashboard sees it.</summary>
    internal sealed class StatusEntry
    {
        public string Category { get; set; }
        public string Name { get; set; }
        public int HubPort { get; set; }
        public int? Channel { get; set; }
        /// <summary>Usually one; a Link has its input and its output (which may be on another hub).</summary>
        public List<StatusPart> Parts { get; } = new List<StatusPart>();
        /// <summary>False: in the config but not opened (yet).</summary>
        public bool Loaded { get; set; } = true;
        public DateTime LoadedAt { get; set; }

        /// <summary>A mapping from the config that has not been opened.</summary>
        public static StatusEntry Planned(string category, string name, int serial, int hubPort, int? channel)
        {
            var e = new StatusEntry { Category = category, Name = name, HubPort = hubPort, Channel = channel, Loaded = false };
            e.Parts.Add(new StatusPart(serial, hubPort, () => false));
            return e;
        }

        /// <summary>Which configured mapping this is (see <see cref="KeyOf"/>); null when unknown.</summary>
        public string Key { get; set; }

        /// <summary>
        /// Identifies a mapping by what it is wired to: its kind, hub serial, port, channel(s) and DataRef. The I/O
        /// Mappings grid computes it from the config entry of each row and looks up the health under the same key, so a
        /// row still matches after the config was edited (until a restart reloads it), and an entry that changed or moved
        /// simply has no match.
        /// </summary>
        public static string KeyOf(object inst)
        {
            switch (inst)
            {
                case null: return null;
                case PhidgetsLinkInst l:
                    return Join(nameof(PhidgetsLinkInst), l.Name, l.Input, string.Join(",", LinkNames.OutputNames(l)));
                case PhidgetsBLDCMotorInst b:
                    return Join(nameof(PhidgetsBLDCMotorInst), b.Serial, b.HubPort, b.RefTargetPos);
                case PhidgetsDCMotorInst d:
                    return Join(nameof(PhidgetsDCMotorInst), d.Serial, d.HubPort, d.RefTargetPos);
                case PhidgetsServoInst s:
                    return Join(nameof(PhidgetsServoInst), s.Serial, s.HubPort, s.Channel, s.RefTargetPos);
                case PhidgetsVoltageOutputInst v:
                    return Join(nameof(PhidgetsVoltageOutputInst), v.Serial, v.HubPort, v.SinChannel, v.ProsimDataRef);
                case PhidgetsMultiInputInst m:
                    return Join(nameof(PhidgetsMultiInputInst), m.Serial, m.HubPort,
                        m.Channels == null ? "" : string.Join(",", m.Channels), m.ProsimDataRef);
                case PhidgetDevice p:
                    return Join(p.GetType().Name, p.Serial, p.HubPort, p.Channel, p.ProsimDataRef);
                default:
                    return null;
            }
        }

        private static string Join(params object[] parts) => string.Join("|", parts.Select(p => p?.ToString().Trim() ?? ""));

        public static string NameOf(string dataRef, string fallback = null)
        {
            if (!string.IsNullOrWhiteSpace(dataRef)) return dataRef.Trim();
            return fallback ?? "(no DataRef)";
        }

        /// <summary>The mappings of <paramref name="category"/> in <paramref name="cfg"/>, none of them opened.</summary>
        public static IEnumerable<StatusEntry> PlannedFromConfig(Config cfg, string category)
        {
            if (cfg == null) yield break;
            var owned = LinkNames.Owned(cfg);   // the entries links open, not their own category
            switch (category)
            {
                case DeviceCategories.Inputs:
                    foreach (var i in cfg.PhidgetsInputInstances ?? new List<PhidgetsInputInst>())
                    {
                        if (LinkNames.LeftToLinks(i, owned)) continue;
                        var e = Planned(category, NameOf(i.ProsimDataRef, i.UserVariable), i.Serial, i.HubPort, i.Channel); e.Key = KeyOf(i); yield return e;
                    }
                    break;
                case DeviceCategories.MultiInput:
                    foreach (var m in cfg.PhidgetsMultiInputInstances ?? new List<PhidgetsMultiInputInst>())
                        { var e = Planned(category, NameOf(m.ProsimDataRef), m.Serial, m.HubPort, null); e.Key = KeyOf(m); yield return e; }
                    break;
                case DeviceCategories.VoltageIn:
                    foreach (var v in cfg.PhidgetsVoltageInputInstances ?? new List<PhidgetsVoltageInputInst>())
                    {
                        if (LinkNames.LeftToLinks(v, owned)) continue;
                        var e = Planned(category, NameOf(v.ProsimDataRef), v.Serial, v.HubPort, v.Channel); e.Key = KeyOf(v); yield return e;
                    }
                    break;
            }
        }
    }

    // ── Snapshot: what the dashboard draws ─────────────────────────────────────────

    internal sealed class DeviceLine
    {
        public string Category { get; set; }
        public string Name { get; set; }
        public int HubPort { get; set; }
        public int? Channel { get; set; }
        public Health Health { get; set; }
    }

    internal sealed class CategoryStatus
    {
        public string Category { get; set; }
        public int Total { get; set; }
        public int Running { get; set; }
        public int Failed { get; set; }
        public int Starting { get; set; }
        public int Waiting { get; set; }
        public Health Health { get; set; }
    }

    internal sealed class HubStatus
    {
        public int Serial { get; set; }
        public string Name { get; set; }
        /// <summary>Not a hub but a device plugged straight into this PC.</summary>
        public bool UsbDevice { get; set; }
        public Health Health { get; set; }
        /// <summary>Short badge text: "Connected", "Not reachable", …</summary>
        public string StateText { get; set; }
        /// <summary>What to do about it (empty when fine).</summary>
        public string Hint { get; set; }
        public int Total { get; set; }
        public int Running { get; set; }
        /// <summary>Mappings whose result is known (running or not detected); the rest are still starting or wait for ProSim.</summary>
        public int Checked { get; set; }
        public List<CategoryStatus> Categories { get; } = new List<CategoryStatus>();
        /// <summary>Motors, voltage outputs and the trim wheel, each listed.</summary>
        public List<DeviceLine> Drives { get; } = new List<DeviceLine>();
        /// <summary>Every other mapping on this hub that is not detected.</summary>
        public List<DeviceLine> Problems { get; } = new List<DeviceLine>();
    }

    internal sealed class StatusSnapshot
    {
        public Health Overall { get; set; }
        public string Headline { get; set; }
        public List<string> Details { get; } = new List<string>();
        public List<CategoryStatus> Categories { get; } = new List<CategoryStatus>();
        public List<HubStatus> Hubs { get; } = new List<HubStatus>();
        public int Total { get; set; }
        public int Running { get; set; }
        /// <summary>The health of each mapping by its <see cref="StatusEntry.Key"/> (Failed wins when two share a key).</summary>
        public Dictionary<string, Health> HealthByKey { get; } = new Dictionary<string, Health>();

        /// <summary>
        /// Everything the dashboard shows, as one string: equal for two snapshots that would look the same, so the board
        /// can skip redrawing when nothing changed (it is refreshed every second).
        /// </summary>
        public string Fingerprint()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(Overall).Append('|').Append(Headline).Append('|').Append(Total).Append('/').Append(Running);
            foreach (var d in Details) sb.Append('|').Append(d);
            foreach (var c in Categories) Add(sb, c);
            foreach (var h in Hubs)
            {
                sb.Append("|H").Append(h.Serial).Append(',').Append(h.Name).Append(',').Append(h.Health).Append(',').Append(h.StateText)
                  .Append(',').Append(h.Hint).Append(',').Append(h.Total).Append(',').Append(h.Running).Append(',').Append(h.Checked);
                foreach (var c in h.Categories) Add(sb, c);
                foreach (var d in h.Drives) Add(sb, 'D', d);
                foreach (var d in h.Problems) Add(sb, 'P', d);
            }
            return sb.ToString();
        }

        private static void Add(System.Text.StringBuilder sb, CategoryStatus c) =>
            sb.Append("|C").Append(c.Category).Append(',').Append(c.Total).Append(',').Append(c.Running).Append(',').Append(c.Failed)
              .Append(',').Append(c.Starting).Append(',').Append(c.Waiting).Append(',').Append(c.Health);

        private static void Add(System.Text.StringBuilder sb, char kind, DeviceLine d) =>
            sb.Append('|').Append(kind).Append(d.Category).Append(',').Append(d.Name).Append(',').Append(d.HubPort)
              .Append(',').Append(d.Channel).Append(',').Append(d.Health);
    }

    /// <summary>
    /// Orders names the way people read them: case-insensitive, with runs of digits compared as numbers
    /// ("hub-OH-2" before "hub-OH-10"). Null sorts first.
    /// </summary>
    internal sealed class NaturalComparer : IComparer<string>
    {
        public static readonly NaturalComparer Instance = new NaturalComparer();

        public int Compare(string a, string b)
        {
            if (ReferenceEquals(a, b)) return 0;
            if (a == null) return -1;
            if (b == null) return 1;
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
                {
                    int si = i, sj = j;
                    while (i < a.Length && char.IsDigit(a[i])) i++;
                    while (j < b.Length && char.IsDigit(b[j])) j++;
                    string na = a.Substring(si, i - si).TrimStart('0'), nb = b.Substring(sj, j - sj).TrimStart('0');
                    int c = na.Length != nb.Length ? na.Length.CompareTo(nb.Length) : string.CompareOrdinal(na, nb);
                    if (c != 0) return c;
                }
                else
                {
                    int c = char.ToUpperInvariant(a[i]).CompareTo(char.ToUpperInvariant(b[j]));
                    if (c != 0) return c;
                    i++; j++;
                }
            }
            int rest = (a.Length - i).CompareTo(b.Length - j);
            return rest != 0 ? rest : string.CompareOrdinal(a, b);
        }
    }

    /// <summary>Turns the tracked mappings + hub presence into the dashboard snapshot. Pure: no UI, no hardware.</summary>
    internal static class StatusBuilder
    {
        /// <summary>How long a freshly opened device (or hub) may take to attach before it counts as missing.</summary>
        public static readonly TimeSpan Grace = TimeSpan.FromSeconds(12);

        /// <param name="hubSeen">Whether the hub with this serial is visible on the network/USB; null when that is unknown.</param>
        /// <param name="hubWatchSince">When hub watching started (hubs get the same grace); null when not started.</param>
        public static StatusSnapshot Build(
            IEnumerable<StatusEntry> entries,
            IEnumerable<PhidgetsHubInst> hubs,
            Func<int, bool> hubSeen,
            DateTime? hubWatchSince,
            bool prosimConnected,
            DateTime now)
        {
            var snap = new StatusSnapshot();
            var all = (entries ?? Enumerable.Empty<StatusEntry>()).Where(e => e != null).ToList();
            var hubList = (hubs ?? Enumerable.Empty<PhidgetsHubInst>()).Where(h => h != null).ToList();

            // Evaluate every part once (each check asks the Phidget library)
            var partOk = new Dictionary<StatusPart, bool>();
            var health = new Dictionary<StatusEntry, Health>();
            foreach (var e in all)
            {
                bool allOk = e.Parts.Count > 0, opening = false;
                foreach (var p in e.Parts)
                {
                    bool ok = e.Loaded && SafeCheck(p.IsAttached);
                    partOk[p] = ok;
                    allOk &= ok;
                    if (!ok && e.Loaded) opening |= SafeCheck(p.IsOpening);
                }
                health[e] = EntryHealth(e, allOk, opening, prosimConnected, now);
                if (e.Key != null && (!snap.HealthByKey.ContainsKey(e.Key) || health[e] == Health.Failed))
                    snap.HealthByKey[e.Key] = health[e];
            }

            // ── Per category ──
            foreach (var cat in DeviceCategories.All)
            {
                var cs = Summarize(cat, all.Where(e => e.Category == cat), health);
                if (cs.Total > 0) snap.Categories.Add(cs);
            }
            snap.Total = all.Count;
            snap.Running = all.Count(e => health[e] == Health.Ok);

            // ── Per hub: configured hubs first (config order), then any other serial a mapping uses ──
            var serials = new List<int>();
            foreach (var h in hubList) if (!serials.Contains(h.Serial)) serials.Add(h.Serial);
            foreach (var e in all)
                foreach (var p in e.Parts)
                    if (!serials.Contains(p.Serial)) serials.Add(p.Serial);

            foreach (int serial in serials)
            {
                var hub = hubList.FirstOrDefault(h => h.Serial == serial);
                var onHub = all.Where(e => e.Parts.Any(p => p.Serial == serial)).ToList();
                bool anyAttached = onHub.SelectMany(e => e.Parts).Any(p => p.Serial == serial && partOk[p]);
                bool? seen = hubSeen == null ? (bool?)null : SafeCheck(() => hubSeen(serial));

                var hs = new HubStatus { Serial = serial };
                hs.UsbDevice = hub != null ? hub.IsUsbDevice
                             : serial > 0 && onHub.All(e => e.Parts.Where(p => p.Serial == serial).All(p => p.HubPort < 0));
                hs.Name = !string.IsNullOrWhiteSpace(hub?.Name) ? hub.Name
                        : serial <= 0 ? "No Phidget selected"
                        : hs.UsbDevice ? "USB device"
                        : hub != null ? "Hub"
                        : "Hub not in your list";
                string it = hs.UsbDevice ? "The device" : "The hub";

                foreach (var cat in DeviceCategories.All)
                {
                    var cs = Summarize(cat, onHub.Where(e => e.Category == cat), health);
                    if (cs.Total > 0) hs.Categories.Add(cs);
                }
                hs.Total = onHub.Count;
                hs.Running = onHub.Count(e => health[e] == Health.Ok);
                hs.Checked = onHub.Count(e => health[e] == Health.Ok || health[e] == Health.Failed);
                foreach (var e in onHub)
                {
                    var line = new DeviceLine { Category = e.Category, Name = e.Name, HubPort = e.HubPort, Channel = e.Channel, Health = health[e] };
                    if (DeviceCategories.IsDrive(e.Category)) hs.Drives.Add(line);
                    else if (health[e] == Health.Failed) hs.Problems.Add(line);
                }

                bool anyFailed = onHub.Any(e => health[e] == Health.Failed);
                bool inGrace = hubWatchSince.HasValue && now - hubWatchSince.Value < Grace;
                bool anyStarting = onHub.Any(e => health[e] == Health.Starting);
                bool anyWaiting = onHub.Any(e => health[e] == Health.Waiting);

                if (serial <= 0)
                {
                    hs.Health = Health.Failed;
                    hs.StateText = "Not selected";
                    hs.Hint = "These mappings have no Phidget selected. Open them on I/O Mappings and pick one.";
                }
                else if (hub != null && !hub.Enabled)
                {
                    hs.Health = onHub.Count > 0 ? Health.Failed : Health.Off;
                    hs.StateText = "Disabled";
                    hs.Hint = onHub.Count > 0 ? "This hub is unticked on the Phidgets page, but mappings use it." : "";
                }
                else if (anyAttached || seen == true)
                {
                    // Green only once every mapping on the hub has been checked
                    if (anyFailed)
                    {
                        hs.Health = Health.Warning;
                        hs.StateText = "Connected";
                        hs.Hint = hs.UsbDevice ? "The device answers, but some of its channels are not detected. Check the channel numbers."
                                               : "The hub answers, but some devices on it are not detected. Check their cables and ports.";
                    }
                    else if (anyStarting)
                    {
                        hs.Health = Health.Starting;
                        hs.StateText = "Checking devices…";
                        hs.Hint = it + (hs.UsbDevice ? " answers. Its channels are still being opened." : " answers. Its devices are still being opened.");
                    }
                    else if (anyWaiting)
                    {
                        hs.Health = Health.Waiting;
                        hs.StateText = "Waits for ProSim";
                        hs.Hint = it + " answers. Its inputs are checked once ProSim connects.";
                    }
                    else
                    {
                        hs.Health = Health.Ok;
                        hs.StateText = "Connected";
                        hs.Hint = "";
                    }
                }
                else if (inGrace || (seen == null && anyStarting))
                {
                    hs.Health = Health.Starting;
                    hs.StateText = "Connecting…";
                    hs.Hint = "";
                }
                else if (seen == null && !anyFailed)
                {
                    // Hub presence unknown (not watched) and nothing on it has been opened yet
                    hs.Health = Health.Waiting;
                    hs.StateText = "Not checked yet";
                    hs.Hint = "";
                }
                else
                {
                    hs.Health = Health.Failed;
                    hs.StateText = "Not reachable";
                    hs.Hint = UnreachableHint(hs);
                }
                snap.Hubs.Add(hs);
            }

            // Configured hubs alphabetically, then the extra cards (USB devices, unknown or missing hubs)
            var ordered = snap.Hubs
                .OrderBy(h => hubList.Any(x => x.Serial == h.Serial) ? 0 : 1)
                .ThenBy(h => h.Name, NaturalComparer.Instance)
                .ThenBy(h => h.Serial)
                .ToList();
            snap.Hubs.Clear();
            snap.Hubs.AddRange(ordered);

            Summarize(snap, all, health, prosimConnected);
            return snap;
        }

        private static string UnreachableHint(HubStatus hs) =>
            hs.UsbDevice
                ? "Check that the device is plugged into this PC."
                : "Check that it is powered and on the same network. Its devices open by themselves once it answers.";

        private static Health EntryHealth(StatusEntry e, bool attached, bool opening, bool prosimConnected, DateTime now)
        {
            if (!e.Loaded)
                return DeviceCategories.NeedsProSim(e.Category) && !prosimConnected ? Health.Waiting : Health.Starting;
            if (attached) return Health.Ok;
            // Still opening (however long its retries take): not missing yet. Otherwise the grace covers channels that
            // attach on their own after opening (outputs).
            if (opening) return Health.Starting;
            return now - e.LoadedAt < Grace ? Health.Starting : Health.Failed;
        }

        private static CategoryStatus Summarize(string category, IEnumerable<StatusEntry> entries, Dictionary<StatusEntry, Health> health)
        {
            var cs = new CategoryStatus { Category = category };
            foreach (var e in entries)
            {
                cs.Total++;
                switch (health[e])
                {
                    case Health.Ok:       cs.Running++;  break;
                    case Health.Failed:   cs.Failed++;   break;
                    case Health.Starting: cs.Starting++; break;
                    case Health.Waiting:  cs.Waiting++;  break;
                }
            }
            cs.Health = cs.Failed > 0 ? Health.Failed
                      : cs.Starting > 0 ? Health.Starting
                      : cs.Waiting > 0 ? Health.Waiting
                      : Health.Ok;
            return cs;
        }

        private static void Summarize(StatusSnapshot snap, List<StatusEntry> all, Dictionary<StatusEntry, Health> health, bool prosimConnected)
        {
            int failed = all.Count(e => health[e] == Health.Failed);
            int starting = all.Count(e => health[e] == Health.Starting);
            int waiting = all.Count(e => health[e] == Health.Waiting);
            var hubsDown = snap.Hubs.Where(h => h.Health == Health.Failed).ToList();
            bool hubsStarting = snap.Hubs.Any(h => h.Health == Health.Starting);

            if (snap.Total == 0 && snap.Hubs.Count == 0)
            {
                snap.Overall = Health.Off;
                snap.Headline = "Nothing set up yet";
                snap.Details.Add("Add your hubs and USB devices on the Phidgets page, then map them on I/O Mappings.");
                return;
            }

            if (failed > 0 || hubsDown.Count > 0)
            {
                snap.Overall = Health.Failed;
                var parts = new List<string>();
                if (hubsDown.Count > 0) parts.Add(hubsDown.Count == 1 ? "1 Phidget not reachable" : hubsDown.Count + " Phidgets not reachable");
                if (failed > 0) parts.Add(failed + " of " + snap.Total + (snap.Total == 1 ? " device" : " devices") + " not detected");
                snap.Headline = string.Join(" · ", parts);

                foreach (var h in hubsDown.Take(3))
                    snap.Details.Add(h.Serial > 0 ? $"{h.Name} ({h.Serial}): {h.StateText.ToLowerInvariant()}. {h.Hint}" : h.Hint);
                if (hubsDown.Count > 3) snap.Details.Add($"…and {hubsDown.Count - 3} more.");

                var missing = snap.Categories.Where(c => c.Failed > 0)
                    .Select(c => c.Failed + " " + (c.Failed == 1 ? DeviceCategories.Singular(c.Category) : c.Category)).ToList();
                if (missing.Count > 0) snap.Details.Add("Not detected: " + string.Join(", ", missing) + ". The Phidget cards below show which ones.");
                if (waiting > 0 && !prosimConnected) snap.Details.Add(waiting + " inputs start when ProSim connects.");
                return;
            }

            if (starting > 0 || hubsStarting)
            {
                snap.Overall = Health.Starting;
                snap.Headline = "Starting up…";
                snap.Details.Add($"{snap.Running} of {snap.Total} devices running so far.");
                return;
            }

            if (waiting > 0)
            {
                snap.Overall = Health.Waiting;
                snap.Headline = "Waiting for ProSim";
                snap.Details.Add($"{snap.Running} of {snap.Total} devices running. {waiting} inputs start when ProSim connects.");
                return;
            }

            snap.Overall = Health.Ok;
            snap.Headline = snap.Total == 1 ? "The device is running" : $"All {snap.Total} devices running";
            int reached = snap.Hubs.Count(h => h.Health == Health.Ok);
            if (reached > 0) snap.Details.Add(reached == 1 ? "1 Phidget connected." : reached + " Phidgets connected.");
        }

        private static bool SafeCheck(Func<bool> f)
        {
            try { return f(); } catch { return false; }
        }
    }
}
