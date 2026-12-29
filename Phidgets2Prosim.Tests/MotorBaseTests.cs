using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>A MotorBase with no hardware: records every velocity command the control loop sends.</summary>
    internal sealed class RecordingMotor : MotorBase
    {
        private readonly List<(double v, long ms)> _commands = new List<(double, long)>();
        private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

        public RecordingMotor(MotorTuningOptions options = null) : base(options) { }

        /// <summary>False: like a real motor that is not attached, it gets nothing.</summary>
        public volatile bool Attached = true;
        protected override bool CanDrive => Attached;

        public override void ApplyVelocity(double velocity)
        {
            if (!Attached) return;
            lock (_commands) _commands.Add((velocity, _clock.ElapsedMilliseconds));
        }

        public List<double> Commands { get { lock (_commands) return _commands.Select(c => c.v).ToList(); } }
        public double Last { get { lock (_commands) return _commands.Count == 0 ? double.NaN : _commands[_commands.Count - 1].v; } }
        public void ClearCommands() { lock (_commands) _commands.Clear(); }

        /// <summary>Sets the measured (smoothed) position the loop chases.</summary>
        public void SetPosition(double p) { R.Set(this, "_smoothedRatio", p); }

        public bool WaitFor(Func<List<double>, bool> cond, int ms = 2000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms) { if (cond(Commands)) return true; Thread.Sleep(5); }
            return cond(Commands);
        }
    }

    /// <summary>MotorBase: the position-chasing control loop shared by the DC-motor instances (and the trim wheel).</summary>
    public class MotorBaseTests
    {
        [Fact]
        [Trait("Category", "Regression")]
        public async System.Threading.Tasks.Task Stopped_for_exit_it_stays_stopped_whatever_ProSim_sends()
        {
            var m = Fast();
            await m.OnTargetMoving(1);
            Assert.True(m.WaitFor(c => c.Any(v => v > 0)), "never moved");

            m.StopForExit();
            Assert.True(m.WaitFor(c => c.Last() == 0));
            await System.Threading.Tasks.Task.Delay(50);    // the loop has ended
            m.ClearCommands();
            await m.OnTargetMoving(5);
            await System.Threading.Tasks.Task.Delay(100);
            Assert.DoesNotContain(m.Commands, v => v != 0);
        }

        private static RecordingMotor Fast(Action<MotorTuningOptions> tune = null)
        {
            // Kp is high so the PID term (Kp * error) is what sets the speed; with the 0.05 default a 1.0 error only asks for
            // 0.05 and the MinVelocity floor decides everything.
            var o = new MotorTuningOptions { TickMs = 5, Kp = 2.0 };
            tune?.Invoke(o);
            return new RecordingMotor(o);
        }

        // ── Tuning ────────────────────────────────────────────────────────────

        [Fact]
        public void Default_tuning_values()
        {
            var m = new RecordingMotor();
            var t = m.Tuning;
            Assert.Equal(0.7, t.MaxVelocity);
            Assert.Equal(0.4, t.MinVelocity);
            Assert.Equal(0.5, t.VelocityBand);
            Assert.Equal(1.0, t.CurveGamma);
            Assert.Equal(0.01, t.DeadbandEnter);
            Assert.Equal(0.015, t.DeadbandExit);
            Assert.Equal(0.20, t.MaxVelStepPerTick);
            Assert.Equal(0.05, t.Kp);
            Assert.Equal(0.0, t.Ki);
            Assert.Equal(0.0, t.Kd);
            Assert.Equal(0.10, t.IOnBand);
            Assert.Equal(0.5, t.IntegralLimit);
            Assert.Equal(20, t.TickMs);
            Assert.Equal(0.15, t.PositionFilterAlpha);
            Assert.Equal(0.10, t.SetpointSlewPerTick);
            Assert.Equal(100.0, m.Acceleration);
        }

        [Fact]
        public void Options_override_only_the_values_that_are_set()
        {
            var m = new RecordingMotor(new MotorTuningOptions { MaxVelocity = 0.9, Kp = 0.6, TickMs = 15, SetpointSlewPerTick = 0.012 });
            Assert.Equal(0.9, m.Tuning.MaxVelocity);
            Assert.Equal(0.6, m.Tuning.Kp);
            Assert.Equal(15, m.Tuning.TickMs);
            Assert.Equal(0.012, m.Tuning.SetpointSlewPerTick);
            Assert.Equal(0.4, m.Tuning.MinVelocity);           // untouched default
            Assert.Equal(0.015, m.Tuning.DeadbandExit);
        }

        [Fact]
        public void Every_tuning_option_is_applied()
        {
            var m = new RecordingMotor(new MotorTuningOptions
            {
                MaxVelocity = 0.11, MinVelocity = 0.12, VelocityBand = 0.13, CurveGamma = 0.14, DeadbandEnter = 0.15,
                DeadbandExit = 0.16, MaxVelStepPerTick = 0.17, Kp = 0.18, Ki = 0.19, Kd = 0.21, IOnBand = 0.22,
                IntegralLimit = 0.23, PositionFilterAlpha = 0.24, TickMs = 25, SetpointSlewPerTick = 0.26,
            });
            var t = m.Tuning;
            Assert.Equal(new[] { 0.11, 0.12, 0.13, 0.14, 0.15, 0.16, 0.17, 0.18, 0.19, 0.21, 0.22, 0.23, 0.24, 0.26 },
                new[] { t.MaxVelocity, t.MinVelocity, t.VelocityBand, t.CurveGamma, t.DeadbandEnter, t.DeadbandExit, t.MaxVelStepPerTick,
                        t.Kp, t.Ki, t.Kd, t.IOnBand, t.IntegralLimit, t.PositionFilterAlpha, t.SetpointSlewPerTick }.Select(d => d.Value));
            Assert.Equal(25, t.TickMs);
        }

        [Fact]
        public void Tuning_objects_are_not_shared_between_motors()
        {
            var a = new RecordingMotor(new MotorTuningOptions { MaxVelocity = 0.2 });
            var b = new RecordingMotor();
            Assert.Equal(0.7, b.Tuning.MaxVelocity);
            Assert.NotSame(a.Tuning, b.Tuning);
        }

        // ── Position feedback ─────────────────────────────────────────────────

        [Fact]
        public async Task Position_feedback_from_the_paired_voltage_input_is_low_pass_filtered()
        {
            var m = Fast(o => o.PositionFilterAlpha = 0.5);
            m.VoltageInput = Sim.Detached(() => new PhidgetsVoltageInput(Sim.NextSerial(), -1, 0, Sim.Connection, "", "",
                new[] { 0.0, 1.0 }, new[] { 0.0, 10.0 }, InterpolationMode.Linear));
            await m.InitializeAsync();

            R.Call(m.VoltageInput, "UpdateValue", 1.0);      // scaled 10: the filter starts from the first reading
            Assert.Equal(10.0, R.Get<double>(m, "_smoothedRatio"), 9);
            R.Call(m.VoltageInput, "UpdateValue", 1.0);      // same value: no change event -> no further smoothing
            Assert.Equal(10.0, R.Get<double>(m, "_smoothedRatio"), 9);
            R.Call(m.VoltageInput, "UpdateValue", 0.5);      // scaled 5 -> 10 + 0.5*(5-10)
            R.Call(m.VoltageInput, "UpdateValue", 0.0);      // scaled 0 -> 7.5 + 0.5*(0-7.5)
            Assert.Equal(3.75, R.Get<double>(m, "_smoothedRatio"), 9);
            Assert.Equal(0.0, R.Get<double>(m, "_rawRatio"), 9);
        }

        // ── Control loop ──────────────────────────────────────────────────────

        [Fact]
        public async Task A_target_above_the_position_drives_forward_and_never_exceeds_MaxVelocity()
        {
            var m = Fast(o => { o.MaxVelocity = 0.5; o.MinVelocity = 0.1; });
            m.SetPosition(0);
            await m.OnTargetMoving(1.0);

            Assert.True(m.WaitFor(c => c.Any(v => Math.Abs(v - 0.5) < 1e-9)), "never reached the 0.5 cap: " + string.Join(",", m.Commands));
            await Task.Delay(100);                       // keep running at the cap for a while
            var beforeStop = m.Commands;
            m.Dispose();

            var moving = beforeStop.Where(v => Math.Abs(v) > 1e-9).ToList();
            Assert.All(moving, v => Assert.InRange(v, 0.1 - 1e-9, 0.5 + 1e-9));
        }

        [Fact]
        public async Task A_target_below_the_position_drives_backward()
        {
            var m = Fast(o => { o.MaxVelocity = 0.5; o.MinVelocity = 0.1; });
            m.SetPosition(1.0);
            await m.OnTargetMoving(0.0);

            Assert.True(m.WaitFor(c => c.Any(v => v != 0)));
            m.Dispose();

            Assert.All(m.Commands.Where(v => v != 0), v => Assert.True(v < 0));
        }

        [Fact]
        public async Task The_first_move_starts_at_MinVelocity_to_overcome_static_friction()
        {
            var m = Fast(o => { o.MaxVelocity = 0.7; o.MinVelocity = 0.4; });
            m.SetPosition(0);
            await m.OnTargetMoving(1.0);

            Assert.True(m.WaitFor(c => c.Any(v => v != 0)));
            m.Dispose();

            Assert.Equal(0.4, m.Commands.First(v => v != 0), 9);
        }

        [Fact]
        public async Task Speed_changes_are_slew_limited_per_tick()
        {
            var m = Fast(o => { o.MaxVelocity = 0.9; o.MinVelocity = 0.05; o.MaxVelStepPerTick = 0.1; });
            m.SetPosition(0);
            await m.OnTargetMoving(5.0);

            Assert.True(m.WaitFor(c => c.Any(v => v > 0.89)), "never reached the cap: " + string.Join(",", m.Commands));
            var c2 = m.Commands;                          // before Dispose, which sends a final stop
            m.Dispose();

            Assert.True(c2.Count >= 5);
            for (int i = 1; i < c2.Count; i++)
                Assert.True(Math.Abs(c2[i] - c2[i - 1]) <= 0.1 + 1e-9, $"step {c2[i - 1]} -> {c2[i]}");
        }

        [Fact]
        public async Task Reaching_the_target_stops_the_motor_and_it_stays_stopped()
        {
            var m = Fast();
            m.SetPosition(0);
            await m.OnTargetMoving(0.5);
            Assert.True(m.WaitFor(c => c.Any(v => v != 0)));

            m.SetPosition(0.5);                                       // the feedback now reports the target position

            Assert.True(m.WaitFor(c => c.Count > 0 && c.Last() == 0));
            m.ClearCommands();
            await Task.Delay(150);
            m.Dispose();
            Assert.DoesNotContain(m.Commands.Take(m.Commands.Count - 1), v => v != 0);
        }

        [Fact]
        public async Task A_new_target_wakes_the_motor_from_the_deadband()
        {
            var m = Fast();
            m.SetPosition(1.0);
            await m.OnTargetMoving(1.0);                              // already on target: nothing to do
            await Task.Delay(100);
            Assert.DoesNotContain(m.Commands, v => v != 0);

            await m.OnTargetMoving(0.0);

            Assert.True(m.WaitFor(c => c.Any(v => v < 0)));
            m.Dispose();
        }

        [Fact]
        public async Task Dispose_stops_the_loop_and_zeroes_the_motor()
        {
            var m = Fast();
            m.SetPosition(0);
            await m.OnTargetMoving(1.0);
            Assert.True(m.WaitFor(c => c.Any(v => v != 0)));

            m.Dispose();

            Assert.True(m.WaitFor(c => c.Last() == 0));
            m.ClearCommands();
            await Task.Delay(100);
            Assert.Empty(m.Commands);                                 // loop is really gone
        }

        [Fact]
        public async Task Repeated_targets_do_not_start_extra_loops()
        {
            var m = Fast(o => { o.MaxVelocity = 0.5; o.MinVelocity = 0.1; o.MaxVelStepPerTick = 0.05; });
            m.SetPosition(0);
            for (int i = 0; i < 20; i++) await m.OnTargetMoving(1.0 + i * 0.01);

            await Task.Delay(300);
            var c = m.Commands;                           // before Dispose, which sends a final stop
            m.Dispose();

            // With one loop the slew limit holds across all commands; a second loop would make larger jumps / duplicates.
            Assert.True(c.Count >= 3);
            for (int i = 1; i < c.Count; i++)
                Assert.True(Math.Abs(c[i] - c[i - 1]) <= 0.05 + 1e-9, $"step {c[i - 1]} -> {c[i]}");
        }

        // ── Hysteresis ────────────────────────────────────────────────────────

        [Fact]
        [Trait("Category", "Regression")]
        public async Task A_deadband_exit_smaller_than_the_enter_does_not_make_the_motor_chatter()
        {
            // config_sample.yaml ships "DeadbandEnter: 0.10 / DeadbandExit: 0.08". Used as given, a steady error of 0.09
            // would flip "in band" / "out of band" every tick and the motor would alternate stop / start.
            // (The loop guards against this with Math.Max(enter + eps, exit).)
            var m = Fast(o => { o.DeadbandEnter = 0.10; o.DeadbandExit = 0.08; o.MinVelocity = 0.12; o.MaxVelocity = 0.45; });
            m.SetPosition(0.0);
            await m.OnTargetMoving(0.09);

            await Task.Delay(500);
            m.Dispose();

            var c = m.Commands.Take(m.Commands.Count - 1).ToList();      // ignore the final stop on dispose
            int flips = 0;
            for (int i = 1; i < c.Count; i++) if ((c[i] == 0) != (c[i - 1] == 0)) flips++;
            Assert.True(flips <= 2, $"the motor toggled between stopped and moving {flips} times at a constant error");
        }
    }
}
