using Phidget22;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Phidgets2Prosim
{
    /// <summary>
    /// How a Link turns an input reading into an output value, using only the settings of the two entries it names.
    /// The input gives the value it would send to ProSim: a switch its Active / Inactive value, a voltage input its curve
    /// value. An Output turns that into a PWM duty cycle between its Off and On values (a switch is on for any non-zero
    /// value; a curve value is scaled by the top of the curve), flipped by its Invert setting. A Voltage Out turns it into
    /// volts with its scale factor and offset, the same way it treats a ProSim value.
    /// </summary>
    internal sealed class LinkMapping
    {
        private readonly PhidgetsInputInst _digital;
        private readonly PhidgetsVoltageInputInst _voltage;
        private readonly double[] _inPts, _outPts;
        private readonly double _curveTop;
        private readonly PhidgetsOutputInst _pwm;
        private readonly PhidgetsVoltageOutputInst _volts;

        public LinkMapping(PhidgetDevice input, PhidgetDevice output)
        {
            _digital = input as PhidgetsInputInst;
            _voltage = input as PhidgetsVoltageInputInst;
            if (_voltage != null)
            {
                _inPts = _voltage.InputPoints?.ToArray() ?? new double[0];
                _outPts = _voltage.OutputPoints?.ToArray() ?? new double[0];
                _curveTop = _outPts.Length > 0 ? _outPts.Max() : 0;
            }
            _pwm = output as PhidgetsOutputInst;
            _volts = output as PhidgetsVoltageOutputInst;
        }

        /// <summary>The value the input stands for (what it would send to ProSim).</summary>
        public double Value(double raw)
        {
            if (_digital != null) return raw >= 0.5 ? _digital.InputValue : _digital.OffInputValue;
            if (_voltage != null) return VoltageInterpolator.Interpolate(raw, _inPts, _outPts, _voltage.InterpolationMode, _voltage.CurvePower);
            return raw;
        }

        /// <summary>Where the value sits, 0..1: on/off for a switch, the share of the curve's top for a voltage input.</summary>
        private double Level(double value)
        {
            if (_voltage != null) return _curveTop > 0 ? Clamp01(value / _curveTop) : 0;
            return value != 0 ? 1 : 0;
        }

        /// <summary>The output value for an input value: a duty cycle 0..1 (Output) or volts (Voltage Out).</summary>
        public double Output(double value)
        {
            if (_volts != null) return PhidgetsVoltageOutput.VoltsFor(value, _volts);   // as the Voltage Out treats a ProSim value
            if (_pwm == null) return 0;
            double t = Level(value);
            if (_pwm.Inverse == true) t = 1 - t;
            return Clamp01(_pwm.ValueOff + (_pwm.ValueOn - _pwm.ValueOff) * t);
        }

        /// <summary>Raw input reading straight to the output value.</summary>
        public double Map(double raw) => Output(Value(raw));

        private static double Clamp01(double x) => Math.Max(0, Math.Min(1, x));
    }

    /// <summary>
    /// Switches held on from the app: a Button set to a Link switch holds the switch Input with that variable name on while
    /// it is pressed. A Link reading that switch then works as if the switch were on, until the last button lets go.
    /// </summary>
    internal static class HeldSwitches
    {
        private static readonly Dictionary<string, int> _held = new Dictionary<string, int>(StringComparer.Ordinal);

        /// <summary>Raised with the (trimmed) switch name when it becomes held or is let go.</summary>
        public static event Action<string> Changed;

        public static bool IsHeld(string name)
        {
            name = name?.Trim();
            if (string.IsNullOrEmpty(name)) return false;
            lock (_held) return _held.ContainsKey(name);
        }

        public static void Hold(string name) => Adjust(name, +1);
        public static void LetGo(string name) => Adjust(name, -1);

        // Counted, so two buttons on the same switch keep it on until both let go
        private static void Adjust(string name, int by)
        {
            name = name?.Trim();
            if (string.IsNullOrEmpty(name)) return;
            bool changed;
            lock (_held)
            {
                _held.TryGetValue(name, out int was);
                int now = Math.Max(0, was + by);
                if (now == 0) _held.Remove(name); else _held[name] = now;
                changed = (was > 0) != (now > 0);
            }
            if (changed) Changed?.Invoke(name);
        }
    }

    /// <summary>One output a Link drives: the entry its name picks, how the input maps onto it, and its channel.</summary>
    internal sealed class LinkOutput
    {
        internal LinkOutput(string name, PhidgetDevice entry, PhidgetDevice input)
        {
            Entry = entry is PhidgetsOutputInst || entry is PhidgetsVoltageOutputInst ? entry : null;
            Name = !string.IsNullOrWhiteSpace(name) ? name.Trim() : LinkNames.VariableOf(Entry)?.Trim() ?? "?";
            Map = new LinkMapping(input, Entry);
        }

        /// <summary>The variable name the link lists.</summary>
        public string Name { get; }
        /// <summary>PhidgetsOutputInst or PhidgetsVoltageOutputInst (null: no output has that name).</summary>
        public PhidgetDevice Entry { get; }
        public bool IsVoltage => Entry is PhidgetsVoltageOutputInst;
        public string Key => LinkNames.KeyOf(Entry);
        /// <summary>Why this output is not driven (not found, or its channel did not open); null when it is fine.</summary>
        public string Error { get; internal set; }

        internal LinkMapping Map { get; }
        internal DigitalOutput Pwm;
        internal VoltageOutput Vout;
        internal PhidgetDevice.ChannelOpener Opener;   // of the channel above; null when there is none
        internal double LastOut = double.NaN;
        internal Phidget Channel => (Phidget)Pwm ?? Vout;
    }

    /// <summary>
    /// Input → outputs link (no ProSim). The ends are config entries picked by their variable name (see
    /// <see cref="LinkNames"/>); the link opens their channels itself: the input once, then every output it drives.
    /// An output that is missing or does not open is reported and left out; the others still follow the input.
    /// Serial / HubPort / Channel (from <see cref="PhidgetDevice"/>) describe the input.
    /// </summary>
    internal class PhidgetsLink : PhidgetDevice
    {
        private readonly PhidgetsLinkInst _cfg;
        private readonly PhidgetDevice _input;    // PhidgetsInputInst or PhidgetsVoltageInputInst (null: not found)
        private readonly LinkMapping _inMap;      // the input's own value (what it would send to ProSim)
        private readonly List<LinkOutput> _outputs;
        private readonly string _inputVariable;
        private readonly bool _holdable;          // a switch input: a Button can hold it on (HeldSwitches)
        private double _raw;                      // the last reading from the input itself

        private VoltageRatioInput _ratio;
        private VoltageInput _volts;
        private DigitalInput _digital;
        private InputApiCalls _api;               // the Input's API calls (null: none, or not a digital input)
        private ChannelOpener _inputOpener;
        private bool _running;
        private readonly object _startLock = new object();   // held to create or drop the channels
        private volatile int _starts;                        // bumped by Start and Stop: an older start that is still opening ends

        /// <summary>
        /// Raised on every update with (input reading, 1 while a Button holds the switch on; one value per output, in the
        /// order of <see cref="Outputs"/>: duty 0..1, or volts for a Voltage Out).
        /// </summary>
        public event Action<double, double[]> Changed;

        public string LastError { get; private set; }
        public bool IsRunning => _running;
        /// <summary>The input channel that is open now (null when the link is not running).</summary>
        internal Phidget InputChannel => (Phidget)_digital ?? (Phidget)_volts ?? _ratio;
        /// <summary>The outputs the link names, in order (also the ones that were not found).</summary>
        public IReadOnlyList<LinkOutput> Outputs => _outputs;
        /// <summary>The channel of output <paramref name="i"/> that is open now (null when it is not).</summary>
        internal Phidget OutputChannel(int i) => i >= 0 && i < _outputs.Count ? _outputs[i].Channel : null;

        public string InputKey => LinkNames.KeyOf(_input);
        /// <summary>The channels of the outputs that were found.</summary>
        public IEnumerable<string> OutputKeys => _outputs.Where(o => o.Entry != null).Select(o => o.Key);
        public string Title => LinkNames.TitleOf(_cfg);

        /// <summary>
        /// <paramref name="outputs"/> are the entries the link's output names resolve to, in the same order (null where a
        /// name matches nothing). Without names in <paramref name="cfg"/>, each output goes by its own variable name.
        /// </summary>
        public PhidgetsLink(PhidgetsLinkInst cfg, PhidgetDevice input, params PhidgetDevice[] outputs)
        {
            _cfg = cfg ?? new PhidgetsLinkInst();
            _input = input is PhidgetsInputInst || input is PhidgetsVoltageInputInst ? input : null;
            _inMap = new LinkMapping(_input, null);
            outputs = outputs ?? new PhidgetDevice[0];
            var names = LinkNames.OutputNames(_cfg);
            _outputs = new List<LinkOutput>();
            for (int i = 0; i < Math.Max(names.Count, outputs.Length); i++)
                _outputs.Add(new LinkOutput(i < names.Count ? names[i] : null, i < outputs.Length ? outputs[i] : null, _input));
            _inputVariable = LinkNames.VariableOf(_input)?.Trim();
            _holdable = _input is PhidgetsInputInst && !string.IsNullOrEmpty(_inputVariable);
            if (_input != null)
            {
                Serial = _input.Serial;
                HubPort = _input.HubPort;
                Channel = _input.Channel;
            }
        }

        /// <summary>The link <paramref name="inst"/> with its ends looked up by name in <paramref name="cfg"/>.</summary>
        public static PhidgetsLink For(PhidgetsLinkInst inst, Config cfg)
            => new PhidgetsLink(inst, LinkNames.FindInput(cfg, inst?.Input),
                LinkNames.OutputNames(inst).Select(n => LinkNames.FindOutput(cfg, n)).ToArray());

        private static void Configure(Phidget p, int serial, int hubPort, int channel, bool hubPortDevice = false)
        {
            p.DeviceSerialNumber = serial;
            if (hubPort >= 0)
            {
                p.HubPort = hubPort;
                p.IsRemote = true;
                if (hubPortDevice) p.IsHubPortDevice = true;   // channel -1: the hub port itself is the output
            }
            p.Channel = channel;
        }

        private static string Where(PhidgetDevice d) => $"[{d.HubPort}] Ch:{LinkNames.ChannelOf(d)}";

        private string NameOf(LinkOutput o) => $"Link {Title} {Where(_input)} -> {o.Name} {Where(o.Entry)}";

        // The outputs that are not driven, and why; null when every one is
        private string Problems()
        {
            var bad = _outputs.Where(o => o.Error != null).Select(o => o.Entry == null ? o.Error : $"{o.Name}: {o.Error}").ToList();
            return bad.Count == 0 ? null : string.Join("; ", bad);
        }

        public async Task<bool> Start()
        {
            if (_running) return true;
            LastError = null;
            if (_input == null)
            {
                LastError = $"no Input or Voltage In named '{_cfg.Input}'";
                SendErrorLog($"Link {Title}: {LastError}. Set that entry to Variable with this name, or pick another one in the Links editor.");
                return false;
            }
            if (_outputs.Count == 0)
            {
                LastError = "no output picked";
                SendErrorLog($"Link {Title}: {LastError}. Pick at least one output in the Links editor.");
                return false;
            }
            foreach (var o in _outputs)
            {
                o.Error = o.Entry == null ? $"no Output or Voltage Out named '{o.Name}'" : null;
                if (o.Entry == null)
                    SendErrorLog($"Link {Title}: {o.Error}. Set that entry to Variable with this name, or remove it from the link in the Links editor.");
                else if (o.Entry is PhidgetsVoltageOutputInst v && PhidgetsVoltageOutput.ProblemWith(v) is string problem)
                    SendErrorLog($"Link {Title}: Voltage Out '{o.Name}' stays at 0 V. {problem}");
            }
            if (_outputs.All(o => o.Entry == null)) { LastError = Problems(); return false; }

            int start;
            lock (_startLock)
            {
                if (_running) return true;
                start = ++_starts;
                _running = true;
                if (_holdable) { HeldSwitches.Changed -= OnHeldChanged; HeldSwitches.Changed += OnHeldChanged; }
            }
            string name = $"Link {Title} {Where(_input)}";
            try
            {
                // Outputs first, one after the other: one that does not open is left out, the others still run
                foreach (var o in _outputs.Where(x => x.Entry != null))
                {
                    await OpenOutput(o, start);
                    if (start != _starts) return false;          // stopped (e.g. config reloaded) while opening
                }
                if (_outputs.All(o => o.Channel == null))
                {
                    LastError = Problems();
                    Stop();
                    return false;
                }

                // The input: its change event feeds Update; a voltage input also gets its trigger and rate (again on attach)
                Phidget input;
                Action configure = null;
                InputApiCalls api = null;
                var vi = _input as PhidgetsVoltageInputInst;
                if (vi == null)
                {
                    var digital = new DigitalInput();
                    // the link opens the Input's channel instead of the Input itself, so it also makes the Input's API calls
                    var pi = _input as PhidgetsInputInst;
                    api = pi?.ApiCalls?.Count > 0 ? new InputApiCalls(name + " (input)", SendInfoLog, SendErrorLog, pi.ApiCalls) : null;
                    digital.StateChange += (s, e) =>
                    {
                        Update(e.State ? 1 : 0);
                        api?.OnState(e.State ? pi.InputValue : pi.OffInputValue);
                    };
                    if (api != null) digital.Detach += (s, e) => api.OnDetach();
                    input = digital;
                }
                else if (vi.UseRange)
                {
                    var volts = new VoltageInput();
                    volts.VoltageChange += (s, e) => Update(e.Voltage);
                    configure = () => { volts.VoltageChangeTrigger = vi.MinChangeTriggerValue; volts.DataInterval = vi.DataInterval; };
                    input = volts;
                }
                else
                {
                    var ratio = new VoltageRatioInput();
                    ratio.VoltageRatioChange += (s, e) => Update(e.VoltageRatio);
                    configure = () => { ratio.VoltageRatioChangeTrigger = vi.MinChangeTriggerValue; ratio.DataInterval = vi.DataInterval; };
                    input = ratio;
                }
                Configure(input, _input.Serial, _input.HubPort, _input.Channel);
                RestoreOnAttach(input, name + " (input)", () => { configure?.Invoke(); TryInitial(() => Update(ReadInput())); });
                ChannelOpener opener;
                lock (_startLock)
                {
                    if (start != _starts) return false;
                    _digital = input as DigitalInput; _volts = input as VoltageInput; _ratio = input as VoltageRatioInput;
                    _api = api;
                    opener = _inputOpener = new ChannelOpener(input);
                }
                if (!await opener.Open(null, 5000)) return false;   // stopped meanwhile
                TryInitial(() => Update(ReadInput()));

                LastError = Problems();
                SendInfoLog($"-> {name} -> {string.Join(", ", _outputs.Where(o => o.Channel != null).Select(o => $"{o.Name} {Where(o.Entry)}"))} started");
                return true;
            }
            catch (Exception ex)
            {
                if (start != _starts) return false;
                LastError = ex.Message;
                SendErrorLog($"Error starting link {name}: {ex.Message}");
                Stop();
                return false;
            }
        }

        // Opens one output; on failure it records why on the output, logs it and closes the channel again (no throw).
        // Each channel gets its settings (and the current value) back whenever it re-attaches: a hub that lost power
        // comes back with the output off at its default frequency.
        // Does nothing when the link was stopped or started again since `start`.
        private async Task<bool> OpenOutput(LinkOutput o, int start)
        {
            Phidget ch;
            if (o.Entry is PhidgetsVoltageOutputInst vo)
            {
                ch = new VoltageOutput();
                Configure(ch, vo.Serial, vo.HubPort, vo.SinChannel);
            }
            else
            {
                ch = new DigitalOutput();
                Configure(ch, o.Entry.Serial, o.Entry.HubPort, o.Entry.Channel, hubPortDevice: o.Entry.Channel == -1);
            }
            RestoreOnAttach(ch, NameOf(o) + " (output)", () =>
            {
                ApplyFrequency(o);
                o.LastOut = double.NaN;                   // write the value again even if it did not change
                TryInitial(() => Update(ReadInput()));
            });
            ChannelOpener opener;
            lock (_startLock)
            {
                if (start != _starts) return false;
                o.Error = null;
                o.LastOut = double.NaN;
                o.Vout = ch as VoltageOutput;
                o.Pwm = ch as DigitalOutput;
                opener = o.Opener = new ChannelOpener(ch);
            }
            try
            {
                return await opener.Open(null, 5000);   // (its frequency is applied on attach)
            }
            catch (Exception ex)
            {
                if (start != _starts) return false;
                o.Error = ex.Message;
                SendErrorLog($"Error starting link {NameOf(o)}: {ex.Message}");
                CloseOutput(o);
                return false;
            }
        }

        private static void CloseOutput(LinkOutput o)
        {
            var pwm = o.Pwm; var vout = o.Vout;
            try { if (pwm != null && pwm.IsOpen) pwm.DutyCycle = 0; } catch { }
            try { if (vout != null && vout.IsOpen) vout.Voltage = 0; } catch { }
            try { o.Opener?.Close(); } catch { }
            o.Pwm = null; o.Vout = null; o.Opener = null;
            o.LastOut = double.NaN;
        }

        // The first reading may not be available yet; the change events will deliver it
        private static void TryInitial(Action a) { try { a(); } catch { } }

        // The Output's PWM frequency (it resets to the default when the device restarts); nothing for a Voltage Out
        private void ApplyFrequency(LinkOutput o) => TrySetFrequency(o.Pwm, (o.Entry as PhidgetsOutputInst)?.Frequency, $"Link {Title} -> {o.Name}");

        // The current input reading (0/1 for digital); throws when the input is not attached or has no reading yet
        private double ReadInput()
        {
            if (_digital != null) return _digital.State ? 1 : 0;
            if (_volts != null) return _volts.Voltage;
            if (_ratio != null) return _ratio.VoltageRatio;
            throw new InvalidOperationException("no input");
        }

        // A Button pressed or let go on this link's switch: apply it with the switch's own last reading
        private void OnHeldChanged(string name)
        {
            if (name == _inputVariable) Update(_raw);
        }

        private void Update(double reading)
        {
            try
            {
                _raw = reading;
                double raw = _holdable && HeldSwitches.IsHeld(_inputVariable) ? 1 : reading;   // held: as if the switch were on
                double value = _inMap.Value(raw);
                // The input still sets its variable, as it would when it runs on its own
                if (!string.IsNullOrEmpty(_inputVariable)) VariableManager.Set(_inputVariable, (int)Math.Round(value));
                var results = new double[_outputs.Count];
                for (int i = 0; i < results.Length; i++) results[i] = _outputs[i].Map.Output(value);
                Changed?.Invoke(raw, results);
                for (int i = 0; i < results.Length; i++) Drive(_outputs[i], results[i]);
            }
            catch (Exception ex) { SendErrorLog($"Link {Title} update failed: " + ex.Message); }
        }

        private void Drive(LinkOutput o, double result)
        {
            var pwm = o.Pwm;
            var vout = o.Vout;
            if (pwm == null && vout == null) return;
            double step = vout != null ? 0.005 : 0.0005;
            if (!double.IsNaN(o.LastOut) && Math.Abs(result - o.LastOut) < step) return;
            o.LastOut = result;
            // not blocking: this runs on the input's event thread
            try
            {
                if (pwm != null)
                    pwm.BeginSetDutyCycle(result, ar => { try { pwm.EndSetDutyCycle(ar); } catch { } }, null);
                else
                    vout.BeginSetVoltage(PhidgetsVoltageOutput.ClampToDevice(vout, result), ar => { try { vout.EndSetVoltage(ar); } catch { } }, null);
            }
            catch (Exception ex) { SendErrorLog($"Link {Title} -> {o.Name} update failed: " + ex.Message); }
        }

        public void Stop()
        {
            lock (_startLock)
            {
                _starts++;
                _running = false;
                HeldSwitches.Changed -= OnHeldChanged;
                foreach (var o in _outputs) CloseOutput(o);
                try { _inputOpener?.Close(); } catch { }
                _inputOpener = null;
                _ratio = null; _volts = null; _digital = null;
                _api?.OnClose(); _api = null;
            }
            _raw = 0;
        }

        // Used by the editor tests to free the channels, then hand them back
        public void Disconnect() { _released = true; Stop(); }
        public void Reconnect() { _released = false; _ = Start(); }
        private bool _released;

        /// <summary>
        /// A link that failed to start is started again when the hub of its input or of one of its outputs comes back.
        /// While it runs, an output whose channel did not open is opened again when its own hub comes back.
        /// </summary>
        public override bool ReopenMissing(Func<int, int, bool> isBack)
        {
            if (_released || _input == null) return false;
            bool OutputBack(LinkOutput o) => o.Entry != null && isBack(o.Entry.Serial, o.Entry.HubPort);
            if (!_running)
            {
                if (LastError == null || _outputs.All(o => o.Entry == null)) return false;
                if (!isBack(_input.Serial, _input.HubPort) && !_outputs.Any(OutputBack)) return false;
                _ = Start();
                return true;
            }
            bool any = false;
            foreach (var o in _outputs.Where(x => x.Entry != null && x.Error != null && x.Channel == null && OutputBack(x)).ToList())
            {
                any = true;
                _ = ReopenOutput(o);
            }
            return any;
        }

        private async Task ReopenOutput(LinkOutput o)
        {
            int start = _starts;
            bool opened = await OpenOutput(o, start);
            if (start != _starts) return;                    // the link stopped meanwhile
            LastError = Problems();
            if (opened)
            {
                SendInfoLog($"-> {NameOf(o)} started");
                TryInitial(() => Update(ReadInput()));
            }
        }
    }
}
