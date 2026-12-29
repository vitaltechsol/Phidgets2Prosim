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

            lock (_motorOpens) { _motorOpens.Clear(); _queuedMotorOpens.Clear(); }
            LoadGates(config);
            LoadOutputs(config);
            LoadAudioOutputs(config);
            LoadVoltageOutputs(config);
            LoadBLDCMotors(config);
            LoadDCMotors(config);
            LoadEncoders(config);
            LoadButtons(config);
            LoadLinks(config);
            LoadTrimWheel(config);
            LoadParkingBrake(config);
        }

        // ── Load input-side devices (called after ProSim connect) ────────────────

        public void LoadInputDevices(Config config)
        {
            LoadInputs(config);
            LoadMultiInputs(config);
            LoadVoltageInputs(config);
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
            foreach (var l in Links) l.Stop();
            Links.Clear();
            EndStatus(DeviceCategories.Links);
        }

        private void UnloadInputs()      { PhidgetDevice.CancelPendingOpens(); for (int i = 0; i < Inputs.Length; i++)        { Inputs[i]?.Close();        Inputs[i] = null; } EndStatus(DeviceCategories.Inputs); }
        private void UnloadMultiInputs() { PhidgetDevice.CancelPendingOpens(); for (int i = 0; i < MultiInputs.Length; i++)   { MultiInputs[i]?.Close();   MultiInputs[i] = null; } EndStatus(DeviceCategories.MultiInput); }
        private void UnloadVoltageInputs() { PhidgetDevice.CancelPendingOpens(); for (int i = 0; i < VoltageInputs.Length; i++) { VoltageInputs[i]?.Dispose(); VoltageInputs[i] = null; } EndStatus(DeviceCategories.VoltageIn); }

        // Only the encoders' own opens are cancelled: other devices may still be opening
        private void UnloadEncoders() { for (int i = 0; i < Encoders.Length; i++) { Encoders[i]?.Close(); Encoders[i] = null; } EndStatus(DeviceCategories.Encoders); }

        private IEnumerable<PhidgetsEncoder> RunningEncoders()
            => Encoders.Concat(new[] { TrimWheel?.Encoder }).Where(e => e != null);

        /// <summary>
        /// Closes the running encoders on a channel (the trim wheel's too) so an editor test can open it. Hand the result to
        /// <see cref="ResumeEncoders"/> when the test is done.
        /// </summary>
        public List<PhidgetsEncoder> ReleaseEncodersOn(int serial, int hubPort, int channel)
        {
            lock (_reloadLock)
            {
                var released = RunningEncoders().Where(e => e.Serial == serial && e.HubPort == hubPort && e.Channel == channel).ToList();
                foreach (var e in released) e.Close();
                return released;
            }
        }

        /// <summary>Re-opens encoders closed by <see cref="ReleaseEncodersOn"/>, except those a reload has replaced meanwhile.</summary>
        public void ResumeEncoders(IEnumerable<PhidgetsEncoder> released)
        {
            lock (_reloadLock)
            {
                var running = RunningEncoders().ToList();
                foreach (var e in released)
                    if (running.Contains(e)) _ = e.Open();
            }
        }

        private readonly object _reloadLock = new object();

        /// <summary>
        /// Applies a saved / deleted mapping without restarting: closes every runtime object of the category and
        /// re-creates them from <paramref name="cfg"/>. Returns false when the category cannot be reloaded live yet
        /// (the change is in the config file and takes effect after a restart).
        /// <paramref name="inputsLoaded"/>: input categories are skipped while ProSim is not connected; they load fresh on connect.
        /// </summary>
        public bool ReloadCategory(string category, Config cfg, bool inputsLoaded)
        {
            lock (_reloadLock)
            {
                // Links own the entries they name, so a change to a link, or to an entry a link may name, reloads the links
                switch (category)
                {
                    case "Links":
                        // the Inputs are reopened only when the switches the links take over changed (a named Voltage In
                        // only ever runs through a link, so it never needs it)
                        bool inputsChanged = inputsLoaded && !_linkInputKeys.SetEquals(LinkInputKeys(cfg));
                        Relink(cfg, inputsChanged ? () => { UnloadInputs(); LoadInputs(cfg); } : (Action)null);
                        return true;
                    case "Inputs":
                        Relink(cfg, inputsLoaded ? () => { UnloadInputs(); LoadInputs(cfg); } : (Action)null);
                        return true;
                    case "Voltage In":
                        Relink(cfg, inputsLoaded ? () => { UnloadVoltageInputs(); LoadVoltageInputs(cfg); } : (Action)null);
                        return true;
                    case "Multi-Input":
                        if (inputsLoaded) { UnloadMultiInputs(); LoadMultiInputs(cfg); }
                        return true;
                    case DeviceCategories.Encoders:   // open since startup, with or without ProSim
                        UnloadEncoders();
                        LoadEncoders(cfg);
                        return true;
                    case "Outputs":
                    case "Voltage Out":
                        Relink(cfg, null);
                        return false;   // the outputs themselves need a restart; links that use them pick up the change now
                    default:
                        return false;
                }
            }
        }

        // Stops the links (freeing their channels), applies `reload`, then starts them again on what they now own
        private void Relink(Config cfg, Action reload)
        {
            UnloadLinks();
            reload?.Invoke();
            ReleaseOutputsOwnedByLinks(cfg);
            LoadLinks(cfg);
        }

        // The switches (Inputs) the loaded links took over, by channel
        private HashSet<string> _linkInputKeys = new HashSet<string>();

        private static HashSet<string> LinkInputKeys(Config cfg)
            => new HashSet<string>(LinkNames.Owned(cfg).OfType<PhidgetsInputInst>().Select(i => LinkNames.KeyOf(i)));

        // ── Private load helpers ─────────────────────────────────────────────────

        // Links pick their input and output by variable name; the entries they pick are opened by the link, not on their own
        private void LoadLinks(Config config)
        {
            BeginStatus(DeviceCategories.Links);
            _linkInputKeys = LinkInputKeys(config);
            if (config?.PhidgetsLinkInstances == null) return;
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

                PhidgetsLink link = null;
                try
                {
                    link = new PhidgetsLink(inst, input, outputs);
                    link.ErrorLog += RaiseError;
                    link.InfoLog  += RaiseInfo;
                    Links.Add(link);
                    if (!inputTaken) _ = link.Start();   // reports a missing input / output itself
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

        private void LoadVoltageOutputs(Config config)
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
                    VoltageOutputs[idx] = new PhidgetsVoltageOutput(
                        inst.Serial, inst.HubPort,
                        "system.gauge." + inst.ProsimDataRef, _connection);
                    var vo = VoltageOutputs[idx];
                    vo.ScaleFactor            = inst.ScaleFactor;
                    vo.Offset                 = inst.Offset;
                    vo.Interval               = inst.Interval;
                    vo.SmoothFactor           = inst.SmoothFactor;
                    vo.UseSinCos              = inst.UseSinCos;
                    vo.AmplitudeVolts         = inst.AmplitudeVolts;
                    vo.WrapDegrees360         = inst.WrapDegrees360;
                    vo.SwapSinCos             = inst.SwapSinCos;
                    vo.InvertSin              = inst.InvertSin;
                    vo.InvertCos              = inst.InvertCos;
                    vo.SmoothAngleStep        = inst.SmoothAngleStep;
                    vo.TargetUpdateIntervalMs = inst.TargetUpdateIntervalMs;
                    vo.TargetFilterAlpha      = inst.TargetFilterAlpha;
                    vo.DeadbandDegrees        = inst.DeadbandDegrees;
                    vo.CosSerial              = inst.CosSerial;
                    vo.CosHubPort             = inst.CosHubPort;
                    vo.SinChannel             = inst.SinChannel;
                    vo.CosChannel             = inst.CosChannel;
                    vo.ErrorLog              += RaiseError;
                    vo.InfoLog               += RaiseInfo;
                    _ = vo.Open();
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

        // Motors (and the trim wheel) are created at startup but opened last, by StartMotors. A motor controller that does not
        // answer makes the Phidget22 library wait ~10 s per attempt, and while it waits the opens of every other channel, on
        // every hub, are held up too. Opening the motors after everything else keeps a dead motor from stalling the cockpit.
        private readonly List<Func<System.Threading.Tasks.Task>> _queuedMotorOpens = new List<Func<System.Threading.Tasks.Task>>();
        private readonly List<System.Threading.Tasks.Task> _motorOpens = new List<System.Threading.Tasks.Task>();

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
            yield return TrimWheel;   // its motor and encoder
        }

        /// <summary>Completes when every motor started by <see cref="StartMotors"/> has opened or given up.</summary>
        internal System.Threading.Tasks.Task WhenMotorsOpened()
        {
            lock (_motorOpens) return System.Threading.Tasks.Task.WhenAll(_motorOpens.ToArray());
        }

        private void LoadEncoders(Config config)
        {
            BeginStatus(DeviceCategories.Encoders);
            if (config?.PhidgetsEncoderInstances == null) return;
            int idx = 0;
            foreach (var inst in config.PhidgetsEncoderInstances)
            {
                try
                {
                    string encRef = string.IsNullOrWhiteSpace(inst.ProsimDataRef)
                        ? "test"
                        : ProsimRefCatalog.WithPrefix(inst.ProsimDataRef, ProsimRefCatalog.Encoders);
                    Encoders[idx] = new PhidgetsEncoder(
                        inst.Serial, inst.HubPort, inst.Channel,
                        encRef, _connection, openNow: false);
                    Encoders[idx].ScaleFactor  = PhidgetsEncoder.SpeedOf(inst);
                    Encoders[idx].UpdateRate   = inst.UpdateRate ?? PhidgetsEncoder.DefaultUpdateRate;
                    Encoders[idx].CarryFractions = true;
                    Encoders[idx].ErrorLog    += RaiseError;
                    Encoders[idx].InfoLog     += RaiseInfo;
                    _ = Encoders[idx].Open();   // once its settings are in place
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
                    inst.Encoder);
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

        private void LoadInputs(Config config)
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
                    string inRef = string.IsNullOrWhiteSpace(inst.ProsimDataRef)
                        ? "test"
                        : "system.switches." + inst.ProsimDataRef;
                    Inputs[idx] = new PhidgetsInput(
                        inst.Serial, inst.HubPort, inst.Channel,
                        _connection, inRef,
                        inst.InputValue, inst.OffInputValue);
                    Inputs[idx].ErrorLog += RaiseError;
                    Inputs[idx].InfoLog  += RaiseInfo;
                    if (!string.IsNullOrEmpty(inst.ProsimDataRef2))
                        Inputs[idx].ProsimDataRef2 = inst.ProsimDataRef2;
                    if (!string.IsNullOrEmpty(inst.ProsimDataRef3))
                        Inputs[idx].ProsimDataRef3 = inst.ProsimDataRef3;
                    Inputs[idx].ApiCalls = inst.ApiCalls;
                    if (!string.IsNullOrEmpty(inst.UserVariable))
                    {
                        Inputs[idx].UserVariable = inst.UserVariable;
                        RaiseInfo("[WIRING] Input Hub:" + inst.HubPort + " Ch:" + inst.Channel + " UserVariable='" + inst.UserVariable + "'");
                    }
                }
                catch (Exception ex) { RaiseError("Error loading input config: " + ex.Message); }
                Track(DeviceCategories.Inputs, StatusEntry.NameOf(inst.ProsimDataRef, inst.UserVariable), inst.Serial, inst.HubPort, inst.Channel, At(Inputs, idx)).Key = StatusEntry.KeyOf(inst);
                idx++;
            }
            RaiseInfo("Inputs loaded (" + (idx - linked) + ")." + (linked > 0 ? " " + linked + " more opened by links." : ""));
        }

        private void LoadMultiInputs(Config config)
        {
            BeginStatus(DeviceCategories.MultiInput);
            if (config?.PhidgetsMultiInputInstances == null) return;
            int idx = 0;
            foreach (var inst in config.PhidgetsMultiInputInstances)
            {
                try
                {
                    string inRef = string.IsNullOrWhiteSpace(inst.ProsimDataRef)
                        ? "test"
                        : "system.switches." + inst.ProsimDataRef;
                    MultiInputs[idx] = new PhidgetsMultiInput(
                        inst.Serial, inst.HubPort, inst.Channels.ToArray(),
                        _connection, inRef, inst.Mappings, inst.ApiCalls);
                    MultiInputs[idx].ErrorLog += RaiseError;
                    MultiInputs[idx].InfoLog  += RaiseInfo;
                }
                catch (Exception ex) { RaiseError("Error loading multi-input config: " + ex.Message); }
                Track(DeviceCategories.MultiInput, StatusEntry.NameOf(inst.ProsimDataRef), inst.Serial, inst.HubPort, null, At(MultiInputs, idx)).Key = StatusEntry.KeyOf(inst);
                idx++;
            }
            RaiseInfo("Multi-inputs loaded (" + idx + ").");
        }

        private void LoadVoltageInputs(Config config)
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
                    string viRef = string.IsNullOrWhiteSpace(inst.ProsimDataRef)
                        ? "test"
                        : "system.analog." + inst.ProsimDataRef;
                    string viOnOffRef = !string.IsNullOrEmpty(inst.ProsimDataRefOnOff)
                        ? "system.switches." + inst.ProsimDataRefOnOff
                        : "";
                    VoltageInputs[idx] = new PhidgetsVoltageInput(
                        inst.Serial, inst.HubPort, inst.Channel, _connection,
                        viRef, viOnOffRef,
                        inst.InputPoints.ToArray(), inst.OutputPoints.ToArray(),
                        inst.InterpolationMode, inst.CurvePower,
                        inst.DataInterval, inst.MinChangeTriggerValue, inst.UseRange);
                    VoltageInputs[idx].RoundUp   = true;
                    VoltageInputs[idx].ErrorLog += RaiseError;
                    VoltageInputs[idx].InfoLog  += RaiseInfo;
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
