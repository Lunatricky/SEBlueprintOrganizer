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
        public List<BpEntry> SelectedMembers { get { return Members.Where(m => m.Selected).Select(m => m.E).ToList(); } }
        /// <summary>A new family needs at least 2 selected blueprints; an existing one at least 1.</summary>
        public int MinMembers { get { return Existing == null ? 2 : 1; } }
        public bool WillCreate { get { return Selected && SelectedMembers.Count >= MinMembers; } }
    }

    /// <summary>
    /// v17: "Suggested families". Blueprints that are in no family yet are grouped by their name stem (<see cref="Stem"/>); a group of 2 or more becomes a
    /// suggestion for a new family, and a group whose stem matches exactly one existing family is offered for that family. Blueprints already in a family
    /// are never suggested, and the ones the user left unselected (or took out of a family) are remembered (settings.json, FamilySuggestDeclined) and
    /// never suggested again. The app never creates or merges a family on its own.
    /// </summary>
    public static class FamilyProposals
    {
        static readonly Regex Spaces = new Regex(@"\s+", RegexOptions.Compiled);
        static readonly Regex TrailingNumber = new Regex(@"\s+\d+$", RegexOptions.Compiled);

        /// <summary>The name cleaned for display: underscores to spaces, single spaces, a trailing number dropped ("carrier_2" -> "carrier"). Case is kept.</summary>
        public static string Clean(string name)
        {
            var s = Spaces.Replace((name ?? "").Replace('_', ' '), " ").Trim();
            var t = TrailingNumber.Replace(s, "").Trim();
            return t.Length > 0 ? t : s;
        }

        /// <summary>The stem two names must share to be suggested together: <see cref="Clean"/>, lower case.</summary>
        public static string Stem(string name) { return Clean(name).ToLowerInvariant(); }

        /// <summary>How a blueprint is remembered in the declined list: its folder below Blueprints\local, lower case, forward slashes.</summary>
        public static string DeclineKey(BpEntry e)
        {
            if (e == null) return "";
            var p = !string.IsNullOrEmpty(e.RelPath) ? e.RelPath : !string.IsNullOrEmpty(e.Path) ? e.Path : e.Name ?? "";
            return p.Replace('\\', '/').Trim('/').ToLowerInvariant();
        }

        public static bool IsDeclined(BpEntry e, ICollection<string> declined)
        {
            return e != null && declined != null && declined.Count > 0 && declined.Contains(DeclineKey(e));
        }

        static HashSet<string> Set(IEnumerable<string> declined)
        {
            return new HashSet<string>((declined ?? new string[0]).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Replace('\\', '/').Trim('/').ToLowerInvariant()), StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>The existing families whose name, or a member's name, has the same stem as the blueprint's (not the one it is in).</summary>
        public static List<UserFamily> Matching(BpEntry e, IList<UserFamily> fams)
        {
            var res = new List<UserFamily>();
            if (e == null || fams == null) return res;
            var stem = Stem(e.Name);
            if (stem.Length == 0) return res;
            foreach (var f in fams)
            {
                if (f.Contains(e) || (e.UserFamily != null && string.Equals(f.Name, e.UserFamily.Trim(), StringComparison.OrdinalIgnoreCase))) continue;
                if (Stem(f.Name) == stem || f.Members.Any(m => Stem(m.Name) == stem)) res.Add(f);
            }
            return res;
        }

        /// <summary>
        /// The family of the one-click "Add to &lt;Family&gt;" for a blueprint: the only existing family its stem matches. Null when it matches none or
        /// several (then the Add to family… picker lists the matching ones first), when it is in a family already, or when the user declined it.
        /// </summary>
        public static UserFamily OneClick(BpEntry e, IList<UserFamily> fams, ICollection<string> declined = null)
        {
            if (e == null || e.Error != null || !string.IsNullOrWhiteSpace(e.UserFamily) || IsDeclined(e, declined)) return null;
            var m = Matching(e, fams);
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

        /// <summary>The suggestions for a library (see the class summary). Sorted by name.</summary>
        public static List<ProposedFamily> Build(IEnumerable<BpEntry> entries, IEnumerable<string> declined)
        {
            var all = (entries ?? new BpEntry[0]).Where(e => e != null).ToList();
            var fams = UserFamilies.Build(all);
            var no = Set(declined);
            var free = all.Where(e => e.Error == null && string.IsNullOrWhiteSpace(e.UserFamily) && !no.Contains(DeclineKey(e)) && Stem(e.Name).Length > 0).ToList();
            var res = new List<ProposedFamily>();
            foreach (var g in free.GroupBy(e => Stem(e.Name)))
            {
                var members = g.OrderByDescending(e => e.SbcTicks).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
                var match = fams.Where(f => Stem(f.Name) == g.Key || f.Members.Any(m => Stem(m.Name) == g.Key)).ToList();
                if (match.Count > 1) continue;   // several families share the stem: the user picks (Add to family…), never a suggestion
                var p = new ProposedFamily { Key = g.Key, Members = members.Select(e => new ProposedMember { E = e }).ToList() };
                if (match.Count == 1) { p.Existing = match[0].Name; p.Name = match[0].Name; }
                else
                {
                    if (members.Count < 2) continue;
                    p.Name = NameFor(members);
                }
                res.Add(p);
            }
            return res.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Key, StringComparer.Ordinal).ToList();
        }

        /// <summary>The name offered for a new family: the cleaned name most members share (then the newest member's).</summary>
        public static string NameFor(IList<BpEntry> newestFirst)
        {
            var names = newestFirst.Select(e => Clean(e.Name)).ToList();
            return names.Select((n, i) => new { n, i }).GroupBy(x => x.n, StringComparer.Ordinal)
                .OrderByDescending(g => g.Count()).ThenBy(g => g.Min(x => x.i)).First().Key;
        }

        /// <summary>The blueprints to remember as declined after Create selected: every member left unselected (all members of an unselected suggestion).</summary>
        public static List<string> Declines(IEnumerable<ProposedFamily> shown)
        {
            return (shown ?? new ProposedFamily[0]).SelectMany(p => p.Members.Where(m => !p.Selected || !m.Selected).Select(m => DeclineKey(m.E)))
                .Where(k => k.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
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
    }
}
