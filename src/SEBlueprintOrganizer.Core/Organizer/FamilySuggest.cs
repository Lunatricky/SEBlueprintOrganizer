using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>v12e: one "Possible family": families (by name) that look like variants of the same build. Nothing is merged until the user says so.</summary>
    public class FamilySuggestion
    {
        public List<KeptFamily> Families = new List<KeptFamily>();
        /// <summary>The representative (newest full) blueprint of each family, same order as <see cref="Families"/>.</summary>
        public List<BpEntry> Reps = new List<BpEntry>();
        /// <summary>The lowest block-composition overlap between any two of the families (0..1); every pair is at least <see cref="FamilySuggest.MinOverlap"/>.</summary>
        public double MinOverlap;
        /// <summary>The name offered by default: the family with the most blueprints (then the shortest name).</summary>
        public string SuggestedName;
        public List<BpEntry> Members { get { return Families.SelectMany(f => f.Members).OrderByDescending(e => e.SbcTicks).ToList(); } }
        public string Key { get { return string.Join("|", Families.Select(f => f.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase)); } }
        public double OverlapWith(BpEntry rep, BpEntry other) { return FamilySuggest.Overlap(rep, other); }
    }

    /// <summary>
    /// v12e: "Possible family" suggestions. Two families are related when their name stems match (tags like [SHS], leading words like TOG / TORCH / MOC and
    /// the usual version suffixes are ignored; one stem inside the other, or the same first word) AND the block-type composition of their newest full
    /// blueprints overlaps by at least <see cref="MinOverlap"/> (60 %). Families are grouped with complete linkage: a family joins a group only when it
    /// overlaps EVERY family of it by 60 %, so an ion build and an atmospheric build (about 46 %) never end up in the same suggestion, even when a third
    /// blueprint sits between them. Dismissed pairs and families that are already one family never appear.
    /// </summary>
    public static class FamilySuggest
    {
        public const double MinOverlap = 0.60;
        public const int MaxComponent = 60;

        static readonly HashSet<string> Prefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "tog", "torch", "moc", "shs", "etc", "etd", "wip" };
        static readonly HashSet<string> Generic = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "large", "small", "medium", "mining", "miner", "ship", "base", "drone", "station", "rover", "carrier", "fighter", "turret", "rocket", "missile", "jumper",
            "cargo", "light", "heavy", "printer", "print", "new", "old", "space", "atmo", "ion", "grid", "block", "module", "test", "copy", "version", "mk",
        };

        static readonly Regex Tokens = new Regex(@"[\p{L}\p{N}]+", RegexOptions.Compiled);

        /// <summary>The name without tags, leading label words and version suffixes, lower case, words separated by one space.</summary>
        public static string Stem(string name)
        {
            var s = (name ?? "").Trim();
            s = Regex.Replace(s, @"^(\s*(\[[^\]]*\]|\([^)]*\)|\{[^}]*\})\s*)+", "");
            for (int i = 0; i < 3; i++) { var t = FamilyName.StripOnce(s); if (t == s) break; s = t; }
            var toks = Tokens.Matches(s.ToLowerInvariant()).Cast<Match>().Select(m => m.Value).ToList();
            while (toks.Count > 1 && Prefixes.Contains(toks[0])) toks.RemoveAt(0);
            return string.Join(" ", toks);
        }

        static bool Contiguous(string[] shortT, string[] longT)
        {
            if (shortT.Length == 0 || shortT.Length > longT.Length) return false;
            for (int i = 0; i + shortT.Length <= longT.Length; i++)
            {
                bool ok = true;
                for (int j = 0; j < shortT.Length && ok; j++) ok = longT[i + j] == shortT[j];
                if (ok) return true;
            }
            return false;
        }

        /// <summary>
        /// Do two stems describe the same thing? Equal, one inside the other, or the same distinctive first word ("nighthawk dmd" / "nighthawk moc"). v17 F: never
        /// when one has a Family rules word that splits the other does not have ("nighthawk escort" is not "nighthawk").
        /// </summary>
        public static bool StemsMatch(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            if (a == b) return true;
            if (FamilyRules.Current != null && FamilyRules.Current.SplitApart(a, b)) return false;   // v17 F: a word that splits (Escort, Mini, ...) keeps them apart, as in Suggested families
            var ta = a.Split(' '); var tb = b.Split(' ');
            var s = ta.Length <= tb.Length ? ta : tb; var l = ta.Length <= tb.Length ? tb : ta;
            if (string.Join("", s).Length >= 4 && Contiguous(s, l) && !(s.Length == 1 && Generic.Contains(s[0]))) return true;
            return ta[0] == tb[0] && ta[0].Length >= 5 && !Generic.Contains(ta[0]);
        }

        // ---- block composition (SubtypeName counts), cached by folder and bp.sbc time
        static readonly ConcurrentDictionary<string, KeyValuePair<long, Dictionary<string, int>>> Cache = new ConcurrentDictionary<string, KeyValuePair<long, Dictionary<string, int>>>(StringComparer.OrdinalIgnoreCase);

        public static Dictionary<string, int> BlockTypes(BpEntry e)
        {
            KeyValuePair<long, Dictionary<string, int>> c;
            if (e.Path != null && Cache.TryGetValue(e.Path, out c) && c.Key == e.SbcTicks) return c.Value;
            var h = ReadTypes(e.Path);
            if (e.Path != null) Cache[e.Path] = new KeyValuePair<long, Dictionary<string, int>>(e.SbcTicks, h);
            return h;
        }

        /// <summary>How many blocks of each type (SubtypeName, else the block's xsi:type) a bp.sbc has. Empty when it cannot be read.</summary>
        public static Dictionary<string, int> ReadTypes(string dir)
        {
            var h = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var r = XmlReader.Create(Path.Combine(dir, "bp.sbc"), new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, IgnoreWhitespace = true }))
                {
                    int cube = -1; string type = null; bool seen = false;
                    Action<string> add = k => { int c; h.TryGetValue(k, out c); h[k] = c + 1; };
                    bool again = false;   // ReadElementContentAsString already moved to the next node
                    while (again || r.Read())
                    {
                        again = false;
                        if (r.NodeType == XmlNodeType.Element)
                        {
                            if (cube < 0) { if (r.LocalName == "CubeBlocks" && !r.IsEmptyElement) cube = r.Depth; continue; }
                            if (r.Depth == cube + 1)
                            {
                                type = r.GetAttribute("type", "http://www.w3.org/2001/XMLSchema-instance") ?? r.LocalName; seen = false;
                                if (r.IsEmptyElement) add(type);
                            }
                            else if (r.Depth == cube + 2 && r.LocalName == "SubtypeName")
                            {
                                var v = r.ReadElementContentAsString();
                                add(v.Length > 0 ? v : type ?? "?"); seen = true; again = true;
                            }
                        }
                        else if (r.NodeType == XmlNodeType.EndElement && cube >= 0)
                        {
                            if (r.Depth == cube + 1) { if (!seen && type != null) add(type); type = null; }
                            else if (r.Depth == cube) cube = -1;
                        }
                    }
                }
            }
            catch { }
            return h;
        }

        /// <summary>Block-type overlap of two compositions: shared blocks (per type, the smaller count) over all blocks (the larger count). 1 = the same blocks.</summary>
        public static double Overlap(Dictionary<string, int> a, Dictionary<string, int> b)
        {
            double inter = 0, uni = 0;
            foreach (var k in a.Keys.Union(b.Keys))
            {
                int x, y; a.TryGetValue(k, out x); b.TryGetValue(k, out y);
                inter += Math.Min(x, y); uni += Math.Max(x, y);
            }
            return uni <= 0 ? 0 : inter / uni;
        }

        public static double Overlap(BpEntry a, BpEntry b) { return Overlap(BlockTypes(a), BlockTypes(b)); }

        /// <summary>
        /// The propulsion a blueprint is built around: "atmo", "hydrogen" or "ion" (any other thruster) when at least 70 % of its (4 or more) thruster blocks are of
        /// that kind; null when it has few thrusters or a mix. An ion build and an atmospheric-only build are different ships even when most armour is the same.
        /// </summary>
        public static string Propulsion(Dictionary<string, int> t)
        {
            int atmo = 0, hyd = 0, ion = 0;
            foreach (var kv in t)
            {
                if (kv.Key.IndexOf("thrust", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (kv.Key.IndexOf("atmospheric", StringComparison.OrdinalIgnoreCase) >= 0) atmo += kv.Value;
                else if (kv.Key.IndexOf("hydrogen", StringComparison.OrdinalIgnoreCase) >= 0) hyd += kv.Value;
                else ion += kv.Value;
            }
            int all = atmo + hyd + ion;
            if (all < 4) return null;
            if (atmo >= 0.7 * all) return "atmo";
            if (hyd >= 0.7 * all) return "hydrogen";
            if (ion >= 0.7 * all) return "ion";
            return null;
        }

        /// <summary>Overlap, or 0 when the two are built around different propulsion (ion vs atmospheric vs hydrogen): those are never suggested together.</summary>
        public static double SuggestOverlap(Dictionary<string, int> a, Dictionary<string, int> b)
        {
            var pa = Propulsion(a); var pb = Propulsion(b);
            if (pa != null && pb != null && pa != pb) return 0;
            return Overlap(a, b);
        }

        static string Rel(string p) { return (p ?? "").Replace('\\', '/').Trim('/').ToLowerInvariant(); }

        /// <summary>v13: the sizes of the name-related groups the last <see cref="Find"/> had to split (they were bigger than <see cref="MaxComponent"/>).</summary>
        public static List<int> LastSplit = new List<int>();

        /// <summary>
        /// v13: splits a name-related group that is too big to compare pair by pair (more than <paramref name="max"/> families, e.g. warthog / beluga / pike /
        /// magnum / portum in one chain of names) into pieces by name: the first word of the stem, then the first two, then three words; what is still too big
        /// after that is cut into pieces of <paramref name="max"/> in name order. Each piece is then grouped as usual.
        /// </summary>
        public static List<List<int>> SplitByName(IList<int> ids, Func<int, string> nameOf, int max)
        {
            var res = new List<List<int>>();
            SplitByName(ids.ToList(), nameOf, max, 1, res);
            return res;
        }

        static void SplitByName(List<int> ids, Func<int, string> nameOf, int max, int words, List<List<int>> res)
        {
            if (ids.Count <= max) { res.Add(ids); return; }
            if (words > 3)
            {
                var ordered = ids.OrderBy(i => Stem(nameOf(i)), StringComparer.Ordinal).ThenBy(i => i).ToList();
                for (int k = 0; k < ordered.Count; k += max) res.Add(ordered.Skip(k).Take(max).ToList());
                Log.Info("Possible copies: a group of " + ids.Count + " related names (\"" + Stem(nameOf(ordered[0])) + "\" …) was cut into pieces of " + max);
                return;
            }
            var groups = ids.GroupBy(i => string.Join(" ", Stem(nameOf(i)).Split(' ').Take(words)), StringComparer.Ordinal).ToList();
            if (groups.Count == 1) { SplitByName(ids, nameOf, max, words + 1, res); return; }
            foreach (var g in groups) SplitByName(g.ToList(), nameOf, max, words + 1, res);
        }

        class Fam { public KeptFamily F; public BpEntry Rep; public List<string> Stems; public int Index; }

        /// <summary>The "Possible family" suggestions of a library: biggest group first.</summary>
        public static List<FamilySuggestion> Find(KeptContext ctx, Func<BpEntry, Dictionary<string, int>> types = null)
        {
            var res = new List<FamilySuggestion>();
            if (ctx == null) return res;
            Func<BpEntry, Dictionary<string, int>> T = types ?? BlockTypes;
            var fams = new List<Fam>();
            foreach (var f in ctx.AllFamilies())
            {
                var rep = f.NewestFull;
                if (rep == null || rep.Error != null || rep.Path == null) continue;
                var stems = f.Members.Select(m => Stem(m.Name)).Concat(new[] { Stem(f.Name) }).Where(x => x.Length > 0).Distinct().ToList();
                if (stems.Count > 0) fams.Add(new Fam { F = f, Rep = rep, Stems = stems, Index = fams.Count });
            }
            // dismissed pairs (any blueprint of one family against any of the other)
            var famOfRel = new Dictionary<string, int>();
            foreach (var x in fams) foreach (var m in x.F.Members) famOfRel[Rel(m.RelPath)] = x.Index;
            var dismissed = new HashSet<long>();
            foreach (var x in fams)
                foreach (var m in x.F.Members)
                    if (m.DismissedWith != null)
                        foreach (var d in m.DismissedWith)
                        {
                            int j;
                            if (famOfRel.TryGetValue(Rel(d), out j) && j != x.Index) dismissed.Add(Math.Min(x.Index, j) * 1000000L + Math.Max(x.Index, j));
                        }
            Func<int, int, bool> isDismissed = (i, j) => dismissed.Contains(Math.Min(i, j) * 1000000L + Math.Max(i, j));

            // name-related families: index by stem word so the comparison stays cheap
            var byWord = new Dictionary<string, List<int>>();
            foreach (var x in fams) foreach (var w in x.Stems.SelectMany(s => s.Split(' ')).Where(w => w.Length >= 4).Distinct()) { List<int> l; if (!byWord.TryGetValue(w, out l)) byWord[w] = l = new List<int>(); l.Add(x.Index); }
            var related = new HashSet<long>();
            var parent = Enumerable.Range(0, fams.Count).ToArray();
            Func<int, int> find = null; find = i => parent[i] == i ? i : (parent[i] = find(parent[i]));
            foreach (var l in byWord.Values)
                for (int a = 0; a < l.Count; a++)
                    for (int b = a + 1; b < l.Count; b++)
                    {
                        int i = l[a], j = l[b];
                        var key = Math.Min(i, j) * 1000000L + Math.Max(i, j);
                        if (related.Contains(key) || isDismissed(i, j)) continue;
                        if (fams[i].Stems.Any(s1 => fams[j].Stems.Any(s2 => StemsMatch(s1, s2)))) { related.Add(key); parent[find(i)] = find(j); }
                    }
            // v13: a name-related group bigger than MaxComponent is split by name (first word of the stem, then two, then three) instead of skipped
            var comps = Enumerable.Range(0, fams.Count).GroupBy(find).Where(g => g.Count() > 1).Select(g => g.ToList()).ToList();
            LastSplit = comps.Where(c => c.Count > MaxComponent).Select(c => c.Count).ToList();
            foreach (var ids in comps.SelectMany(c => SplitByName(c, i => fams[i].F.Name, MaxComponent)).Where(p => p.Count > 1))
            {
                var sim = new Dictionary<long, double>();
                Func<int, int, double> S = (i, j) =>
                {
                    var key = Math.Min(i, j) * 1000000L + Math.Max(i, j); double v;
                    if (sim.TryGetValue(key, out v)) return v;
                    v = isDismissed(i, j) ? 0 : SuggestOverlap(T(fams[i].Rep), T(fams[j].Rep));
                    sim[key] = v; return v;
                };
                var clusters = ids.Select(i => new List<int> { i }).ToList();
                while (true)
                {
                    double best = -1; int ba = -1, bb = -1;
                    for (int a = 0; a < clusters.Count; a++)
                        for (int b = a + 1; b < clusters.Count; b++)
                        {
                            if (!clusters[a].Any(i => clusters[b].Any(j => related.Contains(Math.Min(i, j) * 1000000L + Math.Max(i, j))))) continue;
                            double min = 1;
                            foreach (var i in clusters[a]) foreach (var j in clusters[b]) { var v = S(i, j); if (v < min) min = v; if (min < MinOverlap) break; }
                            if (min >= MinOverlap && min > best) { best = min; ba = a; bb = b; }
                        }
                    if (ba < 0) break;
                    clusters[ba].AddRange(clusters[bb]); clusters.RemoveAt(bb);
                }
                foreach (var c in clusters.Where(c => c.Count > 1))
                {
                    var sg = new FamilySuggestion { MinOverlap = 1 };
                    foreach (var i in c.OrderByDescending(i => fams[i].F.Members.Count).ThenBy(i => fams[i].F.Name.Length).ThenBy(i => fams[i].F.Name, StringComparer.OrdinalIgnoreCase))
                    { sg.Families.Add(fams[i].F); sg.Reps.Add(fams[i].Rep); }
                    foreach (var i in c) foreach (var j in c) if (i < j) sg.MinOverlap = Math.Min(sg.MinOverlap, S(i, j));
                    sg.SuggestedName = sg.Families[0].Name;
                    res.Add(sg);
                }
            }
            return res.OrderByDescending(s => s.Families.Sum(f => f.Members.Count)).ThenBy(s => s.SuggestedName, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
}
