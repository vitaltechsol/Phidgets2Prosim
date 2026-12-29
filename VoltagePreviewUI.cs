using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Phidgets2Prosim
{
    // "Preview" for Voltage In: opens the channel and shows the live reading on the curve editor.
    // The curve is re-evaluated from the editor fields on every change, so edits show immediately.
    // Nothing is written to ProSim and nothing is saved.
    public partial class Form1
    {
        private ModernButton btnVoltagePreview;
        private Label lblVoltagePreviewStatus;
        private Control sectionVoltagePreview;
        private LiveTest _voltagePreview;
        private double? _previewRaw;

        private void InitializeVoltagePreviewControls()
        {
            btnVoltagePreview = new ModernButton();
            lblVoltagePreviewStatus = new Label { Text = "Shows the live reading on the curve.", ForeColor = Theme.Muted, Font = Theme.Small, UseMnemonic = false };
            sectionVoltagePreview = gridVoltage.Section("Preview (not saved)");
            gridVoltage.AddTestRow(btnVoltagePreview, lblVoltagePreviewStatus, "Opens the input and moves a marker along the curve. Nothing is sent to ProSim or saved.");

            _voltagePreview = new LiveTest(btnVoltagePreview, lblVoltagePreviewStatus, startText: "Preview");
            btnVoltagePreview.Size = new Size(116, 28);
            _voltagePreview.Refresh += RefreshVoltagePreview;
            _voltagePreview.StopWhenHidden(this, pnlAdvancedProperties_Voltages, pnlPageDevices);
            chkVoltageUseRange.CheckedChanged += (s, e) => _voltagePreview.Stop();
            btnVoltagePreview.Click += async (s, e) => { if (_voltagePreview.Running) _voltagePreview.Stop(); else await StartVoltagePreview(); };
        }

        private async Task StartVoltagePreview()
        {
            var hub = SelectedHub();
            if (hub == null)
            {
                MessageBox.Show("Select a Phidgets hub first.", "Preview", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            int port = (int)nudDeviceHubPort.Value;
            int channel = int.TryParse(cboDeviceChannel.Text, out int ch) ? ch : 0;
            bool range = chkVoltageUseRange.Checked;
            int interval = (int)txtVoltageInterval.Value;
            double trigger = (double)txtVoltageMinChange.Value;

            await _voltagePreview.StartAsync(async undo =>
            {
                _previewRaw = null;
                undo(() => curveEditor?.SetLive(null));
                // The running input on this channel (or the link that reads it) lends it to the preview
                var live = _devices.VoltageInputs.Concat<PhidgetDevice>(_devices.Links);
                var lent = await Task.Run(() => _devices.Lend(live, LinkNames.KeyOf(hub.Serial, port, channel)));
                undo(() => GiveBack(lent));

                if (range)
                {
                    var vi = new Phidget22.VoltageInput { DeviceSerialNumber = hub.Serial };
                    if (port >= 0) { vi.HubPort = port; vi.IsRemote = true; }
                    if (channel > 0) vi.Channel = channel;
                    vi.VoltageChange += (s, e) => OnPreviewValue(e.Voltage);
                    undo(vi.Close);
                    await Task.Run(() =>
                    {
                        vi.Open(5000);
                        try { vi.DataInterval = interval; vi.VoltageChangeTrigger = trigger; } catch { }
                        try { OnPreviewValue(vi.Voltage); } catch { }
                    });
                }
                else
                {
                    var vr = new Phidget22.VoltageRatioInput { DeviceSerialNumber = hub.Serial, Channel = channel };
                    if (port >= 0) { vr.HubPort = port; vr.IsRemote = true; }
                    vr.VoltageRatioChange += (s, e) => OnPreviewValue(e.VoltageRatio);
                    undo(vr.Close);
                    await Task.Run(() =>
                    {
                        vr.Open(5000);
                        try { vr.DataInterval = interval; vr.VoltageRatioChangeTrigger = trigger; } catch { }
                        try { OnPreviewValue(vr.VoltageRatio); } catch { }
                    });
                }
            }, "Could not open input");
            if (_voltagePreview.Running) _voltagePreview.SetStatus("Showing the live reading on the curve.", Theme.Success);
        }

        // Called from Phidget threads
        private void OnPreviewValue(double raw)
        {
            _previewRaw = raw;
            if (IsHandleCreated && !IsDisposed) BeginInvoke(new Action(RefreshVoltagePreview));
        }

        private void RefreshVoltagePreview()
        {
            if (!_voltagePreview.Running || _previewRaw == null) return;
            curveEditor?.SetLive(_previewRaw.Value);
        }
    }
}
