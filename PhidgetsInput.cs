using Phidget22;
using System.Diagnostics;
using System.Runtime.Remoting.Channels;
using System.Threading.Tasks;

namespace Phidgets2Prosim
{
	internal class PhidgetsInput : PhidgetDevice
	{
		DigitalInput digitalInput = new DigitalInput();
		public override System.Collections.Generic.IEnumerable<Phidget> GetChannels() { yield return digitalInput; }

		public override bool ReopenMissing(System.Func<int, int, bool> isBack)
		{
			if (!isBack(Serial, HubPort) || !NeedsReopen(digitalInput)) return false;
			Open();
			return true;
		}

		public int InputValue { get; set; }
		public string ProsimDataRef2 { get; set; } = null;
		public string ProsimDataRef3 { get; set; } = null;

		public int OffInputValue { get; set; } = 0;
		public string UserVariable { get; set; } = null;

		// (Optional) URLs called with an HTTP GET when the input sends their value (see InputApiCalls)
		public System.Collections.Generic.List<ApiCallInst> ApiCalls { get => _api.Calls; set => _api.Calls = value; }
		private readonly InputApiCalls _api;

		public PhidgetsInput(int serial, int hubPort, int channel, ISimConnection connection, string prosimDataRef, int inputValue = 1, int offInputValue = 0)
		{

			ProsimDataRef = prosimDataRef;
			Connection = connection;
			Channel = channel;
			HubPort = hubPort;
			Serial = serial;

			OffInputValue = offInputValue;
			InputValue = inputValue;
			_api = new InputApiCalls($"Input [{hubPort}] Ch {channel}", SendInfoLog, SendErrorLog);

			Open();
		}
		private void DigitalInput_Detach(object sender, Phidget22.Events.DetachEventArgs e)
		{
			_api.OnDetach();
			// No local write here - we don't know what the physical state did while
			// disconnected, and guessing would be worse than staying at the last
			// known value. This exists mainly so a dropout is visible in the log
			// instead of silently freezing our cached state with no trace.
			SendErrorLog($"[Input] DETACHED {ProsimDataRef} [{HubPort}] Ch:{Channel} - hub/network connection lost.");
		}

		private async void DigitalInput_Attach(object sender, Phidget22.Events.AttachEventArgs e)
		{
			// Fires on the initial open too, not just reconnects - harmless either way.
			// On a reconnect specifically, this is the only way we find out the
			// physical state may have changed while we had no event stream at all -
			// StateChange only fires on an edge, and there's no edge to see if we
			// were disconnected when it happened.
			//
			// Right after Attach fires, Phidget22 may not have received the actual
			// value from the device yet (throws PhidgetException 0x33 - "Unknown or
			// Invalid Value" - if read too early). Retry briefly rather than giving
			// up on the first attempt.
			const int maxAttempts = 5;
			const int retryDelayMs = 100;

			for (int attempt = 1; attempt <= maxAttempts; attempt++)
			{
				try
				{
					bool currentState = digitalInput.State;
					SendInfoLog($"[Input] (RE)ATTACHED {ProsimDataRef} [{HubPort}] Ch:{Channel} - current physical state: {currentState}. Re-syncing.");
					WriteState(currentState, sync: true);
					return;
				}
				catch (Phidget22.PhidgetException)
				{
					// Value not available yet: wait and retry. After the last attempt fall out of the loop to the
					// "gave up" message below (the last attempt used to hit the generic catch instead).
					if (attempt < maxAttempts) await Task.Delay(retryDelayMs);
				}
				catch (System.Exception ex)
				{
					SendErrorLog($"[Input] Failed to re-sync state on attach for {ProsimDataRef}");
					SendErrorLog(ex.ToString());
					return;
				}
			}

			SendErrorLog($"[Input] Gave up reading state after attach for {ProsimDataRef} - value never became available after {maxAttempts} attempts.");
		}

