using System;
using System.Collections.Generic;
using System.Linq;
using ProSimSDK;

namespace Phidgets2Prosim
{
    /// <summary>
    /// Instantiates every Phidgets runtime object from a loaded <see cref="Config"/>.
    /// The service owns the arrays and exposes them as read-only properties so that
    /// the form and other components can read telemetry counts without duplicating state.
    /// </summary>
    internal class PhidgetsDeviceService
    {
        // ── Public device arrays ─────────────────────────────────────────────────

        public PhidgetsOutput[]        Outputs       { get; } = new PhidgetsOutput[360];
        public PhidgetsOutput[]        Gates         { get; } = new PhidgetsOutput[360];
        public PhidgetsOutput[]        AudioOutputs  { get; } = new PhidgetsOutput[360];
        public PhidgetsInput[]         Inputs        { get; } = new PhidgetsInput[360];
        public PhidgetsMultiInput[]    MultiInputs   { get; } = new PhidgetsMultiInput[360];
        public PhidgetsVoltageInput[]  VoltageInputs { get; } = new PhidgetsVoltageInput[360];
        public PhidgetsVoltageOutput[] VoltageOutputs{ get; } = new PhidgetsVoltageOutput[100];
        public PhidgetsBLDCMotor[]     BLDCMotors    { get; } = new PhidgetsBLDCMotor[10];
        public PhidgetsDCMotor[]       DCMotors      { get; } = new PhidgetsDCMotor[10];
        public PhidgetsServo[]         Servos        { get; } = new PhidgetsServo[100];
        public PhidgetsEncoder[]       Encoders      { get; } = new PhidgetsEncoder[20];
        public List<PhidgetsButton>    Buttons       { get; } = new List<PhidgetsButton>();
        public List<PhidgetsLink>      Links         { get; } = new List<PhidgetsLink>();

        /// <summary>Custom trim-wheel instance — null until LoadOutputDevices is called.</summary>
        public Custom_TrimWheel TrimWheel { get; private set; }

        /// <summary>Custom parking-brake instance — null until LoadOutputDevices is called.</summary>
        public Custom_ParkingBrake ParkingBrake { get; private set; }

        // ── Runtime blink / dim settings (populated during LoadOutputs) ──────────

        public int    BlinkFastIntervalMs { get; internal set; } = 300;
        public int    BlinkSlowIntervalMs { get; internal set; } = 600;
        public double DefaultDimValue     { get; internal set; } = 0.7;

        // ── Events ───────────────────────────────────────────────────────────────

        public event Action<string> InfoLog;
        public event Action<string> ErrorLog;

        // ── Private state ────────────────────────────────────────────────────────

        private readonly ProSimConnect _connection;

        // ── Startup status (read by the dashboard) ───────────────────────────────
        // Per category: one entry per configured mapping, holding the runtime object it created (or nothing when it failed).
        // A category that is absent has not been loaded (inputs before ProSim connects).
        private readonly object _statusLock = new object();
        private readonly Dictionary<string, List<StatusEntry>> _status = new Dictionary<string, List<StatusEntry>>();

        private void BeginStatus(string category)
        {
            lock (_statusLock) _status[category] = new List<StatusEntry>();
        }

        private void EndStatus(string category)
        {
            lock (_statusLock) _status.Remove(category);
        }

        // The usual case: one device on one hub, attached when every channel it opened is attached
        private StatusEntry Track(string category, string name, int serial, int hubPort, int? channel, PhidgetDevice runtime)
            => Track(category, name, hubPort, channel, Part(serial, hubPort, () => runtime));

        // A part whose runtime object may not exist yet (read each time it is checked)
        private static StatusPart Part(int serial, int hubPort, Func<PhidgetDevice> runtime)
            => new StatusPart(serial, hubPort, () => PhidgetDevice.IsAttached(runtime()), () => PhidgetDevice.IsOpening(runtime()));

        private StatusEntry Track(string category, string name, int hubPort, int? channel, params StatusPart[] parts)
        {
            var entry = new StatusEntry { Category = category, Name = name, HubPort = hubPort, Channel = channel, LoadedAt = DateTime.Now };
            entry.Parts.AddRange(parts);
            lock (_statusLock)
            {
                if (!_status.TryGetValue(category, out var list)) _status[category] = list = new List<StatusEntry>();
                list.Add(entry);
            }
            return entry;
        }

        // The device arrays have a fixed size: a config with more entries must not throw here (the load already reported it)
        private static T At<T>(T[] array, int i) where T : class => i >= 0 && i < array.Length ? array[i] : null;

        /// <summary>
        /// Every mapping of the loaded categories, for the dashboard. Input categories that are not open yet (they wait for
        /// ProSim) are listed from <paramref name="cfg"/> as not started.
        /// </summary>
        public List<StatusEntry> GetStatusEntries(Config cfg)
        {
            lock (_statusLock)
            {
                var entries = _status.Values.SelectMany(l => l).ToList();
                // The planned ones are built once per config (this runs every second while ProSim is not connected)
                if (!ReferenceEquals(cfg, _plannedFor)) { _planned.Clear(); _plannedFor = cfg; }
                foreach (var cat in DeviceCategories.All)
                    if (DeviceCategories.NeedsProSim(cat) && !_status.ContainsKey(cat))
                    {
                        if (!_planned.TryGetValue(cat, out var planned))
                            _planned[cat] = planned = StatusEntry.PlannedFromConfig(cfg, cat).ToList();
                        entries.AddRange(planned);
                    }
                return entries;
            }
        }

        private Config _plannedFor;
        private readonly Dictionary<string, List<StatusEntry>> _planned = new Dictionary<string, List<StatusEntry>>();

        // ── Constructor ──────────────────────────────────────────────────────────

        public PhidgetsDeviceService(ProSimConnect connection)
        {
            _connection = connection;
        }

        // ── Load output-side devices (called at startup, before ProSim connect) ──

        public void LoadOutputDevices(Config config)
        {
            if (config?.GeneralConfig != null)
            {
                if (config.GeneralConfig.OutputBlinkFastIntervalMs > 0)
                    BlinkFastIntervalMs = config.GeneralConfig.OutputBlinkFastIntervalMs;
                if (config.GeneralConfig.OutputBlinkSlowIntervalMs > 0)
                    BlinkSlowIntervalMs = config.GeneralConfig.OutputBlinkSlowIntervalMs;
                if (config.GeneralConfig.OutputDefaultDimValue > 0)
                    DefaultDimValue = config.GeneralConfig.OutputDefaultDimValue;
            }

            lock (_reloadLock)
            {
                if (_shutDown) return;
                lock (_motorOpens) { _motorOpens.Clear(); _queuedMotorOpens.Clear(); }
                LoadGates(config);
                LoadOutputs(config);
                LoadAudioOutputs(config);
                LoadVoltageOutputs(config);
                LoadBLDCMotors(config);
                LoadDCMotors(config);
                LoadServos(config);
                LoadEncoders(config);
                LoadButtons(config);
                LoadLinks(PlanLinks(config));
                LoadTrimWheel(config);
                LoadParkingBrake(config);
            }
        }

