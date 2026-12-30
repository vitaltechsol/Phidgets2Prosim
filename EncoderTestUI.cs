using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Forms;
using Phidget22;

namespace Phidgets2Prosim
{
    // Live Test for the "Encoders" category of the I/O Mappings page: reads the selected encoder and shows how many steps
    // the turns would send at the speed on screen (nothing is sent or saved).
    public partial class Form1
    {
        private SectionHeader sectionEncoderTest;
        private ModernButton btnEncoderTest;
        private Label lblEncoderTestStatus;
        private LiveTest _encoderTest;
        private Encoder _encoderTestChannel;            // set while the test runs

        // Written on the Phidget22 event thread, read by the display
        private readonly object _encoderTestLock = new object();
        private EncoderSteps _encoderTestSteps;
        private double _encoderTestSpeed;
        private int _encoderTestLastTurn;               // 0 = not turned yet
        private long _encoderTestSent;                  // steps since the test started or the speed changed

        // Adds the test row at the bottom of the panel Encoders shares with Buttons (shown for Encoders only)
        private void InitializeEncoderTestControls(FormGrid grid)
        {
            sectionEncoderTest = grid.Section("Test (not saved)");
            btnEncoderTest = new ModernButton();
            lblEncoderTestStatus = new Label { Text = "Stopped", ForeColor = Theme.Muted, Font = Theme.Small, UseMnemonic = false };
            grid.AddTestRow(btnEncoderTest, lblEncoderTestStatus,
                "Reads the encoder live and shows the steps your turns would send with the settings above, which you can change while it runs. Nothing is sent to ProSim. Stops when you switch mapping or page.");
            _encoderTest = new LiveTest(btnEncoderTest, lblEncoderTestStatus);
            _encoderTest.Refresh += ShowEncoderTestState;
            _encoderTest.StopWhenHidden(this, pnlAdvancedProperties_Simple, pnlPageDevices);
            // Live: every setting above goes to the running test straight away
            EventHandler speedChanged = (s, e) => { RestartEncoderTestCount(); if (_encoderTest.Running) ShowEncoderTestState(); };
            sldEncoderSpeed.ValueChanged += speedChanged;
            chkEncoderReversed.CheckedChanged += speedChanged;
            sldEncoderRate.ValueChanged += (s, e) =>
            {
                if (_encoderTestChannel == null) return;
                try { PhidgetsEncoder.SetUpdateRate(_encoderTestChannel, sldEncoderRate.Value); }
                catch (PhidgetException) { }   // disconnected: the status line says so
                ShowEncoderTestState();
            };
            btnEncoderTest.Click += async (s, e) => { if (_encoderTest.Running) _encoderTest.Stop(); else await StartEncoderTest(); };
        }

        private List<PhidgetDevice> _encoderTestLent;   // the running encoders the test closed

        // The encoders are about to be re-created from the config: stops the test without re-opening the encoders it borrowed
        // (closing one again while it is still opening would hold up the new one for several seconds). Returns them, to be
        // resumed after the reload: it does not re-create the trim wheel's.
        private List<PhidgetDevice> StopEncoderTestForReload()
        {
            List<PhidgetDevice> lent = null;
            if (_encoderTest.Running) { lent = _encoderTestLent; _encoderTestLent = null; }
            _encoderTest.Stop();
            return lent;
        }

        // Counts the steps from here, at the speed now on screen
        private void RestartEncoderTestCount()
        {
            lock (_encoderTestLock)
            {
                _encoderTestSteps = new EncoderSteps();
                _encoderTestSpeed = chkEncoderReversed.Checked ? -sldEncoderSpeed.Value : sldEncoderSpeed.Value;
                _encoderTestSent = 0;
            }
        }

        private void OnEncoderTestTurn(int positionChange)
        {
            if (positionChange == 0) return;
            lock (_encoderTestLock)
            {
                _encoderTestLastTurn = positionChange;
                _encoderTestSent += _encoderTestSteps.Next(positionChange, _encoderTestSpeed);
            }
        }

