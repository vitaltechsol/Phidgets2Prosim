using System;
using System.IO;
using System.Threading.Tasks;

namespace Phidgets2Prosim
{
    /// <summary>
    /// The simulator the cockpit is connected to: ProSim, or an aircraft in Flight Simulator. Shows one of the two at a
    /// time and switches between them; the devices only know <see cref="Connection"/> and keep running.
    /// Events come from background threads, as those of <see cref="ProSimService"/> do.
    /// </summary>
    internal sealed class SimService : IDisposable
    {
        public const string ProSimName = "ProSim";

        private readonly SimRouter _router;

        public ProSimService ProSim { get; } = new ProSimService();
        public MsfsService Msfs { get; }
        public ISimConnection Connection => _router;

        /// <summary>The aircraft in use, or null for ProSim.</summary>
        public AircraftProfile Aircraft { get; private set; }
        public bool UsesProSim => Aircraft == null;
        public string Name => Aircraft?.Name ?? ProSimName;

        /// <summary>The names the aircraft offers. Null for ProSim.</summary>
        public AircraftCatalog Catalog { get; private set; }

        public event Action Connected;
        public event Action Disconnected;
        public event Action<bool> SimPauseChanged;
        public event Action<string> InfoLog;
        public event Action<string> ErrorLog;

        public bool IsConnected => UsesProSim ? ProSim.IsConnected : Msfs.IsConnected;
        public bool IsPaused => UsesProSim ? ProSim.IsPaused : Msfs.IsPaused;

        public SimService(MsfsService msfs = null)
        {
            Msfs = msfs ?? new MsfsService();
            _router = new SimRouter(ProSim.Connection);

            ProSim.Connected += () => { if (UsesProSim) Connected?.Invoke(); };
            ProSim.Disconnected += () => { if (UsesProSim) Disconnected?.Invoke(); };
            ProSim.SimPauseChanged += p => { if (UsesProSim) SimPauseChanged?.Invoke(p); };
            Msfs.Connected += () => { if (!UsesProSim) Connected?.Invoke(); };
            Msfs.Disconnected += () => { if (!UsesProSim) Disconnected?.Invoke(); };
            Msfs.SimPauseChanged += p => { if (!UsesProSim) SimPauseChanged?.Invoke(p); };
            Msfs.ValueChanged += _router.Deliver;

            ProSim.InfoLog += m => InfoLog?.Invoke(m);
            ProSim.ErrorLog += m => { if (UsesProSim) ErrorLog?.Invoke(m); };   // (an attempt that ends after switching away)
            Msfs.InfoLog += m => InfoLog?.Invoke(m);
            Msfs.ErrorLog += m => ErrorLog?.Invoke(m);
        }

        /// <summary>
        /// Uses <paramref name="aircraft"/> (null = ProSim) from now on. Disconnect first: this only decides where the
        /// devices' refs lead and what <see cref="ConnectAsync"/> connects to.
        /// </summary>
        public void Select(AircraftProfile aircraft)
        {
            Aircraft = aircraft;
            Catalog = aircraft == null ? null : LoadCatalog(aircraft);
            SimName.Current = Name;
            Msfs.SetAircraft(aircraft, Catalog?.Header);
            _router.Activate(aircraft == null ? null : Msfs);
        }

        /// <summary>The SDK header of the aircraft in use was changed.</summary>
        public void ReloadCatalog()
        {
            if (Aircraft == null) return;
            Catalog = LoadCatalog(Aircraft);
            ApplyMappings();
        }

        /// <summary>The mappings of the aircraft in use were edited: use them, without connecting again.</summary>
        public void ApplyMappings()
        {
            if (Aircraft != null) Msfs.SetAircraft(Aircraft, Catalog?.Header);
        }

        private AircraftCatalog LoadCatalog(AircraftProfile p)
        {
            var catalog = AircraftCatalog.Load(p, out string problem);
            if (problem != null) ErrorLog?.Invoke(p.Name + ": " + problem);
            return catalog;
        }

        public Task ConnectAsync(string prosimIp)
        {
            if (UsesProSim) return ProSim.ConnectAsync(prosimIp);
            Msfs.Connect();
            return Task.CompletedTask;
        }

        public void Disconnect()
        {
            if (UsesProSim) ProSim.Disconnect(); else Msfs.Disconnect();
        }

        public void SubscribePause() => ProSim.SubscribePause();

        public void Dispose() => Msfs.Dispose();
    }
}
