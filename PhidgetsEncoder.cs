using Phidgets2Prosim;
using ProSimSDK;
using System;
using System.Diagnostics;
using System.Runtime.Remoting.Channels;
using System.Threading.Tasks;

internal class PhidgetsEncoder : PhidgetDevice
{
    private readonly Phidget22.Encoder encoder = new Phidget22.Encoder();
    public override System.Collections.Generic.IEnumerable<Phidget22.Phidget> GetChannels() { yield return encoder; }

    public override bool ReopenMissing(Func<int, int, bool> isBack)
    {
        if (!Enabled || !isBack(Serial, HubPort) || !NeedsReopen(encoder)) return false;
        _ = Open();
        return true;
    }

    public bool Enabled { get; set; } = true;

    public double ScaleFactor { get; set; } = 1;

    public int PositionChangeTrigger { get; set; } = 1;


private readonly Func<bool> _shouldUpdate;

    private readonly DataRef _dataRef;

    public PhidgetsEncoder(
        int deviceSerialNumber,
        int hubPort,
        int channel,
        string prosimDataRef,
        ProSimConnect connection,
        Func<bool> shouldUpdate = null,
        bool openNow = true)
    {
        Serial = deviceSerialNumber;
        HubPort = hubPort;
        Channel = channel;
        ProsimDataRef = prosimDataRef;
        Connection = connection;
        _shouldUpdate = shouldUpdate ?? (() => true);
        _dataRef = SharedRef(ProsimDataRef, 200, Connection);   // never disposed: see PhidgetDevice.SharedRef
        encoder.PositionChange += Encoder_PositionChange;
        RestoreOnAttach(encoder, $"Encoder {ProsimDataRef} [{HubPort}] Ch:{Channel}",
            () => encoder.PositionChangeTrigger = PositionChangeTrigger);
        if (openNow) _ = Open();
        else SetQueued(encoder);   // opened later by the owner (trim wheel); "opening" on the dashboard until then
    }

    public async Task Open()
    {
        try
        {
            if (!encoder.IsOpen && Enabled)
            {
                encoder.DeviceSerialNumber = Serial;
                encoder.Channel = Channel;

                if (HubPort >= 0)
                {
                    encoder.HubPort = HubPort;
                    encoder.IsRemote = true;
                }

                await OpenWithRetry(encoder, 4000);
                encoder.PositionChangeTrigger = PositionChangeTrigger;

            }
        }
        catch (Exception ex)
        {
            SendErrorLog($"Encoder Open failed - {ProsimDataRef} to {Serial} [{HubPort}]");
            SendErrorLog(ex.Message);
            Debug.WriteLine(ex);
        }
    }

    private void Encoder_PositionChange(object sender, Phidget22.Events.EncoderPositionChangeEventArgs e)
    {
        if (!Enabled) return;
        if (!_shouldUpdate()) return;

        try
        {
            // Round away from zero so forward and backward turns are symmetric (Math.Ceiling alone rounds toward +infinity:
            // with a fractional scale every backward click became 0 while every forward click became 1)
            double scaled = e.PositionChange * ScaleFactor;
            int value = (int)(Math.Sign(scaled) * Math.Ceiling(Math.Abs(scaled)));
            SendInfoLog($"Encoder > {ProsimDataRef} to {e.PositionChange} ({value}) - [{HubPort}] Ch {Channel}");
            _dataRef.value = value;
        }
        catch (Exception ex)
        {
            SendErrorLog($"Error: Encoder {ProsimDataRef} to {e.PositionChange} - [{HubPort}] Ch {Channel}");
            SendErrorLog(ex.ToString());
        }
    }
}
