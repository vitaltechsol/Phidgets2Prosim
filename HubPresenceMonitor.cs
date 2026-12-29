using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Phidget22;

namespace Phidgets2Prosim
{
    /// <summary>
    /// What became visible: whole hubs (or USB devices) by serial, and devices that came back on a port of a hub that
    /// stayed there (a motor controller whose own power supply was switched back on, a device plugged in again).
    /// </summary>
    public sealed class Arrivals
    {
        private readonly HashSet<int> _hubs;
        private readonly HashSet<(int Serial, int Port)> _ports;

        public Arrivals(IEnumerable<int> hubs, IEnumerable<(int Serial, int Port)> ports = null)
        {
            _hubs = new HashSet<int>(hubs ?? Enumerable.Empty<int>());
            _ports = new HashSet<(int, int)>((ports ?? Enumerable.Empty<(int, int)>()).Where(p => !_hubs.Contains(p.Item1)));
        }

        public IReadOnlyCollection<int> Hubs => _hubs;
        public IReadOnlyCollection<(int Serial, int Port)> Ports => _ports;
        public bool IsEmpty => _hubs.Count == 0 && _ports.Count == 0;

        /// <summary>True when the device on port <paramref name="hubPort"/> of <paramref name="serial"/> came back.</summary>
        public bool Includes(int serial, int hubPort) => _hubs.Contains(serial) || _ports.Contains((serial, hubPort));

        /// <summary>"Hub 1, 2" / "Hub 3 port 2", for the log.</summary>
        public override string ToString()
        {
            var parts = new List<string>();
            if (_hubs.Count > 0) parts.Add("Hub " + string.Join(", ", _hubs.OrderBy(s => s)));
            parts.AddRange(_ports.OrderBy(p => p.Serial).ThenBy(p => p.Port).Select(p => $"Hub {p.Serial} port {p.Port}"));
            return string.Join(", ", parts);
        }
    }

    /// <summary>
    /// Watches which Phidgets devices are visible (USB or the network servers registered by <see cref="HubManager"/>),
    /// so the dashboard can tell "hub not reachable" apart from "device on the hub not detected", and so the devices of a
    /// hub that comes back (e.g. after losing power) can be re-opened. A device that comes back on a port of a hub that
    /// stayed there (a motor controller whose own power supply was off) is reported too.
    /// A VINT device reports the serial number of the hub it is plugged into, so one counter per serial (and one per
    /// serial and port) is enough. Event driven (the Phidget22 Manager's attach / detach events): nothing is polled.
    /// </summary>
    internal sealed class HubPresenceMonitor : IDisposable
    {
        private readonly object _lock = new object();
        private readonly Dictionary<int, int> _channelsBySerial = new Dictionary<int, int>();
        private readonly Dictionary<(int, int), int> _channelsByPort = new Dictionary<(int, int), int>();
        private Manager _manager;

        // Serials / ports that became visible and have not been reported yet; reported together once nothing new has
        // shown up for _settleMs (hubs on one power supply come back together, and the devices on a hub's ports a moment
        // after it)
        private readonly HashSet<int> _appeared = new HashSet<int>();
        private readonly HashSet<(int Serial, int Port)> _appearedPorts = new HashSet<(int, int)>();
        private readonly Timer _settle;
        private readonly int _settleMs;
        private bool _disposed;

        /// <summary>When watching started; null until <see cref="Start"/> succeeded.</summary>
        public DateTime? StartedAt { get; private set; }

        public event Action<string> ErrorLog;

        /// <summary>
        /// Raised on a pool thread with what became visible: a hub that came back after losing power or its network
        /// connection, or was switched on after the app started (the hubs present when watching starts are reported
        /// too), and devices that came back on the ports of hubs that stayed.
        /// </summary>
        public event Action<Arrivals> Appeared;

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

        /// <summary>True while a VINT device is attached on port <paramref name="hubPort"/> of hub <paramref name="serial"/>.</summary>
        public bool IsPortPresent(int serial, int hubPort)
        {
            lock (_lock) return _channelsByPort.TryGetValue((serial, hubPort), out int n) && n > 0;
        }

        private void Count(Phidget channel, int delta)
        {
            int serial, port = -1;
            try { serial = channel.DeviceSerialNumber; } catch { return; }
            try
            {
                // A device plugged into a VINT port; not the hub's own channels, nor a port used as a digital I/O (those
                // come and go with the hub)
                if (channel.DeviceClass == DeviceClass.VINT && !channel.IsHubPortDevice) port = channel.HubPort;
            }
            catch { }
            OnChannel(serial, delta, port);
        }

        /// <summary>
        /// One channel of <paramref name="serial"/> attached (+1) or detached (-1); <paramref name="hubPort"/> is the port
        /// of the VINT device it belongs to, or -1.
        /// </summary>
        internal void OnChannel(int serial, int delta, int hubPort = -1)
        {
            if (serial <= 0) return;
            lock (_lock)
            {
                _channelsBySerial.TryGetValue(serial, out int n);
                _channelsBySerial[serial] = Math.Max(0, n + delta);

                bool portBack = false;
                if (hubPort >= 0)
                {
                    var key = (serial, hubPort);
                    _channelsByPort.TryGetValue(key, out int p);
                    _channelsByPort[key] = Math.Max(0, p + delta);
                    // A device on a port of a hub that was already there (when the whole hub comes back, it is reported)
                    portBack = p == 0 && delta > 0 && n > 0;
                }

                if (_disposed || delta <= 0) return;
                if (n == 0) _appeared.Add(serial);                   // the first channel of a serial that was not visible
                else if (portBack) _appearedPorts.Add((serial, hubPort));
                else return;
                try { _settle.Change(_settleMs, Timeout.Infinite); } catch (ObjectDisposedException) { }
            }
        }

        private void ReportAppeared()
        {
            Arrivals back;
            lock (_lock)
            {
                // What dropped out again while we waited is reported when it comes back
                var hubs = _appeared.Where(s => _channelsBySerial.TryGetValue(s, out int n) && n > 0).ToList();
                var ports = _appearedPorts.Where(k => _channelsByPort.TryGetValue(k, out int n) && n > 0).ToList();
                _appeared.Clear();
                _appearedPorts.Clear();
                if (_disposed) return;
                back = new Arrivals(hubs, ports);
            }
            if (back.IsEmpty) return;
            try { Appeared?.Invoke(back); }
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
