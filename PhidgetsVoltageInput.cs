using Phidget22;
using ProSimSDK;
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using YamlDotNet.Core.Tokens;

namespace Phidgets2Prosim
{

    //## 🎛️ Interpolation Methods Comparison

    //    This module supports 3 interpolation modes:

    //| Mode         | Description                                                                 | Use Case                                                   |
    //|--------------|-----------------------------------------------------------------------------|------------------------------------------------------------|
    //| `Linear`     | Connects points with straight lines.Fast, predictable, and simple.         | Most control inputs or sensors with linear behavior.       |
    //| `Curve`      | Applies exponential curve between points using a power factor.              | Useful for simulating human-like non-linear response (e.g., throttle sensitivity). |
    //| `Spline`     | Smooth cubic spline interpolation across multiple points.                  | Ideal when smooth transitions and acceleration/deceleration modeling are needed. |

    //---

    public enum InterpolationMode
    {
        Linear,
        Curve,
        Spline
    }

    internal class PhidgetsVoltageInput : PhidgetDevice
    {
        private VoltageRatioInput voltageRatioInput = new VoltageRatioInput();
        private VoltageInput voltageInput = new VoltageInput();
        public override System.Collections.Generic.IEnumerable<Phidget> GetChannels()
        {
            if (UseRange) yield return voltageInput; else yield return voltageRatioInput;
        }

        public override bool ReopenMissing(Func<int, int, bool> isBack)
        {
            Phidget channel = UseRange ? (Phidget)voltageInput : voltageRatioInput;
            if (!isBack(Serial, HubPort) || !NeedsReopen(channel)) return false;
            if (UseRange) OpenRange(); else Open();
            return true;
        }

        public string ProsimDataRefOnOff { get; set; } = "";
        public double[] InputPoints { get; set; }
        public double[] OutputPoints { get; set; }
        public int DataInterval { get; set; }

        // Use voltage range input instead of ratio
        public bool UseRange { get; set; } = false;

        // Event: subscribers get the new scaled value
        public event Action<double> onScaledValueChanged;

        public bool RoundUp { get; set; } = true;
        public InterpolationMode InterpolationMode { get; set; } = InterpolationMode.Linear;
        public double CurvePower { get; set; } = 2.0;
        public double MinChangeTriggerValue { get; set; }
        private System.Timers.Timer debounceTimer;
        private object debounceLock = new object();
        private int? pendingStateChange = null;

        private double _scaledValue = 0.0;
        private bool _loggedBadPoints;
        private readonly DataRef _dataRef;
        private readonly ChannelOpener _ratioOpener, _rangeOpener;   // only the one UseRange picks is opened

        /// <summary>True once a reading came in (<see cref="ScaledValue"/> starts at 0 before that).</summary>
        public bool HasValue { get; private set; }

        public double ScaledValue
        {
            get => _scaledValue;
            private set
            {
                if (value != _scaledValue)   // <-- simple change detection
                {
                    _scaledValue = value;
                    onScaledValueChanged?.Invoke(_scaledValue);
                }
            }
        }

