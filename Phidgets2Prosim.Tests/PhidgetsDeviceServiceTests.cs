using System;
using System.Linq;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// Loads one config containing every kind of instance through PhidgetsDeviceService once. The BLDC, DC-motor and trim-wheel
    /// loaders each wait out a 5 s Phidget open timeout because there is no hardware, so this is done once per class.
    /// </summary>
    public class ServiceFixture
    {
        public const string Yaml = @"
GeneralConfig:
  Schema: 2.0
  ProSimIP: 127.0.0.1
  OutputBlinkFastIntervalMs: 250
  OutputBlinkSlowIntervalMs: 750
  OutputDefaultDimValue: 0.4

PhidgetsGateInstances:
  - Serial: 1001
    HubPort: 4
    Channel: -1
    ProsimDataRef: B_A
    ProsimDataRef2: B_B
    ProsimDataRefOff: B_OFF
    Operator: AND
    Inverse: true
    DelayOn: 100
    MaxTimeOn: 2000
  - Serial: 1001
    HubPort: 5
    Channel: 1
    ProsimDataRef: B_PLAIN
  - Serial: 1001
    HubPort: 5
    Channel: 2

PhidgetsOutputInstances:
  - Serial: 1002
    HubPort: 1
    Channel: 3
    ProsimDataRef: I_FULL
    ProsimDataRefOff: I_FULL_OFF
    Inverse: true
    DelayOn: 120
    MaxTimeOn: 3000
    ValueOn: 0.9
    ValueOff: 0.1
    ValueDim: 0.3
    UserVariable: SVC_OUT_VAR
  - Serial: 1002
    HubPort: 1
    Channel: 4
    ProsimDataRef: I_PLAIN
  - Serial: 1002
    HubPort: 1
    Channel: 5
  - Serial: 1008
    HubPort: 0
    Channel: 15
    UserVariable: SVC_LINK_OUT
    Frequency: 500

PhidgetsAudioInstances:
  - Serial: 1003
    HubPort: 5
    Channel: 8
    ProsimDataRef: Gear_warning
    ProsimDataRefOff: Seatbelt_Audio
    Inverse: true
    DelayOn: 50
    MaxTimeOn: 900
    ValueOn: 0.5
    ValueOff: 0.2
    UserVariable: SVC_AUDIO_VAR
  - Serial: 1003
    HubPort: 5
    Channel: 9

PhidgetsVoltageOutputInstances:
  - Serial: 1004
    HubPort: 2
    ProsimDataRef: G_PLAIN
    ScaleFactor: 4
    Offset: -10
    Interval: 20
    SmoothFactor: 0.5
  - Serial: 1004
    HubPort: 3
    ProsimDataRef: G_SINCOS
    UseSinCos: true
    CosSerial: 1005
    CosHubPort: 1
    SinChannel: 0
    CosChannel: 1
    AmplitudeVolts: 5
    WrapDegrees360: true
    SwapSinCos: true
    InvertSin: true
    InvertCos: true
    SmoothAngleStep: 2
    TargetUpdateIntervalMs: 25
    TargetFilterAlpha: 0.5
    DeadbandDegrees: 0.2

PhidgetsEncoderInstances:
  - Serial: 1006
    HubPort: 0
    Channel: 0
    ProsimDataRef: E_ENC
    ScaleFactor: 0.15

PhidgetsButtonInstances:
  - Name: Ground Power
    ProsimDataRef: S_GP
    InputValue: 2
    OffInputValue: 1
  - Name: No Ref

PhidgetsLinkInstances:
  - Name: Unlock
    Input: SVC_LINK_IN
    Outputs: [SVC_LINK_OUT]

PhidgetsBLDCMotorInstances:
  - Serial: 1009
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
      IOnBand: 3

PhidgetsDCMotorInstances:
  - Serial: 1010
    HubPort: 2
    RefTargetPos: system.gauge.G_TRIM
    Reversed: true
    CurrentLimit: 3
    Acceleration: 30
    VoltageInput:
      Serial: 1010
      HubPort: 3
      Channel: 0
      MinChangeTriggerValue: 0.005
      InputPoints: [0.1, 0.5, 0.9]
      OutputPoints: [0, 8, 17]
      InterpolationMode: Linear
      UseRange: true
      DataInterval: 30
      CurvePower: 3
    Options:
      MaxVelocity: 0.45
      Kp: 0.6
      TickMs: 15

CustomTrimWheelInstance:
  Serial: 1011
  HubPort: 0
  Reversed: true
  DirtyUp: 1
  DirtyDown: 0.8
  CleanUp: 0.4
  CleanDown: 0.3
  APOnClean: 0.5
  APOnDirty: 0.2
  Range: [0, 1]
  Encoder:
    Serial: 1011
    HubPort: 0
    Channel: 0
    ScaleFactor: 0.15

CustomParkingBrakeInstance:
  SwitchVariable: SVC_PB_SW
  RelayVariable: SVC_PB_RELAY
  ReleaseVariable: SVC_PB_REL
  ToeBrakeThreshold: 650

PhidgetsInputInstances:
  - Serial: 1012
    HubPort: 0
    Channel: 13
    ProsimDataRef: S_IN
    InputValue: 2
    OffInputValue: 1
    ProsimDataRef2: S_IN2
    ProsimDataRef3: S_IN3
    UserVariable: SVC_IN_VAR
  - Serial: 1012
    HubPort: 0
    Channel: 14
  - Serial: 1007
    HubPort: 1
    Channel: 7
    UserVariable: SVC_LINK_IN

PhidgetsMultiInputInstances:
  - Serial: 1013
    HubPort: 0
    Channels: [0, 1]
    ProsimDataRef: S_MULTI
    Mappings:
      ""01"": 2
      ""10"": 0
      ""00"": 1
  - Serial: 1013
    HubPort: 0
    ProsimDataRef: S_BROKEN_NO_CHANNELS
  - Serial: 1013
    HubPort: 1
    Channels: [4, 5]
    ProsimDataRef: S_MULTI_AFTER_BROKEN
    Mappings:
      ""11"": 1

PhidgetsVoltageInputInstances:
  - Serial: 1014
    HubPort: 3
    Channel: 1
    ProsimDataRef: A_VOLT
    ProsimDataRefOnOff: S_LATCH
    InputPoints: [0, 0.5, 1]
    OutputPoints: [0, 100, 255]
    InterpolationMode: Spline
    CurvePower: 3
    DataInterval: 20
    MinChangeTriggerValue: 0.3
    UseRange: true
  - Serial: 1014
    HubPort: 3
    Channel: 2
";

        internal PhidgetsDeviceService Service { get; }
        internal LogCapture Log { get; }
        public Config Config { get; }

        public ServiceFixture()
        {
            Config = Phidgets2Prosim.Tests.Yaml_.Parse(Yaml);
            Service = new PhidgetsDeviceService(Sim.Connection);
            Log = new LogCapture(Service);
            Sim.Detached(() => Service.LoadOutputDevices(Config));   // see Sim.Detached: async void Open() retry loops
            Sim.Detached(() =>
            {
                Service.StartMotors();                                // motors open last, in the background; their failures are asserted
                Service.WhenMotorsOpened().Wait();
            });
            Sim.Detached(() => Service.LoadInputDevices(Config));
        }
    }

    // Local alias so the fixture's Yaml string constant does not hide the Yaml helper class.
    internal static class Yaml_
    {
        public static Config Parse(string yaml) => Phidgets2Prosim.Tests.Yaml.Parse(yaml);
    }

    [Trait("Category", "Slow")]
    public class PhidgetsDeviceServiceTests : IClassFixture<ServiceFixture>
    {
        private readonly ServiceFixture _f;
        private PhidgetsDeviceService S => _f.Service;
        private LogCapture Log => _f.Log;

        public PhidgetsDeviceServiceTests(ServiceFixture f) { _f = f; }

        // â”€â”€ General settings â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        [Fact]
        public void General_config_sets_the_runtime_blink_and_dim_defaults()
        {
            Assert.Equal(250, S.BlinkFastIntervalMs);
            Assert.Equal(750, S.BlinkSlowIntervalMs);
            Assert.Equal(0.4, S.DefaultDimValue);
        }

        // â”€â”€ Gates â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        [Fact]
        public void Gate_with_every_option_is_wired_with_system_gates_prefixes()
        {
            var g = S.Gates[0];
            Assert.True(g.IsGate);
            Assert.Equal(1001, g.Serial);
            Assert.Equal(4, g.HubPort);
            Assert.Equal(-1, g.Channel);
            Assert.Equal("system.gates.B_A", g.ProsimDataRef);
            Assert.Equal("system.gates.B_B", g.ProsimDataRef2);
            Assert.Equal("system.gates.B_OFF", g.ProsimDataRefOff);
            Assert.Equal("AND", g.Operator);
            Assert.True(g.Inverse);
            Assert.Equal(100, g.Delay);
            Assert.Equal(2000, g.MaxTimeOn);
        }

        [Fact]
        public void Gate_with_only_a_ref_uses_the_defaults()
        {
            var g = S.Gates[1];
            Assert.Equal("system.gates.B_PLAIN", g.ProsimDataRef);
            Assert.Null(g.ProsimDataRef2);
            Assert.Null(g.ProsimDataRefOff);
            Assert.Equal("OR", g.Operator);
            Assert.False(g.Inverse);
            Assert.Equal(0, g.Delay);
            Assert.Equal(0, g.MaxTimeOn);
        }

        [Fact]
        public void Gate_without_a_ref_is_wired_to_the_test_ref()
            => Assert.Equal("test", S.Gates[2].ProsimDataRef);

        [Fact]
        public void Gates_are_kept_apart_from_outputs_and_audio()
        {
            Assert.All(S.Gates.Take(3), g => Assert.True(g.IsGate));
            Assert.All(S.Outputs.Take(3), o => Assert.False(o.IsGate));
            Assert.Null(S.Gates[3]);
        }

        // â”€â”€ Indicator outputs â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        [Fact]
        public void Output_with_every_option_is_wired_with_system_indicators_prefixes()
        {
            var o = S.Outputs[0];
            Assert.False(o.IsGate);
            Assert.Equal("system.indicators.I_FULL", o.ProsimDataRef);
            Assert.Equal("system.indicators.I_FULL_OFF", o.ProsimDataRefOff);
            Assert.True(o.Inverse);
            Assert.Equal(120, o.Delay);
            Assert.Equal(3000, o.MaxTimeOn);
            Assert.Equal(0.9, o.ValueOn);
            Assert.Equal(0.1, o.ValueOff);
            Assert.Equal(0.3, o.ValueDim);
        }

        [Fact]
        public void Outputs_get_the_general_blink_intervals()
        {
            Assert.All(S.Outputs.Take(3), o =>
            {
                Assert.Equal(250, o.BlinkFastIntervalMs);
                Assert.Equal(750, o.BlinkSlowIntervalMs);
            });
        }

        [Fact]
        public void Output_UserVariable_is_wired_and_drives_the_output()
        {
            Assert.True(Log.Any("[WIRING] Output Hub:1 Ch:3 UserVariable='SVC_OUT_VAR'"), Log.ToString());
            Assert.Equal("SVC_OUT_VAR", S.Outputs[0].UserVariable);
        }

        [Fact]
        public void Output_with_only_a_ref_keeps_the_class_defaults()
        {
            var o = S.Outputs[1];
            Assert.Equal("system.indicators.I_PLAIN", o.ProsimDataRef);
            Assert.False(o.Inverse);
            Assert.Equal(0, o.Delay);
            Assert.Equal(1.0, o.ValueOn);
            Assert.Equal(0.0, o.ValueOff);
            Assert.Null(o.UserVariable);
        }

        [Fact]
        public void Output_without_a_ref_is_wired_to_the_test_ref()
            => Assert.Equal("test", S.Outputs[2].ProsimDataRef);

        [Fact]
        [Trait("Category", "Regression")]
        public void General_OutputDefaultDimValue_is_the_dim_level_of_outputs_that_do_not_set_their_own()
        {
            // GeneralConfig.OutputDefaultDimValue is documented as "default value used for dim output state when not specified".
            // The loader compares inst.ValueDim (class default 0.7) with it, and the runtime object itself also defaults to 0.7,
            // so the configured default never takes effect.
            Assert.Equal(0.4, S.Outputs[1].ValueDim);
        }

        // â”€â”€ Audio â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        [Fact]
        public void Audio_is_wired_with_system_audio_prefixes_in_its_own_array()
        {
            var a = S.AudioOutputs[0];
            Assert.Equal("system.audio.Gear_warning", a.ProsimDataRef);
            Assert.Equal("system.audio.Seatbelt_Audio", a.ProsimDataRefOff);
            Assert.True(a.Inverse);
            Assert.Equal(50, a.Delay);
            Assert.Equal(900, a.MaxTimeOn);
            Assert.False(a.IsGate);
            Assert.NotSame(S.Outputs[0], a);
        }

        [Fact]
        [Trait("Category", "Regression")]
        public void Audio_honours_the_output_settings_its_config_type_accepts()
        {
            // PhidgetsAudioInst derives from PhidgetsOutputInst, so ValueOn / ValueOff / UserVariable parse fine, but
            // LoadAudioOutputs only copies Inverse, DelayOn and MaxTimeOn.
            var a = S.AudioOutputs[0];
            Assert.True(a.ValueOn == 0.5 && a.ValueOff == 0.2 && a.UserVariable == "SVC_AUDIO_VAR",
                $"audio ValueOn={a.ValueOn} ValueOff={a.ValueOff} UserVariable={a.UserVariable ?? "<null>"} (config: 0.5 / 0.2 / SVC_AUDIO_VAR)");
        }

        [Fact]
        [Trait("Category", "Regression")]
        public void Audio_without_a_ref_is_wired_to_the_test_ref_like_every_other_output_type()
            => Assert.Equal("test", S.AudioOutputs[1].ProsimDataRef);   // actually becomes "system.audio." (a ref with an empty name)

        // â”€â”€ Voltage outputs â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        [Fact]
        public void Voltage_output_copies_the_scaling_settings()
        {
            var v = S.VoltageOutputs[0];
            Assert.Equal("system.gauge.G_PLAIN", v.ProsimDataRef);
            Assert.Equal(1004, v.Serial);
            Assert.Equal(2, v.HubPort);
            Assert.Equal(4.0, v.ScaleFactor);
            Assert.Equal(-10.0, v.Offset);
            Assert.Equal(20, v.Interval);
            Assert.Equal(0.5, v.SmoothFactor);
            Assert.False(v.UseSinCos);
        }

        [Fact]
        public void Voltage_output_copies_every_sin_cos_setting()
        {
            var v = S.VoltageOutputs[1];
            Assert.True(v.UseSinCos);
            Assert.Equal(1005, v.CosSerial);
            Assert.Equal(1, v.CosHubPort);
            Assert.Equal(0, v.SinChannel);
            Assert.Equal(1, v.CosChannel);
            Assert.Equal(5.0, v.AmplitudeVolts);
            Assert.True(v.WrapDegrees360 && v.SwapSinCos && v.InvertSin && v.InvertCos);
            Assert.Equal(2.0, v.SmoothAngleStep);
            Assert.Equal(25, v.TargetUpdateIntervalMs);
            Assert.Equal(0.5, v.TargetFilterAlpha);
            Assert.Equal(0.2, v.DeadbandDegrees);
        }

        // â”€â”€ Encoder / buttons / links â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        [Fact]
        public void Encoder_is_wired_with_system_encoders_prefix_and_scale()
        {
            var e = S.Encoders[0];
            Assert.Equal("system.encoders.E_ENC", e.ProsimDataRef);
            Assert.Equal(0.15, e.ScaleFactor);
            Assert.Equal(1006, e.Serial);
        }

        [Fact]
        public void Buttons_use_system_switches_refs_and_a_pause_button_is_always_added_last()
        {
            Assert.Equal(3, S.Buttons.Count);
            Assert.Equal("Ground Power", S.Buttons[0].Name);
            Assert.Equal("system.switches.S_GP", S.Buttons[0].ProsimDataRef);
            Assert.Equal(2, S.Buttons[0].InputValue);
            Assert.Equal(1, S.Buttons[0].OffInputValue);

            Assert.Equal("test", S.Buttons[1].ProsimDataRef);                // a button without a ref

            var pause = S.Buttons[2];
            Assert.Equal("Pause", pause.Name);
            Assert.Equal("simulator.pause", pause.ProsimDataRef);
            Assert.Equal(true, pause.InputValue);
            Assert.Equal(false, pause.OffInputValue);
        }

        [Fact]
        public void Links_are_created_and_started()
        {
            var l = Assert.Single(S.Links);
            Assert.Equal("1007:1:7", l.InputKey);
            Assert.Equal(new[] { "1008:0:15" }, l.OutputKeys);
            Assert.True(l.IsRunning || Log.Any("Error starting link"), "link neither started nor reported a failure");
        }

        [Fact]
        public void The_input_and_output_a_link_names_are_not_opened_on_their_own()
        {
            Assert.Null(S.Outputs[3]);   // SVC_LINK_OUT
            Assert.Null(S.Inputs[2]);    // SVC_LINK_IN
            Assert.NotNull(S.Outputs[2]);
            Assert.NotNull(S.Inputs[1]);
        }

        // â”€â”€ Motors / custom devices â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        [Fact]
        public void BLDC_motor_is_wired_from_its_config()
        {
            var m = S.BLDCMotors[0];
            Assert.NotNull(m);
            Assert.True(m.Reversed);
            Assert.Equal(5, m.Offset);
            Assert.Equal(0.6, m.MaxVelocity);
        }

        [Fact]
        [Trait("Category", "Regression")]
        public void A_BLDC_motor_that_cannot_open_its_hub_reports_an_error_to_the_log()
        {
            // The BLDC constructor swallows every exception into Debug.WriteLine, before the service can attach its log
            // handlers, and the half-built motor is still stored in BLDCMotors. Nothing is visible to the user.
            Assert.True(Log.Errors.Any(e => e.IndexOf("BLDC", StringComparison.OrdinalIgnoreCase) >= 0 || e.Contains("1009")),
                "no BLDC error was logged. Errors: " + string.Join(" | ", Log.Errors));
        }

        [Fact]
        public void DC_motor_is_wired_from_its_config()
        {
            var m = S.DCMotors[0];
            Assert.NotNull(m);
            Assert.True(m.Reversed);
            Assert.Equal(3.0, m.CurrentLimit);
            Assert.Equal(30.0, m.Acceleration);
            Assert.Equal(1.0, m.TargetBrakingStrength);
            Assert.Equal(0.45, m.Tuning.MaxVelocity);
            Assert.Equal(0.6, m.Tuning.Kp);
            Assert.Equal(15, m.Tuning.TickMs);
            Assert.Equal(0.4, m.Tuning.MinVelocity);                       // options left out of the config keep the MotorBase defaults
        }

        [Fact]
        public void DC_motor_that_cannot_open_logs_an_error()
            => Assert.True(Log.Errors.Any(e => e.Contains("Open Fail for DC Motor 1010")), string.Join(" | ", Log.Errors));

        [Fact]
        public void DC_motor_position_feedback_is_created_from_VoltageInput()
        {
            var vi = S.DCMotors[0].VoltageInput;
            Assert.NotNull(vi);
            Assert.Equal(1010, vi.Serial);
            Assert.Equal(3, vi.HubPort);
            Assert.Equal(new[] { 0.1, 0.5, 0.9 }, vi.InputPoints);
            Assert.Equal(new[] { 0.0, 8.0, 17.0 }, vi.OutputPoints);
            Assert.Equal(0.005, vi.MinChangeTriggerValue);
            Assert.Equal("", vi.ProsimDataRef);                           // feedback only: nothing is sent to ProSim
        }

        [Fact]
        [Trait("Category", "Regression")]
        public void DC_motor_feedback_honours_InterpolationMode_UseRange_DataInterval_and_CurvePower_from_its_config()
        {
            // VoltageInput is a full PhidgetsVoltageInputInst, but only the points and MinChangeTriggerValue are copied; the
            // feedback input silently runs with Spline / ratio / 50 ms / power 2 whatever the config says.
            var vi = S.DCMotors[0].VoltageInput;
            Assert.True(
                vi.InterpolationMode == InterpolationMode.Linear && vi.UseRange && vi.DataInterval == 30 && vi.CurvePower == 3.0,
                $"feedback uses {vi.InterpolationMode}, UseRange={vi.UseRange}, DataInterval={vi.DataInterval}, CurvePower={vi.CurvePower}" +
                " (config: Linear, true, 30, 3)");
        }

        [Fact]
        public void Trim_wheel_is_created()
        {
            Assert.NotNull(S.TrimWheel);
            Assert.True(Log.Any("TrimWheel loaded (serial 1011)"));
        }

        [Fact]
        [Trait("Category", "Regression")]
        public void A_trim_wheel_motor_that_cannot_open_reports_an_error_to_the_log()
        {
            // Custom_TrimWheel opens its DC motor inside the constructor and the motor's "Open Fail" error is raised before the
            // service subscribes to TrimWheel.ErrorLog, so it is lost.
            Assert.True(Log.Errors.Any(e => e.Contains("Open Fail for DC Motor 1011")),
                "the trim wheel motor open failure was not logged. Errors: " + string.Join(" | ", Log.Errors));
        }

        [Fact]
        public void Parking_brake_is_created_and_announced()
        {
            Assert.NotNull(S.ParkingBrake);
            Assert.True(Log.Any("Custom_ParkingBrake loaded"));
            Assert.Equal(0, VariableManager.Get("SVC_PB_REL"));
        }

        // â”€â”€ Inputs â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        [Fact]
        public void Input_is_wired_with_system_switches_prefix_values_and_extra_refs()
        {
            var i = S.Inputs[0];
            Assert.Equal("system.switches.S_IN", i.ProsimDataRef);
            Assert.Equal(1012, i.Serial);
            Assert.Equal(13, i.Channel);
            Assert.Equal(2, i.InputValue);
            Assert.Equal(1, i.OffInputValue);
            Assert.Equal("S_IN2", i.ProsimDataRef2);
            Assert.Equal("S_IN3", i.ProsimDataRef3);
            Assert.Equal("SVC_IN_VAR", i.UserVariable);
            Assert.True(Log.Any("[WIRING] Input Hub:0 Ch:13 UserVariable='SVC_IN_VAR'"));
        }

        [Fact]
        public void Input_without_a_ref_is_wired_to_the_test_ref()
        {
            Assert.Equal("test", S.Inputs[1].ProsimDataRef);
            Assert.Equal(1, S.Inputs[1].InputValue);
            Assert.Equal(0, S.Inputs[1].OffInputValue);
        }

        [Fact]
        public void Loading_inputs_reports_how_many_were_created()
            => Assert.True(Log.Any("Inputs loaded (2)."));

        // â”€â”€ Multi-inputs â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        [Fact]
        public void Multi_input_is_created()
            => Assert.NotNull(S.MultiInputs[0]);

        [Fact]
        [Trait("Category", "Regression")]
        public void Multi_input_exposes_its_wiring_like_every_other_device()
        {
            // The constructor keeps serial / hub port / ref in private fields and never sets the PhidgetDevice properties, so
            // Serial = 0, HubPort = 0, ProsimDataRef = null; its per-channel items also log "[0] Ch n ... | Ref: " with nothing.
            var m = S.MultiInputs[0];
            Assert.True(m.Serial == 1013 && m.ProsimDataRef == "system.switches.S_MULTI",
                $"Serial={m.Serial}, ProsimDataRef={m.ProsimDataRef ?? "<null>"}");
        }

        [Fact]
        public void A_broken_multi_input_is_reported_and_does_not_stop_the_ones_after_it()
        {
            Assert.Null(S.MultiInputs[1]);                                   // no Channels -> not created
            Assert.True(Log.Any("Error loading multi-input config"), Log.ToString());
            Assert.NotNull(S.MultiInputs[2]);                                // the next entry still loads
            Assert.True(Log.Any("Multi-inputs loaded (3)."));
        }

        // â”€â”€ Voltage inputs â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        [Fact]
        public void Voltage_input_is_wired_with_system_analog_and_switch_refs()
        {
            var v = S.VoltageInputs[0];
            Assert.Equal("system.analog.A_VOLT", v.ProsimDataRef);
            Assert.Equal("system.switches.S_LATCH", v.ProsimDataRefOnOff);
            Assert.Equal(new[] { 0.0, 0.5, 1.0 }, v.InputPoints);
            Assert.Equal(new[] { 0.0, 100.0, 255.0 }, v.OutputPoints);
            Assert.Equal(InterpolationMode.Spline, v.InterpolationMode);
            Assert.Equal(3.0, v.CurvePower);
            Assert.Equal(20, v.DataInterval);
            Assert.Equal(0.3, v.MinChangeTriggerValue);
            Assert.True(v.UseRange);
            Assert.True(v.RoundUp);
        }

        [Fact]
        public void Voltage_input_without_refs_uses_the_defaults()
        {
            var v = S.VoltageInputs[1];
            Assert.Equal("test", v.ProsimDataRef);
            Assert.Equal("", v.ProsimDataRefOnOff);
            Assert.Equal(new[] { 0.0, 1.0 }, v.InputPoints);
            Assert.Equal(new[] { 0.0, 255.0 }, v.OutputPoints);
            Assert.Equal(InterpolationMode.Linear, v.InterpolationMode);
            Assert.False(v.UseRange);
        }

        // â”€â”€ Logging wiring â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

        [Fact]
        public void Device_logs_are_forwarded_to_the_service_events()
        {
            Assert.True(Log.Info.Count > 0);
            var seen = Log.Info.Count;
            S.Outputs[0].SendInfoLog("probe");
            Assert.Equal(seen + 1, Log.Info.Count);
            S.Gates[0].SendErrorLog("probe-error");
            Assert.Contains("probe-error", Log.Errors);
        }
    }

    /// <summary>Loading, reloading and unloading behaviours of the service that need no hardware or long waits.</summary>
    public class PhidgetsDeviceServiceLifecycleTests
    {
        private readonly PhidgetsDeviceService _s = new PhidgetsDeviceService(Sim.Connection);
        private readonly LogCapture _log;

        public PhidgetsDeviceServiceLifecycleTests() { _log = new LogCapture(_s); }

        private void LoadIn(Config c) => Sim.Detached(() => _s.LoadInputDevices(c));
        private void LoadOut(Config c) => Sim.Detached(() => _s.LoadOutputDevices(c));
        private bool Reload(string category, Config c, bool inputsLoaded) => Sim.Detached(() => _s.ReloadCategory(category, c, inputsLoaded));

        private static Config Cfg(string yaml) => Phidgets2Prosim.Tests.Yaml.Parse(yaml);

        private const string OneInput = @"
PhidgetsInputInstances:
  - Serial: 2001
    HubPort: 0
    Channel: 1
    ProsimDataRef: S_ONE
";

        [Fact]
        [Trait("Category", "Regression")]
        public void Motors_are_opened_last_and_do_not_hold_up_loading()
        {
            // A motor that does not answer stalls the Phidget22 library (~10 s per attempt) and every other channel's open
            // with it. Motors are therefore only created by the load, read as "opening" while queued, and open when
            // StartMotors is called (after the other devices), in the background.
            var sw = System.Diagnostics.Stopwatch.StartNew();
            LoadOut(Cfg(@"
PhidgetsBLDCMotorInstances:
  - Serial: 2101
    HubPort: 0
    RefTurnOn: system.gates.B_ON
    RefCurrentPos: system.analog.A_POS
    RefTargetPos: system.gauge.G_POS
    Options:
      MaxVelocity: 0.6
PhidgetsDCMotorInstances:
  - Serial: 2102
    HubPort: 1
    RefTargetPos: system.gauge.G_TRIM
"));
            long loadMs = sw.ElapsedMilliseconds;

            Assert.True(loadMs < 3000, $"loading two missing motors took {loadMs} ms");
            Assert.True(PhidgetDevice.IsOpening(_s.BLDCMotors[0]));      // queued
            Assert.True(PhidgetDevice.IsOpening(_s.DCMotors[0]));
            Assert.DoesNotContain(_log.Errors, e => e.Contains("2101") || e.Contains("2102"));   // nothing opened yet

            Assert.Equal(2, Sim.Detached(() => _s.StartMotors()));
            Assert.Equal(0, Sim.Detached(() => _s.StartMotors()));       // only once
            Assert.True(PhidgetDevice.IsOpening(_s.BLDCMotors[0]));      // opening
            Sim.Detached(() => _s.WhenMotorsOpened().Wait());
            Assert.False(PhidgetDevice.IsOpening(_s.BLDCMotors[0]));
            Assert.False(PhidgetDevice.IsOpening(_s.DCMotors[0]));
            Assert.Contains(_log.Errors, e => e.Contains("BLDC motor 2101 port 0 failed to start"));
            Assert.Contains(_log.Errors, e => e.Contains("Open Fail for DC Motor 2102"));
        }

        [Fact]
        public void A_null_or_empty_config_loads_nothing_and_does_not_throw()
        {
            LoadOut(new Config());
            LoadIn(new Config());

            Assert.All(_s.Outputs, o => Assert.Null(o));
            Assert.All(_s.Inputs, i => Assert.Null(i));
            Assert.Null(_s.TrimWheel);
            Assert.Null(_s.ParkingBrake);

            var other = new PhidgetsDeviceService(Sim.Connection);
            other.LoadOutputDevices(null);
            other.LoadInputDevices(null);
            Assert.All(other.Gates, g => Assert.Null(g));
        }

        [Fact]
        [Trait("Category", "Regression")]
        public void The_Pause_button_is_added_even_when_no_buttons_are_configured()
        {
            // LoadButtons ends with "Always add a Pause button so the user can toggle simulator pause", but it starts with
            // "if (config?.PhidgetsButtonInstances == null) return;", so a config without a PhidgetsButtonInstances section never gets one.
            LoadOut(new Config());
            Assert.True(_s.Buttons.Any(b => b.Name == "Pause"), "no Pause button was created (Buttons.Count = " + _s.Buttons.Count + ")");
        }

        [Fact]
        public void Services_start_with_the_documented_defaults()
        {
            Assert.Equal(300, _s.BlinkFastIntervalMs);
            Assert.Equal(600, _s.BlinkSlowIntervalMs);
            Assert.Equal(0.7, _s.DefaultDimValue);
        }

        [Fact]
        public void A_non_positive_general_setting_is_ignored()
        {
            LoadOut(Cfg("GeneralConfig:\n  OutputBlinkFastIntervalMs: 0\n  OutputBlinkSlowIntervalMs: -5\n  OutputDefaultDimValue: 0\n"));
            Assert.Equal(300, _s.BlinkFastIntervalMs);
            Assert.Equal(600, _s.BlinkSlowIntervalMs);
            Assert.Equal(0.7, _s.DefaultDimValue);
        }

        [Fact]
        public void UnloadInputDevices_closes_and_clears_every_input_type()
        {
            LoadIn(Cfg(OneInput + @"
PhidgetsVoltageInputInstances:
  - Serial: 2002
    HubPort: 0
    Channel: 0
    ProsimDataRef: A_X
"));
            Assert.NotNull(_s.Inputs[0]);
            Assert.NotNull(_s.VoltageInputs[0]);
            System.Threading.Thread.Sleep(500);            // let the opens settle; Close() racing their start can block

            _s.UnloadInputDevices();

            Assert.All(_s.Inputs, i => Assert.Null(i));
            Assert.All(_s.MultiInputs, i => Assert.Null(i));
            Assert.All(_s.VoltageInputs, i => Assert.Null(i));
        }

        [Fact]
        public void ReloadCategory_Inputs_recreates_the_inputs_from_the_new_config_when_inputs_are_loaded()
        {
            LoadIn(Cfg(OneInput));
            var first = _s.Inputs[0];
            System.Threading.Thread.Sleep(500);            // let the opens settle; Close() racing their start can block

            bool handled = Reload("Inputs", Cfg(OneInput.Replace("S_ONE", "S_TWO")), inputsLoaded: true);

            Assert.True(handled);
            Assert.NotSame(first, _s.Inputs[0]);
            Assert.Equal("system.switches.S_TWO", _s.Inputs[0].ProsimDataRef);
        }

        [Fact]
        public void ReloadCategory_Inputs_does_nothing_until_ProSim_is_connected()
        {
            bool handled = Reload("Inputs", Cfg(OneInput), inputsLoaded: false);
            Assert.True(handled);
            Assert.Null(_s.Inputs[0]);
        }

        [Theory]
        [InlineData("Multi-Input")]
        [InlineData("Voltage In")]
        public void ReloadCategory_handles_the_other_input_categories(string category)
        {
            Assert.True(Reload(category, Cfg("GeneralConfig:\n  Schema: 2.0\n"), inputsLoaded: true));
        }

        [Theory]
        [InlineData("Outputs")]
        [InlineData("Gates")]
        [InlineData("Audio")]
        [InlineData("DC Motors")]
        [InlineData("something else")]
        [InlineData("")]
        public void ReloadCategory_returns_false_for_categories_that_need_a_restart(string category)
            => Assert.False(Reload(category, Cfg(OneInput), inputsLoaded: true));

        [Fact]
        public void ReloadCategory_Links_replaces_the_running_links()
        {
            var yaml = LinkedPair;
            LoadOut(Cfg(yaml));
            Assert.Single(_s.Links);
            var first = _s.Links[0];
            System.Threading.Thread.Sleep(500);            // let the link's opens settle; Stop() racing their start can block

            Assert.True(Reload("Links", Cfg(yaml.Replace("Channel: 1", "Channel: 9")), inputsLoaded: false));

            Assert.Single(_s.Links);
            Assert.NotSame(first, _s.Links[0]);
            Assert.Equal("2003:0:9", _s.Links[0].InputKey);
        }

        private const string OneEncoder = @"
PhidgetsEncoderInstances:
  - Serial: 2101
    HubPort: 0
    Channel: 0
    ProsimDataRef: E_RELOAD_ONE
    ScaleFactor: 1
";

        [Theory]
        [InlineData(true)]
        [InlineData(false)]                                 // encoders run with or without ProSim
        public void ReloadCategory_Encoders_applies_edits_additions_and_deletions(bool inputsLoaded)
        {
            LoadOut(Cfg(OneEncoder));
            var first = _s.Encoders[0];
            System.Threading.Thread.Sleep(500);            // let the open settle; Close() racing its start can block

            var edited = OneEncoder.Replace("ScaleFactor: 1", "ScaleFactor: 2\n    Reversed: true\n    UpdateRate: 8") +
                "  - Serial: 2101\n    HubPort: 1\n    Channel: 0\n    ProsimDataRef: system.encoders.E_RELOAD_TWO\n    ScaleFactor: 1\n";
            Assert.True(Reload("Encoders", Cfg(edited), inputsLoaded));
            Assert.NotSame(first, _s.Encoders[0]);
            Assert.Equal(-2, _s.Encoders[0].ScaleFactor);
            Assert.True(_s.Encoders[0].CarryFractions);
            Assert.Equal(8, _s.Encoders[0].UpdateRate);
            Assert.Equal(PhidgetsEncoder.DefaultUpdateRate, _s.Encoders[1].UpdateRate);   // not set
            Assert.Equal("system.encoders.E_RELOAD_ONE", _s.Encoders[0].ProsimDataRef);
            Assert.Equal("system.encoders.E_RELOAD_TWO", _s.Encoders[1].ProsimDataRef);   // a full name is not prefixed twice

            Assert.True(Reload("Encoders", Cfg("GeneralConfig:\n  Schema: 2.0\n"), inputsLoaded));
            Assert.All(_s.Encoders, e => Assert.Null(e));
        }

        private const string ThreeInputs = OneInput + @"  - Serial: 2001
    HubPort: 0
    Channel: 2
    ProsimDataRef: S_TWO
  - Serial: 2001
    HubPort: 0
    Channel: 3
    ProsimDataRef: S_THREE
";

        [Fact]
        [Trait("Category", "Regression")]
        public void Saving_one_input_leaves_the_others_running()
        {
            // Every save used to close and open all of them (122 on a real rig): saving again meanwhile upset the hubs
            LoadIn(Cfg(ThreeInputs));
            var before = _s.Inputs.Take(3).ToArray();

            Assert.True(Reload("Inputs", Cfg(ThreeInputs), inputsLoaded: true));                                  // nothing changed
            Assert.Equal(before, _s.Inputs.Take(3));

            Assert.True(Reload("Inputs", Cfg(ThreeInputs.Replace("S_TWO", "S_NEW")), inputsLoaded: true));        // edited
            Assert.Same(before[0], _s.Inputs[0]);
            Assert.NotSame(before[1], _s.Inputs[1]);
            Assert.Equal("system.switches.S_NEW", _s.Inputs[1].ProsimDataRef);
            Assert.Same(before[2], _s.Inputs[2]);

            Assert.True(Reload("Inputs", Cfg(ThreeInputs.Replace(OneInput, "\nPhidgetsInputInstances:\n")), inputsLoaded: true));   // the first one deleted
            Assert.Equal("system.switches.S_TWO", _s.Inputs[0].ProsimDataRef);
            Assert.Same(before[2], _s.Inputs[1]);          // still running, now in the place of its entry
            Assert.Null(_s.Inputs[2]);
        }

        [Fact]
        public void A_link_restarts_only_when_it_or_an_entry_it_names_changed()
        {
            var link = new Func<PhidgetsLink>(() => _s.Links.Single());
            LoadOut(Cfg(LinkedPair));
            var first = link();

            Reload("Inputs", Cfg(LinkedPair), inputsLoaded: false);
            Assert.Same(first, link());
            Assert.True(first.IsRunning);

            Reload("Outputs", Cfg(LinkedPair.Replace("Channel: 2", "Channel: 5")), inputsLoaded: false);   // its output moved
            Assert.NotSame(first, link());
            Assert.False(first.IsRunning);
            Assert.Equal(new[] { "2004:0:5" }, link().OutputKeys);
        }

        [Fact]
        public void An_unchanged_encoder_that_a_test_had_closed_is_opened_again_by_a_save()
        {
            LoadOut(Cfg(OneEncoder));
            var first = _s.Encoders[0];
            Reload("Encoders", Cfg(OneEncoder), inputsLoaded: true);
            Assert.Same(first, _s.Encoders[0]);

            Sim.Detached(() => _s.Lend(_s.RunningEncoders(), "2101:0:0"));
            Reload("Encoders", Cfg(OneEncoder), inputsLoaded: true);
            Assert.NotSame(first, _s.Encoders[0]);
            Assert.True(PhidgetDevice.IsInUse(_s.Encoders[0]));
        }

        [Fact]
        public void An_encoder_test_releases_only_the_encoder_on_its_channel()
        {
            LoadOut(Cfg(OneEncoder));
            Assert.Empty(Sim.Detached(() => _s.Lend(_s.RunningEncoders(), "2101:1:0")));
            var lent = Sim.Detached(() => _s.Lend(_s.RunningEncoders(), "2101:0:0"));
            Assert.Same(_s.Encoders[0], Assert.Single(lent));
            Assert.False(PhidgetDevice.IsInUse(_s.Encoders[0]));
            Sim.Detached(() => _s.Resume(lent));
            Assert.True(PhidgetDevice.IsInUse(_s.Encoders[0]));
        }

        [Fact]
        [Trait("Category", "Regression")]
        public void The_trim_wheels_encoder_comes_back_after_a_save_during_its_test()
        {
            // A save re-creates the mapped encoders only: the wheel's has to be resumed after it
            var cfg = Cfg(OneEncoder + @"
CustomTrimWheelInstance:
  Serial: 2102
  HubPort: 1
  Channel: 0
  Encoder:
    Serial: 2102
    HubPort: 2
    Channel: 0
    ScaleFactor: 1
");
            LoadOut(cfg);
            var wheel = _s.TrimWheel.Encoder;
            Assert.NotNull(wheel);
            var lent = Sim.Detached(() => _s.Lend(_s.RunningEncoders(), "2102:2:0"));
            Assert.Same(wheel, Assert.Single(lent));

            Reload("Encoders", cfg, inputsLoaded: true);
            Assert.False(PhidgetDevice.IsInUse(wheel));
            Sim.Detached(() => _s.Resume(lent));
            Assert.True(PhidgetDevice.IsInUse(wheel));
        }

        [Fact]
        [Trait("Category", "Regression")]
        public void A_device_a_save_replaced_during_a_test_is_not_opened_again()
        {
            LoadIn(Cfg(OneInput));
            var old = _s.Inputs[0];
            var lent = Sim.Detached(() => _s.Lend(_s.Inputs, LinkNames.KeyOf(old.Serial, old.HubPort, old.Channel)));
            Assert.Same(old, Assert.Single(lent));
            Reload("Inputs", Cfg(OneInput.Replace("S_ONE", "S_TWO")), inputsLoaded: true);

            Sim.Detached(() => _s.Resume(lent));
            Assert.False(PhidgetDevice.IsInUse(old));       // it would compete with the new one for the channel
            Assert.True(PhidgetDevice.IsInUse(_s.Inputs[0]));
        }

        [Fact]
        public void A_link_lends_its_channels_and_starts_again()
        {
            LoadOut(Cfg(LinkedPair));
            var link = _s.Links.Single();
            Assert.Empty(Sim.Detached(() => _s.Lend(_s.Links, "2004:0:9")));
            var lent = Sim.Detached(() => _s.Lend(_s.Links, "2004:0:2"));     // its output
            Assert.Same(link, Assert.Single(lent));
            Assert.False(link.IsRunning);
            Sim.Detached(() => _s.Resume(lent));
            Assert.True(link.IsRunning);
        }

        [Fact]
        [Trait("Category", "Regression")]
        public void ShutDown_closes_links_inputs_and_encoders_and_nothing_opens_afterwards()
        {
            var cfg = Cfg(OneEncoder + LinkedPair);
            LoadOut(cfg);
            LoadIn(Cfg(OneInput));
            var link = _s.Links.Single();
            var encoder = _s.Encoders[0];
            Assert.NotNull(_s.Inputs[0]);

            Sim.Detached(() => _s.ShutDown());
            Assert.False(link.IsRunning);
            Assert.False(PhidgetDevice.IsInUse(encoder));
            Assert.All(_s.Inputs, i => Assert.Null(i));

            Reload("Links", cfg, inputsLoaded: true);       // a save that was still waiting
            LoadIn(Cfg(OneInput));
            Sim.Detached(() => _s.Resume(new PhidgetDevice[] { encoder }));
            Assert.Empty(_s.Links);
            Assert.All(_s.Inputs, i => Assert.Null(i));
            Assert.False(PhidgetDevice.IsInUse(encoder));
        }

        private const string MotorsAndOutputs = @"
PhidgetsOutputInstances:
  - Serial: 2201
    HubPort: 0
    Channel: 1
    ProsimDataRef: system.indicators.I_ONE
PhidgetsGateInstances:
  - Serial: 2201
    HubPort: 0
    Channel: 2
    ProsimDataRef: system.gates.B_ONE
PhidgetsVoltageOutputInstances:
  - Serial: 2202
    HubPort: 0
    ProsimDataRef: system.gauge.G_ONE
PhidgetsBLDCMotorInstances:
  - Serial: 2203
    HubPort: 0
    RefTurnOn: system.gates.B_ON
    RefCurrentPos: system.analog.A_POS
    RefTargetPos: system.gauge.G_POS
PhidgetsDCMotorInstances:
  - Serial: 2204
    HubPort: 1
    RefTargetPos: system.gauge.G_TRIM
CustomTrimWheelInstance:
  Serial: 2205
  HubPort: 0
";

        [Fact]
        [Trait("Category", "Regression")]
        public async System.Threading.Tasks.Task ShutDown_closes_motors_and_outputs_but_never_during_a_blocking_open()
        {
            // They were left open. Closing a motor during its blocking open crashes Phidget22, so that one is waited for.
            LoadOut(Cfg(MotorsAndOutputs));
            var devices = new PhidgetDevice[] { _s.Outputs[0], _s.Gates[0], _s.VoltageOutputs[0], _s.BLDCMotors[0], _s.DCMotors[0], _s.TrimWheel };
            Assert.All(devices, d => Assert.NotNull(d));
            Assert.True(System.Threading.SpinWait.SpinUntil(() => PhidgetDevice.IsInUse(_s.Outputs[0]) && PhidgetDevice.IsInUse(_s.Gates[0]), 3000));
            Assert.Equal(3, Sim.Detached(() => _s.StartMotors()));
            Assert.True(PhidgetDevice.IsOpening(_s.DCMotors[0]));

            int was = PhidgetDevice.ChannelOpener.AttachMs;
            PhidgetDevice.ChannelOpener.AttachMs = 15000;
            try
            {
                var shutDown = System.Threading.Tasks.Task.Run(() => _s.ShutDown());
                await System.Threading.Tasks.Task.Delay(1000);
                Assert.False(shutDown.IsCompleted);
                Assert.True(PhidgetDevice.IsOpening(_s.DCMotors[0]));   // its open goes on undisturbed
                Assert.True(System.Threading.SpinWait.SpinUntil(() => _s.WhenMotorsOpened().IsCompleted, 14000));
                PhidgetDevice.ChannelOpener.AttachMs = 0;               // (no output here ever attaches)
                Assert.Same(shutDown, await System.Threading.Tasks.Task.WhenAny(shutDown, System.Threading.Tasks.Task.Delay(5000)));
                await shutDown;
            }
            finally { PhidgetDevice.ChannelOpener.AttachMs = was; }

            Assert.All(devices.Where(d => d.GetChannels().Any()), d => Assert.False(PhidgetDevice.IsInUse(d), d.GetType().Name));
            Assert.DoesNotContain(_log.Errors, e => e.Contains("Closing "));
        }

        [Fact]
        [Trait("Category", "Regression")]
        public async System.Threading.Tasks.Task On_exit_the_motors_stop_before_anything_else_is_waited_for()
        {
            LoadOut(Cfg(MotorsAndOutputs));
            var release = new System.Threading.ManualResetEventSlim();
            var held = new System.Threading.ManualResetEventSlim();
            var gate = R.Get<object>(_s, "_reloadLock");
            var save = System.Threading.Tasks.Task.Run(() => { lock (gate) { held.Set(); release.Wait(5000); } });
            Assert.True(held.Wait(5000));

            var shutDown = System.Threading.Tasks.Task.Run(() => _s.ShutDown());
            Assert.True(System.Threading.SpinWait.SpinUntil(() => R.Get<bool>(_s.DCMotors[0], "_exiting")
                && R.Get<bool>(_s.TrimWheel.Motor, "_exiting") && R.Get<bool>(_s.BLDCMotors[0], "_released"), 2000));
            Assert.Equal(0, _s.StartMotors());                      // the queued ones are not opened any more
            Assert.False(shutDown.IsCompleted);
            release.Set();
            Assert.Same(shutDown, await System.Threading.Tasks.Task.WhenAny(shutDown, System.Threading.Tasks.Task.Delay(5000)));
            await shutDown;
        }

        [Fact]
        public void Nothing_is_loaded_after_the_shut_down()
        {
            Sim.Detached(() => _s.ShutDown());
            LoadOut(Cfg(MotorsAndOutputs));
            Assert.Null(_s.Outputs[0]);
            Assert.Null(_s.DCMotors[0]);
        }

        [Fact]
        public async System.Threading.Tasks.Task An_output_closed_for_exit_ignores_late_commands()
        {
            LoadOut(Cfg(MotorsAndOutputs));
            Sim.Detached(() => _s.ShutDown());
            _log.Clear();
            await _s.Outputs[0].TurnOn(1);
            await _s.Outputs[0].TurnOff(0);
            _s.VoltageOutputs[0].GotoValue(5, "x");
            await System.Threading.Tasks.Task.Delay(100);
            Assert.Empty(_log.All);
        }

        [Fact]
        [Trait("Category", "Regression")]
        public void ShutDown_waits_for_a_save_that_is_being_applied()
        {
            // UnloadLinks went through the list of links while the save was changing it
            LoadOut(Cfg(LinkedPair));
            var held = new System.Threading.ManualResetEventSlim();
            var release = new System.Threading.ManualResetEventSlim();
            var gate = R.Get<object>(_s, "_reloadLock");
            var save = System.Threading.Tasks.Task.Run(() => { lock (gate) { held.Set(); release.Wait(5000); } });
            Assert.True(held.Wait(5000));
            var shutDown = System.Threading.Tasks.Task.Run(() => _s.ShutDown());
            Assert.False(shutDown.Wait(200));
            Assert.Single(_s.Links);
            release.Set();
            Assert.True(shutDown.Wait(5000));
            Assert.Empty(_s.Links);
        }

        [Fact]
        public void UnloadLinks_stops_and_clears_links()
        {
            LoadOut(Cfg(LinkedPair));
            var link = _s.Links.Single();
            System.Threading.Thread.Sleep(500);            // let the link's opens settle; Stop() racing their start can block

            _s.UnloadLinks();

            Assert.Empty(_s.Links);
            Assert.False(link.IsRunning);
        }

        // An input and an output set to Variable, and a link between them
        private const string LinkedPair = @"
PhidgetsInputInstances:
  - Serial: 2003
    HubPort: 0
    Channel: 1
    UserVariable: Door Switch
PhidgetsOutputInstances:
  - Serial: 2004
    HubPort: 0
    Channel: 2
    UserVariable: Door Lock
PhidgetsLinkInstances:
  - Name: Unlock
    Input: Door Switch
    Outputs: [Door Lock]
";

        [Fact]
        public void A_link_whose_names_match_nothing_is_kept_and_reports_what_is_missing()
        {
            LoadOut(Cfg(@"
PhidgetsLinkInstances:
  - Name: Old style
    Input: Nope
"));
            var link = Assert.Single(_s.Links);
            Assert.False(link.IsRunning);
            System.Threading.SpinWait.SpinUntil(() => link.LastError != null, 2000);
            Assert.Contains("Nope", link.LastError);
            Assert.Equal("", link.InputKey);
        }

        [Fact]
        public void A_link_drives_every_output_it_names_and_a_channel_another_link_has_is_not_opened_twice()
        {
            LoadOut(Cfg(@"
PhidgetsInputInstances:
  - Serial: 2006
    HubPort: 0
    Channel: 1
    UserVariable: Sw
PhidgetsOutputInstances:
  - Serial: 2007
    HubPort: 0
    Channel: 2
    UserVariable: Lamp A
  - Serial: 2007
    HubPort: 0
    Channel: 3
    UserVariable: Lamp B
PhidgetsLinkInstances:
  - Name: Both
    Input: Sw
    Outputs: [Lamp A, Lamp B]
  - Name: Again
    Input: Sw
    Outputs: [Lamp B]
  - Name: Shared
    Input: Other
    Outputs: [Lamp A]
"));
            Assert.Equal(3, _s.Links.Count);
            Assert.Equal(new[] { "2007:0:2", "2007:0:3" }, _s.Links[0].OutputKeys);
            Assert.Null(_s.Outputs[0]);                    // both outputs are the link's, not opened on their own
            Assert.Null(_s.Outputs[1]);

            Assert.False(_s.Links[1].IsRunning);           // the same input again: not started
            Assert.Contains(_log.Errors, e => e.Contains("Link Again") && e.Contains("already read by link Both"));
            Assert.Empty(_s.Links[2].OutputKeys);          // Lamp A stays with the first link
            Assert.Contains(_log.Errors, e => e.Contains("Link Shared") && e.Contains("already driven by link Both"));
        }

        [Fact]
        public void Reloading_the_links_closes_a_running_output_that_a_link_now_owns()
        {
            var outputOnly = @"
PhidgetsOutputInstances:
  - Serial: 2004
    HubPort: 0
    Channel: 2
    UserVariable: Door Lock
";
            LoadOut(Cfg(outputOnly));
            Assert.NotNull(_s.Outputs[0]);                 // named but not linked: it follows its variable on its own
            System.Threading.Thread.Sleep(500);

            Assert.True(Reload("Links", Cfg(LinkedPair), inputsLoaded: false));

            Assert.Null(_s.Outputs[0]);
            Assert.Equal(new[] { "2004:0:2" }, _s.Links.Single().OutputKeys);
        }

        [Fact]
        public void Variable_mode_voltage_entries_are_only_opened_by_a_link()
        {
            LoadOut(Cfg(@"
PhidgetsVoltageOutputInstances:
  - Serial: 2005
    HubPort: 1
    UserVariable: Gauge
  - Serial: 2005
    HubPort: 2
    ProsimDataRef: G_REAL
"));
            Assert.Null(_s.VoltageOutputs[0]);
            Assert.NotNull(_s.VoltageOutputs[1]);
        }

        [Fact]
        public void An_output_gets_its_pwm_frequency_from_the_config()
        {
            LoadOut(Cfg(@"
PhidgetsOutputInstances:
  - Serial: 2006
    HubPort: 0
    Channel: 1
    ProsimDataRef: I_LAMP
    Frequency: 250
  - Serial: 2006
    HubPort: 0
    Channel: 2
    ProsimDataRef: I_LAMP2
"));
            Assert.Equal(250.0, _s.Outputs[0].Frequency);
            Assert.Null(_s.Outputs[1].Frequency);
        }

        [Fact]
        public void More_instances_than_the_fixed_array_size_are_reported_per_entry_instead_of_aborting_the_load()
        {
            // BLDC motors are limited to 10 slots. Use encoders (20 slots, no 5 s open wait) to show the per-entry error handling.
            var yaml = "PhidgetsEncoderInstances:\n" + string.Concat(Enumerable.Range(0, 22).Select(i =>
                $"  - Serial: {3000 + i}\n    HubPort: 0\n    Channel: 0\n    ProsimDataRef: E_{i}\n"));

            LoadOut(Cfg(yaml));

            Assert.Equal(20, _s.Encoders.Count(e => e != null));
            Assert.Equal(2, _log.Errors.Count(e => e.StartsWith("Error loading encoder config")));
        }
    }
}

