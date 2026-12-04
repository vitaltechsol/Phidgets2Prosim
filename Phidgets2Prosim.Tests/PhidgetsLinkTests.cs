using System.Threading.Tasks;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// PhidgetsLinkInst: an input wired straight to a PWM output with no ProSim involved.
    /// The mapping (PhidgetsLink.Map) is pure; the open/close lifecycle is exercised without hardware.
    /// </summary>
    public class PhidgetsLinkTests
    {
        private static PhidgetsLinkInst Voltage(double inMin = 0, double inMax = 1, double outMin = 0, double outMax = 1,
                                               bool invert = false, double power = 1.0)
            => new PhidgetsLinkInst
            {
                SourceType = LinkSourceType.VoltageInput,
                InputMin = inMin, InputMax = inMax, OutputMin = outMin, OutputMax = outMax,
                InvertInput = invert, CurvePower = power,
            };

        private static PhidgetsLinkInst Digital(double outMin = 0, double outMax = 1, bool invert = false)
            => new PhidgetsLinkInst { SourceType = LinkSourceType.DigitalInput, OutputMin = outMin, OutputMax = outMax, InvertInput = invert };

        // ── Voltage source ────────────────────────────────────────────────────

        [Theory]
        [InlineData(0.0, 0.0)]
        [InlineData(0.25, 0.25)]
        [InlineData(1.0, 1.0)]
        public void Voltage_default_mapping_is_identity(double x, double expected)
            => Assert.Equal(expected, PhidgetsLink.Map(Voltage(), x), 9);

        [Theory]
        [InlineData(-1.0, 0.0)]
        [InlineData(7.0, 1.0)]
        public void Voltage_input_is_clamped_to_the_input_range(double x, double expected)
            => Assert.Equal(expected, PhidgetsLink.Map(Voltage(), x), 9);

        [Fact]
        public void Voltage_range_is_rescaled_onto_the_output_range()
        {
            var c = Voltage(inMin: 1, inMax: 5, outMin: 0.2, outMax: 0.8);   // volts 1..5 -> duty 0.2..0.8
            Assert.Equal(0.2, PhidgetsLink.Map(c, 1.0), 9);
            Assert.Equal(0.5, PhidgetsLink.Map(c, 3.0), 9);
            Assert.Equal(0.8, PhidgetsLink.Map(c, 5.0), 9);
            Assert.Equal(0.2, PhidgetsLink.Map(c, 0.0), 9);   // below range holds at OutputMin
            Assert.Equal(0.8, PhidgetsLink.Map(c, 9.0), 9);   // above range holds at OutputMax
        }

        [Fact]
        public void InvertInput_flips_the_voltage_direction()
        {
            var c = Voltage(invert: true);
            Assert.Equal(1.0, PhidgetsLink.Map(c, 0.0), 9);
            Assert.Equal(0.75, PhidgetsLink.Map(c, 0.25), 9);
            Assert.Equal(0.0, PhidgetsLink.Map(c, 1.0), 9);
        }

        [Fact]
        public void CurvePower_above_one_is_a_slow_start_and_below_one_a_fast_start()
        {
            Assert.Equal(0.25, PhidgetsLink.Map(Voltage(power: 2.0), 0.5), 9);
            Assert.Equal(System.Math.Sqrt(0.25), PhidgetsLink.Map(Voltage(power: 0.5), 0.25), 9);
        }

        [Fact]
        public void Invert_is_applied_before_the_curve()
            => Assert.Equal(0.75 * 0.75, PhidgetsLink.Map(Voltage(invert: true, power: 2.0), 0.25), 9);

        [Fact]
        public void Non_positive_CurvePower_is_ignored_and_treated_as_linear()
        {
            Assert.Equal(0.5, PhidgetsLink.Map(Voltage(power: 0), 0.5), 9);
            Assert.Equal(0.5, PhidgetsLink.Map(Voltage(power: -2), 0.5), 9);
        }

        [Fact]
        public void A_reversed_input_range_behaves_like_an_inverted_input()
        {
            var c = Voltage(inMin: 1, inMax: 0);
            Assert.Equal(0.75, PhidgetsLink.Map(c, 0.25), 9);
        }

        [Fact]
        public void A_zero_width_input_range_does_not_divide_by_zero()
            => Assert.Equal(0.3, PhidgetsLink.Map(Voltage(inMin: 2, inMax: 2, outMin: 0.3, outMax: 0.9), 2.0), 9);

        [Fact]
        public void OutputMin_above_OutputMax_reverses_the_output()
        {
            var c = Voltage(outMin: 1.0, outMax: 0.0);
            Assert.Equal(1.0, PhidgetsLink.Map(c, 0.0), 9);
            Assert.Equal(0.0, PhidgetsLink.Map(c, 1.0), 9);
        }

        [Fact]
        public void Duty_is_always_clamped_to_0_1()
        {
            Assert.Equal(1.0, PhidgetsLink.Map(Voltage(outMin: 0, outMax: 3), 1.0), 9);
            Assert.Equal(0.0, PhidgetsLink.Map(Voltage(outMin: -2, outMax: 0), 0.0), 9);
        }

        // ── Digital source ────────────────────────────────────────────────────

        [Fact]
        public void Digital_on_maps_to_OutputMax_and_off_to_OutputMin()
        {
            var c = Digital(outMin: 0.1, outMax: 0.9);
            Assert.Equal(0.9, PhidgetsLink.Map(c, 1), 9);
            Assert.Equal(0.1, PhidgetsLink.Map(c, 0), 9);
        }

        [Fact]
        public void Digital_InvertInput_swaps_on_and_off()
        {
            var c = Digital(invert: true);
            Assert.Equal(0.0, PhidgetsLink.Map(c, 1), 9);
            Assert.Equal(1.0, PhidgetsLink.Map(c, 0), 9);
        }

        [Fact]
        public void Digital_threshold_is_one_half()
        {
            Assert.Equal(1.0, PhidgetsLink.Map(Digital(), 0.5), 9);
            Assert.Equal(0.0, PhidgetsLink.Map(Digital(), 0.49), 9);
        }

        [Fact]
        public void Digital_ignores_the_voltage_range_and_curve_settings()
        {
            var c = Digital();
            c.InputMin = 3; c.InputMax = 9; c.CurvePower = 4;
            Assert.Equal(1.0, PhidgetsLink.Map(c, 1), 9);
        }

        // ── Lifecycle (no hardware attached) ──────────────────────────────────

        [Fact]
        public void Keys_describe_the_input_and_the_output_channel()
        {
            var link = new PhidgetsLink(new PhidgetsLinkInst
            { Serial = 10, HubPort = 2, Channel = 3, OutSerial = 20, OutHubPort = 4, OutChannel = 5 });
            Assert.Equal("10:2:3", link.InputKey);
            Assert.Equal("20:4:5", link.OutputKey);
            Assert.False(link.IsRunning);
            Assert.Null(link.LastError);
        }

        [Fact]
        public void Stop_before_Start_is_harmless()
        {
            var link = new PhidgetsLink(new PhidgetsLinkInst());
            link.Stop();
            link.Disconnect();
            Assert.False(link.IsRunning);
        }

        [Fact]
        [Trait("Category", "Slow")]   // waits for the 5 s Phidget open timeout
        public async Task Start_without_the_device_fails_cleanly_and_reports_the_error()
        {
            var link = new PhidgetsLink(new PhidgetsLinkInst
            {
                Serial = Sim.NextSerial(), HubPort = -1, Channel = 0,
                OutSerial = Sim.NextSerial(), OutHubPort = -1, OutChannel = 0,
            });
            var log = new LogCapture(link);

            bool started = await link.Start();

            Assert.False(started);
            Assert.False(link.IsRunning);
            Assert.False(string.IsNullOrEmpty(link.LastError));
            Assert.True(log.Any("Error starting link"), log.ToString());
        }
    }
}
