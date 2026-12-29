using System;
using System.Reflection;
using Phidget22.Events;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>PhidgetsEncoderInst (rotary encoder -> ProSim increment) at runtime.</summary>
    public class PhidgetsEncoderTests
    {
        private PhidgetsEncoder _enc;
        private LogCapture _log;

        private void Make(double scale = 1, Func<bool> shouldUpdate = null, bool enabled = true)
        {
            _enc = new PhidgetsEncoder(Sim.NextSerial(), -1, 0, "system.encoders.E_TEST", Sim.Connection, shouldUpdate);
            _enc.ScaleFactor = scale;
            _enc.Enabled = enabled;
            _log = new LogCapture(_enc);
        }

        private static EncoderPositionChangeEventArgs Change(int positionChange, double timeChange = 250)
            => (EncoderPositionChangeEventArgs)Activator.CreateInstance(typeof(EncoderPositionChangeEventArgs),
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                new object[] { positionChange, timeChange, false }, null);

        /// <summary>Feeds a position change to the encoder; returns the value it sent to ProSim, or null if it sent nothing.</summary>
        private int? Turn(int positionChange, double timeChange = 250)
        {
            int? sent = null;
            Action<int> onSent = v => sent = v;
            _enc.ValueSent += onSent;
            R.Call(_enc, "Encoder_PositionChange", new object(), Change(positionChange, timeChange));
            _enc.ValueSent -= onSent;
            return sent;
        }

        [Fact]
        [Trait("Category", "Regression")]
        public void A_turning_encoder_logs_a_total_now_and_then_not_every_report()
        {
            // 20 reports a second were 20 lines, each one written to disk on the Phidget22 event thread
            int was = PhidgetsEncoder.LogEveryMs;
            PhidgetsEncoder.LogEveryMs = 60000;
            try
            {
                Make(2);
                Turn(1);                                      // the first turn shows at once
                Assert.Contains(_log.Info, l => l.Contains("turned 1, sent 2"));
                for (int i = 0; i < 40; i++) Turn(1);
                Assert.Equal(1, _log.Count("Encoder >"));

                PhidgetsEncoder.LogEveryMs = 0;               // the time is up
                Turn(-1);
                Assert.Contains(_log.Info, l => l.Contains("turned 39, sent 78"));
                Assert.Equal(2, _log.Count("Encoder >"));
            }
            finally { PhidgetsEncoder.LogEveryMs = was; }
        }

        [Fact]
        public void Defaults_are_enabled_unit_scale_and_trigger_of_one()
        {
            Make();
            Assert.True(_enc.Enabled);
            Assert.Equal(1, _enc.PositionChangeTrigger);
            Assert.Equal("system.encoders.E_TEST", _enc.ProsimDataRef);
        }

        [Theory]
        [InlineData(1.0, 3, 3)]
        [InlineData(2.0, 3, 6)]
        [InlineData(1.0, -4, -4)]
        [InlineData(2.0, -4, -8)]
        public void Whole_scale_factors_scale_the_change(double scale, int change, int expected)
        {
            Make(scale);
            Assert.Equal(expected, Turn(change));
        }

        [Fact]
        public void A_fractional_scale_rounds_a_forward_turn_up()
        {
            Make(0.15);                                   // the scale used in config_sample.yaml
            Assert.Equal(1, Turn(1));                     // ceil(0.15)
            Assert.Equal(1, Turn(3));                     // ceil(0.45)
        }

        [Theory]
        [InlineData(0.15, 1)]
        [InlineData(0.15, 3)]
        [InlineData(0.5, 1)]
        [InlineData(0.4, 2)]
        [Trait("Category", "Regression")]
        public void Turning_back_gives_the_same_magnitude_as_turning_forward(double scale, int clicks)
        {
            // (int)Math.Ceiling(change * scale) rounds toward +infinity, so with a fractional scale every backward
            // click rounds to 0 (or one less than the forward value): the wheel can only move in one direction.
            Make(scale);
            var forward = Turn(clicks);
            var backward = Turn(-clicks);
            Assert.True(forward.HasValue && backward.HasValue && forward.Value == -backward.Value,
                $"scale {scale}, {clicks} clicks: forward sent {forward}, backward sent {backward}");
        }

        [Fact]
        public void A_disabled_encoder_sends_nothing()
        {
            Make(enabled: false);
            Assert.Null(Turn(5));
        }

        [Fact]
        public void The_shouldUpdate_gate_can_suppress_updates()
        {
            // The trim wheel passes () => currentVel == 0 so manual turning is ignored while the motor drives the wheel.
            bool allowed = false;
            Make(shouldUpdate: () => allowed);

            Assert.Null(Turn(2));
            allowed = true;
            Assert.Equal(2, Turn(2));
        }

        [Fact]
        public void Without_a_DataRef_turning_is_not_an_error()
        {
            _enc = new PhidgetsEncoder(Sim.NextSerial(), -1, 0, "test", Sim.Connection);
            _log = new LogCapture(_enc);
            Assert.Equal(2, Turn(2));
            Assert.Empty(_log.Errors);
        }

        [Fact]
        public void Closing_while_it_is_still_opening_is_not_an_error()
        {
            Make();
            Sim.Detached(() => _enc.Close());
            Assert.Empty(_log.Errors);
        }

        [Theory]
        [InlineData("E_MCP_HEADING", "system.encoders.E_MCP_HEADING")]
        [InlineData(" E_MCP_HEADING ", "system.encoders.E_MCP_HEADING")]
        [InlineData("system.encoders.E_MCP_HEADING", "system.encoders.E_MCP_HEADING")]   // saved by an older version
        [InlineData(null, "")]
        public void The_encoder_prefix_is_added_once(string configured, string expected)
            => Assert.Equal(expected, ProsimRefCatalog.WithPrefix(configured, ProsimRefCatalog.Encoders));

        [Theory]
        [InlineData("system.encoders.E_MCP_HEADING", "E_MCP_HEADING")]
        [InlineData("E_MCP_HEADING", "E_MCP_HEADING")]
        [InlineData(null, "")]
        public void The_editor_shows_and_saves_the_short_name(string configured, string expected)
            => Assert.Equal(expected, ProsimRefCatalog.WithoutPrefix(configured, ProsimRefCatalog.Encoders));

        [Theory]
        [InlineData(0, 0, 0, 1.0, "Connected: turn the encoder \u00B7 20 updates/s")]
        [InlineData(24, 4, 6, 0.25, "Position 24 \u00B7 last turn +4 \u00B7 at speed 0.25 would have sent +6 \u00B7 20 updates/s")]
        [InlineData(1, 1, 0, 0.3, "Position 1 \u00B7 last turn +1 \u00B7 at speed 0.3 would have sent 0 \u00B7 20 updates/s")]
        public void The_test_shows_what_the_turns_would_send(long position, int lastTurn, long sent, double speed, string expected)
            => Assert.Equal(expected, Form1.EncoderTestText(position, lastTurn, sent, speed, 20));

        [Theory]
        [InlineData(0.3, 1, 10, 3)]
        [InlineData(0.1, 1, 10, 1)]       // ten times 0.1 is a hair below 1
        [InlineData(0.3, -1, 10, -3)]
        [InlineData(2.5, 1, 2, 5)]
        [InlineData(-1, 1, 4, -4)]        // reversed
        [Trait("Category", "Regression")]
        public void A_mapped_encoder_adds_up_fractions_so_slow_turns_follow_the_speed_too(double speed, int counts, int turns, int expected)
        {
            // Each turn used to be rounded up by itself: at 0.3 a slow turn (1 count at a time) still sent 1 per count
            Make(speed);
            _enc.CarryFractions = true;
            int sent = 0;
            for (int i = 0; i < turns; i++) sent += Turn(counts) ?? 0;
            Assert.Equal(expected, sent);
        }

        [Fact]
        [Trait("Category", "Regression")]
        public void The_position_reported_on_open_is_not_a_turn()
        {
            // Seen on a HUB5000: every open starts with one event holding the hub's whole count (e.g. 19) and a time of 0
            Make();
            Assert.Null(Turn(19, timeChange: 0));
            Assert.Equal(2, Turn(2));
        }

        [Fact]
        public void Changing_the_speed_while_the_test_runs_applies_to_the_next_turn() => VoltageCurveUITests.WithForm(form =>
        {
            var speed = R.Get<SettingSlider>(form, "sldEncoderSpeed");
            speed.Value = 1;
            R.Call(form, "RestartEncoderTestCount");
            R.Call(form, "OnEncoderTestTurn", 10);
            Assert.Equal(10, R.Get<long>(form, "_encoderTestSent"));

            speed.Value = 0.3;
            R.Call(form, "OnEncoderTestTurn", 10);
            Assert.Equal(3, R.Get<long>(form, "_encoderTestSent"));

            R.Get<System.Windows.Forms.CheckBox>(form, "chkEncoderReversed").Checked = true;
            R.Call(form, "OnEncoderTestTurn", 10);
            Assert.Equal(-3, R.Get<long>(form, "_encoderTestSent"));
        });

        [Theory]
        [InlineData(0.3, false, 0.3)]
        [InlineData(0.3, true, -0.3)]
        [InlineData(-0.3, false, -0.3)]   // how the direction was reversed before there was a toggle
        [InlineData(0, false, 1)]         // not in the config
        [InlineData(0, true, -1)]
        public void The_direction_comes_from_the_toggle_or_a_negative_scale(double scale, bool reversed, double expected)
            => Assert.Equal(expected, PhidgetsEncoder.SpeedOf(new PhidgetsEncoderInst { ScaleFactor = scale, Reversed = reversed }));

        [Fact]
        public void The_test_says_when_nothing_is_on_the_port()
        {
            Assert.Equal("nothing is detected on port 0 of this hub", Form1.EncoderMissingReason(true, false, 0, 0));
            Assert.Equal("the hub is not reachable", Form1.EncoderMissingReason(false, false, 0, 0));
        }

        [Fact]
        public void A_missing_device_is_not_an_error_until_the_open_attempts_time_out()
        {
            Make();
            Assert.Empty(_log.Errors);
        }
    }

    /// <summary>PhidgetsButtonInst: an on-screen button that writes an on / off value to a ProSim dataref.</summary>
    public class PhidgetsButtonTests
    {
        private static (PhidgetsButton b, LogCapture log) Make(object on, object off, string prosimRef = "system.switches.S_BTN")
        {
            var b = new PhidgetsButton(0, "Test Button", Sim.Connection, prosimRef, on, off);
            return (b, new LogCapture(b));
        }

        [Fact]
        public void Constructor_stores_the_name_ref_and_values()
        {
            var (b, _) = Make(2, 1);
            Assert.Equal("Test Button", b.Name);
            Assert.Equal("system.switches.S_BTN", b.ProsimDataRef);
            Assert.Equal(2, b.InputValue);
            Assert.Equal(1, b.OffInputValue);
        }

        [Theory]
        [InlineData("S_GP", "system.switches.S_GP")]                     // short name: a switch
        [InlineData(" S_GP ", "system.switches.S_GP")]
        [InlineData("system.switches.S_GP", "system.switches.S_GP")]     // full name: used as is
        [InlineData("system.gates.B_PAUSE", "system.gates.B_PAUSE")]
        public void FullRef_prefixes_only_short_names(string configured, string expected)
        {
            Assert.Equal(expected, PhidgetsButton.FullRef(configured));
        }

        [Fact]
        public void A_null_off_value_defaults_to_zero()
        {
            var (b, _) = Make(1, null);
            Assert.Equal(0, b.OffInputValue);
        }

        [Fact]
        public void Pressing_sends_the_on_value()
        {
            var (b, log) = Make(2, 0);
            b.StateChangeOn(this, EventArgs.Empty);
            Assert.True(log.Any("Button Ref On: system.switches.S_BTN - inputValue: 2"), log.ToString());
            Assert.Empty(log.Errors);
        }

        [Fact]
        public void Releasing_sends_the_off_value()
        {
            var (b, log) = Make(2, 1);
            b.StateChangeOff(this, EventArgs.Empty);
            Assert.True(log.Any("Button Ref Off: system.switches.S_BTN - offInputValue 1"), log.ToString());
            Assert.Empty(log.Errors);
        }

        [Fact]
        public void Boolean_values_are_supported_for_the_pause_button()
        {
            // The device service creates the Pause button as ("simulator.pause", true, false).
            var (b, log) = Make(true, false, "simulator.pause");
            b.StateChangeOn(this, EventArgs.Empty);
            b.StateChangeOff(this, EventArgs.Empty);
            Assert.True(log.Any("inputValue: True"));
            Assert.True(log.Any("offInputValue False"));
            Assert.Empty(log.Errors);
        }
    }
}
