using System;
using System.Diagnostics;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// PhidgetsOutputInst / PhidgetsAudioInst at runtime: a value-driven indicator.
    /// ProSim sends 0 = off, 1 = dim, 2 = on, 3 = blink slow, 4 = blink fast.
    /// </summary>
    public class PhidgetsOutputIndicatorTests
    {
        private static void AssertDuties(OutputRig rig, params (bool on, double duty)[] expected)
        {
            var actual = rig.Log.Duties().Select(d => (d.On, d.Value)).ToArray();
            Assert.True(expected.SequenceEqual(actual),
                $"expected [{string.Join(", ", expected)}] but got [{string.Join(", ", actual)}]\n{rig.Log}");
        }

        // ── Basic value mapping ───────────────────────────────────────────────

        [Fact]
        public async Task Value_0_turns_the_output_off()
        {
            using (var rig = OutputRig.Indicator())
            {
                await rig.Value(0);
                AssertDuties(rig, (false, 0.0));
            }
        }

        [Fact]
        public async Task Value_1_dims_the_output()
        {
            using (var rig = OutputRig.Indicator())
            {
                await rig.Value(1);
                AssertDuties(rig, (true, 0.7));
            }
        }

        [Fact]
        public async Task Value_2_turns_the_output_fully_on()
        {
            using (var rig = OutputRig.Indicator())
            {
                await rig.Value(2);
                AssertDuties(rig, (true, 1.0));
            }
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(5)]
        [InlineData(99)]
        public async Task Unknown_values_are_ignored(int v)
        {
            using (var rig = OutputRig.Indicator())
            {
                await rig.Value(v);
                Assert.Empty(rig.Log.Duties());
                Assert.Empty(rig.Log.Errors);
            }
        }

        [Fact]
        public async Task A_sequence_of_values_produces_the_matching_commands()
        {
            using (var rig = OutputRig.Indicator())
            {
                await rig.Value(2);
                await rig.Value(1);
                await rig.Value(0);
                AssertDuties(rig, (true, 1.0), (true, 0.7), (false, 0.0));
            }
        }

        [Fact]
        public async Task Values_are_accepted_as_any_numeric_type()
        {
            using (var rig = OutputRig.Indicator())
            {
                await rig.Value(2.0);
                await rig.Value((short)0);
                await rig.Value("1");
                AssertDuties(rig, (true, 1.0), (false, 0.0), (true, 0.7));
            }
        }

        [Fact]
        public async Task A_non_numeric_value_is_logged_as_an_error_and_does_not_throw()
        {
            using (var rig = OutputRig.Indicator())
            {
                await rig.Value("not a number");
                Assert.Empty(rig.Log.Duties());
                Assert.True(rig.Log.Any("DataRef_onDataChange failed"), rig.Log.ToString());
            }
        }

        // ── ValueOn / ValueOff / ValueDim ─────────────────────────────────────

        [Fact]
        public async Task Configured_on_off_and_dim_levels_are_used()
        {
            using (var rig = OutputRig.Indicator(configure: o => { o.ValueOn = 0.8; o.ValueOff = 0.1; o.ValueDim = 0.3; }))
            {
                await rig.Value(2);
                await rig.Value(1);
                await rig.Value(0);
                AssertDuties(rig, (true, 0.8), (true, 0.3), (false, 0.1));
            }
        }

        // ── Inverse ───────────────────────────────────────────────────────────

        [Fact]
        public async Task Inverse_turns_the_output_on_when_prosim_says_off_and_off_when_prosim_says_on()
        {
            using (var rig = OutputRig.Indicator(configure: o => o.Inverse = true))
            {
                await rig.Value(0);   // ProSim off -> output ON
                await rig.Value(2);   // ProSim on  -> output OFF
                await rig.Value(1);   // dim stays dim
                AssertDuties(rig, (true, 1.0), (false, 0.0), (true, 0.7));
            }
        }

        // ── Delay / MaxTimeOn ─────────────────────────────────────────────────

        [Fact]
        public async Task DelayOn_postpones_turning_on()
        {
            using (var rig = OutputRig.Indicator(configure: o => o.Delay = 200))
            {
                var sw = Stopwatch.StartNew();
                await rig.Value(2);
                Assert.True(sw.ElapsedMilliseconds >= 180, $"turned on after only {sw.ElapsedMilliseconds} ms");
                AssertDuties(rig, (true, 1.0));
            }
        }

        [Fact]
        public async Task DelayOn_does_not_delay_turning_off()
        {
            using (var rig = OutputRig.Indicator(configure: o => o.Delay = 300))
            {
                var sw = Stopwatch.StartNew();
                await rig.Value(0);
                Assert.True(sw.ElapsedMilliseconds < 200, $"off took {sw.ElapsedMilliseconds} ms");
            }
        }

        [Fact]
        public async Task MaxTimeOn_turns_the_output_off_again_after_the_time()
        {
            using (var rig = OutputRig.Indicator(configure: o => o.MaxTimeOn = 150))
            {
                await rig.Value(2);                       // returns once the on-time has elapsed
                var d = rig.Log.Duties();
                Assert.Equal(2, d.Count);
                Assert.True(d[0].On);
                Assert.False(d[1].On);
                Assert.True(d[1].AtMs - d[0].AtMs >= 130, $"on for only {d[1].AtMs - d[0].AtMs} ms");
            }
        }

        [Fact]
        public async Task MaxTimeOn_off_uses_the_configured_off_level()
        {
            using (var rig = OutputRig.Indicator(configure: o => { o.MaxTimeOn = 60; o.ValueOff = 0.2; }))
            {
                await rig.Value(2);
                AssertDuties(rig, (true, 1.0), (false, 0.2));
            }
        }

        // ── Blinking ──────────────────────────────────────────────────────────

        private static CancellationTokenSource Blink(PhidgetsOutput o) => R.Get<CancellationTokenSource>(o, "blinkCancellation");

        [Theory]
        [InlineData(3)]
        [InlineData(4)]
        public async Task Values_3_and_4_start_blinking(int v)
        {
            using (var rig = OutputRig.Indicator())
            {
                await rig.Value(v);
                Assert.NotNull(Blink(rig.Out));
                Assert.False(Blink(rig.Out).IsCancellationRequested);
            }
        }

        [Fact]
        public async Task Repeated_blink_values_do_not_start_a_second_blinker()
        {
            using (var rig = OutputRig.Indicator())
            {
                await rig.Value(4);
                var first = Blink(rig.Out);
                await rig.Value(4);
                Assert.Same(first, Blink(rig.Out));
            }
        }

        [Fact]
        public async Task Value_0_stops_a_running_blink()
        {
            using (var rig = OutputRig.Indicator())
            {
                await rig.Value(4);
                var cts = Blink(rig.Out);
                await rig.Value(0);
                Assert.True(cts.IsCancellationRequested);
                Assert.Null(Blink(rig.Out));
            }
        }

        [Fact]
        [Trait("Category", "Regression")]
        public async Task Value_2_steady_on_stops_a_running_blink()
        {
            // After 3/4 (blinking) ProSim sets the indicator to steady ON. TurnOn(ValueOn) is issued but the
            // blink loop is never cancelled, so it keeps toggling the duty cycle and the lamp keeps flashing.
            using (var rig = OutputRig.Indicator())
            {
                await rig.Value(4);
                var cts = Blink(rig.Out);
                await rig.Value(2);
                Assert.True(cts.IsCancellationRequested, "blink loop is still running after the output was set to steady ON");
            }
        }

        [Fact]
        [Trait("Category", "Regression")]
        public async Task Value_1_dim_stops_a_running_blink()
        {
            using (var rig = OutputRig.Indicator())
            {
                await rig.Value(3);
                var cts = Blink(rig.Out);
                await rig.Value(1);
                Assert.True(cts.IsCancellationRequested, "blink loop is still running after the output was set to dim");
            }
        }

        [Fact]
        [Trait("Category", "Regression")]
        public async Task Inverse_value_0_which_means_steady_on_stops_a_running_blink()
        {
            using (var rig = OutputRig.Indicator(configure: o => o.Inverse = true))
            {
                await rig.Value(4);
                var cts = Blink(rig.Out);
                await rig.Value(0);
                Assert.True(cts.IsCancellationRequested, "blink loop is still running after the inverted output was set steady");
            }
        }

        [Fact]
        [Trait("Category", "Regression")]
        public async Task Switching_from_fast_blink_to_slow_blink_changes_the_blinker()
        {
            // The guard "if (blinkCancellation == null)" means a running fast blinker is never replaced by the slow one.
            using (var rig = OutputRig.Indicator())
            {
                await rig.Value(4);
                var fast = Blink(rig.Out);
                await rig.Value(3);
                Assert.True(fast.IsCancellationRequested || !ReferenceEquals(fast, Blink(rig.Out)),
                    "value 3 (slow blink) was ignored while the fast blinker was running");
            }
        }

        // ── Variable-driven ───────────────────────────────────────────────────

        private static readonly Regex VarRx = new Regex(@"\[Var→Output\] (\S+) = (-?\d+) => (ON|OFF) \(Duty=([^)]*)\)");

        private static (string name, int value, bool on, double duty)[] VarWrites(LogCapture log)
            => log.Info.Select(l => VarRx.Match(l)).Where(m => m.Success)
                  .Select(m => (m.Groups[1].Value, int.Parse(m.Groups[2].Value), m.Groups[3].Value == "ON",
                                double.Parse(m.Groups[4].Value, System.Globalization.CultureInfo.CurrentCulture))).ToArray();

        [Fact]
        public void UserVariable_drives_the_output_on_and_off()
        {
            using (var rig = OutputRig.Indicator())
            {
                var v = Sim.UniqueVar();
                rig.Out.UserVariable = v;

                VariableManager.Set(v, 1);
                VariableManager.Set(v, 0);

                var w = VarWrites(rig.Log);
                Assert.Equal(new[] { (v, 1, true, 1.0), (v, 0, false, 0.0) }, w);
            }
        }

        [Fact]
        public void UserVariable_honours_Inverse_and_the_configured_levels()
        {
            using (var rig = OutputRig.Indicator(configure: o => { o.Inverse = true; o.ValueOn = 0.6; o.ValueOff = 0.05; }))
            {
                var v = Sim.UniqueVar();
                rig.Out.UserVariable = v;

                VariableManager.Set(v, 1);   // inverted: variable on -> output off
                VariableManager.Set(v, 0);   // inverted: variable off -> output on

                var w = VarWrites(rig.Log);
                Assert.Equal(new[] { (v, 1, false, 0.05), (v, 0, true, 0.6) }, w);
            }
        }

        [Fact]
        public void Any_non_zero_variable_value_counts_as_on()
        {
            using (var rig = OutputRig.Indicator())
            {
                var v = Sim.UniqueVar();
                rig.Out.UserVariable = v;
                VariableManager.Set(v, 7);
                Assert.True(VarWrites(rig.Log).Single().on);
            }
        }

        // No Close() test on purpose: PhidgetsOutput.Close() calls DigitalOutput.Close(), which blocks intermittently inside
        // Phidget22 when it races the Open() started by the constructor.

        [Fact]
        public void Blank_UserVariable_does_not_subscribe()
        {
            using (var rig = OutputRig.Indicator())
            {
                rig.Out.UserVariable = "  ";
                Assert.Contains("will not follow a variable", rig.Log.ToString());
            }
        }

        [Fact]
        [Trait("Category", "Regression")]
        public void Changing_UserVariable_moves_the_subscription_to_the_new_variable()
        {
            using (var rig = OutputRig.Indicator())
            {
                var first = Sim.UniqueVar();
                var second = Sim.UniqueVar();
                rig.Out.UserVariable = first;
                rig.Out.UserVariable = second;
                rig.Log.Clear();

                VariableManager.Set(second, 1);
                VariableManager.Set(first, 1);

                var names = VarWrites(rig.Log).Select(w => w.name).ToArray();
                Assert.True(names.SequenceEqual(new[] { second }),
                    "output should follow only the new variable but reacted to: [" + string.Join(", ", names) + "]");
            }
        }

        // ── Construction ──────────────────────────────────────────────────────

        [Fact]
        public void Constructor_records_the_wiring()
        {
            using (var rig = OutputRig.Indicator(refOff: OutputRig.RefOff))
            {
                Assert.False(rig.Out.IsGate);
                Assert.Equal(OutputRig.Ref1, rig.Out.ProsimDataRef);
                Assert.Equal(OutputRig.RefOff, rig.Out.ProsimDataRefOff);
                Assert.Equal(-1, rig.Out.HubPort);
                Assert.Equal(0, rig.Out.Channel);
                Assert.Equal(300, rig.Out.BlinkFastIntervalMs);
                Assert.Equal(600, rig.Out.BlinkSlowIntervalMs);
                Assert.Equal(0, rig.Out.Delay);
                Assert.Equal(0, rig.Out.MaxTimeOn);
                Assert.False(rig.Out.Inverse);
            }
        }

        [Fact]
        public void Opening_a_channel_with_no_device_is_not_an_error_the_output_just_waits_to_attach()
        {
            using (var rig = OutputRig.Indicator())
                Assert.Empty(rig.Log.Errors);
        }
    }
}
