using System;
using System.Collections.Generic;
using Phidget22;

namespace Phidgets2Prosim
{
    /// <summary>
    /// Manages Phidgets hub configuration: CRUD operations (backed by
    /// ConfigRepository) and runtime network-server registration with Phidget22.
    /// </summary>
    internal class HubManager
    {
        public event Action<string> InfoLog;
        public event Action<string> ErrorLog;

        private readonly ConfigRepository _repo;
        private readonly HashSet<string> _registered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);   // network hosts

        public HubManager(ConfigRepository repo)
        {
            _repo = repo;
        }

        // ── CRUD ─────────────────────────────────────────────────────────────────

        public List<PhidgetsHubInst> GetAll() => _repo.LoadHubs();

        public void Add(PhidgetsHubInst hub)
        {
            var hubs = _repo.LoadHubs();
            hubs.Add(hub);
            _repo.SaveHubs(hubs);
            RaiseInfo("Phidget added: " + hub.Name);
        }

        // By name and serial: two USB Phidgets of the same model have the same name
        public void Delete(string name, int serial)
        {
            var hubs = _repo.LoadHubs();
            hubs.RemoveAll(h => h.Name == name && h.Serial == serial);
            _repo.SaveHubs(hubs);
            RaiseInfo($"Phidget removed: {name} ({serial})");
        }

        public void SaveAll(List<PhidgetsHubInst> hubs)
        {
            _repo.SaveHubs(hubs);
        }

        // ── Runtime registration ─────────────────────────────────────────────────

        /// <summary>
        /// Registers enabled hubs with the Phidget22 network layer: at startup after config is loaded, and when one is added
        /// by hand. A host that is registered already is skipped.
        /// </summary>
        public void RegisterHubs(List<PhidgetsHubInst> hubs)
        {
            if (hubs == null) return;
            foreach (var hub in hubs)
            {
                if (!hub.Enabled || hub.Usb) continue;   // USB: there is no network server to connect to
                lock (_registered) if (!_registered.Add(hub.Name ?? "")) continue;
                try
                {
                    Net.AddServer(hub.Name, hub.Name, 5661, "", 0);
                    Net.EnableServer(hub.Name);
                    RaiseInfo("Hub Added: " + hub.Name + " (Serial: " + hub.Serial + ")");
                }
                catch (Exception ex)
                {
                    lock (_registered) _registered.Remove(hub.Name ?? "");
                    RaiseError("Cannot find Hub " + hub.Name + ": " + ex.Message);
                }
            }
        }

        // ── Helpers ──────────────────────────────────────────────────────────────

        private void RaiseInfo(string msg)  => InfoLog?.Invoke(msg);
        private void RaiseError(string msg) => ErrorLog?.Invoke(msg);
    }
}