        // ── Load input-side devices (called after ProSim connect) ────────────────

        public void LoadInputDevices(Config config)
        {
            lock (_reloadLock)
            {
                if (_shutDown) return;
                LoadInputs(config);
                LoadMultiInputs(config);
                LoadVoltageInputs(config);
            }
        }

        // ── Unload (disconnect) ──────────────────────────────────────────────────

        public void UnloadInputDevices()
        {
            lock (_reloadLock)   // not while ReopenMissing is going through them
            {
                UnloadInputs();
                UnloadMultiInputs();
                UnloadVoltageInputs();
            }
        }

        // Links do not use ProSim, so they are loaded at startup and released on exit
        public void UnloadLinks()
        {
            lock (_reloadLock)   // not while a save is replacing them
            {
                foreach (var l in Links) l.Stop();
                Links.Clear();
                EndStatus(DeviceCategories.Links);
            }
        }

        private volatile bool _shutDown;   // the app is closing: nothing is opened any more

        /// <summary>
        /// Stops the motors and closes every device when the app exits: leaving while one of them is attaching can hang the server
        /// on the hub until the hub is restarted. Waits for a save that is being applied; one that comes later does nothing.
        /// </summary>
        public void ShutDown()
        {
            StopMotors();   // before anything that can take time
            lock (_reloadLock)
            {
                StopMotors();   // (one that was still being loaded)
                UnloadLinks();   // before the other outputs: they switch their own off
                UnloadInputDevices();
                foreach (var e in RunningEncoders()) e.Close();
                ForEachOnExit(MotorDevices(), d => d.CloseForExit());
                ForEachOnExit(Outputs.Concat<PhidgetDevice>(Gates).Concat(AudioOutputs).Concat(VoltageOutputs), d => d.CloseForExit());
            }
        }

        /// <summary>The app is closing: stops every motor at once, for good. From here on nothing is opened any more.</summary>
        public void StopMotors()
        {
            _shutDown = true;
            ForEachOnExit(MotorDevices(), d => d.StopForExit());
        }

        // One device that fails does not keep the others from being stopped / closed
        private void ForEachOnExit(IEnumerable<PhidgetDevice> devices, Action<PhidgetDevice> action)
        {
            foreach (var d in devices)
            {
                if (d == null) continue;
                try { action(d); }
                catch (Exception ex) { RaiseError($"Closing {d.GetType().Name} {d.Serial} [{d.HubPort}]: {ex.Message}"); }
            }
        }

        private void UnloadInputs()        { CloseAll(Inputs, d => d.Close());          EndStatus(DeviceCategories.Inputs); }
        private void UnloadMultiInputs()   { CloseAll(MultiInputs, d => d.Close());     EndStatus(DeviceCategories.MultiInput); }
        private void UnloadVoltageInputs() { CloseAll(VoltageInputs, d => d.Dispose()); EndStatus(DeviceCategories.VoltageIn); }

        private static void CloseAll<T>(T[] devices, Action<T> close) where T : PhidgetDevice
        {
            for (int i = 0; i < devices.Length; i++) { if (devices[i] != null) close(devices[i]); devices[i] = null; }
        }

        /// <summary>The encoders in use: the mapped ones and the trim wheel's.</summary>
        public IEnumerable<PhidgetsEncoder> RunningEncoders()
            => Encoders.Concat(new[] { TrimWheel?.Encoder }).Where(e => e != null);

        // ── Lending channels to the editor tests ─────────────────────────────────

        /// <summary>
        /// Closes those of <paramref name="devices"/> that use one of <paramref name="channels"/> (see <see cref="LinkNames.KeyOf(int, int, int)"/>)
        /// so an editor test can open it: a channel can only be opened once. Hand the result to <see cref="Resume"/> when the
        /// test is done. Can take seconds (see <see cref="PhidgetDevice.ChannelOpener.Close"/>): not for the UI thread.
        /// </summary>
        public List<PhidgetDevice> Lend(IEnumerable<PhidgetDevice> devices, params string[] channels)
        {
            bool Uses(PhidgetDevice d) => d is PhidgetsLink l
                ? l.IsRunning && (channels.Contains(l.InputKey) || l.OutputKeys.Any(channels.Contains))
                : d is PhidgetsVoltageOutput v ? v.ChannelKeys.Any(channels.Contains)
                : channels.Contains(LinkNames.KeyOf(d.Serial, d.HubPort, d.Channel));
            lock (_reloadLock)
            {
                var lent = devices.Where(d => d != null && Uses(d)).ToList();
                foreach (var d in lent)
                {
                    switch (d)
                    {
                        case PhidgetsLink l:         l.Disconnect(); break;
                        case PhidgetsOutput o:       o.Disconnect(); break;
                        case PhidgetsInput i:        i.Close();      break;
                        case PhidgetsVoltageInput v: v.Close();      break;
                        case PhidgetsEncoder e:      e.Close();      break;
                        case PhidgetsServo s:        s.Close();      break;
                        case PhidgetsVoltageOutput v: v.Close();     break;
                    }
                }
                return lent;
            }
        }

        /// <summary>Opens the devices from <see cref="Lend"/> again, except those a save has replaced meanwhile.</summary>
        public void Resume(IEnumerable<PhidgetDevice> lent)
        {
            lock (_reloadLock)
            {
                if (_shutDown) return;
                var running = new HashSet<PhidgetDevice>(Outputs.Concat<PhidgetDevice>(Gates).Concat(AudioOutputs)
                    .Concat(Inputs).Concat(VoltageInputs).Concat(RunningEncoders()).Concat(Servos).Concat(VoltageOutputs).Concat(Links));
                foreach (var d in lent.Where(running.Contains))
                {
                    switch (d)
                    {
                        case PhidgetsLink l:         l.Reconnect();  break;
                        case PhidgetsOutput o:       o.Reconnect();  break;
                        case PhidgetsInput i:        i.Open();       break;
                        case PhidgetsVoltageInput v: v.Reconnect();  break;
                        case PhidgetsEncoder e:      _ = e.Open();   break;
                        case PhidgetsServo s:        s.Reconnect();  break;
                        case PhidgetsVoltageOutput v: v.Reconnect(); break;
                    }
                }
            }
        }

        private readonly object _reloadLock = new object();

