using System;
using System.Diagnostics;
using ProSimSDK;

namespace Phidgets2Prosim
{
    public class PhidgetDevice
    {
        // Phidget serial number
        public int Serial { get; set; }

        // The Phidget Hub Port
        // Use -1 for USB
        public int HubPort { get; set; }

        // The Phidget hub channel
        // use -1 for channel when is a using the hub port as a device, for example for a relay
        public int Channel { get; set; }

        // Prosim data ref name
        public string ProsimDataRef { get; set; }

        // Prosim connection instance
        public ProSimConnect Connection { get; set; }

        public event Action<string> ErrorLog;

        // Method to send error log
        public void SendErrorLog(string logMessage)
        {
            ErrorLog?.Invoke(logMessage);
            Debug.WriteLine(logMessage);
        }

        public event Action<string> InfoLog;

        /// <summary>
        /// The Phidget channels this runtime object opened (for the dashboard status). A method, not a property, so the
        /// config classes that share this base never serialize it.
        /// </summary>
        public virtual System.Collections.Generic.IEnumerable<Phidget22.Phidget> GetChannels() { yield break; }

        /// <summary>True when the channel exists and is attached; never throws.</summary>
        public static bool IsAttached(Phidget22.Phidget channel)
        {
            if (channel == null) return false;
            try { return channel.Attached; } catch { return false; }
        }

        /// <summary>True when <paramref name="device"/> opened at least one channel and every one of them is attached.</summary>
        public static bool IsAttached(PhidgetDevice device)
        {
            if (device == null) return false;
            bool any = false;
            foreach (var ch in device.GetChannels())
            {
                if (!IsAttached(ch)) return false;
                any = true;
            }
            return any;
        }

        // Channels with an open in progress (queued, opening, or waiting between retries). The dashboard shows these as
        // starting instead of missing, however long the open takes. Keyed by reference: one entry per channel object.
        private static readonly System.Collections.Generic.HashSet<Phidget22.Phidget> _opening =
            new System.Collections.Generic.HashSet<Phidget22.Phidget>(ReferenceComparer.Instance);

        private sealed class ReferenceComparer : System.Collections.Generic.IEqualityComparer<Phidget22.Phidget>
        {
            public static readonly ReferenceComparer Instance = new ReferenceComparer();
            public bool Equals(Phidget22.Phidget a, Phidget22.Phidget b) => ReferenceEquals(a, b);
            public int GetHashCode(Phidget22.Phidget p) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(p);
        }

        // Channels whose open was deliberately postponed (motors: see PhidgetsDeviceService.StartMotors). They read as
        // "opening" on the dashboard too, but are not counted by OpeningCount.
        private static readonly System.Collections.Generic.HashSet<Phidget22.Phidget> _queued =
            new System.Collections.Generic.HashSet<Phidget22.Phidget>(ReferenceComparer.Instance);

        protected static void SetOpening(Phidget22.Phidget channel, bool opening)
        {
            if (channel == null) return;
            lock (_opening)
            {
                _queued.Remove(channel);   // an open that starts (or ends) is no longer just queued
                if (opening) _opening.Add(channel);
                else _opening.Remove(channel);
            }
        }

        protected static void SetQueued(Phidget22.Phidget channel)
        {
            if (channel == null) return;
            lock (_opening) _queued.Add(channel);
        }

        /// <summary>How many channel opens are running right now (queued motors excluded).</summary>
        public static int OpeningCount { get { lock (_opening) return _opening.Count; } }

        /// <summary>Completes when no channel open is running, or after <paramref name="maxMs"/>.</summary>
        public static async System.Threading.Tasks.Task WaitForOpensToSettle(int maxMs)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (OpeningCount > 0 && sw.ElapsedMilliseconds < maxMs)
                await System.Threading.Tasks.Task.Delay(100);
        }

        /// <summary>True while any channel of <paramref name="device"/> is queued or still being opened; never throws.</summary>
        public static bool IsOpening(PhidgetDevice device)
        {
            if (device == null) return false;
            try
            {
                lock (_opening)
                {
                    if (_opening.Count == 0 && _queued.Count == 0) return false;
                    foreach (var ch in device.GetChannels())
                        if (ch != null && (_opening.Contains(ch) || _queued.Contains(ch))) return true;
                }
            }
            catch { }
            return false;
        }

