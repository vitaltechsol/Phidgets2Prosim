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
        private DigitalInput _inputTestDi;
        private DataRef _inputTestDataRef;
        private string _inputTestRefName;
        private Timer _inputTestTimer;
        private bool _inputTestRunning;
        private bool _inputTestStarting;
        private bool _inputTestState;
        private string _inputTestError;
        private int _inputTestSession;
        private bool _inputTestRestoreRequested = true;

        // Adds the test button + status label at the bottom of the Inputs panel (grid is the Inputs panel's outer FormGrid, so the Test stays visible while "Advanced" is folded)
        private void InitializeInputTestControls(FormGrid grid)
        {
            btnInputTest = new ModernButton();
            TestButtonStyle.Apply(btnInputTest);
            lblInputTestStatus = new Label { Font = Theme.Small, ForeColor = Theme.Text, Height = 70, Visible = false, UseMnemonic = false };
            grid.Section("Test (not saved)");
            grid.AddTestRow(btnInputTest, lblInputTestStatus, "Reads the selected channel live and shows the value it would send. Stops when you switch mapping or page.");

        }

        // Wiring (called once from the constructor, after InitializeComponent)
        private void InitInputTest()
        {
            btnInputTest.Click += async (s, e) => { if (_inputTestRunning || _inputTestStarting) StopInputTest(); else await StartInputTest(); };
            pnlAdvancedProperties_Inputs.VisibleChanged += (s, e) => { if (!pnlAdvancedProperties_Inputs.Visible) StopInputTest(); };
            lstDevices.SelectedIndexChanged += (s, e) => StopInputTest();
            btnAddDevice.Click += (s, e) => StopInputTest();
            cboDeviceHub.SelectedIndexChanged += (s, e) => StopInputTest();
            nudDeviceHubPort.SelectedIndexChanged += (s, e) => StopInputTest();
            cboDeviceChannel.SelectedIndexChanged += (s, e) => StopInputTest();
            cboDeviceChannel.TextChanged += (s, e) => StopInputTest();
            FormClosing += (s, e) => StopInputTest(restoreInputs: false); // app is exiting: nothing to restore
            _inputTestTimer = new Timer { Interval = 300 };
            _inputTestTimer.Tick += (s, e) => UpdateInputTestDisplay();
        }

        private async Task StartInputTest()
        {
            var hub = SelectedHub();
            if (hub == null)
            {
                MessageBox.Show("Select a hub first.", "Test", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!int.TryParse(cboDeviceChannel.Text, out int channel))
            {
                MessageBox.Show("Select a channel first.", "Test", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            int session = ++_inputTestSession;
            _inputTestStarting = true;
            _inputTestRestoreRequested = true;
            int serial = hub.Serial;
            int hubPort = (int)nudDeviceHubPort.Value;
            btnInputTest.Text = "Connecting...";

            // A channel can only be opened once: release the running input devices while testing (restored on stop)
            await PauseInputDevicesForTestAsync(nameof(StartInputTest));
            if (session != _inputTestSession) { _inputTestStarting = false; CleanupInputTest(_inputTestRestoreRequested); return; }

            _inputTestError = null;
            DigitalInput di = null;
            try
            {
                di = new DigitalInput { DeviceSerialNumber = serial, Channel = channel };
                if (hubPort >= 0) { di.HubPort = hubPort; di.IsRemote = true; } // same as the running mapping; -1 = USB
                di.StateChange += (s, e) =>
                {
                    if (session != _inputTestSession) return;
                    _inputTestState = e.State;
                    if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(UpdateInputTestDisplay));
                };
                var opening = di;
                await Task.Run(() => opening.Open(3000));
                if (session != _inputTestSession) { try { di.Close(); } catch { } di = null; }
                else { _inputTestState = di.State; _inputTestDi = di; }
            }
            catch (Exception ex)
            {
                try { di?.Close(); } catch { }
                di = null;
                _inputTestError = "Could not open channel " + channel + " (check hub and port; " + ex.Message + ").";
            }

            _inputTestRefName = null; _inputTestDataRef = null;
            string refText = txtDeviceProsimRef.Text.Trim();
            if (refText.Length > 0 && _prosim.IsConnected)
            {
                _inputTestRefName = refText.StartsWith("system.", StringComparison.OrdinalIgnoreCase) ? refText : ProsimRefCatalog.Switches + refText;
                try { _inputTestDataRef = new DataRef(_inputTestRefName, 100, _prosim.Connection); } catch { _inputTestDataRef = null; }
            }

            _inputTestStarting = false;
            if (session != _inputTestSession) { CleanupInputTest(_inputTestRestoreRequested); return; }
            _inputTestRunning = true;
            TestButtonStyle.SetRunning(btnInputTest, true);
            lblInputTestStatus.Visible = true;
            _inputTestTimer.Start();
            UpdateInputTestDisplay();
        }

        private void StopInputTest(bool restoreInputs = true)
        {
            _inputTestSession++; // cancels a test that is still connecting
            _inputTestRestoreRequested = restoreInputs;
            if (_inputTestStarting) return; // StartInputTest sees the new session and cleans up itself
            CleanupInputTest(restoreInputs);
        }

        private void CleanupInputTest(bool restoreInputs)
        {
            _inputTestRunning = false;
            _inputTestTimer?.Stop();
            if (_inputTestDi != null) { try { _inputTestDi.Close(); } catch { } _inputTestDi = null; }
            _inputTestDataRef = null;
            if (btnInputTest != null && !btnInputTest.IsDisposed)
            {
                btnInputTest.Enabled = true;
                TestButtonStyle.SetRunning(btnInputTest, false);
                lblInputTestStatus.Visible = false;
            }
            RestoreInputDevicesAfterTest(nameof(StartInputTest), restoreInputs);
        }

        private void UpdateInputTestDisplay()
        {
            if (!_inputTestRunning) return;

            bool on = _inputTestState;
            decimal sent = on ? txtInputValue.Value : txtOffInputValue.Value;
            var sb = new System.Text.StringBuilder();
            if (_inputTestError != null) sb.AppendLine(_inputTestError);
            else
            {
                sb.AppendLine("Input:  " + (on ? "ON (active)" : "off (inactive)"));
                sb.AppendLine("Sends:  " + sent.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
            }
            if (_inputTestDataRef != null)
            {
                string live;
                try { live = Convert.ToString(_inputTestDataRef.value, System.Globalization.CultureInfo.InvariantCulture); }
                catch { live = "unavailable"; }
                sb.Append("ProSim live value (" + _inputTestRefName + "):  " + live);
            }
            else sb.Append(_prosim.IsConnected ? "ProSim live value:  pick a ProSim ref to see it" : "ProSim live value:  not connected");
            lblInputTestStatus.Text = sb.ToString();
        }
    }
}
