using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using YamlDotNet.Serialization;

namespace Phidgets2Prosim
{
    public enum AircraftKind
    {
        /// <summary>A PMDG aircraft: its own variables and events (from its SDK header), plus those of Flight Simulator.</summary>
        Pmdg,
        /// <summary>Any other aircraft: Flight Simulator variables (A: and L:) and events (K:).</summary>
        Msfs,
    }

    /// <summary>What a cockpit control does to the aircraft when it moves.</summary>
    public enum WriteAction
    {
        /// <summary>Sends the position (0, 1, 2, …): switches, selectors, knobs with a value.</summary>
        Position,
        /// <summary>Holds the button in the aircraft for as long as the one in the cockpit is held.</summary>
        Hold,
        /// <summary>One click each time the cockpit button is pressed.</summary>
        Push,
        /// <summary>Clicks only when the aircraft is not already in the wanted position (needs <see cref="WriteMap.State"/>).</summary>
        Toggle,
        /// <summary>Turns the knob: one click up or down per step (encoders).</summary>
        Wheel,
    }

    public enum ReadMode
    {
        Value,
        /// <summary>1 while the variable goes up, 0 otherwise.</summary>
        Rising,
        /// <summary>1 while the variable goes down, 0 otherwise.</summary>
        Falling,
    }

    /// <summary>Aircraft to cockpit: which variable a ProSim ref follows.</summary>
    public class ReadMap
    {
        public string Ref { get; set; }
        public ReadMode Mode { get; set; } = ReadMode.Value;
        /// <summary>Aircraft value -> ProSim value. Values that are not listed use Scale and Offset.</summary>
        public Dictionary<int, double> Values { get; set; }
        public double Scale { get; set; } = 1;
        public double Offset { get; set; } = 0;
    }

    /// <summary>Cockpit to aircraft: what is sent when a ProSim ref is written.</summary>
    public class WriteMap
    {
        public string Ref { get; set; }
        /// <summary>Wheel only: the event for the other direction (Flight Simulator has one event for each).</summary>
        public string RefDown { get; set; }
        public WriteAction Action { get; set; } = WriteAction.Position;
        /// <summary>Toggle only: the variable that says which position the aircraft is in.</summary>
        public string State { get; set; }
        /// <summary>ProSim value -> aircraft value. Values that are not listed use Scale and Offset.</summary>
        public Dictionary<int, double> Values { get; set; }
        public double Scale { get; set; } = 1;
        public double Offset { get; set; } = 0;
    }

    /// <summary>What one ProSim ref is on another aircraft.</summary>
    public class RefMapping
    {
        /// <summary>Full ProSim name, e.g. system.switches.S_OH_APU.</summary>
        public string ProsimRef { get; set; }
        /// <summary>The aircraft has nothing like it: not listed as missing.</summary>
        public bool Ignore { get; set; }
        public ReadMap Read { get; set; }
        public WriteMap Write { get; set; }
    }

    /// <summary>
    /// An aircraft other than ProSim: where its names come from, and what each ProSim ref of the cockpit is on it. The
    /// hardware (config.yaml) is the same for every aircraft.
    /// </summary>
    public class AircraftProfile
    {
        public string Name { get; set; }
        public AircraftKind Kind { get; set; } = AircraftKind.Pmdg;
        /// <summary>PMDG: the SDK header installed with the aircraft.</summary>
        public string SdkHeader { get; set; }
        public List<RefMapping> Mappings { get; set; } = new List<RefMapping>();

        internal string File;   // the file it was loaded from (a field: not written)

        public RefMapping Find(string prosimRef) =>
            Mappings?.FirstOrDefault(m => string.Equals(m?.ProsimRef, prosimRef, StringComparison.OrdinalIgnoreCase));

        /// <summary>The mapping of <paramref name="prosimRef"/>, added when there is none.</summary>
        public RefMapping GetOrAdd(string prosimRef)
        {
            var m = Find(prosimRef);
            if (m != null) return m;
            if (Mappings == null) Mappings = new List<RefMapping>();
            m = new RefMapping { ProsimRef = prosimRef };
            Mappings.Add(m);
            return m;
        }

