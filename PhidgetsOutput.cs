using Phidget22;
using ProSimSDK;
using System;
using System.Diagnostics;
using System.Runtime.Remoting.Channels;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using YamlDotNet.Core.Tokens;

namespace Phidgets2Prosim
{
    internal class PhidgetsOutput : PhidgetDevice
    {
        DigitalOutput digitalOutput = new DigitalOutput();
        public override System.Collections.Generic.IEnumerable<Phidget> GetChannels() { yield return digitalOutput; }
        private CancellationTokenSource blinkCancellation;
        public int BlinkFastIntervalMs { get; set; } = 300; // Default blink interval
        public int BlinkSlowIntervalMs { get; set; } = 600; // Default blink interval
        public int MaxTimeOn { get; set; } = 0;
        public bool Inverse { get; set; } = false;
        public bool IsGate { get; set; }
        public string ProsimDataRefOff { get; set; }
		public string ProsimDataRef2 { get; set; }
		public string Operator { get; set; } = "OR";
        private bool _stateRef1 = false;
        private bool _stateRef2 = false;

        // Bumped by every TurnOn / TurnOff. A delayed "on" or a MaxTimeOn timer that finds a newer command has been issued
        // in the meantime is stale and does nothing (otherwise a gate that drops during DelayOn still turns on afterwards,
        // and an old timer switches a newer activation off early).
        private int _cmdGen;

		public int Delay { get; set; } = 0;
        public double ValueOn { get; set; } = 1;
        public double ValueOff { get; set; } = 0;
        public double ValueDim { get; set; } = 0.7;

        /// <summary>PWM frequency in Hz, set (clamped to the device's range) whenever the output attaches; null keeps the default.</summary>
        public double? Frequency
        {
            get => _frequency;
            set
            {
                _frequency = value;
                // set after the open was started: if the channel attached already, apply it now (else the attach does)
                bool attached;
                try { attached = digitalOutput.Attached; } catch { attached = false; }
                if (attached) ApplyFrequency();
            }
        }
        private double? _frequency;

        private void ApplyFrequency() => TrySetFrequency(digitalOutput, Frequency, $"Output {ProsimDataRef} [{HubPort}] Ch:{Channel}");
		private bool _initFromVarDone = false;

		private string _variable;
		public string UserVariable
		{
			get => _variable;
			set
			{
				// Re-wiring to another variable must drop the old subscription (EnsureVariableSubscription never replaces one)
				_variableSubscription?.Dispose();
				_variableSubscription = null;
				_variable = value;
				SendInfoLog($"[WIRE:OUTPUT] Variable property set to '{_variable ?? "<null>"}'");
				EnsureVariableSubscription();   // << subscribe now that we have a name
			}
		}

		private void TryInitFromVariable()
		{
			if (_initFromVarDone) return;

			try
			{
				if (!digitalOutput.IsOpen || !digitalOutput.Attached)  // <-- only act when attached
				{
					SendInfoLog("[SUB:OUTPUT] Device not attached yet; will init on attach.");
					return;            // (was a recursive call to itself: unbounded recursion / stack overflow)
				}

				if (string.IsNullOrWhiteSpace(_variable))
				{
					SendInfoLog("[SUB:OUTPUT] No variable configured; skipping init.");
					return;
				}

				var init = VariableManager.Get(_variable);
				bool on = init != 0;
				if (Inverse) on = !on;

				var duty = on ? ValueOn : ValueOff;
				RememberDuty(duty);
				digitalOutput.DutyCycle = duty;

				SendInfoLog($"[SUB:OUTPUT] Initial state from '{_variable}' = {init} => {(on ? "ON" : "OFF")} (Duty={duty})");
				_initFromVarDone = true;
			}
			catch (Phidget22.PhidgetException ex)
			{
				SendErrorLog("Initial duty set skipped (device not ready)");
				SendErrorLog(ex.ToString());
				// We'll try again on next attach event
			}
			catch (Exception ex)
			{
				SendErrorLog("Initial duty init failed");
				SendErrorLog(ex.ToString());
			}
		}

