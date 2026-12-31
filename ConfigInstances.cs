using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms.VisualStyles;

namespace Phidgets2Prosim
{

	public class PhidgetsHubInst
	{
		public string Name { get; set; }
		public int Serial { get; set; }
		public bool Enabled { get; set; } = true;

		// Plugged into this PC by USB (found by the search on the Phidgets page), not reached over the network
		public bool Usb { get; set; }

		// With Usb: a VINT hub on USB. Its modules are still on numbered ports
		public bool HasPorts { get; set; }

		// A device plugged straight into this PC: it has no hub port, so its mappings always use port USB (-1)
		internal bool IsUsbDevice => Usb && !HasPorts;
	}

    public class Config
    {
        public GeneralConfig GeneralConfig { get; set; } = new GeneralConfig(); //added this
        public List<PhidgetsHubInst> PhidgetsHubsInstances { get; set; }
        public List<PhidgetsOutputInst> PhidgetsOutputInstances { get; set; }
        public List<PhidgetsAudioInst> PhidgetsAudioInstances { get; set; }
        public List<PhidgetsGateInst> PhidgetsGateInstances { get; set; }
        public List<PhidgetsInputInst> PhidgetsInputInstances { get; set; }
        public List<PhidgetsMultiInputInst> PhidgetsMultiInputInstances { get; set; }
        public List<PhidgetsVoltageInputInst> PhidgetsVoltageInputInstances { get; set; }
        public List<PhidgetsBLDCMotorInst> PhidgetsBLDCMotorInstances { get; set; }
        public List<PhidgetsDCMotorInst> PhidgetsDCMotorInstances { get; set; }
        public List<PhidgetsServoInst> PhidgetsServoInstances { get; set; }
        public List<PhidgetsLinkInst> PhidgetsLinkInstances { get; set; }
        public List<PhidgetsVoltageOutputInst> PhidgetsVoltageOutputInstances { get; set; }
        public List<PhidgetsEncoderInst> PhidgetsEncoderInstances { get; set; }
        public CustomTrimWheelInst CustomTrimWheelInstance { get; set; }
        public List<UserVariableInst> UserVariableInstances { get; set; }
        public CustomParkingBrakeInst CustomParkingBrakeInstance { get; set; }
        public List<PhidgetsButtonInst> PhidgetsButtonInstances { get; set; }
    }

	public class UserVariableInst
	{
		public string Name { get; set; } // e.g., "ParkingBrakeSwitch", "ParkingBrakeRelay"
	}

    public class PhidgetsOutputInst : PhidgetDevice
    {
        // (Optional) Wait specified amount of milliseconds before turning on 
        public int? DelayOn { get; set; }

		// (Optional) turn off when prosim shows on 
		public bool? Inverse { get; set; } = false;

		// (Optional) Wait maximum amount of milliseconds and then turn off if gate is still on
		public int? MaxTimeOn { get; set; } = null;

		// (Optional) Use a different prosim data ref to turn off 
		public string ProsimDataRefOff { get; set; } = null;

		// (Optional) Value when on (1 is 100%), default is 1 
		public double ValueOn { get; set; } = 1;
		// (Optional) Value when off (0 is 0%), default is 0
		public double ValueOff { get; set; } = 0;

		// (Optional) Value when dim (0.7 is 70%), default is 0.7
		public double ValueDim { get; set; } = 0.7;

		// (Optional) Variable name, used instead of a ProSim ref. A Link drives the output by this name.
		public string UserVariable { get; set; } = null;

		// (Optional) PWM frequency in Hz, set whenever the output opens. Leave empty to keep the device default.
		public double? Frequency { get; set; }
	}

	public class PhidgetsAudioInst : PhidgetsOutputInst
	{
	}

	public class PhidgetsGateInst : PhidgetDevice
	{
		// (Optional)Wait specified amount of milliseconds before turning on
		public int? DelayOn { get; set; } = null;

		public bool Inverse { get; set; } = false;

		// (Optional) A second ProSim dataref that can also drive this same output ON.
		public string ProsimDataRef2 { get; set; } = null;

		// (Optional) How ProsimDataRef and ProsimDataRef2 combine to decide ON state.
		// "OR" (default): either being true turns the output on.
		// "AND": both must be true to turn the output on.
		// Ignored if ProsimDataRef2 is not set. ProsimDataRefOff, if set, still
		// overrides and forces OFF regardless of this setting.
		public string Operator { get; set; } = "OR";


		// (Optional)Use a different prosim data ref to turn off 
		public string ProsimDataRefOff { get; set; } = null;

