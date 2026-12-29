using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Phidgets2Prosim
{
    internal enum AircraftRefKind { None, PmdgVariable, PmdgEvent, SimVar, SimEvent }

    /// <summary>
    /// The name of something in an aircraft, as it is written in a mapping:
    /// <code>
    /// ELEC_BusPowered[2]          a PMDG variable
    /// EVT_OH_LIGHTS_TAXI, #69749  a PMDG cockpit event
    /// A:GENERAL ENG RPM:1, rpm    a Flight Simulator variable (with its unit)
    /// L:MyVar                     a local variable of the aircraft
    /// K:PARKING_BRAKES            a Flight Simulator event
    /// </code>
    /// </summary>
    internal struct AircraftRef
    {
        public AircraftRefKind Kind;
        public string Name;
        public string Unit;

        public bool IsEvent => Kind == AircraftRefKind.PmdgEvent || Kind == AircraftRefKind.SimEvent;

        public static AircraftRef Parse(string text)
        {
            string t = (text ?? "").Trim();
            if (t.Length == 0) return default(AircraftRef);
            string prefix = t.Length > 1 && t[1] == ':' ? t.Substring(0, 2).ToUpperInvariant() : "";
            if (prefix == "K:") return new AircraftRef { Kind = AircraftRefKind.SimEvent, Name = t.Substring(2).Trim() };
            if (prefix == "A:" || prefix == "L:")
            {
                string name = t.Substring(2), unit = "number";
                int comma = name.LastIndexOf(',');
                if (comma >= 0) { unit = name.Substring(comma + 1).Trim(); name = name.Substring(0, comma); }
                return new AircraftRef { Kind = AircraftRefKind.SimVar, Name = (prefix == "L:" ? "L:" : "") + name.Trim(), Unit = unit };
            }
            if (t[0] == '#' || t.StartsWith("EVT_", StringComparison.OrdinalIgnoreCase))
                return new AircraftRef { Kind = AircraftRefKind.PmdgEvent, Name = t };
            return new AircraftRef { Kind = AircraftRefKind.PmdgVariable, Name = t };
        }
    }

    /// <summary>
    /// The link to Flight Simulator (SimConnect) for one aircraft at a time: turns its variables into the values of the
    /// ProSim refs mapped to them, and what the cockpit writes to a ProSim ref into the aircraft's events.
    /// Everything runs on one thread of its own; the public members can be called from any thread and do not block.
    /// </summary>
    internal sealed class MsfsService : ISimBackend, IDisposable
    {
        // PMDG cockpit events take a position (0, 1, 2 …) or what the mouse does (from the SDK header)
        internal const uint MouseLeftDown = 0x20000000, MouseLeftUp = 0x00020000, MouseRightDown = 0x80000000, MouseRightUp = 0x00080000, MouseWheelUp = 0x00004000, MouseWheelDown = 0x00002000;

        private const uint AircraftLoadedId = 1, PauseId = 2, BlockId = 3, FirstId = 100;
        internal const string PauseRef = "simulator.pause";
        private const int ReleaseMs = 80;         // how long a click holds the button
        private const int ToggleWaitMs = 700;     // time a clicked switch gets to report its new position
        private const int ToggleTries = 3;
        private const int MovingMs = 300;         // Rising / Falling end this long after the last change
        private const int MaxWheelClicks = 20;    // of one encoder step
        private const int RetryMs = 5000;
        private const int NoDataMs = 30000;

        public event Action Connected;
        public event Action Disconnected;
        public event Action<bool> SimPauseChanged;
        public event Action<string> InfoLog;
        /// <summary>A control of the cockpit was moved that has no reference for this aircraft.</summary>
        public event Action<string> NotMapped;
        public event Action<string> ErrorLog;

        /// <summary>A value for a ProSim ref (on the link thread).</summary>
        public event Action<string, object> ValueChanged;

        public bool IsConnected { get; private set; }
        public bool IsPaused { get; private set; }

        private readonly ISimConnectApi _api;
        private readonly ConcurrentQueue<Action> _queue = new ConcurrentQueue<Action>();
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private Thread _thread;
        private volatile bool _closing;

        // ── Everything below is only used on the link thread ─────────────────────

        private AircraftProfile _profile;
        private PmdgSdkHeader _header;
        private bool _wanted;                     // connect, and connect again when the link is lost
        private bool _open;                       // SimConnect is open (IsConnected follows once Flight Simulator answers)
        private long _nextTry;
        private string _lastOpenError;

        private uint _nextId = FirstId;
        private readonly Dictionary<string, uint> _varIds = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<uint, string> _varById = new Dictionary<uint, string>();
        private readonly Dictionary<string, uint> _eventIds = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<uint, string> _packets = new Dictionary<uint, string>();
        private readonly HashSet<string> _told = new HashSet<string>();

        private Dictionary<string, PmdgField> _fields = new Dictionary<string, PmdgField>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, uint> _pmdgEvents = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, double> _values = new ConcurrentDictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _watched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private byte[] _block;

        private List<Reader> _readers = new List<Reader>();
        private Dictionary<string, RefMapping> _writers = new Dictionary<string, RefMapping>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, double> _written = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ToggleState> _toggles = new Dictionary<string, ToggleState>(StringComparer.OrdinalIgnoreCase);
        private readonly List<KeyValuePair<long, Action>> _later = new List<KeyValuePair<long, Action>>();
        private bool _resync;                     // send all switch positions again once the aircraft is there
        private long _noDataAt = long.MaxValue;
        private string _aircraftPath;

        private sealed class Reader
        {
            public string ProsimRef;
            public ReadMap Map;
            public string Source;                 // key in _values
            public object Last;
            public double? Raw;
            public long MovedAt = -1;
        }

        private sealed class ToggleState
        {
            public RefMapping Map;
            public Pmdg737Controls.Control Lever;   // moved with what is listed there instead of clicks on the event
            public double Wanted;
            public long NextClick;
            public int Tries;
        }

        private readonly bool _ownThread;

        /// <param name="ownThread">False (tests): nothing happens until <see cref="Step"/> is called.</param>
        public MsfsService(ISimConnectApi api = null, bool ownThread = true) { _api = api ?? new SimConnectApi(); _ownThread = ownThread; }

        // ── Control (any thread) ─────────────────────────────────────────────────

        /// <summary>Sets the aircraft; call again after its mappings changed. The connection is kept.</summary>
        public void SetAircraft(AircraftProfile profile, PmdgSdkHeader header)
        {
            // A copy: the UI goes on editing the one it has
            var copy = profile == null ? null : AircraftStore.Clone(profile);
            Post(() => Apply(copy, header));
        }

        /// <summary>Where Flight Simulator runs. Used from the next <see cref="Connect"/>.</summary>
        public SimConnectAddress Address { get; set; } = new SimConnectAddress("", SimConnectAddress.DefaultPort);

        public void Connect() => Post(() => { _wanted = true; _nextTry = 0; });

        public void Disconnect()
        {
            // At once for the caller; the link thread closes it
            bool was = IsConnected;
            IsConnected = false;
            Post(() => { _wanted = false; CloseLink(); });
            if (was) InfoLog?.Invoke("Flight Simulator disconnected.");
        }

        public void Write(string name, object value, bool sync) => Post(() => WriteNow(name, value, sync));

        /// <summary>Performs one mapping with <paramref name="prosimValue"/> without any hardware (the editor's Test).</summary>
        public void Test(RefMapping mapping, double prosimValue)
        {
            var copy = AircraftStore.Clone(mapping);
            Post(() => { if (IsConnected && copy.Write != null) Perform(copy, prosimValue, false); });
        }

        /// <summary>The current value of an aircraft variable, or null when it is not known (yet). Asking for it subscribes to it.</summary>
        public double? Peek(string aircraftRef)
        {
            var r = AircraftRef.Parse(aircraftRef);
            if (r.Kind != AircraftRefKind.PmdgVariable && r.Kind != AircraftRefKind.SimVar) return null;
            string key = Key(r);
            if (IsConnected && _values.TryGetValue(key, out double v)) return v;
            Post(() => { if ((r.Kind == AircraftRefKind.SimVar || _fields.ContainsKey(key)) && _watched.Add(key)) Subscribe(r); });
            return null;
        }

        public void Post(Action action)
        {
            if (_closing) return;
            _queue.Enqueue(action);
            lock (_queue)
            {
                if (_thread == null && _ownThread)
                {
                    _thread = new Thread(Run) { IsBackground = true, Name = "Flight Simulator link" };
                    _thread.Start();
                }
            }
            _wake.Set();
        }

        public void Dispose()
        {
            _closing = true;
            _wake.Set();
            _thread?.Join(1000);
        }

        // ── The link thread ──────────────────────────────────────────────────────

        private void Run()
        {
            while (!_closing)
            {
                try { Step(); }
                catch (Exception ex) { ErrorLog?.Invoke("Flight Simulator link: " + ex.Message); }
                _wake.WaitOne(_open ? 20 : 200);   // sooner when a message or a job arrives
            }
            try { CloseLink(); } catch { }
        }

        /// <summary>One round: jobs, connecting, messages, and whatever is due.</summary>
        internal void Step()
        {
            while (_queue.TryDequeue(out var job)) Guard(job);
            if (_wanted && !_open && _clock.ElapsedMilliseconds >= _nextTry) TryOpen();
            for (int i = 0; _open && i < 1000; i++)
            {
                var m = _api.Next();
                if (m == null) break;
                Guard(() => Handle(m));
            }
            if (IsConnected) RunDue();
        }

        private void Guard(Action job)
        {
            try { job(); }
            catch (Exception ex) { ErrorLog?.Invoke("Flight Simulator link: " + ex.Message); }
        }

        private void TryOpen()
        {
            _nextTry = _clock.ElapsedMilliseconds + RetryMs;
            try
            {
                _open = _api.Open(_wake.SafeWaitHandle.DangerousGetHandle(), Address);
                if (!_open) TellOnce("waiting " + Address, false, Address.IsLocal
                    ? "Flight Simulator is not running yet. The app connects by itself when it starts."
                    : $"Flight Simulator does not answer at {Address} yet. The app keeps trying. If it is running, check that its SimConnect.xml allows other PCs (Scope global) on this port, and the firewall of that PC.");
            }
            catch (Exception ex)
            {
                if (ex.Message != _lastOpenError) ErrorLog?.Invoke("Cannot connect to Flight Simulator: " + ex.Message);
                _lastOpenError = ex.Message;
            }
        }

        private void CloseLink()
        {
            if (_open) _api.Close();
            _open = false;
            IsConnected = false;
            IsPaused = false;
            ForgetLink();
        }

        // IDs and values belong to one connection
        private void ForgetLink()
        {
            _nextId = FirstId;
            _held.Clear();
            _varIds.Clear(); _varById.Clear(); _eventIds.Clear(); _packets.Clear();
            _values.Clear(); _toggles.Clear(); _later.Clear(); _written.Clear();
            _block = null;
            _noDataAt = long.MaxValue;
            _aircraftPath = null;
            foreach (var r in _readers) { r.Last = null; r.Raw = null; r.MovedAt = -1; }
        }

        private void TellOnce(string key, bool error, string text)
        {
            if (!_told.Add(key)) return;
            if (error) ErrorLog?.Invoke(text); else InfoLog?.Invoke(text);
        }

        private void After(int ms, Action action) => _later.Add(new KeyValuePair<long, Action>(_clock.ElapsedMilliseconds + ms, action));

        private void RunDue()
        {
            long now = _clock.ElapsedMilliseconds;
            foreach (var due in _later.Where(l => l.Key <= now).OrderBy(l => l.Key).ToList())
            {
                _later.Remove(due);
                Guard(due.Value);
            }
            foreach (var t in _toggles.Values.ToList()) RunToggle(t, now);
            foreach (var r in _readers)
                if (r.MovedAt >= 0 && now - r.MovedAt >= MovingMs) { r.MovedAt = -1; Deliver(r, 0); }
            if (now >= _noDataAt) { _noDataAt = long.MaxValue; TellNoData(); }
        }

        // ── Messages ─────────────────────────────────────────────────────────────

        private void Handle(SimMessage m)
        {
            switch (m.Kind)
            {
                case SimMessageKind.Open:
                    if (!_wanted) break;
                    IsConnected = true;
                    _lastOpenError = null;
                    _told.Remove("waiting " + Address);
                    _told.Remove("lost " + Address);
                    InfoLog?.Invoke("Connected to " + (string.IsNullOrEmpty(m.Text) ? "Flight Simulator" : m.Text) + ".");
                    _api.SubscribeSystemEvent(AircraftLoadedId, "AircraftLoaded");
                    _api.SubscribeSystemEvent(PauseId, "Pause");
                    _api.RequestSystemState(AircraftLoadedId, "AircraftLoaded");
                    SubscribeAll();
                    ScheduleResync();
                    Connected?.Invoke();
                    break;

                case SimMessageKind.Lost:   // no goodbye: the network, or Flight Simulator crashed
                    bool was = IsConnected;
                    TellOnce("lost " + Address, false, $"The connection to Flight Simulator ({Address}) was lost. The app keeps trying to connect again.");
                    CloseLink();
                    _nextTry = _clock.ElapsedMilliseconds + RetryMs;
                    if (was) Disconnected?.Invoke();
                    break;

                case SimMessageKind.Quit:
                    InfoLog?.Invoke("Flight Simulator was closed.");
                    CloseLink();
                    _nextTry = _clock.ElapsedMilliseconds + RetryMs;
                    Disconnected?.Invoke();
                    break;

                case SimMessageKind.Event:
                    if (m.Id != PauseId) break;
                    IsPaused = m.Data != 0;
                    SimPauseChanged?.Invoke(IsPaused);
                    break;

                case SimMessageKind.EventFile:
                    if (m.Id != AircraftLoadedId) break;
                    _aircraftPath = m.Text;
                    if (_header != null && _block == null) _noDataAt = _clock.ElapsedMilliseconds + NoDataMs;
                    ScheduleResync();
                    break;

                case SimMessageKind.SystemState:
                    if (m.Id == AircraftLoadedId) _aircraftPath = m.Text;
                    break;

                case SimMessageKind.SimVar:
                    if (_varById.TryGetValue(m.Id, out string key)) SetValue(key, m.Number);
                    break;

                case SimMessageKind.ClientData:
                    if (m.Id == BlockId) OnBlock(m.Block);
                    break;

                case SimMessageKind.Exception:
                    if (_packets.TryGetValue(m.Id, out string what))
                        TellOnce("x" + what, true, $"Flight Simulator does not accept {what} ({SimConnectApi.ExceptionName(m.Data)}). Check the name on the Aircraft page.");
                    break;
            }
        }

        private void OnBlock(byte[] block)
        {
            if (_header == null || block == null) return;
            if (block.Length < _header.DataSize)
            {
                TellOnce("size", true, $"{_header.DataName}: received {block.Length} bytes instead of {_header.DataSize}. The SDK header chosen for this aircraft does not belong to the installed version.");
                return;
            }
            bool first = _block == null;
            _block = block;
            _noDataAt = long.MaxValue;
            foreach (string key in NeededFields())
                if (_fields.TryGetValue(key, out var f)) SetValue(key, f.Read(block));
            if (first) InfoLog?.Invoke("Receiving data from " + _profile.Name + ".");
            if (_resync) { _resync = false; After(2000, Resync); }
        }

        private IEnumerable<string> NeededFields() =>
            _readers.Select(r => r.Source).Concat(_watched).Where(k => _fields.ContainsKey(k)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        private void TellNoData()
        {
            if (_header == null || _block != null || string.IsNullOrEmpty(_aircraftPath)) return;   // no flight yet: asked again when one is loaded
            string loaded = " Loaded aircraft: " + _aircraftPath;
            if (_aircraftPath.IndexOf("pmdg", StringComparison.OrdinalIgnoreCase) < 0)
                InfoLog?.Invoke($"The loaded aircraft is not {_profile.Name}: nothing is received from it.{loaded}");
            else
                ErrorLog?.Invoke($"{_profile.Name} sends no data. PMDG aircraft only do that when it is switched on: add the lines [SDK] and EnableDataBroadcast=1 to the end of the aircraft's options file (737_Options.ini for the 737) and load the aircraft again. See the manual.{loaded}");
        }

        // ── Aircraft ─────────────────────────────────────────────────────────────

        private void Apply(AircraftProfile profile, PmdgSdkHeader header)
        {
            bool other = _profile == null || profile == null || !AircraftStore.SameName(_profile.Name, profile.Name) || header?.DataName != _header?.DataName;
            var wasRead = _readers.Select(r => r.ProsimRef).ToList();
            _profile = profile;
            _header = header;
            _fields = new Dictionary<string, PmdgField>(StringComparer.OrdinalIgnoreCase);
            _pmdgEvents = new Dictionary<string, uint>(StringComparer.OrdinalIgnoreCase);
            if (header != null)
            {
                foreach (var f in header.Fields) _fields[f.Name] = f;
                foreach (var e in header.Events) _pmdgEvents[e.Name] = e.Id;
            }
            if (other)
            {
                _block = null;
                _told.Clear();
                _written.Clear();
                _watched.Clear();
                foreach (var f in _values.Keys.ToList()) _values.TryRemove(f, out _);
                _varIds.Clear();   // asked for again below, so their current values arrive
                _varById.Clear();
            }
            _toggles.Clear();

            _readers = new List<Reader>();
            _writers = new Dictionary<string, RefMapping>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in profile?.Mappings ?? new List<RefMapping>())
            {
                if (m.Ignore) continue;
                if (!string.IsNullOrWhiteSpace(m.Read?.Ref))
                {
                    var r = AircraftRef.Parse(m.Read.Ref);
                    if (r.IsEvent) TellOnce("e" + m.ProsimRef, true, $"{m.ProsimRef}: {m.Read.Ref} is an event. It can be sent, not read.");
                    else _readers.Add(new Reader { ProsimRef = m.ProsimRef, Map = m.Read, Source = Key(r) });
                }
                if (!string.IsNullOrWhiteSpace(m.Write?.Ref)) _writers[m.ProsimRef] = m;
            }
            // The Pause button works without a mapping
            if (profile != null && !_writers.ContainsKey(PauseRef))
                _writers[PauseRef] = new RefMapping { ProsimRef = PauseRef, Write = new WriteMap { Ref = "K:PAUSE_SET" } };
            if (!other)
                foreach (string name in wasRead.Where(n => SimRouter.IsLamp(n) && _readers.All(r => !Same(r.ProsimRef, n)))) ValueChanged?.Invoke(name, 0);
            if (IsConnected)
            {
                SubscribeAll();
                if (_block != null) OnBlock(_block);
                foreach (var r in _readers) if (_values.TryGetValue(r.Source, out double v)) OnSource(r, v);
                if (other) ScheduleResync();
            }
        }

        private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        private static string Key(AircraftRef r) => r.Kind == AircraftRefKind.SimVar ? r.Name + ", " + r.Unit : r.Name;

        private void SubscribeAll()
        {
            if (_header != null && _block == null)
            {
                Track(_api.RequestBlock(_header.DataName, _header.DataId, _header.DataDefinitionId, BlockId, _header.DataSize), _header.DataName);
                _noDataAt = _clock.ElapsedMilliseconds + NoDataMs;
            }
            foreach (var m in _profile?.Mappings ?? new List<RefMapping>())
            {
                if (m.Ignore) continue;
                Subscribe(AircraftRef.Parse(m.Read?.Ref));
                if (m.Write == null) continue;
                if (m.Write.Action == WriteAction.Toggle) Subscribe(AircraftRef.Parse(m.Write.State));
                if (m.Write.Action == WriteAction.Position && Pmdg737Controls.Find(_header, m.Write.Ref)?.State is string lever) Subscribe(AircraftRef.Parse(lever));
                if (m.Write.Action == WriteAction.Wheel) Subscribe(AircraftRef.Parse(m.Write.Ref));   // a variable: turned from where it is
            }
            foreach (string key in _watched.ToList()) Subscribe(AircraftRef.Parse(_fields.ContainsKey(key) || key.StartsWith("L:") ? key : "A:" + key));
        }

        private void Subscribe(AircraftRef r)
        {
            if (r.Kind == AircraftRefKind.SimVar)
            {
                if (IsConnected) VarId(r);
            }
            else if (r.Kind == AircraftRefKind.PmdgVariable)
            {
                if (_header == null || !_fields.TryGetValue(r.Name, out var f))
                    TellOnce("v" + r.Name, true, $"{_profile?.Name} has no variable named {r.Name}. Select another one on the Aircraft page.");
                else
                {
                    _watched.Add(f.Name);
                    if (_block != null) SetValue(f.Name, f.Read(_block));
                }
            }
        }

        // The definition and request of a variable share one ID
        private uint VarId(AircraftRef r)
        {
            string key = Key(r);
            if (_varIds.TryGetValue(key, out uint id)) return id;
            id = _nextId++;
            _varIds[key] = id;
            _varById[id] = key;
            Track(_api.DefineVariable(id, r.Name, r.Unit), key);
            Track(_api.RequestVariable(id), key);
            return id;
        }

        private void Track(uint packet, string what)
        {
            if (packet == 0) { TellOnce("f" + what, true, $"Could not ask Flight Simulator for {what}."); return; }
            if (_packets.Count > 5000) _packets.Clear();
            _packets[packet] = what;
        }

        // ── Aircraft -> cockpit ──────────────────────────────────────────────────

        private void SetValue(string key, double value)
        {
            _values[key] = value;
            foreach (var r in _readers) if (Same(r.Source, key)) OnSource(r, value);
        }

        private void OnSource(Reader r, double raw)
        {
            double? before = r.Raw;
            r.Raw = raw;
            if (r.Map.Mode == ReadMode.Value) { Deliver(r, ToProsim(r.ProsimRef, r.Map, raw)); return; }
            if (before == null) { Deliver(r, 0); return; }
            if (before == raw) return;
            bool wanted = r.Map.Mode == ReadMode.Rising ? raw > before : raw < before;
            r.MovedAt = wanted ? _clock.ElapsedMilliseconds : -1;
            Deliver(r, wanted ? 1 : 0);
        }

        private void Deliver(Reader r, object value)
        {
            if (Equals(r.Last, value)) return;
            r.Last = value;
            ValueChanged?.Invoke(r.ProsimRef, value);
        }

        /// <summary>The ProSim value for an aircraft value: whole numbers as int, others as double.</summary>
        internal static object ToProsim(string prosimRef, ReadMap map, double raw)
        {
            double v;
            if (map.Values != null && Math.Abs(raw - Math.Round(raw)) < 1e-6 && Math.Abs(raw) < int.MaxValue && map.Values.TryGetValue((int)Math.Round(raw), out double listed))
                v = listed;
            else
            {
                v = raw * map.Scale + map.Offset;
                // ProSim lamps are 0 off, 1 dim, 2 on; an aircraft's lamp is just on
                if (SimRouter.StartsWith(prosimRef, ProsimRefCatalog.Indicators) && map.Values == null && v != 0) v = 2;
            }
            return v == Math.Floor(v) && Math.Abs(v) < int.MaxValue ? (object)(int)v : v;
        }

        // ── Cockpit -> aircraft ──────────────────────────────────────────────────

        internal static double ToAircraft(WriteMap map, double prosimValue) =>
            map.Values != null && prosimValue == Math.Floor(prosimValue) && Math.Abs(prosimValue) < int.MaxValue && map.Values.TryGetValue((int)prosimValue, out double v)
                ? v
                : prosimValue * map.Scale + map.Offset;

        private void WriteNow(string name, object value, bool sync)
        {
            double v;
            try { v = Convert.ToDouble(value, CultureInfo.InvariantCulture); }
            catch { return; }

            // Devices that read the ref get what was written, unless it follows a variable of the aircraft
            if (_readers.All(r => !Same(r.ProsimRef, name))) ValueChanged?.Invoke(name, value);

            if (!_writers.TryGetValue(name, out var m))
            {
                if (IsConnected && !sync && _profile?.Find(name)?.Ignore != true)   // (sync: nobody moved it)
                {
                    InfoLog?.Invoke($"{OwnRef.Show(name)} was moved, but it has no {_profile?.Name} reference: nothing was sent. Select one on I/O Mappings or the Aircraft page.");
                    NotMapped?.Invoke(name);
                }
                return;
            }
            var action = m.Write.Action;
            if (name != PauseRef && (action == WriteAction.Position || action == WriteAction.Toggle)) _written[name] = v;
            if (IsConnected) Perform(m, v, sync);
        }

        private void Perform(RefMapping m, double v, bool sync)
        {
            var w = m.Write;
            var target = AircraftRef.Parse(w.Ref);
            switch (w.Action)
            {
                case WriteAction.Position:
                    var control = target.Kind == AircraftRefKind.PmdgEvent ? Pmdg737Controls.Find(_header, target.Name) : null;
                    if (control?.Hold != null) { if (!sync) HoldSpring(w.Ref, target, control, ToAircraft(w, v)); }
                    else if (control?.Moves != null) MoveLever(m, control, ToAircraft(w, v));
                    else Send(w.Ref, target, ToAircraft(w, v));
                    break;

                case WriteAction.Hold:
                    if (sync) break;   // held while the app starts: nobody pressed it now
                    if (target.Kind == AircraftRefKind.PmdgEvent) SendRaw(w.Ref, target, v != 0 ? MouseLeftDown : MouseLeftUp);
                    else Send(w.Ref, target, ToAircraft(w, v));
                    break;

                case WriteAction.Push:
                    if (!sync && v != 0) Click(w, target, v);
                    break;

                case WriteAction.Toggle:
                    if (string.IsNullOrWhiteSpace(w.State)) { if (!sync) Click(w, target, 1); break; }   // nothing to compare with
                    if (!_toggles.TryGetValue(m.ProsimRef, out var t)) _toggles[m.ProsimRef] = t = new ToggleState();
                    t.Map = m; t.Wanted = ToAircraft(w, v); t.Tries = 0;
                    if (t.NextClick == 0) RunToggle(t, _clock.ElapsedMilliseconds);
                    break;

                case WriteAction.Wheel:
                    if (!sync) Turn(w, target, v);
                    break;
            }
        }

        // Spring-loaded switches do not take a position: the mouse button is held for as long as the switch is
        private readonly Dictionary<string, bool> _held = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);   // event -> with the left button

        private void HoldSpring(string text, AircraftRef target, Pmdg737Controls.Control c, double position)
        {
            bool press = c.Hold.TryGetValue((int)Math.Round(position), out bool left);
            if (_held.TryGetValue(target.Name, out bool heldLeft))
            {
                if (press && left == heldLeft) return;
                _held.Remove(target.Name);
                SendRaw(text, target, heldLeft ? MouseLeftUp : MouseRightUp);
            }
            if (!press) return;
            _held[target.Name] = left;
            SendRaw(text, target, left ? MouseLeftDown : MouseRightDown);
        }

        private void MoveLever(RefMapping m, Pmdg737Controls.Control c, double position)
        {
            position = Math.Round(position);
            if (!_toggles.TryGetValue(m.ProsimRef, out var t)) _toggles[m.ProsimRef] = t = new ToggleState();
            else if (t.Wanted == position) return;   // on its way there
            t.Map = m; t.Lever = c; t.Wanted = position; t.Tries = 0;
            if (t.NextClick == 0) RunToggle(t, _clock.ElapsedMilliseconds);
        }

        // "EVT_GEAR_LEVER right" or "K:GEAR_UP"
        private void SendMove(string move)
        {
            var p = move.Split(' ');
            var target = AircraftRef.Parse(p[0]);
            if (p.Length == 1) { SendRaw(p[0], target, 0); return; }
            bool left = p[1] == "left";
            SendRaw(p[0], target, left ? MouseLeftDown : MouseRightDown);
            After(ReleaseMs, () => SendRaw(p[0], target, left ? MouseLeftUp : MouseRightUp));
        }

        private void Click(WriteMap w, AircraftRef target, double v)
        {
            if (target.Kind == AircraftRefKind.PmdgEvent)
            {
                SendRaw(w.Ref, target, MouseLeftDown);
                After(ReleaseMs, () => SendRaw(w.Ref, target, MouseLeftUp));
            }
            else if (target.Kind == AircraftRefKind.SimEvent) SendRaw(w.Ref, target, 0);
            else
            {
                Send(w.Ref, target, ToAircraft(w, v));
                After(ReleaseMs, () => Send(w.Ref, target, 0));
            }
        }

        // Clicks until the aircraft reports the wanted position. It takes a moment to report a click, so wait in between.
        private void RunToggle(ToggleState t, long now)
        {
            if (now < t.NextClick) return;
            t.NextClick = 0;
            string[] moves = null;
            if (t.Lever != null && !t.Lever.Moves.TryGetValue((int)t.Wanted, out moves)) { _toggles.Remove(t.Map.ProsimRef); return; }
            var state = AircraftRef.Parse(t.Lever?.State ?? t.Map.Write.State);
            if (!_values.TryGetValue(Key(state) ?? "", out double current))
            {
                if (moves == null || _resync) return;    // decided when it arrives
                _toggles.Remove(t.Map.ProsimRef);        // the aircraft does not send its data: moved without a check
                SendMove(moves[0]);
                return;
            }
            if (Math.Abs(current - t.Wanted) < 0.001) { _toggles.Remove(t.Map.ProsimRef); return; }
            if (t.Tries >= ToggleTries)
            {
                _toggles.Remove(t.Map.ProsimRef);
                string Name(double p) => t.Lever != null && t.Lever.Labels.TryGetValue((int)p, out string l) ? l : p.ToString(CultureInfo.InvariantCulture);
                InfoLog?.Invoke($"{t.Map.Write.Ref} did not move to {Name(t.Wanted)}: {_profile?.Name} still has it at {Name(current)}." + (t.Lever != null ? " (On the ground the gear lever is locked.)" : ""));
                return;
            }
            int tried = t.Tries++;
            t.NextClick = now + ToggleWaitMs;
            if (moves != null) SendMove(moves[tried % moves.Length]);
            else Click(t.Map.Write, AircraftRef.Parse(t.Map.Write.Ref), 1);
        }

        private void Turn(WriteMap w, AircraftRef target, double steps)
        {
            steps *= w.Scale;
            if (target.Kind == AircraftRefKind.SimVar)
            {
                string key = Key(target);
                if (!_values.TryGetValue(key, out double current)) return;
                _values[key] = current + steps;   // the next step may come before Flight Simulator reports this one
                Send(w.Ref, target, current + steps);
                return;
            }
            int clicks = Math.Min(MaxWheelClicks, (int)Math.Round(Math.Abs(steps), MidpointRounding.AwayFromZero));
            if (clicks == 0 && steps != 0) clicks = 1;
            bool up = steps > 0;
            for (int i = 0; i < clicks; i++)
            {
                if (target.Kind == AircraftRefKind.PmdgEvent) SendRaw(w.Ref, target, up ? MouseWheelUp : MouseWheelDown);
                else if (up) SendRaw(w.Ref, target, 0);
                else if (!string.IsNullOrWhiteSpace(w.RefDown)) SendRaw(w.RefDown, AircraftRef.Parse(w.RefDown), 0);
            }
        }

        private void Send(string text, AircraftRef target, double value)
        {
            if (target.Kind == AircraftRefKind.SimVar) Track(_api.SetVariable(VarId(target), value), text);
            else SendRaw(text, target, unchecked((uint)(int)Math.Round(Math.Max(int.MinValue, Math.Min(int.MaxValue, value)))));
        }

        private void SendRaw(string text, AircraftRef target, uint data)
        {
            if (!target.IsEvent)
            {
                TellOnce("s" + text, true, $"{text} is a variable of {_profile?.Name}: it can only be read. Select an event (EVT_…) for it.");
                return;
            }
            string name = target.Name;
            if (target.Kind == AircraftRefKind.PmdgEvent && !Regex.IsMatch(name, @"^#\d+$"))
            {
                if (!_pmdgEvents.TryGetValue(name, out uint number))
                {
                    TellOnce("n" + name, true, $"{_profile?.Name} has no event named {name}. Select another one on the Aircraft page.");
                    return;
                }
                name = "#" + number;
            }
            if (!_eventIds.TryGetValue(name, out uint id))
            {
                id = _nextId++;
                _eventIds[name] = id;
                Track(_api.MapEvent(id, name), text);
            }
            Track(_api.SendEvent(id, data), text);
        }

        // An aircraft that was just loaded has its own switch positions: send the ones of the cockpit again
        private void ScheduleResync()
        {
            _resync = _header != null;                  // once its data arrives
            if (_header == null) After(5000, Resync);
        }

        private void Resync()
        {
            foreach (var w in _written.ToList())
                if (_writers.TryGetValue(w.Key, out var m)) Perform(m, w.Value, true);
        }
    }
}
