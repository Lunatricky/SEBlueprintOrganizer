using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>
    /// v17 name rules for Suggested families and the one-click family. Case, extra spaces and underscores are ignored; from the END of the name these are
    /// stripped, again and again until nothing changes: version marks (" 2", "v3", "v2.1", "Mk2", "Mk II", "II" .. "IX", "(1)", "#1", " - Copy"), work words (old, new, fixed,
    /// final, WIP, backup) and dates (2024-05-01, 2024.05, 01-05-2024, 20240501). A word in the middle, or an extra descriptive word, keeps a name apart:
    /// "Carrier Escort" and "Heavy Carrier" are not "Carrier"; "Carrier v3 fixed" and "carrier_2" are. A number glued to a word stays ("F35").
    /// </summary>
    public static class FamilyNames
    {
        static readonly Regex Spaces = new Regex(@"\s+", RegexOptions.Compiled);
        const string Sep = @"[\s\-]*";
        static readonly Regex[] Trailing =
        {
            new Regex(Sep + @"\bcopy(\s*\(\d+\))?$", RegexOptions.Compiled | RegexOptions.IgnoreCase),                                   // " - Copy", "Copy (2)"
            new Regex(@"\s*\(\d+\)$", RegexOptions.Compiled),                                                                            // "(1)"
            new Regex(@"[\s\-]*#\s?\d+$", RegexOptions.Compiled),                                                                        // "#1"
            new Regex(Sep + @"\b(\d{4}[-.]\d{1,2}([-.]\d{1,2})?|\d{1,2}[-.]\d{1,2}[-.]\d{2,4}|(19|20)\d{6})$", RegexOptions.Compiled),    // dates
            new Regex(Sep + @"\bv\.?\s?\d+(\.\d+)*[a-z]?$", RegexOptions.Compiled | RegexOptions.IgnoreCase),                              // v3, v2.1, V 2
            new Regex(Sep + @"\bmk\.?\s?(\d+|[ivx]+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase),                                 // Mk2, MkII, Mk 3
            new Regex(@"[\s\-]+(?i:ii|iii|iv|vi|vii|viii|ix)$", RegexOptions.Compiled),                                                       // v17 E / H: II .. IX after a word (not V or X: "Block V", "Model X")
            new Regex(@"[\s\-]+\d+(\.\d+)*$", RegexOptions.Compiled),                                                                     // " 2", "-3", " 1.5"
            new Regex(Sep + @"\b(old|new|fixed|final|wip|backup)$", RegexOptions.Compiled | RegexOptions.IgnoreCase),                     // work words
            new Regex(@"[\s\-]+$", RegexOptions.Compiled),
        };

        /// <summary>The words that are stripped from the end of a name (besides version marks and dates).</summary>
        public static readonly string[] WorkWords = { "old", "new", "fixed", "final", "WIP", "backup" };

        /// <summary>The name for display: underscores to spaces, single spaces, the trailing marks above stripped (never down to nothing). Case is kept.</summary>
        public static string Clean(string name) { return Clean(name, FamilyRules.Current); }

        /// <summary>The trailing marks only (no word lists).</summary>
        public static string BaseClean(string name)
        {
            var s = Spaces.Replace((name ?? "").Replace('_', ' '), " ").Trim();
            for (int guard = 0; guard < 40; guard++)
            {
                var before = s;
                foreach (var rx in Trailing)
                {
                    var t = rx.Replace(s, "").Trim();
                    if (t.Length > 0 && t != s) { s = t; break; }
                }
                if (s == before) break;
            }
            return s;
        }

        /// <summary>
        /// v17 B2: the names the game gives a new grid ("Small Grid 4415", "Large Grid", "Static Grid", and the Chinese ones). The number is a random id, so
        /// two of them are different builds: never suggested as a family, never a one-click family.
        /// </summary>
        public static readonly string[] GameDefaults = { "small grid", "large grid", "static grid", "小型网格", "大型网格", "静态网格" };

        public static bool IsGameDefault(string stem) { return GameDefaults.Contains((stem ?? "").Trim().ToLowerInvariant()); }

        /// <summary>The stem two names must share to belong to one family: <see cref="Clean"/> in lower case.</summary>
        public static string Stem(string name) { return Stem(name, FamilyRules.Current); }

        static readonly Regex Leading = new Regex(@"^[\s\-:|·]+", RegexOptions.Compiled);

        /// <summary>v17 C: <see cref="BaseClean"/>, then the user's words to ignore dropped (never a word that splits; never down to nothing). Case is kept.</summary>
        public static string Clean(string name, FamilyRules rules)
        {
            var s = BaseClean(name);
            if (rules == null || rules.Ignore.Count == 0) return s;
            var t = string.Join(" ", s.Split(' ').Where(w => !rules.Ignores(w)));
            t = Spaces.Replace(Leading.Replace(t, ""), " ").Trim();   // "ANYX - Antaeus" -> "Antaeus"
            return t.Length == 0 ? s : BaseClean(t);
        }

        /// <summary>v17 C: the stem with the user's lists: <see cref="Clean(string, FamilyRules)"/> in lower case, then a kept-together name mapped to its partner.</summary>
        public static string Stem(string name, FamilyRules rules)
        {
            var s = Clean(name, rules).ToLowerInvariant();
            return rules == null ? s : rules.Together(s);
        }
    }

    /// <summary>v17: station or ship, read from bp.sbc (the first grid's IsStatic; the block list is skipped). Cached per folder and bp.sbc time.</summary>
    public static class GridKind
    {
        static readonly ConcurrentDictionary<string, KeyValuePair<long, bool?>> Cache = new ConcurrentDictionary<string, KeyValuePair<long, bool?>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>True for a station, false for a ship, null when it cannot be read.</summary>
        public static bool? IsStation(BpEntry e)
        {
            if (e == null || string.IsNullOrEmpty(e.Path) || e.Error != null) return null;
            KeyValuePair<long, bool?> c;
            if (Cache.TryGetValue(e.Path, out c) && c.Key == e.SbcTicks) return c.Value;
            var v = Read(e.Path);
            Cache[e.Path] = new KeyValuePair<long, bool?>(e.SbcTicks, v);
            return v;
        }

        public static bool? Read(string dir)
        {
            var f = Path.Combine(dir ?? "", "bp.sbc");
            if (!File.Exists(f)) return null;
            try
            {
                using (var r = XmlReader.Create(f, new XmlReaderSettings { IgnoreComments = true, IgnoreWhitespace = true, DtdProcessing = DtdProcessing.Ignore }))
                {
                    var depthGrid = -1;
                    while (r.Read())
                    {
                        if (r.NodeType == XmlNodeType.EndElement && depthGrid >= 0 && r.Depth == depthGrid) return false;   // the first grid ended without IsStatic = a ship
                        if (r.NodeType != XmlNodeType.Element) continue;
                        if (depthGrid < 0 && (r.LocalName == "CubeGrid" || r.LocalName == "MyObjectBuilder_CubeGrid")) { depthGrid = r.Depth; if (r.IsEmptyElement) return false; continue; }
                        if (depthGrid < 0) continue;
                        if (r.LocalName == "CubeBlocks" && !r.IsEmptyElement) { r.Skip(); if (r.NodeType == XmlNodeType.EndElement && r.Depth == depthGrid) return false; if (r.NodeType == XmlNodeType.Element && r.LocalName == "IsStatic") return string.Equals(r.ReadElementContentAsString().Trim(), "true", StringComparison.OrdinalIgnoreCase); continue; }
                        if (r.LocalName == "IsStatic") return string.Equals(r.ReadElementContentAsString().Trim(), "true", StringComparison.OrdinalIgnoreCase);
                    }
                }
            }
            catch (Exception ex) { Log.Warn("Station or ship: " + f + ": " + ex.Message); }
            return null;
        }
    }
}
