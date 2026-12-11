using System;
using System.Collections.Generic;
using System.Threading;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// PhidgetsVoltageInputInst at runtime: an analog input (ratio or volts) scaled through InputPoints/OutputPoints and
    /// sent to a ProSim analog dataref, with an optional on/off switch dataref that follows "value == 0".
    /// Voltage readings are delivered by calling the same private handler the Phidget event calls.
    /// </summary>
    public class PhidgetsVoltageInputTests : IDisposable
    {
        private PhidgetsVoltageInput _vi;
        private LogCapture _log;

        private void Make(double[] inPts = null, double[] outPts = null, InterpolationMode mode = InterpolationMode.Linear,
                          double power = 2.0, string prosimRef = "system.analog.A_TEST", string onOffRef = "", bool useRange = false)
        {
            _vi = Sim.Detached(() => new PhidgetsVoltageInput(Sim.NextSerial(), -1, 0, Sim.Connection,
                prosimRef, onOffRef,
                inPts ?? new[] { 0.0, 1.0 }, outPts ?? new[] { 0.0, 255.0 },
                mode, power, 50, 0.002, useRange));
            _log = new LogCapture(_vi);
        }

        public void Dispose()
        {
            PhidgetDevice.CancelPendingOpens();     // Channels are not closed here: Close() issued right after Open() started can block inside Phidget22.
        }

        private void Reading(double x) => R.Call(_vi, "UpdateValue", x);

        // ── Scaling ───────────────────────────────────────────────────────────

        [Theory]
        [InlineData(0.0, 0.0)]
        [InlineData(0.5, 127.5)]
        [InlineData(1.0, 255.0)]
        public void Linear_reading_is_scaled_to_the_output_range(double reading, double expected)
        {
            Make();
            Reading(reading);
            Assert.Equal(expected, _vi.ScaledValue, 9);
        }

        [Fact]
        public void Multi_point_curve_is_followed()
        {
            // Like the DC-motor trim-position feedback: raw ratio -> engineering units.
            Make(new[] { 0.164, 0.292, 0.411, 0.55, 0.616 }, new[] { 0.0, 5, 10, 15, 17 });
            Reading(0.411);
            Assert.Equal(10.0, _vi.ScaledValue, 9);
            Reading(0.0);
            Assert.Equal(0.0, _vi.ScaledValue);
            Reading(0.9);
            Assert.Equal(17.0, _vi.ScaledValue);
        }

        [Fact]
        public void Curve_and_spline_modes_are_used_when_configured()
        {
            Make(mode: InterpolationMode.Curve, power: 2.0);
            Reading(0.5);
            Assert.Equal(63.75, _vi.ScaledValue, 9);

            Make(mode: InterpolationMode.Spline);
            Reading(0.5);
            Assert.Equal(127.5, _vi.ScaledValue, 6);
        }

        [Fact]
        public void The_value_sent_to_ProSim_is_the_rounded_scaled_value()
        {
            Make();
            var sent = Sent();
            Reading(0.5);                       // 127.5
            Assert.Equal(new[] { 128 }, sent);
        }

        private List<int> Sent()
        {
            var sent = new List<int>();
            _vi.ValueSent += sent.Add;
            return sent;
        }

        [Fact]
        public void A_reading_that_rounds_to_the_value_ProSim_has_is_not_sent_again()
        {
            Make(new[] { 0.0, 1.0 }, new[] { 0.0, 100.0 });
            var sent = Sent();
            R.Set(_vi, "_lastWritten", (int?)50);   // ProSim has 50
            Reading(0.501);                         // 50.1 -> 50: not sent
            Reading(0.503);                         // 50.3 -> 50: not sent
            Reading(0.512);                         // 51.2 -> 51: sent
            Assert.Equal(new[] { 51 }, sent);
        }

        [Fact]
        [Trait("Category", "Regression")]
        public void RoundUp_rounds_halves_upward()
        {
            // RoundUp uses Math.Round(x) which is banker's rounding: 2.5 -> 2, 0.5 -> 0, but 1.5 -> 2 and 3.5 -> 4.
            Make(new[] { 0.0, 10.0 }, new[] { 0.0, 10.0 });
            var sent = Sent();
            Reading(2.5);
            Assert.Equal(new[] { 3 }, sent);
        }

        [Fact]
        public void Readings_are_not_logged_one_by_one()
        {
            // A lever reports up to 20 readings a second and every log line is a disk write on the Phidget event thread
            Make();
            Reading(0.25);
            Reading(0.75);
            Assert.False(_log.Any("~~>"), _log.ToString());
        }

        // ── ScaledValue event ─────────────────────────────────────────────────

        [Fact]
        public void onScaledValueChanged_fires_only_when_the_scaled_value_changes()
        {
            Make();
            var seen = new List<double>();
            _vi.onScaledValueChanged += seen.Add;

            Reading(0.5);
            Reading(0.5);
            Reading(1.0);
            Reading(1.0);

            Assert.Equal(new[] { 127.5, 255.0 }, seen);
        }

        [Fact]
        public void A_reading_that_scales_to_the_initial_zero_does_not_fire_the_event()
        {
            Make();
            int calls = 0;
            _vi.onScaledValueChanged += d => calls++;
            Reading(0.0);
            Assert.Equal(0, calls);
        }

        [Fact]
        public void Without_a_ProSim_ref_the_value_is_still_scaled_and_published_for_motor_feedback_but_nothing_is_sent()
        {
            Make(prosimRef: "");
            double seen = -1;
            _vi.onScaledValueChanged += d => seen = d;

            Reading(1.0);

            Assert.Equal(255.0, seen);
            Assert.False(_log.Any("~~>"));
        }

        // ── On/off companion ref (debounced) ──────────────────────────────────

        [Fact]
        public void The_on_off_ref_is_set_to_0_when_the_scaled_value_is_0_and_1_otherwise_after_the_debounce()
        {
            Make(onOffRef: "system.switches.S_LATCH");

            Reading(0.0);
            Assert.True(_log.WaitForText("|| OnOffRef: system.switches.S_LATCH", 2000));
            Assert.True(_log.Any("Ch 0: 0 || OnOffRef"), _log.ToString());

            _log.Clear();
            Reading(0.5);
            Assert.True(_log.WaitForText("|| OnOffRef", 2000));
            Assert.True(_log.Any("Ch 0: 1 || OnOffRef"), _log.ToString());
        }

        [Fact]
        public void A_burst_of_readings_produces_a_single_on_off_update_with_the_final_state()
        {
            Make(onOffRef: "system.switches.S_LATCH");

            Reading(0.2); Thread.Sleep(30);
            Reading(0.4); Thread.Sleep(30);
            Reading(0.0);

            Assert.True(_log.WaitForText("|| OnOffRef", 2000));
            Thread.Sleep(350);                        // allow any (wrong) second update to show up

            Assert.Equal(1, _log.Count("|| OnOffRef"));
            Assert.True(_log.Any("Ch 0: 0 || OnOffRef"));
        }

        [Fact]
        public void No_on_off_update_when_no_on_off_ref_is_configured()
        {
            Make();
            Reading(0.5);
            Thread.Sleep(350);
            Assert.False(_log.Any("OnOffRef"));
        }

        // ── Construction / lifecycle ──────────────────────────────────────────

        [Fact]
        public void Constructor_records_the_configuration()
        {
            Make(new[] { 0.0, 2.0 }, new[] { 0.0, 100.0 }, InterpolationMode.Curve, 3.0, "system.analog.A_X", "system.switches.S_X", useRange: true);
            Assert.Equal("system.analog.A_X", _vi.ProsimDataRef);
            Assert.Equal("system.switches.S_X", _vi.ProsimDataRefOnOff);
            Assert.Equal(new[] { 0.0, 2.0 }, _vi.InputPoints);
            Assert.Equal(new[] { 0.0, 100.0 }, _vi.OutputPoints);
            Assert.Equal(InterpolationMode.Curve, _vi.InterpolationMode);
            Assert.Equal(3.0, _vi.CurvePower);
            Assert.Equal(50, _vi.DataInterval);
            Assert.Equal(0.002, _vi.MinChangeTriggerValue);
            Assert.True(_vi.UseRange);
            Assert.True(_vi.RoundUp);
        }

        [Fact]
        public void Range_mode_opens_a_voltage_input_instead_of_a_ratio_input()
        {
            Make(useRange: true);
            Assert.True(_vi.UseRange);
            Assert.Empty(_log.Errors);          // opening is asynchronous; a missing device only errors after the open timeout
        }

        [Fact]
        public void Close_and_Reconnect_on_a_channel_that_never_attached_do_not_throw()
        {
            Make();
            System.Threading.Thread.Sleep(500);            // let Open(5000) settle; Close() racing its start can block
            _vi.Close();
            Sim.Detached(() => _vi.Reconnect());           // Reconnect starts another async void Open()
            System.Threading.Thread.Sleep(500);
            _vi.Close();
        }

        [Fact]
        [Trait("Category", "Regression")]
        public void Fewer_than_two_curve_points_do_not_throw_from_the_Phidget_event_handler()
        {
            // The loader does not validate InputPoints/OutputPoints. Interpolate throws ArgumentException, and
            // UpdateValue calls it outside any try/catch, i.e. an exception on Phidget22's event thread for every reading.
            Make(new[] { 0.5 }, new[] { 100.0 });

            var ex = Record.Exception(() => Reading(0.3));

            Assert.True(ex == null, "UpdateValue threw " + ex?.GetType().Name + ": " + ex?.Message);
        }
    }
}