		private void StateChange(object sender, Phidget22.Events.DigitalInputStateChangeEventArgs e)
		{
			SendInfoLog($"--> [{HubPort}] Ch {Channel}: {e.State} | Ref: {ProsimDataRef} - inputValue: {InputValue} - offInputValue {OffInputValue}");
			WriteState(e.State, sync: !_api.BaselineKnown);
			_api.OnState(e.State ? InputValue : OffInputValue);   // not on the first report after (re)attach; after the hold time
		}

		private void WriteState(bool on) => WriteState(on, false);

		// sync: the input was just attached and reports where the switch is; nobody moved it
		private void WriteState(bool on, bool sync)
		{
			// If ref is "test" or blank, SKIP ProSim write but still update the Variable (if any)
			if (string.IsNullOrWhiteSpace(ProsimDataRef) || ProsimDataRef == "test")
			{
				if (!string.IsNullOrEmpty(UserVariable))
				{
					var newVal = on ? InputValue : OffInputValue;
					VariableManager.Set(UserVariable, newVal);
					SendInfoLog($"[Input→Var] {UserVariable} = {newVal}");
				}
				return;
			}

			try
			{
				WriteRef(ProsimDataRef, 1000).Write(on ? InputValue : OffInputValue, sync);

				// Mirror to Variable too (when configured)
				if (!string.IsNullOrEmpty(UserVariable))
				{
					var newVal = on ? InputValue : OffInputValue;
					VariableManager.Set(UserVariable, newVal);
					SendInfoLog($"[Input→Var] {UserVariable} = {newVal}");
				}
			}
			catch (System.Exception ex)
			{
				SendErrorLog("Error: Input " + ProsimDataRef + " - Value:" + InputValue);
				SendErrorLog(ex.ToString());
			}
		}

		public void Close()
		{
			ForgetGaveUp();   // closed on purpose: not re-opened when the hub comes back
			_api.OnClose();     // a call still waiting for its hold time is dropped
			ReleaseRefs();    // (made again on the next write if it is re-opened, e.g. after an editor test)
			try
			{
				if (digitalInput != null && digitalInput.IsOpen)
				{

					digitalInput.Close();
				}
				SendInfoLog($"-> Detached/Closed {ProsimDataRef} to  [{HubPort}] Ch:{Channel}");
			}
			catch (System.Exception ex)
			{
				SendInfoLog($"ERROR Detaching / Closing {ProsimDataRef} to  [{HubPort}] Ch:{Channel}");
				SendErrorLog(ex.Message);
			}
		}

		public async void Open()
		{

			try
			{
				if (digitalInput.IsOpen == false)
				{

					if (HubPort >= 0)
					{
						digitalInput.HubPort = HubPort;
						digitalInput.IsRemote = true;
						// use -1 for channel when is a IsHubPortDevice
						digitalInput.IsHubPortDevice = Channel == -1;
					}

					digitalInput.Channel = Channel;
					// -= first: Open runs again when the hub comes back (ReopenMissing); never subscribe twice
					digitalInput.StateChange -= StateChange;
					digitalInput.Attach -= DigitalInput_Attach;
					digitalInput.Detach -= DigitalInput_Detach;
					digitalInput.StateChange += StateChange;
					digitalInput.Attach += DigitalInput_Attach;
					digitalInput.Detach += DigitalInput_Detach;
					digitalInput.DeviceSerialNumber = Serial;
					await OpenWithRetry(digitalInput, 5000);
					SendInfoLog($"-> Attached {ProsimDataRef} to  [{HubPort}] Ch:{Channel}");
				}
				else
				{
					SendErrorLog("Error: --> Channel (ALREADY OPEN)" + Channel + " Input " + ProsimDataRef + " - Value:" + InputValue);
				}
			}
			catch (System.Exception ex)
			{
				SendErrorLog($"Error: --> Could not open input {ProsimDataRef} - Hub serial {Serial} Port {HubPort} Channel {Channel} - Value:{InputValue}");
				SendErrorLog(ex.ToString());
			}
		}

	}
}