		// (Optional)Wait specified amount of milliseconds and then turn off 
		public int? MaxTimeOn { get; set; } = null;
	}

	public class PhidgetsInputInst : PhidgetDevice
	{
		// The desired value to send to prosim when input is on
		public int InputValue { get; set; } = 1;

		// (Optional)The desired value to send to prosim when input is off, by default is 0
		public int OffInputValue { get; set; } = 0;
		public string UserVariable { get; set; } = null;

		// (Optional)Additional prosim ref to change with same input
		public string ProsimDataRef2 { get; set; } = null;

		// (Optional)Other additional prosim ref to change with same input
		public string ProsimDataRef3 { get; set; } = null;

		// (Optional) URLs called with an HTTP GET when the input sends a value (InputValue or OffInputValue)
		public List<ApiCallInst> ApiCalls { get; set; } = null;

	}

	// One API call of an Input: when the input sends Value, Url is called with an HTTP GET
	public class ApiCallInst
	{
		public int Value { get; set; }
		public string Url { get; set; }
	}

	public class PhidgetsVoltageInputInst : PhidgetDevice       //########################################################
	{
		public string ProsimDataRefOnOff { get; set; } = "";
		public List<double> InputPoints { get; set; } = new List<double> { 0.0, 1.0 };
		public List<double> OutputPoints { get; set; } = new List<double> { 0, 255 };
		public InterpolationMode InterpolationMode { get; set; } = InterpolationMode.Linear;
		public double MinChangeTriggerValue { get; set; } = 0.002;
		public int DataInterval { get; set; } = 50;
		public double CurvePower { get; set; } = 2.0;

		// Use voltage range input instead of ratio
		public bool UseRange { get; set; } = false;

		// (Optional) Variable name, used instead of a ProSim ref. A Link reads the input by this name.
		public string UserVariable { get; set; } = null;
	}

	public class PhidgetsMultiInputInst : PhidgetDevice
	{
		// List of channels to use as a group
		public List<int> Channels { get; set; }

		// True table input mapping
		public Dictionary<string, int> Mappings { get; set; }

		// (Optional) URL called with an HTTP GET when the inputs reach a combination (same keys as Mappings)
		public Dictionary<string, string> ApiCalls { get; set; }
	}


	public class PhidgetsBLDCMotorInst : PhidgetDevice
	{
		// Add or remove offset if trying to match other motors
		public int Offset { get; set; }

		// Reverse the direction of the motor based on the refs
		public bool Reversed { get; set; }

		// Prosim ref to turn on the motor
		public string RefTurnOn { get; set; }

		// (Optional) A second Prosim ref that can also enable the motor.
		// The motor is enabled whenever EITHER RefTurnOn or RefTurnOn2 is true
		// (e.g. a shared deploy/restow axis driven by two separate gates).
		public string RefTurnOn2 { get; set; } = null;

		// Prosim ref to use for current position
		public string RefCurrentPos { get; set; }

		// Prosim ref to use for target position
		public string RefTargetPos { get; set; }

		// Acceleration values between 0.1 and 1.0
		public double Acceleration { get; set; }

		public MotorTuningOptions Options { get; set; } = new MotorTuningOptions();
	}


	// Drives one or more outputs straight from an input, with no ProSim. The ends are referenced by their variable name
	// (UserVariable): Input names an Input or a Voltage In, each of Outputs names an Output or a Voltage Out. Every setting
	// (wiring, curve, on/off values, invert, PWM frequency) lives on those entries, which the link then owns: they are not
	// opened on their own. The input's channel is opened once and drives every output.
	public class PhidgetsLinkInst
	{
		public string Name { get; set; }
		public string Input { get; set; }
		public List<string> Outputs { get; set; }
	}


	public class PhidgetsDCMotorInst : PhidgetDevice
	{
		public string prosimDataRefBwd { get; set; } = "";

		public string prosimDataRefFwd { get; set; } = "";
        // Prosim ref to use for target position
        public string RefTargetPos { get; set; }

        // Acceleration values between 1 and 100
        public double Acceleration { get; set; }
		public bool Reversed { get; set; }
		public double CurrentLimit { get; set; } = 4;

		public PhidgetsVoltageInputInst VoltageInput { get; set; } = null;

		public MotorTuningOptions Options { get; set; } = new MotorTuningOptions();
	}


	// An RC servo on a Phidgets servo controller. Positions, speed and acceleration are in the units set by Min/MaxPosition.
	public class PhidgetsServoInst : PhidgetDevice
	{
		// Prosim gauge ref the servo follows
		public string RefTargetPos { get; set; }