		private void EnsureVariableSubscription()
		{
			try
			{
				if (string.IsNullOrWhiteSpace(_variable))
				{
					SendInfoLog("[SUB:OUTPUT] Variable is null/empty — output will not follow a variable.");
					return;
				}
				if (_variableSubscription != null) return;

				SendInfoLog($"[SUB:OUTPUT] Subscribing to Variable '{_variable}'");

				_variableSubscription = VariableManager.Subscribe(_variable, (name, val) =>
				{
					try
					{
						bool on = val != 0;
						if (Inverse) on = !on;

						double duty = on ? ValueOn : ValueOff;
						RememberDuty(duty);

						if (digitalOutput.IsOpen && digitalOutput.Attached)
						{
							digitalOutput.BeginSetDutyCycle(duty, ar =>
							{
								try { digitalOutput.EndSetDutyCycle(ar); } catch { /* ignore */ }
							}, null);
						}
						else
						{
							SendInfoLog("[Var→Output] Skipped write (device not attached yet).");
						}

						SendInfoLog($"[Var→Output] {name} = {val} => {(on ? "ON" : "OFF")} (Duty={duty})");
					}
					catch (Exception ex)
					{
						SendErrorLog("Output (UserVariable) write failed");
						SendErrorLog(ex.ToString());
					}
				});

				// Do not set duty here — let TryInitFromVariable() handle it when attached.
			}
			catch (Exception ex)
			{
				SendErrorLog("EnsureVariableSubscription failed");
				SendErrorLog(ex.ToString());
			}
		}




		private IDisposable _variableSubscription;

		// The last steady duty cycle commanded (null until the first command, and while blinking). Written back when the
		// output attaches: a hub that lost power comes back with every output off, and ProSim only sends a value on change.
		private readonly object _dutyLock = new object();
		private double? _commandedDuty;

		private void RememberDuty(double? duty)
		{
			lock (_dutyLock) _commandedDuty = duty;
		}

		private void RestoreDuty()
		{
			if (blinkCancellation != null) return;   // the blink loop keeps toggling it
			double? duty;
			lock (_dutyLock) duty = _commandedDuty;
			if (duty.HasValue) digitalOutput.DutyCycle = duty.Value;
		}

		public PhidgetsOutput(int serial, int hubPort, int channel, string prosimDataRef, ProSimConnect connection, bool isGate = false, string prosimDataRefOff = null, string prosimDataRef2 = null, string gateOperator = "OR")
		{
            IsGate = isGate;
            Channel = channel;
            HubPort = hubPort;
            // Set ProSim dataref
            ProsimDataRef = prosimDataRef;
			ProsimDataRefOff = prosimDataRefOff;
			ProsimDataRef2 = prosimDataRef2;
			Operator = string.IsNullOrWhiteSpace(gateOperator) ? "OR" : gateOperator;
			Serial = serial;
      
            try
            {
                if (HubPort >= 0)
                {
                    digitalOutput.HubPort = HubPort;
                    digitalOutput.IsRemote = true;
                    // use -1 for channel when is a IsHubPortDevice
                    digitalOutput.IsHubPortDevice = Channel == -1;
                }
                digitalOutput.Channel = Channel;
                digitalOutput.DeviceSerialNumber = Serial;
                // Hundreds of outputs come back with a hub: their re-attach is not logged one by one
                RestoreOnAttach(digitalOutput, $"Output {ProsimDataRef} [{HubPort}] Ch:{Channel}", () => { ApplyFrequency(); RestoreDuty(); }, logReattach: false);

                _ = Open();

                // Set ProSim dataref
                DataRef dataRef = new DataRef(prosimDataRef, 5, connection);
                dataRef.onDataChange += DataRef_onDataChange;


          
				if (prosimDataRefOff != null)
                {
                    DataRef dataRef2 = new DataRef(prosimDataRefOff, 100, connection);
                    dataRef2.onDataChange += DataRef_onDataChange;
                }

				if (prosimDataRef2 != null)
				{
					DataRef dataRef3 = new DataRef(prosimDataRef2, 150, connection);
					dataRef3.onDataChange += DataRef_onDataChange;
				}

			}
            catch (Exception ex)
            {
                SendErrorLog(ex.ToString());
            }

        }
        public void SyncOpen()
        {
            _ = Open();
        }

        public async Task TurnOn(double dutyCycle)
        {
            int gen = Interlocked.Increment(ref _cmdGen);
            await TurnOnCore(dutyCycle, gen);
        }

