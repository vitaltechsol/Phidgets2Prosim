using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Phidgets2Prosim
{
    /// <summary>Something an aircraft offers to read or to send.</summary>
    internal sealed class AircraftItem
    {
        public string Ref { get; set; }
        public string Description { get; set; } = "";
        public bool IsEvent { get; set; }
        /// <summary>What its values mean, where the aircraft says so (0: OFF, 1: ON).</summary>
        public Dictionary<int, string> Labels { get; set; } = new Dictionary<int, string>();

        internal RefMatcher.Words Words;
    }

    /// <summary>
    /// The names an aircraft offers, to search in and to suggest from. A suggestion is only ever that: nothing is mapped
    /// until the user picks it.
    /// </summary>
    internal sealed class AircraftCatalog
    {
        public IReadOnlyList<AircraftItem> Items { get; }
        public PmdgSdkHeader Header { get; }

        private readonly Dictionary<string, AircraftItem> _byRef = new Dictionary<string, AircraftItem>(StringComparer.OrdinalIgnoreCase);
        private readonly RefMatcher _matcher;

        public AircraftCatalog(PmdgSdkHeader header)
        {
            Header = header;
            var items = new List<AircraftItem>();
            if (header != null)
            {
                items.AddRange(header.Fields.Select(f => new AircraftItem { Ref = f.Name, Description = f.Description, Labels = LabelsOf(f) }));
                items.AddRange(header.Events.Select(e => new AircraftItem { Ref = e.Name, Description = Regex.Replace(e.Description, @"^\d+\s*-\s*", ""), IsEvent = true }));
            }
            items.AddRange(SimItems());
            Items = items;
            foreach (var i in items) { i.Words = RefMatcher.Split(i.Ref, i.Description, true); if (!_byRef.ContainsKey(i.Ref)) _byRef[i.Ref] = i; }
            _matcher = new RefMatcher(items);
        }

        /// <summary>Loads what the profile points to. Always returns a catalog; <paramref name="problem"/> says what is missing.</summary>
        public static AircraftCatalog Load(AircraftProfile p, out string problem)
        {
            problem = null;
            PmdgSdkHeader header = null;
            if (p.Kind == AircraftKind.Pmdg)
            {
                if (string.IsNullOrWhiteSpace(p.SdkHeader) || !File.Exists(p.SdkHeader))
                    problem = "its SDK header was not found" + (string.IsNullOrWhiteSpace(p.SdkHeader) ? "" : " (" + p.SdkHeader + ")") + ". Select it on the Aircraft page.";
                else
                    try { header = PmdgSdkHeader.Load(p.SdkHeader); }
                    catch (Exception ex) { problem = p.SdkHeader + ": " + ex.Message; }
            }
            return new AircraftCatalog(header);
        }

        public AircraftItem Find(string aircraftRef) =>
            aircraftRef != null && _byRef.TryGetValue(aircraftRef.Trim(), out var i) ? i : null;

        /// <summary>Is this a name the aircraft can understand? (Names of A:, L: and K: are only known to Flight Simulator.)</summary>
        public bool IsKnown(string aircraftRef)
        {
            var r = AircraftRef.Parse(aircraftRef);
            switch (r.Kind)
            {
                case AircraftRefKind.None: return false;
                case AircraftRefKind.PmdgEvent: return Regex.IsMatch(r.Name, @"^#\d+$") || Find(r.Name)?.IsEvent == true;
                case AircraftRefKind.PmdgVariable: return Find(r.Name) != null;
                default: return r.Name.Length > 0;
            }
        }

        /// <summary>Items where every word of <paramref name="text"/> is in the name or description; names first.</summary>
        public List<AircraftItem> Query(string text, bool? events, int max)
        {
            var words = (text ?? "").Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            bool Has(string s, string w) => s.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0;
            return Items.Where(i => (events == null || i.IsEvent == events) && words.All(w => Has(i.Ref, w) || Has(i.Description, w)))
                .OrderBy(i => words.All(w => Has(i.Ref, w)) ? 0 : 1).Take(max).ToList();
        }

        /// <summary>Suggestions and search results for a reference box.</summary>
        public List<ProsimRefInfo> Choices(string text, bool events, string name, int max)
        {
            var items = new List<AircraftItem>();
            if (text.Length == 0 && name != null) items.AddRange(Suggest(name, ProsimRefCatalog.Find(name)?.Description ?? "", events, 8));
            items.AddRange(Query(text, events, max).Where(i => !items.Contains(i)));
            if (events && text.Length > 0) items.AddRange(Query(text, false, max).Where(i => i.Ref.StartsWith("A:")));   // an axis can also be written to a variable
            return items.Take(max).Select(i => new ProsimRefInfo { Name = i.Ref, Description = i.Description }).ToList();
        }

        /// <summary>The most similar names for a ProSim ref, best first.</summary>
        public List<AircraftItem> Suggest(string prosimRef, string description, bool events, int max)
        {
            var known = events ? Known(prosimRef) : null;
            var items = _matcher.Rank(RefMatcher.Split(OwnRef.Show(prosimRef), description, false), i => i.IsEvent == events, max);
            return known == null ? items : new[] { known }.Concat(items.Where(i => i != known)).Take(max).ToList();
        }

        private AircraftItem Known(string prosimRef) => Find(Pmdg737Controls.PairFor(Header, prosimRef)?.Event);

        // The known pair when aircraftRef is the event of it
        private Pmdg737Controls.Pair PairOf(string prosimRef, string aircraftRef)
        {
            var p = Pmdg737Controls.PairFor(Header, prosimRef);
            return p != null && string.Equals(p.Event, aircraftRef?.Trim(), StringComparison.OrdinalIgnoreCase) ? p : null;
        }

        /// <summary>The best match when it is good enough to offer without looking at the others, or null.</summary>
        public AircraftItem SuggestBest(string prosimRef, string description, bool events)
        {
            if (OwnRef.Is(prosimRef)) return Find(OwnRef.Show(prosimRef));   // made for another aircraft: only the same name is certain
            if (events && Known(prosimRef) is AircraftItem known) return PairOf(prosimRef, known.Ref).LookFirst ? null : known;
            var best = _matcher.Best(RefMatcher.Split(prosimRef, description, false), i => i.IsEvent == events);
            return best != null && events && !PositionsAgree(prosimRef, description, best) ? null : best;
        }

        // A switch whose positions have other numbers in the aircraft must not be mapped without a look at them
        internal bool PositionsAgree(string prosimRef, string description, AircraftItem item)
        {
            if (OwnRef.Is(prosimRef)) return true;
            if (PairOf(prosimRef, item.Ref) is Pmdg737Controls.Pair pair) return !pair.LookFirst;
            var map = NewWrite(prosimRef, description, item.Ref);
            var from = ProsimRefCatalog.ParseValueLabels(description);
            if (map.Action != WriteAction.Position || map.Values != null || from.Count < 2) return true;
            var to = item.Labels.Count > 0 ? item.Labels : StateOf(prosimRef, description)?.Labels;
            if (to == null || to.Count < 2) return from.Count == 2;
            return from.All(l => to.TryGetValue(l.Key, out string there) && Norm(there) == Norm(l.Value));
        }

        /// <summary>The variable that most likely shows the position of the control an event moves.</summary>
        public AircraftItem StateOf(string prosimRef, string description) =>
            _matcher.Rank(RefMatcher.Split(prosimRef, description, false), i => !i.IsEvent && i.Ref.IndexOf("annun", StringComparison.Ordinal) < 0, 1).FirstOrDefault();

        // Buttons whose name looks like that of a selector next to them
        private static readonly Regex PushNames = new Regex("_RESET|_(RST|STD|PUSH|BTN|BUTTON|CTR|TFC|POS|INOUT)$");

        /// <summary>The variable with the position of the switch or selector that an event moves. Null for a push button.</summary>
        public AircraftItem PositionOf(string aircraftRef)
        {
            var e = Find(aircraftRef);
            if (e == null || !e.IsEvent || PushNames.IsMatch(e.Ref) || e.Description.IndexOf("pushbutton", StringComparison.OrdinalIgnoreCase) >= 0) return null;
            bool saysSo = Regex.IsMatch(e.Ref, "_(SWITCH|SELECTOR|SEL|KNOB|LEVER)|^EVT_OH_LIGHTS") || Regex.IsMatch(e.Description, "Switch|Selector");
            return _matcher.Rank(e.Words, i => !i.IsEvent && !i.Ref.Contains(":") && i.Labels.Count > 1 && Regex.IsMatch(i.Ref, "Sw|Sel|Lever|Bar$|Control|FUEL_Aux|GNDXfr")
                                               && i.Ref.IndexOf("annun", StringComparison.Ordinal) < 0, 1, saysSo ? 0.45 : 0.6).FirstOrDefault();
        }

        /// <summary>What the values of a reference mean: its own, or the positions of the control it moves.</summary>
        public Dictionary<int, string> LabelsFor(string aircraftRef)
        {
            if (Pmdg737Controls.Find(Header, aircraftRef?.Trim()) is Pmdg737Controls.Control c) return c.Labels;
            var item = Find(aircraftRef);
            return (item == null || !item.IsEvent || item.Labels.Count > 0 ? item : PositionOf(aircraftRef))?.Labels ?? new Dictionary<int, string>();
        }

        // ── New mappings ─────────────────────────────────────────────────────────

        // Without a ProSim name the device sends the values of the aircraft itself, so there is nothing to translate
        private WriteMap NewOwnWrite(string name, string aircraftRef)
        {
            var map = new WriteMap { Ref = aircraftRef };
            var r = AircraftRef.Parse(aircraftRef);
            if (SimRouter.StartsWith(name, "system.encoders.")) map.Action = WriteAction.Wheel;
            else if (SimRouter.StartsWith(name, ProsimRefCatalog.Analog) || !r.IsEvent) map.Action = WriteAction.Position;
            else if (r.Kind == AircraftRefKind.SimEvent) map.Action = Regex.IsMatch(r.Name, "_SET|_ARM$") ? WriteAction.Position : WriteAction.Push;
            else map.Action = PositionOf(aircraftRef) != null || Pmdg737Controls.Find(Header, aircraftRef) != null ? WriteAction.Position : WriteAction.Hold;
            return map;
        }

        public ReadMap NewRead(string prosimRef, string description, string aircraftRef)
        {
            var map = new ReadMap { Ref = aircraftRef };
            if (OwnRef.Is(prosimRef)) return map;
            map.Values = MatchLabels(Find(aircraftRef)?.Labels, ProsimRefCatalog.ParseValueLabels(description));
            if (MatchRanges(Find(aircraftRef)?.Description, description, out double scale, out double offset)) { map.Scale = scale; map.Offset = offset; }
            return map;
        }

        public WriteMap NewWrite(string prosimRef, string description, string aircraftRef)
        {
            if (OwnRef.Is(prosimRef)) return NewOwnWrite(prosimRef, aircraftRef);
            if (PairOf(prosimRef, aircraftRef) is Pmdg737Controls.Pair pair)
                return new WriteMap { Ref = aircraftRef, Action = pair.Action, State = pair.State, Values = pair.Values == null ? null : new Dictionary<int, double>(pair.Values) };
            var map = new WriteMap { Ref = aircraftRef };
            var labels = ProsimRefCatalog.ParseValueLabels(description);
            if (SimRouter.StartsWith(prosimRef, "system.encoders.")) { map.Action = WriteAction.Wheel; return map; }
            if (labels.Count == 2 && labels.Values.Any(l => Regex.IsMatch(l, "push|press", RegexOptions.IgnoreCase))) { map.Action = WriteAction.Hold; return map; }
            var item = Find(aircraftRef);
            map.Values = MatchLabels(labels, item != null && item.Labels.Count > 0 ? item.Labels : StateOf(prosimRef, description)?.Labels);
            if (MatchRanges(description, item?.Description, out double scale, out double offset)) { map.Scale = scale; map.Offset = offset; }
            return map;
        }

        /// <summary>
        /// Values with the same meaning on both sides ("Stby Rud" and "STBY/RUD"). Null when there is nothing to translate:
        /// the numbers are the same, or not every label has exactly one counterpart.
        /// </summary>
        internal static Dictionary<int, double> MatchLabels(Dictionary<int, string> from, Dictionary<int, string> to)
        {
            if (from == null || to == null || from.Count < 2 || to.Count < 2) return null;
            var result = new Dictionary<int, double>();
            foreach (var f in from)
            {
                var hits = to.Where(t => Norm(t.Value) == Norm(f.Value)).ToList();
                if (hits.Count != 1) hits = to.Where(t => Regex.IsMatch(f.Value, @"\b" + Regex.Escape(t.Value) + @"$", RegexOptions.IgnoreCase)).ToList();   // "A On" -> "ON"
                if (hits.Count != 1 || result.ContainsValue(hits[0].Key)) return null;
                result[f.Key] = hits[0].Key;
            }
            return result.All(r => r.Key == r.Value) ? null : result;
        }

        /// <summary>Both sides give their range ("[0 - 255]" and "[-16383 - 16383]"): what turns one into the other.</summary>
        internal static bool MatchRanges(string from, string to, out double scale, out double offset)
        {
            scale = 1; offset = 0;
            if (!TryRange(from, out double a1, out double a2) || !TryRange(to, out double b1, out double b2)) return false;
            scale = Math.Round((b2 - b1) / (a2 - a1), 6);
            offset = Math.Round(b1 - a1 * scale, 6);
            return true;
        }

        internal static bool TryRange(string description, out double min, out double max)
        {
            min = max = 0;
            var m = Regex.Match(description ?? "", @"\[\s*(-?\d+(?:\.\d+)?)(?:\s+[a-z]+)?\s+-\s+(-?\d+(?:\.\d+)?)(?:\s+[a-z]+)?\s*\]");
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            return m.Success && double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, inv, out min)
                && double.TryParse(m.Groups[2].Value, System.Globalization.NumberStyles.Float, inv, out max) && max > min;
        }

        private static string Norm(string label)
        {
            string s = Regex.Replace(label.ToUpperInvariant(), "[^A-Z0-9]", "");
            switch (s)
            {
                case "NORM": return "NORMAL";
                case "CLOSED": return "CLOSE";
                case "ARMED": return "ARM";
                case "MANUAL": return "MAN";
                case "TKGS": return "TKGS";
                default: return s;
            }
        }

        // "0: STBY/RUD  1: OFF  2: ON", "true: ON  false: OFF", "0=OFF  1=AUTO  2=HIGH"
        internal static Dictionary<int, string> LabelsOf(PmdgField f)
        {
            var result = new Dictionary<int, string>();
            foreach (Match m in Regex.Matches(f.Description ?? "", @"(?<![\w.])(\d+|true|false)\s*[:=]\s*(.*?)(?=(?:\s|,|\.\.\.)+(?:\d+|true|false)\s*[:=]|\.\.\.|$)", RegexOptions.IgnoreCase))
            {
                string v = m.Groups[1].Value.ToLowerInvariant(), text = m.Groups[2].Value.Trim(' ', ',', ';');
                int n = v == "true" ? 1 : v == "false" ? 0 : int.TryParse(v, out int parsed) ? parsed : -1;
                if (n >= 0 && text.Length > 0 && text.Length <= 40 && !result.ContainsKey(n)) result[n] = text;
            }
            if (f.Type == "bool" && result.Count == 1)
            {
                // Only "true: valve open": the other one is simply not that
                int other = result.ContainsKey(1) ? 0 : 1;
                result[other] = "not " + result.Values.First();
            }
            if (f.Type == "bool" && result.Count == 0) { result[0] = "off"; result[1] = "on"; }
            return result;
        }

        // ── Flight Simulator ─────────────────────────────────────────────────────

        // The names most cockpits need. Any other one from the Flight Simulator SDK can be typed in.
        private static IEnumerable<AircraftItem> SimItems()
        {
            const string list = @"
A:GENERAL ENG THROTTLE LEVER POSITION:1, percent|Throttle lever 1 [0 - 100]
A:GENERAL ENG THROTTLE LEVER POSITION:2, percent|Throttle lever 2 [0 - 100]
A:SPOILERS HANDLE POSITION, percent|Speed brake lever [0 - 100]
A:SPOILERS ARMED, bool|Speed brake armed|0:off,1:on
A:FLAPS HANDLE INDEX, number|Flap lever detent
A:TRAILING EDGE FLAPS LEFT ANGLE, degrees|Flap position left
A:TRAILING EDGE FLAPS RIGHT ANGLE, degrees|Flap position right
A:ELEVATOR TRIM POSITION, degrees|Elevator (stab) trim
A:ELEVATOR TRIM INDICATOR, position|Elevator (stab) trim [-1 - 1]
A:AILERON TRIM PCT, percent|Aileron trim
A:RUDDER TRIM PCT, percent|Rudder trim
A:GEAR HANDLE POSITION, bool|Gear lever|0:up,1:down
A:GEAR LEFT POSITION, percent|Left gear [0 up - 100 down]
A:GEAR CENTER POSITION, percent|Nose gear [0 up - 100 down]
A:GEAR RIGHT POSITION, percent|Right gear [0 up - 100 down]
A:BRAKE PARKING POSITION, bool|Parking brake|0:off,1:on
A:BRAKE LEFT POSITION, percent|Left toe brake [0 - 100]
A:BRAKE RIGHT POSITION, percent|Right toe brake [0 - 100]
A:SIM ON GROUND, bool|Aircraft on ground|0:in the air,1:on ground
A:AIRSPEED INDICATED, knots|Indicated airspeed
A:INDICATED ALTITUDE, feet|Indicated altitude
A:VERTICAL SPEED, feet per minute|Vertical speed
A:PLANE HEADING DEGREES MAGNETIC, degrees|Heading
A:AUTOPILOT MASTER, bool|Autopilot engaged|0:off,1:on
A:AUTOPILOT FLIGHT DIRECTOR ACTIVE, bool|Flight director|0:off,1:on
A:AUTOPILOT HEADING LOCK, bool|Heading mode|0:off,1:on
A:AUTOPILOT ALTITUDE LOCK, bool|Altitude hold|0:off,1:on
A:AUTOPILOT NAV1 LOCK, bool|NAV mode|0:off,1:on
A:AUTOPILOT APPROACH HOLD, bool|Approach mode|0:off,1:on
A:AUTOTHROTTLE ACTIVE, bool|Autothrottle|0:off,1:on
A:ELECTRICAL MASTER BATTERY, bool|Battery|0:off,1:on
A:ELECTRICAL MAIN BUS VOLTAGE, volts|Main bus voltage
A:GENERAL ENG RPM:1, rpm|Engine 1 RPM
A:GENERAL ENG RPM:2, rpm|Engine 2 RPM
A:TURB ENG N1:1, percent|Engine 1 N1
A:TURB ENG N1:2, percent|Engine 2 N1
A:HYDRAULIC PRESSURE:1, psi|Hydraulic pressure 1
A:HYDRAULIC PRESSURE:2, psi|Hydraulic pressure 2
A:LIGHT LANDING, bool|Landing lights|0:off,1:on
A:LIGHT TAXI, bool|Taxi lights|0:off,1:on
A:LIGHT BEACON, bool|Beacon|0:off,1:on
A:LIGHT NAV, bool|Position lights|0:off,1:on
A:LIGHT STROBE, bool|Strobe lights|0:off,1:on
A:LIGHT PANEL, bool|Panel lights|0:off,1:on
A:STALL WARNING, bool|Stall warning|0:off,1:on
A:OVERSPEED WARNING, bool|Overspeed warning|0:off,1:on
A:FUEL TOTAL QUANTITY WEIGHT, pounds|Total fuel
K:THROTTLE1_AXIS_SET_EX1|Throttle 1 [-16383 - 16383]
K:THROTTLE2_AXIS_SET_EX1|Throttle 2 [-16383 - 16383]
K:SPOILERS_SET|Speed brake [0 - 16383]
K:SPOILERS_ARM_SET|Speed brake arm|0:off,1:on
K:FLAPS_SET|Flaps [0 - 16383]
K:FLAPS_INCR|Flaps one step down
K:FLAPS_DECR|Flaps one step up
K:GEAR_SET|Gear lever|0:up,1:down
K:PARKING_BRAKES|Parking brake: switches it over
K:PARKING_BRAKE_SET|Parking brake|0:off,1:on
K:AXIS_LEFT_BRAKE_SET|Left toe brake [-16383 - 16383]
K:AXIS_RIGHT_BRAKE_SET|Right toe brake [-16383 - 16383]
K:AXIS_ELEVATOR_SET|Elevator [-16383 - 16383]
K:AXIS_AILERONS_SET|Ailerons [-16383 - 16383]
K:AXIS_RUDDER_SET|Rudder [-16383 - 16383]
K:STEERING_SET|Nose wheel steering tiller [-16383 - 16383]
K:ELEV_TRIM_UP|Elevator (stab) trim wheel nose up
K:ELEV_TRIM_DN|Elevator (stab) trim wheel nose down
K:RUDDER_TRIM_LEFT|Rudder trim left
K:RUDDER_TRIM_RIGHT|Rudder trim right
K:AILERON_TRIM_LEFT|Aileron trim left
K:AILERON_TRIM_RIGHT|Aileron trim right
K:AP_MASTER|Autopilot: switches it over
K:AUTOPILOT_OFF|Autopilot disconnect
K:AUTO_THROTTLE_ARM|Autothrottle arm: switches it over
K:AUTO_THROTTLE_TO_GA|TOGA
K:TOGGLE_FLIGHT_DIRECTOR|Flight director: switches it over
K:HEADING_BUG_INC|Heading up
K:HEADING_BUG_DEC|Heading down
K:AP_ALT_VAR_INC|Altitude up
K:AP_ALT_VAR_DEC|Altitude down
K:AP_SPD_VAR_INC|Speed up
K:AP_SPD_VAR_DEC|Speed down
K:AP_VS_VAR_INC|Vertical speed up
K:AP_VS_VAR_DEC|Vertical speed down
K:MASTER_BATTERY_SET|Battery|0:off,1:on
K:LANDING_LIGHTS_SET|Landing lights|0:off,1:on
K:TAXI_LIGHTS_SET|Taxi lights|0:off,1:on
K:BEACON_LIGHTS_SET|Beacon|0:off,1:on
K:NAV_LIGHTS_SET|Position lights|0:off,1:on
K:STROBES_SET|Strobe lights|0:off,1:on
K:PAUSE_SET|Pause|0:off,1:on";
            foreach (string line in list.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0))
            {
                var p = line.Split('|');
                var item = new AircraftItem { Ref = p[0], Description = p[1], IsEvent = p[0].StartsWith("K:") };
                if (p.Length > 2) foreach (string kv in p[2].Split(',')) item.Labels[int.Parse(kv.Split(':')[0])] = kv.Split(':')[1];
                yield return item;
            }
        }
    }

    /// <summary>Finds the names in one naming scheme that mean the same as a name in another.</summary>
    internal sealed class RefMatcher
    {
        internal sealed class Words
        {
            public HashSet<string> Set = new HashSet<string>();     // what it is
            public HashSet<string> Extra = new HashSet<string>();   // words only the description has
            public int Side;                                        // 1 = left, captain, 1, A; 2 = right, …; 0 = none
            public string Letters = "";
            public bool Lamp, Guard;
        }

        private readonly IReadOnlyList<AircraftItem> _items;
        private readonly Dictionary<string, double> _weight = new Dictionary<string, double>();

        private readonly bool _ownRefs;   // the aircraft has references of its own (PMDG)

        public RefMatcher(IReadOnlyList<AircraftItem> items)
        {
            _items = items;
            _ownRefs = items.Any(i => !IsGeneric(i));
            // A word many names have says little
            foreach (var g in items.SelectMany(i => i.Words.Set.Concat(i.Words.Extra)).GroupBy(w => w))
                _weight[g.Key] = Math.Log(1.0 + (double)items.Count / g.Count());
        }

        private static bool IsGeneric(AircraftItem i) => i.Ref.Contains(":");

        // PMDG aircraft ignore much of what Flight Simulator has for the same control
        private double Score(Words wanted, AircraftItem i) => Score(wanted, i.Words) * (_ownRefs && IsGeneric(i) ? 0.75 : 1);

        private double Weight(string w) => _weight.TryGetValue(w, out double v) ? v : 5;

        public List<AircraftItem> Rank(Words wanted, Func<AircraftItem, bool> filter, int max, double min = 0.3) =>
            _items.Where(filter).Select(i => new { Item = i, Score = Score(wanted, i) })
                .Where(x => x.Score > min).OrderByDescending(x => x.Score).ThenBy(x => x.Item.Ref.Length).Take(max).Select(x => x.Item).ToList();

        /// <summary>The best match, or null when it could well be something else.</summary>
        public AircraftItem Best(Words wanted, Func<AircraftItem, bool> filter)
        {
            var top = Rank(wanted, filter, 6, 0.55).Where(i => !i.Words.Guard || wanted.Guard).Take(2).ToList();
            if (top.Count == 0 || !IsSure(wanted, top[0])) return null;
            // (what Flight Simulator has for the same control is no reason to doubt the reference of the aircraft itself)
            bool clear = top.Count == 1 || IsGeneric(top[1]) && !IsGeneric(top[0]) || Score(wanted, top[1]) < Score(wanted, top[0]) * 0.8;
            return clear || Explained(wanted, top[0].Words) >= 0.7 ? top[0] : null;
        }

        // Every word of the ProSim name is there and on the same side.
        // (A radio without a volume event must not get the volume of another radio.)
        private static bool IsSure(Words a, AircraftItem item)
        {
            var b = item.Words;
            if (a.Side != b.Side) return false;
            if (a.Set.Count == 0 || a.Set.Any(w => !b.Set.Contains(w) && !b.Extra.Contains(w))) return false;
            if (b.Set.Contains("mcp") && !a.Set.Contains("mcp")) return false;       // the MCP has buttons named like others
            return item.IsEvent
                ? !Regex.IsMatch(item.Ref, "^K:.*_(LEFT|RIGHT|UP|DN|INCR?|DECR?)$")   // one direction of two
                : !Regex.IsMatch(item.Ref, @"(Selector|Switch|Sw|Knob|Lever)(\[\d+\])?$");   // where a control is, not a lamp, relay or needle
        }

        // How much of the aircraft's name the ProSim name and description account for (0 to 1)
        private double Explained(Words a, Words b)
        {
            double all = b.Set.Sum(Weight);
            return all == 0 ? 0 : b.Set.Where(w => a.Set.Contains(w) || a.Extra.Contains(w)).Sum(Weight) / all;
        }

        internal double Score(Words a, Words b)
        {
            double hit = 0, all = 0;
            foreach (string w in a.Set)
            {
                all += Weight(w);
                if (b.Set.Contains(w)) hit += Weight(w);
                else if (b.Extra.Contains(w)) hit += Weight(w) * 0.8;
            }
            foreach (string w in a.Extra)
            {
                bool both = b.Set.Contains(w);
                all += Weight(w) * 0.4;
                if (both) hit += Weight(w) * 0.6;
                else if (b.Extra.Contains(w)) hit += Weight(w) * 0.3;
            }
            foreach (string w in b.Set) if (!a.Set.Contains(w) && !a.Extra.Contains(w)) all += Weight(w) * 0.5;
            double score = all == 0 ? 0 : hit / all;
            score += 0.35 * Dice(a.Letters, b.Letters);
            if (a.Side != 0 && b.Side != 0) score *= a.Side == b.Side ? 1.15 : 0.45;
            else if (a.Side != b.Side) score *= 0.9;
            if (a.Lamp != b.Lamp) score *= 0.65;
            if (b.Guard && !a.Guard) score *= 0.6;
            return score;
        }

        private static double Dice(string a, string b)
        {
            if (a.Length < 2 || b.Length < 2) return 0;
            var pairs = new Dictionary<string, int>();
            for (int i = 0; i + 1 < a.Length; i++) { string p = a.Substring(i, 2); pairs[p] = pairs.TryGetValue(p, out int n) ? n + 1 : 1; }
            int same = 0;
            for (int i = 0; i + 1 < b.Length; i++)
            {
                string p = b.Substring(i, 2);
                if (pairs.TryGetValue(p, out int n) && n > 0) { pairs[p] = n - 1; same++; }
            }
            return 2.0 * same / (a.Length + b.Length - 2);
        }

        // Where it is and what kind of control it is: true of too many to tell them apart
        private static readonly HashSet<string> Ignored = new HashSet<string>(
            ("system switches indicators gates gauge gauges analog audio encoders evt oh mip switch sw selector sel button btn knob control lever " +
             "input output capt cpt captain fo the of for with and to indicator annun position pos value on push pushed lbs true false set").Split(' '));

        private static readonly Dictionary<string, string> Same = new Dictionary<string, string>
        {
            { "lts", "light" }, { "lights", "light" }, { "lt", "light" }, { "lighting", "light" }, { "battery", "bat" }, { "batt", "bat" },
            { "engine", "eng" }, { "engines", "eng" }, { "generator", "gen" }, { "generators", "gen" }, { "press", "pressure" }, { "pres", "pressure" },
            { "ctr", "center" }, { "ctrl", "control" }, { "cntrl", "control" }, { "rwy", "runway" }, { "hyd", "hydraulic" }, { "hydraulics", "hydraulic" },
            { "ai", "antiice" }, { "anti", "antiice" }, { "ice", "antiice" }, { "antiice", "antiice" }, { "alt", "altitude" }, { "altn", "alternate" }, { "altitude", "altitude" },
            { "hdg", "heading" }, { "spd", "speed" }, { "wxr", "weather" }, { "xpndr", "transponder" }, { "xpdr", "transponder" }, { "tcas", "transponder" },
            { "temp", "temperature" }, { "ovht", "overheat" }, { "ovt", "overheat" }, { "warn", "warning" }, { "ext", "extend" }, { "extended", "extend" },
            { "trans", "transit" }, { "xfeed", "crossfeed" }, { "crossfeed", "crossfeed" }, { "stab", "stab" }, { "elev", "elevator" }, { "flap", "flaps" },
            { "ail", "aileron" }, { "rud", "rudder" }, { "stby", "standby" }, { "std", "standard" }, { "min", "minimums" }, { "mins", "minimums" },
            { "park", "parking" }, { "brk", "brake" }, { "brakes", "brake" }, { "spoilers", "speedbrake" }, { "spoiler", "speedbrake" }, { "at", "autothrottle" }, { "athr", "autothrottle" },
            { "fd", "flightdirector" }, { "ap", "autopilot" }, { "recirc", "recirculation" }, { "recall", "recall" }, { "pneumatic", "air" }, { "aircond", "air" },
            { "bleed", "bleed" }, { "isolation", "isolation" }, { "fltctrl", "flightcontrol" }, { "flt", "flight" }, { "fctl", "flight" }, { "fuelpump", "pump" },
            { "crs", "course" }, { "vspd", "vs" }, { "brt", "bright" }, { "chrono", "chrono" }, { "chr", "chrono" }, { "terr", "terrain" }, { "src", "source" },
            { "smoking", "smoking" }, { "belts", "belts" }, { "seatbelts", "belts" }, { "seatbelt", "belts" }, { "fasten", "belts" }, { "rtst", "test" }, { "ldg", "landing" },
            { "trk", "track" }, { "vol", "volume" }, { "disp", "display" }, { "dspl", "display" }, { "dsp", "display" }, { "nav", "nav" }, { "extinguisher", "ext" }, { "annunciator", "annunciator" },
        };

        private static readonly Dictionary<string, int> Sides = new Dictionary<string, int>
        {
            { "l", 1 }, { "left", 1 }, { "1", 1 }, { "capt", 1 }, { "cpt", 1 }, { "captain", 1 }, { "ca", 1 },
            { "r", 2 }, { "right", 2 }, { "2", 2 }, { "fo", 2 }, { "a", 1 }, { "b", 2 },
        };

        /// <summary>Splits a name and its description into comparable words.</summary>
        internal static Words Split(string name, string description, bool aircraft)
        {
            var w = new Words();
            name = name ?? "";
            string shortName = name.StartsWith("system.", StringComparison.OrdinalIgnoreCase) ? name.Substring(name.LastIndexOf('.') + 1) : name;
            w.Lamp = SimRouter.StartsWith(name, ProsimRefCatalog.Indicators) || name.IndexOf("annun", StringComparison.Ordinal) >= 0;
            w.Guard = name.EndsWith("_GUARD", StringComparison.OrdinalIgnoreCase);

            // PMDG numbers its arrays from 0
            var index = Regex.Match(shortName, @"\[(\d+)\]$");
            if (index.Success)
            {
                int n = int.Parse(index.Groups[1].Value) + 1;
                shortName = shortName.Substring(0, index.Index);
                if (n <= 2) w.Side = n; else w.Set.Add(n.ToString());
            }
            string plain = Regex.Replace(description ?? "", @"\[.*?\]", " ");
            plain = Regex.Replace(plain, @"(\d+|true|false)\s*[:=].*$", " ", RegexOptions.IgnoreCase);

            foreach (string t in Tokens(shortName)) Add(w, t, w.Set, true);
            foreach (string t in Tokens(plain)) Add(w, t, w.Extra, false);
            w.Extra.ExceptWith(w.Set);
            var letters = new StringBuilder();
            foreach (string t in Tokens(shortName)) if (!Ignored.Contains(t) && !Sides.ContainsKey(t)) letters.Append(Same.TryGetValue(t, out string s) ? s : t);
            w.Letters = letters.ToString();
            return w;
        }

        private static void Add(Words w, string token, HashSet<string> set, bool inName)
        {
            if (Sides.TryGetValue(token, out int side))
            {
                if (token == "a" && !inName) return;                       // the article
                if (w.Side == 0) w.Side = side;
                else if (inName && char.IsDigit(token[0])) set.Add(token);  // ACP_FO_REC_VHF1: the 1 is another one
                return;
            }
            if (Ignored.Contains(token)) return;
            set.Add(Same.TryGetValue(token, out string s) ? s : token);
        }

        private static IEnumerable<string> Tokens(string text)
        {
            text = Regex.Replace(text, @"F/O", "FO", RegexOptions.IgnoreCase);
            text = Regex.Replace(text, @"^[SIBAGE]_|^EVT_|^[AKL]:", "");
            // The same thing under another name
            text = Regex.Replace(text, @"\bASP2[_ ]", "ACP_FO_");
            text = Regex.Replace(text, @"\bASP[_ ]", "ACP_CAPT_");
            text = Regex.Replace(text, @"^ACP_(\w+)_SEND$", "ACP_MIC_$1");
            text = Regex.Replace(text, @"^ACP_(\w+)_REC_LATCH$", "ACP_REC_$1");
            text = Regex.Replace(text, "^OH_APU$", "APU_START");
            text = Regex.Replace(text, @"FUEL_CUTOFF", "ENG_START_LEVER");
            text = Regex.Replace(text, @"LOWPRESS|\bLP\b", " LOW_PRESS ");
            text = text.Replace("annun", " annun ");
            text = Regex.Replace(text, "([a-z])([A-Z])", "$1 $2");          // PumpFwd
            text = Regex.Replace(text, "([A-Z])([A-Z][a-z])", "$1 $2");     // APUBleed
            text = Regex.Replace(text, "([A-Za-z]{2,})([0-9])", "$1 $2");   // GEN1 (not N1)
            return Regex.Split(text, "[^A-Za-z0-9]+").Where(t => t.Length > 0).Select(t => t.ToLowerInvariant());
        }
    }
}