        /// <summary>
        /// Opens <paramref name="channel"/> on a pool thread (Open(timeout) blocks until it attaches or times out), so a
        /// missing device does not hold up whoever called it. <paramref name="configure"/> runs once it is attached.
        /// Errors propagate to the caller's await.
        /// </summary>
        protected static async System.Threading.Tasks.Task OpenInBackground(Phidget22.Phidget channel, int timeoutMs, Action configure = null)
        {
            SetOpening(channel, true);
            try
            {
                await System.Threading.Tasks.Task.Run(() =>
                {
                    channel.Open(timeoutMs);
                    configure?.Invoke();
                });
            }
            finally
            {
                SetOpening(channel, false);
            }
        }

        // Method to send info log
        public void SendInfoLog(string logMessage)
        {
            InfoLog?.Invoke(logMessage);
        }

        // Opens a Phidget channel, retrying when the open times out. Right after startup a (remote) hub is often
        // still being discovered, and opening many channels at once makes some of them time out. A timed-out
        // channel is closed and re-opened a few times with a growing pause before the failure is reported.
        // Limits how many blocking Open() calls run at once. With hundreds of channels each parking a thread-pool
        // thread for its whole timeout, the pool starves and timeouts/retries balloon (tens of seconds apart).
        private static readonly System.Threading.SemaphoreSlim OpenGate = new System.Threading.SemaphoreSlim(8);

        // Channels that were opened but have not attached yet (see TrackAttach / WaitForPendingAttach).
        private static int _pendingAttach;
        public static int PendingAttachCount => System.Threading.Volatile.Read(ref _pendingAttach);

        /// <summary>Counts <paramref name="channel"/> as pending until its first Attach event. Call right before Open().</summary>
        protected static void TrackAttach(Phidget22.Phidget channel)
        {
            int counted = 0;
            Phidget22.Events.AttachEventHandler handler = null;
            handler = (s, e) =>
            {
                channel.Attach -= handler;
                if (System.Threading.Interlocked.Exchange(ref counted, 0) == 1)
                    System.Threading.Interlocked.Decrement(ref _pendingAttach);
            };
            counted = 1;
            System.Threading.Interlocked.Increment(ref _pendingAttach);
            channel.Attach += handler;
        }

        /// <summary>Completes as soon as every tracked channel has attached, or after <paramref name="maxMs"/> (a missing device must not block startup).</summary>
        public static async System.Threading.Tasks.Task<bool> WaitForPendingAttach(int maxMs)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (PendingAttachCount > 0 && sw.ElapsedMilliseconds < maxMs)
                await System.Threading.Tasks.Task.Delay(25);
            return PendingAttachCount == 0;
        }

        // Bumped by CancelPendingOpens(); any open started under an older generation stops retrying.
        private static int _openGeneration;

        // Call when devices are unloaded (e.g. ProSim disconnect) so in-flight opens don't keep retrying.
        public static void CancelPendingOpens() => System.Threading.Interlocked.Increment(ref _openGeneration);

        protected async System.Threading.Tasks.Task OpenWithRetry(Phidget22.Phidget channel, int timeoutMs = 5000, int attempts = 4)
        {
            int generation = _openGeneration;
            SetOpening(channel, true);   // also while queued at the gate and between retries
            try
            {
                for (int attempt = 1; ; attempt++)
                {
                    try
                    {
                        await OpenGate.WaitAsync();
                        try
                        {
                            if (generation != _openGeneration) return;
                            await System.Threading.Tasks.Task.Run(() => channel.Open(timeoutMs));
                        }
                        finally
                        {
                            OpenGate.Release();
                        }
                        // Unloaded while opening: release the channel that just opened.
                        if (generation != _openGeneration) { try { channel.Close(); } catch { } }
                        return;
                    }
                    catch (Phidget22.PhidgetException ex) when (ex.ErrorCode == Phidget22.ErrorCode.Timeout && attempt < attempts && generation == _openGeneration)
                    {
                        SendInfoLog($"[Open] {ProsimDataRef} [{HubPort}] Ch:{Channel} timed out (attempt {attempt}/{attempts}); retrying…");
                        try { channel.Close(); } catch { }
                        await System.Threading.Tasks.Task.Delay(500 * attempt);
                    }
                }
            }
            finally
            {
                SetOpening(channel, false);
            }
        }
    }
}