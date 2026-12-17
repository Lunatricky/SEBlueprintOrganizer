using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>
    /// v18 A: how a blueprint name becomes a root and a variant for the guided cleanup. The v17 stem
    /// (<see cref="FamilyNames"/>) stays as it is; this is the separate rule set section 6 describes.
    /// Lists that are missing from settings.json use the defaults; a list the user emptied stays empty.
    /// Saving the lists never changes a family that already exists.
    /// </summary>
    public class RootRules
    {
        /// <summary>Creator and group tags dropped wherever they stand (the v17 ignore list: SHS, TORCH and MOC, and the same extras).</summary>
        public static readonly string[] DefaultIgnore = FamilyRules.DefaultIgnore;

        /// <summary>Never chosen as the root while another word can be. The old split words, plus the size and kind words section 6 adds. Vanilla stays a variant word: it is not on the ignore list.</summary>
        public static readonly string[] DefaultNever =
        {
            "Mini", "Drone", "Escort", "Station", "Base", "Rover", "Miner", "Fighter", "Turret", "Printer", "Module",
            "Heavy", "Light", "Small", "Large", "Big", "Ship", "Grid", "Vanilla",
        };

        /// <summary>A first word from this list is a prefix tag: the root is that word plus the next one (GAU Turret, UEA Hellas).</summary>
        public static readonly string[] DefaultPrefix = { "GAU", "UEA" };

        /// <summary>A root with at least this many blueprints can be "wide".</summary>
        public const int WideMinMembers = 6;

        /// <summary>Wide when at least this share of the members differ in the first word after the root. Then each member uses a two-word root.</summary>
        public const double WideVariety = 0.6;

        public readonly List<string> Ignore, Never, Prefix;

        public RootRules(IEnumerable<string> ignore, IEnumerable<string> never, IEnumerable<string> prefix)
        {
            Ignore = Distinct(ignore);
            Never = Distinct(never);
            Prefix = Distinct(prefix);
        }

        public static RootRules Defaults() { return new RootRules(DefaultIgnore, DefaultNever, DefaultPrefix); }

        /// <summary>Ignore words come from the v17 Family rules list. Never-root and prefix tags are the v18 lists (null = defaults).</summary>
        public static RootRules From(AppSettings s)
        {
            if (s == null) return Defaults();
            return new RootRules(s.FamilyIgnoreWords ?? DefaultIgnore.ToList(), s.RootNeverWords ?? DefaultNever.ToList(), s.RootPrefixTags ?? DefaultPrefix.ToList());
        }

        /// <summary>
        /// A list that matches its default (any order, any case) is written as null, so a later default still reaches the player.
        /// An emptied list stays empty. Ignore words belong to the v17 Family rules and are not written here.
        /// </summary>
        public void SaveTo(AppSettings s)
        {
            s.RootNeverWords = SameWords(Never, DefaultNever) ? null : Never.ToList();
            s.RootPrefixTags = SameWords(Prefix, DefaultPrefix) ? null : Prefix.ToList();
        }

        /// <summary>True when the list is the default. An empty list is not the default.</summary>
        static bool SameWords(List<string> list, string[] defaults)
        {
            var a = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (list != null) foreach (var w in list) { var n = Word(w); if (n.Length > 0) a.Add(n); }
            var b = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (defaults != null) foreach (var w in defaults) { var n = Word(w); if (n.Length > 0) b.Add(n); }
            return a.SetEquals(b);
        }

        static List<string> Distinct(IEnumerable<string> list)
        {
            return (list ?? new string[0]).Select(w => (w ?? "").Trim()).Where(w => w.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        public static string Word(string w) { return FamilyRules.Word(w); }

        public bool Ignores(string word) { var w = Word(word); return w.Length > 0 && Ignore.Any(x => Word(x) == w); }

        public bool IsNever(string word) { var w = Word(word); return w.Length > 0 && Never.Any(x => Word(x) == w); }

        public bool IsPrefix(string word) { var w = Word(word); return w.Length > 0 && Prefix.Any(x => Word(x) == w); }

        static readonly Regex Spaces = new Regex(@"\s+", RegexOptions.Compiled);
        static readonly Regex Leading = new Regex(@"^[\s\-:|·]+", RegexOptions.Compiled);
        /// <summary>A lone trailing roman "I" ("Pike I"). II .. IX are already stripped by <see cref="FamilyNames.BaseClean"/>; V and X are not.</summary>
        static readonly Regex LoneI = new Regex(@"(?<=\S)[\s\-]+I$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        static string StripLoneI(string s)
        {
            for (int i = 0; i < 5; i++)
            {
                var t = LoneI.Replace(s, "").Trim();
                if (t.Length == 0 || t == s) break;
                s = t;
            }
            return s;
        }

        /// <summary>The name for the root rules: v17 trailing marks, then a lone trailing I, then the ignore list. Case is kept. Never empty when the input was not.</summary>
        public static string Clean(string name, RootRules rules)
        {
            var s = StripLoneI(FamilyNames.BaseClean(name));
            if (rules == null || rules.Ignore.Count == 0) return s;
            var t = string.Join(" ", s.Split(' ').Where(w => w.Length > 0 && !rules.Ignores(w)));
            t = Spaces.Replace(Leading.Replace(t, ""), " ").Trim();
            return t.Length == 0 ? s : StripLoneI(FamilyNames.BaseClean(t));
        }

        /// <summary>A digit-led token ("2", "3x3") or a bracket tag ("[SIM]", "(Millitary)") is never a root.</summary>
        public static bool NeverRootToken(string display, RootRules rules)
        {
            var norm = Word(display);
            if (norm.Length == 0) return true;
            if (rules != null && rules.IsNever(norm)) return true;
            if (char.IsDigit(norm[0])) return true;
            if (display != null && display.Length >= 2)
            {
                char a = display[0], b = display[display.Length - 1];
                if ((a == '[' && b == ']') || (a == '(' && b == ')')) return true;
            }
            return false;
        }

        /// <summary>Root and variant of one name. <see cref="RootName.Skip"/> for a blank name or a game default grid name.</summary>
        public static RootName Parse(string name, RootRules rules)
        {
            var n = new RootName();
            n.Cleaned = Clean(name, rules ?? Defaults());
            if (n.Cleaned.Length == 0 || FamilyNames.IsGameDefault(n.Cleaned)) { n.Skip = true; return n; }
            var shown = new List<string>();
            foreach (var raw in n.Cleaned.Split(' '))
            {
                if (raw.Length == 0) continue;
                var norm = Word(raw);
                if (norm.Length == 0) continue;
                shown.Add(raw);
                n.Tokens.Add(norm);
            }
            if (n.Tokens.Count == 0) { n.Skip = true; return n; }
            n.First = n.Tokens[0];
            int ri = -1;
            for (int i = 0; i < n.Tokens.Count; i++) if (!NeverRootToken(shown[i], rules)) { ri = i; break; }
            n.RootAt = ri;
            if (ri < 0)
            {
                n.Root = string.Join(" ", n.Tokens.ToArray());
                n.Variant = "";
            }
            else
            {
                n.Root = n.Tokens[ri];
                var rest = new List<string>();
                for (int i = 0; i < n.Tokens.Count; i++) if (i != ri) rest.Add(n.Tokens[i]);
                n.Variant = string.Join(" ", rest.ToArray());
            }
            return n;
        }
    }

    /// <summary>One blueprint name after <see cref="RootRules.Parse"/> (and, when the root is wide or a prefix tag, after the two-word expansion).</summary>
    public class RootName
    {
        public bool Skip;
        public string Cleaned = "";
        /// <summary>Lower case. One word, or two after a wide root / prefix tag, or every word when all of them are never-root.</summary>
        public string Root = "";
        /// <summary>The other words, lower case, in order. Empty when the name is only the root.</summary>
        public string Variant = "";
        /// <summary>The first word of the cleaned name, lower case.</summary>
        public string First = "";
        public List<string> Tokens = new List<string>();
        /// <summary>Index of the root word in <see cref="Tokens"/>; -1 when every word was never-root and they were joined.</summary>
        public int RootAt = -1;
        /// <summary>True when a wide root or a prefix tag grew this into a two-word root.</summary>
        public bool Expanded;

        /// <summary>Take the first variant word onto the root ("gau" + "turret" -&gt; "gau turret"). No change when there is no variant word.</summary>
        public RootName ExpandFirst()
        {
            if (Variant == null || Variant.Length == 0) return this;
            var bits = Variant.Split(' ');
            var rest = new List<string>();
            for (int i = 1; i < bits.Length; i++) rest.Add(bits[i]);
            return new RootName
            {
                Cleaned = Cleaned,
                Root = Root + " " + bits[0],
                Variant = string.Join(" ", rest.ToArray()),
                First = First,
                Tokens = Tokens,
                RootAt = RootAt,
                Expanded = true,
            };
        }
    }
}