        /// <summary>Does the user still have to pick something for this ref?</summary>
        public bool NeedsMapping(RefUse use)
        {
            var m = Find(use.Name);
            if (m == null) return true;
            if (m.Ignore) return false;
            // A ref the cockpit writes gives what was written to whoever reads it, so only the writing side has to be set
            return string.IsNullOrWhiteSpace(use.Writes ? m.Write?.Ref : m.Read?.Ref);
        }
    }

    /// <summary>
    /// The aircraft files: one YAML file per aircraft in the "aircraft" folder next to config.yaml. They only hold ProSim
    /// names and aircraft names, no hardware, so a file can be copied to another cockpit.
    /// </summary>
    internal class AircraftStore
    {
        private readonly string _folder;

        public event Action<string> ErrorLog;

        public AircraftStore(string folder = "aircraft") { _folder = folder; }

        public List<AircraftProfile> LoadAll()
        {
            var list = new List<AircraftProfile>();
            if (!Directory.Exists(_folder)) return list;
            foreach (string file in Directory.GetFiles(_folder, "*.yaml").OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var p = new DeserializerBuilder().IgnoreUnmatchedProperties().Build().Deserialize<AircraftProfile>(File.ReadAllText(file));
                    if (p == null) continue;   // an empty file
                    if (string.IsNullOrWhiteSpace(p.Name)) p.Name = Path.GetFileNameWithoutExtension(file);
                    if (p.Mappings == null) p.Mappings = new List<RefMapping>();
                    p.Mappings.RemoveAll(m => string.IsNullOrWhiteSpace(m?.ProsimRef));
                    if (list.Any(x => SameName(x.Name, p.Name)))
                    {
                        ErrorLog?.Invoke($"{file}: there is already an aircraft named '{p.Name}'; this file is not used.");
                        continue;
                    }
                    p.File = file;
                    list.Add(p);
                }
                catch (Exception ex) { ErrorLog?.Invoke($"Could not read {file}: {ex.Message}"); }   // left as it is
            }
            return list;
        }

        public static bool SameName(string a, string b) => string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);

        public static string ToYaml(AircraftProfile p)
        {
            var sorted = new AircraftProfile
            {
                Name = p.Name, Kind = p.Kind, SdkHeader = p.SdkHeader,
                Mappings = p.Mappings.OrderBy(m => m.ProsimRef, StringComparer.OrdinalIgnoreCase).ToList(),
            };
            var tree = (Dictionary<string, object>)ConfigYaml.ToTree(sorted, omitDefaults: true);
            tree["Kind"] = p.Kind.ToString();   // written even when it is the default: the file says what it is
            return new SerializerBuilder().Build().Serialize(tree);
        }

        /// <summary>An independent copy (of a profile or one of its mappings).</summary>
        public static T Clone<T>(T source)
        {
            string yaml = new SerializerBuilder().Build().Serialize(source);
            return new DeserializerBuilder().IgnoreUnmatchedProperties().Build().Deserialize<T>(yaml);
        }

        /// <summary>Writes the aircraft's file. Throws when that fails, so the caller can say so.</summary>
        public void Save(AircraftProfile p)
        {
            Directory.CreateDirectory(_folder);
            if (p.File == null) p.File = FreeFile(p.Name);
            // Through a temporary file: a crash while writing must not cost the user the mappings
            string temp = p.File + ".tmp";
            File.WriteAllText(temp, ToYaml(p), new UTF8Encoding(false));
            if (File.Exists(p.File)) File.Replace(temp, p.File, null);
            else File.Move(temp, p.File);
        }

        /// <summary>Takes the aircraft off the list. Its file is kept as .removed, so the mappings are not lost.</summary>
        public void Remove(AircraftProfile p)
        {
            if (p.File == null || !File.Exists(p.File)) return;
            string kept = p.File + ".removed";
            for (int i = 2; File.Exists(kept); i++) kept = p.File + "." + i + ".removed";
            File.Move(p.File, kept);
            p.File = null;
        }

        private string FreeFile(string name)
        {
            string safe = new string((name ?? "").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray()).Trim(' ', '.');
            if (safe.Length == 0) safe = "aircraft";
            string file = Path.Combine(_folder, safe + ".yaml");
            for (int i = 2; File.Exists(file); i++) file = Path.Combine(_folder, safe + " " + i + ".yaml");
            return file;
        }
    }
}
