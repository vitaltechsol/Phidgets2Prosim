using System;
using System.Reflection;
using System.Threading.Tasks;
using Phidget22.Events;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// PhidgetsInputInst at runtime: a digital input that writes InputValue / OffInputValue to a ProSim switch dataref
    /// (and optionally mirrors the value into a user variable).
    /// </summary>
    public class PhidgetsInputTests
    {
        private PhidgetsInput _input;
        private LogCapture _log;

        private void Make(string prosimRef = "system.switches.S_TEST", int on = 1, int off = 0, string variable = null)
        {
            _input = Sim.Detached(() => new PhidgetsInput(Sim.NextSerial(), -1, 0, Sim.Connection, prosimRef, on, off));
            _log = new LogCapture(_input);
            if (variable != null) _input.UserVariable = variable;
        }

        private static DigitalInputStateChangeEventArgs State(bool on)
            => (DigitalInputStateChangeEventArgs)Activator.CreateInstance(typeof(DigitalInputStateChangeEventArgs),
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, new object[] { on }, null);

        private void Toggle(bool on) => R.Call(_input, "StateChange", new object(), State(on));

        [Fact]
        public void Constructor_records_wiring_and_values()
        {
            Make(on: 2, off: 1);
            Assert.Equal("system.switches.S_TEST", _input.ProsimDataRef);
            Assert.Equal(2, _input.InputValue);
            Assert.Equal(1, _input.OffInputValue);
            Assert.Equal(-1, _input.HubPort);
            Assert.Equal(0, _input.Channel);
            Assert.Null(_input.UserVariable);
        }

        [Fact]
        public void Default_values_are_1_for_on_and_0_for_off()
        {
            Make();
            Assert.Equal(1, _input.InputValue);
            Assert.Equal(0, _input.OffInputValue);
        }

        [Fact]
        [Trait("Category", "Regression")]
        public void An_input_that_is_being_closed_sends_nothing_any_more()
        {
            // Closing waits for a channel that is still attaching: what it reports then belongs to the replaced mapping
            string v = Sim.UniqueVar();
            Make("test", on: 5, off: 6, variable: v);
            Toggle(true);
            Assert.Equal(5, VariableManager.Get(v));
            Sim.Detached(() => _input.Close());
            Toggle(false);
            Assert.Equal(5, VariableManager.Get(v));
        }

        [Fact]
        public void A_state_change_is_logged_with_the_value_that_will_be_sent()
        {
            Make(on: 2, off: 1);
            Toggle(true);
            Assert.True(_log.Any("Ref: system.switches.S_TEST - inputValue: 2 - offInputValue 1"), _log.ToString());
            Assert.Empty(_log.Errors);
        }

        [Fact]
        public void With_a_real_ref_the_variable_follows_the_input_on_and_off_values()
        {
            var v = Sim.UniqueVar();
            Make(on: 2, off: 1, variable: v);

            Toggle(true);
            Assert.Equal(2, VariableManager.Get(v));
            Toggle(false);
            Assert.Equal(1, VariableManager.Get(v));
            Assert.Empty(_log.Errors);
        }

        [Theory]
        [InlineData("test")]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(null)]
        public void A_test_or_blank_ref_skips_ProSim_but_still_updates_the_variable(string prosimRef)
        {
            var v = Sim.UniqueVar();
            Make(prosimRef, on: 5, off: 3, variable: v);

            Toggle(true);
            Assert.Equal(5, VariableManager.Get(v));
            Toggle(false);
            Assert.Equal(3, VariableManager.Get(v));
            Assert.True(_log.Any($"[Input→Var] {v} = 5"));
        }

        [Fact]
        public void Without_a_UserVariable_nothing_is_mirrored()
        {
            Make("test");
            Toggle(true);
            Assert.False(_log.Any("[Input→Var]"));
        }

        [Fact]
        public void Variable_subscribers_hear_about_the_input_through_the_variable_bus()
        {
            var v = Sim.UniqueVar();
            Make("test", variable: v);
            int seen = -1;
            using (VariableManager.Subscribe(v, (n, x) => seen = x))
                Toggle(true);
            Assert.Equal(1, seen);
        }

        [Fact]
        public void Detach_is_reported_as_an_error_so_a_dropped_hub_is_visible()
        {
            Make();
            R.Call(_input, "DigitalInput_Detach", new object(), null);
            Assert.True(_log.Any("DETACHED system.switches.S_TEST"), _log.ToString());
            Assert.Contains(_log.Errors, e => e.Contains("DETACHED"));
        }

        [Fact]
        public void Close_on_a_channel_that_never_attached_is_harmless()
        {
            Make();
            System.Threading.Thread.Sleep(500);     // let Open(5000) settle; Close() racing its start can block
            _input.Close();
            Assert.True(_log.Any("Detached/Closed"));
            Assert.Empty(_log.Errors);
        }

        [Fact]
        [Trait("Category", "Regression")]
        public void Reattach_gives_up_with_the_documented_message_when_the_state_never_becomes_readable()
        {
            // DigitalInput_Attach retries reading State and is meant to end with
            // "Gave up reading state after attach ... after 5 attempts". On the last attempt the PhidgetException
            // filter (attempt < maxAttempts) is false, so the generic catch runs instead and that message is unreachable.
            Make();

            Sim.Detached(() => R.Call(_input, "DigitalInput_Attach", new object(), null));   // async void: keep it off xUnit's sync context
            _log.WaitFor(l => l.Exists(x => x.IsError), 3000);

            Assert.True(_log.Any("Gave up reading state after attach"), "expected the 'gave up' message; log was:\n" + _log);
        }
    }
}
