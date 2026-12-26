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