		// (Optional) Gauge values and the servo position for each. Leave both out to use the gauge value as the position
		public List<double> InputPoints { get; set; } = null;
		public List<double> OutputPoints { get; set; } = null;

		// Positions at the min and max pulse width
		public double MinPosition { get; set; } = 0;
		public double MaxPosition { get; set; } = 180;

		// Pulse widths in microseconds at the two ends of the travel (see the servo's data sheet)
		public double MinPulseWidth { get; set; } = 1000;
		public double MaxPulseWidth { get; set; } = 2000;

		// Turn the other way within the same range
		public bool Reversed { get; set; } = false;

		// Use VelocityLimit and Acceleration. Off: every move is as fast as the servo can
		public bool SpeedRamping { get; set; } = true;

		// Position units per second
		public double VelocityLimit { get; set; } = 200;

		// Position units per second squared
		public double Acceleration { get; set; } = 1000;

		// (Optional) Share of the available torque, 0 to 1. Only for controllers that have it
		public double? Torque { get; set; } = null;

		// (Optional) Servo supply voltage: 5, 6 or 7.4. Only for controllers that have it; shared by all their servos
		public double? Voltage { get; set; } = null;

		// Stop driving the servo this long after it arrived, in milliseconds. 0 = always hold the position
		public int ReleaseAfterMs { get; set; } = 0;
	}


	// How a Voltage Out turns the gauge value into volts
	public enum VoltageOutputMode
	{
		Scaling,   // value / ScaleFactor + Offset
		Points     // straight lines between InputPoints / OutputPoints
	}

	public class PhidgetsVoltageOutputInst : PhidgetDevice
	{
		public VoltageOutputMode Mode { get; set; } = VoltageOutputMode.Scaling;

		// Points mode: gauge values (going up) and the volts for each, kept within Min/MaxVoltage. One channel, no SIN/COS
		public List<double> InputPoints { get; set; } = null;
		public List<double> OutputPoints { get; set; } = null;
		public double MinVoltage { get; set; } = 0;
		public double MaxVoltage { get; set; } = 10;
		// Points mode: where the editor's graph ends (it does not limit the gauge)
		public double MaxGaugeValue { get; set; } = 64;

		public PhidgetsVoltageOutputInst Clone() => (PhidgetsVoltageOutputInst)MemberwiseClone();

		// Scale the prosim input value into the output value
		public double ScaleFactor { get; set; } = 1.0;

		// Offset the value
		public double Offset { get; set; } = 0;

		// Timer interval in milliseconds
		public int Interval { get; set; } = 10;

		// Smoothing step in volts per tick, or fallback angle step in SIN/COS mode
		public double SmoothFactor { get; set; } = 0.1;

		// Enable SIN/COS output mode instead of single voltage output
		public bool UseSinCos { get; set; } = false;

		// Output amplitude for SIN/COS mode
		public double AmplitudeVolts { get; set; } = 10.0;

		// Wrap angle 0..360 for heading-style gauges
		public bool WrapDegrees360 { get; set; } = false;

		// Optional output wiring helpers
		public bool SwapSinCos { get; set; } = false;
		public bool InvertSin { get; set; } = false;
		public bool InvertCos { get; set; } = false;

		// Angle step in degrees per timer tick for SIN/COS mode
		public double SmoothAngleStep { get; set; } = 0.0;

		// Target filtering options for SIN/COS mode
		public int TargetUpdateIntervalMs { get; set; } = 50;
		public double TargetFilterAlpha { get; set; } = 0.15;
		public double DeadbandDegrees { get; set; } = 0.05;

		// Optional second output identity for COS
		public int? CosSerial { get; set; } = null;
		public int? CosHubPort { get; set; } = null;

		// Output channels for multi-channel devices
		public int SinChannel { get; set; } = 0;
		public int CosChannel { get; set; } = 0;

		// (Optional) Variable name, used instead of a ProSim ref. A Link drives the output by this name.
		public string UserVariable { get; set; } = null;
	}

	public class PhidgetsEncoderInst : PhidgetDevice
	{
		// Scale the encoder value into a prosim value
		public double ScaleFactor { get; set; }

		// Reverse the direction (Encoders only; the trim wheel's encoder uses a negative ScaleFactor)
		public bool Reversed { get; set; } = false;

		// (Optional) How many times per second the encoder reports, kept within what the device accepts (Encoders only).
		// Not set: PhidgetsEncoder.DefaultUpdateRate
		public double? UpdateRate { get; set; } = null;
	}