        /// <summary>
        /// Applies a saved / deleted mapping without restarting: closes the runtime objects of the category whose config entry
        /// changed or is gone, and creates the new ones from <paramref name="cfg"/>. The others keep running: closing and
        /// opening a hundred channels for every save is slow and can upset the hubs. Returns false when the category cannot be reloaded live yet
        /// (the change is in the config file and takes effect after a restart).
        /// <paramref name="inputsLoaded"/>: input categories are skipped while ProSim is not connected; they load fresh on connect.
        /// </summary>
        public bool ReloadCategory(string category, Config cfg, bool inputsLoaded)
        {
            lock (_reloadLock)
            {
                if (_shutDown) return false;
                // Links own the entries they name, so a change to a link, or to an entry a link may name, reloads the links
                switch (category)
                {
                    case "Links":   // the links may take over or let go of a switch (a named Voltage In only ever runs through a link)
                    case "Inputs":
                        Relink(cfg, () => { if (inputsLoaded) Reload("Inputs", Inputs, OwnEntries(cfg, cfg.PhidgetsInputInstances), d => d.Close(), kept => LoadInputs(cfg, kept)); });
                        return true;
                    case "Voltage In":
                        Relink(cfg, () => { if (inputsLoaded) Reload("Voltage inputs", VoltageInputs, OwnEntries(cfg, cfg.PhidgetsVoltageInputInstances), d => d.Dispose(), kept => LoadVoltageInputs(cfg, kept)); });
                        return true;
                    case "Multi-Input":
                        if (inputsLoaded) Reload("Multi-inputs", MultiInputs, cfg.PhidgetsMultiInputInstances, d => d.Close(), kept => LoadMultiInputs(cfg, kept));
                        return true;
                    case DeviceCategories.Encoders:   // open since startup, with or without ProSim
                        Reload("Encoders", Encoders, cfg.PhidgetsEncoderInstances, d => d.Close(), kept => LoadEncoders(cfg, kept));
                        return true;
                    case DeviceCategories.Servos:
                        Reload("Servos", Servos, cfg.PhidgetsServoInstances, d => d.Close(), kept => LoadServos(cfg, kept));
                        if (_motorsStarted) StartMotors();   // else they open with the other motors, once those start
                        return true;
                    case DeviceCategories.VoltageOut:
                        // New settings go to the running outputs; only one whose gauge or channel changed is closed and opened
                        Relink(cfg, () => Reload("Voltage outputs", VoltageOutputs, OwnEntries(cfg, cfg.PhidgetsVoltageOutputInstances), d => d.Close(),
                            kept => LoadVoltageOutputs(cfg, kept), e => VoltageOutputKey((PhidgetsVoltageOutputInst)e), "kept open"));
                        return true;
                    case "Outputs":
                        Relink(cfg, () => { });
                        return false;   // the outputs themselves need a restart; links that use them pick up the change now
                    default:
                        return false;
                }
            }
        }

        // Stops the links that changed (freeing their channels), applies `reload`, then starts them on what they now own
        private void Relink(Config cfg, Action reload)
        {
            var plans = PlanLinks(cfg);
            var kept = new KeptDevices(Links, plans.Select(p => p.Key), KeyOf, l => ((PhidgetsLink)l).IsRunning && ((PhidgetsLink)l).LastError == null);
            foreach (PhidgetsLink l in kept.Others) l.Stop();
            Links.Clear();
            reload();
            ReleaseOutputsOwnedByLinks(cfg);
            LoadLinks(plans, kept);
        }

        // The entries that run on their own, not through a link
        private static IEnumerable<T> OwnEntries<T>(Config cfg, IEnumerable<T> entries) where T : PhidgetDevice
        {
            var owned = LinkNames.Owned(cfg);
            return entries?.Where(e => !LinkNames.LeftToLinks(e, owned));
        }

        private void Reload<T>(string what, T[] devices, IEnumerable<object> entries, Action<T> close, Action<KeptDevices> load,
            Func<object, string> keyOf = null, string keptText = "unchanged") where T : PhidgetDevice
        {
            var wanted = (entries ?? new object[0]).Select(keyOf ?? ConfigYaml.TextOf).ToList();
            // (one that gave up opening, or that an editor test closed, is made again)
            var kept = new KeptDevices(devices.Where(d => d != null), wanted, KeyOf, PhidgetDevice.IsInUse);
            Array.Clear(devices, 0, devices.Length);
            foreach (T d in kept.Others) close(d);
            int unchanged = kept.Count;
            load(kept);
            RaiseInfo($"{what}: {wanted.Count - unchanged} opened, {kept.Others.Count} closed, {unchanged} {keptText}.");
        }

        // The config entry each device was made from, as text
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<PhidgetDevice, string> _madeFrom =
            new System.Runtime.CompilerServices.ConditionalWeakTable<PhidgetDevice, string>();

        private string KeyOf(PhidgetDevice d) => _madeFrom.TryGetValue(d, out var key) ? key : null;

        // The running device made from the same entry (when this is a reload), or a new one
        private T KeptOr<T>(KeptDevices kept, string key, Func<T> create) where T : PhidgetDevice
        {
            if (kept?.Take(key) is T same) return same;
            var made = create();
            _madeFrom.Add(made, key);
            return made;
        }

        /// <summary>Splits the running devices in those a reload can leave alone, by the config entry they were made from, and the others.</summary>
        private sealed class KeptDevices
        {
            private readonly Dictionary<string, Queue<PhidgetDevice>> _byKey = new Dictionary<string, Queue<PhidgetDevice>>();
            public List<PhidgetDevice> Others { get; } = new List<PhidgetDevice>();
            public int Count { get; }

            public KeptDevices(IEnumerable<PhidgetDevice> running, IEnumerable<string> wanted, Func<PhidgetDevice, string> keyOf, Func<PhidgetDevice, bool> usable)
            {
                var left = wanted.GroupBy(k => k).ToDictionary(g => g.Key, g => g.Count());
                foreach (var d in running)
                {
                    string key = keyOf(d);
                    if (key == null || !left.TryGetValue(key, out int n) || n == 0 || !usable(d)) { Others.Add(d); continue; }
                    left[key] = n - 1;
                    if (!_byKey.TryGetValue(key, out var same)) _byKey[key] = same = new Queue<PhidgetDevice>();
                    same.Enqueue(d);
                    Count++;
                }
            }

            public PhidgetDevice Take(string key) => _byKey.TryGetValue(key, out var same) && same.Count > 0 ? same.Dequeue() : null;
        }

        // ── Private load helpers ─────────────────────────────────────────────────

        // A link and the entries its names resolve to
        private sealed class LinkPlan
        {
            public PhidgetsLinkInst Inst;
            public PhidgetDevice Input;
            public PhidgetDevice[] Outputs;
            public bool InputTaken;
            public string Key;   // every setting it runs on
        }

