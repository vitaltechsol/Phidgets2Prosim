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

        // ── ProSim refs ───────────────────────────────────────────────────────────
        // A DataRef registers with ProSim when it is created and stays subscribed (and is re-subscribed on every reconnect)
        // for the life of the connection: the SDK has no way to unregister one. DataRef.Dispose() only drops it from the
        // SDK's own table while ProSim keeps sending its updates, and the next update for it throws KeyNotFoundException
        // on the SDK's thread (ProSimConnect.processDataRefUpdates), which ends the app. So a DataRef is NEVER disposed:
        // one per connection, name and interval is made on first use and shared by every device, and every reload of a
        // device, that uses that name. That also keeps the registrations bounded (making one per write piled up thousands).
        private static readonly object _sharedRefsLock = new object();
        private static readonly System.Collections.Generic.Dictionary<(ProSimConnect, string, int), DataRef> _sharedRefs =
            new System.Collections.Generic.Dictionary<(ProSimConnect, string, int), DataRef>();

        /// <summary>
        /// The one DataRef for <paramref name="name"/> on <paramref name="connection"/>, registered on first use and kept for
        /// the life of the app. Never dispose it; a device that subscribes to <c>onDataChange</c> unsubscribes when it is done.
        /// </summary>
        internal static DataRef SharedRef(string name, int interval, ProSimConnect connection)
        {
            lock (_sharedRefsLock)
            {
                var key = (connection, name, interval);
                if (!_sharedRefs.TryGetValue(key, out var d)) _sharedRefs[key] = d = new DataRef(name, interval, connection, true);
                return d;
            }
        }

        // The refs this device writes to (shared, see SharedRef), by name
        private readonly object _refsLock = new object();
        private System.Collections.Generic.Dictionary<string, DataRef> _refs;

        /// <summary>
        /// The ref named <paramref name="name"/> to write to (see <see cref="SharedRef"/>), remembered by this device until
        /// <see cref="ReleaseRefs"/>. <paramref name="connection"/> defaults to <see cref="Connection"/>.
        /// </summary>
        protected DataRef WriteRef(string name, int interval = 100, ProSimConnect connection = null)
        {
            lock (_refsLock)
            {
                if (_refs == null) _refs = new System.Collections.Generic.Dictionary<string, DataRef>();
                if (!_refs.TryGetValue(name, out var d))
                    _refs[name] = d = SharedRef(name, interval, connection ?? Connection);
                return d;
            }
        }

        /// <summary>Forgets the refs from <see cref="WriteRef"/> (when the device is closed or unloaded). They stay registered: see SharedRef.</summary>
        protected void ReleaseRefs()
        {
            lock (_refsLock) _refs = null;
        }

        /// <summary>How many refs <see cref="WriteRef"/> holds (for tests).</summary>
        internal int WriteRefCount { get { lock (_refsLock) return _refs?.Count ?? 0; } }

        /// <summary>
        /// The Phidget channels this runtime object opened (for the dashboard status). A method, not a property, so the
        /// config classes that share this base never serialize it.
        /// </summary>
        public virtual System.Collections.Generic.IEnumerable<Phidget22.Phidget> GetChannels() { yield break; }

        /// <summary>
        /// Runs <paramref name="restore"/> every time <paramref name="channel"/> attaches. A hub that lost power (or a device
        /// that was unplugged) comes back with default settings and its outputs off; Phidget22 re-attaches the channel by
        /// itself but does not put the settings back. Call once per channel (in the constructor). Runs on the Phidget22
        /// event thread; errors are logged, never thrown. <paramref name="what"/> names the device in the log; a
        /// re-attach (not the first one) is logged when <paramref name="logReattach"/> is true.
        /// </summary>
        protected void RestoreOnAttach(Phidget22.Phidget channel, string what, Action restore, bool logReattach = true)
        {
            if (channel == null || restore == null) return;
            int attaches = 0;
            channel.Attach += (s, e) =>
            {
                bool again = System.Threading.Interlocked.Increment(ref attaches) > 1;
                try
                {
                    restore();
                    if (again && logReattach) SendInfoLog($"[Reattach] {what} is back; settings restored.");
                }
                catch (Exception ex)
                {
                    SendErrorLog($"[Reattach] {what}: could not restore its settings: {ex.Message}");
                }
            };
        }

        /// <summary>
        /// Sets a PWM frequency, clamped to what the output supports (null keeps the device default). A failure (e.g. a
        /// relay, which has no PWM) is logged, not thrown, so whatever follows in an attach handler still runs.
        /// </summary>
        protected void TrySetFrequency(Phidget22.DigitalOutput output, double? hz, string what)
        {
            if (!hz.HasValue || output == null) return;
            try { output.Frequency = Math.Max(output.MinFrequency, Math.Min(output.MaxFrequency, hz.Value)); }
            catch (Exception ex) { SendErrorLog($"{what}: could not set the frequency: {ex.Message}"); }
        }

        /// <summary>True when the channel exists and is open (attached or still waiting for its device); never throws.</summary>
        protected static bool IsOpenSafe(Phidget22.Phidget channel)
        {
            if (channel == null) return false;
            try { return channel.IsOpen; } catch { return false; }
        }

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

        // Channels whose last open gave up (timed out or failed) and were left closed. Phidget22 re-attaches a channel that
        // is open by itself when its hub comes back, but a closed one stays missing: these are re-opened by ReopenMissing.
        private static readonly System.Collections.Generic.HashSet<Phidget22.Phidget> _gaveUp =
            new System.Collections.Generic.HashSet<Phidget22.Phidget>(ReferenceComparer.Instance);

        protected static void SetOpening(Phidget22.Phidget channel, bool opening)
        {
            if (channel == null) return;
            lock (_opening)
            {
                _queued.Remove(channel);   // an open that starts (or ends) is no longer just queued
                if (opening) { _opening.Add(channel); _gaveUp.Remove(channel); }
                else _opening.Remove(channel);
            }
        }

        /// <summary>Records that the open of <paramref name="channel"/> failed and it is closed (see <see cref="NeedsReopen"/>).</summary>
        protected static void MarkGaveUp(Phidget22.Phidget channel)
        {
            if (channel == null) return;
            lock (_opening) _gaveUp.Add(channel);
        }

        /// <summary>Call when this device's channels are closed on purpose (unload, editor test), so they are not re-opened.</summary>
        protected void ForgetGaveUp()
        {
            try
            {
                lock (_opening)
                    foreach (var ch in GetChannels())
                        if (ch != null) _gaveUp.Remove(ch);
            }
            catch { }
        }

        /// <summary>Same as <see cref="ForgetGaveUp()"/> for one channel.</summary>
        protected static void ForgetGaveUp(Phidget22.Phidget channel)
        {
            if (channel == null) return;
            lock (_opening) _gaveUp.Remove(channel);
        }

        /// <summary>
        /// True when the open of <paramref name="channel"/> gave up, it is still closed and no open of it is running or
        /// queued. A channel that was closed on purpose (unload, an editor test) never counts. Never throws.
        /// </summary>
        protected static bool NeedsReopen(Phidget22.Phidget channel)
        {
            if (channel == null) return false;
            lock (_opening)
            {
                if (!_gaveUp.Contains(channel) || _opening.Contains(channel) || _queued.Contains(channel)) return false;
            }
            try { return !channel.IsOpen; } catch { return false; }
        }

        /// <summary>
        /// Re-opens this device's channels that gave up opening and live where <paramref name="isBack"/> (hub serial, hub port) is
        /// true: a hub that just came back, or a device that came back on one of its ports. Returns true when it started an open. Never throws. Device types that can give up
        /// override this; an output opens without a timeout (Phidget22 keeps waiting for it), so it never needs it.
        /// </summary>
        public virtual bool ReopenMissing(Func<int, int, bool> isBack) => false;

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
            catch
            {
                if (!IsOpenSafe(channel)) MarkGaveUp(channel);
                throw;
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

        /// <summary>
        /// Opens <paramref name="channel"/> without blocking inside Phidget22 and waits up to <paramref name="maxMs"/> for it to
        /// attach (true) or for <paramref name="cancelled"/>. It stays open, so a device found later still attaches by itself.
        /// Close the channel only while holding <paramref name="sync"/>: Phidget22 crashes the process when a channel is closed
        /// while its Open(timeout) is running, so a device that can be closed at any time must not use that one.
        /// </summary>
        protected static async System.Threading.Tasks.Task<bool> OpenAndWait(Phidget22.Phidget channel, object sync, Func<bool> cancelled, int maxMs)
        {
            SetOpening(channel, true);
            try
            {
                await OpenGate.WaitAsync();
                try
                {
                    await System.Threading.Tasks.Task.Run(() => { lock (sync) if (!cancelled()) channel.Open(); });
                }
                finally
                {
                    OpenGate.Release();
                }
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (!cancelled() && !IsAttached(channel) && sw.ElapsedMilliseconds < maxMs)
                    await System.Threading.Tasks.Task.Delay(50);
                return IsAttached(channel);
            }
            catch
            {
                if (!cancelled() && !IsOpenSafe(channel)) MarkGaveUp(channel);
                throw;
            }
            finally
            {
                SetOpening(channel, false);
            }
        }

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
            catch
            {
                // Out of attempts (or another error): remembered so it can be re-opened when its hub comes back
                if (generation == _openGeneration && !IsOpenSafe(channel)) MarkGaveUp(channel);
                throw;
            }
            finally
            {
                SetOpening(channel, false);
            }
        }
    }
}