using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer.Core.Tests
{
    static partial class Program
    {
        static BpEntry Bp18(string name, long ticks, int grids = 1, int blocks = 500, string size = "Large")
        {
            return new BpEntry
            {
                Name = name,
                RelPath = "Ships/" + name,
                Path = @"C:\bp\Ships\" + name,
                SbcTicks = ticks,
                Grids = grids,
                Blocks = blocks,
                GridSize = size,
            };
        }

        static RootPlan Plan18(params BpEntry[] entries) { return RootFamilies.Build(entries); }

        static RootRow Row18(RootFamily fam, string name) { return fam == null ? null : fam.Rows.FirstOrDefault(r => r.E.Name == name); }

        static string Show18(RootRow r)
        {
            if (r == null) return "missing";
            return (r.Selected ? "selected" : "unselected") + " | " + r.Status + " | " + r.Reason + " | " + r.Flag;
        }

        /// <summary>v18 A: roots, never-root words, digit and bracket tokens, the ignore list, the lone trailing I, game defaults and the shortest family name.</summary>
        static void RootRuleTests()
        {
            var d = RootRules.Defaults();
            Eq("v18 clean: SHS, TORCH and MOC drop, and the trailing copy number", "Beluga", RootRules.Clean("MOC - Beluga_1", d));
            Eq("v18 clean: TORCH and Mk.III drop", "Warthog", RootRules.Clean("TORCH Warthog MK.III", d));
            Eq("v18 clean: a lone trailing I drops, the copy number already did", "Pike", RootRules.Clean("Pike I_2", d));
            Eq("v18 clean: Pike-I is the same pike", "Pike", RootRules.Clean("Pike-I", d));
            Eq("v18 clean: II is already gone, and I is not stripped out of a word", "Pike", RootRules.Clean("Pike II", d));
            Eq("v18 clean: Model X keeps its X", "Model X", RootRules.Clean("Model X", d));
            Eq("v18 clean: Block V keeps its V", "Block V", RootRules.Clean("Block V", d));
            Eq("v18 clean: a glued number stays", "Missile1", RootRules.Clean("Missile1", d));
            Eq("v18 clean: a spaced number is a version mark", "Missile", RootRules.Clean("Missile 1", d));

            var pike = RootRules.Parse("Pike I", d);
            Eq("v18 Pike I: root pike, no variant", "pike|", pike.Root + "|" + pike.Variant);
            Eq("v18 Model X: the X is the variant, not stripped", "model|x", RootRules.Parse("Model X", d).Root + "|" + RootRules.Parse("Model X", d).Variant);
            Eq("v18 2 seater cargo rover: the digit is never the root", "seater|2 cargo rover", RootRules.Parse("2 seater cargo rover", d).Root + "|" + RootRules.Parse("2 seater cargo rover", d).Variant);
            Eq("v18 3x3 bay: a digit-led token is never the root", "bay|3x3", RootRules.Parse("3x3 bay", d).Root + "|" + RootRules.Parse("3x3 bay", d).Variant);
            Eq("v18 [SIM] Esprit: the bracket tag is never the root", "esprit|sim", RootRules.Parse("[SIM] Esprit", d).Root + "|" + RootRules.Parse("[SIM] Esprit", d).Variant);
            Eq("v18 (Millitary) Pike: the bracket tag is a variant word", "pike|millitary", RootRules.Parse("(Millitary) Pike", d).Root + "|" + RootRules.Parse("(Millitary) Pike", d).Variant);
            Eq("v18 Mini Rover: every never-root word joins", "mini rover|", RootRules.Parse("Mini Rover", d).Root + "|" + RootRules.Parse("Mini Rover", d).Variant);
            Eq("v18 Mini Rover was not expanded into a wide root", false, RootRules.Parse("Mini Rover", d).Expanded);
            Eq("v18 GAU-232: a trailing -number is a version mark, so the name is GAU", "GAU", RootRules.Clean("GAU-232", d));
            Eq("v18 GAU-Hellfire is one token, not the prefix gau", "gau-hellfire|", RootRules.Parse("GAU-Hellfire", d).Root + "|" + RootRules.Parse("GAU-Hellfire", d).Variant);
            Eq("v18 Small Grid 4415 is a game default", true, RootRules.Parse("Small Grid 4415", d).Skip);
            Eq("v18 小型网格 is a game default", true, RootRules.Parse("小型网格", d).Skip);
            Eq("v18 大型网格 is a game default", true, RootRules.Parse("大型网格", d).Skip);
            Eq("v18 静态网格 is a game default", true, RootRules.Parse("静态网格", d).Skip);

            var skipped = Plan18(Bp18("Small Grid 4415", 1), Bp18("Small Grid 999", 2), Bp18("小型网格", 3), Bp18("大型网格", 4), Bp18("静态网格", 5), Bp18("Large Grid", 6));
            Eq("v18 game defaults are never a family", 0, skipped.Families.Count);

            var beluga = Plan18(Bp18("SHS Beluga", 1), Bp18("TORCH Beluga", 2), Bp18("MOC - Beluga_1", 3), Bp18("TOG Beluga", 4));
            var fb = beluga.ByRoot("beluga");
            Eq("v18 Beluga: SHS, TORCH, MOC and TOG are one family", 4, fb == null ? 0 : fb.Count);
            Eq("v18 Beluga: named after the shortest member", "Beluga", fb == null ? null : fb.Name);

            var rover = Plan18(Bp18("Mini Rover", 2), Bp18("Mini Rover 2", 1));
            var fr = rover.ByRoot("mini rover");
            Eq("v18 Mini Rover: one joined root, not a wide family", true, fr != null && fr.Count == 2 && !fr.Wide && fr.Round == 1 && fr.Name == "Mini Rover");

            var carrier = Plan18(Bp18("Heavy Carrier", 1, blocks: 800), Bp18("Carrier", 2));
            var fc = carrier.ByRoot("carrier");
            Eq("v18 Heavy is never the root, and the family takes the shortest name", true, fc != null && fc.Name == "Carrier" && fc.Count == 2);
            Eq("v18 Heavy Carrier keeps the extra word as its variant", "heavy", Row18(fc, "Heavy Carrier") == null ? null : Row18(fc, "Heavy Carrier").Variant);

            var pikeFam = Plan18(Bp18("Pike", 1), Bp18("Pike I", 2), Bp18("Pike I_2", 3), Bp18("Model X", 4), Bp18("Model", 5));
            Eq("v18 Pike I joins Pike as the same variant", 3, pikeFam.ByRoot("pike").Rows.Count(r => r.Variant == ""));
            Eq("v18 Model X stays a different variant from Model", "x", Row18(pikeFam.ByRoot("model"), "Model X").Variant);
            Eq("v18 Model itself has an empty variant", "", Row18(pikeFam.ByRoot("model"), "Model").Variant);

            var missile = Plan18(Bp18("Missile 1", 1), Bp18("Missile 2", 2), Bp18("Missile 3", 3), Bp18("Missile1", 4));
            var fm = missile.ByRoot("missile");
            Eq("v18 Missile 1/2/3 are one family", 3, fm.Count);
            Eq("v18 Missile1 is its own root", true, missile.ByRoot("missile1") != null && missile.ByRoot("missile1").Count == 1);
            Eq("v18 a numbered series starts unselected", true, fm.Rows.All(r => !r.Selected));
            Eq("v18 the numbered-series note names 1 to 3 and says select", true, fm.Note != null && fm.Note.Contains("numbered series (1 to 3)") && fm.Note.Contains("select"));
            Eq("v18 the series note is on the row reason", true, Row18(fm, "Missile 3").Reason.Contains("numbered series (1 to 3)") && Row18(fm, "Missile 3").Reason.StartsWith("newest"));

            var settings = new AppSettings();
            var fromNull = RootRules.From(settings);
            Eq("v18 missing lists use the defaults", true, fromNull.IsNever("Mini") && fromNull.IsNever("Heavy") && fromNull.IsPrefix("GAU") && fromNull.IsPrefix("UEA") && fromNull.Ignores("SHS"));
            settings.RootNeverWords = new List<string>();
            var emptied = RootRules.From(settings);
            Eq("v18 an emptied never-root list stays empty", "mini", RootRules.Parse("Mini Rover", emptied).Root);
            settings.RootNeverWords = null;
            settings.FamilyIgnoreWords = new List<string>();
            Eq("v18 an emptied ignore list leaves SHS as a root", "shs", RootRules.Parse("SHS Warthog", RootRules.From(settings)).Root);
            var saved = new AppSettings();
            d.SaveTo(saved);
            Eq("v18 saving the default lists writes null, and leaves ignore words alone", true, saved.RootNeverWords == null && saved.RootPrefixTags == null && saved.FamilyIgnoreWords == null);
        }

        /// <summary>v18 G: default lists save as null. An edit is kept. An emptied list stays empty, so it does not come back as the defaults.</summary>
        static void RootSaveTests()
        {
            var d = RootRules.Defaults();
            var saved = new AppSettings();
            d.SaveTo(saved);
            Eq("v18 a default save writes null never-root and prefix lists", true, saved.RootNeverWords == null && saved.RootPrefixTags == null);
            var back = RootRules.From(saved);
            Eq("v18 a null list loads as the defaults", true, back.IsNever("Vanilla") && back.IsNever("Heavy") && back.IsPrefix("GAU") && back.IsPrefix("UEA"));

            var shuffled = new RootRules(RootRules.DefaultIgnore, RootRules.DefaultNever.Reverse().Select(w => w.ToUpperInvariant()), new[] { "uea", "GAU" });
            var shuffledSaved = new AppSettings();
            shuffled.SaveTo(shuffledSaved);
            Eq("v18 the same words in another order and case still save as null", true, shuffledSaved.RootNeverWords == null && shuffledSaved.RootPrefixTags == null);

            var editedNever = RootRules.DefaultNever.Where(w => w != "Heavy").Concat(new[] { "Widget" });
            var edited = new RootRules(RootRules.DefaultIgnore, editedNever, RootRules.DefaultPrefix);
            var editedSaved = new AppSettings();
            edited.SaveTo(editedSaved);
            Eq("v18 an edited never-root list is kept", true, editedSaved.RootNeverWords != null && editedSaved.RootNeverWords.Any(w => w == "Widget") && !editedSaved.RootNeverWords.Any(w => string.Equals(w, "Heavy", System.StringComparison.OrdinalIgnoreCase)) && editedSaved.RootPrefixTags == null);
            var editedBack = RootRules.From(editedSaved);
            Eq("v18 the edit round-trips", true, editedBack.IsNever("Widget") && !editedBack.IsNever("Heavy") && editedBack.IsNever("Vanilla") && editedBack.IsPrefix("GAU"));

            var emptied = new RootRules(RootRules.DefaultIgnore, new string[0], new string[0]);
            var emptiedSaved = new AppSettings();
            emptied.SaveTo(emptiedSaved);
            Eq("v18 an emptied list stays empty, not null", true, emptiedSaved.RootNeverWords != null && emptiedSaved.RootNeverWords.Count == 0 && emptiedSaved.RootPrefixTags != null && emptiedSaved.RootPrefixTags.Count == 0);
            var emptiedBack = RootRules.From(emptiedSaved);
            Eq("v18 an emptied never-root list lets Mini be the root", "mini", RootRules.Parse("Mini Rover", emptiedBack).Root);
            var gau = RootFamilies.Build(new[] { Bp18("GAU Turret", 1), Bp18("GAU Turret 2", 2) }, emptiedBack);
            Eq("v18 an emptied prefix list does not expand GAU", true, gau.ByRoot("gau") != null && gau.ByRoot("gau").Count == 2 && gau.ByRoot("gau turret") == null);
        }

        /// <summary>v18 E: Vanilla is a default never-root word, so it stays a variant. It is not ignored.</summary>
        static void RootVanillaTests()
        {
            var d = RootRules.Defaults();
            Eq("v18 Vanilla is never a root, and it is not ignored", true, d.IsNever("Vanilla") && d.IsNever("VANILLA") && !d.Ignores("Vanilla"));

            var warthog = Plan18(Bp18("Warthog", 1), Bp18("VANILLA Warthog H2 MkIII script GAU", 2));
            var fw = warthog.ByRoot("warthog");
            var row = Row18(fw, "VANILLA Warthog H2 MkIII script GAU");
            Eq("v18 VANILLA Warthog is in the warthog family", true, fw != null && fw.Name == "Warthog" && fw.Count == 2);
            Eq("v18 VANILLA Warthog variant starts with vanilla", true, row != null && row.Variant.StartsWith("vanilla"));

            Eq("v18 VANILLA nuke: root nuke", "nuke", RootRules.Parse("VANILLA nuke", d).Root);
            var drill = RootRules.Parse("Vanilla auto drill miner", d);
            Eq("v18 Vanilla auto drill miner is no longer root vanilla", true, drill.Root != "vanilla" && drill.Root == "auto");
        }

        /// <summary>v18 A: newest and most complete are both selected, with no 80% guard. Date ties use completeness. The rest are possible duplicates.</summary>
        static void RootKeeperTests()
        {
            var beluga = Plan18(
                Bp18("TORCH Beluga", 100, 10, 2825),
                Bp18("SHS - Beluga", 150, 2, 2000),
                Bp18("MOC - Beluga_1", 200, 2, 2414));
            var fb = beluga.ByRoot("beluga");
            Eq("v18 Beluga family name", "Beluga", fb.Name);
            Eq("v18 Beluga is a round-1 family", true, fb.Suggested && fb.Round == 1 && !fb.Wide);
            Eq("v18 Beluga newest is selected", "selected | " + RootFamilies.KeeperNewest + " | newest | newest is missing subgrids (1 vs 9)", Show18(Row18(fb, "MOC - Beluga_1")));
            Eq("v18 Beluga most complete is selected, no 80% guard", "selected | " + RootFamilies.KeeperComplete + " | kept: most complete, 9 subgrids vs 1 in newest | ", Show18(Row18(fb, "TORCH Beluga")));
            Eq("v18 Beluga the other copy is a possible duplicate, not for deletion", "unselected | " + RootFamilies.PossibleDuplicate + " | possible duplicate of TORCH Beluga / MOC - Beluga_1 | ", Show18(Row18(fb, "SHS - Beluga")));

            var guard = Plan18(Bp18("Beluga", 200, 1, 100), Bp18("Beluga_2", 100, 5, 80));
            Eq("v18 more subgrids still selected when the block counts are close", true, Row18(guard.ByRoot("beluga"), "Beluga_2").Selected && Row18(guard.ByRoot("beluga"), "Beluga_2").Status == RootFamilies.KeeperComplete);
            Eq("v18 the newer thinner copy stays selected too", true, Row18(guard.ByRoot("beluga"), "Beluga").Selected && Row18(guard.ByRoot("beluga"), "Beluga").Status == RootFamilies.KeeperNewest);

            var tied = Plan18(Bp18("Beluga", 100, 1, 100), Bp18("Beluga_2", 100, 4, 100));
            Eq("v18 a date tie falls back to completeness: one keeper", "selected | " + RootFamilies.KeeperNewest + " | newest | ", Show18(Row18(tied.ByRoot("beluga"), "Beluga_2")));
            Eq("v18 the thinner copy on the same date is a possible duplicate", "unselected | " + RootFamilies.PossibleDuplicate + " | possible duplicate of Beluga_2 | ", Show18(Row18(tied.ByRoot("beluga"), "Beluga")));

            var blocks = Plan18(Bp18("Beluga", 200, 2, 400), Bp18("Beluga_2", 100, 2, 900));
            Eq("v18 more blocks at the same grid count is not selected", "unselected | " + RootFamilies.PossibleDuplicate + " | possible duplicate of Beluga | older copy has more blocks (900 vs 400), not selected", Show18(Row18(blocks.ByRoot("beluga"), "Beluga_2")));
            Eq("v18 the newest stays the only keeper when the grids match", true, Row18(blocks.ByRoot("beluga"), "Beluga").Selected && !Row18(blocks.ByRoot("beluga"), "Beluga_2").Selected);

            var calypso = Bp18("Calypso", 200, 3, 1200);
            calypso.CoreIdsV = CoreGrids.Version; calypso.CoreGridIds = "10"; calypso.CoreBlocks = 800;
            var calypso1 = Bp18("Calypso_1", 100, 12, 5000);
            calypso1.CoreIdsV = CoreGrids.Version; calypso1.CoreGridIds = "10"; calypso1.CoreBlocks = 700;
            var dockedBlocks = Plan18(calypso, calypso1);
            Eq("v18 docked ships on Calypso_1 do not count as more blocks", "unselected | " + RootFamilies.PossibleDuplicate + " | possible duplicate of Calypso | ", Show18(Row18(dockedBlocks.ByRoot("calypso"), "Calypso_1")));
            Eq("v18 Calypso stays the only keeper when the core has no more blocks", true, Row18(dockedBlocks.ByRoot("calypso"), "Calypso").Status == RootFamilies.KeeperNewest && !dockedBlocks.ByRoot("calypso").Rows.Any(r => r.Status == RootFamilies.KeeperComplete));

            calypso1.CoreBlocks = 1500;
            var coreHeavier = Plan18(calypso, calypso1);
            Eq("v18 more core blocks still raises the flag, and the numbers are the core counts", "unselected | " + RootFamilies.PossibleDuplicate + " | possible duplicate of Calypso | older copy has more blocks (1500 vs 800), not selected", Show18(Row18(coreHeavier.ByRoot("calypso"), "Calypso_1")));

            var oneNew = Bp18("Calypso", 200, 1, 3185); oneNew.CoreIdsV = CoreGrids.Version; oneNew.CoreGridIds = "10"; oneNew.CoreBlocks = 3185;
            var oneOld = Bp18("Calypso_1", 100, 1, 3186); oneOld.CoreIdsV = CoreGrids.Version; oneOld.CoreGridIds = "10"; oneOld.CoreBlocks = 3186;
            Eq("v18 one more core block does not raise the flag", null, Row18(Plan18(oneNew, oneOld).ByRoot("calypso"), "Calypso_1").Flag);
            Eq("v18 one more core block is still a possible duplicate", RootFamilies.PossibleDuplicate, Row18(Plan18(oneNew, oneOld).ByRoot("calypso"), "Calypso_1").Status);

            var pctNew = Bp18("Beluga", 200, 1, 10000); pctNew.CoreIdsV = CoreGrids.Version; pctNew.CoreGridIds = "10"; pctNew.CoreBlocks = 10000;
            var pctOld = Bp18("Beluga_2", 100, 1, 10010); pctOld.CoreIdsV = CoreGrids.Version; pctOld.CoreGridIds = "10"; pctOld.CoreBlocks = 10010;
            Eq("v18 ten more core blocks under 2% does not raise the flag", null, Row18(Plan18(pctNew, pctOld).ByRoot("beluga"), "Beluga_2").Flag);

            var fewNew = Bp18("Pike", 200, 1, 100); fewNew.CoreIdsV = CoreGrids.Version; fewNew.CoreGridIds = "10"; fewNew.CoreBlocks = 100;
            var fewOld = Bp18("Pike_2", 100, 1, 102); fewOld.CoreIdsV = CoreGrids.Version; fewOld.CoreGridIds = "10"; fewOld.CoreBlocks = 102;
            Eq("v18 two percent with fewer than 10 blocks does not raise the flag", null, Row18(Plan18(fewNew, fewOld).ByRoot("pike"), "Pike_2").Flag);

            var edgeNew = Bp18("Bentus", 200, 1, 500); edgeNew.CoreIdsV = CoreGrids.Version; edgeNew.CoreGridIds = "10"; edgeNew.CoreBlocks = 500;
            var edgeOld = Bp18("Bentus_2", 100, 1, 510); edgeOld.CoreIdsV = CoreGrids.Version; edgeOld.CoreGridIds = "10"; edgeOld.CoreBlocks = 510;
            Eq("v18 ten core blocks and two percent raises the flag", "older copy has more blocks (510 vs 500), not selected", Row18(Plan18(edgeNew, edgeOld).ByRoot("bentus"), "Bentus_2").Flag);

            var staleNew = Bp18("Beluga", 200, 2, 400); staleNew.CoreIdsV = CoreGrids.Version - 1; staleNew.CoreBlocks = 9000;
            var staleOld = Bp18("Beluga_2", 100, 2, 900); staleOld.CoreIdsV = CoreGrids.Version - 1; staleOld.CoreBlocks = 1;
            Eq("v18 an older cache falls back to the entry block count", "older copy has more blocks (900 vs 400), not selected", Row18(Plan18(staleNew, staleOld).ByRoot("beluga"), "Beluga_2").Flag);

            var bentus = Plan18(Bp18("Bentus even", 100, 19, 5000), Bp18("Bentus even_1", 200, 1, 2000));
            var fe = bentus.ByRoot("bentus");
            Eq("v18 Bentus even: one family, newest and most complete", true, fe.Count == 2 && fe.Name == "Bentus even" && Row18(fe, "Bentus even").Selected && Row18(fe, "Bentus even").Status == RootFamilies.KeeperComplete && Row18(fe, "Bentus even_1").Status == RootFamilies.KeeperNewest);
            Eq("v18 Bentus even reason", "kept: most complete, 18 subgrids vs 0 in newest", Row18(fe, "Bentus even").Reason);

            var ship = Bp18("Beluga", 200, 1, 400);
            ship.CoreIdsV = CoreGrids.Version;
            ship.CoreGridIds = "10";
            var docked = Bp18("Beluga_2", 100, 6, 400);
            docked.CoreIdsV = CoreGrids.Version;
            docked.CoreGridIds = "10";
            var dockPlan = Plan18(ship, docked);
            Eq("v18 a copy that only carries more docked ships is not the most complete", RootFamilies.PossibleDuplicate, Row18(dockPlan.ByRoot("beluga"), "Beluga_2").Status);
            Eq("v18 the same core count keeps the newer copy as the only keeper", true, Row18(dockPlan.ByRoot("beluga"), "Beluga").Status == RootFamilies.KeeperNewest && !dockPlan.ByRoot("beluga").Rows.Any(r => r.Status == RootFamilies.KeeperComplete));

            var thin = Bp18("Pike", 200, 2, 100);
            thin.CoreIdsV = CoreGrids.Version;
            thin.CoreGridIds = "1,2";
            var full = Bp18("Pike_2", 100, 4, 100);
            full.CoreIdsV = CoreGrids.Version;
            full.CoreGridIds = "1,2,3,4,5,6,7,8,9,10";
            Eq("v18 the most-complete reason counts subgrids, the core count minus 1", "kept: most complete, 9 subgrids vs 1 in newest", Row18(Plan18(thin, full).ByRoot("pike"), "Pike_2").Reason);

            var warthog = Plan18(Bp18("TORCH Warthog MK.III", 100, 23, 4000), Bp18("Warthog_2", 200, 18, 3793));
            var fw = warthog.ByRoot("warthog");
            Eq("v18 Warthog: one family named Warthog", true, fw.Count == 2 && fw.Name == "Warthog");
            Eq("v18 Warthog most complete", RootFamilies.KeeperComplete, Row18(fw, "TORCH Warthog MK.III").Status);
            Eq("v18 Warthog newest", RootFamilies.KeeperNewest, Row18(fw, "Warthog_2").Status);

            var grids = Plan18(Bp18("Warthog", 300, 2, 500, "Large"), Bp18("Warthog_2", 200, 2, 500, "Large"), Bp18("Warthog_3", 250, 2, 500, "Small"), Bp18("Warthog_4", 100, 2, 500, "Small"));
            var fg = grids.ByRoot("warthog");
            Eq("v18 a different grid is unselected", "unselected | " + RootFamilies.Different + " | different grid (Small vs large), shares the name | ", Show18(Row18(fg, "Warthog_3")));
            Eq("v18 an older different grid is a possible duplicate of that one", "unselected | " + RootFamilies.PossibleDuplicate + " | possible duplicate of Warthog_3 (different grid (Small vs large), shares the name) | ", Show18(Row18(fg, "Warthog_4")));
            Eq("v18 the large copies stay a normal pair", true, Row18(fg, "Warthog").Selected && Row18(fg, "Warthog").Status == RootFamilies.KeeperNewest);

            var sized = Plan18(Bp18("Bentus", 300, 1, 500), Bp18("Bentus_2", 200, 1, 480), Bp18("Bentus_3", 100, 1, 40));
            Eq("v18 a 5x block count joins unselected", "unselected | " + RootFamilies.Different + " | different size (40 blocks vs about 480), shares the name | ", Show18(Row18(sized.ByRoot("bentus"), "Bentus_3")));
            Eq("v18 the close copies are not marked different", true, Row18(sized.ByRoot("bentus"), "Bentus").Flag == null && Row18(sized.ByRoot("bentus"), "Bentus_2").Reason.StartsWith("possible duplicate"));

            var mixed = Plan18(Bp18("Pike", 300, 1, 500, "Large"), Bp18("Pike_2", 200, 1, 500, "Mixed"));
            Eq("v18 Mixed is not a different grid", true, Row18(mixed.ByRoot("pike"), "Pike").Selected && Row18(mixed.ByRoot("pike"), "Pike_2").Status == RootFamilies.PossibleDuplicate && Row18(mixed.ByRoot("pike"), "Pike_2").Reason == "possible duplicate of Pike");

            var already = Bp18("Beluga", 2, 2, 100);
            already.UserFamily = "Beluga";
            var with = Plan18(already, Bp18("Beluga_2", 1, 2, 100));
            Eq("v18 a blueprint already in a family is still grouped", 2, with.ByRoot("beluga").Count);

            var lone = Plan18(Bp18("Oddball", 1));
            Eq("v18 a single blueprint is not a new family", true, !lone.ByRoot("oddball").Suggested && lone.ByRoot("oddball").Round == 0);

            var member = Bp18("Wing ship", 5);
            member.UserFamily = "SHS Oddball";
            var offered = Plan18(Bp18("Oddball", 1), member);
            var fo = offered.ByRoot("oddball");
            Eq("v18 a single blueprint is offered to the family with the same root", true, fo.Suggested && fo.Round == 2 && fo.Existing == "SHS Oddball");
            Eq("v18 the offer is selected and says offered to join", "selected | " + RootFamilies.Offered + " | offered to join \"SHS Oddball\" | ", Show18(fo.Rows[0]));

            var inside = Bp18("Oddball", 1);
            inside.UserFamily = "SHS Oddball";
            var other = Bp18("Wing ship", 5);
            other.UserFamily = "SHS Oddball";
            var notOffered = Plan18(inside, other);
            Eq("v18 a blueprint already in that family is not offered again", true, !notOffered.ByRoot("oddball").Suggested && notOffered.ByRoot("oddball").Existing == null);
        }

        /// <summary>v18 A/D: wide roots and prefix tags become two-word families. A second root is flagged for the blueprint's own first word, or for a family of 3 or more that is a root at least twice as often as a modifier. A prefix tag is never that second root.</summary>
        static void RootWideTests()
        {
            var wide = Plan18(
                Bp18("Acme Alpha", 6), Bp18("Acme Alpha_2", 5), Bp18("Acme Beta", 4),
                Bp18("Acme Gamma", 3), Bp18("Acme Delta", 2), Bp18("Acme Epsilon", 1));
            Eq("v18 a wide root does not stay one family", null, wide.ByRoot("acme"));
            var alpha = wide.ByRoot("acme alpha");
            Eq("v18 the repeated two-word root is a round-2 family", true, alpha != null && alpha.Suggested && alpha.Wide && alpha.Round == 2 && alpha.Count == 2 && alpha.Name == "Acme Alpha");
            Eq("v18 a two-word root seen once is not a new family", true, !wide.ByRoot("acme beta").Suggested && wide.ByRoot("acme beta").Round == 0);

            var gau = Plan18(Bp18("GAU", 4), Bp18("GAU_2", 3), Bp18("GAU Turret", 2), Bp18("GAU Turret_2", 1));
            var plain = gau.ByRoot("gau");
            var turret = gau.ByRoot("gau turret");
            Eq("v18 a prefix expands below the wide threshold", true, turret != null && turret.Wide && turret.Suggested && turret.Round == 2 && turret.Count == 2);
            Eq("v18 GAU and GAU_2 stay on the one-word root", true, plain != null && plain.Count == 2 && !plain.Wide && plain.Round == 1 && plain.Name == "GAU");
            var hyphen = Plan18(Bp18("GAU-Hellfire", 1), Bp18("GAU Turret", 2));
            Eq("v18 GAU-Hellfire does not join the GAU prefix family", 1, hyphen.ByRoot("gau-hellfire").Count);
            Eq("v18 GAU-Hellfire is not expanded as the prefix", null, hyphen.ByRoot("gau"));

            var rules = RootRules.Defaults();
            rules.Prefix.Add("Acme");
            var rows = new List<BpEntry>
            {
                Bp18("Acme", 10), Bp18("Acme_2", 9), Bp18("Acme Beluga", 8),
                Bp18("Beluga", 7), Bp18("Beluga_2", 6), Bp18("Beluga_3", 5),
                Bp18("Beluga Acme wing", 4), Bp18("Beluga cargo bay", 3),
                Bp18("Cargo one", 3), Bp18("Cargo two", 2), Bp18("Cargo three", 1),
            };
            var plan = RootFamilies.Build(rows, rules);
            var both = Row18(plan.ByRoot("acme beluga"), "Acme Beluga");
            Eq("v18 Acme Beluga flags beluga, and not the prefix acme", "also contains root: beluga", both == null ? null : both.Also);
            Eq("v18 the main family still wins", "acme beluga", plan.ByRoot("acme beluga").Root);
            Eq("v18 Beluga Acme wing does not flag a two-member root that is not its first word", null, Row18(plan.ByRoot("beluga"), "Beluga Acme wing").Also);
            Eq("v18 Beluga cargo bay flags cargo, which is a root twice as often as a modifier", "also contains root: cargo", Row18(plan.ByRoot("beluga"), "Beluga cargo bay").Also);
            Eq("v18 a prefix tag is not listed under its one-word family", null, plan.ByRoot("acme").AlsoRows.FirstOrDefault(r => r.E.Name == "Acme Beluga"));
            var alsoBeluga = plan.ByRoot("beluga").AlsoRows.FirstOrDefault(r => r.E.Name == "Acme Beluga");
            Eq("v18 the other family gets an unselected multi-family row", true, alsoBeluga != null && !alsoBeluga.Selected && alsoBeluga.Secondary && alsoBeluga.Status == RootFamilies.AlsoIn && alsoBeluga.Flag == "multi-family");
            Eq("v18 the multi-family reason names the main family", "multi-family: it also contains the root \"beluga\"; its main family is \"Acme Beluga\"", alsoBeluga == null ? null : alsoBeluga.Reason);
            Eq("v18 a multi-family row does not change the other family's members", 2, plan.ByRoot("acme").Count);
            Eq("v18 beluga also lists the shared blueprint", true, plan.ByRoot("beluga").AlsoRows.Any(r => r.E.Name == "Acme Beluga" && r.Reason.Contains("\"beluga\"") && r.Reason.Contains("\"Acme Beluga\"")));
        }

        /// <summary>v18 D: names are flagged, modifier words are not. The Also note and the AlsoRows use the same test.</summary>
        static void RootFlagTests()
        {
            var rows = new List<BpEntry>();
            foreach (var n in new[] { "Beluga", "Beluga_2", "Beluga_3", "Beluga_4", "Beluga_5", "SHS Beluga" }) rows.Add(Bp18(n, rows.Count + 1));
            foreach (var n in new[] { "Warthog", "Warthog_2", "Warthog_3" }) rows.Add(Bp18(n, rows.Count + 1));
            foreach (var n in new[] { "Missile", "Missile_2", "Missile_3" }) rows.Add(Bp18(n, rows.Count + 1));
            foreach (var n in new[] { "Grav", "Grav_2", "Grav_3", "Ion", "Ion_2", "Ion_3", "Rail", "Rail_2", "Rail_3" }) rows.Add(Bp18(n, rows.Count + 1));
            foreach (var n in new[] { "GAU", "GAU_2", "GAU_3", "GAU_4" }) rows.Add(Bp18(n, rows.Count + 1));
            rows.Add(Bp18("Carminho Beluga", 100));
            rows.Add(Bp18("Beluga missile 2", 101));
            rows.Add(Bp18("Pike missile", 102));
            rows.Add(Bp18("Calypso, Warthog, Builder and Pathfinder", 103));
            rows.Add(Bp18("Warthog grav ion 5x5 rail GAU", 104));
            rows.Add(Bp18("Warthog grav ion 5x5 rail GAU_2", 105));
            rows.Add(Bp18("Sim", 106));
            rows.Add(Bp18("Sim_2", 107));
            rows.Add(Bp18("[SIM] Beluga", 108));
            rows.Add(Bp18("Heavy", 109));
            rows.Add(Bp18("Heavy_2", 110));
            rows.Add(Bp18("Heavy Carrier", 111));
            rows.Add(Bp18("Carrier", 112));
            var plan = RootFamilies.Build(rows);

            var carminho = Row18(plan.ByRoot("carminho"), "Carminho Beluga");
            Eq("v18 Carminho Beluga is flagged under Beluga", "also contains root: beluga", carminho == null ? null : carminho.Also);
            var alsoCarminho = plan.ByRoot("beluga").AlsoRows.FirstOrDefault(r => r.E.Name == "Carminho Beluga");
            Eq("v18 Beluga lists Carminho Beluga as also in this family", true, alsoCarminho != null && alsoCarminho.Status == RootFamilies.AlsoIn && alsoCarminho.Reason.Contains("\"beluga\"") && alsoCarminho.Reason.Contains("\"Carminho Beluga\""));

            var calypso = Row18(plan.ByRoot("calypso"), "Calypso, Warthog, Builder and Pathfinder");
            Eq("v18 Calypso, Warthog, Builder and Pathfinder is flagged under Warthog", "also contains root: warthog", calypso == null ? null : calypso.Also);
            Eq("v18 Warthog lists that blueprint", true, plan.ByRoot("warthog").AlsoRows.Any(r => r.E.Name == "Calypso, Warthog, Builder and Pathfinder" && r.Status == RootFamilies.AlsoIn));

            var mods = Row18(plan.ByRoot("warthog"), "Warthog grav ion 5x5 rail GAU");
            Eq("v18 Warthog grav ion 5x5 rail GAU is not flagged for grav, ion, rail or gau", true, mods != null && mods.Also == null);
            Eq("v18 those modifier words do not list it", true, !plan.Families.SelectMany(f => f.AlsoRows).Any(r => r.E.Name == "Warthog grav ion 5x5 rail GAU"));

            var missile = Row18(plan.ByRoot("beluga"), "Beluga missile 2");
            Eq("v18 Beluga missile 2 is not flagged for missile", true, missile != null && missile.Also == null);
            var missileFam = plan.ByRoot("missile");
            Eq("v18 the missile family does not list Beluga missile 2", true, missileFam != null && !missileFam.AlsoRows.Any(r => r.E.Name == "Beluga missile 2"));

            var sim = Row18(plan.ByRoot("beluga"), "[SIM] Beluga");
            Eq("v18 the blueprint's own first word is still flagged when that family has only two members", "also contains root: sim", sim == null ? null : sim.Also);
            Eq("v18 a never-root word is not a second root", null, Row18(plan.ByRoot("carrier"), "Heavy Carrier").Also);
        }

        /// <summary>v18 A: id notes from ids already on the entry. A shared core id is the same build. A loose id only notes a docked grid.</summary>
        static void RootIdNoteTests()
        {
            var alpha = Bp18("Alpha ship", 2);
            var beta = Bp18("Beta ship", 1);
            alpha.CoreGridIds = "10,11";
            beta.CoreGridIds = "11,12";
            var shared = Plan18(alpha, beta);
            Eq("v18 a shared core id is the same build", true, shared.IdGroups.Count == 1 && shared.IdGroups[0].SameBuild);
            Eq("v18 the core note names the other blueprint", "shares a grid ID with Beta ship", shared.Primary.First(r => r.E == alpha).IdNote);
            Eq("v18 the other side names this one", "shares a grid ID with Alpha ship", shared.Primary.First(r => r.E == beta).IdNote);
            Eq("v18 a shared id does not merge the two names into one family", true, shared.ByRoot("alpha") != null && shared.ByRoot("beta") != null);
            Eq("v18 two lone blueprints keep the grid-id note and are not a join", 0, shared.Merges.Count);

            var one = Bp18("Beluga", 2);
            var two = Bp18("Beluga", 1);
            one.Path = @"C:\bp\a";
            two.Path = @"C:\bp\b";
            one.CoreGridIds = "1";
            two.CoreGridIds = "1";
            var sameName = Plan18(one, two);
            Eq("v18 two copies with the same name still note each other", true, sameName.Primary.All(r => r.IdNote == "shares a grid ID with Beluga"));

            var gamma = Bp18("Gamma", 2);
            var delta = Bp18("Delta", 1);
            gamma.LooseGridIds = "50";
            delta.LooseGridIds = "50";
            var docked = Plan18(gamma, delta);
            Eq("v18 a shared loose id is only a docked grid", true, docked.Primary.All(r => r.IdNote == "carries the same docked grid") && docked.IdGroups.Count == 1 && !docked.IdGroups[0].SameBuild);

            var host = Bp18("Host", 2);
            var dock = Bp18("Dock", 1);
            host.CoreGridIds = "77";
            dock.LooseGridIds = "77";
            var cross = Plan18(host, dock);
            Eq("v18 a loose id that is someone else's core is a docked note on the holder only", "carries the same docked grid", cross.Primary.First(r => r.E == dock).IdNote);
            Eq("v18 the core owner is not a same-build match from that id", null, cross.Primary.First(r => r.E == host).IdNote);
            Eq("v18 that pair is not a same-build group", true, cross.IdGroups.Count == 1 && !cross.IdGroups[0].SameBuild && cross.IdGroups[0].Members.Count == 2);

            var quiet = Plan18(Bp18("Quiet", 1), Bp18("Quiet_2", 2));
            Eq("v18 no shared id adds nothing", true, quiet.IdGroups.Count == 0 && quiet.Primary.All(r => r.IdNote == null));
        }

        /// <summary>v18 H: two real families that share a hull stay separate. A lone blueprint is a round-2 join, not a merge.</summary>
        static void RootHullTests()
        {
            var beluga = Bp18("Beluga", 2); beluga.CoreGridIds = "10";
            var beluga2 = Bp18("Beluga_2", 1); beluga2.CoreGridIds = "11";
            var warthog = Bp18("Warthog", 2); warthog.CoreGridIds = "10";
            var warthog2 = Bp18("Warthog_2", 1); warthog2.CoreGridIds = "12";
            var separate = Plan18(beluga, beluga2, warthog, warthog2);
            var belugaFam = separate.ByRoot("beluga");
            var warthogFam = separate.ByRoot("warthog");
            Eq("v18 two families that share a hull stay separate", true, belugaFam != null && belugaFam.Count == 2 && warthogFam != null && warthogFam.Count == 2 && separate.Merges.Count == 0);
            Eq("v18 the shared hull is a note, not a grid-id share, when the other side is its own family", "built from the same hull as Warthog", separate.Primary.First(r => r.E == beluga).IdNote);
            Eq("v18 the other family names this hull", "built from the same hull as Beluga", separate.Primary.First(r => r.E == warthog).IdNote);
            Eq("v18 a copy that does not share the grid has no hull note", null, separate.Primary.First(r => r.E == beluga2).IdNote);

            var both = Bp18("Beluga", 4); both.CoreGridIds = "10";
            var both2 = Bp18("Beluga_2", 3); both2.CoreGridIds = "10";
            var hog = Bp18("Warthog", 2); hog.CoreGridIds = "10";
            var hog2 = Bp18("Warthog_2", 1); hog2.CoreGridIds = "10";
            var mixed = Plan18(both, both2, hog, hog2);
            Eq("v18 a same-root copy stays a grid-id note beside the hull note", "shares a grid ID with Beluga_2; built from the same hull as Warthog, Warthog_2", mixed.Primary.First(r => r.E == both).IdNote);
            Eq("v18 that pair is still not a join", 0, mixed.Merges.Count);

            var g1 = Bp18("GAU Turret", 1); g1.CoreGridIds = "5";
            var g2 = Bp18("GAU Turret 2", 2); g2.CoreGridIds = "5";
            var u1 = Bp18("UEA Hellas", 1); u1.CoreGridIds = "5";
            var u2 = Bp18("UEA Hellas 2", 2); u2.CoreGridIds = "5";
            var wide = Plan18(g1, g2, u1, u2);
            Eq("v18 two multi-word families that share a hull stay separate", true, wide.ByRoot("gau turret") != null && wide.ByRoot("gau turret").Count == 2 && wide.ByRoot("uea hellas") != null && wide.ByRoot("uea hellas").Count == 2 && wide.Merges.Count == 0);
            Eq("v18 the multi-word hull note names the other family", "shares a grid ID with GAU Turret 2; built from the same hull as UEA Hellas, UEA Hellas 2", wide.Primary.First(r => r.E == g1).IdNote);

            var pike = Bp18("Pike", 2); pike.CoreGridIds = "77";
            var pike2 = Bp18("Pike_2", 1); pike2.CoreGridIds = "77";
            var skiff = Bp18("Exploration Skiff", 3); skiff.CoreGridIds = "77";
            var join = Plan18(pike, pike2, skiff);
            var merge = join.Merges.Count == 1 ? join.Merges[0] : null;
            Eq("v18 a lone blueprint sharing a core grid is a round-2 join", true, merge != null && merge.Round == 2 && merge.Lone == skiff && merge.Family == "Pike" && merge.Root == "pike" && merge.Note == "built from the same hull as Pike, Pike_2");
            Eq("v18 the lone blueprint's note names the hull", "built from the same hull as Pike, Pike_2", join.Primary.First(r => r.E == skiff).IdNote);
            Eq("v18 the family keeps its own copy note and adds the hull", "shares a grid ID with Pike_2; built from the same hull as Exploration Skiff", join.Primary.First(r => r.E == pike).IdNote);
            Eq("v18 the join does not move the lone blueprint into the family", true, join.ByRoot("pike").Count == 2 && join.ByRoot("exploration").Count == 1 && !join.ByRoot("pike").Rows.Any(r => r.E == skiff));
        }

        static string Armor18(int x, long entity, string extra = "")
        {
            return Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", x, 0, 0, null, null, entity, "0,0,0", extra);
        }

        /// <summary>v18 B: core grids are the main grid plus rotor/piston/hinge/wheel subgrids. A connector stays loose. The SHS base is skipped when the name points at the ship.</summary>
        static void CoreGridTests()
        {
            var plain = Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0, null, "111", 5);
            var linked = Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0, null, "111", 5, "0,0,0", "<TopBlockId>9</TopBlockId><ConnectedEntityId>8</ConnectedEntityId>");
            var ha = BlueprintIndex.Parse(WriteBp(Path.Combine(Tmp, "v18-hash-a"), Grid("Ship", "0", plain)));
            var hb = BlueprintIndex.Parse(WriteBp(Path.Combine(Tmp, "v18-hash-b"), Grid("Ship", "0", linked)));
            Eq("v18 a TopBlockId does not change the grid hash", ha.GridHash, hb.GridHash);
            Eq("v18 a TopBlockId does not change the block count", ha.Blocks, hb.Blocks);
            Eq("v18 core ids are stamped with the version", CoreGrids.Version, hb.CoreIdsV);

            var mech = BlueprintIndex.Parse(WriteBp(Path.Combine(Tmp, "v18-mech", "Warthog"),
                GridWithId(1000, "Warthog", "0", Armor18(0, 2001), Armor18(1, 2002)),
                GridWithId(3000, "Turret", "5", Armor18(0, 4001, "<TopBlockId>2001</TopBlockId>"))));
            Eq("v18 a rotor subgrid is part of the core", "1000,3000", mech.CoreGridIds);
            Eq("v18 core blocks include the rotor subgrid", 3, mech.CoreBlocks);
            Eq("v18 a rotor subgrid is not loose", null, mech.LooseGridIds);
            Eq("v18 the main grid is the largest core grid", "1000", mech.MainGridId);
            Eq("v18 both real grids are still counted", 2, mech.Grids);

            var dock = BlueprintIndex.Parse(WriteBp(Path.Combine(Tmp, "v18-dock", "Warthog"),
                GridWithId(1000, "Warthog", "0", Armor18(0, 2001), Armor18(1, 2002)),
                GridWithId(3000, "Pod", "5", Armor18(0, 4001, "<ConnectedEntityId>2001</ConnectedEntityId>"))));
            Eq("v18 a connector does not join the core", "1000", dock.CoreGridIds);
            Eq("v18 a connector-held grid is loose", "3000", dock.LooseGridIds);
            Eq("v18 core blocks leave out the docked grid", true, dock.CoreBlocks == 2 && dock.Blocks == 3);
            Check("v18 the loose grid stays in the old grid-id list", (dock.GridIds ?? "").Contains("3000"));

            var projected = BlueprintIndex.Parse(WriteBp(Path.Combine(Tmp, "v18-proj", "Warthog"),
                GridWithId(1000, "Warthog", "0", Armor18(0, 2001), Projector("Bay", 3, GridWithId(9999, "Ghost", "0", Armor18(0, 8888))))));
            Eq("v18 a projected grid is not a core id", "1000", projected.CoreGridIds);
            Eq("v18 a projected grid is not loose", null, projected.LooseGridIds);
            Eq("v18 a projected grid is not a grid id", "1000", projected.GridIds);
            Eq("v18 a projector counts as a block of its grid, the projection does not", 2, projected.Blocks);

            var hostBlocks = new[] { Armor18(0, 7000), Armor18(1, 7001), Armor18(2, 7002), Armor18(3, 7003), Armor18(4, 7004), Armor18(5, 7005) };
            var warthog = BlueprintIndex.Parse(WriteBp(Path.Combine(Tmp, "v18-shs", "SHS Warthog"),
                GridWithId(42, "SHS Base", "0", hostBlocks),
                GridWithId(99, "Warthog", "30", Armor18(0, 8001), Armor18(1, 8002))));
            Eq("v18 the SHS base is not a core id when the name points at the ship", "99", warthog.CoreGridIds);
            Eq("v18 the SHS base is not loose either", null, warthog.LooseGridIds);
            Eq("v18 core blocks leave out the skipped base", 2, warthog.CoreBlocks);
            Eq("v18 the ship grid is the main grid", "99", warthog.MainGridId);
            Check("v18 the base id is still a grid id", (warthog.GridIds ?? "").Contains("42") && (warthog.GridIds ?? "").Contains("99"));

            var attached = BlueprintIndex.Parse(WriteBp(Path.Combine(Tmp, "v18-shs-rotor", "SHS Warthog"),
                GridWithId(42, "Base", "0", hostBlocks),
                GridWithId(99, "Warthog", "30", Armor18(0, 8001, "<TopBlockId>7000</TopBlockId>"), Armor18(1, 8002))));
            Eq("v18 a rotor-attached base drops only the largest grid's id", "99", attached.CoreGridIds);
            Eq("v18 a rotor-attached base is not loose", null, attached.LooseGridIds);

            var yard = BlueprintIndex.Parse(WriteBp(Path.Combine(Tmp, "v18-yard", "SHS - Shipyard"),
                GridWithId(42, "Shipyard", "0", hostBlocks),
                GridWithId(99, "Crane", "30", Armor18(0, 8001), Armor18(1, 8002))));
            Eq("v18 a name that matches the largest grid does not skip it", "42", yard.CoreGridIds);
            Eq("v18 the smaller grid stays loose", "99", yard.LooseGridIds);

            var mantis = BlueprintIndex.Parse(WriteBp(Path.Combine(Tmp, "v18-shs", "SHS Mantis"),
                GridWithId(42, "SHS Base", "0", hostBlocks),
                GridWithId(77, "Mantis", "30", Armor18(0, 8101), Armor18(1, 8102))));
            var sharedBase = RootFamilies.Build(new[] { warthog, mantis });
            Eq("v18 two ships on the same SHS base are not the same build", true, sharedBase.IdGroups.Count == 0 && sharedBase.Primary.All(r => r.IdNote == null));

            var copy = BlueprintIndex.Parse(WriteBp(Path.Combine(Tmp, "v18-shs", "SHS Warthog 2"),
                GridWithId(42, "SHS Base", "0", hostBlocks),
                GridWithId(99, "Warthog", "30", Armor18(0, 8201), Armor18(1, 8202))));
            var sameShip = RootFamilies.Build(new[] { warthog, copy });
            Eq("v18 the same ship grid is a same-build match", true, sameShip.IdGroups.Count == 1 && sameShip.IdGroups[0].SameBuild && sameShip.Primary.All(r => r.IdNote != null && r.IdNote.StartsWith("shares a grid ID with ")));

            var alpha = BlueprintIndex.Parse(WriteBp(Path.Combine(Tmp, "v18-carry", "Alpha"),
                GridWithId(1, "Alpha", "0", Armor18(0, 101), Armor18(1, 102)),
                GridWithId(5, "Pod", "10", Armor18(0, 201, "<ConnectedEntityId>101</ConnectedEntityId>"))));
            var beta = BlueprintIndex.Parse(WriteBp(Path.Combine(Tmp, "v18-carry", "Beta"),
                GridWithId(2, "Beta", "0", Armor18(0, 301), Armor18(1, 302)),
                GridWithId(5, "Pod", "10", Armor18(0, 401, "<ConnectedEntityId>301</ConnectedEntityId>"))));
            var carried = RootFamilies.Build(new[] { alpha, beta });
            Eq("v18 a shared docked grid is only a note", true, carried.Primary.All(r => r.IdNote == "carries the same docked grid") && carried.IdGroups.Count == 1 && !carried.IdGroups[0].SameBuild);

            var shipA = BlueprintIndex.Parse(WriteBp(Path.Combine(Tmp, "v18-mantis", "Mantis III"),
                GridWithId(100, "Mantis III", "0", Armor18(0, 10001), Armor18(1, 10002))));
            var shipB = BlueprintIndex.Parse(WriteBp(Path.Combine(Tmp, "v18-mantis", "Mantis III_2"),
                GridWithId(100, "Mantis III", "0", Armor18(0, 10011), Armor18(1, 10012))));
            var shipC = BlueprintIndex.Parse(WriteBp(Path.Combine(Tmp, "v18-mantis", "Mantis III 3"),
                GridWithId(100, "Mantis III", "0", Armor18(0, 10021), Armor18(1, 10022))));
            var nestBlocks = new[] { Armor18(0, 9001), Armor18(1, 9002), Armor18(2, 9003), Armor18(3, 9004), Armor18(4, 9005), Armor18(5, 9006) };
            var nest = BlueprintIndex.Parse(WriteBp(Path.Combine(Tmp, "v18-nest", "Dragon's Nest"),
                GridWithId(900, "Dragon's Nest", "0", nestBlocks),
                GridWithId(100, "Mantis III", "30", Armor18(0, 11001, "<ConnectedEntityId>9001</ConnectedEntityId>"), Armor18(1, 11002))));
            Eq("v18 the ship's own named grid is its core", "100", shipA.CoreGridIds);
            Eq("v18 Dragon's Nest keeps the station as the core and the docked ship as loose", true, nest.CoreGridIds == "900" && nest.LooseGridIds == "100" && nest.MainGridId == "900");
            var held = RootFamilies.Build(new[] { shipA, shipB, shipC, nest });
            Eq("v18 several saves of one ship, main grid under the ship's own name, are the same build", true, held.IdGroups.Any(g => g.SameBuild && g.Members.Count == 3 && g.Members.Contains(shipA) && g.Members.Contains(shipB) && g.Members.Contains(shipC)));
            Eq("v18 those saves note each other", true, held.Primary.Where(r => r.E != nest).All(r => r.IdNote != null && r.IdNote.StartsWith("shares a grid ID with ")));
            Eq("v18 Dragon's Nest only carries the same docked grid", "carries the same docked grid", held.Primary.First(r => r.E == nest).IdNote);
            Eq("v18 Dragon's Nest is not in the same-build group", true, held.IdGroups.Where(g => g.SameBuild).All(g => !g.Members.Contains(nest)));

            var local = Path.Combine(Tmp, "v18-reuse", "local");
            WriteBp(Path.Combine(local, "Ships", "One"), Grid("One", "0", Armor18(0, 1)));
            var cache = Path.Combine(Tmp, "v18-reuse", "bpindex.json");
            var idx = new BlueprintIndex(cache, local);
            var first = idx.Refresh();
            Eq("v18 the first scan reads the core ids", true, first.Reparsed == 1 && idx.Entries[0].CoreIdsV == CoreGrids.Version && idx.Entries[0].CoreGridIds != null && idx.Entries[0].CoreBlocks == 1);
            idx.Entries[0].CoreIdsV = 0;
            idx.Save();
            var again = BlueprintIndex.LoadCache(cache, local).Refresh();
            Eq("v18 a cached entry without core ids is read again", 1, again.Reparsed);
            var third = BlueprintIndex.LoadCache(cache, local).Refresh();
            Eq("v18 a current cache is reused", true, third.Reused == 1 && third.Reparsed == 0);
        }

        /// <summary>v18 J: a family whose members share leading words longer than the root is named from those words. Otherwise the shortest member name.</summary>
        static void RootSharedNameTests()
        {
            var pad = Plan18(Bp18("Landing pad bed Beluga", 1), Bp18("Landing pad bed Beluga 2", 2), Bp18("Landing pad bed Exploration Skiff", 3));
            var fam = pad.ByRoot("landing");
            Eq("v18 Landing pad bed is named from the shared leading words", true, fam != null && fam.Count == 3 && fam.Name == "Landing pad bed");

            var cased = Plan18(Bp18("Landing pad bed X", 1), Bp18("LANDING PAD BED Beluga", 2), Bp18("LANDING PAD BED Exploration Skiff", 3));
            Eq("v18 the shared name uses the shortest member's casing", "Landing pad bed", cased.ByRoot("landing").Name);

            var beluga = Plan18(Bp18("SHS Beluga", 1), Bp18("TORCH Beluga", 2), Bp18("MOC - Beluga_1", 3));
            Eq("v18 Beluga still uses the shortest member name", "Beluga", beluga.ByRoot("beluga").Name);

            var bentus = Plan18(Bp18("Bentus", 1), Bp18("SHS Bentus", 2), Bp18("Bentus even", 3));
            Eq("v18 Bentus still uses the shortest member name", "Bentus", bentus.ByRoot("bentus").Name);
        }

        static string Groups18(List<RootDupGroup> groups)
        {
            if (groups == null) return "null";
            return string.Join(" || ", groups.Select(g => g.Name + ": " + string.Join(", ", g.Older.Select(r => r.E.Name).ToArray())).ToArray());
        }

        /// <summary>v18 L: possible duplicates group by family. The row's own user family wins, else the one keeper family of that variant, else the root family name. The picker lists matching roots first.</summary>
        static void RootDupGroupTests()
        {
            var ownKeeper = Bp18("Calypso", 200);
            ownKeeper.UserFamily = "Calypso fleet";
            var ownOlder = Bp18("Calypso_1", 100);
            ownOlder.UserFamily = "Old line";
            var own = RootDupGroups.Build(new[] { ownKeeper, ownOlder });
            Eq("v18 a possible duplicate with its own user family is listed there", "Old line: Calypso_1", Groups18(own));
            Eq("v18 the keeper is not in the kill list", true, own.All(g => g.Older.All(r => r.Status == RootFamilies.PossibleDuplicate)));

            var followKeeper = Bp18("Calypso", 200);
            followKeeper.UserFamily = "Calypso fleet";
            var followOlder = Bp18("Calypso_1", 100);
            Eq("v18 older copies follow the keeper's user family when that is the only one", "Calypso fleet: Calypso_1", Groups18(RootDupGroups.Build(new[] { followKeeper, followOlder })));

            var newest = Bp18("Beluga", 300, 1, 100); newest.UserFamily = "Line A";
            var complete = Bp18("Beluga_2", 100, 8, 100); complete.UserFamily = "Line B";
            var mid = Bp18("Beluga_3", 200, 1, 100);
            var split = RootDupGroups.Build(new[] { newest, complete, mid });
            Eq("v18 two keeper families leave the older copy under the root family name", "Beluga: Beluga_3", Groups18(split));
            Eq("v18 that older copy is still a possible duplicate", RootFamilies.PossibleDuplicate, split[0].Older[0].Status);

            var unnamedNewest = Bp18("Beluga", 300, 1, 100);
            var namedComplete = Bp18("Beluga_2", 100, 8, 100); namedComplete.UserFamily = "  Keepers  ";
            var unnamedMid = Bp18("Beluga_3", 200, 1, 100);
            Eq("v18 one named keeper family is enough, and the name is trimmed", "Keepers: Beluga_3", Groups18(RootDupGroups.Build(new[] { unnamedNewest, namedComplete, unnamedMid })));

            var plain = Bp18("Carrier", 400); plain.UserFamily = "Carriers";
            var plainOld = Bp18("Carrier_2", 100);
            var heavy = Bp18("Heavy Carrier", 300, 4); heavy.UserFamily = "Heavies";
            var heavyOld = Bp18("Heavy Carrier_2", 50, 4);
            Eq("v18 each variant follows its own keeper family", "Carriers: Carrier_2 || Heavies: Heavy Carrier_2", Groups18(RootDupGroups.Build(new[] { plain, plainOld, heavy, heavyOld })));

            var onlyKeepers = RootDupGroups.Build(new[] { Bp18("Pike", 200, 1), Bp18("Pike_2", 100, 5) });
            Eq("v18 a family with only keepers has no kill group", 0, onlyKeepers.Count);

            var calypso = Bp18("Calypso", 200, 3, 1200);
            calypso.CoreIdsV = CoreGrids.Version; calypso.CoreGridIds = "10"; calypso.CoreBlocks = 800;
            var calypso1 = Bp18("Calypso_1", 100, 12, 5000);
            calypso1.CoreIdsV = CoreGrids.Version; calypso1.CoreGridIds = "10"; calypso1.CoreBlocks = 700;
            var docked = RootDupGroups.Build(new[] { calypso, calypso1 });
            Eq("v18 docked ships still leave one older copy under the family", "Calypso: Calypso_1", Groups18(docked));
            Eq("v18 that header key is stable", "rootdup:Calypso", docked[0].CollapseKey);
            Eq("v18 the docked copy is not flagged for blocks", null, docked[0].Older[0].Flag);

            var a = Bp18("Calypso", 300);
            var b = Bp18("Calypso_2", 200);
            var c = Bp18("Calypso_1", 200);
            Eq("v18 older copies sort newest first, then by name", "Calypso: Calypso_1, Calypso_2", Groups18(RootDupGroups.Build(new[] { a, b, c })));

            var belugaOld = Bp18("Beluga_2", 50); belugaOld.UserFamily = "Archive";
            var pikeOld = Bp18("Pike_2", 80); pikeOld.UserFamily = "archive";
            Eq("v18 the same user family from two roots is one group, newest first", "Archive: Pike_2, Beluga_2", Groups18(RootDupGroups.Build(new[] { Bp18("Beluga", 100), belugaOld, Bp18("Pike", 90), pikeOld })));

            var series = RootDupGroups.Build(new[] { Bp18("Missile 1", 1), Bp18("Missile 2", 2), Bp18("Missile 3", 3) });
            Eq("v18 a numbered series keeps the newest out of the kill list", "Missile: Missile 2, Missile 1", Groups18(series));
            Eq("v18 those older numbers are possible duplicates", true, series[0].Older.All(r => r.Status == RootFamilies.PossibleDuplicate));

            var grids = RootDupGroups.Build(new[] { Bp18("Warthog", 300, 2, 500, "Large"), Bp18("Warthog_2", 200, 2, 500, "Large"), Bp18("Warthog_3", 250, 2, 500, "Small"), Bp18("Warthog_4", 100, 2, 500, "Small") });
            Eq("v18 a different grid stays out, and both older copies stay in", "Warthog: Warthog_2, Warthog_4", Groups18(grids));
            Eq("v18 the different-grid row stays out", true, grids[0].Older.All(r => r.E.Name != "Warthog_3"));

            var sized = RootDupGroups.Build(new[] { Bp18("Bentus", 300, 1, 500), Bp18("Bentus_2", 200, 1, 480), Bp18("Bentus_3", 100, 1, 40) });
            Eq("v18 a 5x different size is not an older copy", "Bentus: Bentus_2", Groups18(sized));

            var manual = new RootPlan();
            var fam = new RootFamily { Name = "Beluga", Root = "beluga" };
            var secondary = new RootRow { E = Bp18("Beluga_2", 1), Status = RootFamilies.PossibleDuplicate, Secondary = true };
            fam.Rows.Add(secondary);
            fam.Rows.Add(new RootRow { E = Bp18("Beluga_3", 2), Status = RootFamilies.PossibleDuplicate });
            fam.AlsoRows.Add(secondary);
            manual.Families.Add(fam);
            Eq("v18 a secondary row is not an older copy", "Beluga: Beluga_3", Groups18(RootDupGroups.Build(manual)));
            Eq("v18 a null plan has no groups", 0, RootDupGroups.Build((RootPlan)null).Count);

            var selected = new[] { Bp18("Warthog", 1), Bp18("TORCH Warthog MK.III", 2) };
            var names = new[] { "zebra", "Warthog line", "Alpha", "SHS Warthog", "warthog spare", "", "  ", "Warthog line", "Pike", null };
            Eq("v18 Warthog families sort before unrelated names", "SHS Warthog|Warthog line|warthog spare|Alpha|Pike|zebra", string.Join("|", RootFamilies.PickerOrder(selected, names).ToArray()));

            var both = RootFamilies.PickerOrder(new[] { Bp18("Pike", 1), Bp18("Warthog", 2) }, new[] { "Alpha", "Pike line", "Warthog", "Beta" });
            Eq("v18 every selected root is listed first", "Pike line|Warthog|Alpha|Beta", string.Join("|", both.ToArray()));
            Eq("v18 no matching root leaves the names A-Z", "alpha|Mid|Zebra", string.Join("|", RootFamilies.PickerOrder(new[] { Bp18("Oddball", 1) }, new[] { "Zebra", "alpha", "Mid" }).ToArray()));
            Eq("v18 a blank picker is empty", 0, RootFamilies.PickerOrder(null, null).Count);

            var trimmed = RootFamilies.PickerOrder(new[] { Bp18("Warthog", 1) }, new[] { "  warthog line  ", "Warthog Line" });
            Eq("v18 the first casing is kept and a repeat is dropped", "warthog line", string.Join("|", trimmed.ToArray()));
            var skipped = RootFamilies.PickerOrder(new[] { Bp18("Small Grid 4415", 1), Bp18("Warthog", 2) }, new[] { "Small Grid 4415", "Zebra" });
            Eq("v18 a game-default name is not a matching root", "Small Grid 4415|Zebra", string.Join("|", skipped.ToArray()));
        }

        static string Names18(IEnumerable<RootRow> rows)
        {
            if (rows == null) return "";
            return string.Join(", ", rows.Where(r => r != null && r.E != null).Select(r => r.E.Name).ToArray());
        }

        /// <summary>v18 O: Kill all leaves a numbered series and a more-blocks row, and skips rows the search, folder or Selected only filter hid.</summary>
        static void RootDupKillTests()
        {
            var series = RootDupGroups.Build(new[] { Bp18("Missile 1", 1), Bp18("Missile 2", 2), Bp18("Missile 3", 3), Bp18("Missile 4", 4) });
            List<RootRow> kill, skip;
            RootDupGroups.Partition(RootDupGroups.Visible(series[0], "", null, false, null), out kill, out skip);
            Eq("v18 a numbered series is left out of Kill all", 0, kill.Count);
            Eq("v18 the numbered series is skipped for a check", "Missile 3, Missile 2, Missile 1", Names18(skip));
            Eq("v18 the skip note names the numbered series", "3 copies skipped and left for you to check (numbered series).", RootDupGroups.SkipNote(skip));

            var heavier = Bp18("Calypso_2", 50, 1, 900);
            var plain = Bp18("Calypso_1", 100, 1, 400);
            var blocks = RootDupGroups.Build(new[] { Bp18("Calypso", 200, 1, 400), plain, heavier });
            RootDupGroups.Partition(RootDupGroups.Visible(blocks[0], "", null, false, null), out kill, out skip);
            Eq("v18 an older copy with more blocks is left out of Kill all", "Calypso_1", Names18(kill));
            Eq("v18 the more-blocks copy is skipped", "Calypso_2", Names18(skip));
            Eq("v18 the skip note names more blocks", "1 copy skipped and left for you to check (older copy has more blocks).", RootDupGroups.SkipNote(skip));

            var hidden = Bp18("Calypso_3", 40, 1, 400);
            hidden.RelPath = "Workshop/Calypso_3";
            var mixed = RootDupGroups.Build(new[] { Bp18("Calypso", 200, 1, 400), plain, hidden });
            var folder = new FilterChoice("folder", "Folder", DupFilters.Local, DupFilters.Workshop);
            folder.Selected.Add(DupFilters.Local);
            var shown = RootDupGroups.Visible(mixed[0], "", folder, false, null);
            Eq("v18 the family header count is the visible copies", 1, shown.Count);
            RootDupGroups.Partition(shown, out kill, out skip);
            Eq("v18 a folder filter hides the other copies from Kill all", "Calypso_1", Names18(kill));
            Eq("v18 the filtered-out copy is not skipped as a check", 0, skip.Count);

            var searched = RootDupGroups.Visible(mixed[0], "Calypso_1", null, false, null);
            Eq("v18 a search hides the copies that do not match", "Calypso_1", Names18(searched));
            Eq("v18 a search that matches the family shows every older copy", 2, RootDupGroups.Visible(mixed[0], "Calypso", null, false, null).Count);

            var picked = mixed[0].Older.First(r => r.E.Name == "Calypso_1").E.Path;
            var only = RootDupGroups.Visible(mixed[0], "", null, true, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { picked });
            Eq("v18 Selected only leaves the unselected copies out of Kill all", "Calypso_1", Names18(only));
        }

        /// <summary>v18 Q: case-only renames, a merge warning, a copy suffix left off Make separate family, and a split keeper's older copies stay out of the original family.</summary>
        static void SuggestedEditTests()
        {
            Eq("v18 a case-only rename is a change", true, FamilyProposals.RenameChanges("beluga", "Beluga"));
            Eq("v18 the same spelling is not a rename", false, FamilyProposals.RenameChanges("Beluga", "Beluga"));
            Eq("v18 a blank name is not a rename", false, FamilyProposals.RenameChanges("Beluga", "  "));
            Eq("v18 a case-only rename does not warn about a merge", null, FamilyProposals.MergeWarningName("beluga", "Beluga", new[] { "beluga", "Pike" }));
            Eq("v18 renaming onto another family names that family", "Beluga", FamilyProposals.MergeWarningName("Pike", "beluga", new[] { "Beluga", "Pike" }));
            Eq("v18 a new name does not warn", null, FamilyProposals.MergeWarningName("Pike", "Fleet", new[] { "Beluga", "Pike" }));

            Eq("v18 Make separate family drops a trailing _1", "Calypso", FamilyProposals.SeparateName("Calypso_1"));
            Eq("v18 Make separate family drops _2 and a second copy mark", "Calypso", FamilyProposals.SeparateName("Calypso_2_1"));
            Eq("v18 a name without a copy suffix stays", "Calypso", FamilyProposals.SeparateName("Calypso"));
            Eq("v18 a spaced number is not a copy suffix", "Missile 1", FamilyProposals.SeparateName("Missile 1"));

            var keeper = Bp18("Calypso", 200); keeper.UserFamily = "Calypso ship";
            var older = Bp18("Calypso_1", 100);
            var older2 = Bp18("Calypso_2", 50);
            var lib = new List<BpEntry> { keeper, older, older2 };
            var released = FamilyProposals.OlderCopiesOfSplitKeepers(lib, new[] { keeper });
            Eq("v18 splitting the keeper releases its older copies", "Calypso_1|Calypso_2", string.Join("|", released.Select(p => lib.First(e => string.Equals(e.Path, p, StringComparison.OrdinalIgnoreCase)).Name).ToArray()));
            Eq("v18 those copies show under the new family", "Calypso ship: Calypso_1, Calypso_2", Groups18(RootDupGroups.Build(lib)));

            var props = new List<ProposedFamily>
            {
                new ProposedFamily
                {
                    Name = "Calypso", Selected = true,
                    Members = new List<ProposedMember>
                    {
                        new ProposedMember { E = older, Selected = true, StartSelected = true },
                        new ProposedMember { E = older2, Selected = true, StartSelected = true },
                    }
                }
            };
            var plan = FamilyProposals.WithoutKeeperFollowers(FamilyProposals.Plan(props), lib);
            Eq("v18 Create selected does not file the split keeper's older copies into the original family", 0, plan.Sum(kv => kv.Value.Count));
            Eq("v18 splitting an older copy does not release the others", 0, FamilyProposals.OlderCopiesOfSplitKeepers(lib, new[] { older }).Count);

            var plainKeeper = Bp18("Pike", 200);
            var plainOld = Bp18("Pike_2", 100);
            var plainLib = new List<BpEntry> { plainKeeper, plainOld };
            var plainProps = new List<ProposedFamily>
            {
                new ProposedFamily
                {
                    Name = "Pike", Selected = true,
                    Members = new List<ProposedMember>
                    {
                        new ProposedMember { E = plainKeeper, Selected = true },
                        new ProposedMember { E = plainOld, Selected = true },
                    }
                }
            };
            Eq("v18 Create selected still files a keeper and its copies when the keeper was not split", 2, FamilyProposals.WithoutKeeperFollowers(FamilyProposals.Plan(plainProps), plainLib).Sum(kv => kv.Value.Count));
        }
    }
}
