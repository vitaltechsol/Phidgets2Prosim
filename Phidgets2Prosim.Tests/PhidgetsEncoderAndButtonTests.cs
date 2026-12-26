using System;
using System.Reflection;
using System.Text.RegularExpressions;
using Phidget22.Events;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>PhidgetsEncoderInst (rotary encoder -> ProSim increment) at runtime.</summary>
    public class PhidgetsEncoderTests : IDisposable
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

        public void Dispose() => PhidgetDevice.CancelPendingOpens();

        private static EncoderPositionChangeEventArgs Change(int positionChange)
            => (EncoderPositionChangeEventArgs)Activator.CreateInstance(typeof(EncoderPositionChangeEventArgs),
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null,
                new object[] { positionChange, 0.01, false }, null);

        private static readonly Regex SentRx = new Regex(@"Encoder > \S+ to (-?\d+) \((-?\d+)\)");

        /// <summary>Feeds a position change to the encoder; returns the value it sent to ProSim, or null if it sent nothing.</summary>
        private int? Turn(int positionChange)
        {
            _log.Clear();
            R.Call(_enc, "Encoder_PositionChange", new object(), Change(positionChange));
            foreach (var l in _log.Info)
            {
                var m = SentRx.Match(l);
                if (m.Success) return int.Parse(m.Groups[2].Value);
            }
            return null;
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
