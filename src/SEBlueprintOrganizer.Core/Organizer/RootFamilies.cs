using System;
using System.Collections.Generic;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>v18: one blueprint in a root family.</summary>
    public class RootRow
    {
        public BpEntry E;
        public string Variant = "";
        public bool Selected;
        /// <summary>keeper (newest), keeper (most complete), possible duplicate, different (unselected), also in this family, offered to join.</summary>
        public string Status;
        /// <summary>The one short reason shown for the row.</summary>
        public string Reason;
        /// <summary>A second look that does not change the status (missing subgrids, more blocks, multi-family).</summary>
        public string Flag;
        /// <summary>"also contains root: …" when another root on the same name is worth a flag. The main family still wins.</summary>
        public string Also;
        /// <summary>Set for a row that was added under a second family. It is not a member of that family.</summary>
        public bool Secondary;
        /// <summary>Filled by <see cref="RootFamilies.AttachIds"/>: "shares a grid ID with …", "built from the same hull as …", or "carries the same docked grid".</summary>
        public string IdNote;
    }

    /// <summary>v18: one root. Named from shared leading words when those run past the root, otherwise from the shortest member. A single blueprint is not a new family; it is only offered to an existing one.</summary>
    public class RootFamily
    {
        public string Name;
        public string Root;
        /// <summary>The root was widened to two words (a prefix tag, or a wide root whose members mostly differ after it).</summary>
        public bool Wide;
        /// <summary>Shown in the guided steps. A lone blueprint with nowhere to go is not suggested.</summary>
        public bool Suggested;
        /// <summary>The existing family a lone blueprint is offered to. Null when this would be a new family.</summary>
        public string Existing;
        /// <summary>1 = a strong root (round 1). 2 = a wide / prefix root, or a leftover offered to a family. 0 = not suggested.</summary>
        public int Round;
        public string Note;
        public List<RootRow> Rows = new List<RootRow>();
        /// <summary>Blueprints whose main family is elsewhere, flagged because they also carry this root.</summary>
        public List<RootRow> AlsoRows = new List<RootRow>();
        public int Count { get { return Rows.Count; } }
    }

    /// <summary>v18: blueprints that share a grid id.</summary>
    public class RootIdGroup
    {
        /// <summary>True when they share a core grid (same build). False when they only share a docked grid.</summary>
        public bool SameBuild;
        public List<BpEntry> Members = new List<BpEntry>();
        public string Note;
    }

    /// <summary>v18 H: a lone blueprint that shares a core grid with a real family. Round 2 means the user decides. Nothing is merged on its own.</summary>
    public class RootMerge
    {
        public int Round;
        public BpEntry Lone;
        public string Family;
        public string Root;
        public string Note;
    }

    /// <summary>v18: the read-only plan. Nothing here writes a blueprint, a notes file or a family.</summary>
    public class RootPlan
    {
        public RootRules Rules;
        public List<RootFamily> Families = new List<RootFamily>();
        public List<RootIdGroup> IdGroups = new List<RootIdGroup>();
        public List<RootMerge> Merges = new List<RootMerge>();

        public RootFamily ByRoot(string root)
        {
            return Families.FirstOrDefault(f => string.Equals(f.Root, root, StringComparison.OrdinalIgnoreCase));
        }

        public IEnumerable<RootRow> Primary { get { return Families.SelectMany(f => f.Rows); } }
    }

    /// <summary>
    /// v18 A/B/J: the guided-cleanup rules. One family per root. When every member shares leading words longer than the root
    /// (at least two words), the family takes those words, in the shortest member's casing. Otherwise it takes the shortest member name. No station/ship split.
    /// In each variant the newest copy and the most complete one (more core grids, core-grid blocks only as the tie-break) are both
    /// selected, with no 80% guard; a date tie falls back to completeness. Core grids are the build itself. A ship held
    /// by a connector, landing gear or merge block does not count, and its blocks do not count either. The text says subgrids, so it shows that count minus 1.
    /// An index from before core ids (CoreIdsV older) falls back to Grids and to Blocks. The rest are possible duplicates and are never
    /// selected for deletion. A different grid size, or a block count 5x off the main variant, joins unselected with a note.
    /// The numbered-series note stays. Grid ids are attached when the index already has them (<see cref="AttachIds"/>).
    /// </summary>
    public static class RootFamilies
    {
        public const string KeeperNewest = "keeper (newest)";
        public const string KeeperComplete = "keeper (most complete)";
        public const string PossibleDuplicate = "possible duplicate";
        public const string Different = "different (unselected)";
        public const string AlsoIn = "also in this family";
        public const string Offered = "offered to join";
        public const int BlockFactor = 5;

        class Item
        {
            public BpEntry E;
            public RootName Name;
            public string Diff;
        }

        /// <summary>The plan for these blueprints. <paramref name="rules"/> null uses <see cref="RootRules.Defaults"/>. Existing families are read from <paramref name="entries"/> unless passed in.</summary>
        public static RootPlan Build(IList<BpEntry> entries, RootRules rules = null, IList<UserFamily> families = null)
        {
            rules = rules ?? RootRules.Defaults();
            var plan = new RootPlan { Rules = rules };
            var items = new List<Item>();
            foreach (var e in entries ?? new BpEntry[0])
            {
                if (e == null || e.Error != null) continue;
                var name = RootRules.Parse(e.Name, rules);
                if (name.Skip) continue;
                items.Add(new Item { E = e, Name = name });
            }
            ExpandWide(items, rules);

            var fams = new List<RootFamily>();
            foreach (var g in items.GroupBy(i => i.Name.Root, StringComparer.Ordinal))
            {
                var list = g.ToList();
                var fam = new RootFamily { Root = g.Key, Wide = list.Any(i => i.Name.Expanded), Name = ShortestName(list, rules) };
                Fill(fam, list);
                fams.Add(fam);
            }
            var user = families ?? UserFamilies.Build(entries);
            foreach (var fam in fams) Decide(fam, user, rules);
            FlagOthers(fams, items, rules);
            plan.Families = fams.OrderByDescending(f => f.Suggested).ThenByDescending(f => f.Count).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
            AttachIds(plan);
            return plan;
        }

        /// <summary>
        /// v18 L: family names for Move to family. Names whose root is one of the selected blueprints' roots come first (A-Z),
        /// then the rest (A-Z). Search is the picker's own list. Empty names and the same name twice are skipped. Nothing is written.
        /// </summary>
        public static List<string> PickerOrder(IEnumerable<BpEntry> rows, IEnumerable<string> familyNames, RootRules rules = null)
        {
            rules = rules ?? RootRules.Defaults();
            var roots = new HashSet<string>(StringComparer.Ordinal);
            foreach (var e in rows ?? new BpEntry[0])
            {
                if (e == null || string.IsNullOrWhiteSpace(e.Name)) continue;
                var parsed = RootRules.Parse(e.Name, rules);
                if (parsed.Skip || string.IsNullOrEmpty(parsed.Root)) continue;
                roots.Add(parsed.Root);
            }
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var match = new List<string>();
            var rest = new List<string>();
            foreach (var raw in familyNames ?? new string[0])
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var name = raw.Trim();
                if (!seen.Add(name)) continue;
                var parsed = RootRules.Parse(name, rules);
                if (!parsed.Skip && !string.IsNullOrEmpty(parsed.Root) && roots.Contains(parsed.Root)) match.Add(name);
                else rest.Add(name);
            }
            match.Sort((a, b) => string.Compare(a, b, StringComparison.OrdinalIgnoreCase));
            rest.Sort((a, b) => string.Compare(a, b, StringComparison.OrdinalIgnoreCase));
            match.AddRange(rest);
            return match;
        }

        /// <summary>
        /// A shared core id (main grid, or a subgrid on a rotor, piston, hinge or wheel) is the same build.
        /// The same root keeps "shares a grid ID with". Different roots where both families have 2 or more
        /// blueprints stay separate, with "built from the same hull as", and no merge. A lone blueprint
        /// (its root has one blueprint) against a family of 2 or more is a round-2 join on <see cref="RootPlan.Merges"/>.
        /// Two lone blueprints keep "shares a grid ID with". A shared loose id only notes "carries the same docked grid".
        /// No shared id adds nothing. Families are not changed.
        /// </summary>
        public static void AttachIds(RootPlan plan)
        {
            if (plan == null) return;
            plan.IdGroups.Clear();
            if (plan.Merges == null) plan.Merges = new List<RootMerge>();
            plan.Merges.Clear();
            var rows = plan.Primary.Where(r => r.E != null).ToList();
            foreach (var r in rows) r.IdNote = null;
            var famOf = new Dictionary<BpEntry, RootFamily>();
            foreach (var f in plan.Families)
                foreach (var row in f.Rows)
                    if (row.E != null && !famOf.ContainsKey(row.E)) famOf[row.E] = f;
            var parent = new Dictionary<BpEntry, BpEntry>();
            Func<BpEntry, BpEntry> find = null;
            find = e => { BpEntry p; if (!parent.TryGetValue(e, out p) || ReferenceEquals(p, e)) return e; return parent[e] = find(p); };
            Action<BpEntry, BpEntry> unite = (a, b) => { var pa = find(a); var pb = find(b); if (!ReferenceEquals(pa, pb)) parent[pb] = pa; };
            foreach (var r in rows) parent[r.E] = r.E;

            var coreOf = new Dictionary<string, List<RootRow>>(StringComparer.Ordinal);
            var looseOf = new Dictionary<string, List<RootRow>>(StringComparer.Ordinal);
            foreach (var r in rows)
            {
                AddIds(coreOf, r, r.E.CoreGridIds);
                AddIds(looseOf, r, r.E.LooseGridIds);
            }
            foreach (var kv in coreOf)
            {
                if (kv.Value.Count < 2) continue;
                for (int i = 1; i < kv.Value.Count; i++) unite(kv.Value[0].E, kv.Value[i].E);
            }
            var same = new Dictionary<BpEntry, List<BpEntry>>();
            foreach (var r in rows)
            {
                var p = find(r.E);
                List<BpEntry> list;
                if (!same.TryGetValue(p, out list)) { list = new List<BpEntry>(); same[p] = list; }
                if (!list.Contains(r.E)) list.Add(r.E);
            }
            foreach (var kv in same)
            {
                if (kv.Value.Count < 2) continue;
                var names = kv.Value.Select(e => e.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
                plan.IdGroups.Add(new RootIdGroup { SameBuild = true, Members = kv.Value.ToList(), Note = "shares a grid ID with " + string.Join(", ", names.ToArray()) });
                foreach (var r in rows)
                {
                    if (!kv.Value.Contains(r.E)) continue;
                    var share = new List<string>();
                    var hull = new List<string>();
                    RootFamily mine;
                    famOf.TryGetValue(r.E, out mine);
                    foreach (var other in kv.Value)
                    {
                        if (ReferenceEquals(other, r.E) || string.IsNullOrEmpty(other.Name)) continue;
                        RootFamily theirs;
                        famOf.TryGetValue(other, out theirs);
                        bool sameRoot = mine != null && theirs != null && string.Equals(mine.Root, theirs.Root, StringComparison.OrdinalIgnoreCase);
                        int myCount = mine == null ? 1 : mine.Count;
                        int theirCount = theirs == null ? 1 : theirs.Count;
                        if (sameRoot || (myCount < 2 && theirCount < 2)) share.Add(other.Name);
                        else hull.Add(other.Name);
                    }
                    r.IdNote = IdPhrase(share, hull);
                }
                NoteJoins(plan, kv.Value, famOf);
            }
            plan.Merges = plan.Merges
                .OrderBy(m => m.Lone == null ? "" : m.Lone.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(m => m.Family ?? "", StringComparer.OrdinalIgnoreCase)
                .ToList();
            var dockSeen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var kv in looseOf)
            {
                List<RootRow> coreRows;
                coreOf.TryGetValue(kv.Key, out coreRows);
                var holders = new List<BpEntry>();
                foreach (var r in kv.Value) if (!holders.Contains(r.E)) holders.Add(r.E);
                if (coreRows != null) foreach (var r in coreRows) if (!holders.Contains(r.E)) holders.Add(r.E);
                if (holders.Count < 2) continue;
                var looseOnly = new List<RootRow>();
                foreach (var r in kv.Value)
                {
                    if (r.IdNote != null) continue;
                    bool other = false;
                    foreach (var h in holders)
                        if (!ReferenceEquals(h, r.E) && !ReferenceEquals(find(h), find(r.E))) { other = true; break; }
                    if (!other) continue;
                    r.IdNote = "carries the same docked grid";
                    if (!looseOnly.Contains(r)) looseOnly.Add(r);
                }
                if (looseOnly.Count == 0) continue;
                var group = new List<BpEntry>();
                foreach (var r in looseOnly) if (!group.Contains(r.E)) group.Add(r.E);
                if (coreRows != null) foreach (var r in coreRows) if (!group.Contains(r.E) && looseOnly.Any(l => !ReferenceEquals(find(l.E), find(r.E)))) group.Add(r.E);
                if (group.Count < 2) continue;
                var key = string.Join("|", group.Select(e => e.Path ?? e.Name ?? "").OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray());
                if (!dockSeen.Add(key)) continue;
                plan.IdGroups.Add(new RootIdGroup { SameBuild = false, Members = group, Note = "carries the same docked grid" });
            }
        }

        static string IdPhrase(List<string> share, List<string> hull)
        {
            var shareNames = share.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
            var hullNames = hull.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
            string note = null;
            if (shareNames.Length > 0) note = "shares a grid ID with " + string.Join(", ", shareNames);
            if (hullNames.Length > 0)
            {
                var hullNote = "built from the same hull as " + string.Join(", ", hullNames);
                note = note == null ? hullNote : note + "; " + hullNote;
            }
            return note;
        }

        /// <summary>A lone blueprint (one member) that shares a core grid with a family of 2 or more is a round-2 join. Both sides of 2 or more are not.</summary>
        static void NoteJoins(RootPlan plan, List<BpEntry> group, Dictionary<BpEntry, RootFamily> famOf)
        {
            var byFam = new Dictionary<RootFamily, List<BpEntry>>();
            foreach (var e in group)
            {
                RootFamily f;
                if (!famOf.TryGetValue(e, out f) || f == null) continue;
                List<BpEntry> list;
                if (!byFam.TryGetValue(f, out list)) { list = new List<BpEntry>(); byFam[f] = list; }
                if (!list.Contains(e)) list.Add(e);
            }
            foreach (var loneFam in byFam.Keys)
            {
                if (loneFam.Count != 1 || loneFam.Rows.Count == 0) continue;
                var lone = loneFam.Rows[0].E;
                if (lone == null || !group.Contains(lone)) continue;
                foreach (var otherFam in byFam.Keys)
                {
                    if (ReferenceEquals(otherFam, loneFam) || otherFam.Count < 2) continue;
                    if (string.Equals(otherFam.Root, loneFam.Root, StringComparison.OrdinalIgnoreCase)) continue;
                    var names = byFam[otherFam].Select(e => e.Name).Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
                    if (names.Length == 0) continue;
                    plan.Merges.Add(new RootMerge
                    {
                        Round = 2,
                        Lone = lone,
                        Family = otherFam.Name,
                        Root = otherFam.Root,
                        Note = "built from the same hull as " + string.Join(", ", names),
                    });
                }
            }
        }

        static void AddIds(Dictionary<string, List<RootRow>> map, RootRow row, string csv)
        {
            if (string.IsNullOrEmpty(csv)) return;
            foreach (var id in csv.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                List<RootRow> list;
                if (!map.TryGetValue(id, out list)) { list = new List<RootRow>(); map[id] = list; }
                list.Add(row);
            }
        }

        static void ExpandWide(List<Item> items, RootRules rules)
        {
            var expand = new HashSet<string>(StringComparer.Ordinal);
            foreach (var g in items.GroupBy(i => i.Name.Root, StringComparer.Ordinal))
            {
                var root = g.Key;
                if (root.IndexOf(' ') >= 0) continue;
                if (rules.IsPrefix(root)) { expand.Add(root); continue; }
                var list = g.ToList();
                if (list.Count < RootRules.WideMinMembers) continue;
                var firsts = new HashSet<string>(StringComparer.Ordinal);
                foreach (var i in list)
                {
                    var v = i.Name.Variant ?? "";
                    firsts.Add(v.Length == 0 ? "" : v.Split(' ')[0]);
                }
                if (firsts.Count >= RootRules.WideVariety * list.Count) expand.Add(root);
            }
            if (expand.Count == 0) return;
            foreach (var i in items)
            {
                if (!expand.Contains(i.Name.Root)) continue;
                i.Name = i.Name.ExpandFirst();
            }
        }

        /// <summary>
        /// Shared leading words (ignore words already gone, case-insensitive) when they are at least two words and longer than the root.
        /// The casing is the shortest member's. Otherwise the shortest member name.
        /// </summary>
        static string ShortestName(List<Item> items, RootRules rules)
        {
            var names = new List<string>();
            foreach (var i in items)
            {
                var n = RootRules.Clean(i.E.Name, rules);
                if (n.Length > 0) names.Add(n);
            }
            if (names.Count == 0) return items[0].Name.Root;
            string shortest = names[0];
            foreach (var n in names)
                if (Shorter(n, shortest)) shortest = n;

            var lead = names[0].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            int common = lead.Length;
            for (int i = 1; i < names.Count && common > 0; i++)
            {
                var w = names[i].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                int k = 0;
                int limit = common < w.Length ? common : w.Length;
                while (k < limit && string.Equals(lead[k], w[k], StringComparison.OrdinalIgnoreCase)) k++;
                common = k;
            }
            int rootWords = 0;
            var root = items[0].Name.Root ?? "";
            if (root.Length > 0)
                foreach (var p in root.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) rootWords++;
            if (common >= 2 && common > rootWords)
            {
                var sw = shortest.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                if (sw.Length >= common)
                {
                    var take = new string[common];
                    for (int i = 0; i < common; i++) take[i] = sw[i];
                    return string.Join(" ", take);
                }
            }
            return shortest;
        }

        static bool Shorter(string a, string b)
        {
            if (a.Length != b.Length) return a.Length < b.Length;
            int wa = a.Split(' ').Length, wb = b.Split(' ').Length;
            if (wa != wb) return wa < wb;
            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase) < 0;
        }

        static void Fill(RootFamily fam, List<Item> items)
        {
            var byVar = items.GroupBy(i => i.Name.Variant ?? "", StringComparer.Ordinal).ToList();
            var main = byVar
                .OrderByDescending(g => g.Count())
                .ThenBy(g => g.Key.Length == 0 ? 0 : 1)
                .ThenByDescending(g => g.Max(i => i.E.SbcTicks))
                .First();
            var mainEntries = main.Select(i => i.E).ToList();
            var median = Median(mainEntries.Where(e => e.Blocks > 0).Select(e => e.Blocks).ToList());
            var majority = Majority(mainEntries);
            foreach (var i in items) i.Diff = DiffOf(i.E, majority, median);

            var notes = new List<string>();
            foreach (var vg in items.GroupBy(i => (i.Name.Variant ?? "") + "\n" + (i.Diff != null ? "D" : ""), StringComparer.Ordinal))
            {
                var list = vg.ToList();
                var ordered = list.OrderByDescending(i => i.E.SbcTicks).ThenByDescending(i => CoreCount(i.E)).ThenByDescending(i => CoreBlockCount(i.E)).ThenBy(i => i.E.Name, StringComparer.OrdinalIgnoreCase).ToList();
                var newest = ordered[0];
                var best = newest;
                foreach (var c in ordered)
                    if (CoreCount(c.E) > CoreCount(best.E) || (CoreCount(c.E) == CoreCount(best.E) && CoreBlockCount(c.E) > CoreBlockCount(best.E))) best = c;
                bool moreGrids = CoreCount(best.E) > CoreCount(newest.E);
                bool moreBlocks = !moreGrids && !ReferenceEquals(best, newest);
                var series = FamilyProposals.NumberedSeries(ordered.Select(i => i.E).ToList());
                if (series != null && !notes.Contains(series)) notes.Add(series);
                foreach (var i in ordered)
                {
                    var row = new RootRow { E = i.E, Variant = i.Name.Variant ?? "" };
                    if (i.Diff != null)
                    {
                        row.Selected = false;
                        if (ReferenceEquals(i, newest)) { row.Status = Different; row.Reason = i.Diff; }
                        else { row.Status = PossibleDuplicate; row.Reason = "possible duplicate of " + newest.E.Name + " (" + i.Diff + ")"; }
                    }
                    else if (ReferenceEquals(i, newest))
                    {
                        row.Status = KeeperNewest;
                        row.Selected = series == null;
                        row.Reason = "newest";
                        if (moreGrids) row.Flag = "newest is missing subgrids (" + Subgrids(newest.E) + " vs " + Subgrids(best.E) + ")";
                    }
                    else if (moreGrids && ReferenceEquals(i, best))
                    {
                        row.Status = KeeperComplete;
                        row.Selected = series == null;
                        row.Reason = "kept: most complete, " + Subgrids(best.E) + " subgrids vs " + Subgrids(newest.E) + " in newest";
                    }
                    else
                    {
                        row.Status = PossibleDuplicate;
                        row.Selected = false;
                        row.Reason = "possible duplicate of " + (moreGrids ? best.E.Name + " / " : "") + newest.E.Name;
                        if (moreBlocks && ReferenceEquals(i, best) && CoreBlocksWorthFlagging(CoreBlockCount(best.E), CoreBlockCount(newest.E)))
                            row.Flag = "older copy has more blocks (" + CoreBlockCount(best.E) + " vs " + CoreBlockCount(newest.E) + "), not selected";
                    }
                    if (series != null) { row.Selected = false; row.Reason = row.Reason + "; " + series; }
                    fam.Rows.Add(row);
                }
            }
            if (notes.Count > 0) fam.Note = string.Join("; ", notes.ToArray());
        }

        /// <summary>v18 P: the more-blocks flag needs at least 2% more core blocks and at least 10 more. One extra block stays quiet.</summary>
        static bool CoreBlocksWorthFlagging(int older, int newest)
        {
            int extra = older - newest;
            if (extra < 10) return false;
            return (long)extra * 100 >= (long)newest * 2;
        }

        /// <summary>Blocks on the core grids. CoreBlocks when the index has them; otherwise Blocks (an older cache, or a row built without a parse).</summary>
        static int CoreBlockCount(BpEntry e)
        {
            if (e == null) return 0;
            if (e.CoreIdsV == CoreGrids.Version) return e.CoreBlocks;
            return e.Blocks;
        }

        /// <summary>Core grids of the build. CoreGridIds when the index has them; otherwise Grids (an older cache).</summary>
        static int CoreCount(BpEntry e)
        {
            if (e != null && e.CoreIdsV == CoreGrids.Version)
            {
                if (string.IsNullOrEmpty(e.CoreGridIds)) return 0;
                int n = 1;
                for (int i = 0; i < e.CoreGridIds.Length; i++) if (e.CoreGridIds[i] == ',') n++;
                return n;
            }
            return e == null ? 0 : e.Grids;
        }

        /// <summary>The number the text calls subgrids: the core count without the main grid.</summary>
        static int Subgrids(BpEntry e)
        {
            int n = CoreCount(e);
            return n > 0 ? n - 1 : 0;
        }

        static int Median(List<int> values)
        {
            if (values == null || values.Count == 0) return 0;
            var a = values.ToList();
            a.Sort();
            return a[a.Count / 2];
        }

        static string Majority(List<BpEntry> main)
        {
            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in main)
            {
                var s = (e.GridSize ?? "").Trim();
                if (s.Length == 0 || s.Equals("mixed", StringComparison.OrdinalIgnoreCase)) continue;
                int n;
                counts.TryGetValue(s, out n);
                counts[s] = n + 1;
            }
            if (counts.Count == 0) return "";
            int top = counts.Values.Max();
            var newest = main.OrderByDescending(e => e.SbcTicks).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).First();
            var ns = (newest.GridSize ?? "").Trim();
            if (ns.Length > 0 && counts.ContainsKey(ns) && counts[ns] == top) return ns.ToLowerInvariant();
            return counts.Where(kv => kv.Value == top).Select(kv => kv.Key.ToLowerInvariant()).OrderBy(s => s, StringComparer.Ordinal).First();
        }

        static string DiffOf(BpEntry e, string majority, int median)
        {
            var s = (e.GridSize ?? "").Trim();
            if (majority.Length > 0 && s.Length > 0 && !s.Equals("mixed", StringComparison.OrdinalIgnoreCase) && !s.Equals(majority, StringComparison.OrdinalIgnoreCase))
                return "different grid (" + s + " vs " + majority.ToLowerInvariant() + "), shares the name";
            if (e.Blocks > 0 && median > 0 && ((long)e.Blocks >= (long)BlockFactor * median || (long)median >= (long)BlockFactor * e.Blocks))
                return "different size (" + e.Blocks + " blocks vs about " + median + "), shares the name";
            return null;
        }

        static void Decide(RootFamily fam, IList<UserFamily> user, RootRules rules)
        {
            if (fam.Count >= 2)
            {
                fam.Suggested = true;
                fam.Round = fam.Wide ? 2 : 1;
                return;
            }
            if (fam.Count == 0) return;
            var only = fam.Rows[0];
            string join = null;
            foreach (var f in user ?? new UserFamily[0])
            {
                if (f == null || f.Contains(only.E)) continue;
                var parsed = RootRules.Parse(f.Name, rules);
                if (!parsed.Skip && string.Equals(parsed.Root, fam.Root, StringComparison.Ordinal)) { join = f.Name; break; }
            }
            if (join == null) { fam.Suggested = false; fam.Round = 0; return; }
            fam.Suggested = true;
            fam.Existing = join;
            fam.Round = 2;
            only.Status = Offered;
            only.Selected = true;
            only.Reason = "offered to join \"" + join + "\"";
            only.Flag = null;
        }

        /// <summary>
        /// A second root T on the same name is flagged only when it is worth a look. The row stays in its main family.
        /// T counts when it is the blueprint's own first word (after ignore words), or when T's family has 3 or more
        /// members and T is a root at least twice as often as it appears as a non-root word anywhere in the library.
        /// A prefix tag (GAU, UEA) and a never-root word never count. The same test fills the Also note and AlsoRows.
        /// </summary>
        static void FlagOthers(List<RootFamily> fams, List<Item> items, RootRules rules)
        {
            var byEntry = new Dictionary<BpEntry, Item>();
            foreach (var i in items) byEntry[i.E] = i;
            var byRoot = new Dictionary<string, RootFamily>(StringComparer.Ordinal);
            var size = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var f in fams)
            {
                if (f.Root.IndexOf(' ') >= 0 || f.Root.Length < 3 || AllDigits(f.Root)) continue;
                byRoot[f.Root] = f;
                size[f.Root] = f.Count;
            }
            // "Is a root" is the first word of the root (a two-word root still counts its first word). Every other word
            // of the name counts once as a non-root word. Modifier words (missile, grav, rail) fail the twice test.
            var rootCount = new Dictionary<string, int>(StringComparer.Ordinal);
            var wordCount = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var item in items)
            {
                var rootWord = FirstWord(item.Name.Root);
                if (rootWord.Length > 0)
                {
                    int n;
                    rootCount.TryGetValue(rootWord, out n);
                    rootCount[rootWord] = n + 1;
                }
                var once = new HashSet<string>(StringComparer.Ordinal);
                foreach (var token in item.Name.Tokens)
                {
                    if (!once.Add(token) || token == rootWord) continue;
                    int n;
                    wordCount.TryGetValue(token, out n);
                    wordCount[token] = n + 1;
                }
            }
            foreach (var fam in fams)
            {
                foreach (var row in fam.Rows.ToList())
                {
                    Item item;
                    if (!byEntry.TryGetValue(row.E, out item)) continue;
                    var hits = new List<string>();
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var token in item.Name.Tokens)
                    {
                        if (!seen.Add(token) || token == fam.Root) continue;
                        int n;
                        if (!size.TryGetValue(token, out n) || n < 2) continue;
                        if (rules != null && (rules.IsPrefix(token) || rules.IsNever(token))) continue;
                        if (token != item.Name.First)
                        {
                            if (n < 3) continue;
                            int roots, words;
                            rootCount.TryGetValue(token, out roots);
                            wordCount.TryGetValue(token, out words);
                            if ((long)roots < 2L * words) continue;
                        }
                        hits.Add(token);
                        RootFamily other;
                        if (!byRoot.TryGetValue(token, out other)) continue;
                        var rest = new List<string>();
                        bool skipped = false;
                        foreach (var t in item.Name.Tokens)
                        {
                            if (!skipped && t == token) { skipped = true; continue; }
                            rest.Add(t);
                        }
                        other.AlsoRows.Add(new RootRow
                        {
                            E = row.E,
                            Variant = string.Join(" ", rest.ToArray()),
                            Selected = false,
                            Secondary = true,
                            Status = AlsoIn,
                            Flag = "multi-family",
                            Reason = "multi-family: it also contains the root \"" + token + "\"; its main family is \"" + fam.Name + "\"",
                        });
                    }
                    if (hits.Count > 0) row.Also = "also contains root: " + string.Join(", ", hits.ToArray());
                }
            }
        }

        static string FirstWord(string root)
        {
            if (string.IsNullOrEmpty(root)) return "";
            int sp = root.IndexOf(' ');
            return sp < 0 ? root : root.Substring(0, sp);
        }

        static bool AllDigits(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            foreach (var c in s) if (!char.IsDigit(c)) return false;
            return true;
        }
    }
}