        private async Task TurnOnCore(double dutyCycle, int gen)
        {
            try
            {
                if (Delay > 0)
                {
                    var taskDelay = Task.Delay(Delay);
                    await taskDelay;
                    if (gen != Volatile.Read(ref _cmdGen)) return;   // superseded while waiting
                }
                if (_exiting) return;

				RememberDuty(dutyCycle);
				digitalOutput.BeginSetDutyCycle(dutyCycle, delegate (IAsyncResult result)
				{
					try
					{
						digitalOutput.EndSetDutyCycle(result);
					}
					catch (Exception ex)
					{
						SendErrorLog($">>> EndSetDutyCycle failed, Port [{HubPort}] | Ch [{Channel}] | DutyCycle [{dutyCycle}] | Ref: {ProsimDataRef}");
						SendErrorLog(ex.ToString());
					}
				}, null);

				SendInfoLog($"<-- [{HubPort}] Ch {Channel}: [ON ({dutyCycle})] | Ref: {ProsimDataRef}");

				// Turn off after specified time(ms)
				if (MaxTimeOn > 0)
                {
                    SendInfoLog("Start OFF Delay " + MaxTimeOn + " for " + ProsimDataRef + " - Channel " + Channel);
                    var taskDelay2 = Task.Delay(MaxTimeOn);
                    await taskDelay2;
                    if (gen != Volatile.Read(ref _cmdGen)) return;   // a newer on/off command owns the output now
                    await TurnOff(ValueOff);
                }
            }
            catch (Exception ex)
            {
                SendErrorLog($">>> Turn On Output Failed, Port [{HubPort}] | Ch [{Channel}]: [OFF ({dutyCycle})] | Ref: {ProsimDataRef}");
                SendErrorLog(ex.Message.ToString());
            }

        }

        public async Task TurnOff(double dutyCycle)
        {
            Interlocked.Increment(ref _cmdGen);
            await TurnOffCore(dutyCycle);
        }

        private async Task TurnOffCore(double dutyCycle)
        {
            if (_exiting) return;
            try
            {
				RememberDuty(dutyCycle);
				digitalOutput.BeginSetDutyCycle(dutyCycle, delegate (IAsyncResult result)
				{
					try
					{
						digitalOutput.EndSetDutyCycle(result);
					}
					catch (Exception ex)
					{
						// Same reasoning as in TurnOn: this callback runs outside this
						// method's own try/catch, on Phidget22's callback thread.
						SendErrorLog($">>> EndSetDutyCycle failed, Port [{HubPort}] | Ch [{Channel}] | DutyCycle [{dutyCycle}] | Ref: {ProsimDataRef}");
						SendErrorLog(ex.ToString());
					}
				}, null);
				SendInfoLog($"<-- [{HubPort}] Ch {Channel}: [OFF ({dutyCycle})] | Ref: {ProsimDataRef}");

			}
            catch (Exception ex)
            {
                SendErrorLog($">>> Turn Off Output Failed, Port [{HubPort}] | Ch [{Channel}]: [OFF ({dutyCycle})] | Ref: {ProsimDataRef}");
                SendErrorLog(ex.Message.ToString());
            }
        }

        /// <summary>Releases the channel for a manual test (keeps subscriptions alive).</summary>
        public void Disconnect()
        {
            try { digitalOutput.Close(); } catch (Exception ex) { SendErrorLog("Output disconnect: " + ex.Message); }
        }

        /// <summary>Re-opens the channel after <see cref="Disconnect"/>.</summary>
        public void Reconnect()
        {
            _ = Open();
        }

        public void Close()
        {
            try
            {
            _variableSubscription?.Dispose();
            digitalOutput.Close();
            }
            catch (Exception)
            {
            SendInfoLog($"-> Detached/Closed {ProsimDataRef} to  [{HubPort}] Ch:{Channel}");
            }   
         }
         
			

        private volatile bool _exiting;
        private readonly Stopwatch _sinceOpen = new Stopwatch();

        public override void CloseForExit()
        {
            _exiting = true;   // what ProSim or a timer still sends is ignored
            _variableSubscription?.Dispose();
            blinkCancellation?.Cancel();
            CloseSettled(digitalOutput, _sinceOpen);
        }

        public async Task Open()
        {
            _sinceOpen.Restart();
            Debug.WriteLine("<-- OPENING " + ProsimDataRef + " to channel:" + Channel);
            try
            {
                TrackAttach(digitalOutput);
                await Task.Run(() => digitalOutput.Open());
             //   Debug.WriteLine("<-- OPENED " + ProsimDataRef + " to channel:" + Channel);
            }
            catch (Exception ex)
            {
                SendErrorLog("ERROR: Open failed for " + ProsimDataRef + " Serial:" + digitalOutput.DeviceSerialNumber);
                SendErrorLog(ex.ToString());
            }
        }

