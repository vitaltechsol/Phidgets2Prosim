using Phidget22;
using ProSimSDK;
using System.Diagnostics;
using System.Collections.Generic;
using System.Runtime.Remoting.Channels;
using System;
using System.Collections;
using static System.Net.Mime.MediaTypeNames;
using System.Threading;
using System.Threading.Tasks;
using System.Reflection;

namespace Phidgets2Prosim
{

    internal class PhidgetsMultiInput : PhidgetDevice
    {
        string prosimDataRef;
        ProSimConnect connection;
        PhidgetsMultiInputItem[] multiInputs;
        string allValues = "";
        Dictionary<string, int> inputsRefs;
        Dictionary<string, string> apiCalls;   // combination -> URL called with an HTTP GET (optional)
        int[] channels;

        public PhidgetsMultiInput(
            int serial,
            int hubPort,
            int[] channels,
            ProSimConnect connection,
            string prosimDataRef,
            Dictionary<string, int> inputsRefs,
            Dictionary<string, string> apiCalls = null)

        {

            this.prosimDataRef = prosimDataRef;
            this.connection = connection;
            this.inputsRefs = inputsRefs ?? new Dictionary<string, int>();   // Mappings is optional in the config
            this.apiCalls = apiCalls ?? new Dictionary<string, string>();
            _apiHold = new ApiCallHold(SendInfoLog);
            this.channels = channels;
            Serial = serial;
            HubPort = hubPort;
            ProsimDataRef = prosimDataRef;
            allValues = new string('0', channels.Length);
            multiInputs = new PhidgetsMultiInputItem[channels.Length];       // was a fixed 10

            var index = 0;

            foreach (var channel in channels)
            {
                multiInputs[index] = new PhidgetsMultiInputItem(serial, hubPort, channel, index) { ProsimDataRef = prosimDataRef };
                multiInputs[index].InputChanged += HandleInputChanged;
                multiInputs[index].ErrorLog += SendErrorLog;
                multiInputs[index].InfoLog += SendInfoLog;
                multiInputs[index].Open();
                index++;
            }
        }

        public override IEnumerable<Phidget> GetChannels()
        {
            foreach (var item in multiInputs)
                if (item != null)
                    foreach (var ch in item.GetChannels()) yield return ch;
        }

        public override bool ReopenMissing(Func<int, int, bool> isBack)
        {
            bool any = false;
            foreach (var item in multiInputs)
                if (item != null && item.ReopenMissing(isBack)) any = true;
            return any;
        }

        public void Close()
        {
            _apiHold.Cancel("mapping closed");   // a call still waiting for its hold time is dropped
            ReleaseRefs();
            var index = 0;
            foreach (var channel in channels)
            {
                multiInputs[index].Close();
                index++;
            }
        }

        private void HandleInputChanged(object sender, InputChangedEventArgs e)
        {
            // Event handler to receive input change
            int index = e.Index;
            bool state = e.State;

            // Update value based on index
            string before = allValues;
            allValues = UpdateStringAtIndex(allValues, index, state);
            //Update ref (combinations that are not in the table send nothing)
            if (inputsRefs.TryGetValue(allValues, out int dataRefVal))
                UpdateRef(dataRefVal);

            // A combination can also call a URL, but only on a real change and only once the combination has held for
            // ApiCaller.HoldMs: passing through a position calls nothing.
            // A re-sync (a channel reporting its state after it (re)attached) never calls; it only drops the waiting call
            // when it actually changed the combination.
            string combo = allValues;
            if (e.Resync)
            {
                if (combo != before) _apiHold.Cancel();
                return;
            }
            string what = $"Multi {prosimDataRef} | channels {combo}";
            if (apiCalls.TryGetValue(combo, out string url) && !string.IsNullOrWhiteSpace(url))
                _apiHold.Schedule(what, () => ApiCaller.Call(url, what, SendInfoLog, SendErrorLog));
            else
                _apiHold.Cancel();
        }

        private readonly ApiCallHold _apiHold;

        static string UpdateStringAtIndex(string inputString, int index, bool value)
        {
            // Check if the index is within the valid range
            if (index < 0 || index >= inputString.Length)
            {
                Debug.WriteLine("ERROR: UpdateStringAtIndex. Invalid index");
                return inputString;
            }

            // Update the string at the specified index based on the boolean value
            char newValue = value ? '1' : '0';
            char[] charArray = inputString.ToCharArray();
            charArray[index] = newValue;

            // Convert the character array back to a string
            return new string(charArray);
        }

        private void UpdateRef(int inputValue)
        {

            try
            {
                WriteRef(prosimDataRef, 100, connection).value = inputValue;
                SendInfoLog($"--> Multi - {prosimDataRef} | channels {allValues} | val: {inputValue}");   // one line per change

            }
            catch (System.Exception)
            {
                //SendErrorLog("Error: Multi Input " + prosimDataRef + " - Value:" + inputValue);
                //SendErrorLog(ex.ToString());
            }
        }

    }


