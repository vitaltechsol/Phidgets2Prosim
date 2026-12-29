using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    public class MsfsServiceTests : IDisposable
    {
        private readonly FakeSimConnect _api = new FakeSimConnect();
        private readonly MsfsService _link;
        private readonly List<string> _values = new List<string>();
        private readonly List<string> _errors = new List<string>();
        private readonly List<string> _infos = new List<string>();
        private int _connected, _disconnected;

        public MsfsServiceTests()
        {
            _link = new MsfsService(_api, ownThread: false);
            _link.ValueChanged += (n, v) => _values.Add(n + "=" + Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture));
            _link.ErrorLog += _errors.Add;
            _link.InfoLog += _infos.Add;
            _link.Connected += () => _connected++;
            _link.Disconnected += () => _disconnected++;
        }

        public void Dispose() => _link.Dispose();

        private static AircraftProfile Profile(params RefMapping[] m) => new AircraftProfile { Name = "Test 737", Mappings = m.ToList() };
        private static RefMapping Read(string name, string r, Action<ReadMap> set = null) { var x = new ReadMap { Ref = r }; set?.Invoke(x); return new RefMapping { ProsimRef = name, Read = x }; }
        private static RefMapping Write(string name, string r, WriteAction a = WriteAction.Position, Action<WriteMap> set = null) { var x = new WriteMap { Ref = r, Action = a }; set?.Invoke(x); return new RefMapping { ProsimRef = name, Write = x }; }

        private void Start(params RefMapping[] m)
        {
            _link.SetAircraft(Profile(m), PmdgSdkHeaderTests.Parsed());
            _link.Connect();
            _link.Step();
            Assert.True(_link.IsConnected);
        }

        private void StepFor(int ms)
        {
            var until = DateTime.UtcNow.AddMilliseconds(ms);
            do { _link.Step(); Thread.Sleep(5); } while (DateTime.UtcNow < until);
        }

        private const string Bat = "system.switches.S_OH_BAT", Lamp = "system.indicators.I_OH_BAT", Volts = "system.gauge.G_OH_VOLTS";

        // ── The address ──────────────────────────────────────────────────────────

        [Fact]
        public void Connects_to_the_address_that_was_set_and_names_it_while_nothing_answers()
        {
            _api.Running = false;
            _link.Address = new SimConnectAddress("192.168.1.20", 500);
            _link.Connect();
            _link.Step();
            Assert.Equal("192.168.1.20:500", _api.Address.ToString());
            Assert.Contains(_infos, i => i.Contains("192.168.1.20:500"));
        }

        [Fact]
        public void A_lost_connection_is_reported_and_tried_again()
        {
            Start();
            _api.Messages.Enqueue(new SimMessage { Kind = SimMessageKind.Lost });
            _link.Step();
            Assert.False(_link.IsConnected);
            Assert.Equal(1, _disconnected);
            Assert.Contains(_infos, i => i.Contains("was lost"));

            StepFor(5300);
            Assert.True(_link.IsConnected);
            Assert.Equal(2, _api.Opens);
        }

        [Theory]
        [InlineData("", "", true, "this PC")]
        [InlineData(" 192.168.1.20 ", "", true, "192.168.1.20:500")]
        [InlineData("SIM-PC", "5001", true, "SIM-PC:5001")]
        [InlineData("192.168.1.20", "0", false, null)]
        [InlineData("192.168.1.20", "70000", false, null)]
        [InlineData("192.168.1.20", "abc", false, null)]
        [InlineData("not an address", "500", false, null)]
        public void Reads_the_address_the_user_typed(string host, string port, bool ok, string expected)
        {
            Assert.Equal(ok, SimConnectAddress.TryParse(host, port, out var a, out string problem));
            Assert.Equal(expected, a?.ToString());
            Assert.Equal(ok, problem == null);
        }

        [Fact]
        public void The_file_for_simconnect_is_there_only_while_an_address_is_set_and_a_file_of_the_user_is_kept()
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "p2p-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                string file = System.IO.Path.Combine(dir, "SimConnect.cfg");
                var local = new SimConnectAddress("", 500);
                new SimConnectAddress("192.168.1.20", 5001).WriteTo(dir);
                var lines = System.IO.File.ReadAllLines(file);
                Assert.Contains("[SimConnect]", lines);
                Assert.Contains("Protocol=IPv4", lines);
                Assert.Contains("Address=192.168.1.20", lines);
                Assert.Contains("Port=5001", lines);
                local.WriteTo(dir);
                Assert.False(System.IO.File.Exists(file));

                System.IO.File.WriteAllText(file, "mine");
                local.WriteTo(dir);
                Assert.Equal("mine", System.IO.File.ReadAllText(file));
                new SimConnectAddress("192.168.1.20", 500).WriteTo(dir);
                Assert.Equal("mine", System.IO.File.ReadAllText(file + ".bak"));
            }
            finally { System.IO.Directory.Delete(dir, true); }
        }

        // ── Connecting ───────────────────────────────────────────────────────────

        [Fact]
        public void Connects_and_asks_for_the_data_of_the_aircraft()
        {
            Start(Read("system.gauge.G_TRIM", "A:ELEVATOR TRIM POSITION, degrees"));
            Assert.Equal(1, _connected);
            Assert.Equal("PMDG_XX_Data", _api.Block);
            Assert.Equal(296, _api.BlockSize);
            Assert.Contains("ELEVATOR TRIM POSITION, degrees", _api.Variables.Values);
            Assert.Equal(_api.Variables.Keys, _api.Requested);
        }

        [Fact]
        public void Waits_without_complaining_while_the_simulator_is_not_running()
        {
            _api.Running = false;
            _link.Connect();
            _link.Step(); _link.Step(); _link.Step();
            Assert.Equal(1, _api.Opens);           // tried again after a while, not in every round
            Assert.False(_link.IsConnected);
            Assert.Empty(_errors);
        }

        [Fact]
        public void Reports_a_missing_simconnect_once()
        {
            _api.OpenError = new InvalidOperationException("SimConnect.dll was not found.");
            _link.Connect(); _link.Step();
            _link.Connect(); _link.Step();         // Connect tries at once
            Assert.Equal(2, _api.Opens);
            Assert.Single(_errors);
        }

        [Fact]
        public void A_closed_simulator_disconnects()
        {
            Start();
            _api.Quit();
            _link.Step();
            Assert.Equal(1, _disconnected);
            Assert.False(_link.IsConnected);
            Assert.Equal(1, _api.Closes);
        }

        [Fact]
        public void Disconnecting_does_not_connect_again()
        {
            Start();
            _link.Disconnect();
            _link.Step(); _link.Step();
            Assert.Equal(1, _api.Opens);
            Assert.False(_link.IsConnected);
        }

        // ── Aircraft -> cockpit ──────────────────────────────────────────────────

        [Fact]
        public void A_lamp_follows_a_pmdg_variable_and_only_reports_changes()
        {
            Start(Read(Lamp, "ELEC_annunBAT_DISCHARGE"));
            _api.Data(PmdgSdkHeaderTests.Block(("ELEC_annunBAT_DISCHARGE", 1)));
            _api.Data(PmdgSdkHeaderTests.Block(("ELEC_annunBAT_DISCHARGE", 1), ("ELEC_BatSelector", 1)));
            _api.Data(PmdgSdkHeaderTests.Block());
            _link.Step();
            Assert.Equal(new[] { Lamp + "=2", Lamp + "=0" }, _values);   // 2 = on for ProSim (1 is dim)
        }

        [Fact]
        public void Values_can_be_scaled_or_listed()
        {
            Start(Read(Volts, "ELEC_Volts[1]", m => { m.Scale = 0.5; m.Offset = 1; }),
                  Read(Lamp, "ELEC_BatSelector", m => m.Values = new Dictionary<int, double> { { 0, 0 }, { 1, 1 }, { 2, 2 } }));
            _api.Data(PmdgSdkHeaderTests.Block(("ELEC_Volts[1]", 27), ("ELEC_BatSelector", 1)));
            _link.Step();
            Assert.Contains(Volts + "=14.5", _values);
            Assert.Contains(Lamp + "=1", _values);
        }

        [Fact]
        public void A_gate_can_be_on_while_a_variable_goes_up()
        {
            const string up = "system.gates.B_TRIM_MOTOR_UP", down = "system.gates.B_TRIM_MOTOR_DOWN", trim = "A:ELEVATOR TRIM POSITION, degrees";
            Start(Read(up, trim, m => m.Mode = ReadMode.Rising), Read(down, trim, m => m.Mode = ReadMode.Falling));
            string key = trim.Substring(2);
            _api.Value(key, 1); _link.Step();
            Assert.Equal(new[] { up + "=0", down + "=0" }, _values);
            _values.Clear();
            _api.Value(key, 1.2); _api.Value(key, 1.4); _link.Step();
            Assert.Equal(new[] { up + "=1" }, _values);
            StepFor(450);
            Assert.Equal(new[] { up + "=1", up + "=0" }, _values);    // it stopped moving
            _values.Clear();
            _api.Value(key, 1.0); _link.Step();
            Assert.Equal(new[] { down + "=1" }, _values);
        }

        [Fact]
        public void A_block_of_another_size_is_reported_and_not_used()
        {
            Start(Read(Lamp, "ELEC_annunBAT_DISCHARGE"));
            _api.Data(new byte[100]);
            _link.Step();
            Assert.Empty(_values);
            Assert.Contains("SDK header", Assert.Single(_errors));
        }

        // ── Cockpit -> aircraft ──────────────────────────────────────────────────

        [Fact]
        public void A_switch_sends_its_position_translated()
        {
            Start(Write(Bat, "EVT_OH_BAT", set: w => w.Values = new Dictionary<int, double> { { 0, 0 }, { 1, 2 } }));
            _link.Write(Bat, 1, false); _link.Step();
            _link.Write(Bat, 0, false); _link.Step();
            Assert.Equal(new[] { "#69633 = 2", "#69633 = 0" }, _api.Sent);
        }

        [Fact]
        public void An_event_can_be_given_by_its_number_or_be_a_flight_simulator_one()
        {
            Start(Write("system.switches.A", "#69700"), Write("system.switches.B", "K:PARKING_BRAKE_SET"),
                  Write("system.analog.C", "K:AXIS_LEFT_BRAKE_SET", set: w => { w.Scale = 32.0; w.Offset = -16383; }));
            _link.Write("system.switches.A", 1, false);
            _link.Write("system.switches.B", 1, false);
            _link.Write("system.analog.C", 0, false);
            _link.Step();
            Assert.Equal(new[] { "#69700 = 1", "PARKING_BRAKE_SET = 1", "AXIS_LEFT_BRAKE_SET = 0x" + unchecked((uint)-16383).ToString("X8") }, _api.Sent);
        }

        [Fact]
        public void A_button_is_held_in_the_aircraft_as_long_as_in_the_cockpit()
        {
            Start(Write(Bat, "EVT_OH_BAT", WriteAction.Hold));
            _link.Write(Bat, 1, false); _link.Step();
            Assert.Equal(new[] { "#69633 = 0x20000000" }, _api.Sent);
            _link.Write(Bat, 0, false); _link.Step();
            Assert.Equal("#69633 = 0x00020000", _api.Sent.Last());
        }

        [Fact]
        public void A_push_clicks_once_and_lets_go()
        {
            Start(Write(Bat, "EVT_OH_BAT", WriteAction.Push));
            _link.Write(Bat, 1, false);
            _link.Write(Bat, 0, false);
            StepFor(200);
            Assert.Equal(new[] { "#69633 = 0x20000000", "#69633 = 0x00020000" }, _api.Sent);
        }

        [Theory]
        [InlineData(WriteAction.Hold)]
        [InlineData(WriteAction.Push)]
        [InlineData(WriteAction.Wheel)]
        public void Connecting_an_input_presses_nothing(WriteAction action)
        {
            Start(Write(Bat, "EVT_OH_BAT", action));
            _link.Write(Bat, 1, sync: true);
            _link.Write(Bat, 0, sync: true);
            StepFor(150);
            Assert.Empty(_api.Sent);
        }

        [Fact]
        public void Connecting_an_input_sends_its_position()
        {
            Start(Write(Bat, "EVT_OH_BAT"));
            _link.Write(Bat, 1, sync: true); _link.Step();
            Assert.Equal(new[] { "#69633 = 1" }, _api.Sent);
        }

        [Fact]
        public void A_toggle_clicks_only_when_the_aircraft_is_in_another_position()
        {
            Start(Write(Bat, "EVT_OH_BAT", WriteAction.Toggle, w => w.State = "ELEC_BatSelector"));
            _link.Write(Bat, 1, true); _link.Step();
            Assert.Empty(_api.Sent);                                   // not known yet where it is
            _api.Data(PmdgSdkHeaderTests.Block(("ELEC_BatSelector", 1)));
            StepFor(20);
            Assert.Empty(_api.Sent);                                   // already there
            _link.Write(Bat, 0, false);
            StepFor(120);
            Assert.Equal(2, _api.Sent.Count);                          // down, up
            _api.Data(PmdgSdkHeaderTests.Block());                     // the aircraft reports it
            StepFor(900);
            Assert.Equal(2, _api.Sent.Count);
        }

        [Fact]
        public void A_toggle_that_does_not_work_gives_up()
        {
            Start(Write(Bat, "EVT_OH_BAT", WriteAction.Toggle, w => w.State = "ELEC_BatSelector"));
            _api.Data(PmdgSdkHeaderTests.Block());
            StepFor(2100);                                             // (a loaded aircraft gets the positions once more)
            _link.Write(Bat, 1, false);
            StepFor(3200);
            Assert.Equal(3, _api.Sent.Count(s => s.EndsWith("0x20000000")));
        }

        [Fact]
        public void An_encoder_turns_the_wheel_one_click_per_step()
        {
            const string enc = "system.encoders.E_HDG";
            Start(Write(enc, "EVT_OH_BAT", WriteAction.Wheel));
            _link.Write(enc, 2, false);
            _link.Write(enc, -1, false);
            _link.Step();
            Assert.Equal(new[] { "#69633 = 16384", "#69633 = 16384", "#69633 = 8192" }, _api.Sent);
            _api.Sent.Clear();
            _link.Write(enc, 500, false); _link.Step();
            Assert.Equal(20, _api.Sent.Count);
        }

        [Fact]
        public void An_encoder_can_use_two_events_or_a_variable()
        {
            Start(Write("system.encoders.A", "K:HEADING_BUG_INC", WriteAction.Wheel, w => w.RefDown = "K:HEADING_BUG_DEC"),
                  Write("system.encoders.B", "L:Knob", WriteAction.Wheel, w => w.Scale = 0.1));
            _link.Write("system.encoders.A", 1, false);
            _link.Write("system.encoders.A", -1, false);
            _link.Step();
            Assert.Equal(new[] { "HEADING_BUG_INC = 0", "HEADING_BUG_DEC = 0" }, _api.Sent);
            _api.Sent.Clear();
            _api.Value("L:Knob, number", 0.5);
            _link.Step();
            _link.Write("system.encoders.B", 1, false);
            _link.Write("system.encoders.B", 1, false);
            _link.Step();
            Assert.Equal(new[] { "L:Knob, number = 0.6", "L:Knob, number = 0.7" }, _api.Sent.Select(s => s.Substring(0, "L:Knob, number = 0.6".Length)));
        }

        [Fact]
        public void The_cockpit_switches_are_sent_again_when_the_aircraft_has_loaded()
        {
            Start(Write(Bat, "EVT_OH_BAT"), Write(Lamp, "EVT_OH_LIGHTS_TAXI", WriteAction.Push));
            _link.Write(Bat, 1, false); _link.Step();
            _api.Sent.Clear();
            _api.Data(PmdgSdkHeaderTests.Block());
            StepFor(2300);
            Assert.Equal(new[] { "#69633 = 1" }, _api.Sent);
        }

        // ── Controls of the PMDG 737 that do not take a position ─────────────────

        private static readonly PmdgSdkHeader Ng3 = PmdgSdkHeader.Parse(@"
#define PMDG_NG3_DATA_NAME ""PMDG_NG3_Data""
#define PMDG_NG3_DATA_ID			0x4E473331
#define PMDG_NG3_DATA_DEFINITION	0x4E473332
struct PMDG_NG3_Data
{
	unsigned char	MAIN_GearLever;						// 0: UP  1: OFF  2: DOWN
	bool			ELEC_GenSw[2];
};
#define THIRD_PARTY_EVENT_ID_MIN        		0x00011000
#define EVT_OH_ELEC_GEN2_SWITCH		(THIRD_PARTY_EVENT_ID_MIN + 30)
#define EVT_GEAR_LEVER				(THIRD_PARTY_EVENT_ID_MIN + 455)
#define EVT_GEAR_LEVER_OFF			(THIRD_PARTY_EVENT_ID_MIN + 4551)
");
        private const string Gear = "system.switches.S_MIP_GEAR", Gen2 = "system.switches.S_OH_SOURCE_GEN2";
        private static readonly Dictionary<int, double> GearValues = new Dictionary<int, double> { { 0, 1 }, { 1, 2 }, { 2, 0 } };

        private void Start737(byte lever, params RefMapping[] m)
        {
            _link.SetAircraft(Profile(m), Ng3);
            _link.Connect();
            _link.Step();
            LeverIs(lever);
        }

        private void LeverIs(byte position)
        {
            _api.Messages.Enqueue(new SimMessage { Kind = SimMessageKind.ClientData, Id = 3, Block = new byte[] { position, 0, 0 } });
            _link.Step();
        }

        [Fact]
        public void The_gear_lever_is_clicked_because_it_ignores_positions()
        {
            Start737(2, Write(Gear, "EVT_GEAR_LEVER", WriteAction.Position, w => w.Values = GearValues));
            _link.Write(Gear, 2, false); StepFor(200);                 // up
            Assert.Equal(new[] { "#70087 = 0x80000000", "#70087 = 0x00080000" }, _api.Sent);
            LeverIs(0); StepFor(900);
            Assert.Equal(2, _api.Sent.Count);                          // it is there: no more clicks
            _api.Sent.Clear();
            _link.Write(Gear, 0, false); StepFor(200);                 // off is an event of its own
            Assert.Equal(new[] { "#74183 = 0x20000000", "#74183 = 0x00020000" }, _api.Sent);
            LeverIs(1); StepFor(900);
            _api.Sent.Clear();
            _link.Write(Gear, 1, false); StepFor(200);                 // down
            Assert.Equal(new[] { "#70087 = 0x20000000", "#70087 = 0x00020000" }, _api.Sent);
        }

        [Fact]
        public void A_gear_lever_that_stays_where_it_is_is_reported()
        {
            Start737(2, Write(Gear, "EVT_GEAR_LEVER", WriteAction.Position, w => w.Values = GearValues));
            _link.Write(Gear, 2, false); StepFor(2600);
            Assert.Contains("GEAR_UP = 0", _api.Sent);                 // the other way was tried too
            Assert.Contains(_infos, i => i.Contains("did not move to UP") && i.Contains("DOWN"));
        }

        [Fact]
        public void A_spring_loaded_switch_is_held_until_it_goes_back_to_its_center()
        {
            Start737(2, Write(Gen2, "EVT_OH_ELEC_GEN2_SWITCH", WriteAction.Position, w => w.Values = new Dictionary<int, double> { { 0, 1 }, { 1, 0 }, { 2, 2 } }));
            _link.Write(Gen2, 2, true); _link.Step();
            Assert.Empty(_api.Sent);                                   // held while the app starts: nobody moved it now
            _link.Write(Gen2, 2, false); _link.Step();
            _link.Write(Gen2, 0, false); _link.Step();
            _link.Write(Gen2, 1, false); _link.Step();
            _link.Write(Gen2, 0, false); _link.Step();
            Assert.Equal(new[] { "#69662 = 0x20000000", "#69662 = 0x00020000", "#69662 = 0x80000000", "#69662 = 0x00080000" }, _api.Sent);
        }

        [Fact]
        public void Moving_a_control_without_a_reference_is_told_each_time_but_not_at_the_start()
        {
            var moved = new List<string>();
            _link.NotMapped += moved.Add;
            Start();
            _link.Write(Bat, 1, true); _link.Step();
            Assert.Empty(moved);
            _link.Write(Bat, 0, false); _link.Write(Bat, 1, false); _link.Step();
            Assert.Equal(new[] { Bat, Bat }, moved);
        }

        [Fact]
        public void Known_737_switches_are_suggested_with_their_positions()
        {
            var c = new AircraftCatalog(Ng3);
            Assert.Equal("EVT_OH_ELEC_GEN2_SWITCH", c.SuggestBest(Gen2, "GEN 2 [0:Center, 1:Off, 2:On]", true).Ref);
            Assert.Equal(GearValues, c.NewWrite(Gear, "", "EVT_GEAR_LEVER").Values);
            Assert.Equal("CENTER", c.LabelsFor("EVT_OH_ELEC_GEN2_SWITCH")[1]);
            Assert.All(Pmdg737Controls.Pairs.Values, p => Assert.StartsWith("EVT_", p.Event));
        }

        // ── Refs ─────────────────────────────────────────────────────────────────

        [Fact]
        public void What_the_cockpit_writes_reaches_the_devices_that_read_it()
        {
            Start();
            _link.Write(Bat, 1, false); _link.Step();
            Assert.Equal(new[] { Bat + "=1" }, _values);
            Assert.Contains(_infos, i => i.Contains(Bat) && i.Contains("no Test 737 reference"));
        }

        [Fact]
        public void A_ref_that_follows_the_aircraft_does_not_echo_what_was_written()
        {
            Start(new RefMapping { ProsimRef = Bat, Write = new WriteMap { Ref = "EVT_OH_BAT" }, Read = new ReadMap { Ref = "ELEC_BatSelector" } });
            _link.Write(Bat, 1, false); _link.Step();
            Assert.Empty(_values);
        }

        [Fact]
        public void Wrong_names_are_reported_once()
        {
            Start(Write(Bat, "EVT_NOPE"), Read(Lamp, "ELEC_Nope"), Write("system.switches.V", "ELEC_BatSelector"));
            _link.Write(Bat, 1, false); _link.Write(Bat, 0, false);
            _link.Write("system.switches.V", 1, false);
            _link.Step();
            Assert.Single(_errors, e => e.Contains("EVT_NOPE"));
            Assert.Single(_errors, e => e.Contains("ELEC_Nope"));
            Assert.Single(_errors, e => e.Contains("ELEC_BatSelector is a variable"));
            Assert.Empty(_api.Sent);
        }

        [Fact]
        public void What_the_simulator_does_not_accept_is_reported_by_name()
        {
            Start(Write(Bat, "K:NO_SUCH_EVENT"));
            _link.Write(Bat, 1, false); _link.Step();
            _api.Messages.Enqueue(new SimMessage { Kind = SimMessageKind.Exception, Id = _api.LastPacket - 1, Data = 7 });
            _link.Step();
            Assert.Contains("K:NO_SUCH_EVENT (name not recognized)", Assert.Single(_errors));
        }

        [Fact]
        public void Edited_mappings_apply_without_connecting_again()
        {
            Start(Read(Lamp, "ELEC_annunBAT_DISCHARGE"));
            _api.Data(PmdgSdkHeaderTests.Block(("ELEC_annunBAT_DISCHARGE", 1), ("ELEC_BatSelector", 1)));
            _link.Step();
            _values.Clear();
            _link.SetAircraft(Profile(Read("system.gates.B_X", "ELEC_BatSelector")), PmdgSdkHeaderTests.Parsed());
            _link.Step();
            Assert.Equal(new[] { Lamp + "=0", "system.gates.B_X=1" }, _values);   // the lamp has no source any more
            Assert.Equal(1, _api.Opens);
        }

        [Fact]
        public void The_pause_button_works_without_a_mapping()
        {
            Start();
            _link.Write("simulator.pause", true, false); _link.Step();
            Assert.Equal(new[] { "PAUSE_SET = 1" }, _api.Sent);
        }

        [Fact]
        public void The_editor_can_look_at_a_variable()
        {
            Start();
            _api.Data(PmdgSdkHeaderTests.Block(("ELEC_BatSelector", 2)));
            _link.Step();
            Assert.Null(_link.Peek("ELEC_BatSelector"));   // asks for it
            Assert.Null(_link.Peek("ELEC_BatSel"));        // half typed
            _link.Step();
            Assert.Equal(2, _link.Peek("ELEC_BatSelector"));
            Assert.Empty(_errors);
        }

        [Fact]
        public void Works_with_its_own_thread()
        {
            var api = new FakeSimConnect();
            var got = new ManualResetEventSlim();
            using (var link = new MsfsService(api))
            {
                link.Connected += got.Set;
                link.SetAircraft(Profile(), null);
                link.Connect();
                Assert.True(got.Wait(5000));
            }
            Assert.Equal(1, api.Closes);
        }
    }

    public class SimConnectMessageTests
    {
        private static byte[] Msg(uint kind, params object[] parts)
        {
            var b = new List<byte>();
            b.AddRange(BitConverter.GetBytes(0u)); b.AddRange(BitConverter.GetBytes(4u)); b.AddRange(BitConverter.GetBytes(kind));
            foreach (var p in parts)
                b.AddRange(p is uint u ? BitConverter.GetBytes(u) : p is double d ? BitConverter.GetBytes(d) : p is byte[] raw ? raw
                    : System.Text.Encoding.ASCII.GetBytes(((string)p).PadRight(260, '\0')));
            return b.ToArray();
        }

        [Fact]
        public void Decodes_the_messages_the_app_uses()
        {
            var v = SimConnectApi.Decode(Msg(8, 101u, 0u, 101u, 0u, 1u, 1u, 1u, 2.5));
            Assert.Equal((SimMessageKind.SimVar, 101u, 2.5), (v.Kind, v.Id, v.Number));
            var c = SimConnectApi.Decode(Msg(16, 3u, 0u, 9u, 0u, 1u, 1u, 1u, new byte[] { 7, 8 }));
            Assert.Equal((SimMessageKind.ClientData, 3u), (c.Kind, c.Id));
            Assert.Equal(new byte[] { 7, 8 }, c.Block);
            var x = SimConnectApi.Decode(Msg(1, 7u, 42u, 1u));
            Assert.Equal((SimMessageKind.Exception, 42u, 7u), (x.Kind, x.Id, x.Data));
            var e = SimConnectApi.Decode(Msg(4, 0u, 2u, 1u));
            Assert.Equal((SimMessageKind.Event, 2u, 1u), (e.Kind, e.Id, e.Data));
            var f = SimConnectApi.Decode(Msg(6, 0u, 1u, 0u, "a\\b.air", 0u));
            Assert.Equal((SimMessageKind.EventFile, 1u, "a\\b.air"), (f.Kind, f.Id, f.Text));
            var s = SimConnectApi.Decode(Msg(15, 1u, 0u, 0u, "x.cfg"));
            Assert.Equal((SimMessageKind.SystemState, 1u, "x.cfg"), (s.Kind, s.Id, s.Text));
        }
    }
}
