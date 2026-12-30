using System;
using System.Collections.Generic;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>
    /// The folder search above the blueprint folder tree: a folder stays in the tree when its own name contains the text,
    /// or when a folder below it does (so the path to a match stays visible). Case-insensitive; an empty text keeps every folder.
    /// </summary>
    public static class FolderSearch
    {
        /// <summary>True when <paramref name="name"/> contains <paramref name="query"/> (trimmed, case-insensitive). An empty query matches.</summary>
        public static bool NameMatches(string name, string query)
        {
            var q = (query ?? "").Trim();
            if (q.Length == 0) return true;
            return (name ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>
        /// The folder paths (relative, "/" separated, as the tree tags them) that stay visible for <paramref name="query"/>:
        /// every folder whose own name matches, plus every parent of such a folder. "" (the "local" root) is included when it
        /// matches or has a matching folder below it. An empty query returns every folder.
        /// </summary>
        public static HashSet<string> VisibleFolders(IEnumerable<string> folders, string query)
        {
            var keep = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var q = (query ?? "").Trim();
            foreach (var f in folders ?? new string[0])
            {
                if (f == null) continue;
                if (q.Length == 0) { keep.Add(f); AddParents(keep, f); continue; }
                if (!NameMatches(LeafName(f), q)) continue;
                keep.Add(f);
                AddParents(keep, f);
            }
            if (q.Length == 0 || NameMatches("local", q)) keep.Add("");
            return keep;
        }

        /// <summary>The last part of a "/" separated folder path.</summary>
        public static string LeafName(string path)
        {
            if (string.IsNullOrEmpty(path)) return "local";
            var i = path.LastIndexOf('/');
            return i < 0 ? path : path.Substring(i + 1);
        }

        static void AddParents(HashSet<string> keep, string f)
        {
            var p = f;
            while (p.Contains("/"))
            {
                p = p.Substring(0, p.LastIndexOf('/'));
                keep.Add(p);
            }
            keep.Add("");
        }
    }
}
