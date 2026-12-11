using Phidget22;
using System;
using System.Threading.Tasks;

namespace Phidgets2Prosim
{
    /// <summary>
    /// Direct Input → Output link (no ProSim). A voltage input (or digital input) drives the duty cycle (PWM) of a digital output.
    /// Serial / HubPort / Channel (from <see cref="PhidgetDevice"/>) describe the INPUT; the Out* values describe the output.
    /// </summary>
    internal class PhidgetsLink : PhidgetDevice
    {
        private readonly PhidgetsLinkInst _cfg;
        private VoltageRatioInput _ratio;
        private VoltageInput _volts;
        private DigitalInput _digital;
        private DigitalOutput _out;
        private double _lastDuty = -1;
        private bool _running;

        /// <summary>Raised on every update with (raw input value, resulting duty cycle 0..1).</summary>
        public event Action<double, double> Changed;

        public string LastError { get; private set; }
        public bool IsRunning => _running;
        /// <summary>The input channel that is open now (null when the link is not running).</summary>
        internal Phidget InputChannel => (Phidget)_digital ?? (Phidget)_volts ?? _ratio;
        internal Phidget OutputChannel => _out;

        public string InputKey =>$"{_cfg.Serial}:{_cfg.HubPort}:{_cfg.Channel}";
        public string OutputKey => $"{_cfg.OutSerial}:{_cfg.OutHubPort}:{_cfg.OutChannel}";

        public PhidgetsLink(PhidgetsLinkInst cfg)
        {
            _cfg = cfg;
            Serial = cfg.Serial;
            HubPort = cfg.HubPort;
            Channel = cfg.Channel;
        }

        /// <summary>Maps a raw input value (ratio / volts, or 0/1 for digital) to a duty cycle 0..1.</summary>
        public static double Map(PhidgetsLinkInst c, double x)
        {
            double t;
            if (c.SourceType == LinkSourceType.DigitalInput)
            {
                t = x >= 0.5 ? 1 : 0;
                if (c.InvertInput) t = 1 - t;
            }
            else
            {
                double span = c.InputMax - c.InputMin;
                t = Math.Abs(span) < 1e-9 ? 0 : (x - c.InputMin) / span;
                t = Math.Max(0, Math.Min(1, t));
                if (c.InvertInput) t = 1 - t;
                if (c.CurvePower > 0 && Math.Abs(c.CurvePower - 1) > 1e-9) t = Math.Pow(t, c.CurvePower);
            }
            double duty = c.OutputMin + (c.OutputMax - c.OutputMin) * t;
            return Math.Max(0, Math.Min(1, duty));
        }

        private static void Configure(Phidget p, int serial, int hubPort, int channel)
        {
            p.DeviceSerialNumber = serial;
            if (hubPort >= 0)
            {
                p.HubPort = hubPort;
                p.IsRemote = true;
            }
            p.Channel = channel;
        }

