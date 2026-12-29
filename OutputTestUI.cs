using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    public partial class Form1
    {
        private ModernButton btnOutputTest;
        private Label lblOutputTestStatus;
        private Phidget22.DigitalOutput _outputTest;
        private bool _outputTestStarting, _outputTestCancelled;   // cancelled: stopped while still connecting

        // Builds the test button + status label at the bottom of the Outputs panel
        private void InitializeOutputTestControls(FormGrid grid)
        {
            btnOutputTest = new ModernButton();
            TestButtonStyle.Apply(btnOutputTest);
            lblOutputTestStatus = new Label { Text = "Off", ForeColor = Theme.Muted, Font = Theme.Small, UseMnemonic = false };
            grid.Section("Test (not saved)");
            grid.AddTestRow(btnOutputTest, lblOutputTestStatus, "Switches the output on with its On brightness (under Advanced). Stops when you leave this mapping or page.");

            btnOutputTest.Click += async (s, e) => { if (_outputTest == null) await StartOutputTest(); else StopOutputTest(); };
            WhenEditorHidden(pnlAdvancedProperties_Outputs, StopOutputTest);
            FormClosing += (s, e) => StopOutputTest();
        }

        private async System.Threading.Tasks.Task StartOutputTest()
        {
            if (_outputTestStarting || _outputTest != null) return;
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

            _outputTestStarting = true;
            _outputTestCancelled = false;
            btnOutputTest.Enabled = false;
            SetOutputTestStatus("Connecting…", Theme.Warning);
            var output = new Phidget22.DigitalOutput();
            try
            {
                // Release running outputs/gates on this channel so the test can open it
                var live = _devices.Outputs.Concat(_devices.Gates).Concat(_devices.AudioOutputs)
                    .Where(o => o != null && o.Serial == hub.Serial && o.HubPort == port && o.Channel == channel).ToList();
                await System.Threading.Tasks.Task.Run(() =>
                {
                    foreach (var o in live) { o.Disconnect(); _outputTestReleased.Add(o); }
                    ReleaseLinksOn(LinkNames.KeyOf(hub.Serial, port, channel));   // a link may hold this output
                    output.DeviceSerialNumber = hub.Serial;
                    if (port >= 0) { output.HubPort = port; output.IsRemote = true; }
                    output.Channel = channel;
                    output.Open(5000);
                    if (!_outputTestCancelled) output.DutyCycle = duty;
                });
                _outputTest = output;
                TestButtonStyle.SetRunning(btnOutputTest, true);
                SetOutputTestStatus($"ON (duty {duty:0.##})", Theme.Success);
            }
            catch (Exception ex)
            {
                try { output.Close(); } catch { }
                ReconnectOutputsLive();
                SetOutputTestStatus("Could not open output: " + ex.Message, Theme.Danger);
            }
            finally
            {
                _outputTestStarting = false;
                btnOutputTest.Enabled = true;
            }
            if (_outputTestCancelled) StopOutputTest();
        }

        private void StopOutputTest()
        {
            if (_outputTestStarting) { _outputTestCancelled = true; return; }   // StartOutputTest stops it once it has opened
            var output = _outputTest;
            _outputTest = null;
            if (output != null)
            {
                try { output.DutyCycle = 0; } catch { }
                try { output.Close(); } catch { }
            }
            ReconnectOutputsLive();
            if (btnOutputTest != null && !btnOutputTest.IsDisposed)
            {
                TestButtonStyle.SetRunning(btnOutputTest, false);
                if (output != null) SetOutputTestStatus("Off", Theme.Muted);
            }
        }

        private readonly System.Collections.Generic.List<PhidgetsOutput> _outputTestReleased = new System.Collections.Generic.List<PhidgetsOutput>();

        // Hand the channel back to the running outputs once the test is done
        private void ReconnectOutputsLive()
        {
            var released = _outputTestReleased.ToList();
            _outputTestReleased.Clear();
            foreach (var o in released) o.Reconnect();
            ReconnectLinksLive();
        }

        private void SetOutputTestStatus(string text, Color color) => LiveTest.SetStatus(lblOutputTestStatus, text, color);
    }
}