        public PhidgetsVoltageInput(int serial, int hubPort, int channel, ProSimConnect connection,
            string prosimDataRef,
            string prosimDataRefOnOff,
            double[] inputPoints,
            double[] outputPoints,
            InterpolationMode interpolationMode = InterpolationMode.Spline,
            double curvePower = 2.0,
            int dataInterval = 50,
            double minChangeDetection = 0.002,
            bool useRange = false
           )
        {
            ProsimDataRef = prosimDataRef;
            ProsimDataRefOnOff = prosimDataRefOnOff;
            Connection = connection;
            Channel = channel;
            HubPort = hubPort;
            Serial = serial;
            InputPoints = inputPoints;
            OutputPoints = outputPoints;
            InterpolationMode = interpolationMode;
            CurvePower = curvePower;
            MinChangeTriggerValue = minChangeDetection;
            DataInterval = dataInterval;
            UseRange = useRange;
            _dataRef = SharedRef(ProsimDataRef, 200, Connection);   // never disposed: see PhidgetDevice.SharedRef

            _ratioOpener = new ChannelOpener(voltageRatioInput);
            _rangeOpener = new ChannelOpener(voltageInput);

            // A device that comes back after losing power reports at its default rate and sensitivity
            if (UseRange)
                RestoreOnAttach(voltageInput, $"Voltage input {ProsimDataRef} [{HubPort}] Ch:{Channel}", () =>
                {
                    voltageInput.VoltageChangeTrigger = MinChangeTriggerValue;
                    voltageInput.DataInterval = DataInterval;
                });
            else
                RestoreOnAttach(voltageRatioInput, $"Voltage input {ProsimDataRef} [{HubPort}] Ch:{Channel}", () =>
                {
                    voltageRatioInput.VoltageRatioChangeTrigger = MinChangeTriggerValue;
                    voltageRatioInput.DataInterval = DataInterval;
                });

            if (UseRange)
            {
                OpenRange();
            }

            else
            {
                Open();
            }

            debounceTimer = new System.Timers.Timer(180); // 180ms debounce
            debounceTimer.AutoReset = false; // Only fire once per change
            debounceTimer.Elapsed += (sender, e) =>
            {
                lock (debounceLock)
                {
                    if (pendingStateChange.HasValue)
                    {
                        debouncedSwitch(pendingStateChange.Value);
                        pendingStateChange = null;
                    }
                }
            };
        }

        private void StateRangeChange(object sender, Phidget22.Events.VoltageInputVoltageChangeEventArgs e)
        {
            if (!_rangeOpener.Closed) UpdateValue(e.Voltage);   // (being closed: its mapping no longer applies)
        }

        private void StateChange(object sender, Phidget22.Events.VoltageRatioInputVoltageRatioChangeEventArgs e)
        {
            if (!_ratioOpener.Closed) UpdateValue(e.VoltageRatio);
        }

        private void UpdateValue(double value)
        {
            double interpolated;
            try
            {
                interpolated = Interpolate(value);
            }
            catch (ArgumentException ex)
            {
                // Invalid InputPoints/OutputPoints (fewer than 2, or different lengths). This runs on Phidget22's event
                // thread, so report it (once) instead of throwing on every reading.
                if (!_loggedBadPoints)
                {
                    _loggedBadPoints = true;
                    SendErrorLog($"Voltage Input [{HubPort}] Ch {Channel} Ref {ProsimDataRef}: {ex.Message}");
                }
                return;
            }
            HasValue = true;
            ScaledValue = interpolated;

            var valueScaled = RoundUp ? Convert.ToInt32(Math.Round(interpolated, MidpointRounding.AwayFromZero)) : interpolated;

            if (ProsimDataRef != null && ProsimDataRef != "")
            {
                // ProSim gets whole numbers: a reading that rounds to what it already has is not sent again (a lever
                // reports up to 20 readings a second; most change only the decimals). Not logged per reading either: each
                // log line is a disk write, and this runs on the Phidget event thread.
                int toWrite = Convert.ToInt32(valueScaled);
                if (toWrite == _lastWritten) return;
                try
                {
                    ValueSent?.Invoke(toWrite);
                    _dataRef.value = toWrite;
                    _lastWritten = toWrite;
                }
                catch (Exception ex)
                {
                    SendInfoLog($"Error: Voltage Input [{HubPort}] Ch {Channel}: {value} | Ref: {ProsimDataRef}");
                    SendErrorLog(ex.ToString());
                }
                if (ProsimDataRefOnOff != "")
                {
                    lock (debounceLock)
                    {
                        pendingStateChange = valueScaled == 0 ? 0 : 1;
                        debounceTimer.Stop();  // Reset timer
                        debounceTimer.Start(); // Start again
                    }
                }
            }
        }


        // Turn switch on off after voltage changes have stopped
        private void debouncedSwitch(int state)
        {
            try
            {
                SendInfoLog($"~~> [{HubPort}] Ch {Channel}: {state} || OnOffRef: {ProsimDataRefOnOff}");
                WriteRef(ProsimDataRefOnOff, 200).value = state;   // one ref kept, not one per switch
            }
            catch (Exception ex)
            {
                SendInfoLog($"Error: Voltage Input  ProsimDataRefOnOff [{HubPort}] Ch {Channel}: {state} | Ref: {ProsimDataRefOnOff}");
                SendErrorLog(ex.ToString());
            }
        }

