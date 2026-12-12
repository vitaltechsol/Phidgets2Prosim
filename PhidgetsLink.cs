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

        public bool IsVoltageOutput => _volts != null;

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
            if (_volts != null)   // as the Voltage Out treats a ProSim value (a zero scale gives just the offset)
                return _volts.ScaleFactor != 0 ? PhidgetsVoltageOutput.ToVolts(value, _volts.ScaleFactor, _volts.Offset) : _volts.Offset;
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

    /// <summary>
    /// Input → output link (no ProSim). The two ends are config entries picked by their variable name (see
    /// <see cref="LinkNames"/>); the link opens their channels itself. Serial / HubPort / Channel (from
    /// <see cref="PhidgetDevice"/>) describe the input.
    /// </summary>
    internal class PhidgetsLink : PhidgetDevice
    {
        private readonly PhidgetsLinkInst _cfg;
        private readonly PhidgetDevice _input;    // PhidgetsInputInst or PhidgetsVoltageInputInst (null: not found)
        private readonly PhidgetDevice _output;   // PhidgetsOutputInst or PhidgetsVoltageOutputInst (null: not found)
        private readonly LinkMapping _map;
        private readonly string _inputVariable;
        private readonly bool _holdable;          // a switch input: a Button can hold it on (HeldSwitches)
        private double _raw;                      // the last reading from the input itself

        private VoltageRatioInput _ratio;
        private VoltageInput _volts;
        private DigitalInput _digital;
        private DigitalOutput _pwm;
        private VoltageOutput _vout;
        private double _lastOut = double.NaN;
        private bool _running;

        /// <summary>Raised on every update with (input reading, 1 while a Button holds the switch on; output value: duty 0..1, or volts for a Voltage Out).</summary>
        public event Action<double, double> Changed;

        public string LastError { get; private set; }
        public bool IsRunning => _running;
        public bool IsVoltageOutput => _map.IsVoltageOutput;
        /// <summary>The input channel that is open now (null when the link is not running).</summary>
        internal Phidget InputChannel => (Phidget)_digital ?? (Phidget)_volts ?? _ratio;
        internal Phidget OutputChannel => (Phidget)_pwm ?? _vout;

        public string InputKey => LinkNames.KeyOf(_input);
        public string OutputKey => LinkNames.KeyOf(_output);
        public string Title => !string.IsNullOrWhiteSpace(_cfg.Name) ? _cfg.Name : $"{_cfg.Input} → {_cfg.Output}";

        public PhidgetsLink(PhidgetsLinkInst cfg, PhidgetDevice input, PhidgetDevice output)
        {
            _cfg = cfg ?? new PhidgetsLinkInst();
            _input = input is PhidgetsInputInst || input is PhidgetsVoltageInputInst ? input : null;
            _output = output is PhidgetsOutputInst || output is PhidgetsVoltageOutputInst ? output : null;
            _map = new LinkMapping(_input, _output);
            _inputVariable = LinkNames.VariableOf(_input)?.Trim();
            _holdable = _input is PhidgetsInputInst && !string.IsNullOrEmpty(_inputVariable);
            if (_input != null)
            {
                Serial = _input.Serial;
                HubPort = _input.HubPort;
                Channel = _input.Channel;
            }
        }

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

        public async Task<bool> Start()
        {
            if (_running) return true;
            LastError = null;
            if (_input == null || _output == null)
            {
                LastError = _input == null
                    ? $"no Input or Voltage In named '{_cfg.Input}'"
                    : $"no Output or Voltage Out named '{_cfg.Output}'";
                SendErrorLog($"Link {Title}: {LastError}. Set that entry to Variable with this name, or pick another one in the Links editor.");
                return false;
            }
            _running = true;
            if (_holdable) { HeldSwitches.Changed -= OnHeldChanged; HeldSwitches.Changed += OnHeldChanged; }
            string name = $"Link {Title} {Where(_input)} -> {Where(_output)}";
            try
            {
                // Each channel gets its settings (and the current value) back whenever it re-attaches: a hub that lost
                // power comes back with the output off at its default frequency and the input at its default rate
                Phidget output;
                if (_output is PhidgetsVoltageOutputInst vo)
                {
                    output = _vout = new VoltageOutput();
                    Configure(output, vo.Serial, vo.HubPort, vo.SinChannel);
                }
                else
                {
                    output = _pwm = new DigitalOutput();
                    Configure(output, _output.Serial, _output.HubPort, _output.Channel, hubPortDevice: _output.Channel == -1);
                }
                RestoreOnAttach(output, name + " (output)", () =>
                {
                    ApplyFrequency();
                    _lastOut = double.NaN;                    // write the value again even if it did not change
                    TryInitial(() => Update(ReadInput()));
                });
                await Task.Run(() => output.Open(5000));
                if (!_running) { Stop(); return false; }     // stopped (e.g. config reloaded) while opening
                ApplyFrequency();

                // The input: its change event feeds Update; a voltage input also gets its trigger and rate (again on attach)
                Phidget input;
                Action configure = null;
                var vi = _input as PhidgetsVoltageInputInst;
                if (vi == null)
                {
                    var digital = _digital = new DigitalInput();
                    digital.StateChange += (s, e) => Update(e.State ? 1 : 0);
                    input = digital;
                }
                else if (vi.UseRange)
                {
                    var volts = _volts = new VoltageInput();
                    volts.VoltageChange += (s, e) => Update(e.Voltage);
                    configure = () => { volts.VoltageChangeTrigger = vi.MinChangeTriggerValue; volts.DataInterval = vi.DataInterval; };
                    input = volts;
                }
                else
                {
                    var ratio = _ratio = new VoltageRatioInput();
                    ratio.VoltageRatioChange += (s, e) => Update(e.VoltageRatio);
                    configure = () => { ratio.VoltageRatioChangeTrigger = vi.MinChangeTriggerValue; ratio.DataInterval = vi.DataInterval; };
                    input = ratio;
                }
                Configure(input, _input.Serial, _input.HubPort, _input.Channel);
                RestoreOnAttach(input, name + " (input)", () => { configure?.Invoke(); TryInitial(() => Update(ReadInput())); });
                await Task.Run(() => input.Open(5000));
                configure?.Invoke();
                TryInitial(() => Update(ReadInput()));

                SendInfoLog($"-> {name} started");
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                SendErrorLog($"Error starting link {name}: {ex.Message}");
                Stop();
                return false;
            }
        }

        // The first reading may not be available yet; the change events will deliver it
        private static void TryInitial(Action a) { try { a(); } catch { } }

        // The Output's PWM frequency (it resets to the default when the device restarts); nothing for a Voltage Out
        private void ApplyFrequency() => TrySetFrequency(_pwm, (_output as PhidgetsOutputInst)?.Frequency, $"Link {Title}");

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
                double value = _map.Value(raw);
                // The input still sets its variable, as it would when it runs on its own
                if (!string.IsNullOrEmpty(_inputVariable)) VariableManager.Set(_inputVariable, (int)Math.Round(value));
                double result = _map.Output(value);
                Changed?.Invoke(raw, result);

                var pwm = _pwm;
                var vout = _vout;
                if (pwm == null && vout == null) return;
                double step = vout != null ? 0.005 : 0.0005;
                if (!double.IsNaN(_lastOut) && Math.Abs(result - _lastOut) < step) return;
                _lastOut = result;
                // not blocking: this runs on the input's event thread
                if (pwm != null)
                    pwm.BeginSetDutyCycle(result, ar => { try { pwm.EndSetDutyCycle(ar); } catch { } }, null);
                else
                    vout.BeginSetVoltage(PhidgetsVoltageOutput.ClampToDevice(vout, result), ar => { try { vout.EndSetVoltage(ar); } catch { } }, null);
            }
            catch (Exception ex) { SendErrorLog($"Link {Title} update failed: " + ex.Message); }
        }

        public void Stop()
        {
            _running = false;
            HeldSwitches.Changed -= OnHeldChanged;
            try { if (_pwm != null && _pwm.IsOpen) _pwm.DutyCycle = 0; } catch { }
            try { if (_vout != null && _vout.IsOpen) _vout.Voltage = 0; } catch { }
            foreach (var p in new Phidget[] { _ratio, _volts, _digital, _pwm, _vout })
            {
                try { if (p != null && p.IsOpen) p.Close(); } catch { }
            }
            _ratio = null; _volts = null; _digital = null; _pwm = null; _vout = null;
            _lastOut = double.NaN;
            _raw = 0;
        }

        // Used by the editor tests to free the channels, then hand them back
        public void Disconnect() { _released = true; Stop(); }
        public void Reconnect() { _released = false; _ = Start(); }
        private bool _released;

        /// <summary>A link that failed to start is started again when the hub of its input or its output comes back.</summary>
        public override bool ReopenMissing(Func<int, int, bool> isBack)
        {
            if (_running || _released || LastError == null || _input == null || _output == null) return false;
            if (!isBack(_input.Serial, _input.HubPort) && !isBack(_output.Serial, _output.HubPort)) return false;
            _ = Start();
            return true;
        }
    }
}