        private async Task StartEncoderTest()
        {
            var hub = SelectedHub();
            if (hub == null || !int.TryParse(cboDeviceChannel.Text, out int channel))
            {
                MessageBox.Show(hub == null ? "Select a Phidget first." : "Select a channel first.", "Test", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            int serial = hub.Serial, port = (int)nudDeviceHubPort.Value;
            string hubText = HubText(hub), channelText = cboDeviceChannel.Text;
            _encoderTest.StillValid = () => cboDeviceHub.Text == hubText && (int)nudDeviceHubPort.Value == port && cboDeviceChannel.Text == channelText;
            await _encoderTest.StartAsync(async undo =>
            {
                // A channel can only be opened once: the running encoder on it (if any) lends it until the test stops
                _encoderTestLent = await Task.Run(() => _devices.Lend(_devices.RunningEncoders(), LinkNames.KeyOf(serial, port, channel)));
                undo(() => { var lent = _encoderTestLent; _encoderTestLent = null; GiveBack(lent); });

                var enc = new Encoder { DeviceSerialNumber = serial, Channel = channel };
                PhidgetsEncoder.KeepNativeHandle(enc);
                if (port >= 0) { enc.HubPort = port; enc.IsRemote = true; }   // same as the running mapping; -1 = USB
                _encoderTestLastTurn = 0;
                RestartEncoderTestCount();
                enc.PositionChange += (s, e) => { if (!PhidgetsEncoder.IsPositionReport(e)) OnEncoderTestTurn(e.PositionChange); };
                undo(() => { _encoderTestChannel = null; enc.Close(); });
                try
                {
                    double rate = sldEncoderRate.Value;
                    await Task.Run(() => { enc.Open(4000); enc.PositionChangeTrigger = 1; PhidgetsEncoder.SetUpdateRate(enc, rate); });
                }
                catch (PhidgetException ex) when (ex.ErrorCode == ErrorCode.Timeout)
                {
                    throw new Exception(EncoderMissingReason(
                        !_hubMonitor.StartedAt.HasValue || _hubMonitor.IsPresent(serial),
                        !_hubMonitor.StartedAt.HasValue || port < 0 || _hubMonitor.IsPortPresent(serial, port),
                        port, channel));
                }
                _encoderTestChannel = enc;
            }, "Could not open encoder");
        }

        /// <summary>Why no encoder answered, from what the hub watcher sees.</summary>
        internal static string EncoderMissingReason(bool hubPresent, bool portPresent, int port, int channel)
        {
            if (!hubPresent) return port < 0 ? "the device is not detected" : "the hub is not reachable";
            if (!portPresent) return $"nothing is detected on port {port} of this hub";
            return port < 0 ? $"the device has no free encoder on channel {channel}"
                            : $"the device on port {port} has no free encoder on channel {channel}";
        }

        // Several times a second while the test runs
        private void ShowEncoderTestState()
        {
            var enc = _encoderTestChannel;
            if (enc == null) return;
            try
            {
                if (!enc.Attached) { _encoderTest.SetStatus("Encoder disconnected", Theme.Danger); return; }
                long position = enc.Position;
                double rate = enc.DataRate;
                lock (_encoderTestLock)
                    _encoderTest.SetStatus(EncoderTestText(position, _encoderTestLastTurn, _encoderTestSent, Math.Abs(_encoderTestSpeed), rate), Theme.Success);
            }
            catch (PhidgetException) { _encoderTest.SetStatus("Connected: turn the encoder", Theme.Success); }   // no position reported yet
        }

        internal static string EncoderTestText(long position, int lastTurn, long sent, double speed, double rate)
        {
            if (lastTurn == 0) return $"Connected: turn the encoder · {rate:0.#} updates/s";
            return $"Position {position} · last turn {lastTurn:+0;-0} · at speed {speed:0.####} would have sent {sent:+0;-0;0} · {rate:0.#} updates/s";
        }
    }
}
