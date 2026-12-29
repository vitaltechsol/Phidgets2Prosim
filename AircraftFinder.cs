using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Phidgets2Prosim
{
    /// <summary>A PMDG aircraft that is installed on this PC.</summary>
    internal sealed class FoundAircraft
    {
        public string Name { get; set; }
        public string SdkHeader { get; set; }
    }

    /// <summary>Finds the PMDG aircraft in the Flight Simulator (2020 and 2024) community folders.</summary>
    internal static class AircraftFinder
    {
        public static List<FoundAircraft> Find() => FindIn(PackageFolders());

        internal static List<FoundAircraft> FindIn(IEnumerable<string> packageFolders)
        {
            var headers = new List<string>();
            foreach (string root in packageFolders)
                try
                {
                    foreach (string community in Directory.GetDirectories(root, "Community*"))
                        foreach (string package in Directory.GetDirectories(community, "*pmdg*"))
                        {
                            string sdk = Path.Combine(package, "Documentation", "SDK");
                            if (Directory.Exists(sdk)) headers.AddRange(Directory.GetFiles(sdk, "*_SDK.h"));
                        }
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }

            // The variants of one aircraft (737-700, -800, …) come with the same header: use the newest
            return headers.GroupBy(h => Path.GetFileName(h), StringComparer.OrdinalIgnoreCase)
                .Select(g => g.OrderByDescending(File.GetLastWriteTimeUtc).First())
                .Select(h => new FoundAircraft { Name = NameOf(h), SdkHeader = h })
                .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>A name for the aircraft an SDK header belongs to: PMDG_NG3_SDK.h -> PMDG 737.</summary>
        public static string NameOf(string sdkHeader)
        {
            string id = Regex.Replace(Path.GetFileNameWithoutExtension(sdkHeader) ?? "", "^PMDG_|_SDK$", "", RegexOptions.IgnoreCase);
            if (id.StartsWith("NG3", StringComparison.OrdinalIgnoreCase)) return "PMDG 737";
            var number = Regex.Match(id, @"\d{3}");
            return "PMDG " + (number.Success ? number.Value : id);
        }

        // Every edition keeps the path of its packages in UserCfg.opt
        private static IEnumerable<string> PackageFolders()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            foreach (string cfg in new[]
            {
                Path.Combine(local, @"Packages\Microsoft.FlightSimulator_8wekyb3d8bbwe\LocalCache\UserCfg.opt"),
                Path.Combine(local, @"Packages\Microsoft.Limitless_8wekyb3d8bbwe\LocalCache\UserCfg.opt"),
                Path.Combine(roaming, @"Microsoft Flight Simulator\UserCfg.opt"),
                Path.Combine(roaming, @"Microsoft Flight Simulator 2024\UserCfg.opt"),
            })
            {
                string path = null;
                try { if (File.Exists(cfg)) path = Regex.Match(File.ReadAllText(cfg), "InstalledPackagesPath\\s+\"([^\"]+)\"").Groups[1].Value; }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
                if (!string.IsNullOrEmpty(path) && Directory.Exists(path)) yield return path;
            }
        }
    }
}
