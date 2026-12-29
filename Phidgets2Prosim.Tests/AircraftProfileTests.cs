using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    public class AircraftProfileTests : IDisposable
    {
        private readonly string _dir = Path.Combine(Path.GetTempPath(), "p2p_aircraft_" + Guid.NewGuid().ToString("N"));
        private readonly AircraftStore _store;
        private readonly List<string> _errors = new List<string>();

        public AircraftProfileTests() { _store = new AircraftStore(_dir); _store.ErrorLog += _errors.Add; }
        public void Dispose() { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); }

        private static AircraftProfile Sample() => new AircraftProfile
        {
            Name = "PMDG 737", SdkHeader = @"C:\x\PMDG_NG3_SDK.h",
            Mappings =
            {
                new RefMapping { ProsimRef = "system.switches.S_B", Write = new WriteMap { Ref = "EVT_B", Action = WriteAction.Toggle, State = "B_Sw", Values = new Dictionary<int, double> { { 0, 1 }, { 1, 0 } } } },
                new RefMapping { ProsimRef = "system.gauge.G_A", Read = new ReadMap { Ref = "A:X:1, percent", Scale = 0.25, Offset = -1.5 } },
                new RefMapping { ProsimRef = "system.audio.S_C", Ignore = true },
            },
        };

        [Fact]
        public void What_is_saved_can_be_loaded()
        {
            _store.Save(Sample());
            var p = Assert.Single(_store.LoadAll());
            Assert.Equal("PMDG 737", p.Name);
            Assert.Equal(AircraftKind.Pmdg, p.Kind);
            Assert.Equal(@"C:\x\PMDG_NG3_SDK.h", p.SdkHeader);
            var w = p.Find("SYSTEM.switches.S_B").Write;
            Assert.Equal((WriteAction.Toggle, "B_Sw", 1.0, 0.0), (w.Action, w.State, w.Values[0], w.Values[1]));
            var r = p.Find("system.gauge.G_A").Read;
            Assert.Equal(("A:X:1, percent", 0.25, -1.5), (r.Ref, r.Scale, r.Offset));
            Assert.True(p.Find("system.audio.S_C").Ignore);
            Assert.Null(p.Find("system.audio.S_C").Read);
            Assert.Empty(_errors);
        }

        [Fact]
        public void Saving_again_uses_the_same_file()
        {
            var p = Sample();
            _store.Save(p);
            p.Name = "Renamed";
            _store.Save(p);
            Assert.Equal("Renamed", Assert.Single(_store.LoadAll()).Name);
            Assert.Single(Directory.GetFiles(_dir));     // no .tmp left behind
        }

        [Fact]
        public void A_broken_file_is_reported_and_left_alone()
        {
            _store.Save(Sample());
            string bad = Path.Combine(_dir, "bad.yaml");
            File.WriteAllText(bad, "Name: [");
            Assert.Single(_store.LoadAll());
            Assert.Contains("bad.yaml", Assert.Single(_errors));
            Assert.Equal("Name: [", File.ReadAllText(bad));
        }

        [Fact]
        public void Removing_keeps_the_mappings_in_a_file()
        {
            var p = Sample();
            _store.Save(p);
            _store.Remove(p);
            Assert.Empty(_store.LoadAll());
            Assert.Single(Directory.GetFiles(_dir, "*.removed"));
        }

        [Fact]
        public void No_folder_means_no_aircraft() => Assert.Empty(_store.LoadAll());

        [Fact]
        public void Knows_what_still_has_to_be_mapped()
        {
            var p = Sample();
            Assert.False(p.NeedsMapping(new RefUse { Name = "system.switches.S_B", Writes = true }));
            Assert.True(p.NeedsMapping(new RefUse { Name = "system.switches.S_B", Reads = true }));
            Assert.False(p.NeedsMapping(new RefUse { Name = "system.audio.S_C", Reads = true }));
            Assert.True(p.NeedsMapping(new RefUse { Name = "system.audio.S_D", Reads = true }));
        }

        [Fact]
        public void Collects_the_refs_of_every_kind_of_device()
        {
            var cfg = new Config
            {
                PhidgetsOutputInstances = new List<PhidgetsOutputInst> { new PhidgetsOutputInst { ProsimDataRef = "I_A", ProsimDataRefOff = "I_OFF" } },
                PhidgetsGateInstances = new List<PhidgetsGateInst> { new PhidgetsGateInst { ProsimDataRef = "B_A", ProsimDataRef2 = "B_B" } },
                PhidgetsInputInstances = new List<PhidgetsInputInst> { new PhidgetsInputInst { ProsimDataRef = "S_A" }, new PhidgetsInputInst { ProsimDataRef = "S_A" }, new PhidgetsInputInst { ProsimDataRef = "test" }, new PhidgetsInputInst() },
                PhidgetsVoltageInputInstances = new List<PhidgetsVoltageInputInst> { new PhidgetsVoltageInputInst { ProsimDataRef = "A_A", ProsimDataRefOnOff = "S_ONOFF" } },
                PhidgetsBLDCMotorInstances = new List<PhidgetsBLDCMotorInst> { new PhidgetsBLDCMotorInst { RefCurrentPos = "system.analog.A_A", RefTargetPos = "system.gauge.G_T" } },
                PhidgetsButtonInstances = new List<PhidgetsButtonInst> { new PhidgetsButtonInst { Name = "GP", ProsimDataRef = "S_GP" } },
                CustomParkingBrakeInstance = new CustomParkingBrakeInst(),
            };
            var uses = RefCollector.Collect(cfg);
            string Dir(string n) { var u = uses.Single(x => x.Name == n); return (u.Reads ? "r" : "") + (u.Writes ? "w" : ""); }
            Assert.Equal("r", Dir("system.indicators.I_OFF"));
            Assert.Equal("r", Dir("system.gates.B_B"));
            Assert.Equal("w", Dir("system.switches.S_A"));
            Assert.Equal("w", Dir("system.switches.S_ONOFF"));
            Assert.Equal("rw", Dir("system.analog.A_A"));       // an axis writes it, the motor reads it
            Assert.Equal("r", Dir("system.gauge.G_T"));
            Assert.Equal("w", Dir("system.switches.S_GP"));
            Assert.Equal("r", Dir("system.gates.B_PARKING_BRAKE_RELEASE"));
            Assert.DoesNotContain(uses, u => u.Name.EndsWith("test"));
        }
    }

    public class AircraftCatalogTests
    {
        private readonly AircraftCatalog _c = new AircraftCatalog(PmdgSdkHeaderTests.Parsed());

        [Fact]
        public void Suggests_the_control_and_the_lamp()
        {
            Assert.Equal("EVT_OH_BAT", _c.Suggest("system.switches.S_OH_BATTERY", "Battery [0:Off, 1:On]", true, 5)[0].Ref);
            Assert.Equal("ELEC_annunBAT_DISCHARGE", _c.Suggest("system.indicators.I_OH_BAT_DISCHARGE", "Bat discharge", false, 5)[0].Ref);
        }

        [Fact]
        public void A_new_mapping_translates_the_positions_by_their_names()
        {
            var w = _c.NewWrite("system.switches.S_OH_BAT", "Battery [0:On, 1:Bat, 2:Off]", "EVT_OH_BAT");
            Assert.Equal(WriteAction.Position, w.Action);
            Assert.Equal(new Dictionary<int, double> { { 0, 2 }, { 1, 1 }, { 2, 0 } }, w.Values);
        }

        [Theory]
        [InlineData("system.switches.S_X", "Test [0:Off, 1:Pushed]", WriteAction.Hold)]
        [InlineData("system.switches.S_X", "Test [0:Off, 1:On]", WriteAction.Position)]
        [InlineData("system.encoders.E_X", "Heading", WriteAction.Wheel)]
        public void A_new_mapping_moves_the_control_the_way_the_prosim_one_does(string name, string description, WriteAction action) =>
            Assert.Equal(action, _c.NewWrite(name, description, "EVT_OH_BAT").Action);

        [Fact]
        public void Labels_that_cannot_all_be_matched_translate_nothing()
        {
            var on = new Dictionary<int, string> { { 0, "Off" }, { 1, "A On" }, { 2, "Stby Rud" } };
            Assert.Equal(new Dictionary<int, double> { { 0, 1 }, { 1, 2 }, { 2, 0 } },
                AircraftCatalog.MatchLabels(on, new Dictionary<int, string> { { 0, "STBY/RUD" }, { 1, "OFF" }, { 2, "ON" } }));
            Assert.Null(AircraftCatalog.MatchLabels(on, new Dictionary<int, string> { { 0, "OFF" }, { 1, "ON" } }));
        }

        // The refs that made earlier versions of the matcher sure of the wrong thing
        private static readonly AircraftCatalog Cockpit = new AircraftCatalog(PmdgSdkHeader.Parse(@"
#define PMDG_NG3_DATA_NAME ""PMDG_NG3_Data""
#define PMDG_NG3_DATA_ID 0x4E477831
#define PMDG_NG3_DATA_DEFINITION 0x4E477832
struct PMDG_NG3_Data
{
    unsigned char ELEC_BatSelector;            // 0: OFF  1: BAT  2: ON
    unsigned char ELEC_StandbyPowerSelector;   // 0: BAT  1: OFF  2: AUTO
    unsigned char MAIN_GearLever;              // 0: UP  1: OFF  2: DOWN
    bool          ELEC_annunBAT_DISCHARGE;
    bool          MAIN_annunBELOW_GS[2];
};
#define THIRD_PARTY_EVENT_ID_MIN 0x00011000
#define EVT_OH_ELEC_BATTERY_SWITCH (THIRD_PARTY_EVENT_ID_MIN + 1)
#define EVT_OH_ELEC_BATTERY_GUARD (THIRD_PARTY_EVENT_ID_MIN + 2)
#define EVT_ACP_FO_REC_FLT (THIRD_PARTY_EVENT_ID_MIN + 3)
#define EVT_ACP_FO_VOL_NAV1 (THIRD_PARTY_EVENT_ID_MIN + 4)
#define EVT_ACP_CAPT_VOL_NAV1 (THIRD_PARTY_EVENT_ID_MIN + 5)
#define EVT_MCP_N1_SWITCH (THIRD_PARTY_EVENT_ID_MIN + 6)
#define EVT_GEAR_LEVER (THIRD_PARTY_EVENT_ID_MIN + 7)
"));

        [Theory]
        [InlineData("system.switches.S_OH_BATTERY", "Battery switch [0:Off, 1:On]", "EVT_OH_ELEC_BATTERY_SWITCH")]
        [InlineData("system.switches.S_MIP_GEAR", "Gear [0:Off, 1:Down, 2:Up]", "EVT_GEAR_LEVER")]       // not K:GEAR_SET
        [InlineData("system.analog.A_ASP2_NAV_1_VOLUME", "ASP FO NAV 1 vol volume [0 - 255]", "EVT_ACP_FO_VOL_NAV1")]
        [InlineData("system.analog.A_ASP2_FLT_VOLUME", "ASP FO FLT vol volume [0 - 255]", null)]         // has no volume event
        [InlineData("system.switches.S_MIP_N1_SET", "N1 SET [0:AUTO, 1:1, 2:2, 3:Both]", null)]          // the MCP button is another one
        [InlineData("system.switches.S_GEAR", "Gear [0:In, 1:Middle, 2:Out]", null)]                     // positions that cannot be told apart
        [InlineData("system.indicators.I_MIP_BELOW_GS_FO", "Below GS FO", "MAIN_annunBELOW_GS[1]")]
        [InlineData("system.gates.B_STANDBY_POWER", "Standby Power", null)]                              // a selector is no relay
        public void One_click_offers_only_what_is_certain(string name, string description, string expected) =>
            Assert.Equal(expected, Cockpit.SuggestBest(name, description, name.Contains("switches") || name.Contains("analog"))?.Ref);

        // ── Without ProSim: the config keeps the reference of the aircraft itself ──

        [Theory]
        [InlineData("system.switches.@EVT_OH_ELEC_BATTERY_SWITCH", "EVT_OH_ELEC_BATTERY_SWITCH", WriteAction.Position)]
        [InlineData("system.switches.@EVT_MCP_N1_SWITCH", "EVT_MCP_N1_SWITCH", WriteAction.Hold)]      // nothing says where it is: a button
        [InlineData("system.encoders.@EVT_MCP_N1_SWITCH", "EVT_MCP_N1_SWITCH", WriteAction.Wheel)]
        [InlineData("system.analog.@EVT_ACP_FO_VOL_NAV1", "EVT_ACP_FO_VOL_NAV1", WriteAction.Position)]
        [InlineData("system.switches.@K:PARKING_BRAKES", "K:PARKING_BRAKES", WriteAction.Push)]
        [InlineData("system.switches.@K:GEAR_SET", "K:GEAR_SET", WriteAction.Position)]
        public void The_control_type_follows_from_the_aircrafts_own_reference(string name, string aircraftRef, WriteAction action)
        {
            var w = Cockpit.NewWrite(name, "", aircraftRef);
            Assert.Equal((aircraftRef, action, (Dictionary<int, double>)null, 1.0), (w.Ref, w.Action, w.Values, w.Scale));
        }

        [Fact]
        public void An_event_has_the_positions_of_the_control_it_moves()
        {
            Assert.Equal("ON", Cockpit.LabelsFor("EVT_OH_ELEC_BATTERY_SWITCH")[2]);
            Assert.Equal("DOWN", Cockpit.LabelsFor("EVT_GEAR_LEVER")[2]);
            Assert.Empty(Cockpit.LabelsFor("EVT_MCP_N1_SWITCH"));
            Assert.Empty(Cockpit.LabelsFor("not a ref"));
        }

        [Fact]
        public void A_reference_without_a_prosim_name_can_be_mapped_and_shown()
        {
            var use = Assert.Single(RefCollector.Collect(new Config { PhidgetsInputInstances = new List<PhidgetsInputInst> { new PhidgetsInputInst { ProsimDataRef = "@EVT_GEAR_LEVER" } } }));
            Assert.Equal("system.switches.@EVT_GEAR_LEVER", use.Name);
            Assert.Equal(("EVT_GEAR_LEVER", "S_X"), (OwnRef.Show(use.Name), OwnRef.Show("S_X")));
            Assert.Equal("EVT_GEAR_LEVER", Cockpit.SuggestBest(use.Name, "", true).Ref);                 // another aircraft with the same name
            Assert.Null(Cockpit.SuggestBest("system.switches.@EVT_CDU_L_A", "", true));                  // one without it
        }

        [Fact]
        public void Ranges_are_turned_into_each_other()
        {
            Assert.True(AircraftCatalog.MatchRanges("Throttle [0 - 255]", "Axis [-16383 - 16383]", out double scale, out double offset));
            Assert.Equal((-16383.0, 16383.0), (offset, Math.Round(255 * scale + offset, 1)));
            Assert.False(AircraftCatalog.MatchRanges("Throttle", "Axis [0 - 100]", out scale, out offset));
            Assert.Equal((1.0, 0.0), (scale, offset));
        }

        [Theory]
        [InlineData("Inputs", "S_OH_BATTERY", "system.switches.S_OH_BATTERY")]
        [InlineData("Outputs", " I_X ", "system.indicators.I_X")]
        [InlineData("Gates", "system.gates.B_X", "system.gates.B_X")]
        [InlineData("Outputs", "test", null)]
        [InlineData("Links", "S_X", null)]
        public void The_form_knows_the_full_name_of_a_ref(string category, string text, string expected) => Assert.Equal(expected, Form1.FullRef(category, text));

        [Fact]
        public void Finds_the_installed_aircraft_once_for_all_variants()
        {
            string root = Path.Combine(Path.GetTempPath(), "p2p_" + Guid.NewGuid().ToString("N"));
            try
            {
                foreach (string p in new[] { @"Community\pmdg-aircraft-737", @"Community\pmdg-aircraft-738", @"Community\other-pmdg-livery" }) Directory.CreateDirectory(Path.Combine(root, p));
                foreach (string p in new[] { @"Community\pmdg-aircraft-737", @"Community\pmdg-aircraft-738" })
                {
                    string sdk = Path.Combine(root, p, @"Documentation\SDK");
                    Directory.CreateDirectory(sdk);
                    File.WriteAllText(Path.Combine(sdk, "PMDG_NG3_SDK.h"), "");
                }
                Assert.Equal("PMDG 737", Assert.Single(AircraftFinder.FindIn(new[] { root, Path.Combine(root, "missing") })).Name);
                Assert.Equal("PMDG 777", AircraftFinder.NameOf(@"C:\x\PMDG_777X_SDK.h"));
            }
            finally { Directory.Delete(root, true); }
        }
    }
}
