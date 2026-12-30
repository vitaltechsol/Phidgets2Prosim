using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Phidget22;

namespace Phidgets2Prosim
{
    internal class DiscoveredHubInfo
    {
        public int Serial { get; set; }
        public string DeviceName { get; set; }
        /// <summary>Network host; null for a Phidget on USB.</summary>
        public string ServerName { get; set; }
        /// <summary>Plugged into this PC by USB.</summary>
        public bool Usb { get; set; }
        /// <summary>A VINT hub: its modules are on numbered ports.</summary>
        public bool HasPorts { get; set; }

        /// <summary>How it is reached: "USB" or its network host.</summary>
        public string Connection => Usb ? "USB" : ServerName;
    }

    internal class HubWorkflowService
    {
        public List<PhidgetsHubInst> CloneConfiguredHubs(IEnumerable<PhidgetsHubInst> hubs)
        {
            return (hubs ?? Enumerable.Empty<PhidgetsHubInst>())
                .Select(h => new PhidgetsHubInst
                {
                    Name = h.Name,
                    Serial = h.Serial,
                    Enabled = h.Enabled,
                    Usb = h.Usb,
                    HasPorts = h.HasPorts
                })
                .ToList();
        }

        /// <summary>
        /// The list entry for a channel the Manager reported, or null when it does not belong in the list. Over the network
        /// only hubs do (their servers also expose other devices, e.g. a Dictionary); on USB every Phidget does, except the
        /// modules on a VINT hub, which are reached through that hub.
        /// </summary>
        internal static DiscoveredHubInfo Describe(DeviceClass deviceClass, int serial, string deviceName, bool local, string serverName)
        {
            if (serial <= 0) return null;
            bool isHub = deviceClass == DeviceClass.Hub;
            if (!isHub && (!local || deviceClass == DeviceClass.VINT || deviceClass == DeviceClass.Dictionary)) return null;

            return new DiscoveredHubInfo
            {
                Serial = serial,
                DeviceName = (deviceName ?? "Unknown").Replace(" Phidget", ""),
                ServerName = local ? null : serverName ?? "Unknown",
                Usb = local,
                HasPorts = isHub,
            };
        }

        /// <summary>Searches the network for hubs and this PC's USB for Phidgets; takes about 4 seconds.</summary>
        public async Task<List<DiscoveredHubInfo>> ScanAsync()
        {
            var discovered = new ConcurrentDictionary<int, DiscoveredHubInfo>();

            await Task.Run(() =>
            {
                try { Net.EnableServerDiscovery(ServerType.DeviceRemote); } catch { }

                var manager = new Manager();
                manager.Attach += (sender, e) =>
                {
                    try
                    {
                        var ch = e.Channel;
                        bool local = ch.IsLocal;
                        // (a local channel has no server to ask for)
                        var found = Describe(ch.DeviceClass, ch.DeviceSerialNumber, ch.DeviceName, local, local ? null : ch.ServerName);
                        if (found == null) return;

                        // A network server on this PC can report a USB hub a second time: the USB one counts
                        discovered.AddOrUpdate(found.Serial, found, (_, known) => known.Usb ? known : found.Usb ? found : known);
                    }
                    catch
                    {
                    }
                };

                manager.Open();
                System.Threading.Thread.Sleep(4000);
                try { manager.Close(); } catch { }
            });

            return discovered.Values
                .OrderBy(h => h.Connection, StringComparer.OrdinalIgnoreCase)
                .ThenBy(h => h.Serial)
                .ToList();
        }

        public bool TryAddDiscoveredHub(List<PhidgetsHubInst> hubs, DiscoveredHubInfo discoveredHub)
        {
            if (hubs == null || discoveredHub == null) return false;
            if (hubs.Any(h => h.Serial == discoveredHub.Serial)) return false;

            hubs.Add(new PhidgetsHubInst
            {
                Name = NameOf(discoveredHub),
                Serial = discoveredHub.Serial,
                Enabled = true,
                Usb = discoveredHub.Usb,
                HasPorts = discoveredHub.Usb && discoveredHub.HasPorts
            });
            return true;
        }

        /// <summary>
        /// Adds a Phidget typed in by hand. <paramref name="name"/> is the server name (or IP address) of a hub, or any name (optional) for a
        /// USB Phidget. Returns what is wrong with the input, or null when it was added.
        /// </summary>
        public string TryAddManual(List<PhidgetsHubInst> hubs, bool usb, string name, string serialText, out PhidgetsHubInst added)
        {
            added = null;
            name = (name ?? "").Trim();
            if (!usb && name.Length == 0) return "Enter the hub's server name or IP address.";
            if (!usb && Uri.CheckHostName(name) == UriHostNameType.Unknown)
                return "Enter only the server name or IP address, without http:// or a port. For example hub5000-MIP-1 or 192.168.1.50.";
            if (!int.TryParse((serialText ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int serial) || serial <= 0)
                return "Enter the serial number (digits only).";

            var same = hubs.FirstOrDefault(h => h.Serial == serial);
            if (same != null) return $"Serial number {serial} is already in your list ({same.Name}).";

            added = new PhidgetsHubInst { Name = name.Length > 0 ? name : "USB Phidget", Serial = serial, Enabled = true, Usb = usb };
            hubs.Add(added);
            return null;
        }

        // A USB Phidget has no network host: it goes by its model
        private static string NameOf(DiscoveredHubInfo d) => d.Usb ? d.DeviceName : d.ServerName;

        /// <summary>
        /// Marks the entries of <paramref name="hubs"/> the search found on USB but that do not say so yet (added by an older
        /// version or by hand). Returns true when one changed.
        /// </summary>
        public bool MarkUsb(List<PhidgetsHubInst> hubs, IEnumerable<DiscoveredHubInfo> discovered)
        {
            bool changed = false;
            foreach (var d in (discovered ?? Enumerable.Empty<DiscoveredHubInfo>()).Where(d => d.Usb))
                foreach (var h in (hubs ?? new List<PhidgetsHubInst>()).Where(h => h.Serial == d.Serial && (!h.Usb || h.HasPorts != d.HasPorts)))
                {
                    h.Usb = true;
                    h.HasPorts = d.HasPorts;
                    h.Enabled = true;   // (USB Phidgets cannot be switched off in the list)
                    if (string.IsNullOrWhiteSpace(h.Name) || h.Name == "local") h.Name = NameOf(d);   // what older versions called them
                    changed = true;
                }
            return changed;
        }

        public bool RemoveConfiguredHubsByName(List<PhidgetsHubInst> hubs, IEnumerable<string> names)
        {
            if (hubs == null || names == null) return false;

            var namesToRemove = new HashSet<string>(
                names.Where(n => !string.IsNullOrWhiteSpace(n)),
                StringComparer.OrdinalIgnoreCase);

            if (namesToRemove.Count == 0) return false;

            int before = hubs.Count;
            hubs.RemoveAll(h => namesToRemove.Contains(h.Name));
            return hubs.Count != before;
        }

        public HashSet<int> GetConfiguredSerials(IEnumerable<PhidgetsHubInst> hubs)
        {
            return new HashSet<int>((hubs ?? Enumerable.Empty<PhidgetsHubInst>())
                .Where(h => h.Serial > 0)
                .Select(h => h.Serial));
        }
    }
}
