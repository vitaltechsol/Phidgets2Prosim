using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// PhidgetsGateInst at runtime: a boolean-driven output. One ProSim gate turns it on; an optional second gate
    /// (OR / AND) and an optional explicit "off" gate refine that.
    /// </summary>
    public class PhidgetsGateTests
    {
        private static void AssertDuties(OutputRig rig, params (bool on, double duty)[] expected)
        {
            var actual = rig.Log.Duties().Select(d => (d.On, d.Value)).ToArray();
            Assert.True(expected.SequenceEqual(actual),
                $"expected [{string.Join(", ", expected)}] but got [{string.Join(", ", actual)}]\n{rig.Log}");
        }

        // ── Single gate ───────────────────────────────────────────────────────

        [Fact]
        public async Task Gate_true_turns_on_and_false_turns_off()
        {
            using (var rig = OutputRig.Gate())
            {
                await rig.Value(true);
                await rig.Value(false);
                AssertDuties(rig, (true, 1.0), (false, 0.0));
            }
        }

        [Theory]
        [InlineData(1, true)]
        [InlineData(0, false)]
        [InlineData(2, true)]
        [InlineData(0.0, false)]
        [InlineData("True", true)]
        [InlineData("False", false)]
        public async Task Gate_accepts_numeric_and_text_booleans(object value, bool expectedOn)
        {
            using (var rig = OutputRig.Gate())
            {
                await rig.Value(value);
                AssertDuties(rig, (expectedOn, expectedOn ? 1.0 : 0.0));
            }
        }

        [Fact]
        public async Task Gate_ignores_refs_it_does_not_listen_to()
        {
            using (var rig = OutputRig.Gate())
            {
                await rig.Value("system.gates.B_SOMETHING_ELSE", true);
                Assert.Empty(rig.Log.Duties());
            }
        }

        [Fact]
        public async Task Gate_with_a_garbage_value_logs_and_does_not_throw()
        {
            using (var rig = OutputRig.Gate())
            {
                await rig.Value("maybe");
                Assert.Empty(rig.Log.Duties());
                Assert.True(rig.Log.Any("DataRef_onDataChange failed"));
            }
        }

        [Fact]
        public async Task Gate_uses_the_configured_levels_not_the_indicator_dim_logic()
        {
            using (var rig = OutputRig.Gate(configure: o => { o.ValueOn = 0.5; o.ValueOff = 0.1; }))
            {
                await rig.Value(true);
                await rig.Value(false);
                AssertDuties(rig, (true, 0.5), (false, 0.1));
            }
        }

        [Fact]
        public async Task Inverse_gate_is_on_while_the_gate_is_false()
        {
            using (var rig = OutputRig.Gate(configure: o => o.Inverse = true))
            {
                await rig.Value(true);
                await rig.Value(false);
                AssertDuties(rig, (false, 0.0), (true, 1.0));
            }
        }

        // ── Explicit off gate ─────────────────────────────────────────────────

        [Fact]
        public async Task Off_gate_true_forces_the_output_off_even_while_the_on_gate_is_true()
        {
            using (var rig = OutputRig.Gate(refOff: OutputRig.GateOff))
            {
                await rig.Value(true);
                await rig.Value(OutputRig.GateOff, true);
                AssertDuties(rig, (true, 1.0), (false, 0.0));
            }
        }

        [Fact]
        public async Task With_an_off_gate_configured_the_on_gate_going_false_does_not_turn_the_output_off()
        {
            // "Use a different prosim data ref to turn off": the off gate alone decides when to switch off.
            using (var rig = OutputRig.Gate(refOff: OutputRig.GateOff))
            {
                await rig.Value(true);
                await rig.Value(false);
                AssertDuties(rig, (true, 1.0));
            }
        }

        [Fact]
        public async Task Off_gate_going_false_does_nothing()
        {
            using (var rig = OutputRig.Gate(refOff: OutputRig.GateOff))
            {
                await rig.Value(true);
                await rig.Value(OutputRig.GateOff, false);
                AssertDuties(rig, (true, 1.0));
            }
        }

        [Fact]
        public async Task Inverse_gate_with_an_off_gate_turns_on_when_the_off_gate_fires()
        {
            using (var rig = OutputRig.Gate(refOff: OutputRig.GateOff, configure: o => o.Inverse = true))
            {
                await rig.Value(OutputRig.GateOff, true);
                AssertDuties(rig, (true, 1.0));
            }
        }

        // ── Two on-gates: OR ──────────────────────────────────────────────────

        [Fact]
        public async Task OR_either_gate_turns_the_output_on()
        {
            using (var rig = OutputRig.Gate(ref2: OutputRig.GateRef2))
            {
                await rig.Value(OutputRig.GateRef2, true);
                AssertDuties(rig, (true, 1.0));
            }
        }

        [Fact]
        public async Task OR_stays_on_until_both_gates_are_false()
        {
            using (var rig = OutputRig.Gate(ref2: OutputRig.GateRef2))
            {
                await rig.Value(OutputRig.GateRef1, true);
                await rig.Value(OutputRig.GateRef2, true);
                await rig.Value(OutputRig.GateRef1, false);     // 2 still true
                var afterFirstFalse = rig.Log.Duties().Last();
                await rig.Value(OutputRig.GateRef2, false);     // now both false

                Assert.True(afterFirstFalse.On);
                Assert.False(rig.Log.Duties().Last().On);
            }
        }

        [Fact]
        public async Task OR_is_the_default_when_the_operator_is_blank_or_unknown()
        {
            foreach (var op in new[] { null, "", "  " })
            {
                using (var rig = OutputRig.Gate(ref2: OutputRig.GateRef2, op: op))
                {
                    Assert.Equal("OR", rig.Out.Operator);
                    await rig.Value(OutputRig.GateRef2, true);
                    AssertDuties(rig, (true, 1.0));
                }
            }
        }

        // ── Two on-gates: AND ─────────────────────────────────────────────────

        [Fact]
        public async Task AND_needs_both_gates_true()
        {
            using (var rig = OutputRig.Gate(ref2: OutputRig.GateRef2, op: "AND"))
            {
                await rig.Value(OutputRig.GateRef1, true);      // only one -> off
                await rig.Value(OutputRig.GateRef2, true);      // both -> on
                await rig.Value(OutputRig.GateRef1, false);     // one dropped -> off
                AssertDuties(rig, (false, 0.0), (true, 1.0), (false, 0.0));
            }
        }

        [Theory]
        [InlineData("and")]
        [InlineData("And")]
        [InlineData("AND")]
        public async Task AND_operator_is_case_insensitive(string op)
        {
            using (var rig = OutputRig.Gate(ref2: OutputRig.GateRef2, op: op))
            {
                await rig.Value(OutputRig.GateRef1, true);
                await rig.Value(OutputRig.GateRef2, true);
                Assert.True(rig.Log.Duties().Last().On);
            }
        }

        [Fact]
        public async Task AND_is_ignored_when_there_is_no_second_gate()
        {
            using (var rig = OutputRig.Gate(op: "AND"))
            {
                await rig.Value(true);
                AssertDuties(rig, (true, 1.0));
            }
        }

        [Fact]
        public async Task AND_with_inverse_is_off_only_while_both_gates_are_true()
        {
            using (var rig = OutputRig.Gate(ref2: OutputRig.GateRef2, op: "AND", configure: o => o.Inverse = true))
            {
                await rig.Value(OutputRig.GateRef1, true);
                await rig.Value(OutputRig.GateRef2, true);
                AssertDuties(rig, (true, 1.0), (false, 0.0));
            }
        }

        [Fact]
        public async Task Off_gate_still_overrides_AND_and_OR()
        {
            using (var rig = OutputRig.Gate(ref2: OutputRig.GateRef2, refOff: OutputRig.GateOff, op: "AND"))
            {
                await rig.Value(OutputRig.GateRef1, true);
                await rig.Value(OutputRig.GateRef2, true);
                await rig.Value(OutputRig.GateOff, true);
                Assert.True(rig.Log.Duties()[rig.Log.Duties().Count - 2].On);
                Assert.False(rig.Log.Duties().Last().On);
            }
        }

        // ── Delay / MaxTimeOn ─────────────────────────────────────────────────

        [Fact]
        public async Task DelayOn_postpones_the_gate_turning_on()
        {
            using (var rig = OutputRig.Gate(configure: o => o.Delay = 150))
            {
                var sw = Stopwatch.StartNew();
                await rig.Value(true);
                Assert.True(sw.ElapsedMilliseconds >= 130);
                AssertDuties(rig, (true, 1.0));
            }
        }

        [Fact]
        public async Task MaxTimeOn_switches_the_gate_off_after_the_time_even_though_the_gate_is_still_true()
        {
            using (var rig = OutputRig.Gate(configure: o => o.MaxTimeOn = 120))
            {
                await rig.Value(true);
                AssertDuties(rig, (true, 1.0), (false, 0.0));
            }
        }

        [Fact]
        [Trait("Category", "Regression")]
        public async Task A_gate_that_drops_before_DelayOn_elapses_must_not_turn_the_output_on_afterwards()
        {
            // Gate goes true then false 60 ms later. The delayed "on" is never cancelled, so 200 ms after the
            // gate went true the output switches ON even though the gate is already false (stuck on).
            using (var rig = OutputRig.Gate(configure: o => o.Delay = 200))
            {
                var pendingOn = rig.Value(true);
                await Task.Delay(60);
                await rig.Value(false);
                await pendingOn;
                await Task.Delay(50);

                var last = rig.Log.Duties().Last();
                Assert.False(last.On, "output is ON although the gate is false. Commands: " + string.Join(", ", rig.Log.Duties()));
            }
        }

        [Fact]
        [Trait("Category", "Regression")]
        public async Task A_stale_MaxTimeOn_timer_must_not_cut_short_a_newer_activation()
        {
            // on@0 (limit 400 ms) -> off@100 -> on@150 (its own limit would end at ~550).
            // The first activation's timer is never cancelled, so it switches the output off at ~400.
            using (var rig = OutputRig.Gate(configure: o => o.MaxTimeOn = 400))
            {
                var first = rig.Value(true);
                await Task.Delay(100);
                await rig.Value(false);
                await Task.Delay(50);
                var second = rig.Value(true);
                var secondOnAt = rig.Log.Duties().Last().AtMs;

                await Task.Delay(320);                                   // ~470 ms after the start, before the 2nd timer expires

                var offsAfterSecondOn = rig.Log.Duties().Count(d => !d.On && d.AtMs > secondOnAt);
                await Task.WhenAll(first, second);
                Assert.True(offsAfterSecondOn == 0,
                    "the gate was switched off by the first activation's stale timer. Commands: " + string.Join(", ", rig.Log.Duties()));
            }
        }

        // ── Construction ──────────────────────────────────────────────────────

        [Fact]
        public void Constructor_records_the_gate_wiring()
        {
            using (var rig = OutputRig.Gate(ref2: OutputRig.GateRef2, refOff: OutputRig.GateOff, op: "AND"))
            {
                Assert.True(rig.Out.IsGate);
                Assert.Equal(OutputRig.GateRef2, rig.Out.ProsimDataRef2);
                Assert.Equal(OutputRig.GateOff, rig.Out.ProsimDataRefOff);
                Assert.Equal("AND", rig.Out.Operator);
            }
        }
    }
}