        // Links pick their input and output by variable name; the entries they pick are opened by the link, not on their own
        private List<LinkPlan> PlanLinks(Config config)
        {
            var plans = new List<LinkPlan>();
            if (config?.PhidgetsLinkInstances == null) return plans;
            // A channel can be opened once: an input or output an earlier link already uses is not opened again
            var usedBy = new Dictionary<object, string>();
            foreach (var inst in config.PhidgetsLinkInstances)
            {
                if (inst == null) continue;
                string title = LinkNames.TitleOf(inst);
                var input = LinkNames.FindInput(config, inst.Input);
                var names = LinkNames.OutputNames(inst);
                var outputs = names.Select(n => LinkNames.FindOutput(config, n)).ToArray();
                bool inputTaken = input != null && usedBy.ContainsKey(input);
                if (inputTaken)
                    RaiseError($"Link {title}: the input '{inst.Input}' is already read by link {usedBy[input]}; this link is not started. Add its outputs to that link instead.");
                else
                {
                    if (input != null) usedBy[input] = title;
                    for (int i = 0; i < outputs.Length; i++)
                    {
                        if (outputs[i] == null) continue;
                        if (usedBy.TryGetValue(outputs[i], out var other))
                        {
                            RaiseError($"Link {title}: the output '{names[i]}' is already driven by link {other}; this link leaves it out.");
                            outputs[i] = null;
                        }
                        else usedBy[outputs[i]] = title;
                    }
                }
                plans.Add(new LinkPlan
                {
                    Inst = inst, Input = input, Outputs = outputs, InputTaken = inputTaken,
                    Key = string.Join("\n---\n", new object[] { inst, input }.Concat(outputs).Select(ConfigYaml.TextOf)),
                });
            }
            return plans;
        }

        private void LoadLinks(List<LinkPlan> plans, KeptDevices kept = null)
        {
            BeginStatus(DeviceCategories.Links);
            foreach (var plan in plans)
            {
                var inst = plan.Inst;
                var input = plan.Input;
                var outputs = plan.Outputs;
                PhidgetsLink link = null;
                try
                {
                    bool isNew = false;
                    link = KeptOr(kept, plan.Key, () => { isNew = true; return new PhidgetsLink(inst, input, outputs); });
                    Links.Add(link);
                    if (isNew)
                    {
                        link.ErrorLog += RaiseError;
                        link.InfoLog  += RaiseInfo;
                        if (!plan.InputTaken) _ = link.Start();   // reports a missing input / output itself
                    }
                }
                catch (Exception ex) { RaiseError("Error loading link config: " + ex.Message); }

                // A link has an input and its outputs, possibly on other hubs: each is checked where it lives
                var parts = new List<StatusPart>
                {
                    new StatusPart(input?.Serial ?? 0, input?.HubPort ?? 0, () => PhidgetDevice.IsAttached(link?.InputChannel)),
                };
                for (int i = 0; i < Math.Max(1, outputs.Length); i++)
                {
                    int at = i;
                    var o = i < outputs.Length ? outputs[i] : null;
                    parts.Add(new StatusPart(o?.Serial ?? 0, o?.HubPort ?? 0, () => PhidgetDevice.IsAttached(link?.OutputChannel(at))));
                }
                Track(DeviceCategories.Links, StatusEntry.NameOf(inst.Name, "Link"), input?.HubPort ?? 0, input?.Channel, parts.ToArray())
                    .Key = StatusEntry.KeyOf(inst);
            }
        }

        // An Output that a link took over while the app runs is closed so the link can open its channel (an output the
        // link lets go of opens on its own again after a restart: outputs are not reloaded live)
        private void ReleaseOutputsOwnedByLinks(Config config)
        {
            var owned = LinkNames.Owned(config);
            foreach (var o in owned.OfType<PhidgetsOutputInst>())
            {
                string at = LinkNames.KeyOf(o);
                for (int i = 0; i < Outputs.Length; i++)
                {
                    var d = Outputs[i];
                    if (d == null || LinkNames.KeyOf(d.Serial, d.HubPort, d.Channel) != at) continue;
                    d.Close();
                    Outputs[i] = null;
                    RaiseInfo($"Output {o.UserVariable} [{o.HubPort}] Ch:{o.Channel} is now driven by a link.");
                }
                string key = StatusEntry.KeyOf(o);
                lock (_statusLock)
                    if (_status.TryGetValue(DeviceCategories.Outputs, out var list)) list.RemoveAll(e => e.Key == key);
            }
        }

        private void LoadGates(Config config)
        {
            BeginStatus(DeviceCategories.Gates);
            if (config?.PhidgetsGateInstances == null) return;
            int idx = 0;
            foreach (var inst in config.PhidgetsGateInstances)
            {
                try
                {
                    string outRef = string.IsNullOrWhiteSpace(inst.ProsimDataRef)
                        ? "test"
                        : "system.gates." + inst.ProsimDataRef;
                    Gates[idx] = new PhidgetsOutput(
                        inst.Serial, inst.HubPort, inst.Channel, outRef, _connection, true,
                        inst.ProsimDataRefOff  != null ? "system.gates." + inst.ProsimDataRefOff  : null,
                        inst.ProsimDataRef2    != null ? "system.gates." + inst.ProsimDataRef2    : null,
                        inst.Operator);
                    Gates[idx].ErrorLog += RaiseError;
                    Gates[idx].InfoLog  += RaiseInfo;
                    if (inst.Inverse == true)                             Gates[idx].Inverse    = true;
                    if (inst.DelayOn    != null && inst.DelayOn    > 0)  Gates[idx].Delay      = (int)inst.DelayOn;
                    if (inst.MaxTimeOn  != null && inst.MaxTimeOn  > 0)  Gates[idx].MaxTimeOn  = (int)inst.MaxTimeOn;
                }
                catch (Exception ex) { RaiseError("Error loading gate config: " + ex.Message); }
                Track(DeviceCategories.Gates, StatusEntry.NameOf(inst.ProsimDataRef), inst.Serial, inst.HubPort, inst.Channel, At(Gates, idx)).Key = StatusEntry.KeyOf(inst);
                idx++;
            }
        }

        // PhidgetsOutputInst.ValueDim defaults to 0.7. An instance that still has that value is treated as "not set" and
        // gets GeneralConfig.OutputDefaultDimValue (an instance that really wants exactly 0.7 while the general default is
        // different cannot be distinguished from one that left it out).
        private const double InstanceDefaultDim = 0.7;

        private double ResolveDim(double instanceDim)
            => instanceDim != InstanceDefaultDim ? instanceDim : DefaultDimValue;

