using System;
using System.Collections.Generic;
using System.Threading;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// PhidgetsVoltageOutputInst at runtime: a ProSim gauge value driving an analog voltage (or a sin/cos pair for
    /// synchro-style instruments). GotoValue is what the ProSim handler calls; the needle smoothing runs on a timer.
    /// </summary>
    public class PhidgetsVoltageOutputTests
    {
        private static PhidgetsVoltageOutput Make(Action<PhidgetsVoltageOutput> cfg = null)
        {
            var vo = new PhidgetsVoltageOutput(Sim.NextSerial(), -1, "system.gauge.G_TEST", Sim.Connection);
            cfg?.Invoke(vo);
            return vo;
        }

        private static double Target(PhidgetsVoltageOutput v) => R.Get<double>(v, "targetPosition");
        private static double Raw(PhidgetsVoltageOutput v) => R.Get<double>(v, "rawAngleDeg");
        private static bool TimerRunning(PhidgetsVoltageOutput v) => R.Get<System.Timers.Timer>(v, "timer").Enabled;

        private static bool WaitFor(Func<bool> cond, int ms = 2000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms) { if (cond()) return true; Thread.Sleep(5); }
            return cond();
        }

        // ── Defaults ──────────────────────────────────────────────────────────

        [Fact]
        public void Defaults()
        {
            var v = Make();
            Assert.Equal(1.0, v.ScaleFactor);
            Assert.Equal(0.0, v.Offset);
            Assert.Equal(10, v.Interval);
            Assert.Equal(0.1, v.SmoothFactor);
            Assert.False(v.UseSinCos);
            Assert.Equal(10.0, v.AmplitudeVolts);
            Assert.Equal("system.gauge.G_TEST", v.ProsimDataRef);
        }

        [Fact]
        public void Interval_must_be_positive_and_updates_the_running_timer()
        {
            var v = Make();
            v.Interval = -5;
            Assert.Equal(10, v.Interval);
            v.Interval = 0;
            Assert.Equal(10, v.Interval);
            v.Interval = 25;
            Assert.Equal(25, v.Interval);
            Assert.Equal(25.0, R.Get<System.Timers.Timer>(v, "timer").Interval);
        }

        // ── Single-channel mode ───────────────────────────────────────────────

        [Theory]
        [InlineData(1.0, 0.0, 5.0, 5.0)]         // scale 1: volts == value
        [InlineData(500.0, 0.0, 250.0, 0.5)]     // value / ScaleFactor
        [InlineData(4.0, -10.0, 40.0, 0.0)]      // value/scale + offset  (40/4 - 10)
        [InlineData(4.0, -10.0, 20.0, -5.0)]
        [InlineData(1.0, 0.0, 3.14159, 3.14)]    // the division result is rounded to 2 decimals
        public void Single_channel_target_is_value_over_scale_plus_offset(double scale, double offset, double value, double expected)
        {
            var v = Make(x => { x.ScaleFactor = scale; x.Offset = offset; });
            v.GotoValue(value, "G_X");
            Assert.Equal(expected, Target(v), 9);
        }

        [Theory]
        [InlineData(0.0, 0.0)]
        [InlineData(-3.0, 0.0)]
        public void Zero_and_negative_values_give_zero_volts_before_the_offset(double value, double expected)
        {
            var v = Make();
            v.GotoValue(5, "G_X");
            v.GotoValue(value, "G_X");
            Assert.Equal(expected, Target(v));
        }

        [Fact]
        public void Offset_still_applies_to_zero_so_a_gauge_with_a_negative_offset_rests_at_the_offset()
        {
            var v = Make(x => { x.ScaleFactor = 4; x.Offset = -10; });
            v.GotoValue(0, "G_OH_DUCT_PRESS_L");
            Assert.Equal(-10.0, Target(v));
        }

        [Theory]
        [InlineData(100.0)]       // 100 V
        [InlineData(10.01)]
        public void A_target_outside_plus_minus_10_volts_is_rejected_with_an_error_and_zeroed(double value)
        {
            var v = Make();
            var log = new LogCapture(v);
            v.GotoValue(5, "G_X");

            v.GotoValue(value, "G_X");

            Assert.Equal(0.0, Target(v));
            Assert.True(log.Any("Voltage invalid: G_X"), log.ToString());
        }

        [Fact]
        public void A_zero_scale_factor_is_rejected_instead_of_dividing_by_zero()
        {
            var v = Make(x => x.ScaleFactor = 0);
            var log = new LogCapture(v);
            v.GotoValue(5, "G_X");
            Assert.Equal(0.0, Target(v));
            Assert.True(log.Any("Voltage invalid"));
        }

        [Fact]
        public void A_new_target_starts_the_smoothing_timer_which_stops_on_arrival()
        {
            var v = Make(x => { x.SmoothFactor = 1.0; x.Interval = 5; });

            v.GotoValue(3, "G_X");
            Assert.True(TimerRunning(v));

            Assert.True(WaitFor(() => R.Get<double>(v, "currentPosition") == 3.0));
            Assert.True(WaitFor(() => !TimerRunning(v)));
        }

        [Fact]
        public void The_needle_moves_down_as_well_as_up()
        {
            var v = Make(x => { x.SmoothFactor = 1.0; x.Interval = 5; });
            v.GotoValue(4, "G_X");
            Assert.True(WaitFor(() => R.Get<double>(v, "currentPosition") == 4.0));

            v.GotoValue(1, "G_X");

            Assert.True(WaitFor(() => R.Get<double>(v, "currentPosition") == 1.0));
        }

        [Fact]
        public void Repeating_the_same_value_does_not_restart_the_timer()
        {
            var v = Make(x => { x.SmoothFactor = 5.0; x.Interval = 5; });
            v.GotoValue(2, "G_X");
            Assert.True(WaitFor(() => !TimerRunning(v)));

            v.GotoValue(2, "G_X");

            Assert.False(TimerRunning(v));
        }

        // ── Sin / cos mode ────────────────────────────────────────────────────

        private static PhidgetsVoltageOutput SinCos(Action<PhidgetsVoltageOutput> cfg = null)
            => Make(v => { v.UseSinCos = true; v.SmoothAngleStep = 90; v.Interval = 5; cfg?.Invoke(v); });

        [Fact]
        public void SinCos_target_angle_is_value_over_scale_plus_offset()
        {
            var v = SinCos(x => { x.ScaleFactor = 2; x.Offset = 10; });
            v.GotoValue(80, "G_PITCH");
            Assert.Equal(50.0, Raw(v), 9);
        }

        [Fact]
        public void SinCos_without_wrapping_keeps_negative_angles()
        {
            var v = SinCos();
            v.GotoValue(-45, "G_PITCH");
            Assert.Equal(-45.0, Raw(v), 9);
        }

        [Theory]
        [InlineData(370.0, 10.0)]
        [InlineData(-10.0, 350.0)]
        [InlineData(360.0, 0.0)]
        [InlineData(720.5, 0.5)]
        public void SinCos_heading_wraps_to_0_360(double value, double expected)
        {
            var v = SinCos(x => x.WrapDegrees360 = true);
            v.GotoValue(value, "G_HDG");
            Assert.Equal(expected, Raw(v), 9);
        }

        [Fact]
        public void SinCos_ignores_changes_smaller_than_the_deadband()
        {
            var v = SinCos(x => x.DeadbandDegrees = 0.5);
            v.GotoValue(10, "G_PITCH");
            v.GotoValue(10.3, "G_PITCH");
            Assert.Equal(10.0, Raw(v), 9);
            v.GotoValue(10.6, "G_PITCH");
            Assert.Equal(10.6, Raw(v), 9);
        }

        [Fact]
        public void SinCos_deadband_uses_the_shortest_path_across_north()
        {
            var v = SinCos(x => { x.WrapDegrees360 = true; x.DeadbandDegrees = 0.5; });
            v.GotoValue(200, "G_HDG");
            v.GotoValue(359.8, "G_HDG");
            v.GotoValue(0.1, "G_HDG");           // only 0.3 degrees away through north
            Assert.Equal(359.8, Raw(v), 9);
            v.GotoValue(1.0, "G_HDG");           // 1.2 degrees away
            Assert.Equal(1.0, Raw(v), 9);
        }

        [Fact]
        public void SinCos_with_a_zero_scale_factor_does_not_divide_by_zero()
        {
            var v = SinCos(x => { x.ScaleFactor = 0; x.Offset = 15; });
            v.GotoValue(99, "G_PITCH");
            Assert.Equal(15.0, Raw(v), 9);
        }

        [Fact]
        public void SinCos_angle_converges_on_the_target()
        {
            var v = SinCos(x => x.SmoothAngleStep = 45);
            v.GotoValue(90, "G_PITCH");
            Assert.True(WaitFor(() => Math.Abs(R.Get<double>(v, "currentAngleDeg") - 90) < 1e-9), "angle is " + R.Get<double>(v, "currentAngleDeg"));
            Assert.True(WaitFor(() => !TimerRunning(v)));
        }

        // ── Pure helpers ──────────────────────────────────────────────────────

        [Theory]
        [InlineData(0.0, 0.0)]
        [InlineData(360.0, 0.0)]
        [InlineData(370.0, 10.0)]
        [InlineData(-10.0, 350.0)]
        [InlineData(-370.0, 350.0)]
        [InlineData(720.0, 0.0)]
        public void NormalizeDegrees360(double input, double expected)
            => Assert.Equal(expected, (double)R.CallStatic(typeof(PhidgetsVoltageOutput), "NormalizeDegrees360", input), 9);

        [Theory]
        [InlineData(350.0, 10.0, 20.0)]
        [InlineData(10.0, 350.0, -20.0)]
        [InlineData(90.0, 90.0, 0.0)]
        [InlineData(0.0, 180.0, 180.0)]
        [InlineData(0.0, 181.0, -179.0)]
        [InlineData(180.0, 0.0, -180.0)]
        [InlineData(-10.0, 10.0, 20.0)]
        public void ShortestDeltaDegrees(double from, double to, double expected)
            => Assert.Equal(expected, (double)R.CallStatic(typeof(PhidgetsVoltageOutput), "ShortestDeltaDegrees", from, to), 9);

        [Theory]
        [InlineData(5.0, -10.0, 10.0, 5.0)]
        [InlineData(-20.0, -10.0, 10.0, -10.0)]
        [InlineData(20.0, -10.0, 10.0, 10.0)]
        public void Clamp(double v, double lo, double hi, double expected)
            => Assert.Equal(expected, (double)R.CallStatic(typeof(PhidgetsVoltageOutput), "Clamp", v, lo, hi));
    }
}
