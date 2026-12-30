using System;
using System.Collections.Generic;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>v17 C: the Family rules preview: how the suggestions differ between two sets of lists (suggestion name -> number of blueprints).</summary>
    public static class FamilyRulesPreview
    {
        /// <summary>"+ new: X (3 blueprints)", "- gone: Y (2 blueprints)", "~ X: 2 -> 5 blueprints", new ones first, then gone, then changed, each A-Z.</summary>
        public static List<string> Lines(IDictionary<string, int> before, IDictionary<string, int> after)
        {
            var res = new List<string>();
            foreach (var k in after.Keys.Where(k => !before.ContainsKey(k)).OrderBy(k => k, StringComparer.OrdinalIgnoreCase)) res.Add("+ new: " + k + " (" + Plural.N(after[k], "blueprint") + ")");
            foreach (var k in before.Keys.Where(k => !after.ContainsKey(k)).OrderBy(k => k, StringComparer.OrdinalIgnoreCase)) res.Add("- gone: " + k + " (" + Plural.N(before[k], "blueprint") + ")");
            foreach (var k in after.Keys.Where(k => before.ContainsKey(k) && before[k] != after[k]).OrderBy(k => k, StringComparer.OrdinalIgnoreCase)) res.Add("~ " + k + ": " + before[k] + " -> " + Plural.N(after[k], "blueprint"));
            return res;
        }
    }
}