        private void LoadOutputs(Config config)
        {
            BeginStatus(DeviceCategories.Outputs);
            if (config?.PhidgetsOutputInstances == null) return;
            var owned = LinkNames.Owned(config);
            int idx = 0;
            foreach (var inst in config.PhidgetsOutputInstances)
            {
                if (LinkNames.LeftToLinks(inst, owned)) { idx++; continue; }
                try
                {
                    string outRef = string.IsNullOrWhiteSpace(inst.ProsimDataRef)
                        ? "test"
                        : "system.indicators." + inst.ProsimDataRef;
                    Outputs[idx] = new PhidgetsOutput(
                        inst.Serial, inst.HubPort, inst.Channel, outRef, _connection, false,
                        inst.ProsimDataRefOff != null ? "system.indicators." + inst.ProsimDataRefOff : null);
                    Outputs[idx].ErrorLog += RaiseError;
                    Outputs[idx].InfoLog  += RaiseInfo;
                    Outputs[idx].BlinkFastIntervalMs = BlinkFastIntervalMs;
                    Outputs[idx].BlinkSlowIntervalMs = BlinkSlowIntervalMs;
                    if (inst.Inverse == true)                            Outputs[idx].Inverse   = true;
                    if (inst.DelayOn   != null && inst.DelayOn   > 0)   Outputs[idx].Delay     = (int)inst.DelayOn;
                    if (inst.MaxTimeOn != null && inst.MaxTimeOn > 0)   Outputs[idx].MaxTimeOn = (int)inst.MaxTimeOn;
                    if (inst.ValueOff  != 0)                            Outputs[idx].ValueOff  = inst.ValueOff;
                    if (inst.ValueOn   != 1)                            Outputs[idx].ValueOn   = inst.ValueOn;
                    Outputs[idx].ValueDim = ResolveDim(inst.ValueDim);
                    Outputs[idx].Frequency = inst.Frequency;
                    if (!string.IsNullOrEmpty(inst.UserVariable))
                    {
                        Outputs[idx].UserVariable = inst.UserVariable;
                        RaiseInfo($"[WIRING] Output Hub:{inst.HubPort} Ch:{inst.Channel} UserVariable='{inst.UserVariable}'");
                    }
                }
                catch (Exception ex) { RaiseError("Error loading output config: " + ex.Message); }
                Track(DeviceCategories.Outputs, StatusEntry.NameOf(inst.ProsimDataRef, inst.UserVariable), inst.Serial, inst.HubPort, inst.Channel, At(Outputs, idx)).Key = StatusEntry.KeyOf(inst);
                idx++;
            }
        }

        private void LoadAudioOutputs(Config config)
        {
            BeginStatus(DeviceCategories.Audio);
            if (config?.PhidgetsAudioInstances == null) return;
            // Audio has its own array so it never overwrites regular outputs
            int idx = 0;
            foreach (var inst in config.PhidgetsAudioInstances)
            {
                try
                {
                    AudioOutputs[idx] = new PhidgetsOutput(
                        inst.Serial, inst.HubPort, inst.Channel,
                        string.IsNullOrWhiteSpace(inst.ProsimDataRef) ? "test" : "system.audio." + inst.ProsimDataRef, _connection, false,
                        inst.ProsimDataRefOff != null ? "system.audio." + inst.ProsimDataRefOff : null);
                    AudioOutputs[idx].ErrorLog += RaiseError;
                    AudioOutputs[idx].InfoLog  += RaiseInfo;
                    if (inst.Inverse == true)                         AudioOutputs[idx].Inverse   = true;
                    if (inst.DelayOn   != null && inst.DelayOn   > 0) AudioOutputs[idx].Delay     = (int)inst.DelayOn;
                    if (inst.MaxTimeOn != null && inst.MaxTimeOn > 0) AudioOutputs[idx].MaxTimeOn = (int)inst.MaxTimeOn;
                    // An audio instance accepts the same settings as an output (it derives from PhidgetsOutputInst), so honour them
                    AudioOutputs[idx].BlinkFastIntervalMs = BlinkFastIntervalMs;
                    AudioOutputs[idx].BlinkSlowIntervalMs = BlinkSlowIntervalMs;
                    if (inst.ValueOff != 0)                           AudioOutputs[idx].ValueOff  = inst.ValueOff;
                    if (inst.ValueOn  != 1)                           AudioOutputs[idx].ValueOn   = inst.ValueOn;
                    AudioOutputs[idx].ValueDim = ResolveDim(inst.ValueDim);
                    if (!string.IsNullOrEmpty(inst.UserVariable))
                    {
                        AudioOutputs[idx].UserVariable = inst.UserVariable;
                        RaiseInfo($"[WIRING] Audio Hub:{inst.HubPort} Ch:{inst.Channel} UserVariable='{inst.UserVariable}'");
                    }
                }
                catch (Exception ex) { RaiseError("Error loading audio config: " + ex.Message); }
                Track(DeviceCategories.Audio, StatusEntry.NameOf(inst.ProsimDataRef), inst.Serial, inst.HubPort, inst.Channel, At(AudioOutputs, idx)).Key = StatusEntry.KeyOf(inst);
                idx++;
            }
        }

        // What a running output is recognised by (an entry that cannot be used matches none, so what ran for it is closed)
        private static string VoltageOutputKey(PhidgetsVoltageOutputInst inst)
            => PhidgetsVoltageOutput.ProblemWith(inst) == null ? PhidgetsVoltageOutput.WiringOf(inst) : ConfigYaml.TextOf(inst);

        private void LoadVoltageOutputs(Config config, KeptDevices kept = null)
        {
            BeginStatus(DeviceCategories.VoltageOut);
            if (config?.PhidgetsVoltageOutputInstances == null) return;
            var owned = LinkNames.Owned(config);
            int idx = 0;
            foreach (var inst in config.PhidgetsVoltageOutputInstances)
            {
                if (LinkNames.LeftToLinks(inst, owned)) { idx++; continue; }
                try
                {
                    string problem = PhidgetsVoltageOutput.ProblemWith(inst);
                    if (problem != null) throw new ArgumentException($"{inst.ProsimDataRef}: {problem}");
                    bool isNew = false;
                    var vo = VoltageOutputs[idx] = KeptOr(kept, VoltageOutputKey(inst), () =>
                    {
                        isNew = true;
                        var d = new PhidgetsVoltageOutput(
                            inst.Serial, inst.HubPort,
                            string.IsNullOrWhiteSpace(inst.ProsimDataRef) ? ProsimRefCatalog.Gauges : ProsimRefCatalog.WithPrefix(inst.ProsimDataRef, ProsimRefCatalog.Gauges),
                            _connection);
                        d.ErrorLog += RaiseError;
                        d.InfoLog  += RaiseInfo;
                        return d;
                    });
                    string settings = ConfigYaml.TextOf(inst);
                    if (vo.SettingsText != settings) vo.Apply(inst);
                    vo.SettingsText = settings;
                    if (isNew) _ = vo.Open();
                }
                catch (Exception ex) { RaiseError("Error loading voltage output config: " + ex.Message); }
                Track(DeviceCategories.VoltageOut, StatusEntry.NameOf(inst.ProsimDataRef), inst.Serial, inst.HubPort, inst.SinChannel, At(VoltageOutputs, idx)).Key = StatusEntry.KeyOf(inst);
                idx++;
            }
        }

