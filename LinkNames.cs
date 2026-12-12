using System;
using System.Collections.Generic;
using System.Linq;

namespace Phidgets2Prosim
{
    /// <summary>
    /// How a Link finds its two ends. An Input, Voltage In, Output or Voltage Out set to "Variable" (no ProSim ref, a
    /// variable name instead) can be picked by a Link by that name. The entry a Link resolves to is owned by the Link: the
    /// Link opens its channel, so the entry is not opened on its own.
    /// </summary>
    internal static class LinkNames
    {
        /// <summary>
        /// The variable name of an entry that has one (Inputs, Voltage In, Outputs, Voltage Out; for a Button, the switch it
        /// holds on), else null.
        /// </summary>
        public static string VariableOf(object inst)
        {
            switch (inst)
            {
                case PhidgetsInputInst i:         return i.UserVariable;
                case PhidgetsVoltageInputInst v:  return v.UserVariable;
                case PhidgetsOutputInst o:        return o.UserVariable;
                case PhidgetsVoltageOutputInst v: return v.UserVariable;
                case PhidgetsButtonInst b:        return b.UserVariable;
                default:                          return null;
            }
        }

        /// <summary>True when the entry is in "Variable" mode: a variable name and no ProSim ref.</summary>
        public static bool IsVariableMode(PhidgetDevice inst)
            => inst != null && string.IsNullOrWhiteSpace(inst.ProsimDataRef) && !string.IsNullOrWhiteSpace(VariableOf(inst));

        private static bool Matches(PhidgetDevice inst, string name)
            => IsVariableMode(inst) && string.Equals(VariableOf(inst).Trim(), name?.Trim(), StringComparison.Ordinal);

        /// <summary>Every entry a Link can read from: named Inputs (switches), then named Voltage Ins.</summary>
        public static IEnumerable<PhidgetDevice> Inputs(Config cfg)
        {
            if (cfg == null) yield break;
            foreach (var i in cfg.PhidgetsInputInstances ?? new List<PhidgetsInputInst>())
                if (IsVariableMode(i)) yield return i;
            foreach (var v in cfg.PhidgetsVoltageInputInstances ?? new List<PhidgetsVoltageInputInst>())
                if (IsVariableMode(v)) yield return v;
        }

        /// <summary>Every entry a Link can drive: named Outputs (PWM), then named single-channel Voltage Outs.</summary>
        public static IEnumerable<PhidgetDevice> Outputs(Config cfg)
        {
            if (cfg == null) yield break;
            foreach (var o in cfg.PhidgetsOutputInstances ?? new List<PhidgetsOutputInst>())
                if (IsVariableMode(o)) yield return o;
            foreach (var v in cfg.PhidgetsVoltageOutputInstances ?? new List<PhidgetsVoltageOutputInst>())
                if (IsVariableMode(v) && !v.UseSinCos) yield return v;
        }

        /// <summary>The first input named <paramref name="name"/>, or null.</summary>
        public static PhidgetDevice FindInput(Config cfg, string name)
            => string.IsNullOrWhiteSpace(name) ? null : Inputs(cfg).FirstOrDefault(i => Matches(i, name));

        /// <summary>The first output named <paramref name="name"/>, or null.</summary>
        public static PhidgetDevice FindOutput(Config cfg, string name)
            => string.IsNullOrWhiteSpace(name) ? null : Outputs(cfg).FirstOrDefault(o => Matches(o, name));

        /// <summary>The config entries some Link resolves to (compared by reference).</summary>
        public static HashSet<object> Owned(Config cfg)
        {
            var owned = new HashSet<object>();
            foreach (var l in cfg?.PhidgetsLinkInstances ?? new List<PhidgetsLinkInst>())
            {
                if (l == null) continue;
                var i = FindInput(cfg, l.Input);
                var o = FindOutput(cfg, l.Output);
                if (i != null) owned.Add(i);
                if (o != null) owned.Add(o);
            }
            return owned;
        }

        /// <summary>The switch Inputs some Link reads: a Button can hold one on while it is pressed.</summary>
        public static IEnumerable<PhidgetDevice> LinkedSwitches(Config cfg)
        {
            var owned = Owned(cfg);
            return Inputs(cfg).Where(i => i is PhidgetsInputInst && owned.Contains(i));
        }

        /// <summary>The Links that read <paramref name="input"/>.</summary>
        public static IEnumerable<PhidgetsLinkInst> LinksReading(Config cfg, PhidgetDevice input)
            => (cfg?.PhidgetsLinkInstances ?? new List<PhidgetsLinkInst>()).Where(l => l != null && input != null && FindInput(cfg, l.Input) == input);

        /// <summary>Kind of the entry, as shown in the Link editor ("Input", "Voltage In", "Output", "Voltage Out").</summary>
        public static string KindOf(PhidgetDevice inst)
        {
            switch (inst)
            {
                case PhidgetsInputInst _:         return "Input";
                case PhidgetsVoltageInputInst _:  return "Voltage In";
                case PhidgetsOutputInst _:        return "Output";
                case PhidgetsVoltageOutputInst _: return "Voltage Out";
                default:                          return "";
            }
        }

        /// <summary>The channel an entry uses (a Voltage Out uses its SIN channel).</summary>
        public static int ChannelOf(PhidgetDevice inst) => inst is PhidgetsVoltageOutputInst v ? v.SinChannel : inst?.Channel ?? 0;

        /// <summary>"serial:port:channel" of an entry, the key Links use to tell which channels they hold.</summary>
        public static string KeyOf(PhidgetDevice inst) => inst == null ? "" : KeyOf(inst.Serial, inst.HubPort, ChannelOf(inst));

        public static string KeyOf(int serial, int hubPort, int channel) => $"{serial}:{hubPort}:{channel}";

        /// <summary>
        /// True when the entry is not opened on its own but left to the links: a link uses it (<paramref name="owned"/>,
        /// from <see cref="Owned"/>), or it is a named Voltage In / Voltage Out, which does nothing without a link. (A named
        /// Input or Output no link uses still runs: it sets / follows its variable.)
        /// </summary>
        public static bool LeftToLinks(PhidgetDevice inst, HashSet<object> owned)
            => owned.Contains(inst) || ((inst is PhidgetsVoltageInputInst || inst is PhidgetsVoltageOutputInst) && IsVariableMode(inst));
    }
}
