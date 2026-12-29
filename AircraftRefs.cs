using System;

namespace Phidgets2Prosim
{
    /// <summary>
    /// A mapping made without ProSim has no ProSim name. What the config keeps instead is the reference of the aircraft it was
    /// made for, marked with an @ ("@EVT_OH_ELEC_BATTERY_SWITCH"); with the prefix of its kind it works like any other name.
    /// </summary>
    internal static class OwnRef
    {
        public const char Mark = '@';

        public static bool Is(string name) => name != null && name.IndexOf(Mark) >= 0;

        /// <summary>The aircraft's reference in the name, or the name itself when it is a ProSim one: what the user sees.</summary>
        public static string Show(string name) => Is(name) ? name.Substring(name.IndexOf(Mark) + 1) : name;
    }

    /// <summary>What the reference boxes need to know about the aircraft in use.</summary>
    internal static class AircraftRefs
    {
        public static SimService Sim { get; set; }

        /// <summary>False: ProSim is in use, the boxes hold ProSim names.</summary>
        public static bool Active => Sim != null && !Sim.UsesProSim;

        /// <summary>What a full name is on the aircraft in use, or null.</summary>
        public static string Get(string fullName, bool writes)
        {
            var m = Sim?.Aircraft?.Find(fullName);
            return (writes ? m?.Write?.Ref : m?.Read?.Ref).NullIfEmpty();
        }
    }
}