    internal class PhidgetsMultiInputItem : PhidgetDevice
    {
        DigitalInput digitalInput = new DigitalInput();
        int Index { get; set; } = -1;
        public override IEnumerable<Phidget> GetChannels() { yield return digitalInput; }

        public override bool ReopenMissing(Func<int, int, bool> isBack)
        {
            if (!isBack(serial, hubPort) || !NeedsReopen(digitalInput)) return false;
            Open();
            return true;
        }

        private readonly ChannelOpener _opener;
        private int hubPort;
        private int serial;

        public event EventHandler<InputChangedEventArgs> InputChanged;

        public bool State { get; set; } = false;
        public PhidgetsMultiInputItem(int serial, int hubPort, int channel, int index)
        {
            Channel = channel;
            Index = index;
            this.hubPort = hubPort;
            this.serial = serial;
            HubPort = hubPort;       // so log lines show the real port
            Serial = serial;
            _opener = new ChannelOpener(digitalInput);
            // A switch moved while the hub was off has no edge to report: read it again when the channel (re)attaches
            RestoreOnAttach(digitalInput, $"Multi input {serial} [{hubPort}] Ch:{channel}", () => { _ = ResyncAsync(); }, logReattach: false);
        }

        // Right after attaching the state may not be known yet (PhidgetException 0x33): retry briefly, off the event thread
        private async Task ResyncAsync()
        {
            for (int attempt = 1; attempt <= 5; attempt++)
            {
                if (_opener.Closed) return;   // being closed: its mapping no longer applies
                try
                {
                    bool state = digitalInput.State;
                    if (state != State)
                    {
                        State = state;
                        SendInfoLog($"--> Multi [{HubPort}] Ch {Channel}: {state} (re-synced on attach) | Ref: {ProsimDataRef}");
                        InputChanged?.Invoke(this, new InputChangedEventArgs(Index, Channel, state, resync: true));
                    }
                    return;
                }
                catch (PhidgetException) { await Task.Delay(100); }
                catch (Exception ex) { SendErrorLog($"Multi input re-sync failed - {ProsimDataRef} Ch:{Channel}: {ex.Message}"); return; }
            }
        }

        public async void Open()
        {
            try
            {
                await _opener.Open(() =>
                {
                    if (hubPort >= 0)
                    {
                        digitalInput.HubPort = hubPort;
                        digitalInput.IsRemote = true;
                    }
                    digitalInput.Channel = Channel;
                    digitalInput.StateChange -= StateChange;   // Open runs again when the hub comes back; never subscribe twice
                    digitalInput.StateChange += StateChange;
                    digitalInput.Detach -= DigitalInput_Detach;
                    digitalInput.Detach += DigitalInput_Detach;
                    digitalInput.DeviceSerialNumber = serial;
                }, OpenTimeoutMs, stayOpen: true);
            }
            catch (TimeoutException)
            {
                LogNotDetected($"Multi input {ProsimDataRef}");
            }
            catch (Exception ex)
            {
                SendErrorLog($"Multi input Open failed - {ProsimDataRef} to {serial} [{hubPort}] Ch:{Channel}");
                SendErrorLog(ex.ToString());
            }
        }


        public void Close()
        {
            try
            {
                _opener.Close();   // on purpose: not re-opened when the hub comes back
                SendInfoLog($"--> Multi - {ProsimDataRef} | ch: {Channel} CLOSED" );

            }
            catch (Exception ex)
            {
                SendErrorLog("Multi input Open failed to Close" + ProsimDataRef + " ch:" + Channel);
                SendErrorLog(ex.ToString());
            }
        }

        private void StateChange(object sender, Phidget22.Events.DigitalInputStateChangeEventArgs e)
        {
            if (_opener.Closed) return;
            SendInfoLog($"--> Multi [{HubPort}] Ch {Channel}: {e.State} | Ref: {ProsimDataRef}");
            State = e.State;
            // Phidget22 reports the current state each time the channel (re)attaches (at every start, after a hub comes
            // back): that first report is a re-sync, not a switch movement
            bool resync = !_baselineKnown;
            _baselineKnown = true;
            InputChanged.Invoke(this, new InputChangedEventArgs(Index, Channel, State, resync));
        }

        private volatile bool _baselineKnown;   // false until the first state report after open / reattach
        private void DigitalInput_Detach(object sender, Phidget22.Events.DetachEventArgs e) => _baselineKnown = false;

    }

    public class InputChangedEventArgs : EventArgs
    {
        public int Index { get; }
        public int Channel { get; }
        public bool State { get; }
        /// <summary>The state was read again after the channel (re)attached, not switched: no API call for it.</summary>
        public bool Resync { get; }

        public InputChangedEventArgs(int index, int channel, bool state, bool resync = false)
        {
            Index = index;
            Channel = channel;
            State = state;
            Resync = resync;
        }
    }
}
