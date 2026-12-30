using System;
using System.Collections.Generic;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>v13: one user-made family: related but different builds the user grouped with "Add to family…" (notes file "userFamily").</summary>
    public class UserFamily
    {
        public string Name;
        /// <summary>Newest first (bp.sbc time).</summary>
        public List<BpEntry> Members = new List<BpEntry>();
        public long NewestTicks { get { return Members.Count == 0 ? 0 : Members.Max(m => m.SbcTicks); } }
        public bool Contains(BpEntry e) { return e != null && Members.Any(m => string.Equals(m.Path, e.Path, StringComparison.OrdinalIgnoreCase)); }
    }

    /// <summary>v13: a family a Possible copies row could be added to, with its block-type similarity to the family's best-matching member.</summary>
    public class FamilyCandidate
    {
        public UserFamily Family;
        /// <summary>0..1: the highest overlap of the row with any member (propulsion guard applied).</summary>
        public double Score;
        public BpEntry BestMember;
        public int Pct { get { return (int)Math.Round(Score * 100); } }
        /// <summary>The dropdown text: "Nighthawk · 96 %".</summary>
        public string Label { get { return Family.Name + " · " + Pct + " %"; } }
    }

    /// <summary>
    /// v13: FAMILIES are user-made groups of related but different builds. The app never adds anything to a family on its own. Being in a family opts a
    /// blueprint out of near-duplicate, older-version and possible-copy deletion; an exact duplicate (Duplicates tab) and an _1 / (2) / - Copy name copy of
    /// another member are still flagged. What the app finds on its own (same name, exact and near duplicates, Possible copies) are COPIES.
    /// </summary>
    public static class UserFamilies
    {
        public const string NewFamily = "New family…";
        public const string KeepSeparate = "Keep separate";

        public static List<UserFamily> Build(IEnumerable<BpEntry> entries)
        {
            return (entries ?? new BpEntry[0]).Where(e => e != null && !string.IsNullOrWhiteSpace(e.UserFamily))
                .GroupBy(e => e.UserFamily.Trim(), StringComparer.OrdinalIgnoreCase)
                .Select(g => new UserFamily { Name = g.First().UserFamily.Trim(), Members = g.OrderByDescending(e => e.SbcTicks).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList() })
                .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static UserFamily Of(IEnumerable<UserFamily> fams, BpEntry e)
        {
            if (e == null || e.UserFamily == null || fams == null) return null;
            return fams.FirstOrDefault(f => string.Equals(f.Name, e.UserFamily.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The name without _1, (2), - Copy, v2 ... suffixes (stripped up to 3 times).</summary>
        public static string Root(string name)
        {
            var s = (name ?? "").Trim();
            for (int i = 0; i < 3; i++) { var t = FamilyName.StripOnce(s); if (t == s) break; s = t; }
            return s;
        }

        /// <summary>
        /// True when <paramref name="e"/> is an _1 / (2) / - Copy name copy of another blueprint of <paramref name="others"/>: its name has a suffix and another one
        /// has the same name without suffixes (that one is the original), or both have a suffix and the other one is newer (the newest is kept).
        /// </summary>
        public static bool IsSuffixCopy(BpEntry e, IEnumerable<BpEntry> others)
        {
            if (e == null) return false;
            var root = Root(e.Name);
            if (string.Equals(root, e.Name, StringComparison.OrdinalIgnoreCase) || root.Length == 0) return false;
            foreach (var o in others ?? new BpEntry[0])
            {
                if (o == null || ReferenceEquals(o, e) || string.Equals(o.Path, e.Path, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.Equals(Root(o.Name), root, StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(o.Name, root, StringComparison.OrdinalIgnoreCase)) return true;
                if (o.SbcTicks > e.SbcTicks || (o.SbcTicks == e.SbcTicks && string.Compare(o.Name, e.Name, StringComparison.OrdinalIgnoreCase) < 0)) return true;
            }
            return false;
        }

        /// <summary>Why a blueprint is not offered as a near / possible copy or an older version: it is in a family (and is not a name copy of another member). Null otherwise.</summary>
        public static string OptOutReason(BpEntry e, IList<UserFamily> fams)
        {
            var f = Of(fams, e);
            if (f == null) return null;
            if (IsSuffixCopy(e, f.Members)) return null;
            return "in family \"" + f.Name + "\"";
        }

        /// <summary>The same, with the families built from <paramref name="all"/>.</summary>
        public static string OptOutReason(BpEntry e, IEnumerable<BpEntry> all)
        {
            if (e == null || string.IsNullOrWhiteSpace(e.UserFamily)) return null;
            var name = e.UserFamily.Trim();
            var members = (all ?? new BpEntry[0]).Where(o => o != null && o.UserFamily != null && string.Equals(o.UserFamily.Trim(), name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (!members.Any(m => string.Equals(m.Path, e.Path, StringComparison.OrdinalIgnoreCase))) members.Add(e);
            if (IsSuffixCopy(e, members)) return null;
            return "in family \"" + name + "\"";
        }

        /// <summary>
        /// The families a blueprint could be added to, best first. A family is a candidate when its name or a member's name is related to the blueprint's name
        /// (the Possible copies stem rule) and the blueprint's block types overlap the BEST-matching member by at least 60 % (an ion and an atmospheric build
        /// never match). Order: similarity (whole %), then the family with more builds, then the newest family, then the name.
        /// </summary>
        public static List<FamilyCandidate> Candidates(BpEntry row, IList<UserFamily> fams, Func<BpEntry, Dictionary<string, int>> types = null)
        {
            var res = new List<FamilyCandidate>();
            if (row == null || fams == null || row.Error != null) return res;
            Func<BpEntry, Dictionary<string, int>> T = types ?? FamilySuggest.BlockTypes;
            var stem = FamilySuggest.Stem(row.Name);
            Dictionary<string, int> mine = null;
            foreach (var f in fams)
            {
                if (f.Contains(row) || f.Members.Count == 0) continue;
                var related = FamilySuggest.StemsMatch(stem, FamilySuggest.Stem(f.Name)) || f.Members.Any(m => FamilySuggest.StemsMatch(stem, FamilySuggest.Stem(m.Name)));
                if (!related) continue;
                if (mine == null) mine = T(row);
                double best = -1; BpEntry bm = null;
                foreach (var m in f.Members)
                {
                    if (m.Error != null || m.Path == null) continue;
                    var v = FamilySuggest.SuggestOverlap(mine, T(m));
                    if (v > best) { best = v; bm = m; }
                }
                if (bm != null && best >= FamilySuggest.MinOverlap) res.Add(new FamilyCandidate { Family = f, Score = best, BestMember = bm });
            }
            return Rank(res);
        }

        /// <summary>Similarity (whole %), then more builds, then newest, then name.</summary>
        public static List<FamilyCandidate> Rank(IEnumerable<FamilyCandidate> list)
        {
            return list.OrderByDescending(c => c.Pct).ThenByDescending(c => c.Family.Members.Count).ThenByDescending(c => c.Family.NewestTicks)
                .ThenBy(c => c.Family.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }
    }

    /// <summary>v13: one blueprint of a Possible copies group (Duplicates tab).</summary>
    public class PossibleRow
    {
        public FamilySuggestion S;
        public BpEntry E;
        /// <summary>The copies group (automatic family) it comes from.</summary>
        public string CopiesOf;
        /// <summary>Block-type overlap with the group's first representative (0..1).</summary>
        public double Overlap;
        public bool CanSelect;
        public bool IsNewest;
        public string Why;
        /// <summary>Families it could be added to, best first (the dropdown; "New family…" and "Keep separate" are always offered too).</summary>
        public List<FamilyCandidate> Candidates = new List<FamilyCandidate>();
        /// <summary>The dropdown default: the best candidate's label, else "New family…".</summary>
        public string DefaultChoice { get { return Candidates.Count > 0 ? Candidates[0].Label : UserFamilies.NewFamily; } }
        public List<string> Choices { get { return Candidates.Select(c => c.Label).Concat(new[] { UserFamilies.NewFamily, UserFamilies.KeepSeparate }).ToList(); } }
    }

    /// <summary>v13: a Possible copies group: blueprints with related names and at least 60 % block overlap (the old "Possible family").</summary>
    public class PossibleGroup
    {
        public FamilySuggestion S;
        public List<PossibleRow> Rows = new List<PossibleRow>();
        public BpEntry Newest;
        public string Key { get { return S.Key; } }
        public string Name { get { return S.SuggestedName; } }
        public IEnumerable<PossibleRow> Selectable { get { return Rows.Where(r => r.CanSelect); } }
    }

    /// <summary>v13: the Possible copies groups with their row states, select-all rules and family candidates.</summary>
    public static class PossibleCopies
    {
        public static List<PossibleGroup> Build(IList<FamilySuggestion> suggestions, IEnumerable<BpEntry> entries, KeptContext ctx, Func<BpEntry, Dictionary<string, int>> types = null)
        {
            var res = new List<PossibleGroup>();
            if (suggestions == null) return res;
            var all = (entries ?? new BpEntry[0]).Where(e => e != null).ToList();
            var fams = UserFamilies.Build(all);
            Func<BpEntry, string> rel = e => (e.RelPath ?? "").Replace('\\', '/').Trim('/');
            foreach (var s in suggestions)
            {
                var members = s.Members;
                // "Keep separate": the row is hidden when it was kept separate from any other blueprint of the group
                var rels = new HashSet<string>(members.Select(rel), StringComparer.OrdinalIgnoreCase);
                var vis = members.Where(e => e.KeptSeparateFrom == null || !e.KeptSeparateFrom.Any(x => !string.Equals(x, rel(e), StringComparison.OrdinalIgnoreCase) && rels.Contains(x.Trim('/')))).ToList();
                if (vis.Count < 2) continue;
                var famOf = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var f in s.Families) foreach (var m in f.Members) famOf[m.Path] = f.Name;
                if (vis.Select(e => famOf.ContainsKey(e.Path) ? famOf[e.Path] : e.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() < 2) continue;
                // every row in one family already: nothing left to decide
                var opted = vis.Select(e => UserFamilies.OptOutReason(e, fams)).ToList();
                if (opted.All(o => o != null) && vis.Select(e => e.UserFamily.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1) continue;
                var g = new PossibleGroup { S = s };
                g.Newest = vis.FirstOrDefault(e => ctx == null || !ctx.IsPart(e)) ?? vis[0];
                var rep0 = s.Reps[0];
                for (int i = 0; i < vis.Count; i++)
                {
                    var e = vis[i];
                    var r = new PossibleRow { S = s, E = e, CopiesOf = famOf.ContainsKey(e.Path) ? famOf[e.Path] : e.Family, IsNewest = ReferenceEquals(e, g.Newest) };
                    r.Overlap = ReferenceEquals(e, rep0) ? 1.0 : (types != null ? FamilySuggest.Overlap(types(rep0), types(e)) : FamilySuggest.Overlap(rep0, e));
                    var part = ctx != null && ctx.IsPart(e);
                    if (r.IsNewest) r.Why = "newest full blueprint of this group (kept, never selected by Select all)";
                    else if (e.Canonical) r.Why = "canonical (kept)";
                    else if (part) r.Why = "only a part of a fuller blueprint (kept)";
                    else if (opted[i] != null) r.Why = opted[i] + ": a related build, not a copy";
                    else { r.CanSelect = true; r.Why = "possible copy of \"" + g.Newest.Name + "\""; }
                    r.Candidates = UserFamilies.Candidates(e, fams, types);
                    g.Rows.Add(r);
                }
                res.Add(g);
            }
            return res;
        }

        public static List<string> Selectable(PossibleGroup g) { return g == null ? new List<string>() : g.Selectable.Select(r => r.E.Path).ToList(); }

        public static List<string> AllSelectable(IEnumerable<PossibleGroup> gs) { return gs.SelectMany(Selectable).Distinct(StringComparer.OrdinalIgnoreCase).ToList(); }

        /// <summary>Select all: every selectable row of every group (never a group's newest full blueprint, a canonical one, a part or a family member).</summary>
        public static int SelectAll(IEnumerable<PossibleGroup> gs, ISet<string> selected) { var c = AllSelectable(gs); foreach (var p in c) selected.Add(p); return c.Count; }

        public static TickState HeaderState(PossibleGroup g, ICollection<string> selected)
        {
            var c = Selectable(g);
            if (c.Count == 0) return TickState.None;
            var on = c.Count(selected.Contains);
            return on == 0 ? TickState.None : on == c.Count ? TickState.All : TickState.Some;
        }

        /// <summary>Group box click: all selected -> clear the group; otherwise select every selectable row of it.</summary>
        public static TickState Toggle(PossibleGroup g, ISet<string> selected)
        {
            var was = HeaderState(g, selected);
            foreach (var p in Selectable(g)) { if (was == TickState.All) selected.Remove(p); else selected.Add(p); }
            return HeaderState(g, selected);
        }

        /// <summary>The family name a dropdown choice stands for ("Nighthawk · 96 %" -> "Nighthawk"); null for "New family…", "Keep separate" or nothing.</summary>
        public static string FamilyOfChoice(string choice)
        {
            if (string.IsNullOrWhiteSpace(choice) || choice == UserFamilies.NewFamily || choice == UserFamilies.KeepSeparate) return null;
            var i = choice.LastIndexOf(" · ", StringComparison.Ordinal);
            return (i > 0 ? choice.Substring(0, i) : choice).Trim();
        }
    }
}
