using System;
using System.Collections.Generic;

namespace Phidgets2Prosim
{
    /// <summary>
    /// The marks of gauges known from real panels, as the values ProSim sends (ProSim only gives a gauge's name and its value). A new
    /// gauge scale starts with points at these, in every editor that has one (Servos, Voltage Out). Listed in the manual, under Servos.
    /// </summary>
    internal static class GaugeMarks
    {
        // By name without the "system.gauge." prefix
        private static readonly Dictionary<string, double[]> Known = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["G_PED_ELEV_TRIM"]      = new double[] { 0, 5, 10, 15, 17 },
            ["G_OH_EGT"]             = new double[] { 0, 1000, 1100 },   // APU
            ["G_OH_OUTFLOW_VALVE"]   = new double[] { 0, 50, 100 },
            ["G_OH_DUCT_PRESS_L"]    = new double[] { 0, 40, 80 },
            ["G_OH_DUCT_PRESS_R"]    = new double[] { 0, 40, 80 },
            ["G_MIP_BRAKE_PRESSURE"] = new double[] { 0, 1000, 2000, 3000, 4000 },
        };

        /// <summary>The marks of a gauge, going up; false when they are not known. The name may have its prefix or not.</summary>
        public static bool TryGet(string gauge, out double[] marks)
            => Known.TryGetValue(ProsimRefCatalog.WithoutPrefix(gauge, ProsimRefCatalog.Gauges), out marks);
    }
}
