using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    public partial class Form1
    {
        private LiveTest _outputTest;

        // Builds the test button + status label at the bottom of the Outputs panel
        private void InitializeOutputTestControls(FormGrid grid)
        {
            var btnOutputTest = new ModernButton();
            var lblOutputTestStatus = new Label { Text = "Stopped", ForeColor = Theme.Muted, Font = Theme.Small, UseMnemonic = false };
            grid.Section("Test (not saved)");
            grid.AddTestRow(btnOutputTest, lblOutputTestStatus, "Switches the output on with its On brightness (under Advanced). Stops when you leave this mapping or page.");

            _outputTest = new LiveTest(btnOutputTest, lblOutputTestStatus);
            _outputTest.StopWhenHidden(this, pnlAdvancedProperties_Outputs, pnlPageDevices);
            btnOutputTest.Click += async (s, e) => { if (_outputTest.Running) _outputTest.Stop(); else await StartOutputTest(); };
        }

        private async Task StartOutputTest()
        {
            var hub = SelectedHub();
            if (hub == null)
            {
                MessageBox.Show("Select a Phidgets hub first.", "Test", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            int port = (int)nudDeviceHubPort.Value;
            int channel = int.TryParse(cboDeviceChannel.Text, out int ch) ? ch : 0;
            // gates and audio have no brightness setting: the test just switches them fully on
            bool hasBrightness = _activeDeviceCategory == "Outputs";
            double duty = hasBrightness ? Math.Max(0, Math.Min(1, (double)txtValueOn.Value)) : 1.0;

            await _outputTest.StartAsync(async undo =>
            {
                // The running output / gate on this channel (or the link that drives it) lends it to the test
                var live = _devices.Outputs.Concat<PhidgetDevice>(_devices.Gates).Concat(_devices.AudioOutputs).Concat(_devices.Links);
                var lent = await Task.Run(() => _devices.Lend(live, LinkNames.KeyOf(hub.Serial, port, channel)));
                undo(() => GiveBack(lent));

                var output = new Phidget22.DigitalOutput { DeviceSerialNumber = hub.Serial, Channel = channel };
                if (port >= 0) { output.HubPort = port; output.IsRemote = true; }
                undo(output.Close);
                undo(() => output.DutyCycle = 0);
                await Task.Run(() =>
                {
                    output.Open(5000);
                    if (!_outputTest.Cancelled) output.DutyCycle = duty;
                });
            }, "Could not open output");
            if (_outputTest.Running) _outputTest.SetStatus($"ON (duty {duty:0.##})", Theme.Success);
        }

        // Hands the devices a test borrowed (PhidgetsDeviceService.Lend) back once it is done. Not when the app is closing.
        private void GiveBack(System.Collections.Generic.List<PhidgetDevice> lent)
        {
            if (lent != null && lent.Count > 0) QueueDeviceWork("re-opening devices after a test", () => _devices.Resume(lent));
        }
    }
}
