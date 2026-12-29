using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>The dashboard status: per-type counts, hub reachability and the overall banner.</summary>
    public class StatusBuilderTests
    {
        public StatusBuilderTests() { SimName.Current = "ProSim"; }   // (a test that opens the window may have changed it)

        private static readonly DateTime Now = new DateTime(2026, 12, 10, 12, 0, 0);
        private static readonly DateTime LongAgo = Now.AddMinutes(-1);

        private static StatusEntry Dev(string category, int serial, bool attached, DateTime? loadedAt = null, string name = "REF", int hubPort = 0)
        {
            var e = new StatusEntry { Category = category, Name = name, HubPort = hubPort, LoadedAt = loadedAt ?? LongAgo };
            e.Parts.Add(new StatusPart(serial, hubPort, () => attached));
            return e;
        }

        private static PhidgetsHubInst Hub(int serial, string name = "hub", bool enabled = true)
            => new PhidgetsHubInst { Serial = serial, Name = name, Enabled = enabled };

        private static StatusSnapshot Build(IEnumerable<StatusEntry> entries, IEnumerable<PhidgetsHubInst> hubs,
            Func<int, bool> seen = null, bool watching = true, bool prosim = true)
            => StatusBuilder.Build(entries, hubs, seen ?? (s => true), watching ? LongAgo : (DateTime?)null, prosim, Now);

        [Fact]
        public void Everything_attached_is_all_running()
        {
            var snap = Build(new[] { Dev("Outputs", 1, true), Dev("Outputs", 1, true), Dev("Inputs", 1, true) }, new[] { Hub(1) });

            Assert.Equal(Health.Ok, snap.Overall);
            Assert.Equal("All 3 devices running", snap.Headline);
            var outputs = snap.Categories.Single(c => c.Category == "Outputs");
            Assert.Equal(2, outputs.Total);
            Assert.Equal(2, outputs.Running);
            Assert.Equal(Health.Ok, snap.Hubs.Single().Health);
        }

        [Fact]
        public void Missing_devices_are_counted_per_type_and_listed_on_their_hub()
        {
            var snap = Build(new[]
            {
                Dev("Inputs", 1, true), Dev("Inputs", 1, false, name: "SW_A"), Dev("Inputs", 1, false, name: "SW_B"),
                Dev("DC Motors", 1, false, name: "SPEEDBRAKE"),
            }, new[] { Hub(1, "sim-hub") });

            Assert.Equal(Health.Failed, snap.Overall);
            Assert.Equal("3 of 4 devices not detected", snap.Headline);

            var inputs = snap.Categories.Single(c => c.Category == "Inputs");
            Assert.Equal(1, inputs.Running);
            Assert.Equal(2, inputs.Failed);

            var hub = snap.Hubs.Single();
            Assert.Equal(Health.Warning, hub.Health);          // reachable (one input answers) but devices missing
            Assert.Equal("Connected", hub.StateText);
            Assert.Equal(new[] { "SPEEDBRAKE" }, hub.Drives.Select(d => d.Name));
            Assert.Equal(Health.Failed, hub.Drives[0].Health);
            Assert.Equal(new[] { "SW_A", "SW_B" }, hub.Problems.Select(d => d.Name));
        }

        [Fact]
        public void Freshly_opened_devices_are_starting_not_failed()
        {
            var snap = Build(new[] { Dev("Outputs", 1, false, loadedAt: Now.AddSeconds(-2)) }, new[] { Hub(1) });

            Assert.Equal(Health.Starting, snap.Overall);
            Assert.Equal(Health.Starting, snap.Categories.Single().Health);
        }

        [Fact]
        public void A_device_whose_open_is_still_running_is_starting_even_after_the_grace_period()
        {
            bool opening = true;
            var e = new StatusEntry { Category = "Inputs", Name = "SW", LoadedAt = LongAgo };
            e.Parts.Add(new StatusPart(1, 0, () => false, () => opening));   // e.g. queued, or between retries

            Assert.Equal(Health.Starting, Build(new[] { e }, new[] { Hub(1) }).Categories.Single().Health);

            opening = false;                                                 // the open gave up
            Assert.Equal(Health.Failed, Build(new[] { e }, new[] { Hub(1) }).Categories.Single().Health);
        }

        [Fact]
        public void Hub_not_seen_after_the_grace_period_is_not_reachable()
        {
            var snap = Build(new[] { Dev("Outputs", 7, false) }, new[] { Hub(7, "far-hub") }, seen: s => false);

            var hub = snap.Hubs.Single();
            Assert.Equal(Health.Failed, hub.Health);
            Assert.Equal("Not reachable", hub.StateText);
            Assert.StartsWith("1 hub not reachable", snap.Headline);
            Assert.Contains(snap.Details, d => d.Contains("far-hub (7)"));
        }

        [Fact]
        public void Hub_that_was_only_just_watched_is_connecting()
        {
            var snap = StatusBuilder.Build(new StatusEntry[0], new[] { Hub(7) }, s => false, Now.AddSeconds(-3), true, Now);

            Assert.Equal(Health.Starting, snap.Hubs.Single().Health);
            Assert.Equal(Health.Starting, snap.Overall);
        }

        [Fact]
        public void Inputs_waiting_for_ProSim_are_not_failures()
        {
            var planned = StatusEntry.Planned("Inputs", "SW", 1, 0, 3);
            var snap = Build(new[] { Dev("Outputs", 1, true), planned }, new[] { Hub(1) }, prosim: false);

            Assert.Equal(Health.Waiting, snap.Overall);
            Assert.Equal("Waiting for ProSim", snap.Headline);
            Assert.Equal(Health.Waiting, snap.Categories.Single(c => c.Category == "Inputs").Health);
            Assert.Equal(Health.Waiting, snap.Hubs.Single().Health);   // connected, but its inputs are not checked yet
            Assert.Equal("Waits for ProSim", snap.Hubs.Single().StateText);
        }

        [Fact]
        public void Connected_hub_is_not_green_until_every_device_on_it_is_checked()
        {
            var snap = Build(new[]
            {
                Dev("Outputs", 1, true), Dev("Outputs", 1, true),
                Dev("DC Motors", 1, false, loadedAt: Now.AddSeconds(-2)),   // still opening
            }, new[] { Hub(1) });

            var hub = snap.Hubs.Single();
            Assert.Equal(Health.Starting, hub.Health);
            Assert.Equal("Checking devices…", hub.StateText);
            Assert.Equal(2, hub.Checked);
            Assert.Equal(3, hub.Total);
        }

        [Fact]
        public void Disabled_hub_used_by_mappings_is_a_problem()
        {
            var snap = Build(new[] { Dev("Outputs", 5, false) }, new[] { Hub(5, enabled: false) });

            var hub = snap.Hubs.Single();
            Assert.Equal(Health.Failed, hub.Health);
            Assert.Equal("Disabled", hub.StateText);
        }

        [Fact]
        public void Mapping_on_a_serial_that_is_not_a_configured_hub_gets_its_own_card()
        {
            var snap = Build(new[] { Dev("Outputs", 1, true), Dev("DC Motors", 99, true, hubPort: -1) }, new[] { Hub(1) });

            Assert.Equal(2, snap.Hubs.Count);
            Assert.Equal("USB device", snap.Hubs[1].Name);
            Assert.Equal(99, snap.Hubs[1].Serial);
        }

        [Fact]
        public void Link_output_on_another_hub_is_listed_on_both_hubs()
        {
            var link = new StatusEntry { Category = "Links", Name = "Backlight", LoadedAt = LongAgo };
            link.Parts.Add(new StatusPart(1, 0, () => true));
            link.Parts.Add(new StatusPart(2, 3, () => false));

            var snap = Build(new[] { link }, new[] { Hub(1), Hub(2) });

            Assert.All(snap.Hubs, h => Assert.Equal(1, h.Total));
            Assert.Equal(Health.Failed, snap.Categories.Single().Health); // the output is not attached
        }

        [Fact]
        public void A_throwing_attach_check_counts_as_not_attached()
        {
            var e = new StatusEntry { Category = "Outputs", Name = "X", LoadedAt = LongAgo };
            e.Parts.Add(new StatusPart(1, 0, () => throw new InvalidOperationException()));

            var snap = Build(new[] { e }, new[] { Hub(1) });

            Assert.Equal(1, snap.Categories.Single().Failed);
        }

        [Fact]
        public void Hub_cards_are_alphabetical_with_extra_cards_last()
        {
            var snap = Build(new[] { Dev("Outputs", 1, true), Dev("DC Motors", 99, true, hubPort: -1) },
                new[] { Hub(1, "hub-PED-1"), Hub(2, "hub-OH-10"), Hub(3, "hub-OH-2"), Hub(4, "Hub-MIP-1") });

            Assert.Equal(new[] { "Hub-MIP-1", "hub-OH-2", "hub-OH-10", "hub-PED-1", "USB device" }, snap.Hubs.Select(h => h.Name));
        }

        [Theory]
        [InlineData("hub-OH-2", "hub-OH-10")]
        [InlineData("alpha", "Bravo")]
        [InlineData("hub5000-MIP-3", "hub5000-motors")]
        [InlineData("a2", "a02b")]
        [InlineData(null, "a")]
        public void Natural_order_reads_numbers_as_numbers_and_ignores_case(string first, string second)
        {
            Assert.True(NaturalComparer.Instance.Compare(first, second) < 0);
            Assert.True(NaturalComparer.Instance.Compare(second, first) > 0);
        }

        [Fact]
        public void Empty_setup_says_what_to_do()
        {
            var snap = Build(new StatusEntry[0], new PhidgetsHubInst[0]);

            Assert.Equal(Health.Off, snap.Overall);
            Assert.Contains("Manage Hubs", snap.Details.Single());
        }
    }
}
