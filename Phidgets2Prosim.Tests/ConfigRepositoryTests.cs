using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>ConfigRepository: reading and writing config.yaml (the current directory), hubs, ProSim IP and schema migration.</summary>
    public class ConfigRepositoryTests : IDisposable
    {
        private readonly TempWorkDir _dir = new TempWorkDir();
        private readonly ConfigRepository _repo = new ConfigRepository();
        private readonly List<string> _info = new List<string>();
        private readonly List<string> _errors = new List<string>();

        public ConfigRepositoryTests()
        {
            _repo.InfoLog += _info.Add;
            _repo.ErrorLog += _errors.Add;
        }

        public void Dispose() => _dir.Dispose();

        private void Write(string yaml) => File.WriteAllText("config.yaml", yaml);
        private string Read() => File.ReadAllText("config.yaml");

        private const string V2 = @"GeneralConfig:
  Schema: 2.0
  ProSimIP: 192.168.1.5

PhidgetsHubsInstances:
   - Name: hub-a
     Serial: 100
     Enabled: true
   - Name: hub-b
     Serial: 200
     Enabled: false

PhidgetsOutputInstances:
  - Serial: 100
    HubPort: 0
    Channel: 1
    ProsimDataRef: I_ONE
";

        private const string V1 = @"GeneralConfig:
  Schema: 1.0
  ProSimIP: 10.1.1.1

PhidgetsHubsInstances:
   - hub-a
   - hub-b

PhidgetsOutputInstances:
  - Serial: 100
    HubPort: 0
    Channel: 1
    ProsimDataRef: I_ONE
";

        // ── EnsureExists / Load ───────────────────────────────────────────────

        [Fact]
        public void EnsureExists_creates_a_blank_current_schema_config_once()
        {
            _repo.EnsureExists();

            Assert.True(File.Exists("config.yaml"));
            var cfg = _repo.Load();
            Assert.Equal("2.0", cfg.GeneralConfig.Schema);
            Assert.Equal("127.0.0.1", cfg.GeneralConfig.ProSimIP);

            File.WriteAllText("config.yaml", V2);
            _repo.EnsureExists();                       // must not overwrite an existing file
            Assert.Equal(V2, Read());
        }

        [Fact]
        public void EnsureExists_writes_utf8_without_a_byte_order_mark()
        {
            _repo.EnsureExists();
            var bytes = File.ReadAllBytes("config.yaml");
            Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
        }

        [Fact]
        public void Load_returns_null_when_there_is_no_file()
            => Assert.Null(_repo.Load());

        [Fact]
        public void Load_reads_all_instance_lists()
        {
            Write(V2);
            var cfg = _repo.Load();
            Assert.Equal(2, cfg.PhidgetsHubsInstances.Count);
            Assert.Equal("I_ONE", cfg.PhidgetsOutputInstances.Single().ProsimDataRef);
        }

        [Fact]
        public void Load_of_malformed_yaml_returns_null_and_reports_an_error()
        {
            Write("PhidgetsOutputInstances: [");
            Assert.Null(_repo.Load());
            Assert.Contains(_errors, e => e.StartsWith("Error reading config.yaml"));
        }

        [Fact]
        public void Load_ignores_a_utf8_bom()
        {
            File.WriteAllText("config.yaml", V2, new UTF8Encoding(true));
            Assert.Equal("192.168.1.5", _repo.Load().GeneralConfig.ProSimIP);
        }

        // ── Save ──────────────────────────────────────────────────────────────

        [Fact]
        public void Save_edits_only_the_changed_entry_and_keeps_comments()
        {
            Write("# keep me\n" + V2 + "\n# trailing note\n");
            var cfg = _repo.Load();
            cfg.PhidgetsOutputInstances[0].ProsimDataRef = "I_TWO";

            _repo.Save(cfg);

            var text = Read();
            Assert.Contains("# keep me", text);
            Assert.Contains("# trailing note", text);
            Assert.Contains("I_TWO", text);
            Assert.DoesNotContain("I_ONE", text);
            Assert.Equal(2, _repo.Load().PhidgetsHubsInstances.Count);
        }

        [Fact]
        public void Save_with_no_changes_does_not_touch_the_file()
        {
            Write(V2);
            var stamp = File.GetLastWriteTimeUtc("config.yaml");
            System.Threading.Thread.Sleep(30);

            _repo.Save(_repo.Load());

            Assert.Equal(V2, Read());
            Assert.Equal(stamp, File.GetLastWriteTimeUtc("config.yaml"));
        }

        [Fact]
        public void Save_creates_the_file_when_it_does_not_exist()
        {
            var cfg = new Config();
            cfg.GeneralConfig.ProSimIP = "1.2.3.4";
            cfg.GeneralConfig.Schema = "2.0";
            cfg.PhidgetsOutputInstances = new List<PhidgetsOutputInst>
            { new PhidgetsOutputInst { Serial = 1, Channel = 2, ProsimDataRef = "I_X" } };

            _repo.Save(cfg);

            var back = _repo.Load();
            Assert.Equal("1.2.3.4", back.GeneralConfig.ProSimIP);
            Assert.Equal("I_X", back.PhidgetsOutputInstances.Single().ProsimDataRef);
        }

        [Fact]
        public void Save_falls_back_to_a_full_rewrite_when_general_settings_change()
        {
            Write(V2);
            var cfg = _repo.Load();
            cfg.GeneralConfig.OutputBlinkFastIntervalMs = 111;

            _repo.Save(cfg);

            Assert.Equal(111, _repo.Load().GeneralConfig.OutputBlinkFastIntervalMs);
            Assert.Contains(_info, i => i.Contains("rewritten in full"));
        }

        [Fact]
        public void Save_keeps_an_existing_byte_order_mark()
        {
            File.WriteAllText("config.yaml", V2, new UTF8Encoding(true));
            var cfg = _repo.Load();
            cfg.PhidgetsOutputInstances[0].Channel = 7;

            _repo.Save(cfg);

            var bytes = File.ReadAllBytes("config.yaml");
            Assert.True(bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
            Assert.Equal(7, _repo.Load().PhidgetsOutputInstances[0].Channel);
        }

        // ── ProSim IP ─────────────────────────────────────────────────────────

        [Fact]
        public void LoadProSimIP_returns_empty_when_missing()
        {
            Assert.Equal(string.Empty, _repo.LoadProSimIP());
            Write("GeneralConfig:\n  Schema: 2.0\n");
            Assert.Equal(string.Empty, _repo.LoadProSimIP());
        }

        [Fact]
        public void SaveProSimIP_replaces_the_line_and_keeps_the_rest()
        {
            Write(V2);
            _repo.SaveProSimIP("10.9.8.7");

            var cfg = _repo.Load();
            Assert.Equal("10.9.8.7", cfg.GeneralConfig.ProSimIP);
            Assert.Equal("2.0", cfg.GeneralConfig.Schema);
            Assert.Equal(2, cfg.PhidgetsHubsInstances.Count);
            Assert.Single(cfg.PhidgetsOutputInstances);
            Assert.Equal("10.9.8.7", _repo.LoadProSimIP());
        }

        [Fact]
        public void SaveProSimIP_without_a_file_does_nothing()
        {
            _repo.SaveProSimIP("10.9.8.7");
            Assert.False(File.Exists("config.yaml"));
        }

        [Fact]
        [Trait("Category", "Regression")]
        public void SaveProSimIP_when_the_key_is_missing_still_produces_a_loadable_config()
        {
            // Config has a GeneralConfig block but no ProSimIP line yet.
            Write("GeneralConfig:\n  Schema: 2.0\n\nPhidgetsOutputInstances:\n  - Serial: 1\n    HubPort: 0\n    Channel: 1\n    ProsimDataRef: I_X\n");

            _repo.SaveProSimIP("10.9.8.7");

            var cfg = _repo.Load();
            Assert.NotNull(cfg);
            Assert.Equal("10.9.8.7", cfg.GeneralConfig.ProSimIP);
            Assert.Equal("I_X", cfg.PhidgetsOutputInstances.Single().ProsimDataRef);
        }

        [Theory]
        [InlineData("PMDG 737")]
        [InlineData("737: my 'test' #1")]
        public void SaveAircraft_adds_or_replaces_the_line_and_keeps_the_rest(string name)
        {
            Write(V2);
            Assert.Equal(string.Empty, _repo.LoadAircraft());   // older configs: ProSim
            Assert.True(_repo.SaveAircraft("Other"));
            Assert.True(_repo.SaveAircraft(name));

            var cfg = _repo.Load();
            Assert.Equal(name, _repo.LoadAircraft());
            Assert.Equal("2.0", cfg.GeneralConfig.Schema);
            Assert.Equal(2, cfg.PhidgetsHubsInstances.Count);
            Assert.Single(File.ReadAllLines("config.yaml"), l => l.Contains("Aircraft:"));
        }

        [Fact]
        public void The_flight_simulator_address_is_this_pc_until_one_is_saved()
        {
            Write(V2);
            Assert.True(_repo.LoadMsfsAddress().IsLocal);
            Assert.Equal(500, _repo.LoadMsfsAddress().Port);

            _repo.SaveMsfsAddress(new SimConnectAddress("192.168.1.20", 5001));
            Assert.Equal("192.168.1.20:5001", _repo.LoadMsfsAddress().ToString());
            Assert.Equal(2, _repo.Load().PhidgetsHubsInstances.Count);

            _repo.SaveMsfsAddress(new SimConnectAddress("", 500));
            Assert.True(_repo.LoadMsfsAddress().IsLocal);
        }

        // ── Hubs ──────────────────────────────────────────────────────────────

        [Fact]
        public void LoadHubs_returns_an_empty_list_when_there_is_no_file_or_no_section()
        {
            Assert.Empty(_repo.LoadHubs());
            Write("GeneralConfig:\n  Schema: 2.0\n");
            Assert.Empty(_repo.LoadHubs());
        }

        [Fact]
        public void SaveHubs_replaces_the_hub_section_and_leaves_other_sections_alone()
        {
            Write(V2);

            _repo.SaveHubs(new List<PhidgetsHubInst>
            {
                new PhidgetsHubInst { Name = "only-hub", Serial = 555, Enabled = false },
            });

            var cfg = _repo.Load();
            var hub = Assert.Single(cfg.PhidgetsHubsInstances);
            Assert.Equal("only-hub", hub.Name);
            Assert.Equal(555, hub.Serial);
            Assert.False(hub.Enabled);
            Assert.Equal("192.168.1.5", cfg.GeneralConfig.ProSimIP);
            Assert.Equal("I_ONE", cfg.PhidgetsOutputInstances.Single().ProsimDataRef);
        }

        [Fact]
        public void SaveHubs_adds_the_section_when_missing()
        {
            Write("GeneralConfig:\n  Schema: 2.0\n  ProSimIP: 1.1.1.1\n");
            _repo.SaveHubs(new List<PhidgetsHubInst> { new PhidgetsHubInst { Name = "h", Serial = 1 } });
            Assert.Equal("h", _repo.LoadHubs().Single().Name);
        }

        [Fact]
        public void SaveHubs_round_trips_several_hubs_including_disabled_ones()
        {
            Write(V2);
            var hubs = Enumerable.Range(1, 5).Select(i => new PhidgetsHubInst { Name = "hub" + i, Serial = i * 1000, Enabled = i % 2 == 0 }).ToList();

            _repo.SaveHubs(hubs);

            var back = _repo.LoadHubs();
            Assert.Equal(hubs.Select(h => (h.Name, h.Serial, h.Enabled)), back.Select(h => (h.Name, h.Serial, h.Enabled)));
        }

        [Theory]
        [InlineData("MIP #1")]
        [InlineData("OH: panel")]
        [InlineData("- dash")]
        [InlineData("'quoted'")]
        [Trait("Category", "Regression")]
        public void SaveHubs_round_trips_hub_names_that_contain_yaml_special_characters(string name)
        {
            // BuildHubsBlock writes "Name: <raw text>" without quoting.
            Write(V2);
            _repo.SaveHubs(new List<PhidgetsHubInst> { new PhidgetsHubInst { Name = name, Serial = 7 } });

            var back = _repo.LoadHubs();

            Assert.True(back.Count == 1 && back[0].Name == name,
                $"hub name '{name}' came back as '{back.FirstOrDefault()?.Name}' (errors: {string.Join("; ", _errors)})");
        }

        // ── Schema migration ──────────────────────────────────────────────────

        [Fact]
        public void CheckAndMigrate_is_true_when_there_is_no_file()
            => Assert.True(_repo.CheckAndMigrate(h => throw new InvalidOperationException("must not be asked")));

        [Fact]
        public void CheckAndMigrate_leaves_a_v2_config_alone()
        {
            Write(V2);
            Assert.True(_repo.CheckAndMigrate(h => throw new InvalidOperationException("must not be asked")));
            Assert.Equal(V2, Read());
        }

        [Fact]
        public void CheckAndMigrate_hands_the_provider_one_stub_per_v1_hub_name()
        {
            Write(V1);
            List<PhidgetsHubInst> seen = null;

            _repo.CheckAndMigrate(stubs => { seen = stubs; return null; });

            Assert.Equal(new[] { "hub-a", "hub-b" }, seen.Select(s => s.Name));
            Assert.All(seen, s => { Assert.Equal(0, s.Serial); Assert.True(s.Enabled); });
        }

        [Fact]
        public void CheckAndMigrate_upgrades_a_v1_config_using_the_hubs_the_user_supplies()
        {
            Write(V1);

            bool ok = _repo.CheckAndMigrate(stubs => stubs.Select((s, i) =>
                new PhidgetsHubInst { Name = s.Name, Serial = 1000 + i, Enabled = true }).ToList());

            Assert.True(ok);
            var cfg = _repo.Load();
            Assert.Equal("2.0", cfg.GeneralConfig.Schema);
            Assert.Equal("10.1.1.1", cfg.GeneralConfig.ProSimIP);
            Assert.Equal(new[] { 1000, 1001 }, cfg.PhidgetsHubsInstances.Select(h => h.Serial));
            Assert.Equal("I_ONE", cfg.PhidgetsOutputInstances.Single().ProsimDataRef);
            Assert.True(File.Exists("config.yaml.v1.bak"));
            Assert.Equal(V1, File.ReadAllText("config.yaml.v1.bak"));
        }

        [Fact]
        public void CheckAndMigrate_returns_false_and_keeps_the_file_when_the_user_cancels()
        {
            Write(V1);
            Assert.False(_repo.CheckAndMigrate(stubs => null));
            Assert.Equal(V1, Read());
            Assert.False(File.Exists("config.yaml.v1.bak"));
        }

        [Fact]
        public void CheckAndMigrate_does_not_run_twice()
        {
            Write(V1);
            _repo.CheckAndMigrate(stubs => stubs.Select(s => new PhidgetsHubInst { Name = s.Name, Serial = 5 }).ToList());
            var after = Read();

            Assert.True(_repo.CheckAndMigrate(h => throw new InvalidOperationException("already v2")));
            Assert.Equal(after, Read());
        }

        [Fact]
        [Trait("Category", "Regression")]
        public void A_v2_config_whose_schema_line_is_missing_is_not_mistaken_for_v1_and_rejected()
        {
            // Hubs are already objects, but no "Schema:" key: CheckAndMigrate assumes 1.0 and then tries to read the hubs as strings.
            Write("GeneralConfig:\n  ProSimIP: 1.1.1.1\n\nPhidgetsHubsInstances:\n   - Name: hub-a\n     Serial: 100\n     Enabled: true\n");

            bool ok = _repo.CheckAndMigrate(stubs => stubs);

            Assert.True(ok, "CheckAndMigrate rejected a config with object-style hubs: " + string.Join("; ", _errors));
        }
    }
}
