using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>The tuning sliders shared by the BL DC and DC motor editors.</summary>
    public class MotorTuningSlidersTests
    {
        private static readonly MotorTuningSliders.Range[] Ranges =
        {
            new MotorTuningSliders.Range("MaxVelocity",   0.05, 1,   0.01,  0, 1),
            new MotorTuningSliders.Range("MinVelocity",   0,    0.8, 0.01,  0, 1),
            new MotorTuningSliders.Range("DeadbandEnter", 0,    0.1, 0.001, 0, 10000, ofSpan: true),
            new MotorTuningSliders.Range("Kp",            0,    1,   0.005, 0, 100),
            new MotorTuningSliders.Range("TickMs",        10,   100, 1,     5, 1000),
        };

        private static MotorTuningSliders Make()
        {
            var t = new MotorTuningSliders(Ranges, MotorBase.DefaultTuning);
            foreach (var r in Ranges) t.Create(r.Prop);
            return t;
        }

        [Fact]
        public void Untouched_sliders_write_nothing_and_changed_ones_their_value()
        {
            var t = Make();
            var opts = t.Read();
            Assert.Null(opts.Kp);
            Assert.Null(opts.TickMs);

            t.Sliders["Kp"].Value = 0.2;
            t.Sliders["TickMs"].Value = 40;
            opts = t.Read();
            Assert.Equal(0.2, opts.Kp);
            Assert.Equal(40, opts.TickMs);   // an int setting stays an int
        }

        [Fact]
        public void Reading_into_saved_options_keeps_what_the_sliders_do_not_cover()
        {
            var t = Make();
            var saved = new MotorTuningOptions { SetpointSlewPerTick = 0.3, Kp = 0.4 };
            t.Read(saved);
            Assert.Equal(0.3, saved.SetpointSlewPerTick);
            Assert.Null(saved.Kp);   // back at the default on screen: not written
        }

        [Fact]
        public void Loading_shows_saved_values_and_keeps_ones_beyond_the_usual_limits()
        {
            var t = Make();
            t.Load(new MotorTuningOptions { Kp = 250 });
            Assert.Equal(250, t.Sliders["Kp"].Value);
            Assert.Equal(250, t.Read().Kp);

            t.Load(null);   // another motor: everything back to the defaults
            Assert.Equal(MotorBase.DefaultTuning.Kp, t.Sliders["Kp"].Value);
            Assert.Equal(100, t.Sliders["Kp"].HardMax);
        }

        [Fact]
        public void Position_sliders_follow_the_span_of_the_feedback()
        {
            var t = Make();
            Assert.Equal(0.1, t.Sliders["DeadbandEnter"].RangeMax, 6);

            t.Sliders["DeadbandEnter"].Value = 0.05;
            t.SetPositionSpan(17);   // output points 0..17
            Assert.Equal(1.7, t.Sliders["DeadbandEnter"].RangeMax, 6);
            Assert.Equal(0.05, t.Sliders["DeadbandEnter"].Value);   // the value is kept
            Assert.Equal(1, t.Sliders["Kp"].RangeMax);              // not in position units: unchanged
        }

        [Fact]
        public void Speed_sliders_take_the_controller_limits()
        {
            var t = Make();
            t.Sliders["MaxVelocity"].Value = 0.9;
            t.SetVelocityLimits(-1, 0.6);   // a controller reports -1..0.6: speeds are magnitudes

            Assert.Equal(0, t.Sliders["MaxVelocity"].HardMin);
            Assert.Equal(0.6, t.Sliders["MaxVelocity"].HardMax);
            Assert.Equal(0.6, t.Sliders["MaxVelocity"].Value);
            Assert.Equal(0.6, t.Sliders["MinVelocity"].RangeMax);
        }
    }
}
