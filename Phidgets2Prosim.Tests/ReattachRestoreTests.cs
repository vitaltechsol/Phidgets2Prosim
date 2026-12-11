using System;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Phidget22;
using Phidget22.Events;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// A device that comes back after its hub lost power has default settings and its outputs off; Phidget22 re-attaches
    /// the channel but puts nothing back, so the device classes restore it from their Attach handler. There is no hardware
    /// here, so the attach is raised by hand and the write it attempts fails: that failure (logged) is the proof it ran.
    /// </summary>
    public class ReattachRestoreTests : IDisposable
    {
        public void Dispose() => PhidgetDevice.CancelPendingOpens();

        private static void FireAttach(Phidget channel)
        {
            var args = (AttachEventArgs)Activator.CreateInstance(typeof(AttachEventArgs), true);
            typeof(Phidget).GetMethod("OnAttach", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .Invoke(channel, new object[] { args });
        }

        private static bool Restored(LogCapture log)
            => log.All.Any(l => l.IsError && l.Text.Contains("[Reattach]") && l.Text.Contains("could not restore"));

        // ── Outputs ──────────────────────────────────────────────────────────────

        private static Phidget OutputChannel(PhidgetsOutput o) => R.Get<DigitalOutput>(o, "digitalOutput");

        [Fact]
        public void An_output_that_was_never_commanded_writes_nothing_on_attach()
        {
            using (var rig = OutputRig.Indicator())
            {
                FireAttach(OutputChannel(rig.Out));
                Assert.False(Restored(rig.Log));
            }
        }

        [Fact]
        public async Task An_output_writes_its_last_commanded_level_back_on_attach()
        {
            using (var rig = OutputRig.Indicator())
            {
                await rig.Value(2);   // on
                Assert.Equal(1.0, R.Get<double?>(rig.Out, "_commandedDuty"));

                await rig.Value(1);   // dim
                Assert.Equal(rig.Out.ValueDim, R.Get<double?>(rig.Out, "_commandedDuty"));

                FireAttach(OutputChannel(rig.Out));
                Assert.True(Restored(rig.Log));
            }
        }

        [Fact]
        public async Task A_blinking_output_leaves_the_level_to_its_blink_loop_on_attach()
        {
            using (var rig = OutputRig.Indicator())
            {
                await rig.Value(2);
                await rig.Value(4);   // blink fast
                Assert.Null(R.Get<double?>(rig.Out, "_commandedDuty"));

                FireAttach(OutputChannel(rig.Out));
                Assert.False(Restored(rig.Log));
                await rig.Value(0);   // stops the blinker
            }
        }

        [Fact]
        public async Task The_blink_loop_keeps_running_while_the_output_is_not_attached()
        {
            using (var rig = OutputRig.Indicator(configure: o => o.BlinkFastIntervalMs = 10))
            {
                await rig.Value(4);
                var cts = R.Get<System.Threading.CancellationTokenSource>(rig.Out, "blinkCancellation");
                await Task.Delay(100);   // several ticks with no hardware: it used to stop on the first failed write

                Assert.DoesNotContain(rig.Log.All, l => l.Text.Contains("Blink stopped"));
                Assert.Same(cts, R.Get<System.Threading.CancellationTokenSource>(rig.Out, "blinkCancellation"));
                await rig.Value(0);
            }
        }

        // ── Other devices ────────────────────────────────────────────────────────

        [Fact]
        public void A_voltage_input_restores_its_rate_and_sensitivity_on_attach()
        {
            var vi = Sim.Detached(() => new PhidgetsVoltageInput(Sim.NextSerial(), 0, 0, Sim.Connection,
                "system.analog.A_TEST", "", new[] { 0.0, 1.0 }, new[] { 0.0, 1.0 }));
            var log = new LogCapture(vi);

            FireAttach(vi.GetChannels().Single());
            Assert.True(Restored(log));
        }

        [Fact]
        public void A_dc_motor_restores_its_settings_on_attach()
        {
            var m = new PhidgetsDCMotor(Sim.NextSerial(), 0, Sim.Connection);
            var log = new LogCapture(m);

            FireAttach(m.GetChannels().First());
            Assert.True(Restored(log));
        }

        [Fact]
        public void A_bldc_motor_restores_its_settings_on_attach()
        {
            var m = new PhidgetsBLDCMotor(Sim.NextSerial(), 0, Sim.Connection, false, 0, "a.b", "a.c", "a.d", 1.0);
            try
            {
                var log = new LogCapture(m);
                FireAttach(m.GetChannels().Single());
                Assert.True(Restored(log));
            }
            finally { m.Dispose(); }
        }

        [Fact]
        public void An_encoder_restores_its_change_trigger_on_attach()
        {
            var e = new PhidgetsEncoder(Sim.NextSerial(), 0, 0, "system.encoders.E_TEST", Sim.Connection, openNow: false);
            var log = new LogCapture(e);

            FireAttach(e.GetChannels().Single());
            Assert.True(Restored(log));
        }

        [Fact]
        public void A_restore_runs_on_every_attach_and_never_throws_into_phidget22()
        {
            var m = new PhidgetsDCMotor(Sim.NextSerial(), 0, Sim.Connection);
            var log = new LogCapture(m);
            var ch = m.GetChannels().First();

            FireAttach(ch);
            FireAttach(ch);   // the hub lost power again
            Assert.Equal(2, log.All.Count(l => l.IsError && l.Text.Contains("[Reattach]")));
        }
    }
}
