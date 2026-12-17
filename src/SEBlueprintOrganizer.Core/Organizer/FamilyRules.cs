using System;
using System.Collections.Generic;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>
    /// v17 C: the user's three word lists for family names (the Family rules dialog; settings.json FamilyIgnoreWords / FamilySplitWords / FamilyKeepTogether;
    /// a list that is not in the file uses its defaults). They change how names are compared for Suggested families and the one-click family, nothing
    /// else: saving them never changes a family.
    /// <list type="bullet">
    /// <item>Words to ignore: dropped wherever they are in a name ("SHS Warthog H2" = "Warthog H2"; tags in brackets too).</item>
    /// <item>Words that split: always a separate family. They are never ignored, and a "kept together" pair whose names differ in such a word is refused.</item>
    /// <item>Names kept together: pairs "Name A = Name B" that are one family even though their names differ.</item>
    /// </list>
    /// </summary>
    public class FamilyRules
    {
        public static readonly string[] DefaultIgnore = { "SHS", "TOG", "TORCH", "MOC", "ANYX", "ETC", "ETD" };
        public static readonly string[] DefaultSplit = { "Mini", "Drone", "Escort", "Station", "Base", "Rover", "Miner", "Fighter", "Turret", "Printer", "Module" };
        public static readonly string[] DefaultTogether = new string[0];

        /// <summary>The lists in use (set by the window and the CLI from settings.json). Tests and the preview pass their own instead.</summary>
        public static FamilyRules Current = Defaults();

        public readonly List<string> Ignore, Split, KeepTogether;
        /// <summary>Kept-together pairs that were refused because their names differ in a word that splits.</summary>
        public readonly List<string> Refused = new List<string>();
        Dictionary<string, string> _parent;

        public FamilyRules(IEnumerable<string> ignore, IEnumerable<string> split, IEnumerable<string> together)
        {
            Ignore = Distinct(ignore);
            Split = Distinct(split);
            KeepTogether = (together ?? new string[0]).Select(NormPair).Where(p => p != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static FamilyRules Defaults() { return new FamilyRules(DefaultIgnore, DefaultSplit, DefaultTogether); }

        /// <summary>The lists from settings.json; a list that is not there (null) is its default, an empty list stays empty.</summary>
        public static FamilyRules From(AppSettings s)
        {
            if (s == null) return Defaults();
            return new FamilyRules(s.FamilyIgnoreWords ?? DefaultIgnore.ToList(), s.FamilySplitWords ?? DefaultSplit.ToList(), s.FamilyKeepTogether ?? DefaultTogether.ToList());
        }

        public void SaveTo(AppSettings s)
        {
            s.FamilyIgnoreWords = Ignore.ToList(); s.FamilySplitWords = Split.ToList(); s.FamilyKeepTogether = KeepTogether.ToList();
        }

        public bool SameAs(FamilyRules o)
        {
            Func<List<string>, List<string>, bool> eq = (a, b) => a.Count == b.Count && !a.Except(b, StringComparer.OrdinalIgnoreCase).Any();
            return o != null && eq(Ignore, o.Ignore) && eq(Split, o.Split) && eq(KeepTogether, o.KeepTogether);
        }

        static List<string> Distinct(IEnumerable<string> l)
        {
            return (l ?? new string[0]).Select(w => (w ?? "").Trim()).Where(w => w.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>A word as compared: no brackets or punctuation around it, lower case ("[SHS]" -> "shs").</summary>
        public static string Word(string w) { return (w ?? "").Trim().Trim('[', ']', '(', ')', '{', '}', ',', ';', ':', '-', '.').ToLowerInvariant(); }

        public bool Splits(string word) { var w = Word(word); return w.Length > 0 && Split.Any(x => Word(x) == w); }

        /// <summary>A word that is dropped from names (never one that splits).</summary>
        public bool Ignores(string word) { var w = Word(word); return w.Length > 0 && Ignore.Any(x => Word(x) == w) && !Splits(w); }

        HashSet<string> SplitWords(string stem) { return new HashSet<string>((stem ?? "").Split(' ').Where(Splits).Select(Word)); }

        /// <summary>True when the two stems differ in a word that splits: they can never be one family.</summary>
        public bool SplitApart(string a, string b) { return !SplitWords(a).SetEquals(SplitWords(b)); }

        /// <summary>"Name A = Name B" (spaces around = tidied); null when the line is not a pair.</summary>
        public static string NormPair(string line)
        {
            var parts = (line ?? "").Split('=');
            if (parts.Length != 2) return null;
            var a = parts[0].Trim(); var b = parts[1].Trim();
            return a.Length == 0 || b.Length == 0 ? null : a + " = " + b;
        }

        /// <summary>The stem a kept-together pair maps this stem to (the first name of its group); the stem itself otherwise.</summary>
        public string Together(string stem)
        {
            if (KeepTogether.Count == 0 || string.IsNullOrEmpty(stem)) return stem;
            if (_parent == null) BuildPairs();
            var s = stem; var guard = 0;
            string p;
            while (_parent.TryGetValue(s, out p) && p != s && guard++ < 100) s = p;
            return s;
        }

        void BuildPairs()
        {
            var parent = new Dictionary<string, string>(StringComparer.Ordinal);
            Func<string, string> root = x => { var g = 0; string q; while (parent.TryGetValue(x, out q) && q != x && g++ < 100) x = q; return x; };
            Refused.Clear();
            foreach (var pair in KeepTogether)
            {
                var parts = pair.Split('=');
                var a = FamilyNames.Clean(parts[0], this).ToLowerInvariant();
                var b = FamilyNames.Clean(parts[1], this).ToLowerInvariant();
                if (a.Length == 0 || b.Length == 0 || a == b) continue;
                if (SplitApart(a, b)) { Refused.Add(pair); continue; }
                var ra = root(a); var rb = root(b);
                if (ra != rb) parent[rb] = ra;
            }
            _parent = parent;
        }

        /// <summary>Words from the dialog's text: one per line (commas and semicolons separate too).</summary>
        public static List<string> ParseWords(string text)
        {
            return Distinct((text ?? "").Split(new[] { '\r', '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries));
        }

        /// <summary>Pairs from the dialog's text: one "Name A = Name B" per line; lines that are not a pair go to <paramref name="bad"/>.</summary>
        public static List<string> ParsePairs(string text, out List<string> bad)
        {
            bad = new List<string>();
            var res = new List<string>();
            foreach (var line in (text ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (line.Trim().Length == 0) continue;
                var p = NormPair(line);
                if (p == null) bad.Add(line.Trim()); else if (!res.Contains(p, StringComparer.OrdinalIgnoreCase)) res.Add(p);
            }
            return res;
        }
    }
}
