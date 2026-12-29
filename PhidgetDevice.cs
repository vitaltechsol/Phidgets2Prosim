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

        /// <summary>True when every channel of <paramref name="device"/> is open or being opened; never throws.</summary>
        public static bool IsInUse(PhidgetDevice device)
        {
            if (device == null) return false;
            try
            {
                foreach (var ch in device.GetChannels())
                {
                    if (IsOpenSafe(ch)) continue;
                    lock (_opening) if (!_opening.Contains(ch)) return false;
                }
                return true;
            }
            catch { return false; }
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

        // ── App exit (see PhidgetsDeviceService.ShutDown) ─────────────────────────

        /// <summary>The app is closing: stops what this device moves, at once, and ProSim cannot start it again.</summary>
        public virtual void StopForExit() { }

        /// <summary>
        /// The app is closing: closes the channels for good. Can take seconds (see <see cref="CloseSettled"/>). Devices that open
        /// through a <see cref="ChannelOpener"/> are closed with their own Close instead.
        /// </summary>
        public virtual void CloseForExit() { }

        /// <summary>
        /// Closes a channel that was not opened through a <see cref="ChannelOpener"/>. Closing one during a blocking Open(timeout)
        /// crashes Phidget22, so that open is given the time to end (else the channel is left alone). With
        /// <paramref name="sinceOpen"/>, one that is not attached yet gets the time to attach, as in <see cref="ChannelOpener.Close"/>.
        /// </summary>
        protected static void CloseSettled(Phidget22.Phidget channel, System.Diagnostics.Stopwatch sinceOpen = null)
        {
            if (channel == null) return;
            ForgetGaveUp(channel);
            bool Opening() { lock (_opening) return _opening.Contains(channel); }
            var waited = System.Diagnostics.Stopwatch.StartNew();
            while (Opening())
            {
                if (waited.ElapsedMilliseconds >= ChannelOpener.AttachMs) return;
                System.Threading.Thread.Sleep(20);
            }
            if (!IsOpenSafe(channel)) return;
            while (sinceOpen != null && !IsAttached(channel) && sinceOpen.ElapsedMilliseconds < ChannelOpener.AttachMs)
                System.Threading.Thread.Sleep(20);
            channel.Close();
        }

        // Method to send info log
        public void SendInfoLog(string logMessage)
        {
            InfoLog?.Invoke(logMessage);
        }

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

        /// <summary>
        /// Keeps .NET from freeing the native object of a closed channel: the delete its finalizer calls crashes the process when
        /// the library is still busy with the channel. Costs a little memory for each channel replaced by a save.
        /// </summary>
        public static void KeepNativeHandle(Phidget22.Phidget channel) => GC.SuppressFinalize(channel);

        /// <summary>
        /// How long an input waits for its device before that is reported (right after startup a remote hub may still be being
        /// discovered). Its channel stays open, so a slow device still attaches later. Tests shorten it.
        /// </summary>
        internal static int OpenTimeoutMs = 20000;

        /// <summary>Logs that no device answered yet for a channel that stays open (see <see cref="ChannelOpener.Open"/>).</summary>
        protected void LogNotDetected(string what)
            => SendErrorLog($"{what} was not detected on {Serial} [{HubPort}] Ch:{Channel}. It starts working as soon as it is found.");

        /// <summary>
        /// Opens and closes one channel that can be closed at any time (its mapping is saved or deleted, an editor test borrows
        /// it). Phidget22 crashes the process when a channel is closed while its Open(timeout) runs on another thread, so this
        /// opens without a timeout and does the waiting itself. Safe to call from any thread; the last call wins.
        /// </summary>
        internal sealed class ChannelOpener
        {
            private readonly Phidget22.Phidget _channel;
            private readonly object _sync = new object();   // held to open or close the channel
            private volatile int _generation;               // bumped by Open and Close: whatever ran before is cancelled

            /// <summary>For tests, which have no devices: when set, every open waits for it instead of reaching Phidget22.</summary>
            internal static System.Threading.Tasks.Task HoldOpens;

            /// <summary>
            /// True from the start of <see cref="Close"/> until it is opened again. Close may wait for the channel to attach first:
            /// what it reports then must no longer be sent.
            /// </summary>
            public bool Closed => _closed;
            private volatile bool _closed;

            public ChannelOpener(Phidget22.Phidget channel)
            {
                _channel = channel;
                KeepNativeHandle(channel);
            }

            /// <summary>
            /// Opens the channel (after <paramref name="prepare"/> set its address) and waits for it to attach. True: attached.
            /// False: closed or opened again meanwhile, nothing left to do. Throws a TimeoutException when no device answers
            /// within <paramref name="maxMs"/>: the channel is then closed until its hub comes back (<see cref="NeedsReopen"/>),
            /// or with <paramref name="stayOpen"/> left open, so that it attaches by itself later.
            /// </summary>
            public async System.Threading.Tasks.Task<bool> Open(Action prepare, int maxMs, bool stayOpen = false)
            {
                int mine;
                lock (_sync)
                {
                    mine = ++_generation;
                    _closed = false;
                    SetOpening(_channel, true);
                }
                bool Cancelled() => mine != _generation;
                try
                {
                    var hold = HoldOpens;
                    if (hold != null) await hold;
                    await System.Threading.Tasks.Task.Run(() =>
                    {
                        lock (_sync)
                        {
                            if (Cancelled() || _channel.IsOpen) return;
                            prepare?.Invoke();
                            _sinceOpen.Restart();
                            _channel.Open();
                        }
                    });

                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    while (!Cancelled() && !IsAttached(_channel) && sw.ElapsedMilliseconds < maxMs)
                        await System.Threading.Tasks.Task.Delay(50);
                    lock (_sync)
                    {
                        if (Cancelled()) return false;
                        if (IsAttached(_channel)) return true;
                        if (!stayOpen) _channel.Close();
                    }
                    throw new TimeoutException($"no device answered within {maxMs / 1000} seconds");
                }
                catch (Exception) when (Cancelled())
                {
                    return false;
                }
                catch
                {
                    if (!IsOpenSafe(_channel)) MarkGaveUp(_channel);   // re-opened when its hub comes back
                    throw;
                }
                finally
                {
                    lock (_sync) if (!Cancelled()) SetOpening(_channel, false);
                }
            }

            /// <summary>
            /// How long after its open a channel that has not attached yet may still be about to (see <see cref="Close"/>).
            /// Tests, which have no devices, set it to 0.
            /// </summary>
            internal static int AttachMs = 10000;
            private readonly System.Diagnostics.Stopwatch _sinceOpen = new System.Diagnostics.Stopwatch();

            /// <summary>
            /// Closes the channel on purpose: cancels an open that is still waiting, and nothing re-opens it by itself. Closing one
            /// that is just attaching stalls Phidget22 for up to 5 seconds and can cost it the connection to the hub (every
            /// device on it drops, and some stay unavailable until a restart), so that one is given the time to attach first.
            /// Counted from its open: a hundred missing devices opened together take no longer than one.
            /// </summary>
            public void Close()
            {
                lock (_sync)
                {
                    _generation++;
                    _closed = true;
                    SetOpening(_channel, false);
                    ForgetGaveUp(_channel);
                    if (!_channel.IsOpen) return;
                    while (!IsAttached(_channel) && _sinceOpen.ElapsedMilliseconds < AttachMs)
                        System.Threading.Thread.Sleep(20);
                    _channel.Close();
                }
            }
        }
    }
}
