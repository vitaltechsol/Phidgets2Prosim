using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Phidget22;
using ProSimSDK;

namespace Phidgets2Prosim
{
    // Live Test for the "Inputs" category of the I/O Mappings page: reads the selected channel and shows
    // the value the mapping would send. Works like the Multi-Input test (nothing is sent or saved).
    public partial class Form1
    {
        private ModernButton btnInputTest;
        private Label lblInputTestStatus;
        private LiveTest _inputTest;
        private DataRef _inputTestDataRef;
        private string _inputTestRefName;
        private volatile bool _inputTestState;

        // Adds the test button + status label at the bottom of the Inputs panel (grid is the Inputs panel's outer FormGrid, so the Test stays visible while "Advanced" is folded)
        private void InitializeInputTestControls(FormGrid grid)
        {
            btnInputTest = new ModernButton();
            lblInputTestStatus = new Label { Font = Theme.Small, ForeColor = Theme.Text, Height = 70, Visible = false, UseMnemonic = false };
            grid.Section("Test (not saved)");
            grid.AddTestRow(btnInputTest, lblInputTestStatus, "Reads the selected channel live and shows the value it would send. Stops when you switch mapping or page.");
            _inputTest = new LiveTest(btnInputTest, lblInputTestStatus);
        }

        // Wiring (called once from the constructor, after InitializeComponent)
        private void InitInputTest()
        {
            _inputTest.Refresh += UpdateInputTestDisplay;
            _inputTest.StopWhenHidden(this, pnlAdvancedProperties_Inputs, pnlPageDevices);
            btnInputTest.Click += async (s, e) => { if (_inputTest.Running) StopInputTest(); else await StartInputTest(); };
            lstDevices.SelectedIndexChanged += (s, e) => StopInputTest();
            btnAddDevice.Click += (s, e) => StopInputTest();
            cboDeviceHub.SelectedIndexChanged += (s, e) => StopInputTest();
            nudDeviceHubPort.SelectedIndexChanged += (s, e) => StopInputTest();
            cboDeviceChannel.SelectedIndexChanged += (s, e) => StopInputTest();
            cboDeviceChannel.TextChanged += (s, e) => StopInputTest();
        }

        private async Task StartInputTest()
        {
            var hub = SelectedHub();
            if (hub == null)
            {
                MessageBox.Show("Select a Phidget first.", "Test", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!int.TryParse(cboDeviceChannel.Text, out int channel))
            {
                MessageBox.Show("Select a channel first.", "Test", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            int serial = hub.Serial;
            int hubPort = (int)nudDeviceHubPort.Value;
            lblInputTestStatus.Visible = true;
            await _inputTest.StartAsync(async undo =>
            {
                await PauseInputDevicesForTestAsync(undo);

                var di = new DigitalInput { DeviceSerialNumber = serial, Channel = channel };
                if (hubPort >= 0) { di.HubPort = hubPort; di.IsRemote = true; } // same as the running mapping; -1 = USB
                di.StateChange += (s, e) =>
                {
                    _inputTestState = e.State;
                    if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(UpdateInputTestDisplay));
                };
                undo(di.Close);
                await Task.Run(() => { di.Open(3000); _inputTestState = di.State; });

                _inputTestRefName = null; _inputTestDataRef = null;
                string refText = txtDeviceProsimRef.Text.Trim();
                if (refText.Length > 0 && _prosim.IsConnected)
                {
                    _inputTestRefName = refText.StartsWith("system.", StringComparison.OrdinalIgnoreCase) ? refText : ProsimRefCatalog.Switches + refText;
                    try { _inputTestDataRef = new DataRef(_inputTestRefName, 100, _prosim.Connection); } catch { _inputTestDataRef = null; }
                }
            }, "Could not open channel " + channel + " (check hub and port)");
        }

        private void StopInputTest()
        {
            _inputTest.Stop();
            lblInputTestStatus.Visible = false;
        }

        private void UpdateInputTestDisplay()
        {
            if (!_inputTest.Running) return;

            bool on = _inputTestState;
            decimal sent = on ? txtInputValue.Value : txtOffInputValue.Value;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("Input:  " + (on ? "ON (active)" : "off (inactive)"));
            sb.AppendLine("Sends:  " + sent.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            if (_inputTestDataRef != null)
            {
                string live;
                try { live = Convert.ToString(_inputTestDataRef.value, System.Globalization.CultureInfo.InvariantCulture); }
                catch { live = "unavailable"; }
                sb.Append("ProSim live value (" + _inputTestRefName + "):  " + live);
            }
            else sb.Append(_prosim.IsConnected ? "ProSim live value:  pick a ProSim ref to see it" : "ProSim live value:  not connected");
            _inputTest.SetStatus(sb.ToString(), Theme.Text);
        }
    }
}
