using Phidget22;
using ProSimSDK;
using System;
using System.Diagnostics;
using System.Runtime.Remoting.Channels;
using System.Threading.Tasks;

namespace Phidgets2Prosim
{
    internal class PhidgetsDCMotor : MotorBase
    {
        // ---- ProSim refs (optional) -----------------------------------------
        public string RefTurnOn { get; set; } = string.Empty;
        public string RefCurrentPos { get; set; } = string.Empty; // if you also mirror position back
        public string RefTargetPos { get; set; } = string.Empty;  // followed via SubscribeTargetRef()
        public double CurrentVelocity { get; set; } = 0;

        private bool isPaused = false;

        // ---- Motor direction helpers ----------------------------------------
        public bool Reversed { get; set; } = false;
        public double CurrentLimit { get; set; }

        public double TargetBrakingStrength { get; set; }

        private readonly DCMotor _motor = new DCMotor();

        // The motor, plus the position-feedback voltage input when one is configured
        public override System.Collections.Generic.IEnumerable<Phidget> GetChannels()
        {
            yield return _motor;
            if (VoltageInput != null)
                foreach (var ch in VoltageInput.GetChannels()) yield return ch;
        }

        public PhidgetsDCMotor(
            int deviceSerialNumber,
            int hubPort,
            ProSimConnect connection,
            MotorTuningOptions options = null
            ) : base(options)
        {
            Connection = connection;
            Serial = deviceSerialNumber;
            HubPort = hubPort;
            Channel = 0; // default DC motor channel
            TargetBrakingStrength = 1;
            // A controller that comes back after losing power has default acceleration, current limit and braking. No remembered
            // velocity is sent (it could run it unattended): the chase loop, if it has a position sensor, starts again from 0.
            RestoreOnAttach(_motor, $"DC motor {Serial} [{HubPort}]", ConfigureMotor);
        }

        public override async Task InitializeAsync()
        {
            try
            {
                await base.InitializeAsync();

                // Open(5000) blocks until the motor attaches or times out: run it on a pool thread so the caller is not
                // held up by a motor that does not answer
                PrepareMotor();
                await OpenInBackground(_motor, 5000, ConfigureMotor);

                SendInfoLog($"DCMotor Connected: serial={Serial} hub={HubPort} ch={Channel} accel={Acceleration}");
            }
            catch (Exception ex)
            {
                SendErrorLog($"Open Fail for DC Motor {Serial}: {HubPort} ch={Channel}");
                SendErrorLog(ex.ToString());
            }
        }

        public override bool ReopenMissing(Func<int, int, bool> isBack)
        {
            bool any = VoltageInput?.ReopenMissing(isBack) ?? false;
            if (isBack(Serial, HubPort) && NeedsReopen(_motor)) { _ = ReopenMotorAsync(); any = true; }
            return any;
        }

        // Only the channel: InitializeAsync would subscribe to the voltage input a second time
        private async Task ReopenMotorAsync()
        {
            try
            {
                PrepareMotor();
                await OpenInBackground(_motor, 5000, ConfigureMotor);
                SendInfoLog($"DCMotor reconnected: serial={Serial} hub={HubPort} ch={Channel}");
            }
            catch (Exception ex)
            {
                SendErrorLog($"Open Fail for DC Motor {Serial}: {HubPort} ch={Channel}: {ex.Message}");
            }
        }

        /// <summary>Shows the motor as "opening" on the dashboard until <see cref="InitializeAsync"/> runs.</summary>
        public void MarkQueued() => SetQueued(_motor);

        private void OpenMotor()
        {
            PrepareMotor();
            _motor.Open(5000);
            ConfigureMotor();
        }

        // Addressing; set before opening
        private void PrepareMotor()
        {
            _motor.HubPort = HubPort;
            _motor.Channel = Channel;
            if (HubPort >= 0)
            {
                _motor.HubPort = HubPort;
                _motor.IsRemote = true;
            }
            _motor.DeviceSerialNumber = Serial;
        }

        // Hardware settings; applied once attached
        private void ConfigureMotor()
        {
            if (Acceleration <= 0) Acceleration = 50;
            _motor.Acceleration = Acceleration;
            _motor.CurrentLimit = (CurrentLimit > 0) ? CurrentLimit : 4;
            _motor.TargetBrakingStrength = TargetBrakingStrength;
        }

