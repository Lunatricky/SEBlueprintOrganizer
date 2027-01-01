using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>
    /// Decides required vs optional from the code when the signal is clear, and leaves the rest for review.
    /// A wrong required is worse than asking: a warning that does not stop the script is not treated as required.
    /// </summary>
    public static class RecipeInfer
    {
        public const int Version = 4;

        static readonly Dictionary<string, string> TypeToImy = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "PB", "IMyProgrammableBlock" }, { "Remote", "IMyRemoteControl" }, { "Gyro", "IMyGyro" },
            { "Thruster", "IMyThrust" }, { "Warhead", "IMyWarhead" }, { "Camera", "IMyCameraBlock" },
            { "LCD", "IMyTextPanel" }, { "Cockpit", "IMyCockpit" }, { "Projector", "IMyProjector" },
            { "Welder", "IMyShipWelder" }, { "Battery", "IMyBatteryBlock" }, { "Tank", "IMyGasTank" },
            { "RadioAntenna", "IMyRadioAntenna" }, { "LaserAntenna", "IMyLaserAntenna" }, { "Beacon", "IMyBeacon" },
            { "ShipConnector", "IMyShipConnector" }, { "LandingGear", "IMyLandingGear" }, { "Turret", "IMyLargeTurretBase" },
            { "TurretControl", "IMyTurretControlBlock" }, { "Sensor", "IMySensorBlock" }, { "AIFlight", "IMyFlightMovementBlock" },
            { "AIOffensive", "IMyOffensiveCombatBlock" }, { "Merge", "IMyShipMergeBlock" }, { "Rotor", "IMyMotorStator" },
            { "Reactor", "IMyReactor" }, { "Timer", "IMyTimerBlock" }, { "Light", "IMyLightingBlock" },
            { "Door", "IMyDoor" }, { "Piston", "IMyPistonBase" }, { "Cargo", "IMyCargoContainer" },
            { "Drill", "IMyShipDrill" }, { "Grinder", "IMyShipGrinder" }, { "AirVent", "IMyAirVent" },
            { "Mass", "IMyVirtualMass" }, { "JumpDrive", "IMyJumpDrive" }, { "Wheel", "IMyMotorSuspension" },
        };

        public static void Decide(RecipeScanResult scan, IList<RecipeSourceFile> files)
        {
            if (scan == null || scan.Findings == null) return;
            var src = Join(files);
            var methods = FindMethods(files);
            var always = AlwaysRun(methods, src);
            var collected = CollectedTypes(src);
            BuildVarIndex(src);
            foreach (var f in scan.Findings)
                DecideOne(f, src, methods, always, collected);
        }

        static void DecideOne(RecipeFinding f, string src, List<Meth> methods, HashSet<string> always, HashSet<string> collected)
        {
            if (f.Kind == "customData")
            {
                DecideCustomData(f, src);
                return;
            }
            if (f.Kind == "pbTag")
            {
                Set(f, "required", "the project pbTag marks the programmable block that runs this script", f.File, f.Line);
                return;
            }
            if (f.Kind == "igc")
            {
                Set(f, "optional", "an IGC tag is a contract with other scripts; this script still runs without a listener peer", f.File, f.Line);
                return;
            }

            var needles = Needles(f);
            var hits = Hits(src, needles);
            if (hits.Count == 0 && f.Line > 0)
                hits.Add(new Hit { File = f.File, Line = f.Line, At = 0, Window = WindowAtLine(src, f.File, f.Line) });

            bool featureOnly = hits.Count > 0 && hits.All(h => FeatureGated(h, methods, always, src));
            bool stop = false, guard = false, fallback = false, warnOnly = false;
            string stopWhy = null, guardWhy = null, fallbackWhy = null, warnWhy = null;
            string stopFile = f.File; int stopLine = f.Line;
            string guardFile = f.File; int guardLine = f.Line;

            foreach (var h in hits)
            {
                var gated = FeatureGated(h, methods, always, src);
                string why; int line;
                if (StopNearby(h, src, f, methods, out why, out line))
                {
                    if (gated)
                    {
                        guard = true;
                        guardWhy = "missing it stops only an optional feature (" + why + ")";
                        guardFile = h.File; guardLine = line;
                    }
                    else
                    {
                        stop = true;
                        stopWhy = why;
                        stopFile = h.File; stopLine = line;
                    }
                }
                if (GuardNearby(h, out why, out line))
                {
                    guard = true;
                    if (guardWhy == null) { guardWhy = why; guardFile = h.File; guardLine = line; }
                }
                if (FallbackNearby(h, src, f, out why, out line))
                {
                    fallback = true;
                    fallbackWhy = why;
                    if (!guard) { guardFile = h.File; guardLine = line; }
                }
                if (WarnNearby(h, out why, out line) && !StopNearby(h, src, f, methods, out why, out line))
                {
                    warnOnly = true;
                    warnWhy = why;
                }
            }

            if (f.Kind == "tag" && (fallback || guard || TagIsPreference(src, f)))
            {
                Set(f, "optional", fallbackWhy ?? guardWhy ?? "the tag prefers one block; the script carries on with another match or without it", guardFile, guardLine);
                return;
            }
            if (!string.IsNullOrEmpty(f.NameContains))
            {
                Set(f, "optional", "a name filter picks extra blocks; the script does not stop when none match", f.File, f.Line);
                return;
            }
            string coreWhy; string coreFile; int coreLine;
            bool core = CoreMissing(f, src, methods, always, out coreWhy, out coreFile, out coreLine);
            bool actuated = ActuatedOnMainPath(f, src, methods, always);
            bool incidental = IncidentalType(f, src);

            if (featureOnly && !stop && !core)
            {
                Set(f, "optional", "used only inside an optional feature; the rest of the script carries on without it", f.File, f.Line);
                return;
            }
            if ((stop || core) && !featureOnly)
            {
                Set(f, "required", core ? coreWhy : stopWhy, core ? coreFile : stopFile, core ? coreLine : stopLine);
                return;
            }
            if (fallback && !actuated)
            {
                Set(f, "optional", fallbackWhy ?? "a missing preferred block falls back to another match", guardFile, guardLine);
                return;
            }
            if (f.Kind == "block" && OneOfSources(f, collected, src))
            {
                Set(f, "optional", "one of several alternative sources; the script can use another kind", f.File, f.Line);
                return;
            }
            if (incidental && !actuated && !stop && !core)
            {
                Set(f, "optional", "named only while classifying blocks; the script does not depend on it to run", f.File, f.Line);
                return;
            }
            // A null or count guard is normal in these scripts. It does not by itself mean the block is optional.
            if (actuated && !featureOnly)
            {
                Set(f, "review", "the main loop controls this block, but the code does not clearly stop when it is missing", f.File, f.Line);
                return;
            }
            if (warnOnly)
            {
                Set(f, "review", "the script warns when this is missing but does not clearly stop; a wrong required would fail recipe checks", f.File, f.Line);
                return;
            }
            if (guard && !actuated && !stop)
            {
                Set(f, "optional", guardWhy ?? "used only inside a guarded check, and the main loop does not control it", guardFile, guardLine);
                return;
            }
            if (f.Kind == "customData" || f.Kind == "pbTag")
            {
                Set(f, "optional", "no clear stop when this is missing", f.File, f.Line);
                return;
            }
            // Incidental findings and weakly evidenced blocks stay optional so the review list stays short.
            // Blocks the script actually looks up, with no clear carry-on, go to review.
            if (f.Confident && (f.Kind == "block" || f.Kind == "group" || f.Kind == "tag"))
            {
                Set(f, "review", "the code does not clearly stop, refuse, or carry on without this", f.File, f.Line);
                return;
            }
            Set(f, "optional", "no clear stop when this is missing", f.File, f.Line);
        }

        static void DecideCustomData(RecipeFinding f, string src)
        {
            var section = f.Section ?? "";
            bool hasDefault = false, writesBack = false, readNoDefault = false;
            foreach (Match m in Regex.Matches(src, @"\.Get\s*\(\s*[^,\n]+,\s*""([^""]+)""\s*\)\s*\.\s*To(?:String|Boolean|Double|Int32|Single)\s*\(([^)]*)\)"))
            {
                if (SectionNear(src, m.Index, section))
                {
                    if (!string.IsNullOrWhiteSpace(m.Groups[2].Value)) hasDefault = true;
                    else readNoDefault = true;
                }
            }
            if (Regex.IsMatch(src, @"\.Set\s*\(\s*[^,\n]*" + Regex.Escape(section))) writesBack = true;
            if (f.Text != null && f.Text.IndexOf('=') >= 0 && Regex.IsMatch(f.Text, @"=\S")) hasDefault = true;
            if (hasDefault || writesBack)
            {
                Set(f, "optional", "Custom Data keys have working defaults or are written back by the script", f.File, f.Line);
                return;
            }
            if (readNoDefault)
            {
                Set(f, "review", "Custom Data is read without a default the scanner could see", f.File, f.Line);
                return;
            }
            Set(f, "optional", "Custom Data with defaults is normally optional", f.File, f.Line);
        }

        static bool SectionNear(string src, int at, string section)
        {
            if (string.IsNullOrEmpty(section)) return true;
            int a = Math.Max(0, at - 80);
            var w = src.Substring(a, Math.Min(src.Length - a, 160));
            return w.IndexOf(section, StringComparison.OrdinalIgnoreCase) >= 0 || Regex.IsMatch(w, @"\b(SEC|S|OwnSec|section)\b");
        }

        static List<string> Needles(RecipeFinding f)
        {
            var n = new List<string>();
            if (!string.IsNullOrEmpty(f.Tag)) n.Add(f.Tag);
            if (!string.IsNullOrEmpty(f.Group))
            {
                n.Add(f.Group);
                if (f.Group.EndsWith(" 1")) n.Add(f.Group.Substring(0, f.Group.Length - 2));
            }
            if (!string.IsNullOrEmpty(f.Name)) n.Add(f.Name);
            if (!string.IsNullOrEmpty(f.NameContains)) n.Add(f.NameContains);
            if (!string.IsNullOrEmpty(f.Type))
            {
                n.Add(f.Type);
                string imy;
                if (TypeToImy.TryGetValue(f.Type, out imy)) n.Add(imy);
                if (f.Type == "Cockpit") { n.Add("IMyShipController"); n.Add("IMyCockpit"); }
                if (f.Type == "Remote") n.Add("IMyRemoteControl");
                if (f.Type == "LCD") { n.Add("IMyTextSurface"); n.Add("IMyTextSurfaceProvider"); }
            }
            if (!string.IsNullOrEmpty(f.Subtype)) n.Add(f.Subtype);
            return n.Where(x => !string.IsNullOrEmpty(x) && x.Length >= 2).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        static List<Hit> Hits(string src, List<string> needles)
        {
            var hits = new List<Hit>();
            if (needles.Count == 0) return hits;
            var lines = src.Split('\n');
            string file = "";
            int lineNo = 0;
            int at = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (line.StartsWith("\u0001FILE ", StringComparison.Ordinal))
                {
                    file = line.Substring(6).Trim();
                    lineNo = 0;
                    at += line.Length + 1;
                    continue;
                }
                lineNo++;
                bool hit = false;
                foreach (var n in needles)
                    if (line.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0) { hit = true; break; }
                if (hit)
                {
                int from = i;
                int to = Math.Min(lines.Length - 1, i + 6);
                var win = string.Join("\n", lines.Skip(from).Take(to - from + 1));
                    hits.Add(new Hit { File = file, Line = lineNo, At = at, Window = win, LineText = line });
                }
                at += line.Length + 1;
            }
            return hits;
        }

        static string WindowAtLine(string src, string file, int line)
        {
            var hits = Hits(src, new List<string> { " " });
            return "";
        }

        static bool StopNearby(Hit h, string src, RecipeFinding f, List<Meth> methods, out string why, out int line)
        {
            why = null; line = h.Line;
            var w = h.Window ?? "";
            var method = MethodAt(methods, h.File, h.Line);
            var scope = method != null ? method.Body : w;
            foreach (Match m in Regex.Matches(scope, @"if\s*\(([^)]*(?:==\s*null|Count\s*==\s*0|Cnt\(\)\s*==\s*0|Count\s*<\s*1)[^)]*)\)"))
            {
                var cond = m.Groups[1].Value;
                int after = m.Index + m.Length;
                var then = scope.Substring(after, Math.Min(180, scope.Length - after));
                if (!TiedTo(cond, then, f, src, scope, h)) continue;
                bool hard = Regex.IsMatch(then, @"ErrorMessage\s*\(|\bStop\s*\(|UpdateFrequency\.None|\bthrow\b|return\s+""|SetState\s*\([^)]*Stop|return\s+\w*Alert|MISSING|NO CONTROLLER|NO CAMERA");
                bool setupReturn = Regex.IsMatch(then, @"return\s*;") && method != null && IsSetupMethod(method.Name);
                bool refuse = Regex.IsMatch(then + " " + w, @"NotSetup|no group|Stopped");
                if (hard || setupReturn || refuse)
                {
                    why = hard || refuse ? "missing it stops, refuses setup, or returns an error" : "missing it returns from setup and the script does not continue";
                    return true;
                }
            }
            return false;
        }

        static Dictionary<string, HashSet<string>> VarIndex;

        static void BuildVarIndex(string src)
        {
            VarIndex = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in TypeToImy)
            {
                var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var types = new List<string> { kv.Value };
                if (kv.Key == "Remote") types.Add("IMyRemoteControl");
                if (kv.Key == "Cockpit") { types.Add("IMyCockpit"); types.Add("IMyShipController"); }
                if (kv.Key == "LCD") { types.Add("IMyTextPanel"); types.Add("IMyTextSurface"); }
                foreach (var t in types)
                {
                    foreach (Match m in Regex.Matches(src ?? "", @"List<\s*" + Regex.Escape(t) + @"\s*>\s*([A-Za-z_][A-Za-z0-9_]*)"))
                        set.Add(m.Groups[1].Value);
                    foreach (Match m in Regex.Matches(src ?? "", @"\b([A-Za-z_][A-Za-z0-9_]*)\s*=\s*new\s+List<\s*" + Regex.Escape(t) + @"\s*>"))
                        set.Add(m.Groups[1].Value);
                    foreach (Match m in Regex.Matches(src ?? "", @"\b" + Regex.Escape(t) + @"\s+([A-Za-z_][A-Za-z0-9_]*)\b"))
                        set.Add(m.Groups[1].Value);
                }
                VarIndex[kv.Key] = set;
            }
        }

        static bool VarHoldsType(string scope, string name, string type)
        {
            HashSet<string> set;
            if (VarIndex != null && VarIndex.TryGetValue(type ?? "", out set)) return set.Contains(name ?? "");
            string imy;
            if (!TypeToImy.TryGetValue(type ?? "", out imy)) imy = null;
            var types = new List<string>();
            if (imy != null) types.Add(imy);
            if (type == "Remote") types.Add("IMyRemoteControl");
            if (type == "Cockpit") { types.Add("IMyCockpit"); types.Add("IMyShipController"); }
            if (type == "LCD") { types.Add("IMyTextPanel"); types.Add("IMyTextSurface"); }
            foreach (var t in types)
            {
                if (Regex.IsMatch(scope, @"List<\s*" + Regex.Escape(t) + @"\s*>\s*" + Regex.Escape(name) + @"\b", RegexOptions.IgnoreCase)) return true;
                if (Regex.IsMatch(scope, @"\b" + Regex.Escape(t) + @"\s+" + Regex.Escape(name) + @"\b", RegexOptions.IgnoreCase)) return true;
                if (Regex.IsMatch(scope, @"\b" + Regex.Escape(name) + @"\s*=\s*[^;\n]{0,80}" + Regex.Escape(t), RegexOptions.IgnoreCase)) return true;
                if (Regex.IsMatch(scope, @"\b" + Regex.Escape(name) + @"\.Add\s*\([^;\n]{0,40}" + Regex.Escape(t), RegexOptions.IgnoreCase)) return true;
            }
            return false;
        }

        static bool IsSetupMethod(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return name == "Main" || name == "Program" || name == "Setup" || name == "Scan" || name.EndsWith("ErrorMessage") || name == "Refresh";
        }

        static bool TiedTo(string cond, string then, RecipeFinding f, string src, string scope, Hit h)
        {
            var text = (cond ?? "") + " " + (then ?? "");
            if (!string.IsNullOrEmpty(f.Tag) && text.IndexOf(f.Tag, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (!string.IsNullOrEmpty(f.Group) && text.IndexOf(f.Group, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (!string.IsNullOrEmpty(f.Name) && text.IndexOf(f.Name, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            foreach (Match id in Regex.Matches(cond ?? "", @"[A-Za-z_][A-Za-z0-9_]*"))
            {
                var name = id.Value;
                if (name == "null" || name == "Count" || name == "if") continue;
                if (!string.IsNullOrEmpty(f.Type) && VarHoldsType((src ?? "") + "\n" + (scope ?? ""), name, f.Type)) return true;
            }
            if (f.Type == "Gyro" && then != null && Regex.IsMatch(then, @"\bgyros?\b", RegexOptions.IgnoreCase) && then.IndexOf("IMy", StringComparison.Ordinal) < 0) return true;
            if (f.Type == "Thruster" && then != null && Regex.IsMatch(then, @"thrust", RegexOptions.IgnoreCase)) return true;
            if ((f.Type == "Remote" || f.Type == "Cockpit") && then != null && Regex.IsMatch(then, @"controller|remote|seat", RegexOptions.IgnoreCase)) return true;
            return false;
        }

        static bool GuardNearby(Hit h, out string why, out int line)
        {
            why = null; line = h.Line;
            var w = h.Window ?? "";
            if (Regex.IsMatch(w, @"if\s*\([^)]*!=\s*null") || Regex.IsMatch(w, @"if\s*\([^)]*Count\s*>\s*0") || Regex.IsMatch(w, @"\?\."))
            {
                why = "used only inside a guarded check; the script carries on otherwise";
                return true;
            }
            return false;
        }

        static bool FallbackNearby(Hit h, string src, RecipeFinding f, out string why, out int line)
        {
            why = null; line = h.Line;
            var w = (h.Window ?? "") + "\n" + Nearby(src, h.At, 400);
            if (Regex.IsMatch(w, @"==\s*null[\s\S]{0,200}(first|fallback|otherwise|else|Me\b|\?\?)"))
            {
                why = "a missing preferred block falls back to another match";
                return true;
            }
            if (f.Kind == "tag" && Regex.IsMatch(w, @"Contains\s*\([^)]+\)[\s\S]{0,160}(else|first|Any|fallback)"))
            {
                why = "the tag is a preference; another block is used when it is missing";
                return true;
            }
            return false;
        }

        static bool TagIsPreference(string src, RecipeFinding f)
        {
            if (string.IsNullOrEmpty(f.Tag)) return false;
            // Tag test followed later by picking any block of that type.
            int at = src.IndexOf(f.Tag, StringComparison.OrdinalIgnoreCase);
            if (at < 0)
            {
                // tag may only appear as an INI default string without brackets in code via a field
                return Regex.IsMatch(src, @"if\s*\([^)]*==\s*null[\s\S]{0,240}foreach");
            }
            var w = src.Substring(at, Math.Min(500, src.Length - at));
            return Regex.IsMatch(w, @"==\s*null") && Regex.IsMatch(w, @"foreach|First|fallback|Any");
        }

        static bool WarnNearby(Hit h, out string why, out int line)
        {
            why = null; line = h.Line;
            var w = h.Window ?? "";
            if (Regex.IsMatch(w, @"Echo\s*\([^)]*(no |missing|none|warn)", RegexOptions.IgnoreCase)
                || Regex.IsMatch(w, @"""no [^""]+""")
                || Regex.IsMatch(w, @"Warn|warning", RegexOptions.IgnoreCase))
            {
                why = "the script warns when this is missing";
                return true;
            }
            return false;
        }

        static bool CallIsGated(string body, int callAt)
        {
            int lineStart = body.LastIndexOf('\n', Math.Max(0, callAt - 1));
            if (lineStart < 0) lineStart = 0;
            var before = body.Substring(lineStart, callAt - lineStart);
            return Regex.IsMatch(before, @"\bif\s*\(");
        }

        static bool FeatureGated(Hit h, List<Meth> methods, HashSet<string> always, string src)
        {
            var m = MethodAt(methods, h.File, h.Line);
            if (m != null && !always.Contains(m.Name))
                return true;
            if (m != null && !always.Contains(m.Name) && IsFeatureMethod(m, methods, always, src))
                return true;
            var line = h.LineText ?? "";
            var win = h.Window ?? "";
            // Toggle or command gate on the same window: if (allowX) / if (enableX) / if (dock
            if (Regex.IsMatch(win, @"if\s*\(\s*[A-Za-z_][A-Za-z0-9_\.]*\s*\)") && Regex.IsMatch(win, @"if\s*\(\s*(allow|enable|use|dock|show|control)", RegexOptions.IgnoreCase))
                return true;
            if (m != null && Regex.IsMatch(m.Body ?? "", @"argument|command|case\s+""", RegexOptions.IgnoreCase) && !always.Contains(m.Name))
                return true;
            return false;
        }

        static bool IsFeatureMethod(Meth m, List<Meth> methods, HashSet<string> always, string src)
        {
            if (m == null) return false;
            if (always.Contains(m.Name)) return false;
            // Called only from a gated site or a command handler.
            int gatedCalls = 0, plainCalls = 0;
            foreach (Match call in Regex.Matches(src, @"\b" + Regex.Escape(m.Name) + @"\s*\("))
            {
                var caller = MethodAtOffset(methods, call.Index, src);
                if (caller != null && (caller.Name == m.Name)) continue;
                var around = src.Substring(Math.Max(0, call.Index - 80), Math.Min(120, src.Length - Math.Max(0, call.Index - 80)));
                if (Regex.IsMatch(around, @"if\s*\(") || (caller != null && !always.Contains(caller.Name))) gatedCalls++;
                else plainCalls++;
            }
            return plainCalls == 0 && gatedCalls > 0;
        }

        static bool OneOfSources(RecipeFinding f, HashSet<string> collected, string src)
        {
            if (string.IsNullOrEmpty(f.Type) || !string.IsNullOrEmpty(f.Tag) || !string.IsNullOrEmpty(f.Group)) return false;
            // Several types collected in the same scan, each behind its own toggle, and none of them stops the script.
            int toggled = 0;
            foreach (var t in collected)
            {
                var imy = TypeImy(t);
                if (imy == null) continue;
                if (Regex.IsMatch(src, @"if\s*\(\s*[A-Za-z_][A-Za-z0-9_]*\s*\)[^\n]{0,80}" + Regex.Escape(imy))) toggled++;
            }
            if (toggled < 2) return false;
            var self = TypeImy(f.Type) ?? f.Type;
            return Regex.IsMatch(src, @"if\s*\(\s*[A-Za-z_][A-Za-z0-9_]*\s*\)[^\n]{0,80}" + Regex.Escape(self))
                && !Regex.IsMatch(src, Regex.Escape(self) + @"[\s\S]{0,80}(ErrorMessage|Stop\s*\()");
        }

        static string TypeImy(string type)
        {
            string imy;
            return TypeToImy.TryGetValue(type ?? "", out imy) ? imy : null;
        }

        static HashSet<string> CollectedTypes(string src)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in TypeToImy)
                if (src.IndexOf(kv.Value, StringComparison.Ordinal) >= 0) set.Add(kv.Key);
            if (src.IndexOf("IMyShipController", StringComparison.Ordinal) >= 0) set.Add("Cockpit");
            return set;
        }

        static HashSet<string> AlwaysRun(List<Meth> methods, string src)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var m in methods)
                if (m.Name == "Main" || m.Name == "Program" || m.IsCtor) set.Add(m.Name);
            if (set.Count == 0)
            {
                foreach (var m in methods) set.Add(m.Name);
                return set;
            }
            for (int pass = 0; pass < 3; pass++)
            {
                foreach (var m in methods.ToList())
                {
                    if (!set.Contains(m.Name) && !m.IsCtor) continue;
                    foreach (Match c in Regex.Matches(m.Body ?? "", @"\b([A-Za-z_][A-Za-z0-9_]*)\s*\("))
                    {
                        var name = c.Groups[1].Value;
                        if (!methods.Any(x => x.Name == name)) continue;
                        if (CallIsGated(m.Body ?? "", c.Index)) continue;
                        set.Add(name);
                    }
                }
            }
            return set;
        }

        static List<Meth> FindMethods(IList<RecipeSourceFile> files)
        {
            var list = new List<Meth>();
            if (files == null) return list;
            foreach (var f in files)
            {
                var text = RecipeScanner.StripComments(f.Text ?? "");
                foreach (Match m in Regex.Matches(text, @"(?:(?:public|private|protected|internal|static|override|virtual|sealed)\s+)*(?:[\w.<>,\[\]\?]+\s+)?([A-Za-z_][A-Za-z0-9_]*)\s*\([^)]*\)\s*\{"))
                {
                    var name = m.Groups[1].Value;
                    if (name == "if" || name == "while" || name == "for" || name == "foreach" || name == "switch" || name == "using" || name == "catch") continue;
                    int bodyAt = m.Index + m.Length - 1;
                    int end = MatchBrace(text, bodyAt);
                    if (end < 0) continue;
                    list.Add(new Meth
                    {
                        Name = name,
                        File = f.Path,
                        Line = LineOf(text, m.Index),
                        Body = text.Substring(bodyAt, end - bodyAt + 1),
                        BodyAt = bodyAt,
                        BodyEnd = end,
                        IsCtor = name == "Program" || Regex.IsMatch(m.Value, @"\b" + Regex.Escape(name) + @"\s*\(") && text.Substring(Math.Max(0, m.Index - 20), Math.Min(20, m.Index)).IndexOf("class", StringComparison.Ordinal) < 0 && char.IsUpper(name[0]) && name == "Program"
                    });
                }
            }
            return list;
        }

        static Meth MethodAt(List<Meth> methods, string file, int line)
        {
            Meth best = null;
            foreach (var m in methods)
            {
                if (!string.Equals(m.File, file, StringComparison.OrdinalIgnoreCase)) continue;
                if (m.Line <= line && (best == null || m.Line >= best.Line)) best = m;
            }
            return best;
        }

        static Meth MethodAtOffset(List<Meth> methods, int at, string src)
        {
            // Offset is in the joined source; fall back to name only.
            return null;
        }

        static int MatchBrace(string text, int open)
        {
            int d = 0;
            for (int i = open; i < text.Length; i++)
            {
                if (text[i] == '{') d++;
                else if (text[i] == '}') { d--; if (d == 0) return i; }
            }
            return -1;
        }

        static int LineOf(string text, int at)
        {
            int n = 1;
            for (int i = 0; i < at && i < text.Length; i++) if (text[i] == '\n') n++;
            return n;
        }

        static int LineOfMatch(Hit h, string window, params string[] keys)
        {
            return h.Line;
        }

        static string Nearby(string src, int at, int len)
        {
            if (at < 0 || at >= src.Length) return "";
            return src.Substring(at, Math.Min(len, src.Length - at));
        }

        static string TrimWhy(string w)
        {
            w = Regex.Replace(w ?? "", @"\s+", " ").Trim();
            return w.Length > 80 ? w.Substring(0, 80) : w;
        }

        static string Join(IList<RecipeSourceFile> files)
        {
            var sb = new System.Text.StringBuilder();
            if (files == null) return "";
            foreach (var f in files)
            {
                sb.Append('\u0001').Append("FILE ").Append(f.Path ?? "").Append('\n');
                sb.Append(RecipeScanner.StripComments(f.Text ?? "")).Append('\n');
            }
            return sb.ToString();
        }

        static bool CoreMissing(RecipeFinding f, string src, List<Meth> methods, HashSet<string> always, out string why, out string file, out int line)
        {
            why = null; file = f.File; line = f.Line;
            var needles = Needles(f);
            // Validation that returns an alert or error, a state machine that stops, or status text that says the block is missing.
            foreach (var m in methods)
            {
                if (m.Body == null) continue;
                bool mentions = TiedInBody(m.Body, f, src);
                foreach (var n in needles)
                    if (m.Body.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0) { mentions = true; break; }
                if (!mentions && f.Kind == "group" && m.Body.IndexOf("GetBlockGroup", StringComparison.Ordinal) < 0 && m.Body.IndexOf("groups", StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                if (!mentions && f.Kind != "group") continue;
                foreach (Match chk in Regex.Matches(m.Body, @"if\s*\(([^)]*(?:==\s*null|Cnt\(\)\s*==\s*0|Count\s*==\s*0)[^)]*)\)"))
                {
                    if (!ConditionTied(chk.Groups[1].Value, f, src)) continue;
                    int after = chk.Index + chk.Length;
                    var then = m.Body.Substring(after, Math.Min(160, m.Body.Length - after));
                    if (Regex.IsMatch(then, @"return\s+\w*(Alert|Error)|SetState\s*\([^)]*Stop|return\s+"""))
                    {
                        why = "a missing check stops the script, returns an alert, or refuses setup";
                        file = m.File; line = m.Line;
                        return true;
                    }
                }
                if (Regex.IsMatch(m.Body, @"\bMISSING\b") && SameLineMissing(m.Body, f))
                {
                    why = "status text says this block is missing";
                    file = m.File; line = m.Line;
                    return true;
                }
            }
            if (f.Type == "PB" && Regex.IsMatch(src, @"==\s*Me\b") && Regex.IsMatch(src, @"NotSetup|no group"))
            {
                why = "setup refuses to run unless this programmable block is in its group";
                return true;
            }
            if (f.Kind == "name" && !string.IsNullOrEmpty(f.Name))
            {
                foreach (var m in methods)
                {
                    if (m.Body == null) continue;
                    if (m.Body.IndexOf(f.Name, StringComparison.OrdinalIgnoreCase) < 0 && !Regex.IsMatch(src, Regex.Escape(f.Name))) continue;
                    if (Regex.IsMatch(m.Body, @"Count\s*==\s*0") && Regex.IsMatch(m.Body, @"return\s*;") && Regex.IsMatch(m.Body, @"ERROR|not found|Required name", RegexOptions.IgnoreCase))
                    {
                        why = "the script reports an error and returns when no block has this name";
                        file = m.File; line = m.Line;
                        return true;
                    }
                }
            }
            if (f.Kind == "group" && !string.IsNullOrEmpty(f.Group))
            {
                var prefix = f.Group.EndsWith(" 1") ? f.Group.Substring(0, f.Group.Length - 2) : f.Group;
                if (src.IndexOf(prefix, StringComparison.OrdinalIgnoreCase) >= 0
                    && Regex.IsMatch(src, @"no .{0,24}" + Regex.Escape(prefix) + @".{0,16}(found|group)", RegexOptions.IgnoreCase))
                {
                    why = "the main status reports that this group is missing, and the script's work uses that group";
                    return true;
                }
            }
            return false;
        }

        static bool SameLineMissing(string body, RecipeFinding f)
        {
            foreach (var line in (body ?? "").Split('\n'))
            {
                if (line.IndexOf("MISSING", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (!string.IsNullOrEmpty(f.Type) && line.IndexOf(f.Type, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if ((f.Type == "Cockpit" || f.Type == "Remote") && Regex.IsMatch(line, @"cockpit|controller|seat", RegexOptions.IgnoreCase)) return true;
            }
            return false;
        }

        static bool ConditionTied(string cond, RecipeFinding f, string src)
        {
            foreach (Match id in Regex.Matches(cond ?? "", @"[A-Za-z_][A-Za-z0-9_]*"))
            {
                var name = id.Value;
                if (name == "null" || name == "Count" || name == "Cnt" || name == "if") continue;
                if (!string.IsNullOrEmpty(f.Type) && VarHoldsType(src ?? "", name, f.Type)) return true;
            }
            if (f.Kind == "group" && !string.IsNullOrEmpty(f.Group) && (cond ?? "").IndexOf("group", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        static bool TiedInBody(string body, RecipeFinding f, string src)
        {
            if (TiedInBody(body, f)) return true;
            if (string.IsNullOrEmpty(src) || string.IsNullOrEmpty(f.Type)) return false;
            foreach (Match id in Regex.Matches(body ?? "", @"[A-Za-z_][A-Za-z0-9_]*"))
                if (VarHoldsType(src, id.Value, f.Type)) return true;
            return false;
        }

        static bool TiedInBody(string body, RecipeFinding f)
        {
            if (!string.IsNullOrEmpty(f.Tag) && body.IndexOf(f.Tag, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (!string.IsNullOrEmpty(f.Group))
            {
                var g = f.Group.EndsWith(" 1") ? f.Group.Substring(0, f.Group.Length - 2) : f.Group;
                if (body.IndexOf(g, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            if (string.IsNullOrEmpty(f.Type)) return false;
            string imy;
            if (!TypeToImy.TryGetValue(f.Type, out imy)) imy = null;
            if (imy != null && body.IndexOf(imy, StringComparison.Ordinal) >= 0) return true;
            if (f.Type == "Cockpit" && body.IndexOf("IMyShipController", StringComparison.Ordinal) >= 0) return true;
            if (f.Type == "Remote" && (body.IndexOf("IMyRemoteControl", StringComparison.Ordinal) >= 0 || body.IndexOf("IMyShipController", StringComparison.Ordinal) >= 0 || Regex.IsMatch(body, @"Controller\s*==\s*null"))) return true;
            if (f.Type == "Gyro" && Regex.IsMatch(body, @"[Gg]yros?")) return true;
            if (f.Type == "Thruster" && Regex.IsMatch(body, @"[Tt]hrust")) return true;
            if (f.Type == "Drill" && Regex.IsMatch(body, @"[Dd]rill")) return true;
            if (f.Type == "Camera" && Regex.IsMatch(body, @"[Cc]amera|Lidar")) return true;
            if (f.Type == "ShipConnector" && Regex.IsMatch(body, @"Connector|DockConn")) return true;
            if (f.Type == "PB" && Regex.IsMatch(body, @"ProgrammableBlock|MissilePb|\bPB\b")) return true;
            return body.IndexOf(f.Type, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static bool ActuatedOnMainPath(RecipeFinding f, string src, List<Meth> methods, HashSet<string> always)
        {
            if (f.Kind != "block" && f.Kind != "tag") return false;
            if (string.IsNullOrEmpty(f.Type)) return false;
            foreach (var m in methods)
            {
                if (!always.Contains(m.Name) && m.Name != "Main" && !m.IsCtor) continue;
                var body = m.Body ?? "";
                if (!TiedInBody(body, f, src) && !CallerActuates(methods, always, f)) continue;
                if (Regex.IsMatch(body, @"GyroOverride|ThrustOverride|ApplyGyro|ApplyVelocity|SetValueFloat|Enabled\s*="))
                    return true;
            }
            return CallerActuates(methods, always, f);
        }

        static bool CallerActuates(List<Meth> methods, HashSet<string> always, RecipeFinding f)
        {
            foreach (var m in methods)
            {
                if (m.Body == null) continue;
                if (!Regex.IsMatch(m.Body, @"GyroOverride|ThrustOverride|ApplyGyro|ApplyVelocity")) continue;
                if (TiedInBody(m.Body, f)) return true;
                if (Regex.IsMatch(m.Body, @"GyroOverride|ThrustOverride") && f.Type == "Gyro" && m.Body.IndexOf("gyro", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        static bool IncidentalType(RecipeFinding f, string src)
        {
            if (f.Kind != "block" || string.IsNullOrEmpty(f.Type)) return false;
            string imy;
            if (!TypeToImy.TryGetValue(f.Type, out imy)) return false;
            // Mentioned only as a type test that returns a label, never collected into a list the script drives.
            bool labeled = Regex.IsMatch(src, @"is\s+" + Regex.Escape(imy) + @"[^\n]{0,40}return\s+""");
            bool collected = Regex.IsMatch(src, @"List<\s*" + Regex.Escape(imy) + @"\s*>") || Regex.IsMatch(src, @"GetBlocksOfType\s*<\s*" + Regex.Escape(imy));
            return labeled && !collected;
        }

        static void Set(RecipeFinding f, string need, string reason, string file, int line)
        {
            f.Need = need;
            f.NeedReason = reason;
            f.NeedFile = file ?? f.File;
            f.NeedLine = line > 0 ? line : f.Line;
        }

        class Hit
        {
            public string File, Window, LineText;
            public int Line, At;
        }

        class Meth
        {
            public string Name, File, Body;
            public int Line, BodyAt, BodyEnd;
            public bool IsCtor;
        }
    }
}
