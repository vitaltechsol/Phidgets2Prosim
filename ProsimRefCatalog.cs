using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ProSimSDK;

namespace Phidgets2Prosim
{
    public sealed class ProsimRefInfo
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public string DataType { get; set; }
        public string DataUnit { get; set; }
        public bool CanRead { get; set; }
        public bool CanWrite { get; set; }

        public string Access => CanRead && CanWrite ? "R/W" : CanWrite ? "W" : CanRead ? "R" : "";
    }

    /// <summary>
    /// Global list of every DataRef ProSim exposes. Loaded once when ProSim connects (and cached on disk so
    /// the editor still has suggestions when ProSim is not running). Each mapping type filters it by name prefix.
    /// </summary>
    public static class ProsimRefCatalog
    {
        // Name prefixes that identify which mapping type a DataRef belongs to.
        public const string Indicators = "system.indicators.";   // Outputs
        public const string Switches   = "system.switches.";     // Inputs
        public const string Gates      = "system.gates.";        // Gates
        public const string Audio      = "system.audio.";        // Audio
        public const string Analog     = "system.analog.";       // Voltage In
        public const string Gauges     = "system.gauge.";        // Voltage Out, motor targets

        private static readonly string CachePath =
            Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "prosim_refs.cache");

        private static volatile ProsimRefInfo[] _all = new ProsimRefInfo[0];

        public static IReadOnlyList<ProsimRefInfo> All => _all;
        public static bool IsLoaded => _all.Length > 0;

        /// <summary>Reads the descriptions from a live ProSim connection (blocking: call off the UI thread).</summary>
        public static int Load(ProSimConnect connection)
        {
            var list = new List<ProsimRefInfo>();
            foreach (var d in connection.getDataRefDescriptions())
            {
                if (d == null || string.IsNullOrWhiteSpace(d.Name)) continue;
                list.Add(new ProsimRefInfo
                {
                    Name = d.Name,
                    Description = d.Description,
                    DataType = d.DataType,
                    DataUnit = d.DataUnit,
                    CanRead = d.CanRead,
                    CanWrite = d.CanWrite,
                });
            }
            _all = list.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToArray();
            SaveCache();
            return _all.Length;
        }

        /// <summary>Loads the list saved by the last successful <see cref="Load"/>; no-op if there is none.</summary>
        public static void LoadCache()
        {
            try
            {
                if (!File.Exists(CachePath)) return;
                var list = new List<ProsimRefInfo>();
                foreach (var line in File.ReadAllLines(CachePath))
                {
                    var p = line.Split('\t');
                    if (p.Length < 6 || p[0].Length == 0) continue;
                    list.Add(new ProsimRefInfo
                    {
                        Name = p[0], DataType = p[1], DataUnit = p[2],
                        CanRead = p[3] == "1", CanWrite = p[4] == "1", Description = p[5],
                    });
                }
                if (list.Count > 0 && !IsLoaded) _all = list.ToArray(); // never overwrite fresher live data
            }
            catch { /* a bad cache just means no offline suggestions */ }
        }

        private static void SaveCache()
        {
            try
            {
                File.WriteAllLines(CachePath, _all.Select(r => string.Join("\t",
                    Clean(r.Name), Clean(r.DataType), Clean(r.DataUnit),
                    r.CanRead ? "1" : "0", r.CanWrite ? "1" : "0", Clean(r.Description))));
            }
            catch { }
        }

        /// <summary>Upper bound from a description such as "Throttle input left [0 - 255]" (-> 255).</summary>
        public static bool TryParseMax(string description, out double max)
        {
            max = 0;
            if (string.IsNullOrEmpty(description)) return false;
            var m = System.Text.RegularExpressions.Regex.Match(description,
                @"\[\s*-?\d+(?:\.\d+)?\s*(?:-|–|to)\s*(-?\d+(?:\.\d+)?)\s*\]");
            return m.Success && double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out max) && max > 0;
        }

        /// <summary>Looks a ref up by full name, or by name with its category prefix omitted.</summary>
        public static ProsimRefInfo Find(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return null;
            var all = _all;
            foreach (var cand in new[] { name, Switches + name, Gates + name, Indicators + name, Analog + name, Gauges + name })
                foreach (var r in all)
                    if (string.Equals(r.Name, cand, StringComparison.OrdinalIgnoreCase)) return r;
            return BuiltIn.TryGetValue(name, out string d) ? new ProsimRefInfo { Name = name, Description = d } : null;
        }

        // The special drives use these whether or not there is a ProSim to describe them
        private static readonly Dictionary<string, string> BuiltIn = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "system.gauge.G_MIP_FLAP", "Trim wheel: flap position" },
            { "system.gates.B_PITCH_CMD", "Trim wheel: autopilot engaged" },
            { "system.gauge.G_PED_ELEV_TRIM", "Trim wheel: elevator trim position" },
            { "system.gates.B_TRIM_MOTOR_UP", "Trim wheel: trim motor turns up" },
            { "system.gates.B_TRIM_MOTOR_DOWN", "Trim wheel: trim motor turns down" },
            { "system.encoders.E_TRIM_WHEEL", "Trim wheel: turned by hand" },
            { "system.analog.A_FC_TOEBRAKE_LEFT_CAPT", "Parking brake: left toe brake [0 - 1024]" },
            { "system.analog.A_FC_TOEBRAKE_RIGHT_CAPT", "Parking brake: right toe brake [0 - 1024]" },
            { "system.switches.S_MIP_PARKING_BRAKE", "Parking brake: lever" },
            { "system.indicators.I_MIP_PARKING_BRAKE", "Parking brake: light" },
            { "system.gates.B_PARKING_BRAKE_RELEASE", "Parking brake: release" },
        };

        /// <summary>Value labels from a description such as "Flt Ctrl A [0:Off, 1:Stby Rud, 2:A On]" (-> {0:"Off", 1:"Stby Rud", 2:"A On"}).</summary>
        public static Dictionary<int, string> ParseValueLabels(string description)
        {
            var result = new Dictionary<int, string>();
            if (string.IsNullOrEmpty(description)) return result;
            var m = System.Text.RegularExpressions.Regex.Match(description, @"\[([^\[\]]*:[^\[\]]*)\]\s*$");
            if (!m.Success) m = System.Text.RegularExpressions.Regex.Match(description, @"\[([^\[\]]*:[^\[\]]*)\]");
            if (!m.Success) return result;
            foreach (var part in m.Groups[1].Value.Split(','))
            {
                var kv = System.Text.RegularExpressions.Regex.Match(part, @"^\s*(-?\d+)\s*:\s*(.+?)\s*$");
                if (kv.Success && int.TryParse(kv.Groups[1].Value, out int v)) result[v] = kv.Groups[2].Value;
            }
            return result;
        }

        private static string Clean(string s) => (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');

        /// <summary>
        /// Refs whose name starts with one of <paramref name="prefixes"/> (null or empty = all refs) and where every
        /// word of <paramref name="text"/> appears in the name or the description (case-insensitive).
        /// Ranked: name starts with the text, then name contains it, then description-only matches.
        /// </summary>
        public static List<ProsimRefInfo> Query(string text, string[] prefixes, int max)
        {
            var all = _all;
            string first = (text ?? "").Trim();
            var words = first.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            var starts = new List<ProsimRefInfo>();
            var inName = new List<ProsimRefInfo>();
            var inDesc = new List<ProsimRefInfo>();

            foreach (var r in all)
            {
                if (prefixes != null && prefixes.Length > 0)
                {
                    bool match = false;
                    foreach (var p in prefixes)
                        if (r.Name.StartsWith(p, StringComparison.OrdinalIgnoreCase)) { match = true; break; }
                    if (!match) continue;
                }

                bool allInName = true, allAnywhere = true;
                foreach (var w in words)
                {
                    bool n = r.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0;
                    bool d = !string.IsNullOrEmpty(r.Description) && r.Description.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0;
                    if (!n) allInName = false;
                    if (!n && !d) { allAnywhere = false; break; }
                }
                if (!allAnywhere) continue;

                if (first.Length > 0 && r.Name.StartsWith(first, StringComparison.OrdinalIgnoreCase)) starts.Add(r);
                else if (allInName) inName.Add(r);
                else inDesc.Add(r);
            }

            starts.AddRange(inName);
            starts.AddRange(inDesc);
            return starts.Count > max ? starts.GetRange(0, max) : starts;
        }
    }
}
