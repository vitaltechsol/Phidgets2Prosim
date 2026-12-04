using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using ProSimSDK;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// CustomParkingBrakeInst at runtime: a software relay that engages the physical parking-brake handle when both toe
    /// brakes are pressed, the handle switch is on and ProSim's S_MIP is clear, and that pulses a release variable when
    /// ProSim says the brake released. ProSim values are pushed through the brake's own DataRefs.
    /// </summary>
    public class CustomParkingBrakeTests : IDisposable
    {
        private readonly string _sw = Sim.UniqueVar("PB_SW");
        private readonly string _relay = Sim.UniqueVar("PB_RELAY");
        private readonly string _release = Sim.UniqueVar("PB_REL");
        private Custom_ParkingBrake _pb;
        private LogCapture _log;
        private readonly List<IDisposable> _subs = new List<IDisposable>();

        private void Make(string release = "<default>", int toeThreshold = 700, int delayMs = 10, int onMs = 80)
        {
            _pb = new Custom_ParkingBrake(Sim.Connection, _sw, _relay, toeThreshold, 900,
                release == "<default>" ? _release : release, delayMs, onMs);
            _log = new LogCapture(_pb);
        }

        public void Dispose()
        {
            _pb?.Close();
            foreach (var s in _subs) s.Dispose();
        }

        private DataRef Ref(string field) => R.Get<DataRef>(_pb, field);
        private void Toes(int left, int right) { Sim.Push(Ref("_drToeL"), left); Sim.Push(Ref("_drToeR"), right); }
        private void SMip(int v) => Sim.Push(Ref("_drS"), v);
        private void IMip(int v) => Sim.Push(Ref("_drIMip"), v);
        private void ReleaseGate(int v) => Sim.Push(Ref("_drRelease"), v);
        private void Switch(int v) => VariableManager.Set(_sw, v);
        private int Relay => VariableManager.Get(_relay);

        private List<int> WatchRelease()
        {
            var seen = new List<int>();
            _subs.Add(VariableManager.Subscribe(_release, (n, v) => { lock (seen) seen.Add(v); }));
            return seen;
        }

        private static bool WaitFor(Func<bool> cond, int ms = 2000)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < ms) { if (cond()) return true; Thread.Sleep(5); }
            return cond();
        }

        // ── Engage logic ──────────────────────────────────────────────────────

        [Fact]
        public void Starts_disengaged_with_the_release_variable_at_zero()
        {
            VariableManager.Set(_release, 9);
            Make();
            Assert.Equal(0, Relay);
            Assert.Equal(0, VariableManager.Get(_release));
        }

        [Fact]
        public void Engages_when_both_toe_brakes_are_pressed_the_switch_is_on_and_S_MIP_is_clear()
        {
            Make();
            Toes(800, 800);
            Switch(1);
            Assert.Equal(1, Relay);
        }

        [Theory]
        [InlineData(800, 600, 1, 0)]     // right toe not pressed enough
        [InlineData(600, 800, 1, 0)]     // left toe not pressed enough
        [InlineData(800, 800, 0, 0)]     // handle switch off
        [InlineData(800, 800, 1, 1)]     // ProSim already has the brake set (S_MIP != 0)
        [InlineData(800, 800, 2, 0)]     // the switch must be exactly 1
        public void Does_not_engage_unless_every_condition_holds(int left, int right, int sw, int sMip)
        {
            Make();
            SMip(sMip);
            Toes(left, right);
            Switch(sw);
            Assert.Equal(0, Relay);
        }

        [Fact]
        public void The_toe_threshold_is_strictly_greater_than()
        {
            Make(toeThreshold: 700);
            Switch(1);

            Toes(700, 700);
            Assert.Equal(0, Relay);
            Toes(726, 726);
            Assert.Equal(1, Relay);
        }

        [Fact]
        [Trait("Category", "Regression")]
        public void A_toe_value_just_over_the_threshold_engages_even_if_it_moved_less_than_25_units_since_the_last_update()
        {
            // The 25-unit "log delta" filter also gates the stored toe value, so the engage decision is taken on the last
            // value that moved by >= 25. Pressing 700 -> 710 (threshold 700) leaves the stored value at 700: no engage.
            Make(toeThreshold: 700);
            Switch(1);

            Toes(700, 700);
            Toes(710, 710);

            Assert.Equal(1, Relay);
        }

        [Fact]
        public void Releasing_a_toe_brake_or_the_switch_disengages()
        {
            Make();
            Toes(800, 800);
            Switch(1);
            Assert.Equal(1, Relay);

            Toes(800, 100);
            Assert.Equal(0, Relay);

            Toes(800, 800);
            Assert.Equal(1, Relay);
            Switch(0);
            Assert.Equal(0, Relay);
        }

        [Fact]
        public void Small_toe_changes_reach_the_engage_decision_but_are_not_logged_each_time()
        {
            Make(toeThreshold: 10);
            Switch(1);

            Toes(20, 20);                         // change of 20 (< the 25-unit log delta) still counts
            Assert.Equal(20, R.Get<int>(_pb, "_toeLeft"));
            Assert.Equal(1, Relay);

            _log.Clear();
            Toes(30, 30);                         // another 10: applied, but no new MON snapshot line
            Assert.Equal(30, R.Get<int>(_pb, "_toeLeft"));
            Assert.False(_log.Any("[PB] MON"), _log.ToString());

            Toes(60, 60);                         // 40 away from the last logged value: logged
            Assert.True(_log.Any("[PB] MON"), _log.ToString());
        }

        [Fact]
        public void A_garbage_toe_value_reads_as_zero_and_does_not_throw()
        {
            Make();
            Toes(800, 800);
            Switch(1);

            var ex = Record.Exception(() => Sim.Push(Ref("_drToeL"), "garbage"));

            Assert.Null(ex);
            Assert.Equal(0, Relay);
        }

        [Fact]
        public void Close_stops_following_the_switch_variable()
        {
            Make();
            Toes(800, 800);
            _pb.Close();
            Switch(1);
            Assert.Equal(0, Relay);
        }

        // ── Release pulse ─────────────────────────────────────────────────────

        [Fact]
        public void ProSim_releasing_the_brake_pulses_the_release_variable_on_then_off()
        {
            Make(delayMs: 10, onMs: 80);
            var seen = WatchRelease();

            ReleaseGate(1);

            Assert.True(WaitFor(() => { lock (seen) return seen.SequenceEqual(new[] { 1, 0 }); }), "saw: " + string.Join(",", seen));
        }

        [Fact]
        public void The_release_pulse_lasts_the_configured_time()
        {
            Make(delayMs: 10, onMs: 150);
            var seen = WatchRelease();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            long onAt = -1, offAt = -1;
            _subs.Add(VariableManager.Subscribe(_release, (n, v) => { if (v == 1) onAt = sw.ElapsedMilliseconds; else offAt = sw.ElapsedMilliseconds; }));

            ReleaseGate(1);

            Assert.True(WaitFor(() => offAt > 0));
            Assert.True(onAt >= 8, $"on after {onAt} ms");
            Assert.InRange(offAt - onAt, 130, 400);
        }

        [Fact]
        public void The_release_follows_only_a_rising_edge_of_the_ProSim_gate()
        {
            Make(delayMs: 5, onMs: 40);
            var seen = WatchRelease();

            ReleaseGate(1);
            Assert.True(WaitFor(() => { lock (seen) return seen.Count == 2; }));
            ReleaseGate(1);                        // still true: no new edge
            Thread.Sleep(150);
            lock (seen) Assert.Equal(2, seen.Count);

            ReleaseGate(0);
            ReleaseGate(1);                        // new edge
            Assert.True(WaitFor(() => { lock (seen) return seen.Count == 4; }), "saw: " + string.Join(",", seen));
        }

        [Fact]
        public void A_second_release_signal_during_a_pulse_does_not_stack_another_pulse()
        {
            Make(delayMs: 5, onMs: 200);
            var seen = WatchRelease();

            ReleaseGate(1);
            Assert.True(WaitFor(() => { lock (seen) return seen.Count >= 1; }));
            ReleaseGate(0);
            ReleaseGate(1);                        // new edge while the first pulse is still running

            Thread.Sleep(500);
            lock (seen) Assert.Equal(new[] { 1, 0 }, seen.ToArray());
        }

        [Fact]
        public void Without_a_release_variable_the_release_action_is_disabled()
        {
            Make(release: null);
            var seen = WatchRelease();             // nothing may ever touch the (unconfigured) release variable

            ReleaseGate(1);
            SMip(1); IMip(1); IMip(0);             // would also force a release if one were configured
            Thread.Sleep(150);

            lock (seen) Assert.Empty(seen);
            Assert.Empty(_log.Errors);
        }

        // ── Mismatch recovery ─────────────────────────────────────────────────

        [Fact]
        public void If_the_indicator_drops_while_the_switch_is_still_set_the_handle_is_released()
        {
            Make(delayMs: 5, onMs: 40);
            var seen = WatchRelease();

            SMip(1);          // handle engaged in ProSim
            IMip(1);          // indicator confirmed
            IMip(0);          // indicator dropped although S_MIP is still set -> force a release

            Assert.True(WaitFor(() => { lock (seen) return seen.Contains(1); }), _log.ToString());
            Assert.True(_log.Any("MISMATCH"));
        }

        [Fact]
        public void The_transient_indicator_zero_right_after_engaging_is_not_a_mismatch()
        {
            Make(delayMs: 5, onMs: 40);
            var seen = WatchRelease();

            SMip(1);          // S_MIP set, indicator has not caught up yet (still 0)
            Thread.Sleep(150);

            lock (seen) Assert.Empty(seen);
            Assert.False(_log.Any("MISMATCH"));
        }

        [Fact]
        public void Once_S_MIP_clears_the_indicator_history_resets_for_the_next_cycle()
        {
            Make(delayMs: 5, onMs: 30);
            var seen = WatchRelease();

            SMip(1); IMip(1);          // cycle 1: confirmed
            SMip(0); IMip(0);          // released normally: no mismatch
            Thread.Sleep(100);
            lock (seen) Assert.Empty(seen);

            SMip(1);                   // cycle 2: indicator still 0 -> transient, must not fire
            Thread.Sleep(100);
            lock (seen) Assert.Empty(seen);
        }
    }
}
