using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// PhidgetsMultiInputInst at runtime: several digital inputs read together as a binary string and looked up in a
    /// truth table (e.g. a 3-position rotary switch wired to two channels).
    /// </summary>
    public class PhidgetsMultiInputTests : IDisposable
    {
        private PhidgetsMultiInput _multi;
        private LogCapture _log;

        // The one line logged per change that reaches ProSim: "--> Multi - <ref> | channels <combo> | val: <value>"
        private static readonly Regex UpdateRx = new Regex(@"--> Multi - \S+ \| channels ([01]+) \| val: (-?\d+)");

        private void Make(int[] channels, Dictionary<string, int> mappings)
        {
            _multi = Sim.Detached(() => new PhidgetsMultiInput(Sim.NextSerial(), -1, channels, Sim.Connection, "system.switches.S_MULTI", mappings));
            _log = new LogCapture(_multi);
        }

        // Channels are deliberately not closed here: each item is still inside a blocking Open(2000) and Close() would wait for it.
        public void Dispose() => PhidgetDevice.CancelPendingOpens();

        /// <summary>Simulates the input at position <paramref name="index"/> changing state.</summary>
        private void Flip(int index, bool on, int channel = 0)
            => R.Call(_multi, "HandleInputChanged", new object(), new InputChangedEventArgs(index, channel, on));

        private List<(string combo, int value)> Updates()
            => _log.Info.Select(l => UpdateRx.Match(l)).Where(m => m.Success)
                   .Select(m => (m.Groups[1].Value, int.Parse(m.Groups[2].Value))).ToList();

        private static Dictionary<string, int> Apu() => new Dictionary<string, int> { ["01"] = 2, ["10"] = 0, ["00"] = 1 };

        [Fact]
        public void A_three_position_switch_sends_the_value_mapped_to_each_combination()
        {
            Make(new[] { 14, 15 }, Apu());

            Flip(0, true);                // "10" -> 0
            Flip(0, false);               // "00" -> 1
            Flip(1, true);                // "01" -> 2

            Assert.Equal(new[] { ("10", 0), ("00", 1), ("01", 2) }, Updates());
        }

        [Fact]
        public void Channel_order_in_the_config_decides_the_key_position()
        {
            Make(new[] { 5, 6, 7 }, new Dictionary<string, int> { ["100"] = 11, ["010"] = 22, ["001"] = 33 });

            Flip(0, true);
            Assert.Equal(("100", 11), Updates().Single());

            Flip(0, false);
            Flip(1, true);
            Assert.Equal(("010", 22), Updates().Last(u => u.value == 22));

            Flip(1, false);
            Flip(2, true);
            Assert.Equal(("001", 33), Updates().Last());
        }

        [Fact]
        public void A_combination_that_is_not_in_the_truth_table_sends_nothing()
        {
            Make(new[] { 0, 1 }, Apu());

            Flip(0, true);
            Flip(1, true);                // "11" is unmapped

            Assert.Equal(new[] { ("10", 0) }, Updates());
            Assert.Equal("11", R.Get<string>(_multi, "allValues"));   // read, but not in the table: nothing sent
        }

        [Fact]
        public void The_internal_state_assumes_every_input_starts_off()
        {
            Make(new[] { 0, 1 }, Apu());
            Assert.Equal("00", R.Get<string>(_multi, "allValues"));
        }

        [Fact]
        public void An_index_outside_the_channel_list_is_ignored()
        {
            Make(new[] { 0, 1 }, Apu());

            Flip(7, true);

            Assert.Equal("00", R.Get<string>(_multi, "allValues"));
            Assert.DoesNotContain(Updates(), u => u.combo != "00");
        }

        // No Close() test on purpose: PhidgetsMultiInputItem.Close() calls DigitalInput.Close() without checking IsOpen,
        // and against Phidget22 that call blocks intermittently on a channel that is still opening / never opened.

        [Fact]
        public void Up_to_ten_channels_are_supported()
        {
            Make(Enumerable.Range(0, 10).ToArray(), new Dictionary<string, int>());
            Flip(9, true);
            Assert.Equal("0000000001", R.Get<string>(_multi, "allValues"));
        }

        [Fact]
        [Trait("Category", "Regression")]
        public void More_than_ten_channels_do_not_crash_the_constructor()
        {
            // The item array is hard-coded to 10 entries.
            var ex = Record.Exception(() => Make(Enumerable.Range(0, 11).ToArray(), new Dictionary<string, int>()));   // Detached() unwraps nothing: the exception type is preserved
            Assert.True(ex == null, "11 channels threw " + ex?.GetType().Name + ": " + ex?.Message);
        }

        [Fact]
        [Trait("Category", "Regression")]
        public void A_multi_input_without_Mappings_ignores_changes_instead_of_throwing_on_the_Phidget_event_thread()
        {
            // Mappings is optional in the config (null by default) but HandleInputChanged dereferences it unconditionally.
            Make(new[] { 0, 1 }, null);

            var ex = Record.Exception(() => Flip(0, true));

            Assert.True(ex == null, "state change threw " + ex?.GetType().Name);
        }
    }
}
