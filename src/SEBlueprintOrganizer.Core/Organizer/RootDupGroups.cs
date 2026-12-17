using System;
using System.Collections.Generic;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>v18 L: the possible duplicates of one family, for the Duplicates tab. Kill lists only these rows.</summary>
    public class RootDupGroup
    {
        public string Name;
        public List<RootRow> Older = new List<RootRow>();
        /// <summary>Stable key for the collapsible header. The name is the family the rows were grouped under.</summary>
        public string CollapseKey { get { return "rootdup:" + (Name ?? ""); } }
    }

    /// <summary>
    /// v18 L: groups possible-duplicate rows by family for "Kill all older copies in this family".
    /// A row's own user family wins. Otherwise, when the keepers of the same variant share exactly one user family,
    /// the older copies follow that family. Otherwise the root family name is used. Keepers, different-grid rows,
    /// secondary rows and a family with nothing to kill are left out.
    /// v18 O: Kill all leaves a numbered series and an "older copy has more blocks" row for the user to check, and
    /// only the rows the search, folder and Selected only filters are showing. Nothing here writes a blueprint or a family.
    /// </summary>
    public static class RootDupGroups
    {
        public static List<RootDupGroup> Build(IList<BpEntry> entries, RootRules rules = null)
        {
            return Build(RootFamilies.Build(entries, rules));
        }

        public static List<RootDupGroup> Build(RootPlan plan)
        {
            var groups = new Dictionary<string, RootDupGroup>(StringComparer.OrdinalIgnoreCase);
            if (plan == null || plan.Families == null) return new List<RootDupGroup>();
            foreach (var fam in plan.Families)
            {
                if (fam == null || fam.Rows == null) continue;
                foreach (var row in fam.Rows)
                {
                    if (row == null || row.Secondary || row.E == null) continue;
                    if (row.Status != RootFamilies.PossibleDuplicate) continue;
                    var name = GroupName(fam, row);
                    if (string.IsNullOrWhiteSpace(name)) name = fam.Name;
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    name = name.Trim();
                    RootDupGroup g;
                    if (!groups.TryGetValue(name, out g))
                    {
                        g = new RootDupGroup { Name = name };
                        groups[name] = g;
                    }
                    g.Older.Add(row);
                }
            }
            foreach (var g in groups.Values)
            {
                g.Older.Sort((a, b) =>
                {
                    int c = b.E.SbcTicks.CompareTo(a.E.SbcTicks);
                    if (c != 0) return c;
                    return string.Compare(a.E.Name, b.E.Name, StringComparison.OrdinalIgnoreCase);
                });
            }
            return groups.Values.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>The family header for this older copy. Own user family, else the one keeper family of the same variant, else the root family name.</summary>
        static string GroupName(RootFamily fam, RootRow row)
        {
            if (!string.IsNullOrWhiteSpace(row.E.UserFamily)) return row.E.UserFamily.Trim();
            string only = null;
            foreach (var other in fam.Rows)
            {
                if (other == null || other.Secondary || other.E == null) continue;
                if (!string.Equals(other.Variant ?? "", row.Variant ?? "", StringComparison.Ordinal)) continue;
                if (other.Status != RootFamilies.KeeperNewest && other.Status != RootFamilies.KeeperComplete) continue;
                if (string.IsNullOrWhiteSpace(other.E.UserFamily)) continue;
                var uf = other.E.UserFamily.Trim();
                if (only == null) only = uf;
                else if (!string.Equals(only, uf, StringComparison.OrdinalIgnoreCase)) return fam.Name;
            }
            return only ?? fam.Name;
        }

        /// <summary>v18 O: a numbered series ("check before you select it") or an older copy with more blocks. Kill all leaves it.</summary>
        public static bool NeedsCheck(RootRow row)
        {
            if (row == null) return false;
            if (row.Reason != null && row.Reason.IndexOf("check before you select it", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (row.Flag != null && row.Flag.IndexOf("older copy has more blocks", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        /// <summary>
        /// v18 O: the older copies the Duplicates tab is showing for this family. A search that matches the family name shows
        /// every member that passes the folder and Selected only filters. Otherwise a member must match the search itself.
        /// </summary>
        public static List<RootRow> Visible(RootDupGroup group, string search, FilterChoice folder, bool selectedOnly, ICollection<string> selected)
        {
            var res = new List<RootRow>();
            if (group == null || group.Older == null) return res;
            search = search ?? "";
            var familyHit = search.Length == 0 || TabSearch.Matches(search, group.Name);
            foreach (var row in group.Older)
            {
                if (row == null || row.E == null) continue;
                if (folder != null && !folder.Passes(DupFilters.FolderOf(row.E.RelPath))) continue;
                if (!familyHit && !TabSearch.Matches(search, row.E.Name, row.E.RelPath, group.Name, row.Reason, row.Flag)) continue;
                if (selectedOnly && (selected == null || string.IsNullOrEmpty(row.E.Path) || !selected.Contains(row.E.Path))) continue;
                res.Add(row);
            }
            return res;
        }

        /// <summary>v18 O: of the rows on screen, the ones Kill all may send to the bin, and the ones left for a check.</summary>
        public static void Partition(IEnumerable<RootRow> visible, out List<RootRow> kill, out List<RootRow> skipped)
        {
            kill = new List<RootRow>();
            skipped = new List<RootRow>();
            if (visible == null) return;
            foreach (var row in visible)
            {
                if (row == null || row.E == null || row.Status != RootFamilies.PossibleDuplicate) continue;
                if (NeedsCheck(row)) skipped.Add(row);
                else kill.Add(row);
            }
        }

        /// <summary>v18 O: the confirm line when Kill all left flagged or numbered-series copies. Null when nothing was skipped.</summary>
        public static string SkipNote(IList<RootRow> skipped)
        {
            if (skipped == null || skipped.Count == 0) return null;
            int series = 0, blocks = 0;
            foreach (var row in skipped)
            {
                if (row != null && row.Reason != null && row.Reason.IndexOf("check before you select it", StringComparison.OrdinalIgnoreCase) >= 0) series++;
                if (row != null && row.Flag != null && row.Flag.IndexOf("older copy has more blocks", StringComparison.OrdinalIgnoreCase) >= 0) blocks++;
            }
            var why = new List<string>();
            if (series > 0) why.Add("numbered series");
            if (blocks > 0) why.Add("older copy has more blocks");
            var tail = why.Count == 0 ? "" : " (" + string.Join("; ", why.ToArray()) + ")";
            return Plural.N(skipped.Count, "copy", "copies") + " skipped and left for you to check" + tail + ".";
        }
    }
}