        private double Interpolate(double x) =>
            VoltageInterpolator.Interpolate(x, InputPoints, OutputPoints, InterpolationMode, CurvePower);

        // Re-opens the channel after Close() (e.g. after the editor's Preview released it)
        public void Reconnect()
        {
            if (UseRange) OpenRange(); else Open();
        }

        /// <summary>
        /// Closes the channel for good. Its ProSim refs are shared and stay registered (disposing one crashes the SDK: see
        /// <see cref="PhidgetDevice.SharedRef"/>), so the next input on the same DataRef reuses them. Use <see cref="Close"/>
        /// to release the channel for a while.
        /// </summary>
        public void Dispose()
        {
            Close();
            ReleaseRefs();
            try { debounceTimer?.Dispose(); } catch { }
        }

        private int? _lastWritten;   // the value ProSim last got (see UpdateValue)

        /// <summary>Raised with each value about to be sent to <see cref="PhidgetDevice.ProsimDataRef"/> (for tests).</summary>
        internal event Action<int> ValueSent;

        public void Close()
        {
            // On purpose (unload, editor preview): not re-opened when the hub comes back
            try
            {
                _ratioOpener.Close();
                _rangeOpener.Close();
                SendInfoLog($"-> Detached/Closed {ProsimDataRef} to  [{HubPort}] Ch:{Channel}");
            }
            catch (Exception ex)
            {
                SendErrorLog($"Voltage input Close failed - {ProsimDataRef} [{HubPort}] Ch:{Channel}: {ex.Message}");
            }
        }

        public async void Open()
        {
            try
            {
                SendInfoLog($"-> Attaching {ProsimDataRef} to  [{HubPort}] Ch:{Channel}");
                bool attached = await _ratioOpener.Open(() =>
                {
                    if (HubPort >= 0)
                    {
                        voltageRatioInput.HubPort = HubPort;
                        voltageRatioInput.IsRemote = true;
                        voltageRatioInput.IsHubPortDevice = Channel == -1;
                    }
                    voltageRatioInput.Channel = Channel;
                    voltageRatioInput.VoltageRatioChange -= StateChange;   // avoid double subscription on reopen
                    voltageRatioInput.VoltageRatioChange += StateChange;
                    voltageRatioInput.DeviceSerialNumber = Serial;
                }, OpenTimeoutMs, stayOpen: true);   // (its trigger and rate are applied on attach)
                if (attached) SendInfoLog($"-> Attached {ProsimDataRef} to  [{HubPort}] Ch:{Channel}");
            }
            catch (TimeoutException)
            {
                LogNotDetected($"Voltage input {ProsimDataRef}");
            }
            catch (Exception ex)
            {
                SendErrorLog("Error: -->  Opening Channel " + Channel + " Input " + ProsimDataRef);
                SendErrorLog(ex.ToString());
            }
        }

        public async void OpenRange()
        {
            try
            {
                SendInfoLog($"-> Attaching {ProsimDataRef} to  [{HubPort}] Ch:{Channel}");
                bool attached = await _rangeOpener.Open(() =>
                {
                    if (HubPort >= 0)
                    {
                        voltageInput.HubPort = HubPort;
                        voltageInput.IsRemote = true;
                        voltageInput.IsHubPortDevice = Channel == -1;
                    }
                    if (Channel > 0)
                    {
                        voltageInput.Channel = Channel;
                    }
                    voltageInput.VoltageChange -= StateRangeChange;   // avoid double subscription on reopen
                    voltageInput.VoltageChange += StateRangeChange;
                    voltageInput.DeviceSerialNumber = Serial;
                }, OpenTimeoutMs, stayOpen: true);   // (its trigger and rate are applied on attach)
                if (attached) SendInfoLog($"-> Attached {ProsimDataRef} to  [{HubPort}] Ch:{Channel}");
            }
            catch (TimeoutException)
            {
                LogNotDetected($"Voltage input {ProsimDataRef}");
            }
            catch (Exception ex)
            {
                SendErrorLog("Error: -->  Opening Channel " + Channel + " Input " + ProsimDataRef);
                SendErrorLog(ex.ToString());
            }
        }
    }
}
