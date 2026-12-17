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
    }
}
