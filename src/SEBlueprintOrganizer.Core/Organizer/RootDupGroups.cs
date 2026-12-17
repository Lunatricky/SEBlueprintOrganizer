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
    /// secondary rows and a family with nothing to kill are left out. Nothing here writes a blueprint or a family.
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
    }
}
