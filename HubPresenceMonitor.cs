using System;
using System.Collections.Generic;
using Phidget22;

namespace Phidgets2Prosim
{
    /// <summary>
    /// Watches which Phidgets devices are visible (USB or the network servers registered by <see cref="HubManager"/>),
    /// so the dashboard can tell "hub not reachable" apart from "device on the hub not detected".
    /// A VINT device reports the serial number of the hub it is plugged into, so one counter per serial is enough.
    /// </summary>
    internal sealed class HubPresenceMonitor : IDisposable
    {
        private readonly object _lock = new object();
        private readonly Dictionary<int, int> _channelsBySerial = new Dictionary<int, int>();
        private Manager _manager;

        /// <summary>When watching started; null until <see cref="Start"/> succeeded.</summary>
        public DateTime? StartedAt { get; private set; }

        public event Action<string> ErrorLog;

        public void Start()
        {
            if (_manager != null) return;
            try
            {
                var m = new Manager();
                m.Attach += (s, e) => Count(e.Channel, +1);
                m.Detach += (s, e) => Count(e.Channel, -1);
                m.Open();
                _manager = m;
                StartedAt = DateTime.Now;
            }
            catch (Exception ex)
            {
                ErrorLog?.Invoke("Hub status watcher could not start: " + ex.Message);
            }
        }

        /// <summary>True while at least one channel with this serial (the hub itself or a device on it) is attached.</summary>
        public bool IsPresent(int serial)
        {
            lock (_lock) return _channelsBySerial.TryGetValue(serial, out int n) && n > 0;
        }

        private void Count(Phidget channel, int delta)
        {
            int serial;
            try { serial = channel.DeviceSerialNumber; } catch { return; }
            if (serial <= 0) return;
            lock (_lock)
            {
                _channelsBySerial.TryGetValue(serial, out int n);
                _channelsBySerial[serial] = Math.Max(0, n + delta);
            }
        }

        public void Dispose()
        {
            try { _manager?.Close(); } catch { }
            _manager = null;
        }
    }
}
