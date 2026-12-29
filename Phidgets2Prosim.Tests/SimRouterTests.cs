using System;
using System.Collections.Generic;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    public class SimRouterTests
    {
        private sealed class Backend : ISimBackend
        {
            public readonly List<string> Written = new List<string>();
            public readonly List<Action> Posted = new List<Action>();
            public void Write(string name, object value, bool sync) => Written.Add($"{name}={value}{(sync ? " sync" : "")}");
            public void Post(Action action) => Posted.Add(action);
        }

        private readonly SimRouter _router = new SimRouter(Sim.ProSim);
        private readonly Backend _msfs = new Backend();

        [Fact]
        public void With_prosim_a_ref_is_the_prosim_dataref()
        {
            var r = _router.CreateRef("system.indicators.I_ROUTE", 100);
            object seen = null;
            r.onDataChange += x => seen = x.value;
            Sim.Push(r, 2);
            Assert.Equal(2, seen);
        }

        [Fact]
        public void Switching_moves_the_same_ref_to_the_other_simulator_and_back()
        {
            var r = _router.CreateRef("system.switches.S_ROUTE", 100);
            var seen = new List<object>();
            r.onDataChange += x => seen.Add(x.value);

            _router.Activate(_msfs);
            r.value = 1;
            r.Write(2, true);
            Assert.Equal(new[] { "system.switches.S_ROUTE=1", "system.switches.S_ROUTE=2 sync" }, _msfs.Written);
            _router.Deliver("system.switches.s_route", 5);
            Assert.Equal(new object[] { 5 }, seen);
            Sim.Push(r, 7);                                    // ProSim still runs in the background: not shown
            Assert.Equal(new object[] { 5 }, seen);

            _router.Activate(null);
            Assert.Equal(new object[] { 5, 7 }, seen);         // what ProSim reports now
            _router.Deliver("system.switches.S_ROUTE", 9);     // a late value of the other one
            Assert.Equal(new object[] { 5, 7 }, seen);
        }

        [Fact]
        public void A_ref_without_a_prosim_name_does_nothing_in_prosim_and_works_in_the_aircraft()
        {
            var r = _router.CreateRef("system.switches.@EVT_X", 100);
            r.value = 1;                                       // no ProSim ref is made for it, nothing is thrown
            Assert.Null(((SimRouter.RoutedRef)r).DataRef);
            Assert.Throws<InvalidOperationException>(() => r.value);

            _router.Activate(_msfs);
            r.value = 1;
            Assert.Equal(new[] { "system.switches.@EVT_X=1" }, _msfs.Written);
            _router.Activate(null);                            // back to ProSim
            Assert.Null(((SimRouter.RoutedRef)r).DataRef);
        }

        [Fact]
        public void Switching_turns_lamps_and_relays_off_but_leaves_gauges_where_they_are()
        {
            var seen = new List<string>();
            foreach (string n in new[] { "system.indicators.I_R1", "system.gates.B_R1", "system.audio.S_R1", "system.gauge.G_R1", "system.switches.S_R1" })
                _router.CreateRef(n, 100).onDataChange += x => seen.Add(x.name + "=" + x.value);
            _router.Activate(_msfs);
            Assert.Equal(new[] { "system.indicators.I_R1=0", "system.gates.B_R1=0", "system.audio.S_R1=0" }, seen);
        }

        [Fact]
        public void A_ref_made_later_gets_the_value_that_is_known()
        {
            _router.Activate(_msfs);
            _router.Deliver("system.gauge.G_LATE", 3.5);
            var r = _router.CreateRef("system.gauge.G_LATE", 100);
            Assert.Throws<InvalidOperationException>(() => r.value);
            object seen = null;
            r.onDataChange += x => seen = x.value;
            foreach (var a in _msfs.Posted) a();
            Assert.Equal(3.5, seen);
        }

        [Fact]
        public void An_input_says_whether_the_switch_moved_or_was_only_read()
        {
            _router.Activate(_msfs);
            var input = Sim.Detached(() => new PhidgetsInput(Sim.NextSerial(), 0, 1, _router, "system.switches.S_SYNC", 1, 0));
            var state = (Phidget22.Events.DigitalInputStateChangeEventArgs)Activator.CreateInstance(typeof(Phidget22.Events.DigitalInputStateChangeEventArgs),
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public, null, new object[] { true }, null);
            R.Call(input, "StateChange", new object(), state);   // the first report after attaching
            R.Call(input, "StateChange", new object(), state);
            Assert.Equal(new[] { "system.switches.S_SYNC=1 sync", "system.switches.S_SYNC=1" }, _msfs.Written);
        }
    }
}
