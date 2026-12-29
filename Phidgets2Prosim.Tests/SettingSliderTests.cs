using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>The slider used for the BL DC motor settings: a sensible slider span, wider hard limits, a default.</summary>
    public class SettingSliderTests
    {
        [Fact]
        public void It_starts_at_the_default_which_is_not_written_to_the_config()
        {
            using (var s = new SettingSlider(0, 1, 0.01, 0.3))
            {
                Assert.Equal(0.3, s.Value);
                Assert.True(s.IsDefault);
                Assert.Null(s.ValueIfChanged);

                s.Value = 0.45;
                Assert.Equal(0.45, s.ValueIfChanged);
            }
        }

        [Fact]
        public void A_value_beyond_the_slider_but_within_the_hard_limits_is_kept()
        {
            using (var s = new SettingSlider(10, 100, 1, 20, hardMin: 5, hardMax: 1000))
            {
                s.Value = 400;
                Assert.Equal(400, s.Value);
                s.Value = 5000;
                Assert.Equal(1000, s.Value);   // clamped to the hard limit
                s.Value = 1;
                Assert.Equal(5, s.Value);
            }
        }

        [Fact]
        public void Values_are_rounded_to_the_step()
        {
            using (var s = new SettingSlider(0, 0.05, 0.0005, 0))
            {
                s.Value = 0.012345;
                Assert.Equal(0.0123, s.Value);
            }
        }

        [Fact]
        public void A_saved_value_with_more_digits_is_kept_until_the_slider_is_changed()
        {
            using (var s = new SettingSlider(0.05, 10, 0.001, 1, hardMin: 0.001, hardMax: 100))
            {
                s.Value = 0.0625;
                Assert.Equal(0.0625, s.ValueOr(0.0625));
                s.Value = 0.0005;                          // below the limit
                Assert.Equal(0.0005, s.ValueOr(0.0005));
                s.Value = 0.3;
                Assert.Equal(0.3, s.ValueOr(0.0625));
            }
        }

        [Fact]
        public void Narrower_hardware_limits_pull_the_value_and_the_slider_in()
        {
            using (var s = new SettingSlider(0.1, 100, 0.01, 0.8, 0.1, 100, logarithmic: true))
            {
                s.Value = 80;
                int changes = 0;
                s.ValueChanged += (o, e) => changes++;

                s.SetLimits(0.5, 50);   // what this controller reports
                Assert.Equal(50, s.Value);
                Assert.Equal(1, changes);
                Assert.Equal(0.5, s.RangeMin);
                Assert.Equal(50, s.RangeMax);
            }
        }

        [Fact]
        public void Setting_the_same_value_raises_no_change()
        {
            using (var s = new SettingSlider(0, 254, 1, 127, showReset: false))
            {
                int changes = 0;
                s.ValueChanged += (o, e) => changes++;
                s.Value = 127;
                s.Value = 130;
                s.Value = 130;
                Assert.Equal(1, changes);
            }
        }
    }
}