        public async Task<bool> Start()
        {
            if (_running) return true;
            _running = true;
            LastError = null;
            try
            {
                string name = $"Link [{HubPort}] Ch:{Channel} -> [{_cfg.OutHubPort}] Ch:{_cfg.OutChannel}";

                // Each channel gets its settings (and the current duty) back whenever it re-attaches: a hub that lost
                // power comes back with the output off at its default frequency and the input at its default rate
                var output = _out = new DigitalOutput();
                Configure(output, _cfg.OutSerial, _cfg.OutHubPort, _cfg.OutChannel);
                RestoreOnAttach(output, name + " (output)", () =>
                {
                    ApplyFrequency(output);
                    _lastDuty = -1;                       // write the duty again even if it did not change
                    TryInitial(() => Update(ReadInput()));
                });
                await Task.Run(() => output.Open(5000));
                if (!_running) { Stop(); return false; } // stopped (e.g. config reloaded) while opening
                ApplyFrequency(output);

                switch (_cfg.SourceType)
                {
                    case LinkSourceType.DigitalInput:
                        var digital = _digital = new DigitalInput();
                        Configure(digital, Serial, HubPort, Channel);
                        digital.StateChange += (s, e) => Update(e.State ? 1 : 0);
                        RestoreOnAttach(digital, name + " (input)", () => TryInitial(() => Update(digital.State ? 1 : 0)));
                        await Task.Run(() => digital.Open(5000));
                        TryInitial(() => Update(digital.State ? 1 : 0));
                        break;

                    default:
                        if (_cfg.UseRange)
                        {
                            var volts = _volts = new VoltageInput();
                            Configure(volts, Serial, HubPort, Channel);
                            volts.VoltageChange += (s, e) => Update(e.Voltage);
                            Action configure = () =>
                            {
                                volts.VoltageChangeTrigger = _cfg.MinChangeTriggerValue;
                                volts.DataInterval = _cfg.DataInterval;
                            };
                            RestoreOnAttach(volts, name + " (input)", () => { configure(); TryInitial(() => Update(volts.Voltage)); });
                            await Task.Run(() => volts.Open(5000));
                            configure();
                            TryInitial(() => Update(volts.Voltage));
                        }
                        else
                        {
                            var ratio = _ratio = new VoltageRatioInput();
                            Configure(ratio, Serial, HubPort, Channel);
                            ratio.VoltageRatioChange += (s, e) => Update(e.VoltageRatio);
                            Action configure = () =>
                            {
                                ratio.VoltageRatioChangeTrigger = _cfg.MinChangeTriggerValue;
                                ratio.DataInterval = _cfg.DataInterval;
                            };
                            RestoreOnAttach(ratio, name + " (input)", () => { configure(); TryInitial(() => Update(ratio.VoltageRatio)); });
                            await Task.Run(() => ratio.Open(5000));
                            configure();
                            TryInitial(() => Update(ratio.VoltageRatio));
                        }
                        break;
                }
                SendInfoLog($"-> Link started: [{HubPort}] Ch:{Channel} -> [{_cfg.OutHubPort}] Ch:{_cfg.OutChannel}");
                return true;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                SendErrorLog($"Error starting link [{HubPort}] Ch:{Channel} -> [{_cfg.OutHubPort}] Ch:{_cfg.OutChannel}: {ex.Message}");
                Stop();
                return false;
            }
        }

        // The first reading may not be available yet; the change events will deliver it
        private static void TryInitial(Action a) { try { a(); } catch { } }

        // The PWM frequency, clamped to what the device supports (it resets to the default when the device restarts)
        private void ApplyFrequency(DigitalOutput o)
        {
            if (!_cfg.Frequency.HasValue) return;
            o.Frequency = Math.Max(o.MinFrequency, Math.Min(o.MaxFrequency, _cfg.Frequency.Value));
        }

        // The current input reading (0/1 for digital); throws when the input is not attached or has no reading yet
        private double ReadInput()
        {
            if (_digital != null) return _digital.State ? 1 : 0;
            if (_volts != null) return _volts.Voltage;
            if (_ratio != null) return _ratio.VoltageRatio;
            throw new InvalidOperationException("no input");
        }

        private void Update(double x)
        {
            try
            {
                double duty = Map(_cfg, x);
                Changed?.Invoke(x, duty);
                if (_out == null || Math.Abs(duty - _lastDuty) < 0.0005) return;
                _lastDuty = duty;
                var o = _out;
                o.BeginSetDutyCycle(duty, ar => { try { o.EndSetDutyCycle(ar); } catch { } }, null);
            }
            catch (Exception ex) { SendErrorLog("Link update failed: " + ex.Message); }
        }

        public void Stop()
        {
            _running = false;
            try { if (_out != null && _out.IsOpen) _out.DutyCycle = 0; } catch { }
            foreach (var p in new Phidget[] { _ratio, _volts, _digital, _out })
            {
                try { if (p != null && p.IsOpen) p.Close(); } catch { }
            }
            _ratio = null; _volts = null; _digital = null; _out = null;
            _lastDuty = -1;
        }

        // Used by the editor test to free the channels, then hand them back
        public void Disconnect() { _released = true; Stop(); }
        public void Reconnect() { _released = false; _ = Start(); }
        private bool _released;

        /// <summary>A link that failed to start is started again when the hub of its input or its output comes back.</summary>
        public override bool ReopenMissing(Func<int, int, bool> isBack)
        {
            if (_running || _released || LastError == null) return false;
            if (!isBack(_cfg.Serial, _cfg.HubPort) && !isBack(_cfg.OutSerial, _cfg.OutHubPort)) return false;
            _ = Start();
            return true;
        }
    }
}