        private void LoadBLDCMotors(Config config)
        {
            BeginStatus(DeviceCategories.BLDCMotors);
            if (config?.PhidgetsBLDCMotorInstances == null) return;
            int idx = 0;
            foreach (var inst in config.PhidgetsBLDCMotorInstances)
            {
                try
                {
                    var opts = inst.Options;   // every tuning value; the ones left empty get the built-in defaults
                    BLDCMotors[idx] = new PhidgetsBLDCMotor(
                        inst.Serial, inst.HubPort, _connection,
                        inst.Reversed, inst.Offset,
                        inst.RefTurnOn, inst.RefCurrentPos, inst.RefTargetPos,
                        inst.Acceleration, opts, inst.RefTurnOn2);
                    BLDCMotors[idx].ErrorLog += RaiseError;
                    BLDCMotors[idx].InfoLog  += RaiseInfo;
                    // The constructor cannot log (nobody is subscribed yet), so a failed construction is reported here
                    if (BLDCMotors[idx].StartupError != null)
                        RaiseError($"BLDC motor {inst.Serial} port {inst.HubPort} failed to start: {BLDCMotors[idx].StartupError}");
                    else
                    {
                        var m = BLDCMotors[idx];
                        m.MarkQueued();
                        QueueMotor(m.OpenAsync);
                    }
                }
                catch (Exception ex) { RaiseError("Error loading BLDC motor config: " + ex.Message); }
                Track(DeviceCategories.BLDCMotors, StatusEntry.NameOf(inst.RefTargetPos, "BL DC motor"), inst.Serial, inst.HubPort, null, At(BLDCMotors, idx)).Key = StatusEntry.KeyOf(inst);
                idx++;
            }
        }

        private void LoadDCMotors(Config config)
        {
            BeginStatus(DeviceCategories.DCMotors);
            if (config?.PhidgetsDCMotorInstances == null) return;
            int idx = 0;
            foreach (var inst in config.PhidgetsDCMotorInstances)
            {
                try
                {
                    var opts = inst.Options;   // every tuning value; the ones left out get the built-in defaults

                    DCMotors[idx] = new PhidgetsDCMotor(
                        inst.Serial, inst.HubPort, _connection, options: opts)
                    {
                        Reversed              = inst.Reversed,
                        CurrentLimit          = inst.CurrentLimit,
                        Acceleration          = inst.Acceleration > 0 ? inst.Acceleration : 50,
                        TargetBrakingStrength = 1,
                    };
                    DCMotors[idx].ErrorLog += RaiseError;
                    DCMotors[idx].InfoLog  += RaiseInfo;

                    // Optional voltage-input feedback (position sensor)
                    if (inst.VoltageInput != null)
                    {
                        var voltageIn = new PhidgetsVoltageInput(
                            inst.VoltageInput.Serial,
                            inst.VoltageInput.HubPort,
                            inst.VoltageInput.Channel,
                            _connection,
                            prosimDataRef:      "",
                            prosimDataRefOnOff: "",
                            inputPoints:        inst.VoltageInput.InputPoints.ToArray(),
                            outputPoints:       inst.VoltageInput.OutputPoints.ToArray(),
                            interpolationMode:  inst.VoltageInput.InterpolationMode,
                            curvePower:         inst.VoltageInput.CurvePower,
                            dataInterval:       inst.VoltageInput.DataInterval,
                            minChangeDetection: inst.VoltageInput.MinChangeTriggerValue,
                            useRange:           inst.VoltageInput.UseRange);
                        voltageIn.MinChangeTriggerValue = inst.VoltageInput.MinChangeTriggerValue;
                        voltageIn.ErrorLog += RaiseError;
                        voltageIn.InfoLog  += RaiseInfo;
                        DCMotors[idx].VoltageInput = voltageIn;
                    }

                    var dc = DCMotors[idx];
                    dc.MarkQueued();
                    QueueMotor(dc.InitializeAsync);

                    // Subscribe to ProSim target ref if configured (moves are ignored until the motor is attached)
                    if (!string.IsNullOrWhiteSpace(inst.RefTargetPos))
                        DCMotors[idx].SubscribeTargetRef(inst.RefTargetPos);
                }
                catch (Exception ex)
                {
                    RaiseError("Error loading DC motor config (index " + idx + "): " + ex.Message);
                }
                Track(DeviceCategories.DCMotors, StatusEntry.NameOf(inst.RefTargetPos, "DC motor"), inst.Serial, inst.HubPort, null, At(DCMotors, idx)).Key = StatusEntry.KeyOf(inst);
                idx++;
            }
        }

        private void LoadServos(Config config, KeptDevices kept = null)
        {
            BeginStatus(DeviceCategories.Servos);
            if (config?.PhidgetsServoInstances == null) return;
            int idx = 0;
            foreach (var inst in config.PhidgetsServoInstances)
            {
                try
                {
                    Servos[idx] = KeptOr(kept, ConfigYaml.TextOf(inst), () =>
                    {
                        var d = new PhidgetsServo(inst, _connection);
                        d.ErrorLog += RaiseError;
                        d.InfoLog  += RaiseInfo;
                        d.MarkQueued();
                        QueueMotor(d.OpenAsync);
                        return d;
                    });
                }
                catch (Exception ex) { RaiseError($"Error loading servo config (index {idx}): {ex.Message}"); }
                Track(DeviceCategories.Servos, StatusEntry.NameOf(ProsimRefCatalog.WithoutPrefix(inst.RefTargetPos, ProsimRefCatalog.Gauges), "Servo"), inst.Serial, inst.HubPort, inst.Channel, At(Servos, idx)).Key = StatusEntry.KeyOf(inst);
                idx++;
            }
        }

        // Motors (servos and the trim wheel too) are created at startup but opened last, by StartMotors. A motor controller that does not
        // answer makes the Phidget22 library wait ~10 s per attempt, and while it waits the opens of every other channel, on
        // every hub, are held up too. Opening the motors after everything else keeps a dead motor from stalling the cockpit.
        private readonly List<Func<System.Threading.Tasks.Task>> _queuedMotorOpens = new List<Func<System.Threading.Tasks.Task>>();
        private readonly List<System.Threading.Tasks.Task> _motorOpens = new List<System.Threading.Tasks.Task>();

        private volatile bool _motorsStarted;   // StartMotors was called: what is queued later need not wait

        private void QueueMotor(Func<System.Threading.Tasks.Task> open)
        {
            lock (_motorOpens) _queuedMotorOpens.Add(open);
        }

        /// <summary>
        /// Opens the motors queued by <see cref="LoadOutputDevices"/> (in the background). Call once the other devices have
        /// opened. Safe to call more than once: later calls do nothing. Returns how many were started.
        /// </summary>
        public int StartMotors()
        {
            if (_shutDown) return 0;
            _motorsStarted = true;
            Func<System.Threading.Tasks.Task>[] queued;
            lock (_motorOpens)
            {
                queued = _queuedMotorOpens.ToArray();
                _queuedMotorOpens.Clear();
            }
            if (queued.Length == 0) return 0;

            RaiseInfo($"Opening {queued.Length} motor(s) now that the other devices are open.");
            foreach (var open in queued)
            {
                if (_shutDown) return 0;
                System.Threading.Tasks.Task t;
                try { t = open() ?? System.Threading.Tasks.Task.CompletedTask; }
                catch (Exception ex) { RaiseError("Motor open failed: " + ex.Message); continue; }
                lock (_motorOpens) _motorOpens.Add(t);
            }
            return queued.Length;
        }

