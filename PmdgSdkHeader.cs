using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Phidgets2Prosim
{
    /// <summary>A value in the data block a PMDG aircraft broadcasts (an array is one of these per element).</summary>
    internal sealed class PmdgField
    {
        public string Name { get; set; }          // "ENG_EECSwitch[0]"
        public string Type { get; set; }          // "bool", "unsigned char", "float", …
        public string Description { get; set; }   // the comment behind it in the SDK header
        public int Offset { get; set; }

        /// <summary>The value in a received data block, as a number (bool: 0 / 1).</summary>
        public double Read(byte[] data)
        {
            switch (Type)
            {
                case "bool":           return data[Offset] != 0 ? 1 : 0;
                case "unsigned char":  return data[Offset];
                case "char":           return (sbyte)data[Offset];
                case "unsigned short": return BitConverter.ToUInt16(data, Offset);
                case "short":          return BitConverter.ToInt16(data, Offset);
                case "unsigned int":   return BitConverter.ToUInt32(data, Offset);
                case "int":            return BitConverter.ToInt32(data, Offset);
                case "float":          return BitConverter.ToSingle(data, Offset);
                case "double":         return BitConverter.ToDouble(data, Offset);
                default:               return BitConverter.ToInt64(data, Offset);
            }
        }
    }

    internal sealed class PmdgEvent
    {
        public string Name { get; set; }          // "EVT_OH_LIGHTS_TAXI"
        public uint Id { get; set; }
        public string Description { get; set; }
    }

    /// <summary>
    /// Everything the app needs to know about a PMDG aircraft, read from the SDK header that is installed with it
    /// (Documentation\SDK\PMDG_…_SDK.h): the names and places of its variables, and its cockpit events. Reading the header
    /// instead of building the names in means that other PMDG aircraft, and later versions, work without changing the app.
    /// </summary>
    internal sealed class PmdgSdkHeader
    {
        public string Prefix { get; private set; }        // "PMDG_NG3"
        public string DataName { get; private set; }      // the SimConnect client data area
        public uint DataId { get; private set; }
        public uint DataDefinitionId { get; private set; }
        public int DataSize { get; private set; }
        public IReadOnlyList<PmdgField> Fields { get; private set; }
        public IReadOnlyList<PmdgEvent> Events { get; private set; }

        public static PmdgSdkHeader Load(string path) => Parse(File.ReadAllText(path));

        /// <summary>Parses the text of an SDK header. Throws <see cref="FormatException"/> when it is not one the app understands.</summary>
        public static PmdgSdkHeader Parse(string text)
        {
            text = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            var defines = ReadDefines(text);

            var nameDefine = defines.FirstOrDefault(d => Regex.IsMatch(d.Key, @"^PMDG_\w+_DATA_NAME$"));
            if (nameDefine.Key == null)
                throw new FormatException("This is not a PMDG SDK header: it has no PMDG_…_DATA_NAME.");

            var h = new PmdgSdkHeader { Prefix = nameDefine.Key.Substring(0, nameDefine.Key.Length - "_DATA_NAME".Length) };
            h.DataName = nameDefine.Value.Expression.Trim().Trim('"');
            h.DataId = Constant(defines, h.Prefix + "_DATA_ID");
            h.DataDefinitionId = Constant(defines, h.Prefix + "_DATA_DEFINITION");
            h.ReadStruct(text, defines);
            h.Events = ReadEvents(defines);
            if (h.Events.Count == 0) throw new FormatException("The SDK header defines no EVT_ events.");
            return h;
        }

        // ── #define ──────────────────────────────────────────────────────────────

        private struct Define { public string Expression; public string Comment; }

        private static Dictionary<string, Define> ReadDefines(string text)
        {
            var result = new Dictionary<string, Define>();
            foreach (Match m in Regex.Matches(text, @"^[ \t]*#[ \t]*define[ \t]+(\w+)[ \t]+([^\n]+)$", RegexOptions.Multiline))
            {
                Split(m.Groups[2].Value, out string expression, out string comment);
                if (expression.Length > 0) result[m.Groups[1].Value] = new Define { Expression = expression, Comment = comment };
            }
            return result;
        }

        private static void Split(string line, out string code, out string comment)
        {
            int at = line.IndexOf("//", StringComparison.Ordinal);
            code = (at < 0 ? line : line.Substring(0, at)).Trim();
            comment = at < 0 ? "" : Regex.Replace(line.Substring(at).TrimStart('/'), @"\s+", " ").Trim();
        }

        private static uint Constant(Dictionary<string, Define> defines, string name)
        {
            if (!defines.TryGetValue(name, out var d) || !TryEvaluate(defines, d.Expression, 0, out long v))
                throw new FormatException("The SDK header does not define " + name + ".");
            return unchecked((uint)v);
        }

        // Numbers, names of other defines, + - and parentheses: what the header uses for its IDs
        private static bool TryEvaluate(Dictionary<string, Define> defines, string expression, int depth, out long value)
        {
            value = 0;
            if (depth > 20) return false;
            var tokens = Regex.Matches(expression, @"0[xX][0-9A-Fa-f]+|\d+|[A-Za-z_]\w*|[()+\-]|\S").Cast<Match>().Select(m => m.Value).ToList();
            int pos = 0;
            return Sum(out value) && pos == tokens.Count;

            bool Sum(out long v)
            {
                if (!Term(out v)) return false;
                while (pos < tokens.Count && (tokens[pos] == "+" || tokens[pos] == "-"))
                {
                    bool minus = tokens[pos++] == "-";
                    if (!Term(out long t)) return false;
                    v = minus ? v - t : v + t;
                }
                return true;
            }

            bool Term(out long v)
            {
                v = 0;
                if (pos >= tokens.Count) return false;
                string t = tokens[pos++];
                if (t == "(") return Sum(out v) && pos < tokens.Count && tokens[pos++] == ")";
                if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                    return long.TryParse(t.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v);
                if (char.IsDigit(t[0])) return long.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out v);
                return defines.TryGetValue(t, out var d) && TryEvaluate(defines, d.Expression, depth + 1, out v);
            }
        }

        private static List<PmdgEvent> ReadEvents(Dictionary<string, Define> defines)
        {
            var list = new List<PmdgEvent>();
            foreach (var d in defines)
            {
                if (!d.Key.StartsWith("EVT_", StringComparison.Ordinal)) continue;
                // EVT_ISDU_FIRST = EVT_ISDU_DSPL_SEL and the like only mark ranges of other events
                if (Regex.IsMatch(d.Value.Expression, @"^\(?\s*EVT_\w+\s*\)?$")) continue;
                if (d.Key == "EVT_2D_PANEL_OFFSET") continue;   // a number to add, not an event
                if (!TryEvaluate(defines, d.Value.Expression, 0, out long id)) continue;
                list.Add(new PmdgEvent { Name = d.Key, Id = unchecked((uint)id), Description = d.Value.Comment });
            }
            return list;
        }

        // ── struct ───────────────────────────────────────────────────────────────

        private static readonly Dictionary<string, int> Sizes = new Dictionary<string, int>
        {
            { "bool", 1 }, { "char", 1 }, { "unsigned char", 1 }, { "short", 2 }, { "unsigned short", 2 },
            { "int", 4 }, { "unsigned int", 4 }, { "float", 4 }, { "double", 8 }, { "__int64", 8 },
        };

        private static readonly Dictionary<string, string> TypeAliases = new Dictionary<string, string>
        {
            { "BYTE", "unsigned char" }, { "WORD", "unsigned short" }, { "DWORD", "unsigned int" }, { "unsigned", "unsigned int" },
            { "long", "int" }, { "unsigned long", "unsigned int" }, { "signed char", "char" }, { "long long", "__int64" }, { "signed int", "int" },
        };

        private const int MaxElements = 32;   // longer arrays are reserved space, not cockpit values

        // Lays the struct out as the C++ compiler does: every member at a multiple of its size (or of the packing)
        private void ReadStruct(string text, Dictionary<string, Define> defines)
        {
            var start = Regex.Match(text, @"^[ \t]*struct\s+" + Regex.Escape(Prefix) + @"_Data\s*\{", RegexOptions.Multiline);
            if (!start.Success) throw new FormatException("The SDK header has no struct " + Prefix + "_Data.");

            int pack = 8;
            foreach (Match p in Regex.Matches(text.Substring(0, start.Index), @"^[ \t]*#[ \t]*pragma[ \t]+pack[ \t]*\(([^)\n]*)\)", RegexOptions.Multiline))
            {
                var n = Regex.Match(p.Groups[1].Value, @"\d+");
                pack = n.Success ? int.Parse(n.Value) : 8;
            }

            var fields = new List<PmdgField>();
            var added = new List<PmdgField>();   // by the last line that declared something: comment lines below may continue it
            int offset = 0, maxAlign = 1;
            bool closed = false;
            foreach (string line in text.Substring(start.Index + start.Length).Split('\n'))
            {
                Split(line, out string code, out string comment);
                if (code.Length == 0)
                {
                    // An indented comment right below a member continues its comment; anything else is a heading
                    int indent = line.Length - line.TrimStart().Length;
                    if (comment.Length > 0 && indent >= 8 && added.Count > 0)
                        foreach (var f in added) f.Description = (f.Description + " " + comment).Trim();
                    else added.Clear();
                    continue;
                }
                if (code.StartsWith("}")) { closed = true; break; }

                var m = Regex.Match(code, @"^((?:const\s+)?(?:unsigned\s+|signed\s+)?\w+(?:\s+(?:int|char|long|short))?)\s+(\w[^;]*);$");
                if (!m.Success) throw new FormatException("The SDK header has a line the app does not understand: " + code);
                string type = Regex.Replace(m.Groups[1].Value, @"\s+", " ").Replace("const ", "");
                if (TypeAliases.TryGetValue(type, out string alias)) type = alias;
                if (!Sizes.TryGetValue(type, out int size)) throw new FormatException("The SDK header uses a type the app does not know: " + type);

                added = new List<PmdgField>();
                foreach (string declarator in m.Groups[2].Value.Split(','))
                {
                    var v = Regex.Match(declarator, @"^\s*(\w+)\s*((?:\[[^\]]+\]\s*)*)$");
                    if (!v.Success) throw new FormatException("The SDK header has a line the app does not understand: " + code);
                    var dims = new List<int>();
                    foreach (Match d in Regex.Matches(v.Groups[2].Value, @"\[([^\]]+)\]"))
                    {
                        if (!TryEvaluate(defines, d.Groups[1].Value, 0, out long n) || n < 1 || n > 65536)
                            throw new FormatException("The SDK header has an array size the app does not understand: " + code);
                        dims.Add((int)n);
                    }
                    int count = dims.Aggregate(1, (a, b) => a * b);
                    int align = Math.Min(size, pack);
                    maxAlign = Math.Max(maxAlign, align);
                    offset = (offset + align - 1) / align * align;

                    // char arrays are display texts; long arrays are reserved space
                    string name = v.Groups[1].Value;
                    if (!(type == "char" && dims.Count > 0) && count <= MaxElements && !name.StartsWith("reserved", StringComparison.OrdinalIgnoreCase))
                        for (int i = 0; i < count; i++)
                            added.Add(new PmdgField { Name = name + Index(dims, i), Type = type, Description = comment, Offset = offset + i * size });
                    offset += count * size;
                }
                fields.AddRange(added);
            }
            if (!closed || fields.Count == 0) throw new FormatException("The struct " + Prefix + "_Data in the SDK header is empty or cut off.");
            DataSize = (offset + maxAlign - 1) / maxAlign * maxAlign;
            Fields = fields;
        }

        private static string Index(List<int> dims, int i)
        {
            string s = "";
            for (int d = dims.Count - 1; d >= 0; d--) { s = "[" + i % dims[d] + "]" + s; i /= dims[d]; }
            return s;
        }
    }
}
