using System;
using System.Collections.Generic;
using System.Linq;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer.Core.Tests
{
    static partial class Program
    {
        static BpEntry Bp17(string rel, long ticks, string fam = null, string grid = "Large", int blocks = 500)
        {
            var name = rel.Substring(rel.LastIndexOf('/') + 1);
            return new BpEntry { Name = name, RelPath = rel, Path = @"C:\bp\" + rel.Replace('/', '\\'), SbcTicks = ticks, UserFamily = fam, GridSize = grid, Blocks = blocks };
        }

        /// <summary>v17 commit A: Suggested families (simple stem), declined blueprints, the one-click Add to &lt;Family&gt; and the picker order.</summary>
        static void FamilyProposalTests()
        {
            Eq("v17 stem: underscore and trailing number", "carrier", FamilyProposals.Stem("carrier_2"));
            Eq("v17 stem: case and extra spaces", "carrier", FamilyProposals.Stem("  Carrier   7 "));
            Eq("v17 stem: a number inside a word stays", "f35", FamilyProposals.Stem("F35"));
            Eq("v17 stem: a name that is only a number keeps it", "2", FamilyProposals.Stem("2"));
            Eq("v17 clean keeps the case", "Heavy Carrier", FamilyProposals.Clean("Heavy_Carrier_3"));

            var carrier = Bp17("Ships/Carrier", 300);
            var carrier2 = Bp17("Ships/Old/carrier_2", 200);
            var escort = Bp17("Ships/Carrier Escort", 250);
            var heavy = Bp17("Ships/Heavy Carrier", 260);
            var warthog = Bp17("Ships/Warthog", 100, "Warthog line");
            var warthog2 = Bp17("Ships/Warthog 2", 400);
            var broken = Bp17("Ships/Carrier 3", 500); broken.Error = "unreadable";
            var all = new List<BpEntry> { carrier, carrier2, escort, heavy, warthog, warthog2, broken };
            var props = FamilyProposals.Build(all, null);
            Eq("v17 suggestions: Carrier (new) and Warthog line (existing)", "Carrier|Warthog line", string.Join("|", props.Select(p => p.Name)));
            var pc = props.First(p => p.Name == "Carrier");
            Eq("v17 Carrier: the two carriers, newest first; Escort, Heavy Carrier and the unreadable one are not in it", "Carrier|carrier_2", string.Join("|", pc.Members.Select(m => m.E.Name)));
            Eq("v17 Carrier: a new family", null, pc.Existing);
            Eq("v17 Carrier: everything selected", true, pc.Selected && pc.Members.All(m => m.Selected));
            var pw = props.First(p => p.Name == "Warthog line");
            Eq("v17 Warthog 2: offered for the existing family its stem matches", "Warthog line", pw.Existing);
            Eq("v17 Warthog 2: one member is enough for an existing family", true, pw.WillCreate && pw.Members.Count == 1);
            Eq("v17 a blueprint already in a family is never suggested", false, props.Any(p => p.Members.Any(m => m.E == warthog)));
            Eq("v17 a single blueprint never makes a new family", false, props.Any(p => p.Members.Any(m => m.E == escort || m.E == heavy)));

            // declined: left unselected before -> never suggested again (the carrier pair falls under 2)
            var declined = new List<string> { FamilyProposals.DeclineKey(carrier2) };
            Eq("v17 decline key: folder below local, lower case, forward slashes", "ships/old/carrier_2", FamilyProposals.DeclineKey(carrier2));
            Eq("v17 declined blueprint: the Carrier suggestion is gone", false, FamilyProposals.Build(all, declined).Any(p => p.Name == "Carrier"));

            // Create selected: plan and declines
            pc.Members[1].Selected = false;
            Eq("v17 plan: a new family with one selected blueprint is not created", false, pc.WillCreate);
            pc.Members[1].Selected = true; pw.Selected = false;
            var plan = FamilyProposals.Plan(props);
            Eq("v17 plan: only the selected suggestion", "Carrier:2", string.Join(",", plan.Select(kv => kv.Key + ":" + kv.Value.Count)));
            Eq("v17 declines: every member of an unselected suggestion", "ships/warthog 2", string.Join(",", FamilyProposals.Declines(props)));
            pc.Name = "  Carrier line ";
            Eq("v17 plan: the edited name is used (trimmed)", "Carrier line", FamilyProposals.Plan(props)[0].Key);

            // one-click Add to <Family>
            var fams = UserFamilies.Build(all);
            Eq("v17 one-click: Warthog 2 -> Warthog line", "Warthog line", FamilyProposals.OneClick(warthog2, fams) == null ? null : FamilyProposals.OneClick(warthog2, fams).Name);
            Eq("v17 one-click: none for a name that matches no family", null, FamilyProposals.OneClick(escort, fams));
            Eq("v17 one-click: none for a declined blueprint", null, FamilyProposals.OneClick(warthog2, fams, new List<string> { "ships/warthog 2" }));
            Eq("v17 one-click: none for a family member", null, FamilyProposals.OneClick(warthog, fams));
            var w1 = Bp17("Ships/Warthog_1", 50, "Warthog racing");
            var all2 = new List<BpEntry>(all) { w1 };
            var fams2 = UserFamilies.Build(all2);
            Eq("v17 one-click: none when the stem matches two families", null, FamilyProposals.OneClick(warthog2, fams2));
            Eq("v17 two matching families: no suggestion either", false, FamilyProposals.Build(all2, null).Any(p => p.Members.Any(m => m.E == warthog2)));
            var zed = Bp17("Ships/Zed", 10, "Aardvark"); var all3 = new List<BpEntry>(all2) { zed };
            Eq("v17 picker: the matching families first, then the rest A-Z", "Warthog line|Warthog racing|Aardvark", string.Join("|", FamilyProposals.PickerOrder(new[] { warthog2 }, UserFamilies.Build(all3))));
            Eq("v17 one-click for several rows: all must go to the same family", null, FamilyProposals.OneClickAll(new[] { warthog2, escort }, fams));
            Eq("v17 one-click for several rows: same family", "Warthog line", FamilyProposals.OneClickAll(new[] { warthog2, Bp17("Ships/warthog_7", 5) }, fams).Name);

            // settings: remembered once, case-insensitive
            var s = new AppSettings();
            Eq("v17 settings: two new declines", 2, s.DeclineFamilySuggestions(new[] { "ships/a", "ships/b", "SHIPS/A" }));
            Eq("v17 settings: nothing new the second time", 0, s.DeclineFamilySuggestions(new[] { "ships/b" }));
            Eq("v17 settings: not shown yet by default", false, s.FamilySuggestShown);
        }

        /// <summary>v17 commit B: the name rules (version marks, work words, dates, repeatedly; middle / extra words keep names apart) and the kind splits.</summary>
        static void FamilyNameRuleTests()
        {
            var same = new[] { "Carrier", "carrier_2", "Carrier v3 fixed", "Carrier  V2.1", "Carrier Mk2", "Carrier MkII", "Carrier Mk 3", "Carrier (1)", "Carrier - Copy", "Carrier - Copy (2)",
                               "Carrier old", "Carrier NEW", "Carrier final", "Carrier WIP", "carrier_backup", "Carrier 2024-05-01", "Carrier 2023.12", "Carrier 01-05-2024", "Carrier_20240501",
                               "Carrier backup 2023.12.24 v2", "Carrier v2 final (3)", "Carrier-2", "CARRIER 1.5" };
            foreach (var n in same) Eq("v17 name rule: \"" + n + "\" is Carrier", "carrier", FamilyNames.Stem(n));
            var apart = new[] { "Carrier Escort", "Heavy Carrier", "Carrier Escort v2", "Carrier Mini", "New Carrier", "Old Carrier" };
            foreach (var n in apart) Check("v17 name rule: \"" + n + "\" is not Carrier", FamilyNames.Stem(n) != "carrier", FamilyNames.Stem(n));
            Eq("v17 name rule: a middle word stays (Carrier Escort v2)", "carrier escort", FamilyNames.Stem("Carrier Escort v2"));
            Eq("v17 name rule: a number glued to a word stays", "f35", FamilyNames.Stem("F35"));
            Eq("v17 name rule: never stripped to nothing (Mk2)", "mk2", FamilyNames.Stem("Mk2"));
            Eq("v17 name rule: a name that is only a date keeps its first part", "2024", FamilyNames.Stem("2024-05-01"));
            Eq("v17 name rule: display keeps the case", "Heavy Carrier", FamilyNames.Clean("Heavy_Carrier v3 fixed"));
            Eq("v17 name rule: words like 'Copter' are not 'Copy'", "carrier copter", FamilyNames.Stem("Carrier Copter"));
            Eq("v17 name rule: a lone v is a word, not a version (v needs a number)", "rover v", FamilyNames.Stem("Rover v"));

            // kinds: grid size and station / ship split a stem; 5x block counts warn and start unselected
            var st = new Dictionary<string, bool?>();
            Func<BpEntry, bool?> isSt = e => { bool? v; return st.TryGetValue(e.Name, out v) ? v : false; };
            var l1 = Bp17("Ships/Carrier", 500, null, "Large", 900); var l2 = Bp17("Ships/Carrier v3 fixed", 400, null, "Large", 950);
            var s1 = Bp17("Ships/Carrier_small", 300, null, "Small", 200); s1.Name = "carrier 2"; var s2 = Bp17("Ships/carrier small 3", 200, null, "Small", 210); s2.Name = "Carrier old";
            var props = FamilyProposals.Build(new List<BpEntry> { l1, l2, s1, s2 }, null, isSt);
            Eq("v17 kinds: large and small grid are two suggestions, named by grid", "Carrier (large grid)|Carrier (small grid)", string.Join("|", props.Select(p => p.Name)));
            var b1 = Bp17("Bases/Outpost", 500, null, "Large", 3000); var b2 = Bp17("Bases/Outpost v2", 400, null, "Large", 3100); var b3 = Bp17("Ships/Outpost 3", 300, null, "Large", 2900);
            st["Outpost"] = true; st["Outpost v2"] = true;
            props = FamilyProposals.Build(new List<BpEntry> { b1, b2, b3 }, null, isSt);
            Eq("v17 kinds: a station and a ship with the same name are not one family (the lone ship is not suggested)", "Outpost (station):2", string.Join("|", props.Select(p => p.Name + ":" + p.Members.Count)));
            var big = Bp17("Ships/Frigate", 500, null, "Large", 4000); var tiny = Bp17("Ships/Frigate 2", 400, null, "Large", 700);
            props = FamilyProposals.Build(new List<BpEntry> { big, tiny }, null, isSt);
            Eq("v17 5x blocks: still suggested", 1, props.Count);
            Eq("v17 5x blocks: unselected, with a warning", true, !props[0].Selected && props[0].Members.All(m => !m.Selected) && props[0].Warning != null && props[0].Warning.Contains("5x"));
            tiny.Blocks = 801;
            Eq("v17 under 5x: selected, no warning", true, FamilyProposals.Build(new List<BpEntry> { big, tiny }, null, isSt)[0].Selected);

            // one-click and existing families respect the kind; two matching families -> picker, not one-click
            var fam = Bp17("Ships/Lancer", 100, "Lancer line", "Large");
            var cand = Bp17("Ships/Lancer v4 final", 200, null, "Small");
            var fams = UserFamilies.Build(new List<BpEntry> { fam, cand });
            Eq("v17 one-click: a small-grid Lancer does not join a large-grid family", null, FamilyProposals.OneClick(cand, fams, null, isSt));
            cand.GridSize = "Large";
            Eq("v17 one-click: the large-grid Lancer v4 final joins it", "Lancer line", FamilyProposals.OneClick(cand, fams, null, isSt).Name);
            var fam2 = Bp17("Ships/Lancer_old", 90, "Lancer prototypes", "Large");
            var fams2 = UserFamilies.Build(new List<BpEntry> { fam, fam2, cand });
            Eq("v17 a copy matching two families: no one-click", null, FamilyProposals.OneClick(cand, fams2, null, isSt));
            Eq("v17 a copy matching two families: both listed first in the picker", "Lancer line|Lancer prototypes", string.Join("|", FamilyProposals.PickerOrder(new[] { cand }, fams2).Take(2)));
        }

        /// <summary>v17 B2: rules from the real-library dry run: "#1", Mixed grids, the game's default grid names.</summary>
        static void FamilyNameRuleTestsB2()
        {
            Eq("v17 B2: a trailing #1 is a version mark", "clang missile test", FamilyNames.Stem("Clang missile test #1"));
            Func<BpEntry, bool?> ship = e => false;
            var a = Bp17("Ships/Deus Misit", 300, null, "Large"); var b = Bp17("Ships/Deus Misit 2", 200, null, "Mixed"); var c = Bp17("Ships/Deus Misit 3", 100, null, "Large");
            var p = FamilyProposals.Build(new List<BpEntry> { a, b, c }, null, ship);
            Eq("v17 B2: Mixed joins the one other size (one suggestion, no grid in the name)", "Deus Misit:3", string.Join("|", p.Select(x => x.Name + ":" + x.Members.Count)));
            var d = Bp17("Ships/Deus Misit 4", 50, null, "Small"); var e2 = Bp17("Ships/Deus Misit 5", 40, null, "Small");
            p = FamilyProposals.Build(new List<BpEntry> { a, b, c, d, e2 }, null, ship);
            Eq("v17 B2: with large and small both there, Mixed stays apart", "Deus Misit (large grid):2|Deus Misit (small grid):2", string.Join("|", p.Select(x => x.Name + ":" + x.Members.Count)));
            Eq("v17 B2: a Mixed blueprint can join a large-grid family (one-click)", true, FamilyProposals.SameKind(b, a, ship));
            var g1 = Bp17("Ships/Small Grid 4415", 10, null, "Small"); var g2 = Bp17("Ships/Small Grid 6749", 20, null, "Small"); var g3 = Bp17("Ships/小型网格 2214", 30, null, "Small"); var g4 = Bp17("Ships/小型网格 6830", 40, null, "Small");
            Eq("v17 B2: the game's default grid names (Small Grid 4415, 小型网格 2214) are never suggested together", 0, FamilyProposals.Build(new List<BpEntry> { g1, g2, g3, g4 }, null, ship).Count);
            Eq("v17 B2: Static Grid is a default name", true, FamilyNames.IsGameDefault(FamilyNames.Stem("Static Grid 12")));
        }

/// <summary>v17 commit D: a declined suggestion is remembered in the blueprint's notes file (noFamilySuggestion), so it travels with the blueprint.</summary>
        static void FamilyDeclineNotesTests()
        {
            var sc = Sidecar.New("Carrier", null, null, null);
            Eq("v17 D notes: not declined by default (the field is not written)", false, sc.ToJson().Contains("noFamilySuggestion"));
            sc.NoFamilySuggestion = true;
            Eq("v17 D notes: written and read back", true, Sidecar.Parse(sc.ToJson()).NoFamilySuggestion);
            Eq("v17 D notes: an older notes file reads as not declined", false, Sidecar.Parse("{\"name\":\"x\"}").NoFamilySuggestion);
            var a = Bp17("Ships/Sloop", 300); var b = Bp17("Ships/Sloop 2", 200); var c = Bp17("Ships/Sloop 3", 100);
            var fam = Bp17("Ships/Yawl", 50, "Sloop");
            Eq("v17 D: three free sloops are suggested", 3, FamilyProposals.Build(new[] { a, b, c }, null).Single().Members.Count);
            b.NoFamilySuggestion = true;
            Eq("v17 D: a blueprint declined in its notes file is never suggested", "Sloop|Sloop 3", string.Join("|", FamilyProposals.Build(new[] { a, b, c }, null).Single().Members.Select(m => m.E.Name)));
            var ufs = UserFamilies.Build(new[] { a, b, c, fam });
            Eq("v17 D: and gets no one-click", null, FamilyProposals.OneClick(b, ufs));
            Eq("v17 D: the others still do", "Sloop", FamilyProposals.OneClick(a, ufs).Name);
            Eq("v17 D: a declined key from settings.json (the first v17 builds) still counts until it is moved", 0, FamilyProposals.Build(new[] { a, b, c }, new[] { "ships/sloop 3" }).Count);
            var props = FamilyProposals.Build(new[] { a, b, c }, null);
            props[0].Members[1].Selected = false;
            Eq("v17 D: the members left unselected, to write to their notes files", "Sloop 3", string.Join("|", FamilyProposals.DeclinedEntries(props).Select(e => e.Name)));
            props[0].Selected = false;
            Eq("v17 D: every member of an unselected suggestion", "Sloop|Sloop 3", string.Join("|", FamilyProposals.DeclinedEntries(props).Select(e => e.Name)));
        }

        /// <summary>v17 commit G: only what the user actually deselected is remembered as declined; suggestions that started unselected and were left alone are not.</summary>
        static void FamilyDeclineOnlyChangedTests()
        {
            var all = new List<BpEntry> { Bp17("Ships/Grendel_1", 10), Bp17("Ships/Grendel_2", 20), Bp17("Ships/Grendel_3", 30), Bp17("Ships/Carrier", 40), Bp17("Ships/Carrier 2", 50),
                Bp17("Ships/Tug", 60, "Tugs", "Large", 10), Bp17("Ships/Tug 2", 70, "Tugs", "Large", 10) };
            var props = FamilyProposals.Build(all, null, e => false);
            var series = props.First(p => p.Name == "Grendel"); var carrier = props.First(p => p.Name == "Carrier");
            Eq("v17 G: a numbered series starts unselected", false, series.Selected);
            Eq("v17 G: untouched, nothing is declined (the series started unselected)", 0, FamilyProposals.DeclinedEntries(props).Count);
            Eq("v17 G: untouched, Create selected creates only Carrier", "Carrier", string.Join(",", FamilyProposals.Plan(props).Select(kv => kv.Key)));
            carrier.Members.First(m => m.E.Name == "Carrier 2").Selected = false;
            Eq("v17 G: one member deselected: only that one is declined", "Carrier 2", string.Join("|", FamilyProposals.DeclinedEntries(props).Select(e => e.Name)));
            carrier.Selected = false;
            Eq("v17 G: a suggestion cleared as a whole: all its members", "Carrier|Carrier 2", string.Join("|", FamilyProposals.DeclinedEntries(props).Select(e => e.Name).OrderBy(x => x)));
            carrier.Selected = true; foreach (var m in carrier.Members) m.Selected = true;
            series.Selected = true; foreach (var m in series.Members) m.Selected = true;
            Eq("v17 G: selecting a suggestion that started unselected declines nothing", 0, FamilyProposals.DeclinedEntries(props).Count);
            series.Members[2].Selected = false;
            Eq("v17 G: ...a member back at its starting state (unselected) is still not declined", 0, FamilyProposals.DeclinedEntries(props).Count);
            carrier.Members[0].Selected = false;
            Eq("v17 G: Declines (the keys) agree", "ships/" + carrier.Members[0].E.Name.ToLowerInvariant(), string.Join("|", FamilyProposals.Declines(props)));
            var warn = FamilyProposals.Build(new[] { Bp17("Ships/Gun", 1, null, "Large", 20), Bp17("Ships/Gun 2", 2, null, "Large", 2000) }, null, e => false).Single();
            Eq("v17 G: a 5x size warning left alone is not declined", 0, FamilyProposals.DeclinedEntries(new[] { warn }).Count);
        }

        /// <summary>v17 commit E: a trailing roman numeral (II to X) is a version mark; a numbered series (_1 .. _N) is suggested but starts unselected.</summary>
        static void FamilyRomanSeriesTests()
        {
            Eq("v17 E: Warthog II joins Warthog", "warthog", FamilyNames.Stem("Warthog II"));
            Eq("v17 E: III, IV, IX too", "warthog|warthog|warthog", FamilyNames.Stem("Warthog III") + "|" + FamilyNames.Stem("Warthog_IV") + "|" + FamilyNames.Stem("warthog ix"));
            Eq("v17 H: V and X are not version marks (Interdiffusor Block V, Model X, Rover v stay)", "interdiffusor block v|model x|rover v|warthog x", FamilyNames.Stem("Interdiffusor Block V") + "|" + FamilyNames.Stem("Model X") + "|" + FamilyNames.Stem("Rover v") + "|" + FamilyNames.Stem("Warthog_X"));
            Eq("v17 H: II to IX still are, with a V or X before them (Gen VI, Gen XI)", "gen|gen xi", FamilyNames.Stem("Gen VI") + "|" + FamilyNames.Stem("Gen XI"));
            Eq("v17 E: with a number after it", "warthog", FamilyNames.Stem("Warthog II 2"));
            Eq("v17 E: a roman numeral that is the whole name stays", "ii|x", FamilyNames.Stem("II") + "|" + FamilyNames.Stem("X"));
            Eq("v17 E: a roman numeral inside a word or the name stays", "civic|xi wing", FamilyNames.Stem("Civic") + "|" + FamilyNames.Stem("XI Wing"));
            Eq("v17 E: I alone is not a version mark", "type i", FamilyNames.Stem("Type I"));

            var s = new List<BpEntry> { Bp17("Ships/Grendel_1", 10), Bp17("Ships/Grendel_2", 20), Bp17("Ships/Grendel_3", 30), Bp17("Ships/Grendel", 40) };
            var p = FamilyProposals.Build(s, null, e => false).Single();
            Eq("v17 E: a numbered series is still suggested", 4, p.Members.Count);
            Eq("v17 E: but starts unselected", false, p.Selected || p.Members.Any(m => m.Selected));
            Eq("v17 E: with a short note why", true, p.Warning != null && p.Warning.StartsWith("numbered series (1 to 3): may be copies"));
            var two = FamilyProposals.Build(new[] { Bp17("Ships/Frigate", 1), Bp17("Ships/Frigate 2", 2), Bp17("Ships/Frigate v3", 3) }, null, e => false).Single();
            Eq("v17 E: a pair of numbers (Frigate, Frigate 2, Frigate v3) is not a series", true, two.Selected && two.Warning == null);
            var dated = FamilyProposals.Build(new[] { Bp17("Ships/Base 2024-05-01", 1), Bp17("Ships/Base 2024-06-01", 2), Bp17("Ships/Base 2024-07-02", 3) }, null, e => false).Single();
            Eq("v17 E: dated saves are not a numbered series", true, dated.Selected);
            var bed = new List<BpEntry> { Bp17("Ships/Ship bed base", 1), Bp17("Ships/Ship bed base_3_1", 2) };
            for (int i = 1; i <= 8; i++) bed.Add(Bp17("Ships/Ship bed base_" + i, 10 + i));
            Eq("v17 E2: a series with a few unnumbered members (Ship bed base, _1 .. _8, _3_1) is one", true, FamilyProposals.NumberedSeries(bed) != null);
            Eq("v17 E2: half numbered is not", null, FamilyProposals.NumberedSeries(new[] { Bp17("Ships/Tug", 1), Bp17("Ships/Tug old", 2), Bp17("Ships/Tug fixed", 3), Bp17("Ships/Tug_1", 4), Bp17("Ships/Tug_2", 5), Bp17("Ships/Tug_3", 6) }));
            Eq("v17 E: (1) and #1 count as numbers", "1 to 3", FamilyProposals.NumberedSeries(new[] { Bp17("Ships/Tug (1)", 1), Bp17("Ships/Tug (2)", 2), Bp17("Ships/Tug #3", 3) }).Substring(17, 6));
        }

        /// <summary>v17 commit F: Possible copies follow the Family rules' words that split ("Nighthawk Escort" is not a copy of "Nighthawk").</summary>
        static void PossibleCopiesSplitTests()
        {
            var keep = FamilyRules.Current;
            try
            {
                FamilyRules.Current = FamilyRules.Defaults();
                Eq("v17 F: one name inside the other, but a word that splits: not related", false, FamilySuggest.StemsMatch("nighthawk", "nighthawk escort"));
                Eq("v17 F: Carrier Escort is not Carrier", false, FamilySuggest.StemsMatch(FamilySuggest.Stem("Carrier Escort"), FamilySuggest.Stem("Carrier")));
                Eq("v17 F: the same first word, but one is a Mini: not related", false, FamilySuggest.StemsMatch("nighthawk dmd", "nighthawk mini"));
                Eq("v17 F: both with the same word that splits: related", true, FamilySuggest.StemsMatch("nighthawk escort", "nighthawk escort mk"));
                Eq("v17 F: no word that splits: still related as before (the same first word)", true, FamilySuggest.StemsMatch("nighthawk dmd", "nighthawk moc"));
                Eq("v17 F: one name inside the other, no word that splits: still related", true, FamilySuggest.StemsMatch("nighthawk", "nighthawk dmd"));
                FamilyRules.Current = new FamilyRules(new string[0], new string[0], new string[0]);
                Eq("v17 F: with no words that split, Nighthawk Escort is related again", true, FamilySuggest.StemsMatch("nighthawk", "nighthawk escort"));
            }
            finally { FamilyRules.Current = keep; }
        }

        /// <summary>v17 commit C: the Family rules lists (ignore, split, kept together), parsing, defaults and the preview.</summary>
        static void FamilyRulesTests()
        {
            var keep = FamilyRules.Current;
            try
            {
                var d = FamilyRules.Defaults();
                Eq("v17 C: a creator tag is ignored (SHS Warthog H2 = Warthog H2)", FamilyNames.Stem("Warthog H2", d), FamilyNames.Stem("SHS Warthog H2", d));
                Eq("v17 C: a tag in brackets too", "warthog", FamilyNames.Stem("[SHS] Warthog v2", d));
                Eq("v17 C: a dash left by a dropped tag goes too (ANYX - Antaeus)", "Antaeus", FamilyNames.Clean("ANYX - Antaeus", d));
                Eq("v17 C: an ignored word alone is kept (never down to nothing)", "shs", FamilyNames.Stem("SHS", d));
                var r = new FamilyRules(new[] { "Mini", "Zork" }, new[] { "Mini" }, new string[0]);
                Eq("v17 C: a word that splits is never ignored", "carrier mini", FamilyNames.Stem("Carrier Mini", r));
                Eq("v17 C: an ignored word in the middle", "carrier escort", FamilyNames.Stem("Carrier Zork Escort", r));
                var t = new FamilyRules(new string[0], new[] { "Escort" }, new[] { "Torre São Vicente = Torre São Vincente", "Carrier = Carrier Escort", "nonsense line" });
                Eq("v17 C: kept together: the second name maps to the first", "torre são vicente", FamilyNames.Stem("Torre São Vincente 2", t));
                Eq("v17 C: kept together refused when the names differ in a word that splits", "carrier escort", FamilyNames.Stem("Carrier Escort", t));
                Eq("v17 C: the refused pair is reported", "Carrier = Carrier Escort", string.Join("|", t.Refused));
                Eq("v17 C: a line that is not a pair is dropped", 2, t.KeepTogether.Count);
                List<string> bad;
                Eq("v17 C: parse pairs (spaces tidied)", "A = B|C D = E", string.Join("|", FamilyRules.ParsePairs("A=B\r\n  C D =  E \r\nno pair\r\n", out bad)));
                Eq("v17 C: parse pairs: the bad line", "no pair", string.Join("|", bad));
                Eq("v17 C: parse words: lines, commas, duplicates", "SHS|tog|Mini", string.Join("|", FamilyRules.ParseWords("SHS\r\ntog, TOG ;Mini\r\n\r\nshs")));

                // settings: null = defaults, empty stays empty; saving round-trips; Build uses the rules passed (the preview) without touching Current
                var s = new AppSettings();
                Eq("v17 C: settings without lists -> the defaults", true, FamilyRules.From(s).SameAs(FamilyRules.Defaults()));
                s.FamilySplitWords = new List<string>();
                Eq("v17 C: an emptied list stays empty", 0, FamilyRules.From(s).Split.Count);
                t.SaveTo(s);
                Eq("v17 C: saved and read back", true, FamilyRules.From(s).SameAs(t));
                Func<BpEntry, bool?> ship = e => false;
                var l = new List<BpEntry> { Bp17("Ships/Torre São Vicente", 30), Bp17("Ships/Torre São Vincente", 20), Bp17("Ships/SHS Pike", 10), Bp17("Ships/Pike 2", 5), Bp17("Ships/Pike_x", 4, "Pikes") };
                FamilyRules.Current = new FamilyRules(new string[0], new string[0], new string[0]);
                var before = FamilyProposals.Build(l, null, ship);
                var after = FamilyProposals.Build(l, null, ship, new FamilyRules(new[] { "SHS" }, new string[0], new[] { "Torre São Vicente = Torre São Vincente" }));
                Eq("v17 C preview: without the lists nothing pairs up", 0, before.Count);
                Eq("v17 C preview: with them, two suggestions (Torre São Vicente new; SHS Pike + Pike 2 new)", "Pike:2|Torre São Vicente:2", string.Join("|", after.Select(p => p.Name + ":" + p.Members.Count)));
                Eq("v17 C preview: the lists passed do not change the ones in use", 0, FamilyRules.Current.Ignore.Count);
                Eq("v17 C preview: never a family member", false, after.Any(p => p.Members.Any(m => m.E.Name == "Pike_x")));
                var lines = FamilyRulesPreview.Lines(new Dictionary<string, int> { { "A", 2 }, { "B", 3 } }, new Dictionary<string, int> { { "B", 4 }, { "C", 2 } });
                Eq("v17 C preview lines", "+ new: C (2 blueprints)|- gone: A (2 blueprints)|~ B: 3 -> 4 blueprints", string.Join("|", lines));
            }
            finally { FamilyRules.Current = keep; }
        }

    }
}