        private void DataRef_onDataChange(DataRef dataRef)
        {
            _ = HandleDataChangeAsync(dataRef.name, dataRef.value);
        }

  
        public async Task HandleDataChangeAsync(string name, object refValue)
        {

            try
            {
				if (IsGate)
				{
					var value = Convert.ToBoolean(refValue);

					bool isRef1 = name == ProsimDataRef;
					bool isRef2 = ProsimDataRef2 != null && name == ProsimDataRef2;
					bool isOffRef = ProsimDataRefOff != null && name == ProsimDataRefOff;

					// An explicit "off" dataref always takes priority when it fires true,
					// regardless of what the ON-trigger refs are currently doing.
					if (isOffRef && value == true)
					{
						SendInfoLog("Turn Off from ProsimDataRefOff" + refValue + " " + name);
						if (Inverse)
						{
							await TurnOn(ValueOn);
						}
						else
						{
							await TurnOff(ValueOff);
						}
						return;
					}

					if (isRef1 || isRef2)
					{
						// Track each ON-trigger ref's last known state so that with two
						// refs configured, we can combine them with AND/OR instead of
						// only reacting to whichever one changed last.
						if (isRef1) _stateRef1 = value;
						if (isRef2) _stateRef2 = value;

						bool useAnd = ProsimDataRef2 != null &&
							string.Equals(Operator, "AND", StringComparison.OrdinalIgnoreCase);

						bool anyOn = useAnd ? (_stateRef1 && _stateRef2) : (_stateRef1 || _stateRef2);

						if (anyOn)
						{
							if (Inverse)
							{
								await TurnOff(ValueOff);
							}
							else
							{
								await TurnOn(ValueOn);
							}
						}
						else if (ProsimDataRefOff == null)
						{
							if (Inverse)
							{
								await TurnOn(ValueOn);
							}
							else
							{
								await TurnOff(ValueOff);
							}
						}
					}
				}
				else
                {
                    var value = Convert.ToInt32(refValue);
                    if (value == 4) //blink fast
                    {
                        StartBlinking(fast: true);
                    }
                    else if (value == 3) //blink slow
                    {
                        StartBlinking(fast: false);
                    }
                    else if (value >= 0 && value <= 2)
                    {
                        // Any steady state (off / dim / on) ends a running blink first, so the blinker cannot
                        // keep toggling the duty cycle after the new level has been applied.
                        await StopBlinking();

                        if (Inverse)
                        {
                            if (value == 1) await TurnOn(ValueDim);        // dim
                            else if (value == 2) await TurnOff(ValueOff);  // on  -> output off
                            else await TurnOn(ValueOn);                    // off -> output on
                        }
                        else
                        {
                            if (value == 1) await TurnOn(ValueDim);        // dim
                            else if (value == 2) await TurnOn(ValueOn);    // on
                            else await TurnOff(ValueOff);                  // off
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                SendErrorLog("DataRef_onDataChange failed for " + ProsimDataRef + " ch:" + Channel);
                SendErrorLog("value " + refValue);
                SendErrorLog(ex.ToString());
            }
        }

        // Which blinker is running (true = fast). Switching between 3 (slow) and 4 (fast) restarts the loop at the new rate.
        private bool _blinkFast;

        private void StartBlinking(bool fast)
        {
            if (blinkCancellation != null)
            {
                if (_blinkFast == fast) return;      // already blinking at this rate
                blinkCancellation.Cancel();          // different rate: replace the running loop
            }

            _blinkFast = fast;
            RememberDuty(null);   // blinking: nothing steady to restore (the loop resumes by itself after a dropout)
            blinkCancellation = new CancellationTokenSource();
            _ = BlinkAsync(blinkCancellation.Token, fast);
        }

        private async Task BlinkAsync(CancellationToken token, bool fast)
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    // While the hub is gone, keep the loop alive (skip the write) so blinking resumes when it comes back.
                    // It used to end on the first failed write, and a repeated blink command never restarted it.
                    try
                    {
                        if (digitalOutput.Attached)
                            digitalOutput.DutyCycle = digitalOutput.DutyCycle == 1 ? 0 : 1;
                    }
                    catch (PhidgetException) { }
                    await Task.Delay(fast ? BlinkFastIntervalMs : BlinkSlowIntervalMs, token);
                }
            }
            catch (OperationCanceledException)
            {
                // Stopped. The caller applies the next steady level itself (writing a duty here would race with it).
            }
            catch (Exception ex)
            {
                SendErrorLog("Blink stopped for " + ProsimDataRef + " ch:" + Channel + ": " + ex.Message);
            }
        }

        private Task StopBlinking()
        {
            blinkCancellation?.Cancel();
            blinkCancellation = null;
            return Task.CompletedTask;
        }
    }
}
