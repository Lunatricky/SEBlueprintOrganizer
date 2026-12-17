using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>v17: one blueprint of a suggested family.</summary>
    public class ProposedMember
    {
        public BpEntry E;
        public bool Selected = true;
        /// <summary>v17 G: the state it was suggested in (set by Build); only a change from it counts as the user's choice.</summary>
        public bool StartSelected = true;
    }

    /// <summary>
    /// v17: a family the app suggests ("Suggested families"): blueprints that share one name stem and are in no family yet. Nothing is created until the
    /// user selects it and clicks Create selected. <see cref="Existing"/> is set when the stem matches exactly one family that already exists: the members
    /// would be added to it (that is also the one-click "Add to &lt;Family&gt;" of the Duplicates tab).
    /// </summary>
    public class ProposedFamily
    {
        /// <summary>The stem the members share (lower case, single spaces).</summary>
        public string Key;
        /// <summary>The family name offered (editable in the dialog).</summary>
        public string Name;
        /// <summary>The existing family the members would join; null for a new family.</summary>
        public string Existing;
        public List<ProposedMember> Members = new List<ProposedMember>();
        /// <summary>Why the suggestion starts unselected or needs a second look (null when there is nothing to say).</summary>
        public string Warning;
        public bool Selected = true;
        /// <summary>v17 G: the state it was suggested in (set by Build): unselected for a numbered series or a 5x size warning.</summary>
        public bool StartSelected = true;
        public List<BpEntry> SelectedMembers { get { return Members.Where(m => m.Selected).Select(m => m.E).ToList(); } }
        /// <summary>A new family needs at least 2 selected blueprints; an existing one at least 1.</summary>
        public int MinMembers { get { return Existing == null ? 2 : 1; } }
        public bool WillCreate { get { return Selected && SelectedMembers.Count >= MinMembers; } }
    }

    /// <summary>
    /// v17: "Suggested families". Blueprints that are in no family yet are grouped by their name stem (<see cref="Stem"/>); a group of 2 or more becomes a
    /// suggestion for a new family, and a group whose stem matches exactly one existing family is offered for that family. Blueprints already in a family
    /// are never suggested, and the ones the user left unselected (or took out of a family) are remembered (v17 D: the notes file, noFamilySuggestion) and
    /// never suggested again. The app never creates or merges a family on its own.
    /// </summary>
    public static class FamilyProposals
    {
        /// <summary>The name for display with the v17 name rules (<see cref="FamilyNames.Clean"/>). Case is kept.</summary>
        public static string Clean(string name) { return FamilyNames.Clean(name); }

        /// <summary>The stem two names must share to be suggested together: <see cref="Clean"/>, lower case.</summary>
        public static string Stem(string name) { return FamilyNames.Stem(name); }

        /// <summary>How a blueprint is remembered in the declined list: its folder below Blueprints\local, lower case, forward slashes.</summary>
        public static string DeclineKey(BpEntry e)
        {
            if (e == null) return "";
            var p = !string.IsNullOrEmpty(e.RelPath) ? e.RelPath : !string.IsNullOrEmpty(e.Path) ? e.Path : e.Name ?? "";
            return p.Replace('\\', '/').Trim('/').ToLowerInvariant();
        }

        public static bool IsDeclined(BpEntry e, ICollection<string> declined)
        {
            return e != null && (e.NoFamilySuggestion || (declined != null && declined.Count > 0 && declined.Contains(DeclineKey(e))));   // v17 D: the notes file; the list is the old settings.json one
        }

        static HashSet<string> Set(IEnumerable<string> declined)
        {
            return new HashSet<string>((declined ?? new string[0]).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Replace('\\', '/').Trim('/').ToLowerInvariant()), StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>
        /// The existing families whose name, or a member's name, has the same stem as the blueprint's (not the one it is in), and that hold a build of the
        /// same kind: a different grid size, or a station against a ship, is a different family even with the same name.
        /// </summary>
        public static List<UserFamily> Matching(BpEntry e, IList<UserFamily> fams, Func<BpEntry, bool?> isStation = null)
        {
            var res = new List<UserFamily>();
            if (e == null || fams == null) return res;
            var stem = Stem(e.Name);
            if (stem.Length == 0) return res;
            foreach (var f in fams)
            {
                if (f.Contains(e) || (e.UserFamily != null && string.Equals(f.Name, e.UserFamily.Trim(), StringComparison.OrdinalIgnoreCase))) continue;
                if (!(Stem(f.Name) == stem || f.Members.Any(m => Stem(m.Name) == stem))) continue;
                if (f.Members.Count > 0 && !f.Members.Any(m => SameKind(e, m, isStation))) continue;
                res.Add(f);
            }
            return res;
        }

        static string Grid(BpEntry e) { return string.IsNullOrEmpty(e.GridSize) ? "" : e.GridSize; }
        static bool IsMixed(string g) { return string.Equals(g, "Mixed", StringComparison.OrdinalIgnoreCase); }

        /// <summary>The same grid size (unknown matches anything) and both stations or both ships (unknown matches anything).</summary>
        public static bool SameKind(BpEntry a, BpEntry b, Func<BpEntry, bool?> isStation = null)
        {
            var ga = Grid(a); var gb = Grid(b);
            if (ga.Length > 0 && gb.Length > 0 && !string.Equals(ga, gb, StringComparison.OrdinalIgnoreCase) && !IsMixed(ga) && !IsMixed(gb)) return false;   // Mixed (subgrids of the other size) matches both
            var st = isStation ?? GridKind.IsStation;
            var sa = st(a); if (sa == null) return true;
            var sb = st(b); return sb == null || sa == sb;
        }

        /// <summary>v17: a block count difference of this factor or more inside one suggestion: still suggested, with a warning and unselected.</summary>
        public const int BlockFactor = 5;

        /// <summary>
        /// The family of the one-click "Add to &lt;Family&gt;" for a blueprint: the only existing family its stem matches. Null when it matches none or
        /// several (then the Add to family… picker lists the matching ones first), when it is in a family already, or when the user declined it.
        /// </summary>
        public static UserFamily OneClick(BpEntry e, IList<UserFamily> fams, ICollection<string> declined = null, Func<BpEntry, bool?> isStation = null)
        {
            if (e == null || e.Error != null || !string.IsNullOrWhiteSpace(e.UserFamily) || IsDeclined(e, declined) || FamilyNames.IsGameDefault(Stem(e.Name))) return null;
            var m = Matching(e, fams, isStation);
            return m.Count == 1 ? m[0] : null;
        }

        /// <summary>The one family all the blueprints would go to with one click; null when they do not all have the same one.</summary>
        public static UserFamily OneClickAll(IEnumerable<BpEntry> list, IList<UserFamily> fams, ICollection<string> declined = null)
        {
            UserFamily res = null;
            foreach (var e in list ?? new BpEntry[0])
            {
                var f = OneClick(e, fams, declined);
                if (f == null) return null;
                if (res == null) res = f;
                else if (!string.Equals(res.Name, f.Name, StringComparison.OrdinalIgnoreCase)) return null;
            }
            return res;
        }

        /// <summary>Family names for the Add to family… picker: the ones matching the blueprints' stems first (most matches first), then the rest A-Z.</summary>
        public static List<string> PickerOrder(IEnumerable<BpEntry> list, IList<UserFamily> fams)
        {
            var hits = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in list ?? new BpEntry[0])
                foreach (var f in Matching(e, fams)) { int n; hits.TryGetValue(f.Name, out n); hits[f.Name] = n + 1; }
            var all = (fams ?? new List<UserFamily>()).Select(f => f.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return all.Where(hits.ContainsKey).OrderByDescending(n => hits[n]).ThenBy(n => n, StringComparer.OrdinalIgnoreCase)
                .Concat(all.Where(n => !hits.ContainsKey(n)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase)).ToList();
        }

        /// <summary>The family names the stems match (for "matching families first"); used by the picker's prompt.</summary>
        public static int MatchingCount(IEnumerable<BpEntry> list, IList<UserFamily> fams)
        {
            return (list ?? new BpEntry[0]).SelectMany(e => Matching(e, fams)).Select(f => f.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        }

        /// <summary>
        /// The suggestions for a library (see the class summary). Blueprints with the same stem but a different grid size, or a station and a ship, are
        /// separate suggestions (the name says which: "Carrier (small grid)", "Carrier (station)"). A suggestion whose block counts differ
        /// <see cref="BlockFactor"/> times or more is listed with a warning and starts unselected. Sorted by name.
        /// </summary>
        public static List<ProposedFamily> Build(IEnumerable<BpEntry> entries, IEnumerable<string> declined, Func<BpEntry, bool?> isStation = null, FamilyRules rules = null)
        {
            var st = isStation ?? GridKind.IsStation;
            var R = rules ?? FamilyRules.Current;   // v17 C: the Family rules dialog's preview passes the lists being edited
            Func<string, string> Stem = n => FamilyNames.Stem(n, R);
            var all = (entries ?? new BpEntry[0]).Where(e => e != null).ToList();
            var fams = UserFamilies.Build(all);
            var no = Set(declined);
            var free = all.Where(e => e.Error == null && string.IsNullOrWhiteSpace(e.UserFamily) && !e.NoFamilySuggestion && !no.Contains(DeclineKey(e)) && Stem(e.Name).Length > 0 && !FamilyNames.IsGameDefault(Stem(e.Name))).ToList();
            var res = new List<ProposedFamily>();
            foreach (var g in free.GroupBy(e => Stem(e.Name)))
            {
                var stemFams = fams.Where(f => Stem(f.Name) == g.Key || f.Members.Any(m => Stem(m.Name) == g.Key)).ToList();
                if (g.Count() < 2 && stemFams.Count == 0) continue;   // a lone blueprint only joins an existing family
                // the kinds: grid size and station / ship (read only for names that could make a suggestion)
                // v17 (real-library dry run): "Mixed" (a grid with subgrids of the other size) joins the one other size when there is only one
                var sizes = g.Select(e => Grid(e).ToLowerInvariant()).Where(s => s.Length > 0).Distinct().ToList();
                var mixedTo = sizes.Count == 2 && sizes.Contains("mixed") ? sizes.First(s => s != "mixed") : null;
                Func<BpEntry, string> gridKey = e => { var s = Grid(e).ToLowerInvariant(); return s == "mixed" && mixedTo != null ? mixedTo : s; };
                var kinds = g.GroupBy(e => gridKey(e) + "|" + KindText(st(e))).ToList();
                var gridsDiffer = kinds.Select(k => k.Key.Split('|')[0]).Distinct().Count() > 1;
                var kindDiffer = kinds.Select(k => k.Key.Split('|')[1]).Distinct().Count() > 1;
                foreach (var k in kinds)
                {
                    var members = k.OrderByDescending(e => e.SbcTicks).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
                    var match = stemFams.Where(f => f.Members.Count == 0 || f.Members.Any(m => SameKind(members[0], m, st))).ToList();
                    if (match.Count > 1) continue;   // several families share the stem: the user picks (Add to family…), never a suggestion
                    var p = new ProposedFamily { Key = g.Key, Members = members.Select(e => new ProposedMember { E = e }).ToList() };
                    if (match.Count == 1) { p.Existing = match[0].Name; p.Name = match[0].Name; }
                    else
                    {
                        if (members.Count < 2) continue;
                        var q = new List<string>();
                        var grid = k.Key.Split('|')[0];
                        if (gridsDiffer) q.Add(grid.Length == 0 ? "grid size unknown" : grid + " grid");
                        if (kindDiffer) { var s = st(members[0]); q.Add(s == true ? "station" : s == false ? "ship" : "station or ship unknown"); }
                        p.Name = NameFor(members, R) + (q.Count > 0 ? " (" + string.Join(", ", q) + ")" : "");
                    }
                    var counts = p.Members.Select(m => m.E.Blocks).Where(b => b > 0).ToList();
                    if (counts.Count >= 2 && counts.Max() >= (long)BlockFactor * counts.Min())
                    {
                        p.Warning = "block counts differ " + BlockFactor + "x or more (" + counts.Min().ToString("N0") + " to " + counts.Max().ToString("N0") + "): check before you select it";
                        p.Selected = false; foreach (var m in p.Members) m.Selected = false;
                    }
                    var series = NumberedSeries(members);   // v17 E: Grendel_1 .. Grendel_13 may be copies to kill rather than a family
                    if (series != null)
                    {
                        p.Warning = p.Warning == null ? series : series + "; " + p.Warning;
                        p.Selected = false; foreach (var m in p.Members) m.Selected = false;
                    }
                    p.StartSelected = p.Selected; foreach (var m in p.Members) m.StartSelected = m.Selected;   // v17 G
                    res.Add(p);
                }
            }
            return res.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Key, StringComparer.Ordinal).ToList();
        }

        /// <summary>v17 E: a name ending in a plain number: "_3", " 3", "-3", "(3)", "#3" (not "v3", "F35" or the end of a date).</summary>
        static readonly Regex SeriesNumber = new Regex(@"(?:[\s_\-]+|\s*\(|\s*#\s?)(\d+)\)?$", RegexOptions.Compiled);
        /// <summary>v18 Q: a trailing copy mark on a blueprint folder, "_1" or "_2_1".</summary>
        static readonly Regex CopySuffix = new Regex(@"(_\d+)+$", RegexOptions.Compiled);
        static readonly Regex DateEnd = new Regex(@"\d{1,4}[-.]\d{1,2}([-.]\d{1,4})?$", RegexOptions.Compiled);

        /// <summary>v17 E: the fewest numbered members that make a numbered series.</summary>
        public const int SeriesMin = 3;

        /// <summary>
        /// v17 E: the note for a numbered series (Grendel_1 .. Grendel_13: at least <see cref="SeriesMin"/> members end in a plain number, and at most one
        /// in four, or one, does not: Ship bed base, _1 .. _24 and _3_1), which is suggested but starts unselected because the members may be copies to kill;
        /// null when the members are not one.
        /// </summary>
        public static string NumberedSeries(IList<BpEntry> members)
        {
            if (members == null || members.Count < SeriesMin) return null;
            var nums = new List<long>();
            foreach (var e in members)
            {
                var name = (e.Name ?? "").Trim();
                if (DateEnd.IsMatch(name)) continue;   // a dated save, not a number
                var m = SeriesNumber.Match(name);
                long n;
                if (m.Success && long.TryParse(m.Groups[1].Value, out n)) nums.Add(n);
            }
            if (nums.Count < SeriesMin || members.Count - nums.Count > Math.Max(1, members.Count / 4)) return null;
            return "numbered series (" + nums.Min() + " to " + nums.Max() + "): may be copies; check before you select it";
        }

        static string KindText(bool? station) { return station == true ? "station" : station == false ? "ship" : "?"; }

        /// <summary>The name offered for a new family: the cleaned name most members share (then the newest member's).</summary>
        public static string NameFor(IList<BpEntry> newestFirst, FamilyRules rules = null)
        {
            var names = newestFirst.Select(e => FamilyNames.Clean(e.Name, rules ?? FamilyRules.Current)).ToList();
            return names.Select((n, i) => new { n, i }).GroupBy(x => x.n, StringComparer.Ordinal)
                .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key.Any(char.IsUpper)).ThenBy(g => g.Min(x => x.i)).First().Key;   // most shared, then written with capitals, then newest
        }

        /// <summary>The blueprints to remember as declined after Create selected (keys): see <see cref="DeclinedEntries"/>.</summary>
        public static List<string> Declines(IEnumerable<ProposedFamily> shown)
        {
            return DeclinedEntries(shown).Select(DeclineKey).Where(k => k.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();   // v17 G
        }

        /// <summary>v17 D / G: the blueprints to mark in their notes files after Create selected: the members the user deselected (all members of a suggestion the user cleared).</summary>
        public static List<BpEntry> DeclinedEntries(IEnumerable<ProposedFamily> shown)
        {
            // v17 G: only what the user deselected: selected when suggested (StartSelected) and not selected now. A suggestion that started unselected and was left alone is not declined.
            return (shown ?? new ProposedFamily[0]).SelectMany(p => p.Members.Where(m => p.StartSelected && m.StartSelected && !(p.Selected && m.Selected)).Select(m => m.E)).Where(e => e != null)
                .GroupBy(e => e.Path ?? e.Name ?? "", StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
        }

        /// <summary>What Create selected does: family name -> member folders, only for suggestions that will be created (see <see cref="ProposedFamily.WillCreate"/>).</summary>
        public static List<KeyValuePair<string, List<string>>> Plan(IEnumerable<ProposedFamily> shown)
        {
            var res = new List<KeyValuePair<string, List<string>>>();
            foreach (var p in (shown ?? new ProposedFamily[0]).Where(x => x.WillCreate))
            {
                var name = (p.Name ?? "").Trim();
                if (name.Length == 0) name = p.Existing ?? p.Key;
                var i = res.FindIndex(kv => string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase));
                var dirs = p.SelectedMembers.Select(e => e.Path).ToList();
                if (i >= 0) res[i].Value.AddRange(dirs); else res.Add(new KeyValuePair<string, List<string>>(name, dirs));
            }
            return res;
        }

        /// <summary>v18 Q: a rename, including a case-only change ("beluga" to "Beluga"). The same text and a blank name are not.</summary>
        public static bool RenameChanges(string current, string proposed)
        {
            current = (current ?? "").Trim();
            proposed = (proposed ?? "").Trim();
            return proposed.Length > 0 && !string.Equals(current, proposed, StringComparison.Ordinal);
        }

        /// <summary>
        /// v18 Q: another existing family this rename would merge into. A case-only change of the family being renamed is not a merge.
        /// Returns that family's listed name, or null.
        /// </summary>
        public static string MergeWarningName(string current, string proposed, IEnumerable<string> families)
        {
            if (!RenameChanges(current, proposed)) return null;
            current = (current ?? "").Trim();
            proposed = proposed.Trim();
            foreach (var raw in families ?? new string[0])
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var name = raw.Trim();
                if (string.Equals(name, current, StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(name, proposed, StringComparison.OrdinalIgnoreCase)) return name;
            }
            return null;
        }

        /// <summary>v18 Q: the name Make separate family offers. A trailing _1 / _2 is left off, so "Calypso_1" starts as "Calypso".</summary>
        public static string SeparateName(string blueprintName)
        {
            var s = (blueprintName ?? "").Trim();
            var t = CopySuffix.Replace(s, "").Trim();
            return t.Length == 0 ? s : t;
        }

        /// <summary>
        /// v18 Q: older copies of a keeper that was just given its own family. Same root family and variant, possible duplicates only.
        /// Splitting an older copy releases nothing. The copies are not given a family here.
        /// </summary>
        public static List<string> OlderCopiesOfSplitKeepers(IList<BpEntry> library, IEnumerable<BpEntry> split, RootRules rules = null)
        {
            var splitPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in split ?? new BpEntry[0]) if (e != null && !string.IsNullOrEmpty(e.Path)) splitPaths.Add(e.Path);
            var res = new List<string>();
            if (splitPaths.Count == 0) return res;
            var built = RootFamilies.Build(library, rules);
            if (built == null || built.Families == null) return res;
            foreach (var fam in built.Families)
            {
                if (fam == null || fam.Rows == null) continue;
                var variants = new HashSet<string>(StringComparer.Ordinal);
                foreach (var row in fam.Rows)
                {
                    if (row == null || row.Secondary || row.E == null || string.IsNullOrEmpty(row.E.Path)) continue;
                    if (!splitPaths.Contains(row.E.Path)) continue;
                    if (row.Status != RootFamilies.KeeperNewest && row.Status != RootFamilies.KeeperComplete) continue;
                    variants.Add(row.Variant ?? "");
                }
                if (variants.Count == 0) continue;
                foreach (var row in fam.Rows)
                {
                    if (row == null || row.Secondary || row.E == null || string.IsNullOrEmpty(row.E.Path)) continue;
                    if (row.Status != RootFamilies.PossibleDuplicate || !variants.Contains(row.Variant ?? "") || splitPaths.Contains(row.E.Path)) continue;
                    if (!res.Any(p => string.Equals(p, row.E.Path, StringComparison.OrdinalIgnoreCase))) res.Add(row.E.Path);
                }
            }
            return res;
        }

        /// <summary>
        /// v18 Q: Create selected must not file an older copy into the suggestion when its keeper was split into a different family.
        /// Left without a family of its own, the copy shows under that keeper's family.
        /// </summary>
        public static List<KeyValuePair<string, List<string>>> WithoutKeeperFollowers(IEnumerable<KeyValuePair<string, List<string>>> plan, IList<BpEntry> library, RootRules rules = null)
        {
            var built = RootFamilies.Build(library, rules);
            var res = new List<KeyValuePair<string, List<string>>>();
            foreach (var kv in plan ?? new KeyValuePair<string, List<string>>[0])
            {
                var drop = KeeperFollowerPaths(built, kv.Key);
                var keep = new List<string>();
                foreach (var path in kv.Value ?? new List<string>()) if (path == null || !drop.Contains(path)) keep.Add(path);
                if (keep.Count > 0) res.Add(new KeyValuePair<string, List<string>>(kv.Key, keep));
            }
            return res;
        }

        static HashSet<string> KeeperFollowerPaths(RootPlan plan, string target)
        {
            var drop = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            target = (target ?? "").Trim();
            if (plan == null || plan.Families == null) return drop;
            foreach (var fam in plan.Families)
            {
                if (fam == null || fam.Rows == null) continue;
                foreach (var row in fam.Rows)
                {
                    if (row == null || row.Secondary || row.E == null || row.Status != RootFamilies.PossibleDuplicate || string.IsNullOrEmpty(row.E.Path)) continue;
                    string only = null;
                    var several = false;
                    foreach (var keeper in fam.Rows)
                    {
                        if (keeper == null || keeper.Secondary || keeper.E == null) continue;
                        if (!string.Equals(keeper.Variant ?? "", row.Variant ?? "", StringComparison.Ordinal)) continue;
                        if (keeper.Status != RootFamilies.KeeperNewest && keeper.Status != RootFamilies.KeeperComplete) continue;
                        if (string.IsNullOrWhiteSpace(keeper.E.UserFamily)) continue;
                        var uf = keeper.E.UserFamily.Trim();
                        if (only == null) only = uf;
                        else if (!string.Equals(only, uf, StringComparison.OrdinalIgnoreCase)) { several = true; break; }
                    }
                    if (several || only == null || string.Equals(only, target, StringComparison.OrdinalIgnoreCase)) continue;
                    drop.Add(row.E.Path);
                }
            }
            return drop;
        }
    }
}
