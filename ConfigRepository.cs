using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Forms;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Phidgets2Prosim
{
    /// <summary>
    /// Single-responsibility YAML I/O for config.yaml.
    /// No UI dependencies — returns data, raises events, never shows dialogs.
    /// </summary>
    internal class ConfigRepository
    {
        private const string ConfigFile = "config.yaml";
        private const string BackupFile = "config.yaml.v1.bak";

        public event Action<string> InfoLog;
        public event Action<string> ErrorLog;

        // ── Core load / save ─────────────────────────────────────────────────────

        /// <summary>
        /// First run: creates a blank config.yaml (current schema, default ProSim IP) so every editor can save into it.
        /// Does nothing when the file already exists.
        /// </summary>
        public void EnsureExists()
        {
            try
            {
                if (File.Exists(ConfigFile)) return;
                File.WriteAllText(ConfigFile,
                    "GeneralConfig:" + Environment.NewLine +
                    "  ProSimIP: 127.0.0.1" + Environment.NewLine +
                    "  Schema: 2.0" + Environment.NewLine,
                    new UTF8Encoding(false));
                RaiseInfo("No config.yaml found - created a blank one.");
            }
            catch (Exception ex)
            {
                RaiseError("Could not create config.yaml: " + ex.Message);
            }
        }

        /// <summary>When config.yaml was last written (MinValue when it does not exist): lets callers cache a loaded config.</summary>
        public DateTime LastWriteUtc => File.Exists(ConfigFile) ? File.GetLastWriteTimeUtc(ConfigFile) : DateTime.MinValue;

        /// <summary>Deserialises config.yaml. Returns null when the file does not exist.</summary>
        public Config Load()
        {
            if (!File.Exists(ConfigFile)) return null;
            try
            {
                string yaml = File.ReadAllText(ConfigFile);
                var d = new DeserializerBuilder().IgnoreUnmatchedProperties().Build();
                return d.Deserialize<Config>(yaml);
            }
            catch (Exception ex)
            {
                RaiseError("Error reading config.yaml: " + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// Saves <paramref name="cfg"/>. Only the list entries that changed are edited in place (everything else in the
        /// file, comments included, is untouched). Falls back to rewriting the whole file when that is not possible.
        /// Nulls and values equal to the class defaults are omitted from written entries.
        /// </summary>
        public void Save(Config cfg)
        {
            try
            {
                string output = null;
                bool bom = false;
                if (File.Exists(ConfigFile))
                {
                    var raw = File.ReadAllBytes(ConfigFile);
                    bom = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF;
                    string text = File.ReadAllText(ConfigFile);
                    var orig = Load();
                    if (orig != null && ConfigYaml.TrySplice(text, orig, cfg, out string spliced) && ConfigYaml.Verify(spliced, cfg))
                        output = spliced;
                    else
                        RaiseInfo("Config rewritten in full (entry-level update was not possible).");

                    if (output == text) return; // nothing changed
                }
                File.WriteAllText(ConfigFile, output ?? ConfigYaml.FullDocument(cfg), new UTF8Encoding(bom));
            }
            catch (Exception ex)
            {
                RaiseError("Error writing config.yaml: " + ex.Message);
            }
        }

        // ── ProSim IP ────────────────────────────────────────────────────────────

        public string LoadProSimIP()
        {
            var cfg = Load();
            return cfg?.GeneralConfig?.ProSimIP ?? string.Empty;
        }

        public void SaveProSimIP(string ip)
        {
            if (SaveGeneral("ProSimIP", ip)) RaiseInfo("ProSim IP saved: " + ip);
        }

        // ── Flight Simulator on another PC ───────────────────────────────────────

        public SimConnectAddress LoadMsfsAddress()
        {
            var g = Load()?.GeneralConfig;
            return new SimConnectAddress(g?.MsfsIP, g?.MsfsPort ?? SimConnectAddress.DefaultPort);
        }

        public void SaveMsfsAddress(SimConnectAddress a)
        {
            if (SaveGeneral("MsfsIP", YamlScalar(a.Host)) && SaveGeneral("MsfsPort", a.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)))
                RaiseInfo("Flight Simulator address saved: " + a);
        }

        // ── Aircraft ─────────────────────────────────────────────────────────────

        /// <summary>The name of the aircraft in use; empty for ProSim.</summary>
        public string LoadAircraft() => Load()?.GeneralConfig?.Aircraft ?? string.Empty;

        public bool SaveAircraft(string name) => SaveGeneral("Aircraft", YamlScalar(name));

        // Sets one key of GeneralConfig in place: the rest of the file, comments included, is not touched
        private bool SaveGeneral(string key, string yamlValue)
        {
            if (!File.Exists(ConfigFile)) return false;
            try
            {
                var lines = File.ReadAllLines(ConfigFile);
                var sb = new StringBuilder();
                bool found = false;
                foreach (var line in lines)
                {
                    if (line.TrimStart().StartsWith(key + ":"))
                    {
                        sb.AppendLine("  " + key + ": " + yamlValue);
                        found = true;
                    }
                    else
                    {
                        sb.AppendLine(line);
                    }
                }
                string text = sb.ToString();
                if (!found)
                {
                    // Put the key inside GeneralConfig (appending at the end of the file landed it under whatever section came last)
                    var rx = new System.Text.RegularExpressions.Regex(@"^GeneralConfig:[ \t]*\r?\n", System.Text.RegularExpressions.RegexOptions.Multiline);
                    text = rx.IsMatch(text)
                        ? rx.Replace(text, m => m.Value + "  " + key + ": " + yamlValue + Environment.NewLine, 1)
                        : "GeneralConfig:" + Environment.NewLine + "  " + key + ": " + yamlValue + Environment.NewLine + Environment.NewLine + text;
                }
                File.WriteAllText(ConfigFile, text);
                return true;
            }
            catch (Exception ex)
            {
                RaiseError("Error saving " + key + ": " + ex.Message);
                return false;
            }
        }

        // ── Hub section ──────────────────────────────────────────────────────────

        public List<PhidgetsHubInst> LoadHubs()
        {
            var cfg = Load();
            return cfg?.PhidgetsHubsInstances ?? new List<PhidgetsHubInst>();
        }

        /// <summary>
        /// Replaces the PhidgetsHubsInstances YAML section in-place,
        /// preserving all other keys exactly as-is.
        /// </summary>
        public void SaveHubs(List<PhidgetsHubInst> hubs)
        {
            if (!File.Exists(ConfigFile)) return;
            try
            {
                string content = File.ReadAllText(ConfigFile);
                var newBlock = BuildHubsBlock(hubs);

                var lines = content.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
                var result = new StringBuilder();
                bool inHubs = false, written = false;

                foreach (var line in lines)
                {
                    string t = line.TrimStart();
                    if (t.StartsWith("PhidgetsHubsInstances:"))
                    {
                        inHubs = true;
                        result.Append(newBlock);
                        written = true;
                        continue;
                    }
                    if (inHubs)
                    {
                        if (string.IsNullOrWhiteSpace(line) || line.StartsWith(" ") || line.StartsWith("\t"))
                            continue;
                        inHubs = false;
                    }
                    result.AppendLine(line);
                }
                if (!written) result.Append(newBlock);
                File.WriteAllText(ConfigFile, result.ToString().TrimEnd() + Environment.NewLine);
                RaiseInfo("Hubs config saved.");
            }
            catch (Exception ex)
            {
                RaiseError("Error saving hubs: " + ex.Message);
            }
        }

        // ── Schema migration ─────────────────────────────────────────────────────

        /// <summary>
        /// Checks whether config.yaml is schema 1.0 and, if so, asks the caller
        /// to provide the migrated hub list.
        /// Returns true when the file is at schema 2.0 (or doesn't exist).
        /// </summary>
        public bool CheckAndMigrate(Func<List<PhidgetsHubInst>, List<PhidgetsHubInst>> migrationHubsProvider)
        {
            if (!File.Exists(ConfigFile)) return true;
            try
            {
                string yaml = File.ReadAllText(ConfigFile);
                var md = new DeserializerBuilder().IgnoreUnmatchedProperties().Build();
                var sc = md.Deserialize<ConfigSchemaCheck>(yaml);
                string schema = sc?.GeneralConfig?.Schema;
                if (string.IsNullOrWhiteSpace(schema))
                {
                    // No Schema line: only a real v1 file (hubs written as plain names) needs migrating. A file whose hubs are
                    // already objects is v2 and must not be rejected.
                    try { md.Deserialize<Config>(yaml); return true; }
                    catch { schema = "1.0"; }
                }
                if (schema != "1.0") return true;

                RaiseInfo("Config schema 1.0 detected – migrating to 2.0...");
                var cv1 = md.Deserialize<ConfigV1>(yaml);

                var stubs = new List<PhidgetsHubInst>();
                if (cv1?.PhidgetsHubsInstances != null)
                    foreach (var name in cv1.PhidgetsHubsInstances)
                        if (!string.IsNullOrWhiteSpace(name))
                            stubs.Add(new PhidgetsHubInst { Name = name, Serial = 0, Enabled = true });

                var migratedHubs = migrationHubsProvider(stubs);
                if (migratedHubs != null)
                {
                    UpgradeToV2(yaml, cv1, migratedHubs);
                    RaiseInfo("Config migrated to schema 2.0.");
                    return true;
                }

                RaiseInfo("Hub migration cancelled.");
                return false;
            }
            catch (Exception ex)
            {
                RaiseError("Error checking config schema: " + ex.Message);
                return false;
            }
        }

        public void UpgradeToV2(string originalYaml, ConfigV1 configV1, List<PhidgetsHubInst> hubs)
        {
            try
            {
                File.WriteAllText(BackupFile, originalYaml);
                var newBlock = BuildHubsBlock(hubs);
                var lines = originalYaml.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
                var result = new StringBuilder();
                bool inHubs = false, written = false;

                foreach (var line in lines)
                {
                    string t = line.TrimStart();
                    if (t.StartsWith("Schema:"))
                    {
                        result.AppendLine(line.Substring(0, line.IndexOf("Schema:")) + "Schema: 2.0");
                        continue;
                    }
                    if (t.StartsWith("PhidgetsHubsInstances:"))
                    {
                        inHubs = true;
                        result.Append(newBlock);
                        written = true;
                        continue;
                    }
                    if (inHubs)
                    {
                        if (string.IsNullOrWhiteSpace(line) || line.StartsWith(" ") || line.StartsWith("\t"))
                            continue;
                        inHubs = false;
                    }
                    if (!inHubs) result.AppendLine(line);
                }
                if (!written) result.Append(newBlock);
                File.WriteAllText(ConfigFile, result.ToString().TrimEnd() + Environment.NewLine);
                RaiseInfo("config.yaml upgraded to schema 2.0. Backup saved as config.yaml.v1.bak");
            }
            catch (Exception ex)
            {
                RaiseError("Error upgrading config to schema 2.0: " + ex.Message);
            }
        }

        // ── Helpers ──────────────────────────────────────────────────────────────

        /// <summary>
        /// Writes a text value so it reads back unchanged: plain when that is safe, otherwise double-quoted
        /// (names such as "MIP #1", "OH: panel" or "- x" would otherwise be truncated or break the file).
        /// </summary>
        private static string YamlScalar(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            bool plainSafe = value == value.Trim()
                && System.Text.RegularExpressions.Regex.IsMatch(value, @"^[A-Za-z0-9_][A-Za-z0-9_ .()/+\-]*$")
                && !System.Text.RegularExpressions.Regex.IsMatch(value, @"^(true|false|yes|no|null|on|off|~)$",
                                                                  System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (plainSafe) return value;
            return "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        private static string BuildHubsBlock(List<PhidgetsHubInst> hubs)
        {
            var sb = new StringBuilder();
            sb.AppendLine("PhidgetsHubsInstances:");
            foreach (var h in hubs)
            {
                sb.AppendLine("   - Name: "    + YamlScalar(h.Name));
                sb.AppendLine("     Serial: "  + h.Serial);
                sb.AppendLine("     Enabled: " + h.Enabled.ToString().ToLower());
            }
            return sb.ToString();
        }

        private void RaiseInfo(string msg)  => InfoLog?.Invoke(msg);
        private void RaiseError(string msg) => ErrorLog?.Invoke(msg);
    }
}
