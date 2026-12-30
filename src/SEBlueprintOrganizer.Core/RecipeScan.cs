using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>One C# source the scanner reads: a project file, a linked Shared file, or a slice of packed script text.</summary>
    public class RecipeSourceFile
    {
        public string Path;
        public string Text;
    }

    /// <summary>One finding from the source scan. Confident findings can go into recipe.json; the rest wait for review.</summary>
    public class RecipeFinding
    {
        public string Kind;          // block, group, tag, name, customData, pbTag, igc
        public string Type;
        public string Subtype;
        public string Name;
        public string NameContains;
        public string Tag;
        public string TagIn;
        public string CdMatch;
        public string Group;
        public string Section;
        public string Text;
        public string PbName;
        public bool Confident;
        public string Why;           // why it is uncertain, when Confident is false
        public string Note;
        public string File;
        public int Line;
        public string Key
        {
            get
            {
                return string.Join("|", new[] {
                    Kind ?? "", Type ?? "", Subtype ?? "", Name ?? "", NameContains ?? "", Tag ?? "", TagIn ?? "",
                    CdMatch ?? "", Group ?? "", Section ?? "", PbName ?? ""
                }).ToLowerInvariant();
            }
        }
    }

    public class RecipeScanResult
    {
        public string SourceHash;
        public List<string> Files = new List<string>();
        public List<RecipeFinding> Findings = new List<RecipeFinding>();
        public List<string> SkippedSections = new List<string>();
        public string Error;
        public IEnumerable<RecipeFinding> Confident { get { return Findings.Where(f => f.Confident); } }
        public IEnumerable<RecipeFinding> Review { get { return Findings.Where(f => !f.Confident); } }
    }

    /// <summary>
    /// Reads a Space Engineers script project's C# (including Shared files it compiles) and lists what the script looks up
    /// on the grid. Also accepts one packed source string, for a later phase that reads a deployed script.cs.
    /// </summary>
    public static class RecipeScanner
    {
        static readonly Dictionary<string, string> TypeMap = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "IMyProgrammableBlock", "PB" }, { "IMyRemoteControl", "Remote" }, { "IMyGyro", "Gyro" },
            { "IMyThrust", "Thruster" }, { "IMyWarhead", "Warhead" }, { "IMyCameraBlock", "Camera" },
            { "IMyTextPanel", "LCD" }, { "IMyTextSurfaceProvider", "LCD" }, { "IMyCockpit", "Cockpit" },
            { "IMyShipController", "Cockpit" }, { "IMyProjector", "Projector" }, { "IMyShipWelder", "Welder" },
            { "IMyBatteryBlock", "Battery" }, { "IMyGasTank", "Tank" }, { "IMyRadioAntenna", "RadioAntenna" },
            { "IMyLaserAntenna", "LaserAntenna" }, { "IMyBeacon", "Beacon" }, { "IMyShipConnector", "ShipConnector" },
            { "IMyLandingGear", "LandingGear" }, { "IMyLargeTurretBase", "Turret" }, { "IMyTurretControlBlock", "TurretControl" },
            { "IMySensorBlock", "Sensor" }, { "IMyFlightMovementBlock", "AIFlight" }, { "IMyOffensiveCombatBlock", "AIOffensive" },
            { "IMyShipMergeBlock", "Merge" }, { "IMyMotorStator", "Rotor" }, { "IMyMotorAdvancedStator", "Rotor" },
            { "IMyReactor", "Reactor" }, { "IMyTimerBlock", "Timer" }, { "IMyLightingBlock", "Light" },
            { "IMyReflectorLight", "Light" }, { "IMySearchlight", "Searchlight" }, { "IMyOreDetector", "OreDetector" },
            { "IMyDoor", "Door" }, { "IMyPistonBase", "Piston" },
            { "IMyCargoContainer", "Cargo" }, { "IMyShipDrill", "Drill" }, { "IMyShipGrinder", "Grinder" },
            { "IMyAirVent", "AirVent" }, { "IMyCryoChamber", "Cryo" }, { "IMyMedicalRoom", "Medical" },
            { "IMyUpgradeModule", "Upgrade" }, { "IMyDecoy", "Decoy" }, { "IMyVirtualMass", "Mass" },
            { "IMyGravityGenerator", "Gravity" }, { "IMyJumpDrive", "JumpDrive" }, { "IMySoundBlock", "Sound" },
            { "IMyBroadcastControllerBlock", "BroadcastController" }, { "IMyEventControllerBlock", "EventController" },
            { "IMyDefensiveCombatBlock", "AIDefensive" }, { "IMyBasicMissionBlock", "AIBasic" },
            { "IMyPathRecorderBlock", "PathRecorder" }, { "IMyShipToolBase", "ShipTool" },
            { "IMyMechanicalConnectionBlock", "Mechanical" }, { "IMyMotorSuspension", "Wheel" },
        };

        static readonly HashSet<string> SkipTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "IMyTerminalBlock", "IMyFunctionalBlock", "IMyEntity", "IMyCubeBlock", "IMySlimBlock", "IMyCubeGrid"
        };

        static readonly HashSet<string> RuntimeSections = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Command", "GPS Library", "MenuHold", "Screen Colors"
        };

        public static RecipeScanResult ScanProject(string folder, Manifest manifest = null, Action<string> progress = null)
        {
            var files = CollectSources(folder, progress);
            return ScanFiles(files, manifest, progress);
        }

        /// <summary>Scan one packed source string (a deployed script.cs, or several files joined). Phase 4+ can pass this.</summary>
        public static RecipeScanResult ScanPacked(string source, Manifest manifest = null, Action<string> progress = null)
        {
            var files = SplitPacked(source ?? "");
            return ScanFiles(files, manifest, progress);
        }

        public static RecipeScanResult ScanFiles(IList<RecipeSourceFile> files, Manifest manifest = null, Action<string> progress = null)
        {
            var result = new RecipeScanResult();
            if (files == null || files.Count == 0) { result.Error = "no C# source found"; result.SourceHash = HashOf(""); return result; }
            var stripped = new List<RecipeSourceFile>();
            var hashSrc = new StringBuilder();
            foreach (var f in files.OrderBy(x => x.Path ?? "", StringComparer.OrdinalIgnoreCase))
            {
                if (progress != null) progress("Reading " + (f.Path ?? "source"));
                var text = StripComments(f.Text ?? "");
                stripped.Add(new RecipeSourceFile { Path = f.Path, Text = text });
                result.Files.Add(f.Path ?? "");
                hashSrc.Append(f.Path ?? "").Append('\n').Append(f.Text ?? "").Append('\n');
            }
            result.SourceHash = HashOf(hashSrc.ToString());

            var symbols = new Dictionary<string, string>(StringComparer.Ordinal);
            var numbers = new Dictionary<string, string>(StringComparer.Ordinal);
            var lists = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var f in stripped)
            {
                CollectSymbols(f.Text, symbols, numbers);
                CollectLists(f.Text, lists);
            }
            ResolveAliases(stripped, symbols);

            var bag = new FindingBag();
            foreach (var f in stripped)
            {
                if (progress != null) progress("Scanning " + (f.Path ?? "source"));
                ScanFile(f, symbols, numbers, lists, bag);
            }
            FinishTags(bag, symbols);
            FinishIni(bag, symbols, numbers, manifest, result);
            foreach (var kv in symbols)
            {
                if (kv.Key.IndexOf("Group", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (kv.Key.StartsWith("INI_", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.IsNullOrEmpty(kv.Value) || kv.Value == "True" || kv.Value == "False" || kv.Value.StartsWith("[")) continue;
                if (string.Equals(kv.Value, kv.Key, StringComparison.OrdinalIgnoreCase)) continue;
                bag.Add(new RecipeFinding
                {
                    Kind = "group", Group = kv.Value, Confident = true, File = "", Line = 0,
                    Note = "Scan: default group name " + kv.Value + " from " + kv.Key + "."
                });
            }
            result.Findings = bag.Items;
            if (manifest != null && !string.IsNullOrWhiteSpace(manifest.PbTag ?? manifest.Code))
            {
                var tag = string.IsNullOrWhiteSpace(manifest.PbTag) ? "[" + manifest.Code.Trim() + "]" : manifest.PbTag.Trim();
                bag.Add(new RecipeFinding
                {
                    Kind = "pbTag", PbName = "PB " + tag, Confident = true,
                    Note = "Scan: project pbTag " + tag + " marks the programmable block that runs this script.",
                    File = "blueprint-organizer.json", Line = 0
                });
            }
            result.Findings = bag.Items;
            return result;
        }

        public static List<RecipeSourceFile> CollectSources(string folder, Action<string> progress = null)
        {
            var list = new List<RecipeSourceFile>();
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return list;
            var csproj = Manifest.FindCsproj(folder);
            var paths = new List<string>();
            if (csproj != null)
            {
                var xml = File.ReadAllText(csproj);
                foreach (Match m in Regex.Matches(xml, @"<Compile\s+Include\s*=\s*""([^""]+)""", RegexOptions.IgnoreCase))
                {
                    var rel = m.Groups[1].Value.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
                    var full = Path.GetFullPath(Path.Combine(folder, rel));
                    if (File.Exists(full) && !paths.Contains(full, StringComparer.OrdinalIgnoreCase)) paths.Add(full);
                }
            }
            if (paths.Count == 0)
            {
                foreach (var p in Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories))
                {
                    var n = p.Replace('/', '\\');
                    if (n.IndexOf("\\bin\\", StringComparison.OrdinalIgnoreCase) >= 0 || n.IndexOf("\\obj\\", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    paths.Add(p);
                }
            }
            foreach (var p in paths)
            {
                if (progress != null) progress("Reading " + Path.GetFileName(p));
                list.Add(new RecipeSourceFile { Path = RelPath(folder, p), Text = File.ReadAllText(p) });
            }
            return list;
        }

        static string RelPath(string folder, string full)
        {
            try
            {
                var a = Path.GetFullPath(folder).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
                var b = Path.GetFullPath(full);
                if (b.StartsWith(a, StringComparison.OrdinalIgnoreCase)) return b.Substring(a.Length).Replace('\\', '/');
                return Path.GetFileName(full);
            }
            catch { return Path.GetFileName(full); }
        }

        static List<RecipeSourceFile> SplitPacked(string source)
        {
            var files = new List<RecipeSourceFile>();
            var rx = new Regex(@"^\s*(?://\s*(?:FILE|file):\s*|\#region\s+FILE\s+)(.+?)\s*$", RegexOptions.Multiline);
            var matches = rx.Matches(source);
            if (matches.Count == 0)
            {
                files.Add(new RecipeSourceFile { Path = "packed.cs", Text = source });
                return files;
            }
            for (int i = 0; i < matches.Count; i++)
            {
                int start = matches[i].Index + matches[i].Length;
                int end = i + 1 < matches.Count ? matches[i + 1].Index : source.Length;
                files.Add(new RecipeSourceFile { Path = matches[i].Groups[1].Value.Trim(), Text = source.Substring(start, Math.Max(0, end - start)) });
            }
            return files;
        }

        public static string HashOf(string text)
        {
            using (var sha = SHA1.Create())
            {
                var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(text ?? ""));
                var sb = new StringBuilder(bytes.Length * 2);
                foreach (var b in bytes) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        /// <summary>Replace comments with spaces so later regex still sees the original line breaks.</summary>
        public static string StripComments(string src)
        {
            if (string.IsNullOrEmpty(src)) return "";
            var sb = new StringBuilder(src.Length);
            int i = 0;
            while (i < src.Length)
            {
                char c = src[i];
                if (c == '"' || c == '\'')
                {
                    char q = c; sb.Append(c); i++;
                    while (i < src.Length)
                    {
                        sb.Append(src[i]);
                        if (src[i] == '\\' && i + 1 < src.Length) { sb.Append(src[i + 1]); i += 2; continue; }
                        if (src[i] == q) { i++; break; }
                        i++;
                    }
                    continue;
                }
                if (c == '/' && i + 1 < src.Length && src[i + 1] == '/')
                {
                    while (i < src.Length && src[i] != '\n') { sb.Append(' '); i++; }
                    continue;
                }
                if (c == '/' && i + 1 < src.Length && src[i + 1] == '*')
                {
                    sb.Append(' '); sb.Append(' '); i += 2;
                    while (i < src.Length && !(src[i] == '*' && i + 1 < src.Length && src[i + 1] == '/'))
                    {
                        sb.Append(src[i] == '\n' ? '\n' : ' ');
                        i++;
                    }
                    if (i < src.Length) { sb.Append(' '); sb.Append(' '); i += 2; }
                    continue;
                }
                sb.Append(c); i++;
            }
            return sb.ToString();
        }

        static void CollectSymbols(string text, Dictionary<string, string> symbols, Dictionary<string, string> numbers)
        {
            foreach (Match m in Regex.Matches(text, @"(?:const\s+)?string\s+([^;]+);"))
            {
                foreach (Match a in Regex.Matches(m.Groups[1].Value, @"([A-Za-z_][A-Za-z0-9_]*)\s*=\s*""((?:\\.|[^""\\])*)"""))
                    symbols[a.Groups[1].Value] = Unescape(a.Groups[2].Value);
            }
            foreach (Match m in Regex.Matches(text, @"const\s+bool\s+([^;]+);"))
            {
                foreach (Match a in Regex.Matches(m.Groups[1].Value, @"([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(true|false)", RegexOptions.IgnoreCase))
                    numbers[a.Groups[1].Value] = a.Groups[2].Value.ToLowerInvariant() == "true" ? "True" : "False";
            }
            foreach (Match m in Regex.Matches(text, @"(?:const\s+)?(?:double|float|int)\s+([^;]+);"))
            {
                foreach (Match a in Regex.Matches(m.Groups[1].Value, @"([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(-?[0-9]+(?:\.[0-9]+)?)"))
                    numbers[a.Groups[1].Value] = a.Groups[2].Value;
            }
            foreach (Match m in Regex.Matches(text, @"([A-Za-z_][A-Za-z0-9_]*)\s*=\s*Hlp\.Inf"))
                numbers[m.Groups[1].Value] = "Infinity";
        }

        static void CollectLists(string text, Dictionary<string, string> lists)
        {
            foreach (Match m in Regex.Matches(text, @"List<\s*(IMy[A-Za-z0-9]+)\s*>\s+([^;{=]+)"))
            {
                var type = m.Groups[1].Value;
                foreach (var part in m.Groups[2].Value.Split(','))
                {
                    var name = Regex.Match(part.Trim(), @"^([A-Za-z_][A-Za-z0-9_]*)");
                    if (name.Success) lists[name.Groups[1].Value] = type;
                }
            }
            foreach (Match m in Regex.Matches(text, @"([A-Za-z_][A-Za-z0-9_]*)\s*=\s*new\s+List<\s*(IMy[A-Za-z0-9]+)\s*>"))
                lists[m.Groups[1].Value] = m.Groups[2].Value;
        }

        static void ResolveAliases(List<RecipeSourceFile> files, Dictionary<string, string> symbols)
        {
            foreach (var f in files)
            {
                foreach (Match m in Regex.Matches(f.Text, @"(?:public|internal|private)?\s*string\s+([A-Za-z_][A-Za-z0-9_]*)\s*=>\s*([A-Za-z_][A-Za-z0-9_]*)"))
                {
                    string v;
                    if (symbols.TryGetValue(m.Groups[2].Value, out v)) symbols[m.Groups[1].Value] = v;
                }
                foreach (Match m in Regex.Matches(f.Text, @"([A-Za-z_][A-Za-z0-9_]*)\s*=\s*([A-Za-z_][A-Za-z0-9_]*)\s*;"))
                {
                    string v;
                    if (!symbols.ContainsKey(m.Groups[1].Value) && symbols.TryGetValue(m.Groups[2].Value, out v))
                        symbols[m.Groups[1].Value] = v;
                }
            }
        }

        static string Unescape(string s) { return (s ?? "").Replace("\\\"", "\"").Replace("\\n", "\n").Replace("\\\\", "\\"); }

        static int LineOf(string text, int index)
        {
            int line = 1;
            for (int i = 0; i < index && i < text.Length; i++) if (text[i] == '\n') line++;
            return line;
        }

        static string Resolve(string expr, Dictionary<string, string> symbols)
        {
            if (expr == null) return null;
            expr = expr.Trim();
            if (expr.EndsWith(".ToLower()") || expr.EndsWith(".ToLowerInvariant()"))
                expr = expr.Substring(0, expr.LastIndexOf('.')).Trim();
            if (expr.StartsWith("\"") && expr.EndsWith("\"") && expr.Length >= 2) return Unescape(expr.Substring(1, expr.Length - 2));
            var id = Regex.Match(expr, @"^(?:[A-Za-z_][A-Za-z0-9_]*\.)?([A-Za-z_][A-Za-z0-9_]*)$");
            string v;
            if (id.Success && symbols.TryGetValue(id.Groups[1].Value, out v)) return v;
            if (symbols.TryGetValue(expr, out v)) return v;
            return null;
        }

        static string ShortType(string imy)
        {
            if (string.IsNullOrEmpty(imy) || SkipTypes.Contains(imy)) return null;
            string s;
            return TypeMap.TryGetValue(imy, out s) ? s : null;
        }

        class FindingBag
        {
            public List<RecipeFinding> Items = new List<RecipeFinding>();
            readonly HashSet<string> _keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public List<IniRead> Ini = new List<IniRead>();
            public List<TagUse> Tags = new List<TagUse>();
            public void Add(RecipeFinding f)
            {
                if (f == null) return;
                if (!_keys.Add(f.Key + "|" + f.Confident)) return;
                Items.Add(f);
            }
        }

        class IniRead
        {
            public string Section, Key, Default, File;
            public int Line;
            public bool Written;
        }

        class TagUse
        {
            public string Value, Expr, File, Type;
            public int Line;
            public bool Name, CdLine, CdContains;
        }

        static void ScanFile(RecipeSourceFile f, Dictionary<string, string> symbols, Dictionary<string, string> numbers, Dictionary<string, string> lists, FindingBag bag)
        {
            var text = f.Text ?? "";
            var file = f.Path ?? "";

            foreach (Match m in Regex.Matches(text, @"GetBlocksOfType\s*<\s*(IMy[A-Za-z0-9]+)\s*>"))
                AddType(bag, m.Groups[1].Value, file, LineOf(text, m.Index), "GetBlocksOfType<" + m.Groups[1].Value + ">");

            foreach (Match m in Regex.Matches(text, @"GetBlocksOfType\s*\(\s*([A-Za-z_][A-Za-z0-9_]*)"))
            {
                string imy;
                if (lists.TryGetValue(m.Groups[1].Value, out imy))
                    AddType(bag, imy, file, LineOf(text, m.Index), "GetBlocksOfType(" + m.Groups[1].Value + ")");
            }

            foreach (Match m in Regex.Matches(text, @"IsBlockType\s*<\s*(IMy[A-Za-z0-9]+)\s*>"))
                AddType(bag, m.Groups[1].Value, file, LineOf(text, m.Index), "IsBlockType<" + m.Groups[1].Value + ">");

            foreach (Match m in Regex.Matches(text, @"\bas\s+(IMy[A-Za-z0-9]+)"))
                AddType(bag, m.Groups[1].Value, file, LineOf(text, m.Index), "as " + m.Groups[1].Value);

            foreach (Match m in Regex.Matches(text, @"\bis\s+(IMy[A-Za-z0-9]+)"))
                AddType(bag, m.Groups[1].Value, file, LineOf(text, m.Index), "is " + m.Groups[1].Value);

            foreach (Match m in Regex.Matches(text, @"GetBlockWithName\s*\(\s*([^)]+)\)"))
            {
                var name = Resolve(m.Groups[1].Value, symbols);
                int line = LineOf(text, m.Index);
                if (name != null)
                    bag.Add(new RecipeFinding { Kind = "name", Name = name, Confident = true, File = file, Line = line, Note = NoteAt(file, line, "GetBlockWithName looks up the block named " + name) });
                else
                    bag.Add(new RecipeFinding { Kind = "name", Confident = false, File = file, Line = line, Why = "block name is not a constant", Note = NoteAt(file, line, "GetBlockWithName with a name the scanner could not resolve") });
            }

            foreach (Match m in Regex.Matches(text, @"GetBlockGroupWithName\s*\(\s*([^)]+)\)"))
            {
                var name = Resolve(m.Groups[1].Value, symbols);
                int line = LineOf(text, m.Index);
                if (!string.IsNullOrEmpty(name) && name != "True" && name != "False")
                    bag.Add(new RecipeFinding { Kind = "group", Group = name, Confident = true, File = file, Line = line, Note = NoteAt(file, line, "GetBlockGroupWithName looks up group " + name) });
                else
                    bag.Add(new RecipeFinding { Kind = "group", Confident = false, File = file, Line = line, Why = "group name is not a constant", Note = NoteAt(file, line, "GetBlockGroupWithName with a name the scanner could not resolve") });
            }

            // WHAM-style numbered groups: name.StartsWith(grpTag + " ")
            foreach (Match m in Regex.Matches(text, @"StartsWith\s*\(\s*([A-Za-z_][A-Za-z0-9_\.]*)\s*\+\s*"" """))
            {
                var prefix = Resolve(m.Groups[1].Value, symbols);
                int line = LineOf(text, m.Index);
                if (!string.IsNullOrEmpty(prefix) && prefix != "True" && prefix != "False" && prefix.Length > 1)
                    bag.Add(new RecipeFinding { Kind = "group", Group = prefix + " 1", Confident = true, File = file, Line = line, Note = NoteAt(file, line, "groups named " + prefix + " N (default prefix " + prefix + ")") });
            }

            CollectTagUses(text, file, symbols, bag);
            CollectIni(text, file, symbols, numbers, bag);
            CollectSubtype(text, file, bag);
            CollectNameContains(text, file, symbols, bag);

            if (Regex.IsMatch(text, @"RegisterBroadcastListener|IGC_|\.IgcTag|SendBroadcast"))
            {
                string igc = null;
                symbols.TryGetValue("IgcTag", out igc);
                if (igc == null) foreach (var kv in symbols) if (kv.Key.IndexOf("Igc", StringComparison.OrdinalIgnoreCase) >= 0 && kv.Value.Length > 0 && kv.Value.Length < 16) { igc = kv.Value; break; }
                bag.Add(new RecipeFinding
                {
                    Kind = "igc", Tag = igc, Confident = false, Why = "IGC contract is recorded for review; phase 2 does not write IGC items into recipe.json",
                    File = file, Line = 1, Note = NoteAt(file, 1, "script uses IGC" + (igc != null ? " tag " + igc : ""))
                });
            }
        }

        static void AddType(FindingBag bag, string imy, string file, int line, string how)
        {
            var shortName = ShortType(imy);
            if (shortName == null) return;
            bag.Add(new RecipeFinding
            {
                Kind = "block", Type = shortName, Confident = true, File = file, Line = line,
                Note = NoteAt(file, line, how + " needs a " + shortName)
            });
        }

        static string NoteAt(string file, int line, string what)
        {
            var where = string.IsNullOrEmpty(file) ? "source" : file.Replace('\\', '/');
            if (line > 0) where += ":" + line;
            return "Scan: " + where + ": " + what + ".";
        }

        static void CollectTagUses(string text, string file, Dictionary<string, string> symbols, FindingBag bag)
        {
            Action<string, string, bool, bool, bool> use = (expr, typeHint, name, cdLine, cdContains) =>
            {
                var val = Resolve(expr, symbols);
                bag.Tags.Add(new TagUse { Expr = expr, Value = val, Name = name, CdLine = cdLine, CdContains = cdContains, File = file, Type = typeHint });
            };

            foreach (Match m in Regex.Matches(text, @"(?:CustomName|NameHas(?:Tc)?)\s*(?:\(|\.)\s*(?:[^,\)]*,\s*)?([^)\s,]+)"))
            { }
            foreach (Match m in Regex.Matches(text, @"CustomName\s*\.\s*(?:Contains|IndexOf)\s*\(\s*([^,\)]+)"))
                use(m.Groups[1].Value, null, true, false, false);
            foreach (Match m in Regex.Matches(text, @"\.\s*IndexOf\s*\(\s*([A-Za-z_][A-Za-z0-9_\.]*Tag|[A-Za-z_][A-Za-z0-9_\.]*tag)\b"))
                use(m.Groups[1].Value, null, true, false, false);
            foreach (Match m in Regex.Matches(text, @"NameHas(?:Tc)?\s*\(\s*[^,]+,\s*([^)]+)\)"))
                use(m.Groups[1].Value, "LCD", true, false, false);
            foreach (Match m in Regex.Matches(text, @"Hlp\.Has\s*\(\s*([^,]+),\s*([^)]+)\)"))
            {
                var a = m.Groups[1].Value; var b = m.Groups[2].Value;
                bool cd = a.IndexOf("data", StringComparison.OrdinalIgnoreCase) >= 0 || a.IndexOf("Custom", StringComparison.OrdinalIgnoreCase) >= 0 || a.IndexOf("Cd", StringComparison.Ordinal) >= 0;
                use(b, null, !cd, false, cd);
            }
            foreach (Match m in Regex.Matches(text, @"HasExactLine\s*\(\s*[^,]+,\s*([^)]+)\)"))
                use(m.Groups[1].Value, null, false, true, false);
            foreach (Match m in Regex.Matches(text, @"CustomData\s*\.\s*Contains\s*\(\s*([^)]+)\)"))
            {
                var expr = m.Groups[1].Value.Trim();
                var lit = Regex.Match(expr, @"""\[""\s*\+\s*([A-Za-z_][A-Za-z0-9_]*)\s*\+\s*""\]""");
                if (lit.Success)
                {
                    var sec = Resolve(lit.Groups[1].Value, symbols);
                    if (sec != null) use("\"[" + sec + "]\"", "PB", false, false, true);
                    else use(expr, "PB", false, false, true);
                }
                else use(expr, null, false, false, true);
            }
            foreach (Match m in Regex.Matches(text, @"CustomName\s*\.\s*ToLower\s*\(\s*\)\s*\.\s*Contains\s*\(\s*([^)]+)\)"))
                use(m.Groups[1].Value, "Battery", true, false, false);

            // literal tags in name checks
            foreach (Match m in Regex.Matches(text, @"(?:CustomName|NameHas(?:Tc)?|Hlp\.Has)\s*[^\n]{0,80}""(\[[^""]+])"""))
                use("\"" + m.Groups[1].Value + "\"", null, true, false, false);
        }

        static void CollectNameContains(string text, string file, Dictionary<string, string> symbols, FindingBag bag)
        {
            foreach (Match m in Regex.Matches(text, @"CustomName\s*\.\s*Contains\s*\(\s*([^)]+)\)"))
            {
                var val = Resolve(m.Groups[1].Value, symbols);
                if (string.IsNullOrEmpty(val)) continue;
                if (val.StartsWith("[")) continue; // a tag, handled elsewhere
                int line = LineOf(text, m.Index);
                bag.Add(new RecipeFinding
                {
                    Kind = "block", Type = "Thruster", NameContains = val, Confident = true, File = file, Line = line,
                    Note = NoteAt(file, line, "CustomName.Contains looks for " + val)
                });
            }
        }

        static void CollectSubtype(string text, string file, FindingBag bag)
        {
            if (Regex.IsMatch(text, @"SubtypeName[^\n]{0,80}Hydrogen|Hydrogen[^\n]{0,40}SubtypeName|IsHydrogenTank"))
            {
                bag.Add(new RecipeFinding
                {
                    Kind = "block", Type = "Tank", Subtype = "Hydrogen", Confident = true, File = file, Line = 1,
                    Note = NoteAt(file, 1, "hydrogen tanks are picked by subtype containing Hydrogen")
                });
            }
        }

        static void CollectIni(string text, string file, Dictionary<string, string> symbols, Dictionary<string, string> numbers, FindingBag bag)
        {
            Action<string, string, string, int, bool> add = (sec, key, def, line, written) =>
            {
                if (string.IsNullOrEmpty(sec) || string.IsNullOrEmpty(key)) return;
                bag.Ini.Add(new IniRead { Section = sec, Key = key, Default = def, File = file, Line = line, Written = written });
            };

            foreach (Match m in Regex.Matches(text, @"Hlp\.G\s*\(\s*[^,]+,\s*([^,]+),\s*([^,]+),\s*([^)]+)\)"))
            {
                var sec = Resolve(m.Groups[1].Value, symbols);
                var key = Resolve(m.Groups[2].Value, symbols);
                var def = Resolve(m.Groups[3].Value, symbols) ?? ResolveNum(m.Groups[3].Value, numbers);
                add(sec, key, def, LineOf(text, m.Index), false);
            }
            foreach (Match m in Regex.Matches(text, @"\.Get\s*\(\s*([^,]+),\s*([^)]+)\)\s*\.\s*(ToString|ToBoolean|ToDouble|ToInt32|ToInt64)\s*\(\s*([^)]*)\)"))
            {
                var sec = Resolve(m.Groups[1].Value, symbols);
                var key = Resolve(m.Groups[2].Value, symbols);
                var def = Resolve(m.Groups[4].Value, symbols) ?? ResolveNum(m.Groups[4].Value, numbers);
                if (def == null && m.Groups[3].Value == "ToBoolean" && string.IsNullOrWhiteSpace(m.Groups[4].Value)) def = "False";
                add(sec, key, def, LineOf(text, m.Index), false);
            }
            foreach (Match m in Regex.Matches(text, @"\b(?:Str|D)\s*\(\s*""([^""]+)""\s*,\s*([^)]+)\)"))
            {
                string sec;
                if (!symbols.TryGetValue("SEC", out sec)) symbols.TryGetValue("S", out sec);
                var def = Resolve(m.Groups[2].Value, symbols) ?? ResolveNum(m.Groups[2].Value, numbers) ?? m.Groups[2].Value.Trim().Trim('"');
                add(sec, m.Groups[1].Value, def, LineOf(text, m.Index), true);
            }
            foreach (Match m in Regex.Matches(text, @"ReadToggle\s*\(\s*([^,]+),\s*([^,]+),"))
            {
                string sec;
                symbols.TryGetValue("ToggleSection", out sec);
                if (sec == null) sec = "Toggles";
                var key = Resolve(m.Groups[1].Value, symbols);
                var def = ResolveNum(m.Groups[2].Value, numbers);
                add(sec, key, def, LineOf(text, m.Index), true);
            }
            foreach (Match m in Regex.Matches(text, @"SetKept\s*\(\s*([^,]+),\s*([^,]+),"))
            {
                var sec = Resolve(m.Groups[1].Value, symbols);
                var key = Resolve(m.Groups[2].Value, symbols);
                add(sec, key, null, LineOf(text, m.Index), true);
            }
            foreach (Match m in Regex.Matches(text, @"\.Set\s*\(\s*([^,]+),\s*([^,]+),"))
            {
                var sec = Resolve(m.Groups[1].Value, symbols);
                var key = Resolve(m.Groups[2].Value, symbols);
                add(sec, key, null, LineOf(text, m.Index), true);
            }
            // ini.Get(SEC, "ReportHit") without a typed default helper nearby
            foreach (Match m in Regex.Matches(text, @"\.Get\s*\(\s*([^,]+),\s*""([^""]+)""\s*\)"))
            {
                var sec = Resolve(m.Groups[1].Value, symbols);
                add(sec, m.Groups[2].Value, null, LineOf(text, m.Index), false);
            }
        }

        static string ResolveNum(string expr, Dictionary<string, string> numbers)
        {
            if (expr == null) return null;
            expr = expr.Trim();
            if (expr == "true" || expr == "True") return "True";
            if (expr == "false" || expr == "False") return "False";
            if (expr == "Hlp.Inf" || expr == "double.PositiveInfinity") return "Infinity";
            double d;
            if (double.TryParse(expr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d)) return expr;
            string v;
            var id = Regex.Match(expr, @"^(?:[A-Za-z_][A-Za-z0-9_]*\.)?([A-Za-z_][A-Za-z0-9_]*)$");
            if (id.Success && numbers.TryGetValue(id.Groups[1].Value, out v)) return v;
            if (numbers.TryGetValue(expr, out v)) return v;
            return null;
        }

        static void FinishTags(FindingBag bag, Dictionary<string, string> symbols)
        {
            var grouped = new Dictionary<string, TagUse>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in bag.Tags)
            {
                var val = t.Value;
                if (string.IsNullOrEmpty(val) || val.Length < 2) continue;
                if (val == "[" || val == "]") continue;
                TagUse g;
                if (!grouped.TryGetValue(val, out g)) { grouped[val] = t; continue; }
                g.Name |= t.Name; g.CdLine |= t.CdLine; g.CdContains |= t.CdContains;
                if (g.Type == null) g.Type = t.Type;
            }
            // INI defaults that look like tags, only when the key or field is a tag setting
            foreach (var kv in symbols)
            {
                if (kv.Value != null && kv.Value.StartsWith("[") && kv.Value.EndsWith("]") && kv.Key.IndexOf("Tag", StringComparison.OrdinalIgnoreCase) >= 0 && !grouped.ContainsKey(kv.Value))
                    grouped[kv.Value] = new TagUse { Value = kv.Value, Name = true, File = "", Line = 0 };
            }
            foreach (var kv in bag.Ini)
            {
                if (kv.Default != null && kv.Default.StartsWith("[") && kv.Default.EndsWith("]") && (kv.Key ?? "").IndexOf("Tag", StringComparison.OrdinalIgnoreCase) >= 0 && !grouped.ContainsKey(kv.Default))
                    grouped[kv.Default] = new TagUse { Value = kv.Default, Name = true, File = kv.File, Line = kv.Line };
            }

            foreach (var t in grouped.Values)
            {
                string tagIn, cdMatch = null;
                bool confident = true;
                string why = null;
                if (t.CdLine && t.Name) tagIn = "either";
                else if (t.CdLine) tagIn = "customData";
                else if (t.CdContains && t.Name) { tagIn = "either"; cdMatch = "contains"; }
                else if (t.CdContains) { tagIn = "customData"; cdMatch = "contains"; }
                else if (t.Name) tagIn = "name";
                else { tagIn = "name"; confident = false; why = "tag default found, but the scanner could not see where the code reads it"; }

                // pbTag-like short tags that only mark the script PB are pbTags, not block tags
                if (Regex.IsMatch(t.Value, @"^\[[A-Za-z0-9]{1,6}\]$") && !t.CdLine && !t.CdContains)
                {
                    // still a name tag if the code looks it up on LCDs (TC [TC])
                    if (t.Type != "LCD" && t.Type != "PB")
                    {
                        // keep as block tag when used as a name tag on other blocks; TC [TC] is NameHasTc
                    }
                }

                string type = t.Type;
                if (type == null) type = GuessTypeForTag(t.Value, bag);

                bag.Add(new RecipeFinding
                {
                    Kind = "tag", Type = type, Tag = t.Value, TagIn = tagIn, CdMatch = cdMatch, Confident = confident, Why = why,
                    File = t.File, Line = t.Line,
                    Note = NoteAt(t.File, t.Line, "tag " + t.Value + " is read from " + tagIn + (cdMatch == "contains" ? " (contains)" : ""))
                });
            }
        }

        static string GuessTypeForTag(string tag, FindingBag bag)
        {
            var t = (tag ?? "").ToLowerInvariant();
            if (t.Contains("lcd") || t.Contains("menu") || t == "[tc]" || t.Contains("tc_menu")) return "LCD";
            if (t.Contains("cockpit") || t.Contains("gimbal cockpit")) return "Cockpit";
            if (t.Contains("ray") || t.Contains("cam")) return "Camera";
            if (t.Contains("backup") || t.Contains("batt")) return "Battery";
            if (t.Contains("home") || t.Contains("trigger") || t.Contains("pad") || t.Contains("connector")) return "ShipConnector";
            if (t.Contains("ref")) return "Remote";
            if (t.Contains("mother")) return "PB";
            return null;
        }

        static bool IsRuntimeSection(string section)
        {
            if (string.IsNullOrWhiteSpace(section)) return true;
            if (RuntimeSections.Contains(section.Trim())) return true;
            if (Regex.IsMatch(section.Trim(), @"^Missile\s+\d+$", RegexOptions.IgnoreCase)) return true;
            return false;
        }

        static void FinishIni(FindingBag bag, Dictionary<string, string> symbols, Dictionary<string, string> numbers, Manifest manifest, RecipeScanResult result)
        {
            var sections = new Dictionary<string, List<IniRead>>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in bag.Ini)
            {
                if (string.IsNullOrEmpty(r.Section) || string.IsNullOrEmpty(r.Key)) continue;
                if (IsRuntimeSection(r.Section))
                {
                    if (!result.SkippedSections.Contains(r.Section, StringComparer.OrdinalIgnoreCase)) result.SkippedSections.Add(r.Section);
                    continue;
                }
                List<IniRead> list;
                if (!sections.TryGetValue(r.Section, out list)) { list = new List<IniRead>(); sections[r.Section] = list; }
                var existing = list.FirstOrDefault(x => string.Equals(x.Key, r.Key, StringComparison.OrdinalIgnoreCase));
                if (existing == null) list.Add(r);
                else
                {
                    if (existing.Default == null) existing.Default = r.Default;
                    existing.Written |= r.Written;
                }
            }

            foreach (var kv in sections)
            {
                var section = kv.Key;
                bool owned = manifest == null || manifest.CustomData == null || manifest.CustomData.Count == 0 || IniSections.Matches(section, manifest.CustomData);
                var lines = new List<string>();
                bool anyDefault = false;
                foreach (var k in kv.Value)
                {
                    if (k.Default != null) { lines.Add(k.Key + "=" + k.Default); anyDefault = true; }
                    else lines.Add(k.Key + "=");
                }
                var first = kv.Value[0];
                bool confident = owned && anyDefault;
                string why = null;
                if (!owned) { confident = false; why = "section [" + section + "] is read but not listed in the project manifest customData"; }
                else if (!anyDefault) { confident = false; why = "section [" + section + "] has keys the scanner could not give defaults for"; }

                // keys read but never written (MG ReportHit) stay in the item, with a note
                var readOnly = kv.Value.Where(x => !x.Written).Select(x => x.Key).ToList();
                var note = NoteAt(first.File, first.Line, "Custom Data [" + section + "] keys " + string.Join(", ", kv.Value.Select(x => x.Key)));
                if (readOnly.Count > 0) note += " Read but not written by this script: " + string.Join(", ", readOnly) + ".";

                bag.Add(new RecipeFinding
                {
                    Kind = "customData", Section = section, Text = string.Join("\n", lines), Confident = confident, Why = why,
                    File = first.File, Line = first.Line, Note = note
                });

                // tag / group defaults stored as INI values
                foreach (var k in kv.Value)
                {
                    if (k.Default == null) continue;
                    var key = k.Key ?? "";
                    bool groupKey = key.IndexOf("Group", StringComparison.OrdinalIgnoreCase) >= 0
                        || string.Equals(key, "Dock", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(key, "Trigger", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(key, "LPad", StringComparison.OrdinalIgnoreCase);
                    if (groupKey && k.Default.Length > 1 && k.Default != "True" && k.Default != "False" && !k.Default.StartsWith("[")
                        && !string.Equals(k.Default, key, StringComparison.OrdinalIgnoreCase))
                    {
                        var gname = k.Default;
                        if (key.IndexOf("Missile", StringComparison.OrdinalIgnoreCase) >= 0 && !gname.EndsWith(" 1")) gname = gname + " 1";
                        bag.Add(new RecipeFinding
                        {
                            Kind = "group", Group = gname, Confident = true, File = k.File, Line = k.Line,
                            Note = NoteAt(k.File, k.Line, "INI " + key + " default group " + gname)
                        });
                    }
                }
            }
        }
    }
}
