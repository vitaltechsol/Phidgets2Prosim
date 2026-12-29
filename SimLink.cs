using System;
using System.Collections.Generic;
using System.Linq;
using ProSimSDK;

namespace Phidgets2Prosim
{
    /// <summary>
    /// One simulator value a device reads or writes, always known by its ProSim name ("system.switches.S_OH_APU"). With
    /// ProSim it is a ProSim DataRef; with any other aircraft the name is looked up in that aircraft's mappings.
    /// </summary>
    public abstract class SimRef
    {
        protected SimRef(string name, int interval) { this.name = name; this.interval = interval; }

        // (lower case like ProSim's DataRef, which this stands in for)
        public string name { get; }
        public int interval { get; }

        /// <summary>The current value; reading it throws while the simulator has not sent one yet.</summary>
        public abstract object value { get; set; }

        /// <summary>
        /// Writes a value. <paramref name="sync"/>: the device only reports where a switch already is (it was just
        /// attached), nobody moved it. Positions are sent anyway; button presses are not, or connecting would press them.
        /// </summary>
        public virtual void Write(object newValue, bool sync) { value = newValue; }

        public event Action<SimRef> onDataChange;
        protected void RaiseChanged() => onDataChange?.Invoke(this);
    }

    /// <summary>What the devices talk to, whichever simulator is behind it.</summary>
    public interface ISimConnection
    {
        SimRef CreateRef(string name, int interval);
    }

    /// <summary>A simulator other than ProSim. It translates ProSim names itself and reports values with <see cref="SimRouter.Deliver"/>.</summary>
    internal interface ISimBackend
    {
        /// <summary>A device wrote <paramref name="value"/> to the ProSim ref <paramref name="name"/>. Must not block.</summary>
        void Write(string name, object value, bool sync);

        /// <summary>Runs <paramref name="action"/> on the thread that delivers values, after those already queued.</summary>
        void Post(Action action);
    }

    /// <summary>
    /// Connects every device to the simulator that is active now. The refs the devices hold stay the same when the aircraft
    /// is switched, so no Phidget has to be closed or opened again; only where the refs lead changes.
    /// </summary>
    internal sealed class SimRouter : ISimConnection
    {
        private readonly object _lock = new object();
        private readonly ProSimConnect _prosim;
        private readonly List<RoutedRef> _refs = new List<RoutedRef>();
        private readonly Dictionary<string, object> _last = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        private volatile ISimBackend _backend;   // null = ProSim

        public SimRouter(ProSimConnect prosim) { _prosim = prosim; }

        public bool IsProSim => _backend == null;

        public SimRef CreateRef(string name, int interval)
        {
            var r = new RoutedRef(this, name, interval);
            ISimBackend backend;
            lock (_lock)
            {
                backend = _backend;
                if (backend == null) r.BindProSim(_prosim);   // throws for a bad ref, as making the DataRef always did
                _refs.Add(r);
            }
            // The caller subscribes after this returns: give it the value that is already known a moment later
            backend?.Post(() =>
            {
                object v;
                lock (_lock) { if (!ReferenceEquals(_backend, backend) || !_last.TryGetValue(name ?? "", out v)) return; }
                r.Set(v);
            });
            return r;
        }

        /// <summary>Sends every ref to <paramref name="backend"/> from now on (null = ProSim).</summary>
        public void Activate(ISimBackend backend)
        {
            RoutedRef[] refs;
            lock (_lock)
            {
                if (ReferenceEquals(_backend, backend)) return;
                _backend = backend;
                _last.Clear();
                refs = _refs.ToArray();
                if (backend == null)
                    foreach (var r in refs) r.BindProSim(_prosim);
            }
            if (backend == null)
            {
                // ProSim only sends changes: show what it reported while another aircraft was active
                foreach (var r in refs) r.RaiseIfReady();
                return;
            }
            // A lamp must not stay lit with the last state of the previous aircraft. Gauges and motors stay where they are.
            foreach (var r in refs) r.Forget();
            foreach (string name in refs.Select(r => r.name).Where(IsLamp).Distinct(StringComparer.OrdinalIgnoreCase))
                Deliver(name, 0);
        }

        internal static bool IsLamp(string name) =>
            StartsWith(name, ProsimRefCatalog.Indicators) || StartsWith(name, ProsimRefCatalog.Gates) || StartsWith(name, ProsimRefCatalog.Audio);

        internal static bool StartsWith(string name, string prefix) =>
            name != null && name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);

        /// <summary>The active backend reports a value for a ProSim ref: every device that uses it is told.</summary>
        public void Deliver(string name, object value)
        {
            RoutedRef[] targets;
            lock (_lock)
            {
                if (_backend == null) return;
                _last[name] = value;
                targets = _refs.Where(r => string.Equals(r.name, name, StringComparison.OrdinalIgnoreCase)).ToArray();
            }
            foreach (var r in targets) r.Set(value);
        }

        internal sealed class RoutedRef : SimRef
        {
            private readonly SimRouter _router;
            private object _value;
            private volatile bool _hasValue;

            /// <summary>The ProSim ref behind this one: made the first time ProSim is active, then kept (it can never be disposed).</summary>
            internal DataRef DataRef { get; private set; }

            public RoutedRef(SimRouter router, string name, int interval) : base(name, interval) { _router = router; }

            internal void BindProSim(ProSimConnect connection)
            {
                if (DataRef != null || OwnRef.Is(name)) return;   // ProSim has no such name
                var d = new DataRef(name, interval, connection, true);
                DataRef = d;   // first: a handler that runs reads the value through it
                d.onDataChange += _ => { if (_router.IsProSim) RaiseChanged(); };
            }

            internal void RaiseIfReady()
            {
                try { if (DataRef == null || DataRef.DataRefState != DataRefStateEnum.Valid) return; }
                catch { return; }
                RaiseChanged();
            }

            internal void Forget() { _hasValue = false; _value = null; }

            internal void Set(object v)
            {
                _value = v;
                _hasValue = true;
                RaiseChanged();
            }

            public override object value
            {
                get
                {
                    if (_router.IsProSim) return DataRef != null ? DataRef.value : throw new InvalidOperationException(OwnRef.Show(name) + " has no ProSim reference.");
                    if (!_hasValue) throw new InvalidOperationException("No value for " + name + " yet.");
                    return _value;
                }
                set => Write(value, false);
            }

            public override void Write(object newValue, bool sync)
            {
                var backend = _router._backend;
                if (backend == null) { if (DataRef != null) DataRef.value = newValue; }
                else backend.Write(name, newValue, sync);
            }
        }
    }

    /// <summary>The simulator's name in status texts ("Waits for ProSim").</summary>
    internal static class SimName
    {
        public static string Current { get; set; } = "ProSim";
    }
}
