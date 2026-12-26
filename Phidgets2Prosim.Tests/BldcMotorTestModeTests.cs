using System;
using ProSimSDK;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// The BL DC motor editor test: a slider stands in for the target ref, the position still comes from ProSim, and the
    /// settings on screen apply to the running control loop straight away.
    /// </summary>
    public class BldcMotorTestModeTests
    {
        // A test instance as the editor makes it: no turn-on or target ref, the control loop ticked by hand
        private static PhidgetsBLDCMotor NewTestMotor(MotorTuningOptions opts = null, bool reversed = false, int offset = 0)
        {
            // a ref name of its own: refs are shared, so another test's position pushed to "A_TEST" would be read back here
            int serial = Sim.NextSerial();
            var m = new PhidgetsBLDCMotor(serial, 0, Sim.Connection, reversed, offset, null, "system.analog.A_TEST_" + serial, null, 0.8, opts);
            Assert.Null(m.StartupError);
            R.Get<System.Timers.Timer>(m, "_loop").Stop();
            return m;
        }

        private static void Position(PhidgetsBLDCMotor m, double value) => Sim.Push(R.Get<DataRef>(m, "_drCurrent"), value);

        private static void Tick(PhidgetsBLDCMotor m, int n = 20)
        {
            for (int i = 0; i < n; i++) R.Call(m, "ControlTick", null, null);
        }

        [Fact]
        public void It_holds_still_until_the_slider_moved()
        {
            using (var m = NewTestMotor())
            {
                m.BeginTest();
                Position(m, 100);
                Tick(m);
                Assert.Equal(0, m.Velocity);
                Assert.Equal(100, m.Position);
            }
        }

        [Fact]
        public void It_holds_still_without_a_position_from_prosim()
        {
            using (var m = NewTestMotor())
            {
                m.BeginTest();
                m.SetTestTarget(200);
                Tick(m);
                Assert.Equal(0, m.Velocity);
                Assert.Null(m.Position);
            }
        }

        [Fact]
        public void It_follows_the_slider()
        {
            using (var m = NewTestMotor())
            {
                m.BeginTest();
                Position(m, 100);
                m.SetTestTarget(200);
                Tick(m);
                Assert.True(m.Velocity > 0);

                m.SetTestTarget(0);
                Tick(m, 100);
                Assert.True(m.Velocity < 0);
            }
        }

        [Fact]
        public void The_position_filter_starts_from_the_first_reading()
        {
            using (var m = NewTestMotor())
            {
                m.BeginTest();
                Position(m, 180);
                m.SetTestTarget(180);
                Tick(m);
                Assert.Equal(0, m.Velocity);   // not a big error towards 0 for the first ticks
            }
        }

        [Fact]
        public void Direction_and_offset_apply_while_it_runs()
        {
            using (var m = NewTestMotor())
            {
                m.BeginTest();
                Position(m, 100);
                m.SetTestTarget(200);
                m.Reversed = true;
                Tick(m);
                Assert.True(m.Velocity < 0);

                m.Reversed = false;
                m.Offset = 100;           // 200 - 100 = where it is
                Tick(m, 200);
                Assert.Equal(0, m.Velocity);
            }
        }

        [Fact]
        public void Tuning_applies_live_and_an_empty_field_goes_back_to_the_default()
        {
            using (var m = NewTestMotor(new MotorTuningOptions { MaxVelocity = 0.5, TickMs = 40 }))
            {
                Assert.Equal(0.5, m.MaxVelocity);
                Assert.Equal(40, R.Get<System.Timers.Timer>(m, "_loop").Interval);

                m.ApplyTuning(new MotorTuningOptions { Kp = 0.01, TickMs = 10 });
                Assert.Equal(0.70, m.MaxVelocity);   // cleared: built-in default
                Assert.Equal(0.01, m.Kp);
                Assert.Equal(10, R.Get<System.Timers.Timer>(m, "_loop").Interval);

                m.ApplyTuning(null);
                Assert.Equal(0.0, m.Kp);
                Assert.Equal(20, m.TickMs);
            }
        }

        [Fact]
        public void A_faster_speed_step_reaches_speed_sooner()
        {
            double After(MotorTuningOptions o)
            {
                using (var m = NewTestMotor(o))
                {
                    m.BeginTest();
                    Position(m, 0);
                    m.SetTestTarget(254);
                    Tick(m, 5);
                    return m.Velocity;
                }
            }
            Assert.True(After(new MotorTuningOptions { MaxVelStepPerTick = 0.05 }) > After(null));
        }

        [Fact]
        public void A_running_motor_lends_its_channel_and_is_not_reopened_meanwhile()
        {
            using (var m = NewTestMotor())
            {
                m.Release();
                Assert.True(R.Get<bool>(m, "_released"));
                Assert.False(m.ReopenMissing((s, p) => true));
                Tick(m);   // its loop does nothing while released
                Assert.Equal(0, m.Velocity);
            }
        }
    }
}