        /// <summary>
        /// Re-opens every device whose open gave up and that lives where <paramref name="back"/> says something came back:
        /// a hub that became visible again (e.g. after losing power), or a device on a port of a hub that stayed (a motor
        /// controller whose own power supply was switched back on). Devices that were attached before need nothing:
        /// Phidget22 keeps their channels open and re-attaches them by itself. Motors go last, once the others have opened,
        /// as at startup (a motor that does not answer holds up every other open). Returns how many devices were re-opened.
        /// Never throws.
        /// </summary>
        public async System.Threading.Tasks.Task<int> ReopenMissing(Arrivals back)
        {
            if (back == null || back.IsEmpty) return 0;
            string what = back.ToString();

            int others = Reopen(NonMotorDevices(), back.Includes);
            if (others > 0)
            {
                RaiseInfo($"{what} is back: re-opening {others} device(s) that had not opened.");
                await PhidgetDevice.WaitForOpensToSettle(15000);
            }

            int motors = Reopen(MotorDevices(), back.Includes);
            if (motors > 0) RaiseInfo($"{what} is back: re-opening {motors} motor(s) that had not opened.");
            return others + motors;
        }

        private int Reopen(IEnumerable<PhidgetDevice> devices, Func<int, int, bool> isBack)
        {
            int n = 0;
            lock (_reloadLock)   // not while a category is being reloaded / unloaded
            {
                if (_shutDown) return 0;
                foreach (var d in devices)
                {
                    try { if (d != null && d.ReopenMissing(isBack)) n++; }
                    catch (Exception ex) { RaiseError("Re-opening a device failed: " + ex.Message); }
                }
            }
            return n;
        }

        // Outputs (and gates / audio) are left out: they open without a timeout, so Phidget22 keeps waiting for them
        private IEnumerable<PhidgetDevice> NonMotorDevices()
        {
            foreach (var d in VoltageOutputs) yield return d;
            foreach (var d in Encoders)       yield return d;
            foreach (var d in Inputs)         yield return d;
            foreach (var d in MultiInputs)    yield return d;
            foreach (var d in VoltageInputs)  yield return d;
            foreach (var d in Links.ToArray()) yield return d;
        }

        private IEnumerable<PhidgetDevice> MotorDevices()
        {
            foreach (var d in BLDCMotors) yield return d;
            foreach (var d in DCMotors)   yield return d;
            foreach (var d in Servos)     yield return d;
            yield return TrimWheel;   // its motor and encoder
        }

        /// <summary>Completes when every motor started by <see cref="StartMotors"/> has opened or given up.</summary>
        internal System.Threading.Tasks.Task WhenMotorsOpened()
        {
            lock (_motorOpens) return System.Threading.Tasks.Task.WhenAll(_motorOpens.ToArray());
        }

        private void LoadEncoders(Config config, KeptDevices kept = null)
        {
            BeginStatus(DeviceCategories.Encoders);
            if (config?.PhidgetsEncoderInstances == null) return;
            int idx = 0;
            foreach (var inst in config.PhidgetsEncoderInstances)
            {
                try
                {
                    Encoders[idx] = KeptOr(kept, ConfigYaml.TextOf(inst), () =>
                    {
                        string encRef = string.IsNullOrWhiteSpace(inst.ProsimDataRef)
                            ? "test"
                            : ProsimRefCatalog.WithPrefix(inst.ProsimDataRef, ProsimRefCatalog.Encoders);
                        var d = new PhidgetsEncoder(
                            inst.Serial, inst.HubPort, inst.Channel,
                            encRef, _connection, openNow: false);
                        d.ScaleFactor  = PhidgetsEncoder.SpeedOf(inst);
                        d.UpdateRate   = inst.UpdateRate ?? PhidgetsEncoder.DefaultUpdateRate;
                        d.CarryFractions = true;
                        d.ErrorLog    += RaiseError;
                        d.InfoLog     += RaiseInfo;
                        _ = d.Open();   // once its settings are in place
                        return d;
                    });
                }
                catch (Exception ex) { RaiseError("Error loading encoder config: " + ex.Message); }
                Track(DeviceCategories.Encoders, StatusEntry.NameOf(inst.ProsimDataRef), inst.Serial, inst.HubPort, inst.Channel, At(Encoders, idx)).Key = StatusEntry.KeyOf(inst);
                idx++;
            }
        }

        private void LoadButtons(Config config)
        {
            int idx = 0;
            // (No early return when the section is missing: the Pause button below is added regardless.)
            foreach (var inst in config?.PhidgetsButtonInstances ?? new List<PhidgetsButtonInst>())
            {
                try
                {
                    string btnRef = string.IsNullOrWhiteSpace(inst.ProsimDataRef)
                        ? "test"
                        : PhidgetsButton.FullRef(inst.ProsimDataRef);
                    var b = new PhidgetsButton(
                        idx, inst.Name, _connection,
                        btnRef, inst.InputValue, inst.OffInputValue);
                    b.ErrorLog += RaiseError;
                    b.InfoLog  += RaiseInfo;
                    Buttons.Add(b);
                    idx++;
                }
                catch (Exception ex) { RaiseError("Error loading button config: " + ex.Message); }
            }
            // Always add a Pause button so the user can toggle simulator pause
            try
            {
                var pause = new PhidgetsButton(idx, "Pause", _connection, "simulator.pause", true, false);
                pause.ErrorLog += RaiseError;
                pause.InfoLog  += RaiseInfo;
                Buttons.Add(pause);
            }
            catch (Exception ex) { RaiseError("Error adding Pause button: " + ex.Message); }
        }

        private void LoadTrimWheel(Config config)
        {
            BeginStatus(DeviceCategories.TrimWheel);
            var inst = config?.CustomTrimWheelInstance;
            if (inst == null) return;

            // Motor and (optional) encoder, each checked on its own hub
            var motor = Part(inst.Serial, inst.HubPort, () => TrimWheel?.Motor);
            if (inst.Encoder == null)
                Track(DeviceCategories.TrimWheel, "Trim wheel", inst.HubPort, null, motor);
            else
                Track(DeviceCategories.TrimWheel, "Trim wheel", inst.HubPort, null, motor,
                    Part(inst.Encoder.Serial, inst.Encoder.HubPort, () => TrimWheel?.Encoder));

            try
            {
                TrimWheel = new Custom_TrimWheel(
                    inst.Serial,
                    inst.HubPort,
                    _connection,
                    inst.Reversed,
                    inst.DirtyUp,
                    inst.DirtyDown,
                    inst.CleanUp,
                    inst.CleanDown,
                    inst.APOnDirty,
                    inst.APOnClean,
                    inst.Accelerate,
                    inst.Range != null ? inst.Range.ToArray() : new double[] { -1.0, 1.0 },
                    inst.Encoder)
                {
                    AccelerateLevel = inst.AccelerateLevel,
                    ReverseOnStop = inst.ReverseOnStop,
                    ReverseOnStopMs = inst.ReverseOnStopMs,
                };
                TrimWheel.ErrorLog += RaiseError;
                TrimWheel.InfoLog  += RaiseInfo;
                TrimWheel.MarkQueued();
                QueueMotor(TrimWheel.OpenAsync);
                RaiseInfo("TrimWheel loaded (serial " + inst.Serial + ").");
            }
            catch (Exception ex)
            {
                RaiseError("Error loading TrimWheel config: " + ex.Message);
            }
        }

