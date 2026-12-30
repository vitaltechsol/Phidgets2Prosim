using System.Collections.Generic;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    /// <summary>
    /// The default values every kind of config instance starts with (what you get when a key is left out of config.yaml),
    /// and how the instance types relate to each other.
    /// </summary>
    public class InstanceDefaultsTests
    {
        [Fact]
        public void Every_hardware_instance_type_derives_from_PhidgetDevice()
        {
            Assert.IsAssignableFrom<PhidgetDevice>(new PhidgetsOutputInst());
            Assert.IsAssignableFrom<PhidgetDevice>(new PhidgetsAudioInst());
            Assert.IsAssignableFrom<PhidgetDevice>(new PhidgetsGateInst());
            Assert.IsAssignableFrom<PhidgetDevice>(new PhidgetsInputInst());
            Assert.IsAssignableFrom<PhidgetDevice>(new PhidgetsMultiInputInst());
            Assert.IsAssignableFrom<PhidgetDevice>(new PhidgetsVoltageInputInst());
            Assert.IsAssignableFrom<PhidgetDevice>(new PhidgetsVoltageOutputInst());
            Assert.IsAssignableFrom<PhidgetDevice>(new PhidgetsBLDCMotorInst());
            Assert.IsAssignableFrom<PhidgetDevice>(new PhidgetsDCMotorInst());
            Assert.IsAssignableFrom<PhidgetDevice>(new PhidgetsEncoderInst());
            Assert.IsAssignableFrom<PhidgetDevice>(new PhidgetsButtonInst());
            Assert.IsAssignableFrom<PhidgetDevice>(new CustomTrimWheelInst());
        }

        [Fact]
        public void Audio_instances_are_outputs_with_the_same_settings()
            => Assert.IsAssignableFrom<PhidgetsOutputInst>(new PhidgetsAudioInst());

        [Fact]
        public void Hub_defaults_to_enabled()
        {
            var h = new PhidgetsHubInst();
            Assert.True(h.Enabled);
            Assert.Null(h.Name);
            Assert.Equal(0, h.Serial);
        }

        [Fact]
        public void Config_lists_are_null_until_the_yaml_defines_them()
        {
            var c = new Config();
            Assert.NotNull(c.GeneralConfig);
            Assert.Null(c.PhidgetsHubsInstances);
            Assert.Null(c.PhidgetsOutputInstances);
            Assert.Null(c.PhidgetsAudioInstances);
            Assert.Null(c.PhidgetsGateInstances);
            Assert.Null(c.PhidgetsInputInstances);
            Assert.Null(c.PhidgetsMultiInputInstances);
            Assert.Null(c.PhidgetsVoltageInputInstances);
            Assert.Null(c.PhidgetsBLDCMotorInstances);
            Assert.Null(c.PhidgetsDCMotorInstances);
            Assert.Null(c.PhidgetsLinkInstances);
            Assert.Null(c.PhidgetsVoltageOutputInstances);
            Assert.Null(c.PhidgetsEncoderInstances);
            Assert.Null(c.PhidgetsButtonInstances);
            Assert.Null(c.UserVariableInstances);
            Assert.Null(c.CustomTrimWheelInstance);
            Assert.Null(c.CustomParkingBrakeInstance);
        }

        [Fact]
        public void General_config_defaults()
        {
            var g = new GeneralConfig();
            Assert.Equal(300, g.OutputBlinkFastIntervalMs);
            Assert.Equal(600, g.OutputBlinkSlowIntervalMs);
            Assert.Equal(0.7, g.OutputDefaultDimValue);
            Assert.Null(g.ProSimIP);
            Assert.Null(g.Schema);
        }

        [Fact]
        public void Output_defaults()
        {
            var o = new PhidgetsOutputInst();
            Assert.Null(o.DelayOn);
            Assert.False(o.Inverse);
            Assert.Null(o.MaxTimeOn);
            Assert.Null(o.ProsimDataRefOff);
            Assert.Equal(1.0, o.ValueOn);
            Assert.Equal(0.0, o.ValueOff);
            Assert.Equal(0.7, o.ValueDim);
            Assert.Null(o.UserVariable);
        }

        [Fact]
        public void Gate_defaults()
        {
            var g = new PhidgetsGateInst();
            Assert.Null(g.DelayOn);
            Assert.False(g.Inverse);
            Assert.Null(g.ProsimDataRef2);
            Assert.Equal("OR", g.Operator);
            Assert.Null(g.ProsimDataRefOff);
            Assert.Null(g.MaxTimeOn);
        }

        [Fact]
        public void Input_defaults()
        {
            var i = new PhidgetsInputInst();
            Assert.Equal(1, i.InputValue);
            Assert.Equal(0, i.OffInputValue);
            Assert.Null(i.UserVariable);
            Assert.Null(i.ProsimDataRef2);
            Assert.Null(i.ProsimDataRef3);
        }

        [Fact]
        public void MultiInput_has_no_channels_or_mappings_by_default()
        {
            var m = new PhidgetsMultiInputInst();
            Assert.Null(m.Channels);
            Assert.Null(m.Mappings);
        }

        [Fact]
        public void VoltageInput_defaults()
        {
            var v = new PhidgetsVoltageInputInst();
            Assert.Equal("", v.ProsimDataRefOnOff);
            Assert.Equal(new List<double> { 0.0, 1.0 }, v.InputPoints);
            Assert.Equal(new List<double> { 0, 255 }, v.OutputPoints);
            Assert.Equal(InterpolationMode.Linear, v.InterpolationMode);
            Assert.Equal(0.002, v.MinChangeTriggerValue);
            Assert.Equal(50, v.DataInterval);
            Assert.Equal(2.0, v.CurvePower);
            Assert.False(v.UseRange);
        }

        [Fact]
        public void VoltageInput_point_lists_are_not_shared_between_instances()
        {
            var a = new PhidgetsVoltageInputInst();
            var b = new PhidgetsVoltageInputInst();
            a.InputPoints.Add(5);
            Assert.Equal(2, b.InputPoints.Count);
        }

        [Fact]
        public void VoltageOutput_defaults()
        {
            var v = new PhidgetsVoltageOutputInst();
            Assert.Equal(1.0, v.ScaleFactor);
            Assert.Equal(0.0, v.Offset);
            Assert.Equal(10, v.Interval);
            Assert.Equal(0.1, v.SmoothFactor);
            Assert.False(v.UseSinCos);
            Assert.Equal(10.0, v.AmplitudeVolts);
            Assert.False(v.WrapDegrees360);
            Assert.False(v.SwapSinCos);
            Assert.False(v.InvertSin);
            Assert.False(v.InvertCos);
            Assert.Equal(0.0, v.SmoothAngleStep);
            Assert.Equal(50, v.TargetUpdateIntervalMs);
            Assert.Equal(0.15, v.TargetFilterAlpha);
            Assert.Equal(0.05, v.DeadbandDegrees);
            Assert.Null(v.CosSerial);
            Assert.Null(v.CosHubPort);
            Assert.Equal(0, v.SinChannel);
            Assert.Equal(0, v.CosChannel);
        }

        [Fact]
        public void BLDC_motor_defaults()
        {
            var m = new PhidgetsBLDCMotorInst();
            Assert.Equal(0, m.Offset);
            Assert.False(m.Reversed);
            Assert.Null(m.RefTurnOn);
            Assert.Null(m.RefTurnOn2);
            Assert.Null(m.RefCurrentPos);
            Assert.Null(m.RefTargetPos);
            Assert.Equal(0.0, m.Acceleration);
            Assert.NotNull(m.Options);
        }

        [Fact]
        public void DC_motor_defaults()
        {
            var m = new PhidgetsDCMotorInst();
            Assert.Equal("", m.prosimDataRefBwd);
            Assert.Equal("", m.prosimDataRefFwd);
            Assert.Null(m.RefTargetPos);
            Assert.False(m.Reversed);
            Assert.Equal(4.0, m.CurrentLimit);
            Assert.Null(m.VoltageInput);
            Assert.NotNull(m.Options);
        }

        [Fact]
        public void Motor_tuning_options_are_all_unset_by_default()
        {
            var o = new MotorTuningOptions();
            Assert.Null(o.MaxVelocity); Assert.Null(o.MinVelocity); Assert.Null(o.VelocityBand);
            Assert.Null(o.CurveGamma); Assert.Null(o.DeadbandEnter); Assert.Null(o.DeadbandExit);
            Assert.Null(o.MaxVelStepPerTick); Assert.Null(o.Kp); Assert.Null(o.Ki); Assert.Null(o.Kd);
            Assert.Null(o.IOnBand); Assert.Null(o.IntegralLimit); Assert.Null(o.PositionFilterAlpha);
            Assert.Null(o.TickMs); Assert.Null(o.SetpointSlewPerTick);
        }

        [Fact]
        public void Link_defaults()
        {
            // A link only names its two ends; it is not a device of its own (no serial / port / channel to write)
            var l = new PhidgetsLinkInst();
            Assert.Null(l.Name);
            Assert.Null(l.Input);
            Assert.Null(l.Outputs);
            Assert.False(typeof(PhidgetDevice).IsAssignableFrom(typeof(PhidgetsLinkInst)));
        }

        [Fact]
        public void The_new_link_related_fields_default_to_unset()
        {
            Assert.Null(new PhidgetsOutputInst().Frequency);
            Assert.Null(new PhidgetsVoltageInputInst().UserVariable);
            Assert.Null(new PhidgetsVoltageOutputInst().UserVariable);
        }

        [Fact]
        public void Encoder_and_button_defaults()
        {
            Assert.Equal(0.0, new PhidgetsEncoderInst().ScaleFactor);
            var b = new PhidgetsButtonInst();
            Assert.Equal(1, b.InputValue);      // a shortcut button sends 1 while held, 0 when released, unless set
            Assert.Equal(0, b.OffInputValue);
            Assert.Equal(ButtonType.Momentary, b.Type);   // what every button was before there were types
            Assert.Null(b.Name);
        }

        [Fact]
        public void TrimWheel_defaults()
        {
            var t = new CustomTrimWheelInst();
            Assert.False(t.Reversed);
            Assert.True(t.Accelerate);
            Assert.Equal(new List<double> { -1.0, 1.0 }, t.Range);
            Assert.Null(t.Encoder);
            Assert.Equal(0.0, t.DirtyUp);
            Assert.Equal(0.0, t.CleanDown);
        }

        [Fact]
        public void ParkingBrake_defaults()
        {
            var p = new CustomParkingBrakeInst();
            Assert.Equal(700, p.ToeBrakeThreshold);
            Assert.Equal(900, p.ReleaseToeBrakeThreshold);
            Assert.Equal(50, p.ReleaseDelayOnMs);
            Assert.Equal(1000, p.ReleaseMaxTimeOnMs);
            Assert.Null(p.SwitchVariable);
            Assert.Null(p.RelayVariable);
            Assert.Null(p.ReleaseVariable);
        }
    }
}
