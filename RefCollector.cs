using System;
using System.Collections.Generic;
using System.Linq;

namespace Phidgets2Prosim
{
    /// <summary>A ProSim ref the cockpit uses, and how.</summary>
    public sealed class RefUse
    {
        public string Name { get; set; }                       // full name
        public bool Reads { get; set; }                        // the aircraft drives the cockpit (lamps, gauges, relays, motors)
        public bool Writes { get; set; }                       // the cockpit drives the aircraft (switches, axes, encoders)
        public List<string> UsedBy { get; } = new List<string>();
    }

    /// <summary>
    /// Lists every ProSim ref in a config: what has to be mapped for another aircraft. Follows how
    /// <see cref="PhidgetsDeviceService"/> turns the short names of the config into full ones.
    /// </summary>
    internal static class RefCollector
    {
        public static List<RefUse> Collect(Config cfg)
        {
            var all = new Dictionary<string, RefUse>(StringComparer.OrdinalIgnoreCase);
            if (cfg == null) return new List<RefUse>();

            void Add(string prefix, string name, bool reads, bool writes, string usedBy)
            {
                name = (name ?? "").Trim();
                if (name.Length == 0 || name == "test") return;
                if (!name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) name = prefix + name;
                if (!all.TryGetValue(name, out var u)) all[name] = u = new RefUse { Name = name };
                u.Reads |= reads;
                u.Writes |= writes;
                if (!u.UsedBy.Contains(usedBy)) u.UsedBy.Add(usedBy);
            }
            string At(PhidgetDevice d, string what) =>
                d.HubPort < 0 ? $"{what} {d.Serial}, channel {d.Channel}" : $"{what} {d.Serial}, port {d.HubPort}" + (d.Channel >= 0 ? $", channel {d.Channel}" : "");

            foreach (var i in cfg.PhidgetsOutputInstances ?? new List<PhidgetsOutputInst>())
            {
                Add(ProsimRefCatalog.Indicators, i.ProsimDataRef, true, false, At(i, "Output"));
                Add(ProsimRefCatalog.Indicators, i.ProsimDataRefOff, true, false, At(i, "Output"));
            }
            foreach (var i in cfg.PhidgetsAudioInstances ?? new List<PhidgetsAudioInst>())
            {
                Add(ProsimRefCatalog.Audio, i.ProsimDataRef, true, false, At(i, "Audio"));
                Add(ProsimRefCatalog.Audio, i.ProsimDataRefOff, true, false, At(i, "Audio"));
            }
            foreach (var i in cfg.PhidgetsGateInstances ?? new List<PhidgetsGateInst>())
            {
                Add(ProsimRefCatalog.Gates, i.ProsimDataRef, true, false, At(i, "Gate"));
                Add(ProsimRefCatalog.Gates, i.ProsimDataRef2, true, false, At(i, "Gate"));
                Add(ProsimRefCatalog.Gates, i.ProsimDataRefOff, true, false, At(i, "Gate"));
            }
            foreach (var i in cfg.PhidgetsVoltageOutputInstances ?? new List<PhidgetsVoltageOutputInst>())
                Add(ProsimRefCatalog.Gauges, i.ProsimDataRef, true, false, At(i, "Voltage output"));
            foreach (var i in cfg.PhidgetsInputInstances ?? new List<PhidgetsInputInst>())
                Add(ProsimRefCatalog.Switches, i.ProsimDataRef, false, true, At(i, "Input"));
            foreach (var i in cfg.PhidgetsMultiInputInstances ?? new List<PhidgetsMultiInputInst>())
                Add(ProsimRefCatalog.Switches, i.ProsimDataRef, false, true, i.HubPort < 0 ? $"Multi input {i.Serial}" : $"Multi input {i.Serial}, port {i.HubPort}");
            foreach (var i in cfg.PhidgetsVoltageInputInstances ?? new List<PhidgetsVoltageInputInst>())
            {
                Add(ProsimRefCatalog.Analog, i.ProsimDataRef, false, true, At(i, "Voltage input"));
                Add(ProsimRefCatalog.Switches, i.ProsimDataRefOnOff, false, true, At(i, "Voltage input"));
            }
            foreach (var i in cfg.PhidgetsEncoderInstances ?? new List<PhidgetsEncoderInst>())
                Add(Encoders, i.ProsimDataRef, false, true, At(i, "Encoder"));
            foreach (var i in cfg.PhidgetsButtonInstances ?? new List<PhidgetsButtonInst>())
                if (!string.IsNullOrWhiteSpace(i.ProsimDataRef) && i.ProsimDataRef != "test")
                    Add("", PhidgetsButton.FullRef(i.ProsimDataRef), false, true, "Shortcut " + i.Name);

            // Motors and special drives keep full names
            foreach (var i in cfg.PhidgetsBLDCMotorInstances ?? new List<PhidgetsBLDCMotorInst>())
                foreach (string r in new[] { i.RefTurnOn, i.RefTurnOn2, i.RefCurrentPos, i.RefTargetPos })
                    Add("", r, true, false, At(i, "BLDC motor"));
            foreach (var i in cfg.PhidgetsDCMotorInstances ?? new List<PhidgetsDCMotorInst>())
                Add("", i.RefTargetPos, true, false, At(i, "DC motor"));
            var wheel = cfg.CustomTrimWheelInstance;
            if (wheel != null)
            {
                foreach (string r in new[] { "system.gauge.G_MIP_FLAP", "system.gates.B_PITCH_CMD", "system.gauge.G_PED_ELEV_TRIM", "system.gates.B_TRIM_MOTOR_UP", "system.gates.B_TRIM_MOTOR_DOWN" })
                    Add("", r, true, false, "Trim wheel");
                if (wheel.Encoder != null) Add(Encoders, "E_TRIM_WHEEL", false, true, "Trim wheel");
            }
            if (cfg.CustomParkingBrakeInstance != null)
                foreach (string r in Custom_ParkingBrake.Refs) Add("", r, true, false, "Parking brake");

            return all.Values.OrderBy(u => u.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        private const string Encoders = "system.encoders.";
    }
}
