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

    /// <summary>
    /// True: fractions add up between turns (see <see cref="EncoderSteps"/>), so 0.3 sends 3 steps per 10 counts however slowly
    /// it is turned. False (trim wheel): every turn is rounded up by itself and sends at least 1.
    /// </summary>
    public bool CarryFractions { get; set; }
    private readonly EncoderSteps _steps = new EncoderSteps();

    public int PositionChangeTrigger { get; set; } = 1;

    /// <summary>Reports per second of a mapped encoder that sets none. (Phidget22's own default is 4, which moves ProSim in jumps.)</summary>
    public const double DefaultUpdateRate = 20;

    /// <summary>Reports per second, kept within what the device accepts; null leaves the device default.</summary>
    public double? UpdateRate { get; set; }

    private readonly Func<bool> _shouldUpdate;

    private readonly DataRef _dataRef;   // null: no DataRef configured, nothing is sent

    private readonly ChannelOpener _opener;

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
        if (!string.IsNullOrWhiteSpace(ProsimDataRef) && ProsimDataRef != "test")
            _dataRef = SharedRef(ProsimDataRef, 200, Connection);   // never disposed: see PhidgetDevice.SharedRef
        _opener = new ChannelOpener(encoder);
        encoder.PositionChange += Encoder_PositionChange;
        RestoreOnAttach(encoder, $"Encoder {ProsimDataRef} [{HubPort}] Ch:{Channel}",
            () =>
            {
                encoder.PositionChangeTrigger = PositionChangeTrigger;
                if (UpdateRate.HasValue) SetUpdateRate(encoder, UpdateRate.Value);
            });
        if (openNow) _ = Open();
        else SetQueued(encoder);   // opened later by the owner (trim wheel); "opening" on the dashboard until then
    }

    /// <summary>Opens the channel in the background; errors are logged. Can be called again after <see cref="Close"/>.</summary>
    public async Task Open()
    {
        if (!Enabled) return;
        try
        {
            await _opener.Open(() =>
            {
                encoder.DeviceSerialNumber = Serial;
                encoder.Channel = Channel;
                if (HubPort >= 0)
                {
                    encoder.HubPort = HubPort;
                    encoder.IsRemote = true;
                }
            }, 15000, stayOpen: true);   // (its settings are applied on attach)
        }
        catch (TimeoutException)
        {
            LogNotDetected($"Encoder {ProsimDataRef}");
        }
        catch (Exception ex)
        {
            SendErrorLog($"Encoder Open failed - {ProsimDataRef} to {Serial} [{HubPort}]");
            SendErrorLog(ex.Message);
            Debug.WriteLine(ex);
        }
    }

    /// <summary>Closes the channel on purpose (mapping changed or deleted, editor test); an open still running is cancelled.</summary>
    public void Close()
    {
        try
        {
            _opener.Close();
            SendInfoLog($"-> Detached/Closed encoder {ProsimDataRef} [{HubPort}] Ch:{Channel}");
        }
        catch (Exception ex)
        {
            SendErrorLog($"Encoder Close failed - {ProsimDataRef} [{HubPort}] Ch:{Channel}: {ex.Message}");
        }
    }

    /// <summary>Sets how often an attached encoder reports, as close to <paramref name="perSecond"/> as the device accepts.</summary>
    public static void SetUpdateRate(Phidget22.Encoder channel, double perSecond)
        => channel.DataRate = Math.Max(channel.MinDataRate, Math.Min(channel.MaxDataRate, perSecond));

    /// <summary>The steps per count of a config entry: its ScaleFactor (1 when not set), reversed when it says so.</summary>
    public static double SpeedOf(PhidgetsEncoderInst inst)
        => (inst.ScaleFactor != 0 ? inst.ScaleFactor : 1) * (inst.Reversed ? -1 : 1);

    /// <summary>
    /// True for the first event after the channel opens or comes back: the hub kept counting (or kept its old count) and reports
    /// the whole position as one change, with no time since the previous one. Nobody turned the encoder; sending it would make
    /// ProSim jump on every save, start or reconnect.
    /// </summary>
    public static bool IsPositionReport(Phidget22.Events.EncoderPositionChangeEventArgs e) => e.TimeChange <= 0;

    /// <summary>
    /// The value sent to ProSim for a turn of <paramref name="positionChange"/> counts. Rounds away from zero so forward and
    /// backward turns are symmetric (Math.Ceiling alone rounds toward +infinity: with a fractional scale every backward click
    /// became 0 while every forward click became 1).
    /// </summary>
    public static int ScaledValue(int positionChange, double scaleFactor)
    {
        double scaled = positionChange * scaleFactor;
        return (int)(Math.Sign(scaled) * Math.Ceiling(Math.Abs(scaled)));
    }

    /// <summary>Raised with each value about to be sent to <see cref="PhidgetDevice.ProsimDataRef"/> (for tests).</summary>
    internal event Action<int> ValueSent;

    // A turning encoder reports 20 times a second or more, and every log line is written to disk on the Phidget22 event thread:
    // at most one line per LogEveryMs, with the total since the line before (what came after the last line is in the next one)
    internal static int LogEveryMs = 1000;
    private Stopwatch _sinceLog;     // null: nothing logged yet
    private long _countsToLog, _stepsToLog;

    private void LogTurn(int counts, int steps)
    {
        _countsToLog += counts;
        _stepsToLog += steps;
        if (_sinceLog != null && _sinceLog.ElapsedMilliseconds < LogEveryMs) return;
        SendInfoLog($"Encoder > {ProsimDataRef} turned {_countsToLog}, sent {_stepsToLog} - [{HubPort}] Ch {Channel}");
        _countsToLog = _stepsToLog = 0;
        _sinceLog = Stopwatch.StartNew();
    }

    private void Encoder_PositionChange(object sender, Phidget22.Events.EncoderPositionChangeEventArgs e)
    {
        if (!Enabled || _opener.Closed) return;
        if (IsPositionReport(e)) return;
        if (!_shouldUpdate()) return;

        try
        {
            int value = CarryFractions ? _steps.Next(e.PositionChange, ScaleFactor) : ScaledValue(e.PositionChange, ScaleFactor);
            if (CarryFractions && value == 0) return;   // not a whole step yet
            ValueSent?.Invoke(value);
            if (_dataRef != null) _dataRef.value = value;
            LogTurn(e.PositionChange, value);
        }
        catch (Exception ex)
        {
            SendErrorLog($"Error: Encoder {ProsimDataRef} to {e.PositionChange} - [{HubPort}] Ch {Channel}");
            SendErrorLog(ex.ToString());
        }
    }
}

/// <summary>Turns encoder counts into whole steps for ProSim; what is left of a step counts towards the next one.</summary>
internal sealed class EncoderSteps
{
    private double _rest;

    public int Next(int positionChange, double scaleFactor)
    {
        _rest += positionChange * scaleFactor;
        double whole = Math.Truncate(_rest + Math.Sign(_rest) * 1e-9);   // (ten times 0.1 is a hair below 1)
        _rest -= whole;
        return (int)whole;
    }
}
