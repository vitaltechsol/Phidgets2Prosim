using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// CustomTrimWheelInst at runtime. The constructor opens a DC motor (5 s timeout without hardware), so these tests build a
    /// bare instance without running it and set the same private state the constructor would.
    /// </summary>
    public class CustomTrimWheelTests
    {
        private const string Fwd = "system.gates.B_TRIM_MOTOR_UP";
        private const string Bwd = "system.gates.B_TRIM_MOTOR_DOWN";

        private static Custom_TrimWheel Make(double rangeMin = -1, double rangeMax = 1, bool accelerate = false,
            double dirtyUp = 1, double dirtyDown = 0.8, double cleanUp = 0.4, double cleanDown = 0.3, double apDirty = 0.2, double apClean = 0.1)
        {
            var tw = R.Bare<Custom_TrimWheel>();
            R.Set(tw, "dcm", new PhidgetsDCMotor(Sim.NextSerial(), -1, Sim.Connection));
            R.Set(tw, "rangeMin", rangeMin);
            R.Set(tw, "rangeMax", rangeMax);
            R.Set(tw, "dirtyUp", dirtyUp);
            R.Set(tw, "dirtyDown", dirtyDown);
            R.Set(tw, "cleanUp", cleanUp);
            R.Set(tw, "cleanDown", cleanDown);
            R.Set(tw, "APOnDirty", apDirty);
            R.Set(tw, "APOnClean", apClean);
            R.Set(tw, "targetFwdVelocity", 1.0);
            R.Set(tw, "targetBwdVelocity", 1.0);
            R.Set(tw, "prosimDataRefFwd", Fwd);            // readonly field initialisers do not run on a bare instance
            R.Set(tw, "prosimDataRefBwd", Bwd);
            tw.AccelerateMotor = accelerate;
            tw.AccelerateMotorRate = 50;
            tw.AccelerateMotorIntervalPause = 10;
            tw.AccelerateLevel = 50;
            tw.ReverseOnStop = true;
            tw.ReverseOnStopMs = 250;
            return tw;
        }

        private static double Map(Custom_TrimWheel tw, double logical) => (double)R.Call(tw, "MapVelocity", logical);
        private static double Get(Custom_TrimWheel tw, string field) => R.Get<double>(tw, field);

        // ── Velocity range mapping ────────────────────────────────────────────

        [Theory]
        [InlineData(-1.0, -1.0)]
        [InlineData(0.0, 0.0)]
        [InlineData(0.5, 0.5)]
        [InlineData(1.0, 1.0)]
        public void The_default_range_minus_one_to_one_is_the_identity(double logical, double expected)
            => Assert.Equal(expected, Map(Make(), logical), 9);

        [Theory]
        [InlineData(-1.0, 0.0)]
        [InlineData(0.0, 0.5)]
        [InlineData(1.0, 1.0)]
        public void A_zero_to_one_range_puts_stop_in_the_middle(double logical, double expected)
            => Assert.Equal(expected, Map(Make(0, 1), logical), 9);

        [Theory]
        [InlineData(-5.0, -1.0)]
        [InlineData(5.0, 1.0)]
        public void Logical_velocity_is_clamped_before_mapping(double logical, double expected)
            => Assert.Equal(expected, Map(Make(), logical), 9);

        [Fact]
        public void A_zero_width_range_maps_everything_to_stopped()
            => Assert.Equal(0.0, Map(Make(0.3, 0.3), 1.0));

        [Fact]
        public void A_narrower_range_scales_the_speed()
        {
            var tw = Make(-0.5, 0.5);
            Assert.Equal(0.5, Map(tw, 1.0), 9);
            Assert.Equal(-0.5, Map(tw, -1.0), 9);
            Assert.Equal(0.25, Map(tw, 0.5), 9);
        }

        // ── Speed selection (flaps / autopilot) ───────────────────────────────

        private static void Select(Custom_TrimWheel tw, bool ap, double flaps)
        {
            R.Set(tw, "isAPOn", ap);
            R.Set(tw, "flaps", flaps);
            R.Call(tw, "UpdateVelocity");
        }

        [Theory]
        [InlineData(false, 0.0, 0.4, 0.3)]     // clean config, manual
        [InlineData(false, 1.0, 0.4, 0.3)]     // flaps <= 1 is still clean
        [InlineData(false, 5.0, 1.0, 0.8)]     // dirty config (flaps > 1), manual
        [InlineData(true, 0.0, 0.1, 0.1)]      // autopilot, clean
        [InlineData(true, 15.0, 0.2, 0.2)]     // autopilot, dirty
        public void Trim_speeds_follow_flaps_and_autopilot(bool ap, double flaps, double expectedUp, double expectedDown)
        {
            var tw = Make();
            Select(tw, ap, flaps);
            Assert.Equal(expectedUp, Get(tw, "targetFwdVelocity"), 9);
            Assert.Equal(expectedDown, Get(tw, "targetBwdVelocity"), 9);
        }

        // ── ProSim trim gates ─────────────────────────────────────────────────

        private static void Gate(Custom_TrimWheel tw, string gate, bool on) => Sim.Deliver(tw, "DataRef_onDataChange", gate, on);

        [Fact]
        public void The_forward_gate_drives_the_wheel_with_a_negative_logical_velocity()
        {
            var tw = Make();
            R.Set(tw, "targetFwdVelocity", 0.6);
            Gate(tw, Fwd, true);
            Assert.Equal(-0.6, Get(tw, "currentVel"), 9);
            Assert.True(R.Get<bool>(tw, "isMotorMoving"));
        }

        [Fact]
        public void The_backward_gate_drives_the_wheel_with_a_positive_logical_velocity()
        {
            var tw = Make();
            R.Set(tw, "targetBwdVelocity", 0.45);
            Gate(tw, Bwd, true);
            Assert.Equal(0.45, Get(tw, "currentVel"), 9);
            Assert.True(R.Get<bool>(tw, "isMotorMoving"));
        }

        [Theory]
        [InlineData(Fwd)]
        [InlineData(Bwd)]
        public async Task Releasing_the_gate_stops_the_wheel(string gate)
        {
            var tw = Make();
            Gate(tw, gate, true);
            Gate(tw, gate, false);
            await Task.Delay(400);                               // the stop includes a 250 ms kickback pause
            Assert.Equal(0.0, Get(tw, "currentVel"));
            Assert.False(R.Get<bool>(tw, "isMotorMoving"));
        }

        [Fact]
        public async Task Releasing_a_gate_that_was_never_on_does_not_kick_back()
        {
            var tw = Make();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Gate(tw, Fwd, false);
            await Task.Delay(20);
            Assert.True(sw.ElapsedMilliseconds < 200);
            Assert.Equal(0.0, Get(tw, "currentVel"));
        }

        [Fact]
        public async Task With_acceleration_enabled_a_pulse_timer_runs_only_while_the_gate_is_on()
        {
            var tw = Make(accelerate: true);
            Gate(tw, Fwd, true);
            Assert.NotNull(R.Get<System.Timers.Timer>(tw, "pulsateTimer"));

            Gate(tw, Fwd, false);
            await Task.Delay(400);
            Assert.Null(R.Get<System.Timers.Timer>(tw, "pulsateTimer"));
        }

        [Fact]
        public void Without_acceleration_no_pulse_timer_is_created()
        {
            var tw = Make(accelerate: false);
            Gate(tw, Bwd, true);
            Assert.Null(R.Get<System.Timers.Timer>(tw, "pulsateTimer"));
        }

        [Fact]
        public void Stop_clears_the_motion_state()
        {
            var tw = Make();
            Gate(tw, Fwd, true);
            tw.Stop();
            Assert.Equal(0.0, Get(tw, "currentVel"));
            Assert.False(R.Get<bool>(tw, "isMotorMoving"));
        }

        // ── Acceleration level and reverse on stop ────────────────────────────

        [Theory]
        [InlineData(50, 30)]       // what it always was
        [InlineData(0, 7.5)]
        [InlineData(25, 15)]
        [InlineData(100, 120)]
        [InlineData(-10, 7.5)]
        [InlineData(500, 120)]
        public void The_level_sets_how_fast_the_pauses_shrink(double level, double expected)
            => Assert.Equal(expected, Custom_TrimWheel.PauseStep(level), 9);

        [Fact]
        public async Task A_pulse_shortens_the_next_pause_by_the_level()
        {
            var tw = Make(accelerate: true);
            tw.AccelerateLevel = 25;
            R.Set(tw, "isMotorMoving", true);
            R.Set(tw, "pulseIntervalPauseReduced", 40.0);
            R.Call(tw, "Accelerate", null, null);
            await Task.Delay(300);
            Assert.Equal(25, Get(tw, "pulseIntervalPauseReduced"), 9);
        }

        // The gate handler blocks while the motor is driven the other way
        private static long StopTime(bool reverse, int ms, string gate = Fwd)
        {
            var tw = Make();
            tw.ReverseOnStop = reverse;
            tw.ReverseOnStopMs = ms;
            Gate(tw, gate, true);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Gate(tw, gate, false);
            Assert.Equal(0.0, Get(tw, "currentVel"));
            return sw.ElapsedMilliseconds;
        }

        [Theory]
        [InlineData(Fwd)]
        [InlineData(Bwd)]
        public void The_reverse_lasts_as_long_as_set_and_never_over_half_a_second(string gate)
        {
            Assert.InRange(StopTime(true, 120, gate), 110, 245);
            Assert.InRange(StopTime(true, 5000, gate), 490, 2000);
        }

        [Fact]
        public void Without_reverse_the_wheel_just_stops()
        {
            Assert.InRange(StopTime(false, 500), 0, 200);
            Assert.InRange(StopTime(true, 0), 0, 200);
        }

        [Fact]
        public void An_older_config_keeps_what_the_wheel_did()
        {
            var t = Yaml.Parse("CustomTrimWheelInstance:\n  Serial: 5\n").CustomTrimWheelInstance;
            Assert.Equal((true, 50.0, true, 250), (t.Accelerate, t.AccelerateLevel, t.ReverseOnStop, t.ReverseOnStopMs));
        }

        [Fact]
        public void The_form_starts_in_the_middle_and_saves_both_settings() => VoltageCurveUITests.WithForm(form =>
        {
            var repo = R.Get<ConfigRepository>(form, "_config");
            var accel = R.Get<SettingSlider>(form, "sldTrimAccelerate");
            var reverse = R.Get<SettingSlider>(form, "sldTrimReverseStop");
            R.Call(form, "LoadSpecialEditor");     // as when the page is opened
            foreach (var s in new[] { accel, reverse }) Assert.Equal((s.RangeMin + s.RangeMax) / 2, s.Value);

            accel.Value = 80;
            reverse.Value = 120;
            R.Get<System.Windows.Forms.CheckBox>(form, "chkTrimReverseStop").Checked = false;
            R.Call(form, "BtnSaveSpecial_Click", null, null);
            var t = repo.Load().CustomTrimWheelInstance;
            Assert.Equal((80.0, false, 120), (t.AccelerateLevel, t.ReverseOnStop, t.ReverseOnStopMs));

            accel.Value = 10;
            R.Call(form, "LoadSpecialEditor");
            Assert.Equal((80.0, 120.0), (accel.Value, reverse.Value));
        });

        // ── Pause ─────────────────────────────────────────────────────────────

        [Fact]
        [Trait("Category", "Regression")]
        public void Pause_is_remembered_so_that_trim_gates_received_while_paused_are_ignored()
        {
            // The gate handler guards with "&& !isPaused", but nothing ever assigns isPaused (Pause only sends one
            // velocity command), so the trim motor keeps responding to ProSim gates while the simulator is paused.
            var tw = Make();

            tw.Pause(true);
            Gate(tw, Fwd, true);

            Assert.False(R.Get<bool>(tw, "isMotorMoving"), "the trim wheel started moving while the simulator is paused");
        }
    }
}