	public class CustomTrimWheelInst : PhidgetDevice
	{
		// Reverse the direction of the motor
		public bool Reversed { get; set; } = false;

		// Speed when dirty config. Nose up
		public double DirtyUp { get; set; }

		// Speed when dirty config. Nose down
		public double DirtyDown { get; set; }

		// Speed when clean config. Nose up
		public double CleanUp { get; set; }

		// Speed when clean config. Nose down
		public double CleanDown { get; set; }

		// Speed when Auto Pilot is on. Clean config
		public double APOnClean { get; set; }

		// Speed when Auto Pilot is on. Dirty config
		public double APOnDirty { get; set; }

		// Accelerate the trim wheel as it spins
		public bool Accelerate { get; set; } = true;

		// How quickly it accelerates, 0 (slowest) to 100. Used when Accelerate is on
		public double AccelerateLevel { get; set; } = 50;

		// Drive the motor the other way for a moment when the trim stops, so the wheel does not coast on
		public bool ReverseOnStop { get; set; } = true;

		// How long it is driven the other way, in ms (0 to 500). Used when ReverseOnStop is on
		public int ReverseOnStopMs { get; set; } = 250;

		// Range for motor speed. -1 Is full reverse, 1 is full forward. 0 is stopped. [-1, 1]
		public List<double> Range { get; set; } = new List<double> { -1.0, 1.0 };

		// Encoder for manual trim wheel position
		public PhidgetsEncoderInst Encoder { get; set; } = null;

	}

	/// <summary>What pressing a sidebar button does. (The editor's Type list has them in this order.)</summary>
	public enum ButtonType
	{
		/// <summary>On while it is held down, off when it is let go.</summary>
		Momentary,
		/// <summary>One click turns it on and it stays on; the next click turns it off.</summary>
		Toggle,
		/// <summary>Every click sends InputValue once. There is no on or off: nothing is sent when it is let go.</summary>
		SendOnce,
	}

	public class PhidgetsButtonInst : PhidgetDevice
	{
		// Name of the button
		public string Name { get; set; }

		// Momentary (default), Toggle or SendOnce
		public ButtonType Type { get; set; } = ButtonType.Momentary;

		// value to send to prosim when button is on (SendOnce: the value each click sends)
		public int InputValue { get; set; } = 1;

		// value to send to prosim when button is off (not used by SendOnce)
		public int OffInputValue { get; set; } = 0;

		// Instead of a ProSim ref (ProsimDataRef empty): the variable name of a switch Input a Link reads. While the
		// button is on, the Link works as if that switch were on (Momentary or Toggle: a switch has no value to send once).
		public string UserVariable { get; set; }
	}

	public class GeneralConfig
	{
		public string ProSimIP { get; set; }
		public string Schema { get; set; }
		// Default value used for fast blinking outputs
		public int OutputBlinkFastIntervalMs { get; set; } = 300;
		// Default value used for fast blinking outputs
		public int OutputBlinkSlowIntervalMs { get; set; } = 600;
		// Default value used for dim output state when not specified
		public double OutputDefaultDimValue { get; set; } = 0.7;
		public class VariableInst { public string Name { get; set; } }
	}
	public class CustomParkingBrakeInst
	{
		public string SwitchVariable { get; set; }
		public string RelayVariable { get; set; }

		// Toe brake value above which the parking brake will ENGAGE (given switch on).
		public int ToeBrakeThreshold { get; set; } = 700;

		// Toe brake value above which the parking brake will RELEASE (given it's set).
		public int ReleaseToeBrakeThreshold { get; set; } = 900;

		// VariableManager variable pulsed to perform the release action - same
		public string ReleaseVariable { get; set; }
		public int ReleaseDelayOnMs { get; set; } = 50;
		public int ReleaseMaxTimeOnMs { get; set; } = 1000;
	}

	/// <summary>
	/// Used only to safely read the GeneralConfig (schema version) without
	/// touching the PhidgetsHubsInstances list, which has a different YAML
	/// shape in schema 1.0 (strings) vs 2.0 (objects).
	/// </summary>
	public class ConfigSchemaCheck
	{
		public GeneralConfig GeneralConfig { get; set; } = new GeneralConfig();
	}

	/// <summary>
	/// Represents the schema 1.0 layout where hubs were simple string names.
	/// </summary>
	public class ConfigV1
	{
		public GeneralConfig GeneralConfig { get; set; } = new GeneralConfig();
		public List<string> PhidgetsHubsInstances { get; set; }
	}
}