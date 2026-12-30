using System.Collections.Generic;
using System.Linq;
using Xunit;
using YamlDotNet.Serialization;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// ConfigYaml: writes instances back to config.yaml compactly (defaults omitted) and edits the file entry by entry
    /// without disturbing comments or untouched entries.
    /// </summary>
    public class ConfigYamlTests
    {
        // A config containing one of every kind of instance, with non-default values everywhere that matters.
        private static Config EveryInstanceType() => Yaml.Parse(@"
GeneralConfig:
  Schema: 2.0
  ProSimIP: 192.168.1.10

PhidgetsHubsInstances:
   - Name: hub-a
     Serial: 100
     Enabled: false

PhidgetsOutputInstances:
  - Serial: 1
    HubPort: 0
    Channel: 3
    ProsimDataRef: I_OUT
    DelayOn: 100
    Inverse: true
    MaxTimeOn: 900
    ProsimDataRefOff: I_OFF
    ValueOn: 0.9
    ValueOff: 0.1
    ValueDim: 0.4
    UserVariable: V_OUT

PhidgetsGateInstances:
  - Serial: 2
    HubPort: 1
    Channel: -1
    ProsimDataRef: B_GATE
    ProsimDataRef2: B_GATE2
    Operator: AND
    ProsimDataRefOff: B_GATE_OFF
    Inverse: true

PhidgetsAudioInstances:
  - Serial: 3
    HubPort: 5
    Channel: 8
    ProsimDataRef: Gear_warning

PhidgetsInputInstances:
  - Serial: 4
    HubPort: 2
    Channel: 0
    ProsimDataRef: S_IN
    InputValue: 2
    OffInputValue: 1
    ProsimDataRef2: S_IN2
    UserVariable: V_IN
    ApiCalls:
      - Value: 2
        Url: http://lights.local/on
      - Value: 1
        Url: http://lights.local/off

PhidgetsMultiInputInstances:
  - Serial: 5
    HubPort: 0
    Channels: [14, 15]
    ProsimDataRef: S_MULTI
    Mappings:
      ""01"": 2
      ""10"": 0
      ""00"": 1
    ApiCalls:
      ""11"": http://lights.local/both

PhidgetsVoltageInputInstances:
  - Serial: 6
    HubPort: 3
    Channel: 1
    ProsimDataRef: A_VOLT
    ProsimDataRefOnOff: S_LATCH
    InputPoints: [0, 0.5, 1]
    OutputPoints: [0, 100, 255]
    InterpolationMode: Spline
    MinChangeTriggerValue: 0.3
    DataInterval: 20
    CurvePower: 3
    UseRange: true

PhidgetsVoltageOutputInstances:
  - Serial: 7
    HubPort: 4
    ProsimDataRef: G_GAUGE
    ScaleFactor: 4
    Offset: -10
    UseSinCos: true
    CosSerial: 8
    CosHubPort: 2
    CosChannel: 1
    WrapDegrees360: true

PhidgetsEncoderInstances:
  - Serial: 9
    HubPort: 0
    Channel: 0
    ProsimDataRef: E_ENC
    ScaleFactor: 0.15

PhidgetsBLDCMotorInstances:
  - Serial: 10
    HubPort: 1
    Reversed: true
    Offset: 5
    RefTurnOn: system.gates.B_ON
    RefTurnOn2: system.gates.B_ON2
    RefCurrentPos: system.analog.A_POS
    RefTargetPos: system.gauge.G_POS
    Acceleration: 0.8
    Options:
      MaxVelocity: 0.6
      Kd: 0.02

PhidgetsDCMotorInstances:
  - Serial: 11
    HubPort: 2
    RefTargetPos: system.gauge.G_TRIM
    Acceleration: 30
    Reversed: true
    VoltageInput:
      Serial: 11
      HubPort: 3
      Channel: 0
      InputPoints: [0.1, 0.6]
      OutputPoints: [0, 17]
    Options:
      Kp: 0.6
      TickMs: 15

PhidgetsServoInstances:
  - Serial: 12
    HubPort: 4
    Channel: 3
    RefTargetPos: system.gauge.G_SERVO
    InputPoints: [0, 10]
    OutputPoints: [160, 20]
    MinPosition: -10
    MaxPosition: 170
    MinPulseWidth: 600
    MaxPulseWidth: 2400
    Reversed: true
    SpeedRamping: false
    VelocityLimit: 90
    Acceleration: 300
    Torque: 0.5
    Voltage: 7.4
    ReleaseAfterMs: 1500

PhidgetsButtonInstances:
  - Name: Ground Power
    ProsimDataRef: S_GP
    InputValue: 2
    OffInputValue: 1

PhidgetsLinkInstances:
  - Name: Unlock
    Input: DoorSwitch
    Outputs:
      - DoorLock
      - Beacon

UserVariableInstances:
  - Name: ParkingBrakeSwitch

CustomTrimWheelInstance:
  Serial: 14
  HubPort: 0
  Reversed: true
  DirtyUp: 1
  DirtyDown: 0.8
  CleanUp: 0.4
  CleanDown: 0.4
  APOnClean: 0.5
  APOnDirty: 0.3
  Accelerate: true
  AccelerateLevel: 72
  ReverseOnStop: false
  ReverseOnStopMs: 130
  Range: [0, 1]
  Encoder:
    Serial: 14
    Channel: 0
    HubPort: 0
    ScaleFactor: 0.15

CustomParkingBrakeInstance:
  SwitchVariable: PB_SW
  RelayVariable: PB_RELAY
  ReleaseVariable: PB_REL
  ToeBrakeThreshold: 650
");

        // ── Whole document ────────────────────────────────────────────────────

        [Fact]
        public void FullDocument_round_trips_every_instance_type()
        {
            var original = EveryInstanceType();

            var text = ConfigYaml.FullDocument(original);

            Assert.True(ConfigYaml.Verify(text, original), "FullDocument output does not parse back to the same config:\n" + text);
        }

        [Fact]
        public void FullDocument_keeps_instance_values_of_every_type()
        {
            var back = Yaml.Parse(ConfigYaml.FullDocument(EveryInstanceType()));

            Assert.Equal("192.168.1.10", back.GeneralConfig.ProSimIP);
            Assert.False(back.PhidgetsHubsInstances.Single().Enabled);
            var o = back.PhidgetsOutputInstances.Single();
            Assert.True(o.Inverse);
            Assert.Equal(0.4, o.ValueDim);
            Assert.Equal("V_OUT", o.UserVariable);
            var g = back.PhidgetsGateInstances.Single();
            Assert.Equal("AND", g.Operator);
            Assert.Equal(-1, g.Channel);
            Assert.Equal("Gear_warning", back.PhidgetsAudioInstances.Single().ProsimDataRef);
            var inp = back.PhidgetsInputInstances.Single();
            Assert.Equal("S_IN2", inp.ProsimDataRef2);
            Assert.Equal(new[] { (2, "http://lights.local/on"), (1, "http://lights.local/off") }, inp.ApiCalls.Select(c => (c.Value, c.Url)));
            var mi = back.PhidgetsMultiInputInstances.Single();
            Assert.Equal(new[] { 14, 15 }, mi.Channels);
            Assert.Equal(2, mi.Mappings["01"]);
            Assert.Equal(1, mi.Mappings["00"]);
            Assert.Equal("http://lights.local/both", mi.ApiCalls["11"]);
            var vi = back.PhidgetsVoltageInputInstances.Single();
            Assert.Equal(InterpolationMode.Spline, vi.InterpolationMode);
            Assert.True(vi.UseRange);
            Assert.Equal(new[] { 0.0, 100.0, 255.0 }, vi.OutputPoints);
            var vo = back.PhidgetsVoltageOutputInstances.Single();
            Assert.True(vo.UseSinCos);
            Assert.Equal(8, vo.CosSerial);
            Assert.Equal(0.15, back.PhidgetsEncoderInstances.Single().ScaleFactor);
            var bldc = back.PhidgetsBLDCMotorInstances.Single();
            Assert.Equal("system.gates.B_ON2", bldc.RefTurnOn2);
            Assert.Equal(0.02, bldc.Options.Kd);
            var dc = back.PhidgetsDCMotorInstances.Single();
            Assert.Equal(17.0, dc.VoltageInput.OutputPoints.Last());
            Assert.Equal(0.6, dc.Options.Kp);
            var servo = back.PhidgetsServoInstances.Single();
            Assert.Equal((12, 4, 3, "system.gauge.G_SERVO"), (servo.Serial, servo.HubPort, servo.Channel, servo.RefTargetPos));
            Assert.Equal(new[] { 0.0, 10.0 }, servo.InputPoints);
            Assert.Equal(new[] { 160.0, 20.0 }, servo.OutputPoints);
            Assert.Equal((-10.0, 170.0, 600.0, 2400.0), (servo.MinPosition, servo.MaxPosition, servo.MinPulseWidth, servo.MaxPulseWidth));
            Assert.True(servo.Reversed);
            Assert.False(servo.SpeedRamping);
            Assert.Equal((90.0, 300.0, 0.5, 7.4, 1500), (servo.VelocityLimit, servo.Acceleration, servo.Torque, servo.Voltage, servo.ReleaseAfterMs));
            Assert.Equal(2, back.PhidgetsButtonInstances.Single().InputValue);
            var link = back.PhidgetsLinkInstances.Single();
            Assert.Equal("DoorSwitch", link.Input);
            Assert.Equal(new[] { "DoorLock", "Beacon" }, link.Outputs);
            Assert.Equal("ParkingBrakeSwitch", back.UserVariableInstances.Single().Name);
            var tw = back.CustomTrimWheelInstance;
            Assert.Equal(new[] { 0.0, 1.0 }, tw.Range);
            Assert.Equal(0.15, tw.Encoder.ScaleFactor);
            Assert.Equal((72.0, false, 130), (tw.AccelerateLevel, tw.ReverseOnStop, tw.ReverseOnStopMs));
            Assert.Equal(650, back.CustomParkingBrakeInstance.ToeBrakeThreshold);
        }

        [Fact]
        public void An_input_API_call_for_value_0_still_writes_its_value()
        {
            var cfg = new Config
            {
                PhidgetsInputInstances = new List<PhidgetsInputInst>
                {
                    new PhidgetsInputInst { Serial = 1, ProsimDataRef = "S_X", ApiCalls = new List<ApiCallInst> { new ApiCallInst { Value = 0, Url = "http://h/off" } } },
                },
            };

            var text = ConfigYaml.FullDocument(cfg);

            Assert.Contains("Value: 0", text);
            Assert.Equal(0, Yaml.Parse(text).PhidgetsInputInstances.Single().ApiCalls.Single().Value);
        }

        [Fact]
        public void FullDocument_of_an_empty_config_is_still_valid_yaml()
        {
            var text = ConfigYaml.FullDocument(new Config());
            Assert.NotNull(Yaml.Parse(text));
        }

        // ── Compact entries ───────────────────────────────────────────────────

        [Fact]
        public void Entries_omit_values_equal_to_the_class_default_but_always_keep_identity_fields()
        {
            var tree = (Dictionary<string, object>)ConfigYaml.ToTree(
                new PhidgetsOutputInst { Serial = 0, HubPort = 0, Channel = 0, ProsimDataRef = "I_X" }, omitDefaults: true);

            // Identity fields stay even at 0; everything left at its default is dropped.
            Assert.Equal(new[] { "Serial", "HubPort", "Channel", "ProsimDataRef" }.OrderBy(x => x), tree.Keys.OrderBy(x => x));
        }

        [Fact]
        public void Entries_write_non_default_values_and_skip_null_ones()
        {
            var tree = (Dictionary<string, object>)ConfigYaml.ToTree(
                new PhidgetsOutputInst { Serial = 1, Channel = 2, ProsimDataRef = "I_X", Inverse = true, ValueDim = 0.2, DelayOn = 50 }, true);

            Assert.Equal(true, tree["Inverse"]);
            Assert.Equal(0.2, tree["ValueDim"]);
            Assert.Equal(50, tree["DelayOn"]);
            Assert.False(tree.ContainsKey("MaxTimeOn"));
            Assert.False(tree.ContainsKey("UserVariable"));
            Assert.False(tree.ContainsKey("ValueOn"));
        }

        [Fact]
        public void Identity_fields_come_first_in_an_entry()
        {
            var tree = (Dictionary<string, object>)ConfigYaml.ToTree(
                new PhidgetsOutputInst { Serial = 1, HubPort = 2, Channel = 3, ProsimDataRef = "I_X", Inverse = true }, true);
            var keys = tree.Keys.ToList();
            Assert.True(keys.IndexOf("Serial") < keys.IndexOf("Inverse"));
            Assert.True(keys.IndexOf("ProsimDataRef") < keys.IndexOf("Inverse"));
        }

        [Fact]
        public void Enums_are_written_by_name()
        {
            var tree = (Dictionary<string, object>)ConfigYaml.ToTree(
                new PhidgetsVoltageInputInst { InterpolationMode = InterpolationMode.Spline }, true);
            Assert.Equal("Spline", tree["InterpolationMode"]);
        }

        [Fact]
        public void An_empty_list_that_is_the_default_is_omitted_but_an_emptied_non_empty_default_is_kept()
        {
            // OutputPoints defaults to [0,255]; a user who clears it must not silently get the default back.
            var tree = (Dictionary<string, object>)ConfigYaml.ToTree(new PhidgetsVoltageInputInst { Serial = 1, OutputPoints = new List<double>() }, true);
            Assert.True(tree.ContainsKey("OutputPoints"));
            Assert.False(tree.ContainsKey("InputPoints"));
        }

        // ── In-place splice: keeps comments and untouched entries ─────────────

        private const string Original = @"# my rig
GeneralConfig:
  Schema: 2.0
  ProSimIP: 127.0.0.1

PhidgetsOutputInstances:
  # nose gear
  - Serial: 1
    HubPort: 0
    Channel: 1
    ProsimDataRef: I_NOSE

  # left gear
  - Serial: 1
    HubPort: 0
    Channel: 2
    ProsimDataRef: I_LEFT   # wired to J4
  - Serial: 1
    HubPort: 0
    Channel: 3
    ProsimDataRef: I_RIGHT

# --- inputs ---
PhidgetsInputInstances:
  - Serial: 2
    HubPort: 1
    Channel: 0
    ProsimDataRef: S_ONE
";

        private static (Config orig, Config edited) Pair(System.Action<Config> edit)
        {
            var orig = Yaml.Parse(Original);
            var edited = Yaml.Parse(Original);
            edit(edited);
            return (orig, edited);
        }

        [Fact]
        public void Splice_with_no_change_returns_the_text_untouched()
        {
            var (orig, edited) = Pair(c => { });
            Assert.True(ConfigYaml.TrySplice(Original, orig, edited, out var text));
            Assert.Equal(Original, text);
        }

        [Fact]
        public void Splice_modifying_one_entry_leaves_every_comment_and_other_entry_alone()
        {
            var (orig, edited) = Pair(c => c.PhidgetsOutputInstances[1].ProsimDataRef = "I_LEFT_NEW");

            Assert.True(ConfigYaml.TrySplice(Original, orig, edited, out var text));

            Assert.Contains("# my rig", text);
            Assert.Contains("# nose gear", text);
            Assert.Contains("# left gear", text);
            Assert.Contains("# --- inputs ---", text);
            Assert.Contains("I_NOSE", text);
            Assert.Contains("I_RIGHT", text);
            Assert.Contains("I_LEFT_NEW", text);
            Assert.DoesNotContain("I_LEFT\r", text.Replace("\n", "\r\n"));
            Assert.True(ConfigYaml.Verify(text, edited), text);
        }

        [Fact]
        public void Splice_adding_an_entry_appends_it_to_the_right_section()
        {
            var (orig, edited) = Pair(c => c.PhidgetsInputInstances.Add(
                new PhidgetsInputInst { Serial = 2, HubPort = 1, Channel = 5, ProsimDataRef = "S_TWO", InputValue = 2 }));

            Assert.True(ConfigYaml.TrySplice(Original, orig, edited, out var text));

            var back = Yaml.Parse(text);
            Assert.Equal(3, back.PhidgetsOutputInstances.Count);
            Assert.Equal(new[] { "S_ONE", "S_TWO" }, back.PhidgetsInputInstances.Select(i => i.ProsimDataRef));
            Assert.Contains("# --- inputs ---", text);
        }

        [Fact]
        public void Splice_deleting_the_middle_entry_keeps_its_neighbours()
        {
            var (orig, edited) = Pair(c => c.PhidgetsOutputInstances.RemoveAt(1));

            Assert.True(ConfigYaml.TrySplice(Original, orig, edited, out var text));

            Assert.Equal(new[] { "I_NOSE", "I_RIGHT" }, Yaml.Parse(text).PhidgetsOutputInstances.Select(o => o.ProsimDataRef));
            Assert.Contains("# --- inputs ---", text);
        }

        [Fact]
        public void Splice_deleting_the_last_entry_of_a_section_keeps_the_next_sections_comment()
        {
            var (orig, edited) = Pair(c => c.PhidgetsOutputInstances.RemoveAt(2));

            Assert.True(ConfigYaml.TrySplice(Original, orig, edited, out var text));

            Assert.Equal(new[] { "I_NOSE", "I_LEFT" }, Yaml.Parse(text).PhidgetsOutputInstances.Select(o => o.ProsimDataRef));
            Assert.Contains("# --- inputs ---", text);
            Assert.Single(Yaml.Parse(text).PhidgetsInputInstances);
        }

        [Fact]
        public void Splice_deleting_every_entry_of_a_section_leaves_valid_yaml()
        {
            var (orig, edited) = Pair(c => c.PhidgetsInputInstances.Clear());

            Assert.True(ConfigYaml.TrySplice(Original, orig, edited, out var text));

            var back = Yaml.Parse(text);
            Assert.True(back.PhidgetsInputInstances == null || back.PhidgetsInputInstances.Count == 0);
            Assert.Equal(3, back.PhidgetsOutputInstances.Count);
        }

        [Fact]
        public void Splice_into_a_section_that_does_not_exist_yet_creates_it()
        {
            var (orig, edited) = Pair(c => c.PhidgetsGateInstances = new List<PhidgetsGateInst>
            {
                new PhidgetsGateInst { Serial = 9, HubPort = 4, Channel = -1, ProsimDataRef = "B_NEW" },
            });

            Assert.True(ConfigYaml.TrySplice(Original, orig, edited, out var text));

            var gate = Assert.Single(Yaml.Parse(text).PhidgetsGateInstances);
            Assert.Equal("B_NEW", gate.ProsimDataRef);
            Assert.Equal(-1, gate.Channel);
        }

        [Fact]
        public void Splice_preserves_windows_line_endings()
        {
            var crlf = Original.Replace("\n", "\r\n");
            var (orig, edited) = Pair(c => c.PhidgetsOutputInstances[0].ProsimDataRef = "I_NOSE2");

            Assert.True(ConfigYaml.TrySplice(crlf, orig, edited, out var text));

            Assert.DoesNotContain("\n", text.Replace("\r\n", ""));   // no bare LF anywhere
            Assert.Contains("I_NOSE2", text);
        }

        [Fact]
        public void Splice_replaces_the_trim_wheel_and_parking_brake_blocks_in_place()
        {
            var text0 = Original + @"
CustomTrimWheelInstance:
  Serial: 5
  HubPort: 0
  DirtyUp: 1

CustomParkingBrakeInstance:
  SwitchVariable: A
  RelayVariable: B
";
            var orig = Yaml.Parse(text0);
            var edited = Yaml.Parse(text0);
            edited.CustomTrimWheelInstance.DirtyUp = 0.5;
            edited.CustomParkingBrakeInstance.RelayVariable = "B2";

            Assert.True(ConfigYaml.TrySplice(text0, orig, edited, out var text));

            var back = Yaml.Parse(text);
            Assert.Equal(0.5, back.CustomTrimWheelInstance.DirtyUp);
            Assert.Equal("B2", back.CustomParkingBrakeInstance.RelayVariable);
            Assert.Contains("# --- inputs ---", text);
        }

        [Fact]
        public void Splice_refuses_general_settings_changes_so_the_caller_falls_back_to_a_full_rewrite()
        {
            var (orig, edited) = Pair(c => c.GeneralConfig.ProSimIP = "10.0.0.9");
            Assert.False(ConfigYaml.TrySplice(Original, orig, edited, out _));
        }

        [Fact]
        public void Splice_handles_every_instance_type_in_one_pass()
        {
            var text0 = ConfigYaml.FullDocument(EveryInstanceType());
            var orig = Yaml.Parse(text0);
            var edited = Yaml.Parse(text0);
            edited.PhidgetsOutputInstances[0].ValueOn = 0.5;
            edited.PhidgetsGateInstances[0].Operator = "OR";
            edited.PhidgetsAudioInstances.Add(new PhidgetsAudioInst { Serial = 3, HubPort = 5, Channel = 9, ProsimDataRef = "Overspeed" });
            edited.PhidgetsInputInstances[0].InputValue = 7;
            edited.PhidgetsMultiInputInstances[0].Mappings["11"] = 3;
            edited.PhidgetsVoltageInputInstances[0].UseRange = false;
            edited.PhidgetsVoltageOutputInstances[0].ScaleFactor = 5;
            edited.PhidgetsEncoderInstances[0].ScaleFactor = 0.3;
            edited.PhidgetsBLDCMotorInstances[0].Offset = 9;
            edited.PhidgetsDCMotorInstances[0].Acceleration = 60;
            edited.PhidgetsServoInstances[0].MaxPosition = 200;
            edited.PhidgetsButtonInstances[0].OffInputValue = 0;
            edited.PhidgetsLinkInstances[0].Outputs.Add("OtherLock");
            edited.PhidgetsHubsInstances.Add(new PhidgetsHubInst { Name = "hub-b", Serial = 200 });

            Assert.True(ConfigYaml.TrySplice(text0, orig, edited, out var text));
            Assert.True(ConfigYaml.Verify(text, edited), text);
        }

        // ── Verify ────────────────────────────────────────────────────────────

        [Fact]
        public void Verify_detects_text_that_does_not_match_the_expected_config()
        {
            var cfg = Yaml.Parse(Original);
            var other = Yaml.Parse(Original);
            other.PhidgetsOutputInstances[0].Channel = 99;
            Assert.True(ConfigYaml.Verify(Original, cfg));
            Assert.False(ConfigYaml.Verify(Original, other));
        }

        [Fact]
        public void Verify_is_false_for_unparseable_text()
            => Assert.False(ConfigYaml.Verify("PhidgetsOutputInstances: [", new Config()));
    }
}
