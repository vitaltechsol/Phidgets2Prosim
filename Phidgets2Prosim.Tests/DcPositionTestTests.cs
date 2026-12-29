using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// The DC motor position test: the chase loop follows a slider on the output points' scale using the position
    /// sensor, holds still until the sensor reported, and takes tuning changes while it runs.
    /// </summary>
    public class DcPositionTestTests
    {
        private static RecordingMotor WithSensor(MotorTuningOptions o = null)
        {
            var m = new RecordingMotor(o ?? new MotorTuningOptions { TickMs = 5, Kp = 2.0 });
            m.VoltageInput = Sim.Detached(() => new PhidgetsVoltageInput(Sim.NextSerial(), -1, 0, Sim.Connection, "", "",
                new[] { 0.0, 1.0 }, new[] { 0.0, 17.0 }, InterpolationMode.Linear));
            return m;
        }

        [Fact]
        public async Task It_holds_still_until_the_sensor_reported()
        {
            var m = WithSensor();
            await m.InitializeAsync();
            try
            {
                await m.OnTargetMoving(10);
                await Task.Delay(100);
                Assert.DoesNotContain(m.Commands, v => v != 0);
                Assert.Null(m.Position);

                R.Call(m.VoltageInput, "UpdateValue", 2.0 / 17);   // position 2 on the 0–17 scale
                Assert.True(m.WaitFor(c => c.Any(v => v > 0)), "never moved towards the target");
                Assert.Equal(2.0, m.Position.Value, 6);
            }
            finally { m.Dispose(); }
        }

        // A sensor whose device never answers, so that closing it takes `attachMs`
        private static PhidgetsVoltageInput DeadSensor()
        {
            using (Sim.RealOpens())
            {
                var s = Sim.Detached(() => new PhidgetsVoltageInput(Sim.NextSerial(), -1, 0, Sim.Connection, "", "",
                    new[] { 0.0, 1.0 }, new[] { 0.0, 17.0 }, InterpolationMode.Linear));
                Assert.True(System.Threading.SpinWait.SpinUntil(() => ((Phidget22.Phidget)s.GetChannels().Single()).IsOpen, 3000));
                return s;
            }
        }

        [Fact]
        [Trait("Category", "Regression")]
        public async Task The_motor_stops_before_its_sensor_is_closed()
        {
            // The loop kept driving the motor while Dispose waited for the sensor to close
            int was = PhidgetDevice.ChannelOpener.AttachMs;
            var m = new RecordingMotor(new MotorTuningOptions { TickMs = 5, Kp = 2.0 }) { VoltageInput = DeadSensor() };
            PhidgetDevice.ChannelOpener.AttachMs = 6000;
            try
            {
                await m.InitializeAsync();
                R.Call(m.VoltageInput, "UpdateValue", 0.0);
                await m.OnTargetMoving(17);
                Assert.True(m.WaitFor(c => c.Any(v => v > 0)), "never moved");

                var closing = Task.Run(() => m.Dispose());
                Assert.True(m.WaitFor(c => c.Last() == 0, 1000), "still driving: " + m.Last);
                Assert.False(closing.IsCompleted);           // the sensor is still being closed
                PhidgetDevice.ChannelOpener.AttachMs = 0;
                Assert.Same(closing, await Task.WhenAny(closing, Task.Delay(8000)));
            }
            finally { PhidgetDevice.ChannelOpener.AttachMs = was; }
        }

        [Fact]
        [Trait("Category", "Regression")]
        public void Stopping_the_test_does_not_wait_for_a_sensor_that_does_not_answer()
        {
            int was = PhidgetDevice.ChannelOpener.AttachMs;
            var sensor = DeadSensor();
            VoltageCurveUITests.WithForm(form =>
            {
                PhidgetDevice.ChannelOpener.AttachMs = 6000;
                try
                {
                    var motor = new PhidgetsDCMotor(Sim.NextSerial(), 0, Sim.Connection) { VoltageInput = sensor };
                    var order = new System.Collections.Generic.List<string>();
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    R.Call(form, "EndDcPositionTest", motor, sensor);
                    R.Call(form, "QueueDcCleanup", new Action(() => order.Add(PhidgetDevice.IsInUse(sensor) ? "too early" : "sensor closed")));
                    Assert.InRange(sw.ElapsedMilliseconds, 0, 1000);
                    Assert.True(PhidgetDevice.IsInUse(sensor));

                    PhidgetDevice.ChannelOpener.AttachMs = 0;
                    Assert.True(R.Get<Task>(form, "_dcTestCleanup").Wait(8000));
                    Assert.Equal(new[] { "sensor closed" }, order);   // only then the running motor gets its channels back
                }
                finally { PhidgetDevice.ChannelOpener.AttachMs = was; }
            });
        }

        // The settings of a real elevator trim indicator
        private static RecordingMotor TrimIndicator()
        {
            var m = new RecordingMotor(new MotorTuningOptions
            {
                MaxVelocity = 0.45, MinVelocity = 0.12, VelocityBand = 0.6, CurveGamma = 0.2, DeadbandEnter = 0.1, DeadbandExit = 0.08,
                MaxVelStepPerTick = 0.1, Kp = 0.6, Ki = 0.12, IOnBand = 0.5, IntegralLimit = 0.04, PositionFilterAlpha = 0.85, TickMs = 15,
                SetpointSlewPerTick = 0.012,
            });
            m.VoltageInput = Sim.Detached(() => new PhidgetsVoltageInput(Sim.NextSerial(), -1, 0, Sim.Connection, "", "",
                new[] { 0.164, 0.292, 0.411, 0.55, 0.616 }, new[] { 0.0, 5, 10, 15, 17 }, InterpolationMode.Linear));
            return m;
        }

        [Fact]
        [Trait("Category", "Regression")]
        public async Task A_target_that_came_before_the_motor_was_attached_is_followed_once_it_is()
        {
            // ProSim sends the target when it connects; the motors open last, seconds later. The loop took the velocity it had
            // "sent" meanwhile for the motor's, and never sent it again.
            var m = TrimIndicator();
            m.Attached = false;
            await m.InitializeAsync();
            try
            {
                R.Call(m.VoltageInput, "UpdateValue", 0.411);   // position 10
                await m.OnTargetMoving(5);
                await Task.Delay(400);
                Assert.Empty(m.Commands);

                m.Attached = true;
                Assert.True(m.WaitFor(c => c.Any(v => v < 0)), "never moved towards the target");
                Assert.True(m.Commands.First(v => v != 0) > -0.2, "it should start gently: " + m.Commands.First(v => v != 0));

                m.Attached = false;                             // power lost, or borrowed by an editor test
                await Task.Delay(100);
                m.ClearCommands();
                m.Attached = true;
                Assert.True(m.WaitFor(c => c.Any(v => v < 0)), "did not move again after it came back");
            }
            finally { m.Dispose(); }
        }

        [Fact]
        [Trait("Category", "Regression")]
        public async Task A_loop_that_ended_does_not_leave_its_velocity_to_the_next()
        {
            var m = TrimIndicator();
            await m.InitializeAsync();
            try
            {
                R.Call(m.VoltageInput, "UpdateValue", 0.411);
                await m.OnTargetMoving(5);
                Assert.True(m.WaitFor(c => c.Any(v => v <= -0.44)), "never got to full speed");
                m.StopMoving();
                Assert.True(m.WaitFor(c => c.Last() == 0));
                Assert.True(System.Threading.SpinWait.SpinUntil(() => !R.Get<bool>(m, "_loopRunning"), 2000));
                m.ClearCommands();
                await m.OnTargetMoving(4);
                Assert.True(m.WaitFor(c => c.Any(v => v < 0)), "the new target was not followed");
            }
            finally { m.Dispose(); }
        }

        [Fact]
        public async Task A_first_reading_equal_to_the_start_value_still_counts()
        {
            var m = WithSensor();
            await m.InitializeAsync();
            try
            {
                R.Call(m.VoltageInput, "UpdateValue", 0.0);   // scaled 0: no change event (ScaledValue starts at 0)
                Assert.Equal(0.0, m.Position);
            }
            finally { m.Dispose(); }
        }

        [Fact]
        public async Task Tuning_changes_apply_while_the_loop_runs()
        {
            var m = WithSensor(new MotorTuningOptions { TickMs = 5, Kp = 2.0, MaxVelocity = 0.9, MinVelocity = 0.1 });
            await m.InitializeAsync();
            try
            {
                R.Call(m.VoltageInput, "UpdateValue", 0.0);
                await m.OnTargetMoving(17);
                Assert.True(m.WaitFor(c => c.Any(v => v > 0.85)), "never got near 0.9");

                m.SetTuning(new MotorTuningOptions { TickMs = 5, Kp = 2.0, MaxVelocity = 0.3, MinVelocity = 0.1 });
                m.ClearCommands();
                // (a command is only sent when it changes: it slews down from 0.9 and settles at the new cap)
                Assert.True(m.WaitFor(c => c.Count > 0 && Math.Abs(c.Last() - 0.3) < 1e-9), "did not settle at 0.3: " + string.Join(",", m.Commands));
                await Task.Delay(50);
                Assert.Equal(0.3, m.Last, 9);
            }
            finally { m.Dispose(); }
        }

        [Fact]
        public void SetTuning_puts_a_cleared_setting_back_to_its_default()
        {
            var m = new RecordingMotor(new MotorTuningOptions { Kp = 0.9, MaxVelocity = 0.2 });
            m.SetTuning(new MotorTuningOptions { Kp = 0.3 });
            Assert.Equal(0.3, m.Tuning.Kp);
            Assert.Equal(MotorBase.DefaultTuning.MaxVelocity, m.Tuning.MaxVelocity);

            m.SetTuning(null);
            Assert.Equal(MotorBase.DefaultTuning.Kp, m.Tuning.Kp);
        }

        [Theory]
        [InlineData(17, 0.1)]
        [InlineData(1, 0.01)]
        [InlineData(255, 1)]
        [InlineData(1000, 10)]
        public void The_target_slider_step_suits_the_scale(double span, double step)
        {
            Assert.Equal(step, Form1.NiceStep(span), 9);
        }
    }
}