        private void LoadParkingBrake(Config config)
        {
            var inst = config?.CustomParkingBrakeInstance;
            if (inst == null) return;
            try
            {
                ParkingBrake = new Custom_ParkingBrake(
                    _connection,
                    switchVariable:             inst.SwitchVariable,
                    relayVariable:              inst.RelayVariable,
                    toeBrakeThreshold:          inst.ToeBrakeThreshold,
                    releaseToeBrakeThreshold:   inst.ReleaseToeBrakeThreshold,
                    releaseVariable:            inst.ReleaseVariable,
                    releaseDelayOnMs:           inst.ReleaseDelayOnMs,
                    releaseMaxTimeOnMs:         inst.ReleaseMaxTimeOnMs);
                ParkingBrake.ErrorLog += RaiseError;
                ParkingBrake.InfoLog  += RaiseInfo;
                RaiseInfo("Custom_ParkingBrake loaded (Variable-driven).");
            }
            catch (Exception ex)
            {
                RaiseError("Error loading Custom_ParkingBrake: " + ex.Message);
            }
        }

        private void LoadInputs(Config config, KeptDevices kept = null)
        {
            BeginStatus(DeviceCategories.Inputs);
            if (config?.PhidgetsInputInstances == null) return;
            var owned = LinkNames.Owned(config);
            int idx = 0, linked = 0;
            foreach (var inst in config.PhidgetsInputInstances)
            {
                if (LinkNames.LeftToLinks(inst, owned)) { idx++; linked++; continue; }
                try
                {
                    Inputs[idx] = KeptOr(kept, ConfigYaml.TextOf(inst), () =>
                    {
                        string inRef = string.IsNullOrWhiteSpace(inst.ProsimDataRef)
                            ? "test"
                            : "system.switches." + inst.ProsimDataRef;
                        var d = new PhidgetsInput(
                            inst.Serial, inst.HubPort, inst.Channel,
                            _connection, inRef,
                            inst.InputValue, inst.OffInputValue);
                        d.ErrorLog += RaiseError;
                        d.InfoLog  += RaiseInfo;
                        if (!string.IsNullOrEmpty(inst.ProsimDataRef2))
                            d.ProsimDataRef2 = inst.ProsimDataRef2;
                        if (!string.IsNullOrEmpty(inst.ProsimDataRef3))
                            d.ProsimDataRef3 = inst.ProsimDataRef3;
                        d.ApiCalls = inst.ApiCalls;
                        if (!string.IsNullOrEmpty(inst.UserVariable))
                        {
                            d.UserVariable = inst.UserVariable;
                            RaiseInfo("[WIRING] Input Hub:" + inst.HubPort + " Ch:" + inst.Channel + " UserVariable='" + inst.UserVariable + "'");
                        }
                        return d;
                    });
                }
                catch (Exception ex) { RaiseError("Error loading input config: " + ex.Message); }
                Track(DeviceCategories.Inputs, StatusEntry.NameOf(inst.ProsimDataRef, inst.UserVariable), inst.Serial, inst.HubPort, inst.Channel, At(Inputs, idx)).Key = StatusEntry.KeyOf(inst);
                idx++;
            }
            RaiseInfo("Inputs loaded (" + (idx - linked) + ")." + (linked > 0 ? " " + linked + " more opened by links." : ""));
        }

        private void LoadMultiInputs(Config config, KeptDevices kept = null)
        {
            BeginStatus(DeviceCategories.MultiInput);
            if (config?.PhidgetsMultiInputInstances == null) return;
            int idx = 0;
            foreach (var inst in config.PhidgetsMultiInputInstances)
            {
                try
                {
                    MultiInputs[idx] = KeptOr(kept, ConfigYaml.TextOf(inst), () =>
                    {
                        string inRef = string.IsNullOrWhiteSpace(inst.ProsimDataRef)
                            ? "test"
                            : "system.switches." + inst.ProsimDataRef;
                        var d = new PhidgetsMultiInput(
                            inst.Serial, inst.HubPort, inst.Channels.ToArray(),
                            _connection, inRef, inst.Mappings, inst.ApiCalls);
                        d.ErrorLog += RaiseError;
                        d.InfoLog  += RaiseInfo;
                        return d;
                    });
                }
                catch (Exception ex) { RaiseError("Error loading multi-input config: " + ex.Message); }
                Track(DeviceCategories.MultiInput, StatusEntry.NameOf(inst.ProsimDataRef), inst.Serial, inst.HubPort, null, At(MultiInputs, idx)).Key = StatusEntry.KeyOf(inst);
                idx++;
            }
            RaiseInfo("Multi-inputs loaded (" + idx + ").");
        }

        private void LoadVoltageInputs(Config config, KeptDevices kept = null)
        {
            BeginStatus(DeviceCategories.VoltageIn);
            if (config?.PhidgetsVoltageInputInstances == null) return;
            var owned = LinkNames.Owned(config);
            int idx = 0, linked = 0;
            foreach (var inst in config.PhidgetsVoltageInputInstances)
            {
                if (LinkNames.LeftToLinks(inst, owned)) { idx++; linked++; continue; }
                try
                {
                    VoltageInputs[idx] = KeptOr(kept, ConfigYaml.TextOf(inst), () =>
                    {
                        string viRef = string.IsNullOrWhiteSpace(inst.ProsimDataRef)
                            ? "test"
                            : "system.analog." + inst.ProsimDataRef;
                        string viOnOffRef = !string.IsNullOrEmpty(inst.ProsimDataRefOnOff)
                            ? "system.switches." + inst.ProsimDataRefOnOff
                            : "";
                        var d = new PhidgetsVoltageInput(
                            inst.Serial, inst.HubPort, inst.Channel, _connection,
                            viRef, viOnOffRef,
                            inst.InputPoints.ToArray(), inst.OutputPoints.ToArray(),
                            inst.InterpolationMode, inst.CurvePower,
                            inst.DataInterval, inst.MinChangeTriggerValue, inst.UseRange);
                        d.RoundUp   = true;
                        d.ErrorLog += RaiseError;
                        d.InfoLog  += RaiseInfo;
                        return d;
                    });
                }
                catch (Exception ex) { RaiseError("Error loading voltage input config: " + ex.Message); }
                Track(DeviceCategories.VoltageIn, StatusEntry.NameOf(inst.ProsimDataRef), inst.Serial, inst.HubPort, inst.Channel, At(VoltageInputs, idx)).Key = StatusEntry.KeyOf(inst);
                idx++;
            }
            RaiseInfo("Voltage inputs loaded (" + (idx - linked) + ")." + (linked > 0 ? " " + linked + " more for links." : ""));
        }

        // ── Logging helpers ──────────────────────────────────────────────────────

        private void RaiseInfo(string msg)  => InfoLog?.Invoke(msg);
        private void RaiseError(string msg) => ErrorLog?.Invoke(msg);
    }
}
