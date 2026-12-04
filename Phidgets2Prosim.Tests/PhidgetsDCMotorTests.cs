using System;
using System.Threading.Tasks;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>PhidgetsDCMotorInst at runtime (hardware parts need an attached motor; the logic around it does not).</summary>
    public class PhidgetsDCMotorTests : IDisposable
    {
        private readonly PhidgetsDCMotor _m = new PhidgetsDCMotor(Sim.NextSerial(), -1, Sim.Connection,
            new MotorTuningOptions { TickMs = 5, MaxVelocity = 0.5 });
        private readonly LogCapture _log;

        public PhidgetsDCMotorTests() { _log = new LogCapture(_m); }

        public void Dispose() => _m.Dispose();

        [Fact]
        public void Constructor_sets_the_wiring_and_defaults()
        {
            Assert.Equal(0, _m.Channel);                    // a DC motor is always channel 0 of its port
            Assert.Equal(-1, _m.HubPort);
            Assert.Equal(1.0, _m.TargetBrakingStrength);
            Assert.False(_m.Reversed);
            Assert.Equal(0.0, _m.CurrentVelocity);
            Assert.Equal(0.5, _m.Tuning.MaxVelocity);
        }

        [Fact]
        public void ApplyVelocity_is_ignored_while_the_motor_is_not_attached()
        {
            _m.Reversed = true;
            _m.ApplyVelocity(0.5);
            Assert.Equal(0.0, _m.CurrentVelocity);          // nothing was sent, nothing recorded
            Assert.Empty(_log.Errors);
        }

        [Fact]
        public void SubscribeTargetRef_ignores_blank_names_and_announces_real_ones()
        {
            _m.SubscribeTargetRef("");
            _m.SubscribeTargetRef("   ");
            Assert.False(_log.Any("Subscribed"));

            _m.SubscribeTargetRef("system.gauge.G_PED_ELEV_TRIM");
            Assert.True(_log.Any("Subscribed to target ref: system.gauge.G_PED_ELEV_TRIM"));
        }

        [Fact]
        public void A_target_from_ProSim_becomes_the_position_the_controller_chases()
        {
            Sim.Deliver(_m, "DataRef_onTargetChange", "system.gauge.G_PED_ELEV_TRIM", 8.5);
            Assert.Equal(8.5, R.Get<double>(_m, "_latestMappedTarget"));
        }

        [Fact]
        public void A_target_given_as_an_integer_is_accepted()
        {
            Sim.Deliver(_m, "DataRef_onTargetChange", "system.gauge.G_X", 3);
            Assert.Equal(3.0, R.Get<double>(_m, "_latestMappedTarget"));
        }

        [Fact]
        public void An_unreadable_target_is_logged_and_does_not_throw()
        {
            Sim.Deliver(_m, "DataRef_onTargetChange", "system.gauge.G_X", "garbage");
            Assert.True(_log.Any("DataRef_onTargetChange error"), _log.ToString());
        }

        [Fact]
        public async Task InitializeAsync_pairs_the_voltage_input_as_the_position_feedback()
        {
            var vin = Sim.Detached(() => new PhidgetsVoltageInput(Sim.NextSerial(), -1, 0, Sim.Connection, "", "",
                new[] { 0.0, 1.0 }, new[] { 0.0, 17.0 }, InterpolationMode.Linear));
            var m = new RecordingMotor { VoltageInput = vin };
            var log = new LogCapture(m);

            await m.InitializeAsync();

            Assert.True(log.Any("DC Motor paired to Voltage Input"));
        }

        [Fact]
        [Trait("Category", "Regression")]
        public void Pause_does_not_throw_when_the_motor_is_not_attached()
        {
            // Pause writes _motor.TargetVelocity with no try/catch (unlike Disconnect / ApplyVelocity), so it throws
            // PhidgetException when the channel is closed or detached. (PhidgetsDCMotor.Pause is currently not called by the UI.)
            var ex = Record.Exception(() => _m.Pause(true));
            Assert.True(ex == null, "Pause threw " + ex?.GetType().Name + ": " + ex?.Message);
        }

        [Fact]
        public void Disconnect_without_an_open_channel_is_harmless_and_zeroes_the_velocity()
        {
            _m.Disconnect();
            Assert.Equal(0.0, _m.CurrentVelocity);
            Assert.Empty(_log.Errors);
        }
    }
}
