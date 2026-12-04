using System;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>The curve math shared by the voltage-input instance (and the DC-motor position feedback).</summary>
    public class VoltageInterpolatorTests
    {
        private static readonly double[] In01 = { 0.0, 1.0 };
        private static readonly double[] Out255 = { 0.0, 255.0 };

        private static double I(double x, double[] i, double[] o, InterpolationMode m = InterpolationMode.Linear, double power = 2.0)
            => VoltageInterpolator.Interpolate(x, i, o, m, power);

        // ── Linear ────────────────────────────────────────────────────────────

        [Theory]
        [InlineData(0.0, 0.0)]
        [InlineData(0.5, 127.5)]
        [InlineData(1.0, 255.0)]
        [InlineData(0.25, 63.75)]
        public void Linear_two_points_maps_proportionally(double x, double expected)
            => Assert.Equal(expected, I(x, In01, Out255), 9);

        [Theory]
        [InlineData(-5.0, 0.0)]
        [InlineData(2.0, 255.0)]
        public void Outside_the_input_range_returns_the_end_outputs(double x, double expected)
            => Assert.Equal(expected, I(x, In01, Out255));

        [Fact]
        public void Linear_multi_point_uses_the_matching_segment()
        {
            var inp = new[] { 0.0, 0.5, 1.0 };
            var outp = new[] { 0.0, 100.0, 255.0 };
            Assert.Equal(50.0, I(0.25, inp, outp), 9);                  // first segment
            Assert.Equal(100.0, I(0.5, inp, outp), 9);                  // knot
            Assert.Equal(177.5, I(0.75, inp, outp), 9);                 // second segment
        }

        [Fact]
        public void Linear_ignores_curve_power()
            => Assert.Equal(127.5, I(0.5, In01, Out255, InterpolationMode.Linear, power: 5), 9);

        [Fact]
        public void Reversed_output_points_invert_the_response()
        {
            var outp = new[] { 255.0, 0.0 };
            Assert.Equal(255.0, I(0.0, In01, outp), 9);
            Assert.Equal(127.5, I(0.5, In01, outp), 9);
            Assert.Equal(0.0, I(1.0, In01, outp), 9);
        }

        [Fact]
        public void Output_range_tops_out_at_the_largest_output_point()
        {
            // e.g. a 0..1023 output: the clamp ceiling follows the data, it is not hard-wired to 255.
            Assert.Equal(1023.0, I(5.0, In01, new[] { 0.0, 1023.0 }));
            Assert.Equal(511.5, I(0.5, In01, new[] { 0.0, 1023.0 }), 9);
        }

        [Fact]
        public void Negative_output_points_are_clamped_to_zero()
        {
            // Characterisation: the interpolator only supports non-negative outputs.
            Assert.Equal(0.0, I(0.0, In01, new[] { -10.0, 10.0 }));
            Assert.Equal(5.0, I(0.75, In01, new[] { -10.0, 10.0 }), 9);
        }

        // ── Curve ─────────────────────────────────────────────────────────────

        [Fact]
        public void Curve_power_two_gives_a_slow_start()
        {
            Assert.Equal(63.75, I(0.5, In01, Out255, InterpolationMode.Curve, 2.0), 9);   // 0.5^2 * 255
            Assert.Equal(15.9375, I(0.25, In01, Out255, InterpolationMode.Curve, 2.0), 9);
        }

        [Fact]
        public void Curve_power_below_one_gives_a_fast_start()
            => Assert.Equal(Math.Sqrt(0.25) * 255.0, I(0.25, In01, Out255, InterpolationMode.Curve, 0.5), 9);

        [Fact]
        public void Curve_power_one_equals_linear()
            => Assert.Equal(I(0.37, In01, Out255), I(0.37, In01, Out255, InterpolationMode.Curve, 1.0), 9);

        [Fact]
        public void Curve_power_is_applied_per_segment()
        {
            var inp = new[] { 0.0, 0.5, 1.0 };
            var outp = new[] { 0.0, 100.0, 200.0 };
            // x = 0.75 is halfway through the second segment: 100 + 100 * 0.5^2
            Assert.Equal(125.0, I(0.75, inp, outp, InterpolationMode.Curve, 2.0), 9);
        }

        // ── Spline ────────────────────────────────────────────────────────────

        [Fact]
        public void Spline_with_two_points_is_a_straight_line()
            => Assert.Equal(127.5, I(0.5, In01, Out255, InterpolationMode.Spline), 6);

        [Fact]
        public void Spline_passes_through_its_interior_knots()
        {
            var inp = new[] { 0.0, 0.25, 0.5, 1.0 };
            var outp = new[] { 0.0, 20.0, 150.0, 255.0 };
            Assert.Equal(20.0, I(0.25, inp, outp, InterpolationMode.Spline), 6);
            Assert.Equal(150.0, I(0.5, inp, outp, InterpolationMode.Spline), 6);
        }

        [Fact]
        public void Spline_never_leaves_the_output_range_even_when_the_cubic_overshoots()
        {
            var inp = new[] { 0.0, 0.1, 0.2, 1.0 };
            var outp = new[] { 0.0, 255.0, 0.0, 255.0 };      // wildly oscillating data forces overshoot
            for (double x = 0; x <= 1.0; x += 0.01)
            {
                var y = I(x, inp, outp, InterpolationMode.Spline);
                Assert.InRange(y, 0.0, 255.0);
            }
        }

        // ── Argument validation ───────────────────────────────────────────────

        [Fact]
        public void Null_points_are_rejected()
        {
            Assert.Throws<ArgumentException>(() => I(0.5, null, Out255));
            Assert.Throws<ArgumentException>(() => I(0.5, In01, null));
        }

        [Fact]
        public void Mismatched_point_counts_are_rejected()
            => Assert.Throws<ArgumentException>(() => I(0.5, new[] { 0.0, 0.5, 1.0 }, Out255));

        [Fact]
        public void A_single_point_is_rejected()
            => Assert.Throws<ArgumentException>(() => I(0.5, new[] { 0.0 }, new[] { 0.0 }));
    }
}
