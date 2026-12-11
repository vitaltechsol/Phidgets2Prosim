using System;
using System.Collections.Generic;
using System.Threading;
using Phidget22;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// A hub that comes back (after losing power, or switched on late) gets the devices whose open gave up re-opened:
    /// the hub watcher reports it, and only channels that gave up (not ones closed on purpose or still opening) re-open.
    /// </summary>
    public class HubReconnectTests : IDisposable
    {
        public void Dispose() => PhidgetDevice.CancelPendingOpens();

        // ── Hub watcher ──────────────────────────────────────────────────────────

        private sealed class Reports
        {
            private readonly List<int[]> _all = new List<int[]>();
            private readonly SemaphoreSlim _signal = new SemaphoreSlim(0);

            public Reports(HubPresenceMonitor m) => m.HubsAppeared += s => { lock (_all) _all.Add(s); _signal.Release(); };

            public int[] Next(int ms = 2000) { Assert.True(_signal.Wait(ms), "no hub report"); lock (_all) return _all[_all.Count - 1]; }
            public void None(int ms = 300) => Assert.False(_signal.Wait(ms), "unexpected hub report");
        }

        [Fact]
        public void A_hub_that_appears_is_reported_once_for_all_its_channels()
        {
            using (var m = new HubPresenceMonitor(settleMs: 50))
            {
                var r = new Reports(m);
                m.OnChannel(111, +1);   // the hub
                m.OnChannel(111, +1);   // a device on one of its ports
                m.OnChannel(111, +1);

                Assert.Equal(new[] { 111 }, r.Next());
                r.None();
                Assert.True(m.IsPresent(111));
            }
        }

        [Fact]
        public void A_hub_that_loses_power_and_comes_back_is_reported_again()
        {
            using (var m = new HubPresenceMonitor(settleMs: 50))
            {
                var r = new Reports(m);
                m.OnChannel(222, +1);
                m.OnChannel(222, +1);
                r.Next();

                m.OnChannel(222, -1);
                m.OnChannel(222, -1);
                Assert.False(m.IsPresent(222));
                r.None();   // going away is not reported

                m.OnChannel(222, +1);
                Assert.Equal(new[] { 222 }, r.Next());
            }
        }

        [Fact]
        public void Hubs_that_come_back_together_are_reported_together()
        {
            using (var m = new HubPresenceMonitor(settleMs: 150))
            {
                var r = new Reports(m);
                m.OnChannel(1, +1);
                m.OnChannel(2, +1);

                var got = r.Next();
                Array.Sort(got);
                Assert.Equal(new[] { 1, 2 }, got);
            }
        }

        [Fact]
        public void A_hub_that_drops_out_again_before_settling_is_not_reported()
        {
            using (var m = new HubPresenceMonitor(settleMs: 100))
            {
                var r = new Reports(m);
                m.OnChannel(333, +1);
                m.OnChannel(333, -1);
                r.None();
            }
        }

        // ── Which channels re-open ───────────────────────────────────────────────

        private sealed class Probe : PhidgetDevice
        {
            public readonly DigitalInput Ch = new DigitalInput();
            public override IEnumerable<Phidget> GetChannels() { yield return Ch; }

            public static void GaveUp(Phidget ch) => MarkGaveUp(ch);
            public static void Opening(Phidget ch, bool on) => SetOpening(ch, on);
            public static void Queued(Phidget ch) => SetQueued(ch);
            public bool Needs => NeedsReopen(Ch);
            public void ClosedOnPurpose() => ForgetGaveUp();
        }

        [Fact]
        public void A_channel_that_never_gave_up_is_not_reopened()
        {
            Assert.False(new Probe().Needs);
        }

        [Fact]
        public void A_channel_that_gave_up_is_reopened()
        {
            var p = new Probe();
            Probe.GaveUp(p.Ch);
            Assert.True(p.Needs);
        }

        [Fact]
        public void A_channel_still_opening_or_queued_is_not_reopened()
        {
            var p = new Probe();
            Probe.GaveUp(p.Ch);
            Probe.Queued(p.Ch);
            Assert.False(p.Needs);

            Probe.Opening(p.Ch, true);   // a new open starts: it no longer counts as given up
            Assert.False(p.Needs);
            Probe.Opening(p.Ch, false);
            Assert.False(p.Needs);
        }

        [Fact]
        public void A_channel_closed_on_purpose_is_not_reopened()
        {
            var p = new Probe();
            Probe.GaveUp(p.Ch);
            p.ClosedOnPurpose();
            Assert.False(p.Needs);
        }

        [Fact]
        public void An_input_that_gave_up_reopens_only_when_its_own_hub_comes_back()
        {
            int serial = Sim.NextSerial();
            var input = Sim.Detached(() => new PhidgetsInput(serial, 0, 3, Sim.Connection, "system.switches.S_TEST", 1, 0));
            var ch = input.GetChannels().GetEnumerator();
            ch.MoveNext();
            Probe.Opening(ch.Current, false);   // the open the constructor started gave up
            Probe.GaveUp(ch.Current);

            Assert.False(input.ReopenMissing(s => s == serial + 1));
            Assert.True(Sim.Detached(() => input.ReopenMissing(s => s == serial)));
            Assert.False(input.ReopenMissing(s => s == serial));   // its open is running again
        }

        [Fact]
        public void A_link_reopens_only_after_a_failed_start_and_not_while_released_for_a_test()
        {
            var cfg = new PhidgetsLinkInst { Serial = Sim.NextSerial(), HubPort = 0, Channel = 0, OutSerial = Sim.NextSerial(), OutHubPort = 1, OutChannel = 0 };
            var link = new PhidgetsLink(cfg);
            Assert.False(link.ReopenMissing(s => true));   // never started

            R.Set(link, "LastError", "Timed out");
            link.Disconnect();                               // editor test holds its channels
            Assert.False(link.ReopenMissing(s => true));
            Assert.False(link.ReopenMissing(s => s == 12345));
        }

        [Fact]
        public void The_service_reopens_nothing_for_an_empty_or_unknown_hub_list()
        {
            var service = new PhidgetsDeviceService(Sim.Connection);
            Assert.Equal(0, service.ReopenMissing(new int[0]).GetAwaiter().GetResult());
            Assert.Equal(0, service.ReopenMissing(new[] { 424242 }).GetAwaiter().GetResult());
        }
    }
}
