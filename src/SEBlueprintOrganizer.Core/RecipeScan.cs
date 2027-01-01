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
        public string Kind;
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
        public string Why;
        public string Note;
        public string File;
        public int Line;
        /// <summary>required, optional, review, or excluded. Set by inference, then by a user decision.</summary>
        public string Need;
        public string NeedReason;
        public string NeedFile;
        public int NeedLine;
        public bool UserDecided;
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
    /// Reads a Space Engineers script project's C# and lists what the script looks up on the grid.
    /// Helper methods are followed by what their bodies do, not by the names used in one script.
    /// </summary>
    public static class RecipeScanner
    {
        public const int Version = 8;
        static readonly Dictionary<string, string> ScanTexts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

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
            { "IMyDoor", "Door" }, { "IMyPistonBase", "Piston" }, { "IMyCargoContainer", "Cargo" },
            { "IMyShipDrill", "Drill" }, { "IMyShipGrinder", "Grinder" }, { "IMyAirVent", "AirVent" },
            { "IMyVirtualMass", "Mass" }, { "IMyJumpDrive", "JumpDrive" }, { "IMyMotorSuspension", "Wheel" },
            { "IMyShipToolBase", "ShipTool" }, { "IMyMechanicalConnectionBlock", "Mechanical" },
            { "IMyEventControllerBlock", "EventController" }, { "IMyDefensiveCombatBlock", "AIDefensive" },
        };

        static readonly HashSet<string> SkipTypes = new HashSet<string>(StringComparer.Ordinal)
        {
            "IMyTerminalBlock", "IMyFunctionalBlock", "IMyEntity", "IMyCubeBlock", "IMySlimBlock", "IMyCubeGrid"
        };

        // Documented runtime sections. Used only when the code does not already show the section is runtime state.
        static readonly HashSet<string> RuntimeFallback = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Command", "GPS Library", "MenuHold"
        };

        public static RecipeScanResult ScanProject(string folder, Manifest manifest = null, Action<string> progress = null)
        {
            return ScanFiles(CollectSources(folder, progress), manifest, progress);
        }

        public static RecipeScanResult ScanPacked(string source, Manifest manifest = null, Action<string> progress = null)
        {
            return ScanFiles(SplitPacked(source ?? ""), manifest, progress);
        }

        public static RecipeScanResult ScanFiles(IList<RecipeSourceFile> files, Manifest manifest = null, Action<string> progress = null)
        {
            var result = new RecipeScanResult();
            if (files == null || files.Count == 0) { result.Error = "no C# source found"; result.SourceHash = HashOf(""); return result; }
            var stripped = new List<RecipeSourceFile>();
            var hashSrc = new StringBuilder();
            foreach (var f in files.OrderBy(x => x.Path ?? "", StringComparer.OrdinalIgnoreCase))
            {
                var text = StripComments(f.Text ?? "");
                stripped.Add(new RecipeSourceFile { Path = f.Path, Text = text });
                result.Files.Add(f.Path ?? "");
                hashSrc.Append(f.Path ?? "").Append('\n').Append(f.Text ?? "").Append('\n');
            }
            result.SourceHash = HashOf(hashSrc.ToString());

            var symbols = new Dictionary<string, string>(StringComparer.Ordinal);
            var numbers = new Dictionary<string, string>(StringComparer.Ordinal);
            var lists = new Dictionary<string, string>(StringComparer.Ordinal);
            ScanTexts.Clear();
            foreach (var f in stripped) ScanTexts[f.Path ?? ""] = f.Text ?? "";
            var methods = new List<MethodInfo>();
            foreach (var f in stripped)
            {
                CollectSymbols(f.Text, symbols, numbers);
                CollectLists(f.Text, lists);
                methods.AddRange(FindMethods(f));
            }
            ResolveAliases(stripped, symbols);
            ResolveFieldRefs(stripped, symbols);
            ClassifyHelpers(methods);
            ClassifyKeepHelpers(methods);
            ClassifyIniWrappers(methods);
            BindMethodParams(stripped, methods, symbols);

            var bag = new FindingBag();
            bag.Sources = stripped;
            foreach (var f in stripped)
            {
                if (progress != null) progress("Scanning " + (f.Path ?? "source"));
                ScanFile(f, symbols, numbers, lists, methods, bag);
            }
            FinishTags(bag);
            FillDefaultsFromAssignedFields(bag, symbols);
            FinishIni(bag, methods, manifest, result);
            LateGroupReads(bag, symbols, lists);
            DropEmptyFindings(bag);
            DropWeakerTagTypes(bag);
            result.Findings = bag.Items;
            if (manifest != null && !string.IsNullOrWhiteSpace(manifest.PbTag ?? manifest.Code))
            {
                var tag = string.IsNullOrWhiteSpace(manifest.PbTag) ? "[" + manifest.Code.Trim() + "]" : manifest.PbTag.Trim();
                bag.Add(new RecipeFinding
                {
                    Kind = "pbTag", PbName = "PB " + tag, Confident = true,
                    Note = "Scan: project pbTag " + tag + " marks the programmable block that runs this script.",
                    File = "blueprint-organizer.json"
                });
            }
            result.Findings = bag.Items;
            RecipeInfer.Decide(result, stripped);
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
            if (matches.Count == 0) { files.Add(new RecipeSourceFile { Path = "packed.cs", Text = source }); return files; }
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
                    { sb.Append(src[i] == '\n' ? '\n' : ' '); i++; }
                    if (i < src.Length) { sb.Append(' '); sb.Append(' '); i += 2; }
                    continue;
                }
                sb.Append(c); i++;
            }
            return sb.ToString();
        }

        class MethodInfo
        {
            public string Name, Body, File;
            public List<string> Params = new List<string>();
            public int Line;
            public string Role; // iniRead, iniWrite, nameTag, cdLine, cdContains, typeCheck, indexOf
            public int SectionArg = -1, KeyArg = -1, DefaultArg = -1, TagArg = -1, TextArg = -1;
            public string SectionExpr, KeyExpr, DefaultExpr;
            public int BodyAt, BodyEnd;
            public bool NameViaCall;
            public List<Dictionary<string, string>> Bound;
        }

        class GroupLookup { public string File; public int Line; public string Arg; }

        class FindingBag
        {
            public List<RecipeFinding> Items = new List<RecipeFinding>();
            readonly HashSet<string> _keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public List<IniRead> Ini = new List<IniRead>();
            public List<TagUse> Tags = new List<TagUse>();
            public HashSet<string> GroupVars = new HashSet<string>(StringComparer.Ordinal);
            public List<GroupLookup> GroupLookups = new List<GroupLookup>();
            public HashSet<string> PrefixVars = new HashSet<string>(StringComparer.Ordinal);
            public HashSet<string> NameVars = new HashSet<string>(StringComparer.Ordinal);
            public HashSet<string> StorageSections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public List<RecipeSourceFile> Sources = new List<RecipeSourceFile>();
            public void Add(RecipeFinding f)
            {
                if (f == null) return;
                if (!_keys.Add(f.Key + "|" + f.Confident)) return;
                Items.Add(f);
            }
        }

        class IniRead
        {
            public string Section, Key, Default, File, AssignedTo;
            public int Line;
            public bool Written;
            public bool Migration;
        }

        class TagUse
        {
            public string Value, File, Type;
            public int Line;
            public bool Name, CdLine, CdContains;
        }

        static void CollectSymbols(string text, Dictionary<string, string> symbols, Dictionary<string, string> numbers)
        {
            foreach (Match m in Regex.Matches(text, @"(?:const\s+)?string\s+([^;]+);"))
                foreach (Match a in Regex.Matches(m.Groups[1].Value, @"([A-Za-z_][A-Za-z0-9_]*)\s*=\s*""((?:\\.|[^""\\])*)"""))
                    symbols[a.Groups[1].Value] = Unescape(a.Groups[2].Value);
            foreach (Match m in Regex.Matches(text, @"const\s+bool\s+([^;]+);"))
                foreach (Match a in Regex.Matches(m.Groups[1].Value, @"([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(true|false)", RegexOptions.IgnoreCase))
                    numbers[a.Groups[1].Value] = a.Groups[2].Value.Equals("true", StringComparison.OrdinalIgnoreCase) ? "True" : "False";
            foreach (Match m in Regex.Matches(text, @"(?:const\s+)?(?:double|float|int)\s+([^;]+);"))
                foreach (Match a in Regex.Matches(m.Groups[1].Value, @"([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(-?[0-9]+(?:\.[0-9]+)?)"))
                    numbers[a.Groups[1].Value] = a.Groups[2].Value;
            foreach (Match m in Regex.Matches(text, @"([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(?:[A-Za-z_][A-Za-z0-9_]*\.)?PositiveInfinity"))
                numbers[m.Groups[1].Value] = "Infinity";
            foreach (Match m in Regex.Matches(text, @"(?:const\s+)?double\s+([A-Za-z_][A-Za-z0-9_]*)\s*=\s*[A-Za-z_][A-Za-z0-9_\.]*Inf\b"))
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

        static void ResolveFieldRefs(List<RecipeSourceFile> files, Dictionary<string, string> symbols)
        {
            for (int pass = 0; pass < 4; pass++)
            {
                foreach (var f in files)
                {
                    foreach (Match m in Regex.Matches(f.Text ?? "", @"string\s+([A-Za-z_][A-Za-z0-9_]*)\s*=\s*([A-Za-z_][A-Za-z0-9_\.]*)\s*;"))
                    {
                        string v;
                        if (!symbols.ContainsKey(m.Groups[1].Value) && symbols.TryGetValue(LastId(m.Groups[2].Value), out v))
                            symbols[m.Groups[1].Value] = v;
                    }
                    foreach (Match m in Regex.Matches(f.Text ?? "", @"([A-Za-z_][A-Za-z0-9_]*)\s*=\s*([A-Za-z_][A-Za-z0-9_]*\.[A-Za-z_][A-Za-z0-9_]*)\s*;"))
                    {
                        string v;
                        if (symbols.TryGetValue(LastId(m.Groups[2].Value), out v))
                            symbols[m.Groups[1].Value] = v;
                    }
                }
            }
        }

        static string LocalImy(string text, string name)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(name)) return null;
            var decl = Regex.Match(text, @"\b(IMy[A-Za-z0-9]+)\s+" + Regex.Escape(name) + @"\b");
            if (decl.Success) return decl.Groups[1].Value;
            var cast = Regex.Match(text, @"\b" + Regex.Escape(name) + @"\s*=\s*[^;\n]*\bas\s+(IMy[A-Za-z0-9]+)");
            return cast.Success ? cast.Groups[1].Value : null;
        }

        static string LastId(string expr)
        {
            var m = Regex.Match(expr ?? "", @"([A-Za-z_][A-Za-z0-9_]*)$");
            return m.Success ? m.Groups[1].Value : expr;
        }

        static void ClassifyKeepHelpers(List<MethodInfo> methods)
        {
            foreach (var m in methods)
            {
                if ((m.Role != null && m.Role != "indexOf") || m.Params.Count < 3) continue;
                if (m.Body.IndexOf("ContainsKey", StringComparison.Ordinal) < 0) continue;
                bool callsRead = methods.Any(o => o.Role == "iniRead" && m.Body.IndexOf(o.Name + "(", StringComparison.Ordinal) >= 0);
                if (!callsRead && m.Body.IndexOf(".Get(", StringComparison.Ordinal) < 0) continue;
                m.Role = "iniRead";
                m.SectionArg = 0;
                m.KeyArg = 1;
                m.DefaultArg = m.Params.Count - 1;
            }
        }

        static void ClassifyIniWrappers(List<MethodInfo> methods)
        {
            for (int pass = 0; pass < 3; pass++)
            {
                foreach (var m in methods)
                {
                    if (m.Role != null || m.Body == null) continue;
                    foreach (var inner in methods)
                    {
                        if (inner.Role != "iniRead" && inner.Role != "iniWrite") continue;
                        var call = Regex.Match(m.Body, @"\b" + Regex.Escape(inner.Name) + @"\s*\(([^)]*)\)");
                        if (!call.Success) continue;
                        var args = SplitArgs(call.Groups[1].Value);
                        int secArg = inner.SectionArg >= 0 && inner.SectionArg < args.Count ? ParamIndex(m, args[inner.SectionArg]) : -1;
                        int keyArg = inner.KeyArg >= 0 && inner.KeyArg < args.Count ? ParamIndex(m, args[inner.KeyArg]) : -1;
                        if (secArg < 0) continue;
                        if (keyArg < 0 && inner.KeyArg >= 0 && inner.KeyArg < args.Count && args[inner.KeyArg].IndexOf('"') < 0) continue;
                        m.Role = inner.Role;
                        m.SectionArg = secArg;
                        m.KeyArg = keyArg;
                        m.DefaultArg = inner.DefaultArg >= 0 && inner.DefaultArg < args.Count ? ParamIndex(m, args[inner.DefaultArg]) : -1;
                        m.SectionExpr = args[inner.SectionArg];
                        m.KeyExpr = args[inner.KeyArg];
                        if (inner.DefaultArg >= 0 && inner.DefaultArg < args.Count) m.DefaultExpr = args[inner.DefaultArg];
                        break;
                    }
                }
            }
        }

        static void BindMethodParams(List<RecipeSourceFile> files, List<MethodInfo> methods, Dictionary<string, string> symbols)
        {
            foreach (var m in methods) m.Bound = new List<Dictionary<string, string>>();
            for (int pass = 0; pass < 4; pass++)
            {
                foreach (var m in methods)
                {
                    foreach (var f in files)
                    {
                        var text = f.Text ?? "";
                        int search = 0;
                        while (search < text.Length)
                        {
                            int at = text.IndexOf(m.Name, search, StringComparison.Ordinal);
                            if (at < 0) break;
                            search = at + m.Name.Length;
                            if (at > 0 && (char.IsLetterOrDigit(text[at - 1]) || text[at - 1] == '_')) continue;
                            int p = search;
                            while (p < text.Length && char.IsWhiteSpace(text[p])) p++;
                            if (p >= text.Length || text[p] != '(') continue;
                            if (f.Path == m.File && Math.Abs(at - m.BodyAt) < 3) continue;
                            var args = ReadCallArgs(text, p);
                            if (args == null || args.Count != m.Params.Count) continue;
                            var map = new Dictionary<string, string>(StringComparer.Ordinal);
                            for (int i = 0; i < args.Count; i++)
                            {
                                var v = Resolve(args[i], symbols) ?? ResolveBound(args[i], methods, f.Path, at, symbols);
                                if (v != null) map[m.Params[i]] = v;
                            }
                            if (map.Count == 0) continue;
                            bool seen = m.Bound.Any(b => b.Count == map.Count && map.All(kv => { string o; return b.TryGetValue(kv.Key, out o) && o == kv.Value; }));
                            if (!seen) m.Bound.Add(map);
                        }
                    }
                }
            }
        }

        static void ResolveAliases(List<RecipeSourceFile> files, Dictionary<string, string> symbols)
        {
            foreach (var f in files)
            {
                foreach (Match m in Regex.Matches(f.Text, @"string\s+([A-Za-z_][A-Za-z0-9_]*)\s*=>\s*([A-Za-z_][A-Za-z0-9_]*)"))
                {
                    string v;
                    if (symbols.TryGetValue(m.Groups[2].Value, out v)) symbols[m.Groups[1].Value] = v;
                }
            }
        }

        static List<MethodInfo> FindMethods(RecipeSourceFile f)
        {
            var list = new List<MethodInfo>();
            var text = f.Text ?? "";
            for (int i = 0; i < text.Length; i++)
            {
                if (text[i] != '(') continue;
                int nameEnd = i - 1;
                while (nameEnd >= 0 && char.IsWhiteSpace(text[nameEnd])) nameEnd--;
                int nameStart = nameEnd;
                while (nameStart >= 0 && (char.IsLetterOrDigit(text[nameStart]) || text[nameStart] == '_')) nameStart--;
                nameStart++;
                // Generic methods are written Name<T>(...): step back over the type argument list.
                if (nameStart > nameEnd && nameEnd >= 0 && text[nameEnd] == '>')
                {
                    int lt = text.LastIndexOf('<', nameEnd);
                    if (lt > 0)
                    {
                        nameEnd = lt - 1;
                        while (nameEnd >= 0 && char.IsWhiteSpace(text[nameEnd])) nameEnd--;
                        nameStart = nameEnd;
                        while (nameStart >= 0 && (char.IsLetterOrDigit(text[nameStart]) || text[nameStart] == '_')) nameStart--;
                        nameStart++;
                    }
                }
                if (nameStart > nameEnd) continue;
                var name = text.Substring(nameStart, nameEnd - nameStart + 1);
                if (name == "if" || name == "while" || name == "for" || name == "foreach" || name == "switch" || name == "using" || name == "catch" || name == "lock") continue;
                int close = text.IndexOf(')', i);
                if (close < 0 || close - i > 400) continue;
                int after = close + 1;
                while (after < text.Length && char.IsWhiteSpace(text[after])) after++;
                if (after + 5 < text.Length && text.Substring(after, 5) == "where")
                {
                    int brace = text.IndexOf('{', after);
                    if (brace < 0 || brace - after > 200) continue;
                    after = brace;
                }
                string body = "";
                if (after < text.Length && text[after] == '{') body = BraceBody(text, after);
                else if (after + 1 < text.Length && text[after] == '=' && text[after + 1] == '>')
                {
                    int end = text.IndexOf(';', after);
                    body = end > 0 ? text.Substring(nameStart, end - nameStart) : "";
                }
                else continue;
                if (body.Length == 0 || body.Length > 2500) continue;
                // A call site is not a declaration: the token before the name must look like a return type.
                int before = nameStart - 1;
                while (before >= 0 && char.IsWhiteSpace(text[before])) before--;
                if (before < 0 || !(char.IsLetterOrDigit(text[before]) || text[before] == '>' || text[before] == ']')) continue;
                var info = new MethodInfo { Name = name, Body = body, File = f.Path, Line = LineOf(text, nameStart), BodyAt = nameStart, BodyEnd = after + body.Length };
                foreach (var p in SplitArgs(text.Substring(i + 1, close - i - 1)))
                {
                    var id = Regex.Match(p.Trim(), @"([A-Za-z_][A-Za-z0-9_]*)\s*$");
                    if (id.Success) info.Params.Add(id.Groups[1].Value);
                }
                list.Add(info);
                i = close;
            }
            return list;
        }

        static string BraceBody(string text, int open)
        {
            if (open < 0 || open >= text.Length || text[open] != '{') return "";
            int depth = 0;
            for (int i = open; i < text.Length; i++)
            {
                if (text[i] == '{') depth++;
                else if (text[i] == '}') { depth--; if (depth == 0) return text.Substring(open, i - open + 1); }
            }
            return "";
        }

        static void ClassifyHelpers(List<MethodInfo> methods)
        {
            foreach (var m in methods)
            {
                var b = m.Body;
                var get = Regex.Match(b, @"\.Get\s*\(\s*([^,]+),\s*([^)]+)\)");
                if (get.Success && (ParamIndex(m, get.Groups[1].Value) >= 0 || ParamIndex(m, get.Groups[2].Value) >= 0))
                {
                    m.Role = "iniRead";
                    m.SectionArg = ParamIndex(m, get.Groups[1].Value);
                    m.KeyArg = ParamIndex(m, get.Groups[2].Value);
                    m.SectionExpr = get.Groups[1].Value.Trim();
                    m.KeyExpr = get.Groups[2].Value.Trim();
                    var def = Regex.Match(b, @"\.(?:ToString|ToBoolean|ToDouble|ToInt32|ToSingle)\s*\(\s*([^)]*)\)");
                    if (def.Success) { m.DefaultArg = ParamIndex(m, def.Groups[1].Value); m.DefaultExpr = def.Groups[1].Value.Trim(); }
                    continue;
                }
                var set = Regex.Match(b, @"\.Set\s*\(\s*([^,]+),\s*([^,]+),");
                if (set.Success && b.IndexOf(".Get(", StringComparison.Ordinal) < 0 && (ParamIndex(m, set.Groups[1].Value) >= 0 || ParamIndex(m, set.Groups[2].Value) >= 0))
                {
                    m.Role = "iniWrite";
                    m.SectionArg = ParamIndex(m, set.Groups[1].Value);
                    m.KeyArg = ParamIndex(m, set.Groups[2].Value);
                    continue;
                }
                if (Regex.IsMatch(b, @"Split\s*\(\s*'\\n'|Split\s*\(\s*""\\n""|IndexOf\s*\(\s*'\\n'") && b.IndexOf("==", StringComparison.Ordinal) >= 0)
                {
                    m.Role = "cdLine";
                    m.TagArg = m.Params.Count > 1 ? 1 : 0;
                    continue;
                }
                if (b.IndexOf("CustomData", StringComparison.Ordinal) >= 0 && b.IndexOf("Contains", StringComparison.Ordinal) >= 0)
                {
                    m.Role = "cdContains";
                    m.TagArg = m.Params.Count - 1;
                    continue;
                }
                if ((b.IndexOf("IndexOf", StringComparison.Ordinal) >= 0 || Regex.IsMatch(b, @"\bContains\s*\(")) && m.Params.Count >= 1)
                {
                    m.Role = "indexOf";
                    m.TextArg = 0;
                    m.TagArg = m.Params.Count > 1 ? 1 : 0;
                    continue;
                }
                // A generic type test is `block is T` or `block as T`. The `<T>` is on the method, not always in the body.
                if (Regex.IsMatch(b, @"\bis\s+T\b|\bas\s+T\b"))
                    m.Role = "typeCheck";
            }
            foreach (var m in methods)
            {
                if (m.Role != null) continue;
                foreach (var inner in methods)
                {
                    if (inner.Role != "indexOf" && inner.Role != "cdContains" && inner.Role != "nameTag") continue;
                    var call = Regex.Match(m.Body, @"\b" + Regex.Escape(inner.Name) + @"\s*\(([^)]*)\)");
                    if (!call.Success) continue;
                    var args = SplitArgs(call.Groups[1].Value);
                    int innerTag = inner.TagArg;
                    if (innerTag >= args.Count && args.Count == inner.Params.Count - 1) innerTag--;
                    if (innerTag < 0 || innerTag >= args.Count) continue;
                    int tagParam = ParamIndex(m, args[innerTag]);
                    if (tagParam < 0) continue;
                    m.Role = inner.Role;
                    m.TagArg = tagParam;
                    m.TextArg = 0;
                    m.NameViaCall = inner.Role == "indexOf";
                    break;
                }
            }
        }

        static int ParamIndex(MethodInfo m, string expr)
        {
            expr = (expr ?? "").Trim();
            for (int i = 0; i < m.Params.Count; i++)
                if (expr == m.Params[i] || expr.EndsWith("." + m.Params[i])) return i;
            return -1;
        }

        static void ScanFile(RecipeSourceFile f, Dictionary<string, string> symbols, Dictionary<string, string> numbers, Dictionary<string, string> lists, List<MethodInfo> methods, FindingBag bag)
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
            // A helper that fills a typed list collects that block type.
            foreach (Match m in Regex.Matches(text, @"\b([A-Za-z_][A-Za-z0-9_]*)\s*\(\s*([A-Za-z_][A-Za-z0-9_]*)\s*[,)]"))
            {
                string imy;
                if (!lists.TryGetValue(m.Groups[2].Value, out imy)) continue;
                var helper = methods.FirstOrDefault(x => x.Name == m.Groups[1].Value && x.File == file);
                if (helper == null) helper = methods.FirstOrDefault(x => x.Name == m.Groups[1].Value);
                if (helper == null || helper.Body == null) continue;
                if (helper.Body.IndexOf(".Add(", StringComparison.Ordinal) < 0 && helper.Body.IndexOf("as T", StringComparison.Ordinal) < 0) continue;
                AddType(bag, imy, file, LineOf(text, m.Index), m.Groups[1].Value + " fills " + m.Groups[2].Value);
            }
            foreach (Match m in Regex.Matches(text, @"\b(?:as|is)\s+(IMy[A-Za-z0-9]+)"))
                AddType(bag, m.Groups[1].Value, file, LineOf(text, m.Index), "type check " + m.Groups[1].Value);
            foreach (var helper in methods.Where(x => x.Role == "typeCheck"))
                foreach (Match m in Regex.Matches(text, @"\b" + helper.Name + @"\s*<\s*(IMy[A-Za-z0-9]+)\s*>"))
                    AddType(bag, m.Groups[1].Value, file, LineOf(text, m.Index), helper.Name + "<" + m.Groups[1].Value + ">");

            foreach (Match m in Regex.Matches(text, @"GetBlockWithName\s*\(\s*([^)]+)\)"))
            {
                var name = Resolve(m.Groups[1].Value, symbols);
                int line = LineOf(text, m.Index);
                if (name != null) bag.Add(Find("name", file, line, true, null, "GetBlockWithName looks up " + name, name: name));
                else bag.Add(Find("name", file, line, false, "block name is not a constant", "GetBlockWithName with an unresolved name"));
            }
            foreach (Match m in Regex.Matches(text, @"GetBlockGroupWithName\s*\(\s*([^)]+)\)"))
            {
                var expr = m.Groups[1].Value.Trim();
                var name = Resolve(expr, symbols);
                int line = LineOf(text, m.Index);
                var id = Regex.Match(expr, @"([A-Za-z_][A-Za-z0-9_]*)$");
                if (id.Success) bag.GroupVars.Add(id.Groups[1].Value);
                if (!string.IsNullOrEmpty(name)) bag.Add(Find("group", file, line, true, null, "GetBlockGroupWithName looks up group " + name, group: name));
                else bag.GroupLookups.Add(new GroupLookup { File = file, Line = line, Arg = expr });
            }

            // Prefix plus a parsed number: StartsWith(prefix + " ") and the rest is read as an integer.
            foreach (Match m in Regex.Matches(text, @"StartsWith\s*\(\s*([^+\)]+)\+\s*"" """))
            {
                int line = LineOf(text, m.Index);
                var window = text.Substring(m.Index, Math.Min(280, text.Length - m.Index));
                if (window.IndexOf("TryParse", StringComparison.Ordinal) < 0 && window.IndexOf("int.Parse", StringComparison.Ordinal) < 0) continue;
                var prefixExpr = m.Groups[1].Value.Trim();
                var prefixId = Regex.Match(prefixExpr, @"([A-Za-z_][A-Za-z0-9_]*)$");
                if (prefixId.Success) bag.PrefixVars.Add(prefixId.Groups[1].Value);
                var prefix = Resolve(prefixExpr, symbols);
                if (!string.IsNullOrEmpty(prefix))
                    bag.Add(Find("group", file, line, true, null, "groups named " + prefix + " plus a number", group: prefix + " 1"));
                else
                    bag.Add(Find("group", file, line, false, "numbered group prefix is not a constant", "numbered group with an unresolved prefix"));
            }

            CollectExactNames(text, file, symbols, lists, bag);
            CollectGroupReads(text, file, symbols, lists, methods, bag);
            CollectDirectTags(text, file, symbols, lists, bag);
            CollectHelperCalls(text, file, symbols, numbers, lists, methods, bag);
            CollectIniDirect(text, file, symbols, numbers, methods, bag);
            CollectSubtype(text, file, lists, bag);
            CollectNameContains(text, file, symbols, lists, bag);

            if (Regex.IsMatch(text, @"RegisterBroadcastListener|SendBroadcast\s*\(|\.SendBroadcast"))
                bag.Add(Find("igc", file, 1, false, "IGC is recorded for review and is not written into recipe.json", "script uses IGC"));

            foreach (var method in methods)
            {
                if (method.File != file || method.Body == null) continue;
                if (method.Body.IndexOf("Storage", StringComparison.Ordinal) < 0) continue;
                if (method.Body.IndexOf("TryParse", StringComparison.Ordinal) < 0 && method.Body.IndexOf(".Get(", StringComparison.Ordinal) < 0) continue;
                foreach (Match sm in Regex.Matches(method.Body, @"\.Get\s*\(\s*([^,]+),"))
                {
                    var sec = Resolve(sm.Groups[1].Value, symbols);
                    if (sec != null) bag.StorageSections.Add(sec);
                }
            }
        }

        static void CollectDirectTags(string text, string file, Dictionary<string, string> symbols, Dictionary<string, string> lists, FindingBag bag)
        {
                foreach (Match m in Regex.Matches(text, @"CustomName\s*\.\s*(?:Contains|IndexOf)\s*\(\s*([^,\)]+)"))
            {
                var id = Regex.Match(m.Groups[1].Value.Trim(), @"([A-Za-z_][A-Za-z0-9_]*)$");
                if (id.Success) bag.NameVars.Add(id.Groups[1].Value);
                AddTag(bag, Resolve(m.Groups[1].Value, symbols), TypeNear(text, m.Index, lists), file, LineOf(text, m.Index), true, false, false);
            }
            foreach (Match m in Regex.Matches(text, @"CustomData\s*\.\s*Contains\s*\(\s*([^)]+)\)"))
            {
                var expr = m.Groups[1].Value.Trim();
                var built = Regex.Match(expr, @"""\[""\s*\+\s*([^+\]]+)\s*\+\s*""\]""");
                string val = built.Success ? Bracket(Resolve(built.Groups[1].Value, symbols)) : Resolve(expr, symbols);
                AddTag(bag, val, TypeNear(text, m.Index, lists) ?? "PB", file, LineOf(text, m.Index), false, false, true);
            }
            foreach (Match m in Regex.Matches(text, @"CustomName\s*\.\s*ToLower(?:Invariant)?\s*\(\s*\)\s*\.\s*Contains\s*\(\s*([^)]+)\)"))
            {
                var id = Regex.Match(m.Groups[1].Value.Trim(), @"([A-Za-z_][A-Za-z0-9_]*)$");
                if (id.Success) bag.NameVars.Add(id.Groups[1].Value);
                AddTag(bag, Resolve(m.Groups[1].Value.Replace(".ToLower()", "").Replace(".ToLowerInvariant()", ""), symbols), TypeNear(text, m.Index, lists), file, LineOf(text, m.Index), true, false, false);
            }
            // A local copied from CustomName, then tested with IndexOf or Contains.
            foreach (Match m in Regex.Matches(text, @"\b([A-Za-z_][A-Za-z0-9_]*)\s*\.\s*(?:Contains|IndexOf)\s*\(\s*([^,\)]+)"))
            {
                var local = m.Groups[1].Value;
                if (local == "CustomName" || local == "CustomData") continue;
                if (!AssignedFrom(text, local, "CustomName")) continue;
                var id = Regex.Match(m.Groups[2].Value.Trim(), @"([A-Za-z_][A-Za-z0-9_]*)$");
                if (id.Success) bag.NameVars.Add(id.Groups[1].Value);
                var val = Resolve(m.Groups[2].Value, symbols);
                if (val == null)
                {
                    var lit = Regex.Match(m.Groups[2].Value, "\"([^\"]+)\"");
                    if (lit.Success) val = lit.Groups[1].Value;
                }
                AddTag(bag, val, TypeNear(text, m.Index, lists), file, LineOf(text, m.Index), true, false, false);
            }
        }

        static void CollectHelperCalls(string text, string file, Dictionary<string, string> symbols, Dictionary<string, string> numbers, Dictionary<string, string> lists, List<MethodInfo> methods, FindingBag bag)
        {
            foreach (var helper in methods)
            {
                if (helper.Role == null || helper.Role == "typeCheck") continue;
                int search = 0;
                while (search < text.Length)
                {
                    int at = text.IndexOf(helper.Name, search, StringComparison.Ordinal);
                    if (at < 0) break;
                    search = at + helper.Name.Length;
                    if (at > 0 && (char.IsLetterOrDigit(text[at - 1]) || text[at - 1] == '_')) continue;
                    int p = search;
                    while (p < text.Length && char.IsWhiteSpace(text[p])) p++;
                    if (p >= text.Length || text[p] != '(') continue;
                    // skip the method declaration itself
                    var before = text.Substring(Math.Max(0, at - 24), Math.Min(24, at));
                    if (Regex.IsMatch(before, @"(?:static|void|bool|string|double|int|float)\s+$")) continue;
                    var args = ReadCallArgs(text, p);
                    if (args == null) continue;
                    int line = LineOf(text, at);
                    int callAt = at;
                    if (helper.Role == "iniRead" || helper.Role == "iniWrite")
                    {
                        if (InsideHelperBody(methods, file, callAt, helper.Name)) continue;
                        var secs = ValuesAt(helper.SectionArg >= 0 && helper.SectionArg < args.Count ? args[helper.SectionArg] : helper.SectionExpr, methods, file, callAt, symbols, 0);
                        var keys = ValuesAt(helper.KeyArg >= 0 && helper.KeyArg < args.Count ? args[helper.KeyArg] : helper.KeyExpr, methods, file, callAt, symbols, 0);
                        string def = null;
                        if (helper.Role == "iniRead")
                        {
                            var defExpr = helper.DefaultArg >= 0 && helper.DefaultArg < args.Count ? args[helper.DefaultArg] : helper.DefaultExpr;
                            def = ResolveDefault(defExpr, methods, file, callAt, symbols, numbers);
                        }
                        if (secs.Count > 0 && keys.Count > 0)
                        {
                            var secExpr = helper.SectionArg >= 0 && helper.SectionArg < args.Count ? args[helper.SectionArg] : helper.SectionExpr;
                            foreach (var sec in secs)
                                foreach (var key in keys)
                                    bag.Ini.Add(new IniRead { Section = sec, Key = key, Default = def, File = file, Line = line, Written = helper.Role == "iniWrite", AssignedTo = AssignedName(text, callAt), Migration = IsMigrationCall(text, callAt) || (secExpr ?? "").IndexOf("Legacy", StringComparison.OrdinalIgnoreCase) >= 0 });
                        }
                        else if (helper.Role == "iniRead" && args.Count > 0)
                            bag.Add(Find("customData", file, line, false, "INI helper call whose section or key could not be resolved", helper.Name + " call"));
                    }
                    else if (helper.Role == "cdLine" || helper.Role == "cdContains" || helper.Role == "indexOf")
                    {
                        if (TagCallIsInsideHelper(methods, file, callAt, helper.Name)) continue;
                        int tagArg = helper.TagArg;
                        if (tagArg >= args.Count && args.Count == helper.Params.Count - 1) tagArg--;
                        var tag = ArgResolved(args, tagArg, symbols);
                        if (tag == null && tagArg >= 0 && tagArg < args.Count) tag = ResolveBound(args[tagArg], methods, file, callAt, symbols);
                        bool name = helper.Role == "indexOf" && CallLooksLikeName(text, callAt, args, helper);
                        bool cd = helper.Role != "indexOf" || CallLooksLikeCustomData(text, callAt, args, helper);
                        if (helper.Role == "cdLine") { name = false; cd = true; }
                        if (helper.Role == "cdContains") { name = false; cd = true; }
                        if (helper.Role == "indexOf" && !name && !cd)
                        {
                            // A string IndexOf helper: decide from the call site argument that is the haystack.
                            name = args.Count > 0 && args[0].IndexOf("CustomName", StringComparison.Ordinal) >= 0;
                            cd = args.Count > 0 && (args[0].IndexOf("CustomData", StringComparison.Ordinal) >= 0 || args[0].IndexOf("data", StringComparison.OrdinalIgnoreCase) >= 0);
                        }
                        if (!name && !cd && helper.Role == "indexOf")
                        {
                            var hay = args.Count > 0 ? args[0] : "";
                            var hayId = Regex.Match(hay, @"([A-Za-z_][A-Za-z0-9_]*)$");
                            if (hay.IndexOf("CustomName", StringComparison.Ordinal) >= 0 || (hayId.Success && AssignedFrom(text, hayId.Groups[1].Value, "CustomName"))) name = true;
                            else if (hay.IndexOf("CustomData", StringComparison.Ordinal) >= 0 || (hayId.Success && AssignedFrom(text, hayId.Groups[1].Value, "CustomData"))) cd = true;
                        }
                        if (!name && !cd) continue;
                        string tagType = null;
                        bool typedHay = false;
                        if (args.Count > 0)
                        {
                            var hay = Regex.Match(args[0], @"([A-Za-z_][A-Za-z0-9_]*)\s*\.\s*CustomName");
                            string imyHay;
                            if (hay.Success && lists.TryGetValue(hay.Groups[1].Value, out imyHay)) { typedHay = true; tagType = ShortType(imyHay); }
                            else if (hay.Success)
                            {
                                var local = LocalImy(text, hay.Groups[1].Value);
                                if (local != null) { typedHay = true; tagType = ShortType(local); }
                            }
                        }
                        foreach (var a in args)
                        {
                            var id = LastId(a.Trim());
                            string imy;
                            if (lists.TryGetValue(id, out imy)) { typedHay = true; tagType = ShortType(imy); if (tagType != null) break; }
                        }
                        var useType = typedHay ? tagType : TypeNear(text, callAt, lists);
                        if (useType == "Cockpit" && text.IndexOf("IMyTextSurfaceProvider", StringComparison.Ordinal) >= 0)
                        {
                            var back = text.Substring(Math.Max(0, callAt - 900), Math.Min(900, callAt));
                            int cast = back.LastIndexOf("as IMyCockpit", StringComparison.Ordinal);
                            if (cast >= 0 && Regex.IsMatch(back.Substring(cast), @"!=\s*null[\s\S]{0,500}continue")) useType = "LCD";
                        }
                        AddTag(bag, tag, useType, file, line, name, helper.Role == "cdLine", helper.Role == "cdContains" || (cd && helper.Role != "cdLine"));
                    }
                }
            }
        }

        static bool CallLooksLikeName(string text, int at, List<string> args, MethodInfo helper)
        {
            if (helper.TextArg >= 0 && helper.TextArg < args.Count && args[helper.TextArg].IndexOf("CustomName", StringComparison.Ordinal) >= 0) return true;
            if (helper.NameViaCall) return true;
            var window = text.Substring(Math.Max(0, at - 80), Math.Min(80, at));
            return window.IndexOf("CustomName", StringComparison.Ordinal) >= 0;
        }

        static bool CallLooksLikeCustomData(string text, int at, List<string> args, MethodInfo helper)
        {
            if (helper.TextArg >= 0 && helper.TextArg < args.Count && args[helper.TextArg].IndexOf("CustomData", StringComparison.Ordinal) >= 0) return true;
            var window = text.Substring(Math.Max(0, at - 80), Math.Min(120, at));
            return window.IndexOf("CustomData", StringComparison.Ordinal) >= 0;
        }

        static void CollectIniDirect(string text, string file, Dictionary<string, string> symbols, Dictionary<string, string> numbers, List<MethodInfo> methods, FindingBag bag)
        {
            foreach (Match m in Regex.Matches(text, @"\.Get\s*\(\s*([^,]+),\s*([^)]+)\)\s*\.\s*(ToString|ToBoolean|ToDouble|ToInt32|ToInt64|ToSingle)\s*\(\s*([^)]*)\)"))
            {
                if (InsideIniHelper(methods, file, m.Index)) continue;
                var secs = ValuesAt(m.Groups[1].Value, methods, file, m.Index, symbols, 0);
                var keys = ValuesAt(m.Groups[2].Value, methods, file, m.Index, symbols, 0);
                var def = ResolveDefault(m.Groups[4].Value, methods, file, m.Index, symbols, numbers);
                if (def == null && m.Groups[3].Value == "ToBoolean" && string.IsNullOrWhiteSpace(m.Groups[4].Value)) def = "False";
                var assigned = AssignedName(text, m.Index);
                foreach (var sec in secs)
                    foreach (var key in keys)
                        bag.Ini.Add(new IniRead { Section = sec, Key = key, Default = def, File = file, Line = LineOf(text, m.Index), AssignedTo = assigned, Migration = IsMigrationCall(text, m.Index) || m.Groups[1].Value.IndexOf("Legacy", StringComparison.OrdinalIgnoreCase) >= 0 });
            }
            foreach (Match m in Regex.Matches(text, @"\.Set\s*\(\s*([^,]+),\s*([^,]+),"))
            {
                var sec = Resolve(m.Groups[1].Value, symbols);
                var key = Resolve(m.Groups[2].Value, symbols);
                if (sec != null && key != null)
                    bag.Ini.Add(new IniRead { Section = sec, Key = key, File = file, Line = LineOf(text, m.Index), Written = true });
            }
            foreach (Match m in Regex.Matches(text, @"\.Get\s*\(\s*([^,]+),\s*""([^""]+)""\s*\)"))
            {
                var sec = Resolve(m.Groups[1].Value, symbols);
                if (sec != null) bag.Ini.Add(new IniRead { Section = sec, Key = m.Groups[2].Value, File = file, Line = LineOf(text, m.Index), Migration = m.Groups[1].Value.IndexOf("Legacy", StringComparison.OrdinalIgnoreCase) >= 0 || IsMigrationCall(text, m.Index) });
            }
        }

        static string AssignedName(string text, int at)
        {
            int start = text.LastIndexOf('\n', Math.Max(0, at - 1));
            var line = text.Substring(start + 1, at - start - 1);
            var m = Regex.Match(line, @"([A-Za-z_][A-Za-z0-9_\.]*)\s*=\s*$");
            if (!m.Success) m = Regex.Match(line, @"([A-Za-z_][A-Za-z0-9_]*)\s*=\s*[^;]*$");
            if (!m.Success) return null;
            var id = m.Groups[1].Value;
            int dot = id.LastIndexOf('.');
            return dot >= 0 ? id.Substring(dot + 1) : id;
        }

        static void CollectSubtype(string text, string file, Dictionary<string, string> lists, FindingBag bag)
        {
            foreach (Match m in Regex.Matches(text, @"Subtype(?:Name|Id)[\s\S]{0,80}(?:Contains|IndexOf)\s*\(\s*""([^""]+)"""))
            {
                var sub = m.Groups[1].Value;
                var type = TypeNear(text, m.Index, lists);
                int line = LineOf(text, m.Index);
                if (type == null && Regex.IsMatch(text.Substring(Math.Max(0, m.Index - 200), Math.Min(200, m.Index)), @"IMyGasTank")) type = "Tank";
                if (type == "Tank")
                    bag.Add(Find("block", file, line, true, null, "subtype containing " + sub, type: type, subtype: sub));
                else
                    bag.Add(Find("block", file, line, false, "subtype check found, but the block type was not clearly a tank", "subtype " + sub, type: type, subtype: sub));
            }
        }

        static void CollectNameContains(string text, string file, Dictionary<string, string> symbols, Dictionary<string, string> lists, FindingBag bag)
        {
            foreach (Match m in Regex.Matches(text, @"CustomName\s*\.\s*(?:Contains|IndexOf)\s*\(\s*([^,\)]+)"))
            {
                var val = Resolve(m.Groups[1].Value, symbols);
                if (string.IsNullOrEmpty(val) || val.StartsWith("[")) continue;
                var type = TypeNear(text, m.Index, lists);
                int line = LineOf(text, m.Index);
                if (type != null)
                    bag.Add(Find("block", file, line, true, null, "name containing " + val, type: type, nameContains: val));
                else
                    bag.Add(Find("block", file, line, false, "name fragment found, but the block type was not clear", "name containing " + val, nameContains: val));
            }
        }

        static void AddType(FindingBag bag, string imy, string file, int line, string how)
        {
            var shortName = ShortType(imy);
            if (shortName == null) return;
            bag.Add(Find("block", file, line, true, null, how + " needs a " + shortName, type: shortName));
        }

        static void AddTag(FindingBag bag, string val, string type, string file, int line, bool name, bool cdLine, bool cdContains)
        {
            if (string.IsNullOrEmpty(val) || val.Length < 2) return;
            bag.Tags.Add(new TagUse { Value = val, Type = type, File = file, Line = line, Name = name, CdLine = cdLine, CdContains = cdContains });
        }

        static string TypeOfNameReceiver(string text, int at, Dictionary<string, string> lists)
        {
            int start = Math.Max(0, at - 80);
            var window = text.Substring(start, at - start);
            var m = Regex.Match(window, @"([A-Za-z_][A-Za-z0-9_]*)\s*\.\s*$");
            if (!m.Success) return null;
            var recv = m.Groups[1].Value;
            if (lists != null)
            {
                string imy;
                if (lists.TryGetValue(recv, out imy)) return ShortType(imy);
            }
            // The nearest declaration of the receiver before this comparison.
            var decl = Regex.Matches(text.Substring(0, at), @"\b(IMy[A-Za-z0-9]+)\s+" + Regex.Escape(recv) + @"\b");
            if (decl.Count > 0) return ShortType(decl[decl.Count - 1].Groups[1].Value);
            return null;
        }

        static string TypeNear(string text, int at, Dictionary<string, string> lists)
        {
            int start = Math.Max(0, at - 900);
            // Prefer a type test before this call. A later branch, such as the next block type, is not this tag's type.
            var before = text.Substring(start, at - start);
            var hits = Regex.Matches(before, @"\b(?:as|is)\s+(IMy[A-Za-z0-9]+)|\(\s*(IMy[A-Za-z0-9]+)\s*\)|<\s*(IMy[A-Za-z0-9]+)\s*>");
            for (int i = hits.Count - 1; i >= 0; i--)
            {
                // A type test that continues past non-matches does not describe the code after it.
                int hitAt = start + hits[i].Index;
                var afterHit = text.Substring(hitAt, Math.Min(400, at - hitAt));
                // `if (x != null) { ... continue; }` means the code after that block is not this type.
                // `if (x == null) continue;` means the code after it is this type.
                if (Regex.IsMatch(afterHit, @"!=\s*null[\s\S]{0,240}continue")) continue;
                var imy = hits[i].Groups[1].Success ? hits[i].Groups[1].Value : hits[i].Groups[2].Success ? hits[i].Groups[2].Value : hits[i].Groups[3].Value;
                var s = ShortType(imy);
                if (s != null) return s;
            }
            if (lists != null)
            {
                foreach (var kv in lists)
                    if (before.IndexOf(kv.Key, StringComparison.Ordinal) >= 0)
                    {
                        var s = ShortType(kv.Value);
                        if (s != null) return s;
                    }
            }
            return null;
        }

        static void FinishTags(FindingBag bag)
        {
            var grouped = new Dictionary<string, TagUse>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in bag.Tags)
            {
                if (string.IsNullOrEmpty(t.Value)) continue;
                TagUse g;
                var gk = t.Value + "\n" + (t.Type ?? "");
                if (!grouped.TryGetValue(gk, out g)) { grouped[gk] = t; continue; }
                g.Name |= t.Name; g.CdLine |= t.CdLine; g.CdContains |= t.CdContains;
                if (g.Type == null) g.Type = t.Type;
            }
            foreach (var t in grouped.Values)
            {
                string tagIn = null, cdMatch = null, why = null;
                bool confident = true;
                if (t.CdLine && t.Name) tagIn = "either";
                else if (t.CdLine) tagIn = "customData";
                else if (t.CdContains && t.Name) { tagIn = "either"; cdMatch = "contains"; }
                else if (t.CdContains) { tagIn = "customData"; cdMatch = "contains"; }
                else if (t.Name) tagIn = "name";
                else { confident = false; why = "tag found, but the scanner could not see where the code reads it"; tagIn = null; }
                if (t.Type == null) { confident = false; why = why ?? "tag found, but the block type it is tested on was not clear"; }
                bag.Add(new RecipeFinding
                {
                    Kind = "tag", Type = t.Type, Tag = t.Value, TagIn = tagIn, CdMatch = cdMatch, Confident = confident, Why = why,
                    File = t.File, Line = t.Line,
                    Note = NoteAt(t.File, t.Line, "tag " + t.Value + (tagIn != null ? " is read from " + tagIn : " needs review"))
                });
            }
        }

        static void FinishIni(FindingBag bag, List<MethodInfo> methods, Manifest manifest, RecipeScanResult result)
        {
            var sections = new Dictionary<string, List<IniRead>>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in bag.Ini)
            {
                if (string.IsNullOrEmpty(r.Section) || string.IsNullOrEmpty(r.Key)) continue;
                if (r.Migration || LegacySection(bag, r.Section)) continue;
                if (IsRuntime(r, bag))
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
                    if (string.IsNullOrEmpty(existing.Default)) existing.Default = r.Default;
                    existing.Written |= r.Written;
                    if (existing.AssignedTo == null) existing.AssignedTo = r.AssignedTo;
                }
            }
            foreach (var kv in sections)
            {
                bool owned = manifest == null || manifest.CustomData == null || manifest.CustomData.Count == 0 || IniSections.Matches(kv.Key, manifest.CustomData);
                var lines = new List<string>();
                bool anyDefault = false;
                foreach (var k in kv.Value)
                {
                    if (string.IsNullOrEmpty(k.Default)) continue;
                    lines.Add(k.Key + "=" + k.Default);
                    anyDefault = true;
                }
                var first = kv.Value[0];
                bool confident = owned && anyDefault && lines.Count > 0;
                string why = null;
                if (!owned) { confident = false; why = "section [" + kv.Key + "] is read but not listed in the project manifest customData"; }
                else if (!anyDefault) { confident = false; why = "section [" + kv.Key + "] has keys the scanner could not give defaults for"; }
                var readOnly = kv.Value.Where(x => !x.Written).Select(x => x.Key).Distinct().ToList();
                var note = NoteAt(first.File, first.Line, "Custom Data [" + kv.Key + "] keys " + string.Join(", ", kv.Value.Select(x => x.Key).Distinct()));
                if (readOnly.Count > 0) note += " Read but not written by this script: " + string.Join(", ", readOnly) + ".";
                bag.Add(new RecipeFinding { Kind = "customData", Section = kv.Key, Text = string.Join("\n", lines), Confident = confident, Why = why, File = first.File, Line = first.Line, Note = note });

                foreach (var k in kv.Value)
                {
                    if (k.Default == null || k.AssignedTo == null) continue;
                    if ((bag.GroupVars.Contains(k.AssignedTo) || UsedAsGroupArg(bag, k.AssignedTo) || GroupLookupUses(bag, k.AssignedTo)) && !k.Default.StartsWith("["))
                        bag.Add(Find("group", k.File, k.Line, true, null, "INI default used as a group name: " + k.Default, group: k.Default));
                    if (bag.PrefixVars.Contains(k.AssignedTo) && !k.Default.StartsWith("["))
                        bag.Add(Find("group", k.File, k.Line, true, null, "INI default used as a numbered group prefix: " + k.Default, group: k.Default + " 1"));
                    if (k.Default.StartsWith("[") && k.Default.EndsWith("]") && (bag.NameVars.Contains(k.AssignedTo) || UsedInNameTest(bag, k.AssignedTo))
                        && !bag.Tags.Any(t => string.Equals(t.Value, k.Default, StringComparison.OrdinalIgnoreCase) && t.Type != null))
                        AddTag(bag, k.Default, LcdIfSurfaceTag(bag, TypeOfNameVar(bag, k.AssignedTo)), k.File, k.Line, true, false, false);
                }
            }
            FinishTags(bag);
        }

        static void LinkIniDefaultsToUses(FindingBag bag, Dictionary<string, string> symbols) { }

        static void FillDefaultsFromAssignedFields(FindingBag bag, Dictionary<string, string> symbols)
        {
            foreach (var r in bag.Ini)
            {
                if (!string.IsNullOrEmpty(r.Default) || string.IsNullOrEmpty(r.AssignedTo)) continue;
                string v;
                if (symbols.TryGetValue(r.AssignedTo, out v)) r.Default = v;
            }
        }

        static void LateGroupReads(FindingBag bag, Dictionary<string, string> symbols, Dictionary<string, string> lists)
        {
            var groupOf = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var f in bag.Sources)
            {
                var text = f.Text ?? "";
                foreach (Match m in Regex.Matches(text, @"([A-Za-z_][A-Za-z0-9_]*)\s*=\s*[^;\n]*GetBlockGroupWithName\s*\(\s*([^)]+)\)"))
                {
                    var g = Resolve(m.Groups[2].Value, symbols);
                    if (g == null)
                    {
                        var id = LastId(m.Groups[2].Value);
                        var hit = bag.Ini.FirstOrDefault(x => x.AssignedTo == id && !string.IsNullOrEmpty(x.Default));
                        if (hit != null) g = hit.Default;
                    }
                    if (g != null) groupOf[m.Groups[1].Value] = g;
                }
            }
            foreach (var f in bag.Sources)
            {
                var text = f.Text ?? "";
                foreach (var kv in groupOf)
                {
                    foreach (Match m in Regex.Matches(text, @"\b" + Regex.Escape(kv.Key) + @"\s*(?:\?\.)?\s*\.\s*GetBlocks(?:OfType)?\s*(?:<\s*(IMy[A-Za-z0-9]+)\s*>)?\s*\(\s*([A-Za-z_][A-Za-z0-9_]*)"))
                    {
                        string imy = m.Groups[1].Success && m.Groups[1].Value.Length > 0 ? m.Groups[1].Value : null;
                        if (imy == null) lists.TryGetValue(m.Groups[2].Value, out imy);
                        var type = ShortType(imy);
                        int line = LineOf(text, m.Index);
                        if (type != null)
                            bag.Add(Find("block", f.Path, line, true, null, type + " read from group " + kv.Value, type: type, group: kv.Value));
                        else
                        {
                            var window = text.Substring(m.Index, Math.Min(500, text.Length - m.Index));
                            foreach (Match t in Regex.Matches(window, @"\bas\s+(IMy[A-Za-z0-9]+)"))
                            {
                                var st = ShortType(t.Groups[1].Value);
                                if (st != null) bag.Add(Find("block", f.Path, line, true, null, st + " read from group " + kv.Value, type: st, group: kv.Value));
                            }
                        }
                    }
                }
            }
        }

        static bool GroupLookupUses(FindingBag bag, string assigned)
        {
            if (string.IsNullOrEmpty(assigned) || bag.GroupLookups.Count == 0) return false;
            var names = new HashSet<string>(StringComparer.Ordinal) { assigned };
            foreach (var src in bag.Sources)
            {
                foreach (Match p in Regex.Matches(src.Text ?? "", @"\b([A-Za-z_][A-Za-z0-9_]*)\s*(?:=>|\{\s*get\s*\{\s*return)\s*" + Regex.Escape(assigned) + @"\b"))
                    names.Add(p.Groups[1].Value);
            }
            foreach (var g in bag.GroupLookups)
            {
                var arg = g.Arg ?? "";
                foreach (var n in names)
                    if (arg == n || arg.EndsWith("." + n, StringComparison.Ordinal)) return true;
            }
            // The lookup argument is a parameter, and a caller passes one of those names.
            var all = string.Join("\n", bag.Sources.Select(s => s.Text ?? ""));
            foreach (var g in bag.GroupLookups)
            {
                var id = Regex.Match(g.Arg ?? "", @"([A-Za-z_][A-Za-z0-9_]*)$");
                if (!id.Success) continue;
                foreach (var n in names)
                    if (Regex.IsMatch(all, @"\.\s*" + Regex.Escape(n) + @"\b") && Regex.IsMatch(all, @"\b" + Regex.Escape(id.Groups[1].Value) + @"\b"))
                        return names.Contains(n) && Regex.IsMatch(all, n);
            }
            return false;
        }

        static string LcdIfSurfaceTag(FindingBag bag, string type)
        {
            if (type != "Cockpit") return type;
            foreach (var src in bag.Sources)
            {
                var text = src.Text ?? "";
                if (text.IndexOf("IMyTextSurfaceProvider", StringComparison.Ordinal) < 0) continue;
                if (Regex.IsMatch(text, @"as\s+IMyCockpit[\s\S]{0,200}!=\s*null[\s\S]{0,500}continue")) return "LCD";
            }
            return type;
        }

        static void DropWeakerTagTypes(FindingBag bag)
        {
            // The same tag can be attached to a nearby type and to the type actually tested. Keep the tested type.
            foreach (var f in bag.Items.Where(x => x.Kind == "tag" && string.IsNullOrEmpty(x.Type)))
            {
                foreach (var src in bag.Sources)
                {
                    var text = src.Text ?? "";
                    int at = text.IndexOf(f.Tag ?? "___", StringComparison.OrdinalIgnoreCase);
                    if (at < 0) continue;
                    if (text.IndexOf("IMyTextSurfaceProvider", StringComparison.Ordinal) >= 0 && text.IndexOf("CustomName", StringComparison.Ordinal) >= 0)
                    { f.Type = "LCD"; break; }
                }
            }
            var typed = new HashSet<string>(bag.Items.Where(f => f.Kind == "tag" && !string.IsNullOrEmpty(f.Type) && f.Type != "Cockpit").Select(f => f.Tag ?? ""), StringComparer.OrdinalIgnoreCase);
            bag.Items.RemoveAll(f => f.Kind == "tag" && f.Type == "Cockpit" && typed.Contains(f.Tag ?? ""));
        }

        static void DropEmptyFindings(FindingBag bag)
        {
            bag.Items.RemoveAll(f =>
            {
                if (f.Kind == "group" && string.IsNullOrWhiteSpace(f.Group)) return true;
                if (f.Kind == "name" && string.IsNullOrWhiteSpace(f.Name)) return true;
                if (f.Kind == "customData" && string.IsNullOrWhiteSpace(f.Section)) return true;
                if (f.Kind == "tag" && string.IsNullOrWhiteSpace(f.Tag)) return true;
                if (f.Kind == "tag" && f.Tag != null && f.Tag.Trim().Length < 2) return true;
                if (f.Kind == "tag" && f.Tag != null && f.Tag.IndexOf('[') < 0 && f.Tag.IndexOf('-') < 0 && f.Tag.IndexOf('_') < 0) return true;
                return false;
            });
        }

        static bool UsedAsGroupArg(FindingBag bag, string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            foreach (var f in bag.Sources)
                if (Regex.IsMatch(f.Text ?? "", @"GetBlockGroupWithName\s*\(\s*(?:[A-Za-z_][A-Za-z0-9_]*\.)?" + Regex.Escape(name) + @"\s*\)")) return true;
            return false;
        }

        static string TypeOfNameVar(FindingBag bag, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            foreach (var f in bag.Sources)
            {
                var text = f.Text ?? "";
                foreach (Match use in Regex.Matches(text, @"\b(?:Has|Contains|IndexOf)\s*\([^)]*" + Regex.Escape(name)))
                {
                    var t = TypeNear(text, use.Index, null);
                    if (t != null) return t;
                }
                int at = text.IndexOf(name, StringComparison.Ordinal);
                while (at >= 0)
                {
                    var window = text.Substring(Math.Max(0, at - 30), Math.Min(text.Length - Math.Max(0, at - 30), 80));
                    if (window.IndexOf("CustomName", StringComparison.Ordinal) >= 0)
                    {
                        var t = TypeNear(text, at, null);
                        if (t != null) return t;
                    }
                    at = text.IndexOf(name, at + name.Length, StringComparison.Ordinal);
                }
            }
            return null;
        }

        static bool UsedInNameTest(FindingBag bag, string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            foreach (var n in NamesFor(bag, name))
            {
                foreach (var f in bag.Sources)
                {
                    if (Regex.IsMatch(f.Text ?? "", @"CustomName[^\n]{0,40}" + Regex.Escape(n))) return true;
                    if (Regex.IsMatch(f.Text ?? "", @"\b(?:Has|Contains|IndexOf)\s*\([^)]*" + Regex.Escape(n))) return true;
                }
            }
            return false;
        }

        static List<string> NamesFor(FindingBag bag, string assigned)
        {
            var names = new List<string> { assigned };
            foreach (var src in bag.Sources)
                foreach (Match p in Regex.Matches(src.Text ?? "", @"\b([A-Za-z_][A-Za-z0-9_]*)\s*(?:=>|\{\s*get\s*\{\s*return)\s*" + Regex.Escape(assigned) + @"\b"))
                    if (!names.Contains(p.Groups[1].Value)) names.Add(p.Groups[1].Value);
            // A field copied from that property is the same tag.
            var all = string.Join("\n", bag.Sources.Select(s => s.Text ?? ""));
            foreach (var n in names.ToList())
                foreach (Match c in Regex.Matches(all, @"\b([A-Za-z_][A-Za-z0-9_]*)\s*=\s*[A-Za-z_][A-Za-z0-9_]*\." + Regex.Escape(n) + @"\b"))
                    if (!names.Contains(c.Groups[1].Value)) names.Add(c.Groups[1].Value);
            return names;
        }

        static bool AssignedFrom(string text, string local, string member)
        {
            return Regex.IsMatch(text, @"\b" + Regex.Escape(local) + @"\s*=\s*[^;\n]*" + member);
        }

        static bool IsRuntime(IniRead r, FindingBag bag)
        {
            if (r.Section != null && RuntimeFallback.Contains(r.Section.Trim())) return true;
            if (r.Section != null && Regex.IsMatch(r.Section.Trim(), @"^.+\s+\d+$") && r.Default == null && !r.Written) return true;
            if (r.Section != null && bag.StorageSections.Contains(r.Section)) return true;
            return false;
        }

        static RecipeFinding Find(string kind, string file, int line, bool confident, string why, string what, string type = null, string subtype = null, string name = null, string nameContains = null, string tag = null, string group = null)
        {
            return new RecipeFinding
            {
                Kind = kind, Type = type, Subtype = subtype, Name = name, NameContains = nameContains, Tag = tag, Group = group,
                Confident = confident, Why = why, File = file, Line = line, Note = NoteAt(file, line, what)
            };
        }

        static string NoteAt(string file, int line, string what)
        {
            var where = string.IsNullOrEmpty(file) ? "source" : file.Replace('\\', '/');
            if (line > 0) where += ":" + line;
            return "Scan: " + where + ": " + what + ".";
        }

        static string ShortType(string imy)
        {
            if (string.IsNullOrEmpty(imy) || SkipTypes.Contains(imy)) return null;
            string s;
            return TypeMap.TryGetValue(imy, out s) ? s : null;
        }

        static string Bracket(string s) { return string.IsNullOrEmpty(s) ? null : "[" + s + "]"; }

        static bool TagCallIsInsideHelper(List<MethodInfo> methods, string file, int at, string except)
        {
            foreach (var m in methods)
            {
                if (m.File != file || m.Name == except || m.Role == null) continue;
                if (m.Body == null || m.Body.Length > 800) continue;
                if (at > m.BodyAt && at < m.BodyEnd) return true;
            }
            return false;
        }

        static bool InsideHelperBody(List<MethodInfo> methods, string file, int at, string except)
        {
            foreach (var m in methods)
            {
                if (m.File != file || m.Name == except || m.Role == null) continue;
                if (m.Body == null || m.Body.Length > 400) continue;
                if (at > m.BodyAt && at < m.BodyEnd) return true;
            }
            return false;
        }

        static bool InsideIniHelper(List<MethodInfo> methods, string file, int at)
        {
            foreach (var m in methods)
            {
                if (m.File != file || (m.Role != "iniRead" && m.Role != "iniWrite")) continue;
                if (at > m.BodyAt && at < m.BodyEnd) return true;
            }
            return false;
        }

        static bool ReadLineMentionsKey(FindingBag bag, IniRead r)
        {
            foreach (var src in bag.Sources)
            {
                var path = src.Path ?? "";
                if (!string.Equals(path, r.File, StringComparison.OrdinalIgnoreCase) && !path.EndsWith(r.File ?? "", StringComparison.OrdinalIgnoreCase) && !(r.File ?? "").EndsWith(path, StringComparison.OrdinalIgnoreCase)) continue;
                var lines = (src.Text ?? "").Split('\n');
                if (r.Line <= 0 || r.Line > lines.Length) return true;
                var line = lines[r.Line - 1];
                if (line.IndexOf(r.Key ?? "", StringComparison.OrdinalIgnoreCase) >= 0) return true;
                return line.IndexOf(r.Section ?? "___", StringComparison.OrdinalIgnoreCase) >= 0 || Regex.IsMatch(line, @"Ini[A-Z]\w*\s*\(|\.Get\s*\(|\.Set\s*\(");
            }
            return true;
        }

        static bool ReadLineIsLegacy(FindingBag bag, IniRead r)
        {
            foreach (var src in bag.Sources)
            {
                var path = src.Path ?? "";
                if (!string.Equals(path, r.File, StringComparison.OrdinalIgnoreCase) && !path.EndsWith(r.File ?? "", StringComparison.OrdinalIgnoreCase) && !(r.File ?? "").EndsWith(path, StringComparison.OrdinalIgnoreCase)) continue;
                var lines = (src.Text ?? "").Split('\n');
                if (r.Line <= 0 || r.Line > lines.Length) return false;
                return lines[r.Line - 1].IndexOf("Legacy", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            return false;
        }

        static bool LegacySection(FindingBag bag, string section)
        {
            if (string.IsNullOrEmpty(section)) return false;
            bool legacy = false, normal = false;
            foreach (var src in bag.Sources)
            {
                foreach (Match m in Regex.Matches(src.Text ?? "", @"const\s+string\s+([A-Za-z_][A-Za-z0-9_]*)\s*=\s*""([^""]*)"""))
                {
                    if (!string.Equals(m.Groups[2].Value, section, StringComparison.Ordinal)) continue;
                    if (m.Groups[1].Value.IndexOf("Legacy", StringComparison.OrdinalIgnoreCase) >= 0) legacy = true;
                    else normal = true;
                }
            }
            return legacy && !normal;
        }

        static string FileText(List<MethodInfo> methods, string file)
        {
            string text;
            return ScanTexts.TryGetValue(file ?? "", out text) ? text : "";
        }

        static bool IsMigrationCall(string text, int at)
        {
            int start = text.LastIndexOf('\n', Math.Max(0, at - 1));
            var line = text.Substring(start + 1, Math.Min(text.Length, at + 80) - start - 1);
            return Regex.IsMatch(line, @"LegacySec|LegacyTag|migrateLegacy", RegexOptions.IgnoreCase);
        }

        static string ResolveDefault(string expr, List<MethodInfo> methods, string file, int at, Dictionary<string, string> symbols, Dictionary<string, string> numbers)
        {
            expr = (expr ?? "").Trim();
            if (expr.Length == 0) return null;
            var direct = Resolve(expr, symbols) ?? ResolveNum(expr, numbers);
            if (direct != null) return direct;
            var vals = ValuesAt(expr, methods, file, at, symbols, 0);
            if (vals.Count == 1)
            {
                var v = Resolve(vals[0], symbols) ?? ResolveNum(vals[0], numbers) ?? vals[0];
                if (!string.IsNullOrEmpty(v) && !Regex.IsMatch(v, @"^[A-Za-z_][A-Za-z0-9_]*$")) return v;
                var again = Resolve(v, symbols) ?? ResolveNum(v, numbers);
                if (again != null) return again;
            }
            return null;
        }

        static List<string> ValuesAt(string expr, List<MethodInfo> methods, string file, int at, Dictionary<string, string> symbols, int depth)
        {
            var found = new List<string>();
            var one = Resolve(expr, symbols);
            if (one != null) { found.Add(one); return found; }
            if (depth > 6) return found;
            var id = LastId((expr ?? "").Trim());
            if (string.IsNullOrEmpty(id)) return found;
            foreach (var m in methods)
            {
                if (m.File != file || m.Body == null || at < m.BodyAt || at > m.BodyEnd) continue;
                int pi = m.Params.IndexOf(id);
                if (pi < 0) continue;
                foreach (var site in CallSites(methods, m))
                {
                    if (pi >= site.Args.Count) continue;
                    var siteText = FileText(methods, site.File);
                    int lineStart = string.IsNullOrEmpty(siteText) ? 0 : siteText.LastIndexOf('\n', Math.Max(0, Math.Min(site.At, siteText.Length - 1)));
                    var siteLine = string.IsNullOrEmpty(siteText) ? "" : siteText.Substring(lineStart + 1, Math.Min(siteText.Length, lineStart + 120) - lineStart - 1);
                    if (Regex.IsMatch(siteLine, @"LegacySec|LegacyTag|migrateLegacy", RegexOptions.IgnoreCase)) continue;
                    if ((site.Args[pi] ?? "").IndexOf("Legacy", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    foreach (var v in ValuesAt(site.Args[pi], methods, site.File, site.At, symbols, depth + 1))
                        if (!found.Contains(v)) found.Add(v);
                }
            }
            return found;
        }

        class CallSite { public string File; public int At; public List<string> Args; }

        static List<CallSite> CallSites(List<MethodInfo> methods, MethodInfo target)
        {
            var list = new List<CallSite>();
            foreach (var m in methods)
            {
                if (m.Body == null) continue;
                int search = 0;
                var text = m.Body;
                while (search < text.Length)
                {
                    int at = text.IndexOf(target.Name, search, StringComparison.Ordinal);
                    if (at < 0) break;
                    search = at + target.Name.Length;
                    if (at > 0 && (char.IsLetterOrDigit(text[at - 1]) || text[at - 1] == '_')) continue;
                    int p = search;
                    while (p < text.Length && char.IsWhiteSpace(text[p])) p++;
                    if (p >= text.Length || text[p] != '(') continue;
                    var args = ReadCallArgs(text, p);
                    if (args == null) continue;
                    var fileText = FileText(methods, m.File);
                    int fileAt = string.IsNullOrEmpty(fileText) ? m.BodyAt + at : fileText.IndexOf(text.Substring(at, Math.Min(40, text.Length - at)), Math.Max(0, m.BodyAt), StringComparison.Ordinal);
                    if (fileAt < 0) fileAt = m.BodyAt + at;
                    list.Add(new CallSite { File = m.File, At = fileAt, Args = args });
                }
            }
            return list;
        }

        static List<string> ValuesOf(string expr, List<MethodInfo> methods, string file, int at, Dictionary<string, string> symbols)
        {
            var one = Resolve(expr, symbols);
            if (one != null) return new List<string> { one };
            var id = LastId((expr ?? "").Trim());
            var found = new List<string>();
            foreach (var m in methods)
            {
                if (m.File != file || m.Bound == null || at < m.BodyAt || at > m.BodyEnd) continue;
                foreach (var map in m.Bound)
                {
                    string v;
                    if (map.TryGetValue(id, out v) && !found.Contains(v)) found.Add(v);
                }
            }
            return found;
        }

        static string ResolveBound(string expr, List<MethodInfo> methods, string file, int at, Dictionary<string, string> symbols)
        {
            var id = LastId((expr ?? "").Trim());
            if (string.IsNullOrEmpty(id)) return null;
            foreach (var m in methods)
            {
                if (m.File != file || m.Bound == null || m.Body == null) continue;
                if (at < m.BodyAt || at > m.BodyEnd) continue;
                string found = null;
                foreach (var map in m.Bound)
                {
                    string v;
                    if (!map.TryGetValue(id, out v)) continue;
                    if (found != null && found != v) return null;
                    found = v;
                }
                if (found != null) return found;
            }
            return Resolve(expr, symbols);
        }

        static void CollectExactNames(string text, string file, Dictionary<string, string> symbols, Dictionary<string, string> lists, FindingBag bag)
        {
            Action<string, int> take = (expr, index) =>
            {
                var name = Resolve(expr, symbols);
                int line = LineOf(text, index);
                var type = TypeOfNameReceiver(text, index, lists) ?? TypeNear(text, index, lists);
                if (name == null) bag.Add(Find("name", file, line, false, "exact block name is not a constant", "exact name comparison with an unresolved name", type: type));
                else bag.Add(Find("name", file, line, true, null, "exact name " + name, type: type, name: name));
            };
            foreach (Match m in Regex.Matches(text, @"CustomName\s*==\s*(""[^""]*""|[A-Za-z_][A-Za-z0-9_\.]*)")) take(m.Groups[1].Value, m.Index);
            foreach (Match m in Regex.Matches(text, @"(""[^""]*""|[A-Za-z_][A-Za-z0-9_\.]*)\s*==\s*[A-Za-z_][A-Za-z0-9_\.]*CustomName")) take(m.Groups[1].Value, m.Index);
            foreach (Match m in Regex.Matches(text, @"CustomName\s*\.\s*Equals\s*\(\s*([^,\)]+)")) take(m.Groups[1].Value, m.Index);
            foreach (Match m in Regex.Matches(text, @"string\.Equals\s*\(\s*([^,]+),\s*([^,\)]+)"))
            {
                if (m.Groups[1].Value.IndexOf("CustomName", StringComparison.Ordinal) >= 0) take(m.Groups[2].Value, m.Index);
                else if (m.Groups[2].Value.IndexOf("CustomName", StringComparison.Ordinal) >= 0) take(m.Groups[1].Value, m.Index);
            }
        }

        static void CollectGroupReads(string text, string file, Dictionary<string, string> symbols, Dictionary<string, string> lists, List<MethodInfo> methods, FindingBag bag)
        {
            var groupOf = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match m in Regex.Matches(text, @"([A-Za-z_][A-Za-z0-9_]*)\s*=\s*[^;\n]*GetBlockGroupWithName\s*\(\s*([^)]+)\)"))
            {
                var g = Resolve(m.Groups[2].Value, symbols) ?? ResolveBound(m.Groups[2].Value, methods, file, m.Index, symbols);
                if (g != null) groupOf[m.Groups[1].Value] = g;
            }
            foreach (var kv in groupOf)
            {
                foreach (Match m in Regex.Matches(text, @"\b" + Regex.Escape(kv.Key) + @"\s*(?:\?\.)?\s*\.\s*GetBlocks(?:OfType)?\s*(?:<\s*(IMy[A-Za-z0-9]+)\s*>)?\s*\(\s*([A-Za-z_][A-Za-z0-9_]*)"))
                {
                    string imy = m.Groups[1].Success ? m.Groups[1].Value : null;
                    if (imy == null) lists.TryGetValue(m.Groups[2].Value, out imy);
                    var type = ShortType(imy);
                    if (type == null) continue;
                    bag.Add(Find("block", file, LineOf(text, m.Index), true, null, type + " read from group " + kv.Value, type: type, group: kv.Value));
                }
            }
        }

        static string Resolve(string expr, Dictionary<string, string> symbols)
        {
            if (expr == null) return null;
            expr = expr.Trim().TrimEnd(',');
            if (expr.EndsWith(".Trim()")) expr = expr.Substring(0, expr.Length - 7).Trim();
            if (expr.EndsWith(".ToLower()") || expr.EndsWith(".ToLowerInvariant()")) expr = expr.Substring(0, expr.LastIndexOf('.')).Trim();
            if (expr.StartsWith("\"") && expr.EndsWith("\"") && expr.Length >= 2) return Unescape(expr.Substring(1, expr.Length - 2));
            var id = Regex.Match(expr, @"^(?:[A-Za-z_][A-Za-z0-9_]*\.)?([A-Za-z_][A-Za-z0-9_]*)$");
            string v;
            if (id.Success && symbols.TryGetValue(id.Groups[1].Value, out v)) return v;
            return null;
        }

        static string ResolveNum(string expr, Dictionary<string, string> numbers)
        {
            if (expr == null) return null;
            expr = expr.Trim();
            if (expr.Equals("true", StringComparison.OrdinalIgnoreCase)) return "True";
            if (expr.Equals("false", StringComparison.OrdinalIgnoreCase)) return "False";
            if (expr.EndsWith("PositiveInfinity") || expr.EndsWith(".Inf")) return "Infinity";
            double d;
            if (double.TryParse(expr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d)) return expr;
            var id = Regex.Match(expr, @"^(?:[A-Za-z_][A-Za-z0-9_]*\.)?([A-Za-z_][A-Za-z0-9_]*)$");
            string v;
            if (id.Success && numbers.TryGetValue(id.Groups[1].Value, out v)) return v;
            return null;
        }

        static string ArgResolved(List<string> args, int i, Dictionary<string, string> symbols)
        {
            if (i < 0 || args == null || i >= args.Count) return null;
            return Resolve(args[i], symbols);
        }

        static string ArgNum(List<string> args, int i, Dictionary<string, string> numbers)
        {
            if (i < 0 || args == null || i >= args.Count) return null;
            return ResolveNum(args[i], numbers);
        }

        static List<string> ReadCallArgs(string text, int openParen)
        {
            if (openParen < 0 || openParen >= text.Length || text[openParen] != '(') return null;
            int depth = 0;
            var args = new List<string>();
            int start = openParen + 1;
            for (int i = openParen; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '(' || c == '<') depth++;
                else if (c == ')' || c == '>')
                {
                    depth--;
                    if (depth == 0)
                    {
                        var last = text.Substring(start, i - start).Trim();
                        if (last.Length > 0) args.Add(last);
                        return args;
                    }
                }
                else if (c == ',' && depth == 1)
                {
                    args.Add(text.Substring(start, i - start).Trim());
                    start = i + 1;
                }
            }
            return null;
        }

        static List<string> SplitArgs(string s)
        {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(s)) return list;
            foreach (var p in s.Split(',')) list.Add(p.Trim());
            return list;
        }

        static string Unescape(string s) { return (s ?? "").Replace("\\\"", "\"").Replace("\\n", "\n").Replace("\\\\", "\\"); }

        static int LineOf(string text, int index)
        {
            int line = 1;
            for (int i = 0; i < index && i < text.Length; i++) if (text[i] == '\n') line++;
            return line;
        }
    }
}
