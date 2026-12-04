using System;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// Builds one BLDC motor for the whole class. Without a hub the constructor waits out the 5 s Phidget open timeout and
    /// then gives up (it swallows the failure), leaving a motor object whose control law can still be exercised by hand.
    /// </summary>
    public class BldcFixture : IDisposable
    {
        internal PhidgetsBLDCMotor Motor { get; }
        public MotorTuningOptions Options { get; }

        /// <summary>The motor's tuning properties exactly as the constructor left them (tests later change the live values).</summary>
        public System.Collections.Generic.Dictionary<string, double> AfterConstruction { get; } = new System.Collections.Generic.Dictionary<string, double>();

        public BldcFixture()
        {
            Options = new MotorTuningOptions
            {
                MaxVelocity = 0.5, MinVelocity = 0.05, VelocityBand = 100, CurveGamma = 1.0,
                DeadbandEnter = 2, DeadbandExit = 4, MaxVelStepPerTick = 0.01, Kp = 0.001, Ki = 0.002,
                Kd = 0.003, IOnBand = 3.5, IntegralLimit = 0.4, PositionFilterAlpha = 0.5, TickMs = 10,
            };
            Motor = new PhidgetsBLDCMotor(Sim.NextSerial(), -1, Sim.Connection, reversed: false, offset: 7,
                refTurnOn: "system.gates.B_ON", refCurrentPos: "system.analog.A_POS", refTargetPos: "system.gauge.G_POS",
                acceleration: 0.8, options: Options, refTurnOn2: "system.gates.B_ON2");

            foreach (var name in new[] { "MaxVelocity", "MinVelocity", "VelocityBand", "CurveGamma", "DeadbandEnter", "DeadbandExit",
                                         "MaxVelStepPerTick", "Kp", "Ki", "Kd", "IOnBand", "IntegralLimit", "PositionFilterAlpha" })
                AfterConstruction[name] = (double)typeof(PhidgetsBLDCMotor).GetProperty(name).GetValue(Motor);
            AfterConstruction["TickMs"] = Motor.TickMs;
        }

        public void Dispose() => Motor.Dispose();
    }

    [Trait("Category", "Slow")]
    public class PhidgetsBLDCMotorTests : IClassFixture<BldcFixture>
    {
        private readonly PhidgetsBLDCMotor _m;
        private readonly BldcFixture _f;

        public PhidgetsBLDCMotorTests(BldcFixture f)
        {
            _f = f;
            _m = f.Motor;
            Reset();
        }

        /// <summary>Puts the motor into a known state and the tuning back to the fixture's values.</summary>
        private void Reset()
        {
            _m.Reversed = false;
            _m.MaxVelocity = 0.5; _m.MinVelocity = 0.05; _m.VelocityBand = 100; _m.CurveGamma = 1.0;
            _m.DeadbandEnter = 2; _m.DeadbandExit = 4; _m.MaxVelStepPerTick = 0.01;
            _m.Kp = 0; _m.Ki = 0; _m.Kd = 0; _m.PositionFilterAlpha = 1.0; _m.TickMs = 10;
            R.Set(_m, "_paused", false);
            R.Set(_m, "_motorOn", false);
            R.Set(_m, "_turnOnState1", false);
            R.Set(_m, "_turnOnState2", false);
            R.Set(_m, "_targetPos", 0.0);
            R.Set(_m, "_currentPos", 0.0);
            R.Set(_m, "_currentPosFiltered", 0.0);
            R.Set(_m, "_velCmd", 0.0);
            R.Set(_m, "_integral", 0.0);
            R.Set(_m, "_lastError", 0.0);
            R.Set(_m, "_isSettled", true);
        }

        private void Tick(int n = 1) { for (int i = 0; i < n; i++) R.Call(_m, "ControlTick", new object(), null); }
        private double Vel => R.Get<double>(_m, "_velCmd");
        private bool Settled => R.Get<bool>(_m, "_isSettled");
        private void On() => R.Set(_m, "_motorOn", true);
        private void Place(double current, double target)
        {
            R.Set(_m, "_currentPos", current);
            R.Set(_m, "_currentPosFiltered", current);
            R.Set(_m, "_targetPos", target);
        }

        // ── Construction ──────────────────────────────────────────────────────

        [Fact]
        public void Constructor_applies_reversed_and_offset()
        {
            Assert.Equal(7, _m.Offset);
            Assert.False(_m.Reversed);
        }

        [Theory]
        [InlineData("MaxVelocity", 0.5)]
        [InlineData("MinVelocity", 0.05)]
        [InlineData("VelocityBand", 100.0)]
        [InlineData("CurveGamma", 1.0)]
        [InlineData("DeadbandEnter", 2.0)]
        [InlineData("DeadbandExit", 4.0)]
        [InlineData("MaxVelStepPerTick", 0.01)]
        [InlineData("Kp", 0.001)]
        [InlineData("Ki", 0.002)]
        [InlineData("IntegralLimit", 0.4)]
        [InlineData("PositionFilterAlpha", 0.5)]
        public void Constructor_applies_the_tuning_option(string property, double expected)
            => Assert.Equal(expected, _f.AfterConstruction[property], 12);

        [Fact]
        public void Constructor_applies_the_tick_interval()
            => Assert.Equal(10, _f.AfterConstruction["TickMs"]);

        // ── Enable / disable by the turn-on refs ──────────────────────────────

        private void SetTurnOn(bool one, bool two)
        {
            R.Set(_m, "_turnOnState1", one);
            R.Set(_m, "_turnOnState2", two);
            R.Call(_m, "ApplyTurnOnState");
        }

        [Theory]
        [InlineData(false, false, false)]
        [InlineData(true, false, true)]
        [InlineData(false, true, true)]
        [InlineData(true, true, true)]
        public void The_motor_is_enabled_when_either_turn_on_ref_is_true(bool one, bool two, bool expected)
        {
            SetTurnOn(one, two);
            Assert.Equal(expected, R.Get<bool>(_m, "_motorOn"));
        }

        [Fact]
        public void Turning_the_enable_off_stops_the_motor_and_clears_the_control_state()
        {
            SetTurnOn(true, false);
            R.Set(_m, "_velCmd", 0.3);
            R.Set(_m, "_integral", 0.2);
            R.Set(_m, "_isSettled", false);

            SetTurnOn(false, false);

            Assert.Equal(0.0, Vel);
            Assert.Equal(0.0, R.Get<double>(_m, "_integral"));
            Assert.True(Settled);
            Assert.False(R.Get<bool>(_m, "_motorOn"));
        }

        [Fact]
        public void One_enable_going_false_does_not_stop_the_motor_while_the_other_is_still_true()
        {
            SetTurnOn(true, true);
            R.Set(_m, "_velCmd", 0.3);

            SetTurnOn(false, true);

            Assert.True(R.Get<bool>(_m, "_motorOn"));
            Assert.Equal(0.3, Vel);
        }

        // ── Control law ───────────────────────────────────────────────────────

        [Fact]
        public void A_disabled_motor_does_not_move()
        {
            Place(0, 1000);
            Tick(5);
            Assert.Equal(0.0, Vel);
        }

        [Fact]
        public void A_far_target_accelerates_in_the_direction_of_the_error_one_slew_step_per_tick()
        {
            On();
            Place(0, 1000);
            Tick();
            Assert.Equal(0.01, Vel, 9);
            Tick();
            Assert.Equal(0.02, Vel, 9);
            Assert.False(Settled);
        }

        [Fact]
        public void A_target_behind_the_position_drives_backward()
        {
            On();
            Place(1000, 0);
            Tick(3);
            Assert.Equal(-0.03, Vel, 9);
        }

        [Fact]
        public void Reversed_flips_the_direction()
        {
            On();
            _m.Reversed = true;
            Place(0, 1000);
            Tick(3);
            Assert.Equal(-0.03, Vel, 9);
        }

        [Fact]
        public void Velocity_never_exceeds_MaxVelocity()
        {
            On();
            _m.MaxVelStepPerTick = 0.1;
            Place(0, 1000);
            Tick(50);
            Assert.Equal(0.5, Vel, 9);
        }

        [Fact]
        public void Velocity_shrinks_as_the_error_falls_inside_the_velocity_band()
        {
            On();
            _m.MaxVelStepPerTick = 1.0;                     // no slew: look at the commanded value directly
            Place(0, 100);   Tick();   var far = Vel;       // error == band      -> MaxVelocity
            Place(0, 50);    Tick();   var mid = Vel;       // half the band     -> between Min and Max
            Place(0, 5);     Tick();   var near = Vel;       // near the target   -> close to MinVelocity

            Assert.Equal(0.5, far, 9);
            Assert.InRange(mid, 0.05 + 1e-9, 0.5 - 1e-9);
            Assert.InRange(near, 0.05, mid);
        }

        [Fact]
        public void Inside_the_enter_deadband_the_motor_settles_and_ramps_to_zero()
        {
            On();
            R.Set(_m, "_isSettled", false);
            R.Set(_m, "_velCmd", 0.05);
            Place(10, 10);                                  // error 0

            Tick(10);

            Assert.True(Settled);
            Assert.Equal(0.0, Vel);
        }

        [Fact]
        public void Settled_state_has_hysteresis_between_enter_and_exit()
        {
            On();
            R.Set(_m, "_isSettled", true);

            Place(0, 3);  Tick();   Assert.True(Settled);   // error 3 is between enter (2) and exit (4): stay settled
            Place(0, 5);  Tick();   Assert.False(Settled);  // error 5 > exit: start moving
            Place(0, 3);  Tick();   Assert.False(Settled);  // error 3 > enter: keep moving
            Place(0, 1);  Tick();   Assert.True(Settled);   // error 1 < enter: settle again
        }

        [Fact]
        public void The_position_feedback_is_low_pass_filtered_before_the_error_is_computed()
        {
            On();
            _m.PositionFilterAlpha = 0.5;
            _m.DeadbandEnter = 0.5; _m.DeadbandExit = 1;
            R.Set(_m, "_currentPosFiltered", 0.0);
            R.Set(_m, "_currentPos", 100.0);
            R.Set(_m, "_targetPos", 100.0);

            Tick();
            Assert.Equal(50.0, R.Get<double>(_m, "_currentPosFiltered"), 9);
            Tick();
            Assert.Equal(75.0, R.Get<double>(_m, "_currentPosFiltered"), 9);
        }

        // ── Bugs ──────────────────────────────────────────────────────────────

        [Theory]
        [InlineData("Kd", 0.003)]
        [InlineData("IOnBand", 3.5)]
        [Trait("Category", "Regression")]
        public void Constructor_applies_every_tuning_option_that_the_config_can_set(string property, double expected)
        {
            // MotorTuningOptions (and PhidgetsDeviceService.LoadBLDCMotors) carry Kd and IOnBand, but the BLDC constructor
            // copies every other option and skips these two, so a configured value is silently ignored.
            var actual = _f.AfterConstruction[property];
            Assert.True(Math.Abs(actual - expected) < 1e-12, $"{property}: config says {expected}, motor uses {actual}");
        }

        [Fact]
        [Trait("Category", "Regression")]
        public void Unpausing_does_not_switch_on_a_motor_whose_turn_on_refs_are_false()
        {
            // Pause(false) assigns _motorOn = true without looking at the turn-on refs. (BLDC.Pause is not called by the
            // UI today, so this is latent.)
            SetTurnOn(false, false);

            _m.Pause(true);
            _m.Pause(false);

            Assert.False(R.Get<bool>(_m, "_motorOn"), "the motor is enabled although both turn-on refs are false");
        }

        [Fact]
        public void Pause_true_disables_the_motor()
        {
            SetTurnOn(true, false);
            _m.Pause(true);
            Assert.False(R.Get<bool>(_m, "_motorOn"));
        }
    }
}