        /// <summary>The controller's limits from Phidget22, or null while it is not attached.</summary>
        public MotorLimits ReadLimits() => MotorLimits.Read(_motor);

        /// <summary>True while the motor channel is attached.</summary>
        public bool MotorAttached => IsAttached(_motor);

        /// <summary>Sets the acceleration (kept within what the controller accepts); also re-applied when it re-attaches.</summary>
        public void SetAcceleration(double acceleration)
        {
            Acceleration = acceleration;
            if (!IsAttached(_motor)) return;
            try { _motor.Acceleration = Math.Max(_motor.MinAcceleration, Math.Min(_motor.MaxAcceleration, acceleration)); }
            catch (Exception ex) { SendErrorLog($"DC motor {Serial} port {HubPort}: could not set the acceleration: {ex.Message}"); }
        }

        /// <summary>Sets the current limit in amps (kept within what the controller accepts).</summary>
        public void SetCurrentLimit(double amps)
        {
            CurrentLimit = amps;
            if (!IsAttached(_motor)) return;
            try { _motor.CurrentLimit = Math.Max(_motor.MinCurrentLimit, Math.Min(_motor.MaxCurrentLimit, amps)); }
            catch (Exception ex) { SendErrorLog($"DC motor {Serial} port {HubPort}: could not set the current limit: {ex.Message}"); }
        }

        /// <summary>Stops and closes the channel so another handle (e.g. the editor test) can open it.</summary>
        public void Disconnect()
        {
            ForgetGaveUp(_motor);   // released on purpose: not re-opened when the hub comes back
            try { if (_motor.Attached) _motor.TargetVelocity = 0; } catch { }
            try { _motor.Close(); } catch (Exception ex) { SendErrorLog("DC motor disconnect: " + ex.Message); }
            CurrentVelocity = 0;
            SendInfoLog($"DCMotor disconnected for test: serial={Serial} hub={HubPort}");
        }

        /// <summary>Re-opens the channel after <see cref="Disconnect"/>.</summary>
        public void Reconnect()
        {
            try
            {
                OpenMotor();
                SendInfoLog($"DCMotor reconnected: serial={Serial} hub={HubPort}");
            }
            catch (Exception ex) { SendErrorLog($"DC motor reconnect failed ({Serial}:{HubPort}): {ex.Message}"); }
        }

        public override void CloseForExit()
        {
            CloseSettled(_motor);
            VoltageInput?.Close();
        }

        protected override bool CanDrive => IsAttached(_motor);

        public override void ApplyVelocity(double velocity)
        {
            double v = Exiting ? 0 : velocity;   // (the trim wheel drives its motor with this directly)
            if (Reversed) v = -v;
            if (!_motor.Attached) return;

            _motor.TargetVelocity = v;
            CurrentVelocity = v;
            // Debug.WriteLine($"[ApplyVelocity] v={v:F3} (reversed={Reversed})");
        }

        // ---- Hook ProSim target ref to controller ---------------------------

        /// <summary>Subscribe to a ProSim data ref; on change, move to mapped target.</summary>
        public void SubscribeTargetRef(string refTargetName)
        {
            if (string.IsNullOrWhiteSpace(refTargetName)) return;

            DataRef dataRef = new DataRef(refTargetName, 100, Connection);
            dataRef.onDataChange += DataRef_onTargetChange;
            SendInfoLog($"Subscribed to target ref: {refTargetName}");
        }

        private async void DataRef_onTargetChange(DataRef dataRef)
        {
            try
            {
                var value = Convert.ToDouble(dataRef.value);
                Debug.WriteLine($"Target ref name:{dataRef.name} - Moving to: {dataRef.value} ");

                await OnTargetMoving(
                    movingTo: value
                );
            }
            catch (Exception ex)
            {
                // Stop motor safely
                ApplyVelocity(0);
                SendErrorLog($"DataRef_onTargetChange error: {ex}\nvalue={dataRef.value}");
            }
        }

        public void Pause(bool isPaused)
        {
            this.isPaused = isPaused;
            try
            {
                if (isPaused == true)
                {
                    _motor.TargetVelocity = 0;
                }
                else
                {
                    _motor.TargetVelocity = CurrentVelocity;
                }
            }
            catch (Exception ex)
            {
                // Not attached (or closed for a test): there is nothing to pause or resume
                SendErrorLog("DC motor pause failed: " + ex.Message);
            }
        }
    }
}