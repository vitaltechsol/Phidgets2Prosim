using System;
using System.Collections.Generic;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// The I/O Mappings grid shows rows whose device is not detected in red: each row finds its health in the dashboard
    /// status by the mapping's key (what it is wired to), which must match the key the running device was tracked under.
    /// </summary>
    public class StatusKeyTests
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 11, 12, 0, 0);

        private static StatusEntry Entry(string key, bool attached, string category = "Outputs")
        {
            var e = new StatusEntry { Category = category, Name = "REF", HubPort = 0, LoadedAt = Now.AddMinutes(-1), Key = key };
            e.Parts.Add(new StatusPart(1, 0, () => attached));
            return e;
        }

        private static StatusSnapshot Build(params StatusEntry[] entries)
            => StatusBuilder.Build(entries, new[] { new PhidgetsHubInst { Serial = 1, Name = "hub", Enabled = true } },
                s => true, Now.AddMinutes(-1), true, Now);

        [Fact]
        public void The_key_follows_what_the_mapping_is_wired_to()
        {
            var a = new PhidgetsOutputInst { Serial = 1, HubPort = 2, Channel = 3, ProsimDataRef = "I_A" };
            var same = new PhidgetsOutputInst { Serial = 1, HubPort = 2, Channel = 3, ProsimDataRef = " I_A ", Inverse = true };
            var moved = new PhidgetsOutputInst { Serial = 1, HubPort = 2, Channel = 4, ProsimDataRef = "I_A" };

            Assert.Equal(StatusEntry.KeyOf(a), StatusEntry.KeyOf(same));      // other settings do not matter
            Assert.NotEqual(StatusEntry.KeyOf(a), StatusEntry.KeyOf(moved));  // another channel is another device
            Assert.Null(StatusEntry.KeyOf(null));
        }

        [Fact]
        public void Kinds_on_the_same_channel_do_not_share_a_key()
        {
            var output = new PhidgetsOutputInst { Serial = 1, HubPort = 2, Channel = 3, ProsimDataRef = "X" };
            var audio = new PhidgetsAudioInst { Serial = 1, HubPort = 2, Channel = 3, ProsimDataRef = "X" };
            var input = new PhidgetsInputInst { Serial = 1, HubPort = 2, Channel = 3, ProsimDataRef = "X" };

            Assert.Equal(3, new HashSet<string> { StatusEntry.KeyOf(output), StatusEntry.KeyOf(audio), StatusEntry.KeyOf(input) }.Count);
        }

        [Fact]
        public void Motors_and_links_are_keyed_by_their_own_refs_and_ends()
        {
            var m1 = new PhidgetsDCMotorInst { Serial = 1, HubPort = 0, RefTargetPos = "a" };
            var m2 = new PhidgetsDCMotorInst { Serial = 1, HubPort = 0, RefTargetPos = "b" };
            Assert.NotEqual(StatusEntry.KeyOf(m1), StatusEntry.KeyOf(m2));

            PhidgetsLinkInst Link(params string[] outs) => new PhidgetsLinkInst { Name = "Dimmer", Input = "Pot", Outputs = new List<string>(outs) };
            var l1 = Link("Lamp A");
            var l2 = Link("Lamp B");
            Assert.NotEqual(StatusEntry.KeyOf(l1), StatusEntry.KeyOf(l2));
            Assert.NotEqual(StatusEntry.KeyOf(l1), StatusEntry.KeyOf(Link("Lamp A", "Lamp B")));
            Assert.Equal(StatusEntry.KeyOf(l1), StatusEntry.KeyOf(Link("Lamp A")));
        }

        [Fact]
        public void The_snapshot_gives_each_mapping_its_health_by_key()
        {
            var snap = Build(Entry("ok", true), Entry("missing", false), Entry(null, false));

            Assert.Equal(Health.Ok, snap.HealthByKey["ok"]);
            Assert.Equal(Health.Failed, snap.HealthByKey["missing"]);
            Assert.Equal(2, snap.HealthByKey.Count);   // entries without a key are left out
        }

        [Fact]
        public void Failed_wins_when_two_mappings_share_a_key()
        {
            Assert.Equal(Health.Failed, Build(Entry("k", true), Entry("k", false)).HealthByKey["k"]);
            Assert.Equal(Health.Failed, Build(Entry("k", false), Entry("k", true)).HealthByKey["k"]);
        }

        [Fact]
        public void Inputs_not_opened_yet_are_keyed_like_the_grid_rows()
        {
            var inst = new PhidgetsInputInst { Serial = 5, HubPort = 1, Channel = 2, ProsimDataRef = "S_X" };
            var cfg = new Config { PhidgetsInputInstances = new List<PhidgetsInputInst> { inst } };

            foreach (var e in StatusEntry.PlannedFromConfig(cfg, DeviceCategories.Inputs))
                Assert.Equal(StatusEntry.KeyOf(inst), e.Key);
        }
    }
}
