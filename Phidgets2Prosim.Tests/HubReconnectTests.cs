using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Phidget22;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// A hub that comes back (after losing power, or switched on late) gets the devices whose open gave up re-opened:
    /// the hub watcher reports it, and only channels that gave up (not ones closed on purpose or still opening) re-open.
    /// </summary>
    public class HubReconnectTests
    {
        // ── Hub watcher ──────────────────────────────────────────────────────────

        private sealed class Reports
        {
            private readonly List<Arrivals> _all = new List<Arrivals>();
            private readonly SemaphoreSlim _signal = new SemaphoreSlim(0);

            public Reports(HubPresenceMonitor m) => m.Appeared += s => { lock (_all) _all.Add(s); _signal.Release(); };

            public Arrivals NextArrivals(int ms = 2000) { Assert.True(_signal.Wait(ms), "no hub report"); lock (_all) return _all[_all.Count - 1]; }
            public int[] Next(int ms = 2000) => NextArrivals(ms).Hubs.OrderBy(s => s).ToArray();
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

        // ── A device that comes back on a port of a hub that stayed ─────────────────

        [Fact]
        public void A_motor_card_powered_back_on_a_hub_that_stayed_is_reported_by_its_port()
        {
            using (var m = new HubPresenceMonitor(settleMs: 50))
            {
                var r = new Reports(m);
                m.OnChannel(444, +1);        // the hub
                m.OnChannel(444, +1, 1);     // an input board on port 1
                r.NextArrivals();

                m.OnChannel(444, +1, 3);     // the motor controller on port 3 gets its power supply: motor channel ...
                m.OnChannel(444, +1, 3);     // ... and its other channels
                var back = r.NextArrivals();
                Assert.Empty(back.Hubs);
                Assert.Equal(new[] { (444, 3) }, back.Ports.ToArray());
                Assert.True(back.Includes(444, 3));
                Assert.False(back.Includes(444, 1));
                Assert.Equal("Hub 444 port 3", back.ToString());
                r.None();
            }
        }

        [Fact]
        public void A_port_that_loses_power_and_comes_back_is_reported_again()
        {
            using (var m = new HubPresenceMonitor(settleMs: 50))
            {
                var r = new Reports(m);
                m.OnChannel(555, +1);
                m.OnChannel(555, +1, 2);
                r.NextArrivals();

                m.OnChannel(555, -1, 2);     // motor supply off: the card goes, the hub stays
                Assert.True(m.IsPresent(555));
                r.None();

                m.OnChannel(555, +1, 2);
                Assert.Equal(new[] { (555, 2) }, r.NextArrivals().Ports.ToArray());
            }
        }

        [Fact]
        public void The_ports_of_a_hub_that_comes_back_are_not_reported_on_their_own()
        {
            using (var m = new HubPresenceMonitor(settleMs: 50))
            {
                var r = new Reports(m);
                m.OnChannel(666, +1, 0);     // a device can attach before the hub's own channel
                m.OnChannel(666, +1);
                m.OnChannel(666, +1, 4);

                var back = r.NextArrivals();
                Assert.Equal(new[] { 666 }, back.Hubs.ToArray());
                Assert.Empty(back.Ports);
                Assert.True(back.Includes(666, 4));   // the whole hub came back: every port counts
            }
        }

        [Fact]
        public void A_port_that_drops_out_again_before_settling_is_not_reported()
        {
            using (var m = new HubPresenceMonitor(settleMs: 100))
            {
                var r = new Reports(m);
                m.OnChannel(777, +1);
                r.NextArrivals();
                m.OnChannel(777, +1, 5);
                m.OnChannel(777, -1, 5);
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

            // Really opens in Phidget22 (other tests hold their opens). The serial matches no device.
            public readonly ChannelOpener Opener;
            public Probe() { Opener = new ChannelOpener(Ch); }
            public System.Threading.Tasks.Task<bool> Open(int maxMs, bool stayOpen = false)
            {
                using (Sim.RealOpens())   // (looked at when the open starts)
                    return Opener.Open(() => { Ch.DeviceSerialNumber = Sim.NextSerial(); Ch.Channel = 0; }, maxMs, stayOpen);
            }
        }

        // ── Opening and closing (closing during a blocking Open(timeout) crashed the whole process) ──────────

        [Fact]
        public async System.Threading.Tasks.Task A_channel_can_be_closed_while_it_is_still_opening()
        {
            var p = new Probe();
            var opens = new List<System.Threading.Tasks.Task<bool>>();
            for (int i = 0; i < 30; i++)
            {
                opens.Add(p.Open(20000));
                if (i % 3 != 0) await System.Threading.Tasks.Task.Delay(i % 7);
                p.Opener.Close();
            }
            Assert.All(await System.Threading.Tasks.Task.WhenAll(opens), attached => Assert.False(attached));
            Assert.False(p.Ch.IsOpen);
            Assert.False(PhidgetDevice.IsOpening(p));
            Assert.False(p.Needs);      // closed on purpose: not re-opened when the hub comes back
        }

        [Fact]
        public async System.Threading.Tasks.Task A_channel_that_may_still_be_attaching_is_given_time_before_it_is_closed()
        {
            // Closing one that is just attaching can cost the connection to its hub
            var p = new Probe();
            int was = PhidgetDevice.ChannelOpener.AttachMs;
            PhidgetDevice.ChannelOpener.AttachMs = 700;
            try
            {
                var open = p.Open(20000);
                System.Threading.SpinWait.SpinUntil(() => p.Ch.IsOpen, 2000);
                var sw = System.Diagnostics.Stopwatch.StartNew();
                p.Opener.Close();
                Assert.InRange(sw.ElapsedMilliseconds, 400, 5000);
                Assert.False(await open);
                Assert.False(p.Ch.IsOpen);
            }
            finally { PhidgetDevice.ChannelOpener.AttachMs = was; }
        }

        [Fact]
        public async System.Threading.Tasks.Task Only_the_last_open_of_a_channel_counts()
        {
            var p = new Probe();
            var first = p.Open(20000);
            var second = p.Open(20000);
            Assert.False(await first);                    // ended by the second one, without closing its channel
            Assert.True(PhidgetDevice.IsOpening(p));
            p.Opener.Close();
            Assert.False(await second);
            Assert.False(PhidgetDevice.IsOpening(p));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async System.Threading.Tasks.Task A_missing_device_is_reported_and_reopened_or_left_open(bool stayOpen)
        {
            var p = new Probe();
            await Assert.ThrowsAsync<TimeoutException>(() => p.Open(200, stayOpen));
            Assert.Equal(stayOpen, p.Ch.IsOpen);
            Assert.Equal(!stayOpen, p.Needs);             // left open, Phidget22 attaches it by itself
            Assert.False(PhidgetDevice.IsOpening(p));
            p.Opener.Close();
            Assert.False(p.Needs);
        }

        [Theory]
        [Trait("Category", "Regression")]
        [InlineData("input")]
        [InlineData("multi")]
        [InlineData("voltage")]
        [InlineData("range")]
        public void An_input_whose_device_is_slow_stays_open_and_attaches_later(string kind)
        {
            // It used to be closed after 20 s and stayed dead while its hub was there all along
            int was = PhidgetDevice.OpenTimeoutMs, serial = Sim.NextSerial();
            PhidgetDevice.OpenTimeoutMs = 300;
            PhidgetDevice d;
            try
            {
                using (Sim.RealOpens())
                    d = Sim.Detached<PhidgetDevice>(() =>
                    {
                        if (kind == "input") return new PhidgetsInput(serial, -1, 0, Sim.Connection, "test");
                        if (kind == "multi") return new PhidgetsMultiInput(serial, -1, new[] { 0, 1 }, Sim.Connection, "test", new Dictionary<string, int>());
                        return new PhidgetsVoltageInput(serial, -1, 0, Sim.Connection, "test", "", new[] { 0.0, 1.0 }, new[] { 0.0, 1.0 },
                            useRange: kind == "range");
                    });
            }
            finally { PhidgetDevice.OpenTimeoutMs = was; }
            var log = new LogCapture(d);

            Assert.True(System.Threading.SpinWait.SpinUntil(() => log.Any("was not detected"), 5000), log.ToString());
            Assert.True(System.Threading.SpinWait.SpinUntil(() => !PhidgetDevice.IsOpening(d), 2000));   // the dashboard shows it as missing
            Assert.True(PhidgetDevice.IsInUse(d));                          // still open: a save leaves it alone
            Assert.False(d.ReopenMissing((s, p) => true));                  // Phidget22 attaches it by itself

            Sim.Detached(() =>
            {
                if (d is PhidgetsInput i) i.Close();
                else if (d is PhidgetsMultiInput m) m.Close();
                else ((PhidgetsVoltageInput)d).Close();
            });
            Assert.False(PhidgetDevice.IsInUse(d));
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

            Assert.False(input.ReopenMissing((s, p) => s == serial + 1));
            Assert.True(Sim.Detached(() => input.ReopenMissing((s, p) => s == serial)));
            Assert.False(input.ReopenMissing((s, p) => s == serial));   // its open is running again
        }

        [Fact]
        public void A_device_that_gave_up_reopens_only_when_its_own_port_comes_back()
        {
            int serial = Sim.NextSerial();
            var input = Sim.Detached(() => new PhidgetsInput(serial, 2, 3, Sim.Connection, "system.switches.S_TEST", 1, 0));
            var ch = input.GetChannels().Single();
            Probe.Opening(ch, false);
            Probe.GaveUp(ch);

            Assert.False(input.ReopenMissing(new Arrivals(null, new[] { (serial, 1) }).Includes));
            Assert.True(Sim.Detached(() => input.ReopenMissing(new Arrivals(null, new[] { (serial, 2) }).Includes)));
        }

        [Fact]
        public void A_motor_that_gave_up_is_not_retried_for_another_port_of_its_hub()
        {
            int serial = Sim.NextSerial();
            var dc = new PhidgetsDCMotor(serial, 3, Sim.Connection);
            var bldc = new PhidgetsBLDCMotor(serial, 4, Sim.Connection, false, 0, "a.b", "a.c", "a.d", 1.0);
            try
            {
                Probe.GaveUp(dc.GetChannels().First());
                Probe.GaveUp(bldc.GetChannels().Single());

                // A card on port 1 of the same hub came back: the dead motors on ports 3 and 4 stay as they are
                // (re-opening them would hold up every other open for 5 s each)
                var other = new Arrivals(null, new[] { (serial, 1) });
                Assert.False(dc.ReopenMissing(other.Includes));
                Assert.False(bldc.ReopenMissing(other.Includes));
            }
            finally { bldc.Dispose(); }
        }

        [Fact]
        public void A_link_reopens_only_after_a_failed_start_and_not_while_released_for_a_test()
        {
            var link = new PhidgetsLink(new PhidgetsLinkInst { Input = "In", Outputs = new System.Collections.Generic.List<string> { "Out" } },
                new PhidgetsInputInst { Serial = Sim.NextSerial(), HubPort = 0, Channel = 0, UserVariable = "In" },
                new PhidgetsOutputInst { Serial = Sim.NextSerial(), HubPort = 1, Channel = 0, UserVariable = "Out" });
            Assert.False(link.ReopenMissing((s, p) => true));   // never started

            R.Set(link, "LastError", "Timed out");
            link.Disconnect();                               // editor test holds its channels
            Assert.False(link.ReopenMissing((s, p) => true));
            Assert.False(link.ReopenMissing((s, p) => s == 12345));
        }

        [Fact]
        public async System.Threading.Tasks.Task The_service_reopens_nothing_for_an_empty_or_unknown_hub_list()
        {
            var service = new PhidgetsDeviceService(Sim.Connection);
            Assert.Equal(0, await service.ReopenMissing(new Arrivals(new int[0])));
            Assert.Equal(0, await service.ReopenMissing(new Arrivals(new[] { 424242 }, new[] { (424243, 2) })));
        }
    }
}
