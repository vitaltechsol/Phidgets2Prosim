using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// The "[▶ Test] status" row shared by the motor editors: what the opening did is undone in reverse when the test
    /// stops, when the opening fails, and when it is stopped while still connecting.
    /// </summary>
    public class LiveTestTests
    {
        private static (LiveTest Test, Label Status, ModernButton Button) Make()
        {
            var b = new ModernButton();
            var l = new Label();
            return (new LiveTest(b, l), l, b);
        }

        [Fact]
        public async Task Stopping_undoes_in_reverse_order()
        {
            var (t, status, button) = Make();
            var done = new List<string>();
            await t.StartAsync(undo =>
            {
                undo(() => done.Add("give the channel back"));
                undo(() => done.Add("close the test motor"));
                return Task.CompletedTask;
            });
            Assert.True(t.Running);
            Assert.Contains("Stop", button.Text);

            t.Stop();
            Assert.False(t.Running);
            Assert.Equal(new[] { "close the test motor", "give the channel back" }, done);
            Assert.Equal("Stopped", status.Text);
            Assert.Contains("Test", button.Text);
        }

        [Fact]
        [Trait("Category", "Regression")]
        public async Task Hiding_the_page_around_the_editor_stops_the_test()
        {
            // WinForms does not raise VisibleChanged on a control when one of its parents is hidden
            var (t, _, _) = Make();
            using (var form = new Form())
            using (var page = new Panel())
            using (var editor = new Panel())
            {
                page.Controls.Add(editor);
                t.StopWhenHidden(form, editor, page);
                await t.StartAsync(undo => Task.CompletedTask);
                Assert.True(t.Running);

                page.Visible = false;
                Assert.False(t.Running);
            }
        }

        [Fact]
        public async Task A_failed_opening_undoes_what_it_did_and_says_why()
        {
            var (t, status, button) = Make();
            var done = new List<string>();
            await t.StartAsync(undo =>
            {
                undo(() => done.Add("give the channel back"));
                throw new Exception("the motor did not answer");
            });
            Assert.False(t.Running);
            Assert.Equal(new[] { "give the channel back" }, done);
            Assert.Equal("Could not open motor: the motor did not answer", status.Text);
            Assert.True(button.Enabled);
        }

        [Fact]
        public async Task Stopped_while_connecting_it_undoes_and_does_not_run()
        {
            var (t, status, _) = Make();
            var opening = new TaskCompletionSource<bool>();
            var done = new List<string>();
            var start = t.StartAsync(async undo =>
            {
                undo(() => done.Add("close the test motor"));
                await opening.Task;
            });
            Assert.True(t.Busy);
            Assert.Equal("Connecting…", status.Text);

            Assert.False(t.Cancelled);
            t.Stop();                    // switched to another page
            Assert.True(t.Cancelled);    // the opening step can see it
            opening.SetResult(true);     // the motor answers afterwards
            await start;

            Assert.False(t.Running);
            Assert.Equal(new[] { "close the test motor" }, done);
            Assert.Equal("Stopped", status.Text);
        }

        [Fact]
        public async Task A_second_start_while_busy_is_ignored()
        {
            var (t, _, _) = Make();
            int opened = 0;
            await t.StartAsync(u => { opened++; return Task.CompletedTask; });
            await t.StartAsync(u => { opened++; return Task.CompletedTask; });
            Assert.Equal(1, opened);
            t.Stop();
        }
    }

    public class StatusFingerprintTests
    {
        private static StatusSnapshot Snap(Health h, string problem = null)
        {
            var s = new StatusSnapshot { Overall = h, Headline = "x", Total = 2, Running = 1 };
            var hub = new HubStatus { Serial = 1, Name = "hub", Health = h };
            if (problem != null) hub.Problems.Add(new DeviceLine { Category = "Inputs", Name = problem, HubPort = 1, Health = Health.Failed });
            s.Hubs.Add(hub);
            return s;
        }

        [Fact]
        public void Snapshots_that_look_the_same_have_the_same_fingerprint()
        {
            Assert.Equal(Snap(Health.Ok).Fingerprint(), Snap(Health.Ok).Fingerprint());
            Assert.NotEqual(Snap(Health.Ok).Fingerprint(), Snap(Health.Failed).Fingerprint());
            Assert.NotEqual(Snap(Health.Failed, "S_A").Fingerprint(), Snap(Health.Failed, "S_B").Fingerprint());
        }
    }

    /// <summary>
    /// The ProSim SDK cannot unregister a DataRef: Dispose() only drops it from the SDK's table while ProSim keeps sending
    /// its updates, and the next one threw KeyNotFoundException on the SDK's own thread, ending the app. Refs are therefore
    /// shared and never disposed; a device that is done with one only unhooks its handlers.
    /// </summary>
    public class ProSimRefReleaseTests
    {
        // (checks this ref's own registration: other tests register refs on the same connection in parallel)
        private static bool Registered(ProSimSDK.DataRef d)
        {
            var refs = R.Get<System.Collections.IDictionary>(Sim.Connection, "_dataRefs");
            lock (refs) return refs.Contains(R.Get<int>(d, "channel"));
        }

        // What the SDK's thread does when ProSim sends a value for `d`: queue it, then process the queue
        private static void DeliverUpdate(ProSimSDK.DataRef d, object value)
        {
            var queue = R.Get<Queue<Dictionary<int, object>>>(Sim.Connection, "_dataRefUpdates");
            lock (queue) queue.Enqueue(new Dictionary<int, object> { { R.Get<int>(d, "channel"), value } });
            R.Call(Sim.Connection, "processDataRefUpdates");
        }

        [Fact]
        public void An_update_for_a_ref_a_closed_device_used_is_still_handled()
        {
            var vi = Sim.Detached(() => new PhidgetsVoltageInput(Sim.NextSerial(), -1, 0, Sim.Connection, "system.analog.A_CRASH", "",
                new[] { 0.0, 1.0 }, new[] { 0.0, 10.0 }, InterpolationMode.Linear));
            var d = R.Get<ProSimSDK.DataRef>(vi, "_dataRef");
            vi.Dispose();

            Assert.True(Registered(d));
            var ex = Record.Exception(() => DeliverUpdate(d, 5));   // threw KeyNotFoundException when the ref was disposed
            Assert.Null(ex);
        }

        [Fact]
        public void Devices_on_the_same_DataRef_share_one_registration()
        {
            Func<PhidgetsVoltageInput> make = () => Sim.Detached(() => new PhidgetsVoltageInput(Sim.NextSerial(), -1, 0, Sim.Connection,
                "system.analog.A_SHARED", "", new[] { 0.0, 1.0 }, new[] { 0.0, 10.0 }, InterpolationMode.Linear));
            var first = make();
            var d = R.Get<ProSimSDK.DataRef>(first, "_dataRef");
            first.Dispose();
            var second = make();                                   // e.g. the same input after a reload
            Assert.Same(d, R.Get<ProSimSDK.DataRef>(second, "_dataRef"));
            second.Dispose();
        }

        [Fact]
        public void A_disposed_bldc_motor_unhooks_from_its_refs_but_leaves_them_registered()
        {
            var m = new PhidgetsBLDCMotor(Sim.NextSerial(), 0, Sim.Connection, false, 0, "a.on", "a.cur", "a.tgt", 0.8, null, "a.on2");
            var current = R.Get<ProSimSDK.DataRef>(m, "_drCurrent");
            Assert.True(Registered(current));
            Assert.NotNull(R.Get<Delegate>(current, "onDataChange"));
            Assert.Equal(4, R.Get<List<Action>>(m, "_release").Count);   // one per ref

            m.Dispose();
            Assert.True(Registered(current));
            Assert.Null(R.Get<Delegate>(current, "onDataChange"));     // no handler left: the old motor no longer reacts
            Assert.Empty(R.Get<List<Action>>(m, "_release"));
            Assert.Null(Record.Exception(() => DeliverUpdate(current, 3.0)));
        }
    }
}
