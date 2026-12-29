using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// A link drives a named output from a named input with no ProSim involved. Every setting comes from the two entries:
    /// the mapping (LinkMapping) is pure; the open/close lifecycle is exercised without hardware.
    /// </summary>
    public class PhidgetsLinkTests
    {
        private static PhidgetsInputInst Switch(int on = 1, int off = 0)
            => new PhidgetsInputInst { Serial = 10, HubPort = 2, Channel = 3, UserVariable = "Sw", InputValue = on, OffInputValue = off };

        private static PhidgetsVoltageInputInst Pot(double[] inPts = null, double[] outPts = null,
                                                    InterpolationMode mode = InterpolationMode.Linear, double power = 2.0)
            => new PhidgetsVoltageInputInst
            {
                Serial = 11, HubPort = 0, Channel = 1, UserVariable = "Pot",
                InputPoints = (inPts ?? new[] { 0.0, 1.0 }).ToList(),
                OutputPoints = (outPts ?? new[] { 0.0, 255.0 }).ToList(),
                InterpolationMode = mode, CurvePower = power,
            };

        private static PhidgetsOutputInst Lamp(double off = 0, double on = 1, bool invert = false)
            => new PhidgetsOutputInst { Serial = 20, HubPort = 4, Channel = 5, UserVariable = "Lamp", ValueOff = off, ValueOn = on, Inverse = invert ? (bool?)true : null };

        private static PhidgetsVoltageOutputInst Gauge(double scale = 1, double offset = 0)
            => new PhidgetsVoltageOutputInst { Serial = 21, HubPort = 1, SinChannel = 2, UserVariable = "Gauge", ScaleFactor = scale, Offset = offset };

        private static double Map(PhidgetDevice input, PhidgetDevice output, double raw) => new LinkMapping(input, output).Map(raw);

        // ── Switch → PWM output ───────────────────────────────────────────────

        [Fact]
        public void A_switch_drives_the_output_between_its_off_and_on_values()
        {
            Assert.Equal(0.9, Map(Switch(), Lamp(off: 0.1, on: 0.9), 1), 9);
            Assert.Equal(0.1, Map(Switch(), Lamp(off: 0.1, on: 0.9), 0), 9);
        }

        [Fact]
        public void The_outputs_invert_swaps_on_and_off()
        {
            Assert.Equal(0.0, Map(Switch(), Lamp(invert: true), 1), 9);
            Assert.Equal(1.0, Map(Switch(), Lamp(invert: true), 0), 9);
        }

        [Fact]
        public void A_switch_wired_the_other_way_uses_its_own_active_and_inactive_values()
        {
            // Active value 0, inactive 1 (a normally-closed switch): pressing it turns the output off
            Assert.Equal(0.0, Map(Switch(on: 0, off: 1), Lamp(), 1), 9);
            Assert.Equal(1.0, Map(Switch(on: 0, off: 1), Lamp(), 0), 9);
        }

        [Fact]
        public void Any_non_zero_switch_value_is_on_and_the_threshold_is_one_half()
        {
            Assert.Equal(1.0, Map(Switch(on: 2), Lamp(), 0.5), 9);
            Assert.Equal(0.0, Map(Switch(on: 2), Lamp(), 0.49), 9);
        }

        // ── Voltage input → PWM output ────────────────────────────────────────

        [Theory]
        [InlineData(0.0, 0.0)]
        [InlineData(0.25, 0.25)]
        [InlineData(1.0, 1.0)]
        [InlineData(-1.0, 0.0)]   // below the curve: its first point
        [InlineData(7.0, 1.0)]    // above the curve: its last point
        public void The_curve_value_is_scaled_by_the_top_of_the_curve(double raw, double duty)
            => Assert.Equal(duty, Map(Pot(), Lamp(), raw), 9);

        [Fact]
        public void The_voltage_inputs_points_set_the_working_range()
        {
            var pot = Pot(inPts: new[] { 1.0, 5.0 }, outPts: new[] { 0.0, 100.0 });   // volts 1..5
            Assert.Equal(0.2, Map(pot, Lamp(off: 0.2, on: 0.8), 1.0), 9);
            Assert.Equal(0.5, Map(pot, Lamp(off: 0.2, on: 0.8), 3.0), 9);
            Assert.Equal(0.8, Map(pot, Lamp(off: 0.2, on: 0.8), 5.0), 9);
            Assert.Equal(0.8, Map(pot, Lamp(off: 0.2, on: 0.8), 9.0), 9);
        }

        [Fact]
        public void The_voltage_inputs_curve_mode_shapes_the_response()
            => Assert.Equal(0.25, Map(Pot(mode: InterpolationMode.Curve, power: 2.0), Lamp(), 0.5), 9);

        [Fact]
        public void Falling_curve_points_reverse_the_direction()
            => Assert.Equal(0.75, Map(Pot(outPts: new[] { 255.0, 0.0 }), Lamp(), 0.25), 9);

        [Fact]
        public void Invert_on_the_output_flips_the_voltage_direction()
        {
            Assert.Equal(1.0, Map(Pot(), Lamp(invert: true), 0.0), 9);
            Assert.Equal(0.75, Map(Pot(), Lamp(invert: true), 0.25), 9);
        }

        [Fact]
        public void A_curve_that_tops_out_at_zero_gives_zero()
            => Assert.Equal(0.0, Map(Pot(outPts: new[] { 0.0, 0.0 }), Lamp(off: 0, on: 1), 0.7), 9);

        [Fact]
        public void Duty_is_always_clamped_to_0_1()
        {
            Assert.Equal(1.0, Map(Pot(), Lamp(off: 0, on: 3), 1.0), 9);
            Assert.Equal(0.0, Map(Pot(), Lamp(off: -2, on: 0), 0.0), 9);
        }

        // ── Voltage Out ───────────────────────────────────────────────────────

        [Fact]
        public void A_voltage_out_treats_the_value_like_a_ProSim_value()
        {
            // volts = value / scale + offset; a value of 0 or less gives just the offset
            Assert.Equal(5.0, Map(Pot(), Gauge(scale: 25.5), 0.5), 9);       // 127.5 / 25.5
            Assert.Equal(1.0, Map(Pot(), Gauge(scale: 25.5, offset: 1), 0.0), 9);
            Assert.Equal(6.0, Map(Switch(on: 10), Gauge(scale: 2, offset: 1), 1), 9);
            Assert.Equal(-2.0, Map(Switch(), Gauge(offset: -2), 0), 9);
        }

        [Fact]
        public void A_voltage_out_with_a_zero_scale_gives_only_its_offset()
            => Assert.Equal(0.5, Map(Pot(), Gauge(scale: 0, offset: 0.5), 1.0), 9);

        // ── Lifecycle (no hardware attached) ──────────────────────────────────

        private static PhidgetsLinkInst Named(string input, params string[] outputs)
            => new PhidgetsLinkInst { Input = input, Outputs = outputs.ToList() };

        [Fact]
        public void Keys_describe_the_input_and_the_output_channels()
        {
            var link = new PhidgetsLink(Named("Sw", "Lamp"), Switch(), Lamp());
            Assert.Equal("10:2:3", link.InputKey);
            Assert.Equal(new[] { "20:4:5" }, link.OutputKeys);
            Assert.False(link.IsRunning);
            Assert.False(link.Outputs.Single().IsVoltage);
            Assert.Null(link.LastError);

            var toGauge = new PhidgetsLink(new PhidgetsLinkInst(), Pot(), Gauge());
            Assert.Equal(new[] { "21:1:2" }, toGauge.OutputKeys);   // a Voltage Out uses its SIN channel
            Assert.True(toGauge.Outputs.Single().IsVoltage);
            Assert.Equal("Gauge", toGauge.Outputs.Single().Name);   // no names in the link: the output's own name
        }

        [Fact]
        public void One_input_can_drive_several_outputs_in_the_order_the_link_names_them()
        {
            var link = new PhidgetsLink(Named("Sw", "Lamp", "Gauge"), Switch(), Lamp(), Gauge());
            Assert.Equal(new[] { "Lamp", "Gauge" }, link.Outputs.Select(o => o.Name));
            Assert.Equal(new[] { "20:4:5", "21:1:2" }, link.OutputKeys);
            Assert.Equal(new[] { false, true }, link.Outputs.Select(o => o.IsVoltage));
        }

        [Fact]
        public void Every_output_gets_its_own_value_from_the_same_reading()
        {
            var pot = Pot(); pot.UserVariable = "FanOutPot";
            var link = new PhidgetsLink(Named("FanOutPot", "Lamp", "Dim", "Gauge"), pot,
                Lamp(), Lamp(off: 0.2, on: 0.8, invert: true), Gauge(scale: 25.5));
            double[] seen = null;
            link.Changed += (r, values) => seen = values;

            R.Call(link, "Update", 0.5);                     // half way up the curve (127.5)

            Assert.Equal(3, seen.Length);
            Assert.Equal(0.5, seen[0], 9);                   // PWM 0..1
            Assert.Equal(0.5, seen[1], 9);                   // inverted 0.8..0.2
            Assert.Equal(5.0, seen[2], 9);                   // 127.5 / 25.5 volts
            Assert.Equal(128, VariableManager.Get("FanOutPot"));   // the input's variable is set once, as before
        }

        [Fact]
        public void Repeated_or_blank_output_names_are_left_out()
        {
            var l = new PhidgetsLinkInst { Input = "Sw", Outputs = new List<string> { " Lamp ", "", null, "Lamp", "Gauge" } };
            Assert.Equal(new[] { "Lamp", "Gauge" }, LinkNames.OutputNames(l));
            Assert.Empty(LinkNames.OutputNames(new PhidgetsLinkInst()));
            Assert.Equal("Sw → Lamp, Gauge", LinkNames.TitleOf(l));
            Assert.Equal("Door", LinkNames.TitleOf(new PhidgetsLinkInst { Name = " Door ", Input = "Sw" }));
        }

        [Fact]
        public async Task A_link_with_a_missing_end_does_not_start_and_names_what_is_missing()
        {
            var noInput = new PhidgetsLink(Named("Gone", "Lamp"), null, Lamp());
            var log = new LogCapture(noInput);
            Assert.False(await noInput.Start());
            Assert.False(noInput.IsRunning);
            Assert.Contains("Gone", noInput.LastError);
            Assert.True(log.Any("Gone"), log.ToString());
            Assert.False(noInput.ReopenMissing((s, p) => true));   // nothing to reopen until the config changes

            var noOutput = new PhidgetsLink(Named("Sw", "Nowhere"), Switch(), null);
            Assert.False(await noOutput.Start());
            Assert.Contains("Nowhere", noOutput.LastError);
            Assert.False(noOutput.ReopenMissing((s, p) => true));

            var noneListed = new PhidgetsLink(Named("Sw"), Switch());
            Assert.False(await noneListed.Start());
            Assert.Contains("no output", noneListed.LastError);
        }

        [Fact]
        public void Only_inputs_and_outputs_of_the_right_kind_are_used()
        {
            // An output passed as the input (or the other way round) counts as missing
            var link = new PhidgetsLink(new PhidgetsLinkInst(), Lamp(), Switch());
            Assert.Equal("", link.InputKey);
            Assert.Empty(link.OutputKeys);
            Assert.Null(link.Outputs.Single().Entry);
        }

        [Fact]
        public void For_looks_up_the_input_and_every_output_by_name()
        {
            var cfg = Yaml.Parse(@"
PhidgetsInputInstances:
  - Serial: 1
    UserVariable: Sw
PhidgetsOutputInstances:
  - Serial: 2
    HubPort: 3
    Channel: 4
    UserVariable: A
  - Serial: 5
    HubPort: 0
    Channel: 1
    UserVariable: B
");
            var link = PhidgetsLink.For(Named("Sw", "A", "Missing", "B"), cfg);
            Assert.Equal("1:0:0", link.InputKey);
            Assert.Equal(new[] { "2:3:4", "5:0:1" }, link.OutputKeys);
            Assert.Null(link.Outputs[1].Entry);
            Assert.Null(link.OutputChannel(0));                 // not running: nothing open
            Assert.Null(link.OutputChannel(7));
        }

        // ── A Button holding the switch on ────────────────────────────────────

        private static (PhidgetsLink link, List<(double reading, double duty)> seen) HoldableLink(string sw, PhidgetDevice output = null)
        {
            var input = Switch(); input.UserVariable = sw;
            var link = new PhidgetsLink(new PhidgetsLinkInst(), input, output ?? Lamp(0.1, 0.9));
            var seen = new List<(double, double)>();
            link.Changed += (r, d) => seen.Add((r, d[0]));
            return (link, seen);
        }

        [Fact]
        public void A_held_switch_drives_the_output_as_if_it_were_on_and_letting_go_goes_back_to_the_switch()
        {
            var (link, seen) = HoldableLink("Held1");
            R.Call(link, "Update", 0.0);                     // the switch itself is off
            Assert.Equal(0.1, seen.Last().duty, 6);

            HeldSwitches.Hold("Held1");
            try
            {
                R.Call(link, "OnHeldChanged", "Held1");      // what the Changed event does while the link runs
                Assert.Equal((1.0, 0.9), seen.Last());
                R.Call(link, "Update", 0.0);                 // the switch moving while held changes nothing
                Assert.Equal(0.9, seen.Last().duty, 6);
            }
            finally { HeldSwitches.LetGo("Held1"); }

            R.Call(link, "OnHeldChanged", "Held1");
            Assert.Equal((0.0, 0.1), seen.Last());           // back to the switch's own reading
        }

        [Fact]
        public void A_held_switch_also_sets_the_inputs_variable()
        {
            var (link, _) = HoldableLink("Held2");
            HeldSwitches.Hold("Held2");
            try
            {
                R.Call(link, "Update", 0.0);
                Assert.Equal(1, VariableManager.Get("Held2"));
            }
            finally { HeldSwitches.LetGo("Held2"); }
            R.Call(link, "Update", 0.0);
            Assert.Equal(0, VariableManager.Get("Held2"));
        }

        [Fact]
        public void Holding_another_switch_or_a_voltage_input_does_nothing()
        {
            var (link, seen) = HoldableLink("Held3");
            HeldSwitches.Hold("Other");
            try
            {
                R.Call(link, "OnHeldChanged", "Other");
                Assert.Empty(seen);
                R.Call(link, "Update", 0.0);
                Assert.Equal(0.1, seen.Last().duty, 6);
            }
            finally { HeldSwitches.LetGo("Other"); }

            var pot = Pot(); pot.UserVariable = "HeldPot";
            var potLink = new PhidgetsLink(new PhidgetsLinkInst(), pot, Lamp());
            double duty = -1;
            potLink.Changed += (r, d) => duty = d[0];
            HeldSwitches.Hold("HeldPot");
            try { R.Call(potLink, "Update", 0.0); }
            finally { HeldSwitches.LetGo("HeldPot"); }
            Assert.Equal(0, duty, 6);                         // a pot is not a switch: the reading counts
        }

        [Fact]
        public void A_switch_stays_held_until_every_button_on_it_lets_go()
        {
            var changes = new List<string>();
            void Seen(string n) { if (n == "Held4") changes.Add(n); }
            HeldSwitches.Changed += Seen;
            try
            {
                HeldSwitches.Hold(" Held4 ");                 // names are trimmed
                HeldSwitches.Hold("Held4");
                HeldSwitches.LetGo("Held4");
                Assert.True(HeldSwitches.IsHeld("Held4"));
                HeldSwitches.LetGo("Held4");
                Assert.False(HeldSwitches.IsHeld("Held4"));
                HeldSwitches.LetGo("Held4");                  // an extra let go is harmless
                Assert.False(HeldSwitches.IsHeld("Held4"));
                Assert.Equal(2, changes.Count);               // held, let go: not once per button
            }
            finally { HeldSwitches.Changed -= Seen; }
        }

        [Fact]
        public void Stop_before_Start_is_harmless()
        {
            var link = new PhidgetsLink(new PhidgetsLinkInst(), Switch(), Lamp());
            link.Stop();
            link.Disconnect();
            Assert.False(link.IsRunning);
        }

        [Fact]
        [Trait("Category", "Slow")]   // waits for the 5 s Phidget open timeout
        public async Task Start_without_the_device_fails_cleanly_and_reports_the_error()
        {
            var input = Switch(); input.Serial = Sim.NextSerial(); input.HubPort = -1; input.Channel = 0;
            var output = Lamp(); output.Serial = Sim.NextSerial(); output.HubPort = -1; output.Channel = 0;
            var link = new PhidgetsLink(new PhidgetsLinkInst { Name = "Test", Input = "Sw", Outputs = new List<string> { "Lamp" } }, input, output);
            var log = new LogCapture(link);

            bool started;
            using (Sim.RealOpens()) started = await link.Start();

            Assert.False(started);
            Assert.False(link.IsRunning);
            Assert.False(string.IsNullOrEmpty(link.LastError));
            Assert.True(log.Any("Error starting link"), log.ToString());
        }
    }

    /// <summary>How a Link finds its two ends by name, and which entries it then owns.</summary>
    public class LinkNamesTests
    {
        private static Config Cfg(string yaml) => Yaml.Parse(yaml);

        private const string Entries = @"
PhidgetsInputInstances:
  - Serial: 1
    HubPort: 0
    Channel: 0
    UserVariable: Door
  - Serial: 1
    HubPort: 0
    Channel: 1
    ProsimDataRef: S_REAL
    UserVariable: Mirrored
  - Serial: 1
    HubPort: 0
    Channel: 2
  - Serial: 1
    HubPort: 0
    Channel: 3
    UserVariable: Door
PhidgetsVoltageInputInstances:
  - Serial: 2
    HubPort: 0
    Channel: 0
    UserVariable: Dimmer
PhidgetsOutputInstances:
  - Serial: 3
    HubPort: 0
    Channel: 0
    UserVariable: Lamp
PhidgetsVoltageOutputInstances:
  - Serial: 4
    HubPort: 0
    UserVariable: Gauge
  - Serial: 4
    HubPort: 1
    UserVariable: Compass
    UseSinCos: true
";

        [Fact]
        public void Only_entries_set_to_Variable_can_be_picked()
        {
            var cfg = Cfg(Entries);
            var inputs = LinkNames.Inputs(cfg).Select(LinkNames.VariableOf).ToList();
            Assert.Equal(new[] { "Door", "Door", "Dimmer" }, inputs);   // not the one with a ProSim ref, not the unnamed one
            Assert.Equal(new[] { "Lamp", "Gauge" }, LinkNames.Outputs(cfg).Select(LinkNames.VariableOf));   // SIN/COS left out
        }

        [Fact]
        public void The_first_entry_with_the_name_wins_and_names_are_trimmed_but_case_sensitive()
        {
            var cfg = Cfg(Entries);
            Assert.Equal(0, LinkNames.FindInput(cfg, " Door ").Channel);
            Assert.IsType<PhidgetsVoltageInputInst>(LinkNames.FindInput(cfg, "Dimmer"));
            Assert.Null(LinkNames.FindInput(cfg, "door"));
            Assert.Null(LinkNames.FindInput(cfg, "Mirrored"));
            Assert.Null(LinkNames.FindInput(cfg, "Lamp"));            // an output is not an input
            Assert.Null(LinkNames.FindOutput(cfg, "Compass"));
            Assert.Null(LinkNames.FindInput(cfg, null));
            Assert.IsType<PhidgetsVoltageOutputInst>(LinkNames.FindOutput(cfg, "Gauge"));
        }

        [Fact]
        public void A_link_owns_exactly_the_entries_it_resolves_to()
        {
            var cfg = Cfg(Entries + @"
PhidgetsLinkInstances:
  - Input: Door
    Outputs: [Lamp]
  - Input: Missing
    Outputs: [Gauge]
");
            var owned = LinkNames.Owned(cfg);
            Assert.Equal(3, owned.Count);
            Assert.Contains(cfg.PhidgetsInputInstances[0], owned);
            Assert.DoesNotContain(cfg.PhidgetsInputInstances[3], owned);   // same name, but not the one the link uses
            Assert.Contains(cfg.PhidgetsOutputInstances[0], owned);
            Assert.Contains(cfg.PhidgetsVoltageOutputInstances[0], owned);
        }

        [Fact]
        public void A_link_owns_every_output_it_names_and_knows_which_link_drives_an_output()
        {
            var cfg = Cfg(Entries + @"
PhidgetsLinkInstances:
  - Name: Dim
    Input: Dimmer
    Outputs:
      - Lamp
      - Gauge
      - Nowhere
");
            var owned = LinkNames.Owned(cfg);
            Assert.Equal(3, owned.Count);
            Assert.Contains(cfg.PhidgetsVoltageInputInstances[0], owned);
            Assert.Contains(cfg.PhidgetsOutputInstances[0], owned);
            Assert.Contains(cfg.PhidgetsVoltageOutputInstances[0], owned);
            Assert.Equal("Dim", LinkNames.LinksDriving(cfg, cfg.PhidgetsVoltageOutputInstances[0]).Single().Name);
            Assert.Empty(LinkNames.LinksDriving(cfg, cfg.PhidgetsVoltageOutputInstances[1]));
        }

        [Fact]
        public void An_old_single_Output_is_ignored()
        {
            // Links used to name one Output; that field is gone, so such a link names no output until it is edited
            var cfg = Cfg(Entries + @"
PhidgetsLinkInstances:
  - Input: Door
    Output: Lamp
");
            var l = cfg.PhidgetsLinkInstances.Single();
            Assert.Empty(LinkNames.OutputNames(l));
            Assert.DoesNotContain(cfg.PhidgetsOutputInstances[0], LinkNames.Owned(cfg));
        }

        [Fact]
        public void A_button_can_hold_the_switches_links_read_and_names_the_links()
        {
            var cfg = Cfg(Entries + @"
PhidgetsLinkInstances:
  - Name: Unlock
    Input: Door
    Outputs: [Lamp]
  - Input: Dimmer
    Outputs: [Gauge]
  - Input: Door
    Outputs: [Gauge]
PhidgetsButtonInstances:
  - Name: Open door
    UserVariable: Door
");
            var switches = LinkNames.LinkedSwitches(cfg).ToList();
            Assert.Single(switches);                                        // the pot is not a switch
            Assert.Same(cfg.PhidgetsInputInstances[0], switches[0]);
            Assert.Equal(new[] { "Unlock", null }, LinkNames.LinksReading(cfg, switches[0]).Select(l => l.Name).ToArray());

            var button = cfg.PhidgetsButtonInstances[0];
            Assert.True(LinkNames.IsVariableMode(button));
            Assert.Equal("Door", LinkNames.VariableOf(button));
            Assert.Contains("UserVariable: Door", ConfigYaml.FullDocument(cfg));   // kept on save
        }

        [Fact]
        public void Nothing_is_owned_without_links()
        {
            Assert.Empty(LinkNames.Owned(Cfg(Entries)));
            Assert.Empty(LinkNames.Owned(null));
        }

        [Fact]
        public void The_dashboard_does_not_list_owned_inputs_or_named_voltage_inputs_as_waiting_for_ProSim()
        {
            var cfg = Cfg(Entries + @"
PhidgetsLinkInstances:
  - Input: Door
    Outputs: [Lamp]
");
            var inputs = StatusEntry.PlannedFromConfig(cfg, DeviceCategories.Inputs).ToList();
            Assert.Equal(3, inputs.Count);                              // 4 inputs, 1 owned by the link
            Assert.Contains(inputs, e => e.Name == "S_REAL");
            Assert.Contains(inputs, e => e.Name == "Door");             // the second "Door" runs on its own
            Assert.Empty(StatusEntry.PlannedFromConfig(cfg, DeviceCategories.VoltageIn));
        }
    }
}
