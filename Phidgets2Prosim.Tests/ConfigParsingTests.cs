using System;
using System.IO;
using System.Linq;
using Xunit;
using YamlDotNet.Core;

namespace Phidgets2Prosim.Tests
{
    /// <summary>config.yaml -> Config: how each kind of instance is read from YAML.</summary>
    public class ConfigParsingTests
    {
        [Fact]
        public void General_config_is_read()
        {
            var c = Yaml.Parse(@"
GeneralConfig:
  Schema: 2.0
  ProSimIP: 10.0.0.5
  OutputBlinkFastIntervalMs: 150
  OutputBlinkSlowIntervalMs: 900
  OutputDefaultDimValue: 0.4
");
            Assert.Equal("2.0", c.GeneralConfig.Schema);
            Assert.Equal("10.0.0.5", c.GeneralConfig.ProSimIP);
            Assert.Equal(150, c.GeneralConfig.OutputBlinkFastIntervalMs);
            Assert.Equal(900, c.GeneralConfig.OutputBlinkSlowIntervalMs);
            Assert.Equal(0.4, c.GeneralConfig.OutputDefaultDimValue);
        }

        [Fact]
        public void Hubs_are_read_with_serial_and_enabled_flag()
        {
            var c = Yaml.Parse(@"
PhidgetsHubsInstances:
   - Name: hub-a
     Serial: 618177
     Enabled: true
   - Name: hub-b
     Serial: 668522
     Enabled: false
");
            Assert.Equal(2, c.PhidgetsHubsInstances.Count);
            Assert.Equal("hub-a", c.PhidgetsHubsInstances[0].Name);
            Assert.Equal(618177, c.PhidgetsHubsInstances[0].Serial);
            Assert.True(c.PhidgetsHubsInstances[0].Enabled);
            Assert.False(c.PhidgetsHubsInstances[1].Enabled);
        }

        [Fact]
        public void Output_with_every_option()
        {
            var c = Yaml.Parse(@"
PhidgetsOutputInstances:
  - Serial: 741087
    HubPort: 2
    Channel: 1
    ProsimDataRef: I_OH_FILTER_BYPASS2
    DelayOn: 200
    Inverse: true
    MaxTimeOn: 5000
    ProsimDataRefOff: I_OTHER
    ValueOn: 0.9
    ValueOff: 0.1
    ValueDim: 0.3
    UserVariable: MyVar
");
            var o = Assert.Single(c.PhidgetsOutputInstances);
            Assert.Equal(741087, o.Serial);
            Assert.Equal(2, o.HubPort);
            Assert.Equal(1, o.Channel);
            Assert.Equal("I_OH_FILTER_BYPASS2", o.ProsimDataRef);
            Assert.Equal(200, o.DelayOn);
            Assert.True(o.Inverse);
            Assert.Equal(5000, o.MaxTimeOn);
            Assert.Equal("I_OTHER", o.ProsimDataRefOff);
            Assert.Equal(0.9, o.ValueOn);
            Assert.Equal(0.1, o.ValueOff);
            Assert.Equal(0.3, o.ValueDim);
            Assert.Equal("MyVar", o.UserVariable);
        }

        [Fact]
        public void Output_with_only_required_keys_keeps_the_defaults()
        {
            var o = Assert.Single(Yaml.Parse(@"
PhidgetsOutputInstances:
  - Serial: 1
    HubPort: 0
    Channel: 3
    ProsimDataRef: I_X
").PhidgetsOutputInstances);
            Assert.False(o.Inverse);
            Assert.Null(o.DelayOn);
            Assert.Equal(1.0, o.ValueOn);
            Assert.Equal(0.0, o.ValueOff);
        }

        [Fact]
        public void Gate_with_second_ref_operator_and_off_ref()
        {
            var g = Assert.Single(Yaml.Parse(@"
PhidgetsGateInstances:
  - Serial: 668066
    HubPort: 4
    Channel: -1
    ProsimDataRef: B_A
    ProsimDataRef2: B_B
    Operator: AND
    ProsimDataRefOff: B_OFF
    DelayOn: 100
    MaxTimeOn: 2000
    Inverse: true
").PhidgetsGateInstances);
            Assert.Equal(-1, g.Channel);                 // -1 = the hub port itself used as the device (e.g. a relay)
            Assert.Equal("B_B", g.ProsimDataRef2);
            Assert.Equal("AND", g.Operator);
            Assert.Equal("B_OFF", g.ProsimDataRefOff);
            Assert.Equal(100, g.DelayOn);
            Assert.Equal(2000, g.MaxTimeOn);
            Assert.True(g.Inverse);
        }

        [Fact]
        public void Audio_instance_reads_output_settings()
        {
            var a = Assert.Single(Yaml.Parse(@"
PhidgetsAudioInstances:
  - Serial: 618534
    HubPort: 5
    Channel: 14
    ProsimDataRef: No_Smoking_Audio
    ProsimDataRefOff: Seatbelt_Audio
").PhidgetsAudioInstances);
            Assert.Equal("No_Smoking_Audio", a.ProsimDataRef);
            Assert.Equal("Seatbelt_Audio", a.ProsimDataRefOff);
        }

        [Fact]
        public void Input_with_values_extra_refs_and_variable()
        {
            var i = Assert.Single(Yaml.Parse(@"
PhidgetsInputInstances:
  - Serial: 668659
    HubPort: 0
    Channel: 13
    ProsimDataRef: S_ASP2_SVC_SEND
    InputValue: 0
    OffInputValue: 1
    ProsimDataRef2: S_TWO
    ProsimDataRef3: S_THREE
    UserVariable: ParkingBrakeSwitch
").PhidgetsInputInstances);
            Assert.Equal(0, i.InputValue);
            Assert.Equal(1, i.OffInputValue);
            Assert.Equal("S_TWO", i.ProsimDataRef2);
            Assert.Equal("S_THREE", i.ProsimDataRef3);
            Assert.Equal("ParkingBrakeSwitch", i.UserVariable);
        }

        [Fact]
        public void MultiInput_channels_and_truth_table_keep_leading_zeros()
        {
            var m = Assert.Single(Yaml.Parse(@"
PhidgetsMultiInputInstances:
  - Serial: 668015
    HubPort: 0
    Channels: [14, 15]
    ProsimDataRef: S_OH_APU
    Mappings:
      ""01"": 2
      ""10"": 0
      ""00"": 1
").PhidgetsMultiInputInstances);
            Assert.Equal(new[] { 14, 15 }, m.Channels);
            Assert.Equal(3, m.Mappings.Count);
            Assert.Equal(2, m.Mappings["01"]);
            Assert.Equal(0, m.Mappings["10"]);
            Assert.Equal(1, m.Mappings["00"]);
        }

        [Fact]
        public void MultiInput_unquoted_truth_table_keys_are_still_read_as_strings()
        {
            var m = Assert.Single(Yaml.Parse(@"
PhidgetsMultiInputInstances:
  - Serial: 1
    HubPort: 0
    Channels: [0, 1]
    ProsimDataRef: S_X
    Mappings:
      01: 2
      10: 0
").PhidgetsMultiInputInstances);
            Assert.Equal(2, m.Mappings["01"]);
            Assert.Equal(0, m.Mappings["10"]);
        }

        [Fact]
        public void VoltageInput_points_mode_and_range()
        {
            var v = Assert.Single(Yaml.Parse(@"
PhidgetsVoltageInputInstances:
  - Serial: 745566
    HubPort: 3
    Channel: 0
    ProsimDataRef: A_ASP_VHF_1_VOLUME
    ProsimDataRefOnOff: S_ASP_VHF_1_REC_LATCH
    InputPoints: [0, 0.5, 1]
    OutputPoints: [0, 100, 255]
    InterpolationMode: Spline
    MinChangeTriggerValue: 0.3
    DataInterval: 20
    CurvePower: 3
    UseRange: true
").PhidgetsVoltageInputInstances);
            Assert.Equal("S_ASP_VHF_1_REC_LATCH", v.ProsimDataRefOnOff);
            Assert.Equal(new[] { 0.0, 0.5, 1.0 }, v.InputPoints);
            Assert.Equal(new[] { 0.0, 100.0, 255.0 }, v.OutputPoints);
            Assert.Equal(InterpolationMode.Spline, v.InterpolationMode);
            Assert.Equal(0.3, v.MinChangeTriggerValue);
            Assert.Equal(20, v.DataInterval);
            Assert.Equal(3.0, v.CurvePower);
            Assert.True(v.UseRange);
        }

        [Theory]
        [InlineData("Linear", InterpolationMode.Linear)]
        [InlineData("Curve", InterpolationMode.Curve)]
        [InlineData("Spline", InterpolationMode.Spline)]
        [InlineData("spline", InterpolationMode.Spline)]
        public void VoltageInput_interpolation_mode_names(string text, InterpolationMode expected)
        {
            var v = Assert.Single(Yaml.Parse($@"
PhidgetsVoltageInputInstances:
  - Serial: 1
    Channel: 0
    InterpolationMode: {text}
").PhidgetsVoltageInputInstances);
            Assert.Equal(expected, v.InterpolationMode);
        }

        [Fact]
        public void VoltageOutput_plain_and_sin_cos_settings()
        {
            var c = Yaml.Parse(@"
PhidgetsVoltageOutputInstances:
  - Serial: 668015
    HubPort: 3
    ScaleFactor: 4
    Offset: -10
    ProsimDataRef: G_OH_DUCT_PRESS_L
  - Serial: 1
    HubPort: 0
    ProsimDataRef: G_PITCH
    UseSinCos: true
    CosSerial: 2
    CosHubPort: 1
    SinChannel: 0
    CosChannel: 1
    WrapDegrees360: true
    SwapSinCos: true
    InvertSin: true
    InvertCos: true
    AmplitudeVolts: 5
    SmoothAngleStep: 2
    TargetUpdateIntervalMs: 25
    TargetFilterAlpha: 0.5
    DeadbandDegrees: 0.2
");
            var plain = c.PhidgetsVoltageOutputInstances[0];
            Assert.Equal(4.0, plain.ScaleFactor);
            Assert.Equal(-10.0, plain.Offset);
            Assert.False(plain.UseSinCos);

            var sc = c.PhidgetsVoltageOutputInstances[1];
            Assert.True(sc.UseSinCos);
            Assert.Equal(2, sc.CosSerial);
            Assert.Equal(1, sc.CosHubPort);
            Assert.Equal(1, sc.CosChannel);
            Assert.True(sc.WrapDegrees360 && sc.SwapSinCos && sc.InvertSin && sc.InvertCos);
            Assert.Equal(5.0, sc.AmplitudeVolts);
            Assert.Equal(2.0, sc.SmoothAngleStep);
            Assert.Equal(25, sc.TargetUpdateIntervalMs);
            Assert.Equal(0.5, sc.TargetFilterAlpha);
            Assert.Equal(0.2, sc.DeadbandDegrees);
        }

        [Fact]
        public void BLDC_motor_with_two_enable_refs_and_tuning_options()
        {
            var m = Assert.Single(Yaml.Parse(@"
PhidgetsBLDCMotorInstances:
  - Serial: 668066
    HubPort: 1
    Reversed: true
    Offset: 5
    RefTurnOn: system.gates.B_ON_1
    RefTurnOn2: system.gates.B_ON_2
    RefCurrentPos: system.analog.A_POS
    RefTargetPos: system.gauge.G_POS
    Acceleration: 0.8
    Options:
      MaxVelocity: 0.6
      Kd: 0.02
      IOnBand: 3
").PhidgetsBLDCMotorInstances);
            Assert.True(m.Reversed);
            Assert.Equal(5, m.Offset);
            Assert.Equal("system.gates.B_ON_2", m.RefTurnOn2);
            Assert.Equal(0.8, m.Acceleration);
            Assert.Equal(0.6, m.Options.MaxVelocity);
            Assert.Equal(0.02, m.Options.Kd);
            Assert.Equal(3.0, m.Options.IOnBand);
            Assert.Null(m.Options.Kp);
        }

        [Fact]
        public void DC_motor_with_position_feedback_and_options()
        {
            var m = Assert.Single(Yaml.Parse(@"
PhidgetsDCMotorInstances:
  - Serial: 668066
    HubPort: 2
    RefTargetPos: system.gauge.G_PED_ELEV_TRIM
    Acceleration: 30
    CurrentLimit: 4
    Reversed: true
    VoltageInput:
      Serial: 668066
      HubPort: 3
      Channel: 0
      MinChangeTriggerValue: 0.005
      InputPoints:  [0.164, 0.292, 0.411, 0.55, 0.616]
      OutputPoints: [0, 5, 10, 15, 17]
    Options:
      MaxVelocity: 0.45
      TickMs: 15
      SetpointSlewPerTick: 0.012
").PhidgetsDCMotorInstances);
            Assert.True(m.Reversed);
            Assert.Equal(30.0, m.Acceleration);
            Assert.Equal("system.gauge.G_PED_ELEV_TRIM", m.RefTargetPos);
            Assert.NotNull(m.VoltageInput);
            Assert.Equal(3, m.VoltageInput.HubPort);
            Assert.Equal(5, m.VoltageInput.InputPoints.Count);
            Assert.Equal(17.0, m.VoltageInput.OutputPoints.Last());
            Assert.Equal(0.45, m.Options.MaxVelocity);
            Assert.Equal(15, m.Options.TickMs);
            Assert.Equal(0.012, m.Options.SetpointSlewPerTick);
        }

        [Fact]
        public void Link_ends_are_names_and_their_settings_live_on_the_named_entries()
        {
            var c = Yaml.Parse(@"
PhidgetsInputInstances:
  - Serial: 618534
    HubPort: 1
    Channel: 7
    UserVariable: DoorSwitch
PhidgetsVoltageInputInstances:
  - Serial: 1
    HubPort: 0
    Channel: 0
    UseRange: true
    UserVariable: Dimmer Pot
PhidgetsOutputInstances:
  - Serial: 741087
    HubPort: 0
    Channel: 15
    UserVariable: DoorLock
    Frequency: 1000
PhidgetsVoltageOutputInstances:
  - Serial: 2
    HubPort: 3
    UserVariable: Gauge
PhidgetsLinkInstances:
  - Name: Unlock
    Input: DoorSwitch
    Outputs:
      - DoorLock
  - Input: Dimmer Pot
    Outputs: [Gauge, DoorLock]
");
            var d = c.PhidgetsLinkInstances[0];
            Assert.Equal("Unlock", d.Name);
            Assert.Equal("DoorSwitch", d.Input);
            Assert.Equal(new[] { "DoorLock" }, d.Outputs);
            Assert.Equal(new[] { "Gauge", "DoorLock" }, c.PhidgetsLinkInstances[1].Outputs);
            Assert.Null(c.PhidgetsLinkInstances[1].Name);
            Assert.Equal("Dimmer Pot", c.PhidgetsLinkInstances[1].Input);

            Assert.Equal(1000.0, c.PhidgetsOutputInstances[0].Frequency);
            Assert.Equal("Dimmer Pot", c.PhidgetsVoltageInputInstances[0].UserVariable);
            Assert.Equal("Gauge", c.PhidgetsVoltageOutputInstances[0].UserVariable);
        }

        [Fact]
        public void An_old_style_link_still_parses_but_names_nothing()
        {
            // Links used to carry their own wiring; those fields are ignored now, so the link has no input or output
            var c = Yaml.Parse(@"
PhidgetsLinkInstances:
  - Serial: 618534
    HubPort: 1
    Channel: 7
    Name: Unlock
    SourceType: DigitalInput
    OutSerial: 741087
    OutHubPort: 0
    OutChannel: 15
");
            var l = Assert.Single(c.PhidgetsLinkInstances);
            Assert.Equal("Unlock", l.Name);
            Assert.Null(l.Input);
            Assert.Null(l.Outputs);
        }

        [Fact]
        public void Encoder_button_and_variable_instances()
        {
            var c = Yaml.Parse(@"
PhidgetsEncoderInstances:
  - Serial: 1
    HubPort: 0
    Channel: 0
    ProsimDataRef: E_FOO
    ScaleFactor: 0.15
PhidgetsButtonInstances:
  - Name: Ground Power
    ProsimDataRef: S_OH_GROUND_POWER
    InputValue: 2
    OffInputValue: 1
UserVariableInstances:
  - Name: ParkingBrakeSwitch
");
            Assert.Equal(0.15, c.PhidgetsEncoderInstances.Single().ScaleFactor);
            var b = c.PhidgetsButtonInstances.Single();
            Assert.Equal("Ground Power", b.Name);
            Assert.Equal(2, b.InputValue);
            Assert.Equal(1, b.OffInputValue);
            Assert.Equal("ParkingBrakeSwitch", c.UserVariableInstances.Single().Name);
        }

        [Fact]
        public void TrimWheel_with_encoder()
        {
            var t = Yaml.Parse(@"
CustomTrimWheelInstance:
    Serial: 618534
    HubPort: 0
    Reversed: true
    DirtyUp: 1
    DirtyDown: 0.8
    CleanUp: 0.4
    CleanDown: 0.4
    APOnClean: 0.5
    APOnDirty: 0.3
    Accelerate: false
    Range: [0, 1]
    Encoder:
      Serial: 618534
      Channel: 0
      HubPort: 0
      ScaleFactor: 0.15
").CustomTrimWheelInstance;
            Assert.True(t.Reversed);
            Assert.Equal(1.0, t.DirtyUp);
            Assert.Equal(0.8, t.DirtyDown);
            Assert.Equal(0.5, t.APOnClean);
            Assert.Equal(0.3, t.APOnDirty);
            Assert.False(t.Accelerate);
            Assert.Equal(new[] { 0.0, 1.0 }, t.Range);
            Assert.Equal(0.15, t.Encoder.ScaleFactor);
        }

        [Fact]
        public void ParkingBrake_instance()
        {
            var p = Yaml.Parse(@"
CustomParkingBrakeInstance:
  SwitchVariable: PB_SW
  RelayVariable: PB_RELAY
  ReleaseVariable: PB_REL
  ToeBrakeThreshold: 650
  ReleaseDelayOnMs: 10
  ReleaseMaxTimeOnMs: 300
").CustomParkingBrakeInstance;
            Assert.Equal("PB_SW", p.SwitchVariable);
            Assert.Equal("PB_RELAY", p.RelayVariable);
            Assert.Equal("PB_REL", p.ReleaseVariable);
            Assert.Equal(650, p.ToeBrakeThreshold);
            Assert.Equal(900, p.ReleaseToeBrakeThreshold);   // untouched default
            Assert.Equal(10, p.ReleaseDelayOnMs);
            Assert.Equal(300, p.ReleaseMaxTimeOnMs);
        }

        [Fact]
        public void Unknown_keys_are_ignored()
        {
            var c = Yaml.Parse(@"
SomethingNew: 1
PhidgetsOutputInstances:
  - Serial: 1
    HubPort: 0
    Channel: 0
    ProsimDataRef: I_X
    FutureOption: yes
");
            Assert.Single(c.PhidgetsOutputInstances);
        }

        [Fact]
        public void A_section_missing_from_the_file_stays_null_so_loaders_must_null_check()
        {
            var c = Yaml.Parse("GeneralConfig:\n  Schema: 2.0\n");
            Assert.Null(c.PhidgetsOutputInstances);
            Assert.Null(c.CustomTrimWheelInstance);
        }

        [Fact]
        public void Empty_section_header_reads_as_null_not_empty_list()
        {
            // "PhidgetsVoltageInputInstances:" with nothing under it (as in config_sample.yaml) deserialises to null.
            var c = Yaml.Parse("PhidgetsVoltageInputInstances:\n");
            Assert.Null(c.PhidgetsVoltageInputInstances);
        }

        // ── Shipped sample configs ────────────────────────────────────────────

        [Theory]
        [InlineData("config_sample.yaml")]
        [InlineData("config_sample2.yaml")]
        public void Shipped_sample_configs_can_be_loaded(string file)
        {
            // config_sample.yaml is copied next to the exe as the example users start from.
            // It must parse with the same deserializer the app uses.
            var yaml = File.ReadAllText(Yaml.RepoFile(file));
            var ex = Record.Exception(() => Yaml.Parse(yaml));
            Assert.True(ex == null, $"{file} does not load: {(ex as YamlException)?.Message ?? ex?.Message}");

            // and every link in it names an input and outputs that exist
            var cfg = Yaml.Parse(yaml);
            foreach (var l in cfg.PhidgetsLinkInstances ?? new System.Collections.Generic.List<PhidgetsLinkInst>())
            {
                Assert.True(LinkNames.FindInput(cfg, l.Input) != null, $"{file}: link {l.Name} has no input named '{l.Input}'");
                Assert.NotEmpty(LinkNames.OutputNames(l));
                foreach (var o in LinkNames.OutputNames(l))
                    Assert.True(LinkNames.FindOutput(cfg, o) != null, $"{file}: link {l.Name} has no output named '{o}'");
            }
        }
    }
}
