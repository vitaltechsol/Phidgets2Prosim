using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Phidget22;

namespace Phidgets2Prosim
{
    /// <summary>
    /// Watches which Phidgets devices are visible (USB or the network servers registered by <see cref="HubManager"/>),
    /// so the dashboard can tell "hub not reachable" apart from "device on the hub not detected", and so the devices of a
    /// hub that comes back (e.g. after losing power) can be re-opened.
    /// A VINT device reports the serial number of the hub it is plugged into, so one counter per serial is enough.
    /// Event driven (the Phidget22 Manager's attach / detach events): nothing is polled.
    /// </summary>
    internal sealed class HubPresenceMonitor : IDisposable
    {
        private readonly object _lock = new object();
        private readonly Dictionary<int, int> _channelsBySerial = new Dictionary<int, int>();
        private Manager _manager;

        // Serials that became visible and have not been reported yet; reported together once no new one has shown up
        // for _settleMs (hubs on one power supply come back together, and the devices on a hub's ports a moment after it)
        private readonly HashSet<int> _appeared = new HashSet<int>();
        private readonly Timer _settle;
        private readonly int _settleMs;
        private bool _disposed;

        /// <summary>When watching started; null until <see cref="Start"/> succeeded.</summary>
        public DateTime? StartedAt { get; private set; }

        public event Action<string> ErrorLog;

        /// <summary>
        /// Raised on a pool thread with the serials of the hubs that became visible: one that came back after losing power
        /// or its network connection, or was switched on after the app started. The hubs present when watching starts are
        /// reported too.
        /// </summary>
        public event Action<int[]> HubsAppeared;

        public HubPresenceMonitor(int settleMs = 2000)
        {
            _settleMs = settleMs;
            _settle = new Timer(_ => ReportAppeared(), null, Timeout.Infinite, Timeout.Infinite);
        }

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
            OnChannel(serial, delta);
        }

        /// <summary>One channel of <paramref name="serial"/> attached (+1) or detached (-1).</summary>
        internal void OnChannel(int serial, int delta)
        {
            if (serial <= 0) return;
            lock (_lock)
            {
                _channelsBySerial.TryGetValue(serial, out int n);
                _channelsBySerial[serial] = Math.Max(0, n + delta);
                if (n > 0 || delta <= 0 || _disposed) return;   // only the first channel of a serial that was not visible
                _appeared.Add(serial);
                try { _settle.Change(_settleMs, Timeout.Infinite); } catch (ObjectDisposedException) { }
            }
        }

        private void ReportAppeared()
        {
            int[] serials;
            lock (_lock)
            {
                // A hub that dropped out again while we waited is reported when it comes back
                serials = _appeared.Where(s => _channelsBySerial.TryGetValue(s, out int n) && n > 0).ToArray();
                _appeared.Clear();
                if (_disposed) return;
            }
            if (serials.Length == 0) return;
            try { HubsAppeared?.Invoke(serials); }
            catch (Exception ex) { ErrorLog?.Invoke("Hub reconnect handling failed: " + ex.Message); }
        }

        public void Dispose()
        {
            lock (_lock) _disposed = true;
            try { _settle.Dispose(); } catch { }
            try { _manager?.Close(); } catch { }
            _manager = null;
        }
    }
}
