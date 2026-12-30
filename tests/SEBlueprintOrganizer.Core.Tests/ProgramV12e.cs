using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer.Core.Tests
{
    /// <summary>v12e: manual families (merge / unmerge), "Possible family" suggestions, dismissals.</summary>
    static partial class Program
    {
        static string Comp(string subtype, int n, int x0)
        {
            var l = new List<string>();
            for (int i = 0; i < n; i++) l.Add(Block("MyObjectBuilder_CubeBlock", subtype, x0 + i, 0, 0));
            return string.Concat(l);
        }

        static void ManualFamilyTests()
        {
            var root = Path.Combine(Tmp, "manual-fam");
            var h = Store(root);
            var local = h.LocalRoot;
            WriteBp(Path.Combine(local, "Nighthawk"), Grid("Nighthawk", "0", Comp("Armor", 12, 0) + Comp("IonThruster", 4, 20)));
            WriteBp(Path.Combine(local, "Nighthawk DMD"), Grid("Nighthawk DMD", "0", Comp("Armor", 12, 0) + Comp("IonThruster", 4, 20) + Comp("Gyro", 1, 40)));
            WriteBp(Path.Combine(local, "Other ship"), Grid("Other", "0", Comp("Cargo", 9, 0)));
            var p = new Pusher(new AppSettings { BlueprintsDir = local }) { History = h };
            var idx = new BlueprintIndex(Path.Combine(root, "bpindex.json"), local);
            idx.Refresh(); BlueprintIndex.ReadSidecars(idx.Entries);
            Func<string, BpEntry> E = n => idx.Entries.First(x => x.Name == n);
            Check("before: two families by name", E("Nighthawk").Family == "Nighthawk" && E("Nighthawk DMD").Family == "Nighthawk DMD");

            var dmd = E("Nighthawk DMD").Path;
            var ch = p.MergeIntoFamily(idx, new[] { dmd }, "Nighthawk");
            Eq("merge: one blueprint changed", 1, ch.Count);
            Check("merge: a snapshot was taken first", h.List().Any(s => (s.Trigger ?? "").StartsWith("Before merging into family")));
            idx.UpdateSidecars();
            Check("merge: the notes file holds familyOverride", File.ReadAllText(Sidecar.PathIn(dmd)).Contains("\"familyOverride\": \"Nighthawk\""));
            Eq("merge: now in family Nighthawk", "Nighthawk", E("Nighthawk DMD").Family);
            Eq("merge: the automatic family is remembered", "Nighthawk DMD", E("Nighthawk DMD").AutoFamily);
            Eq("merge: override on the entry", "Nighthawk", E("Nighthawk DMD").FamilyOverride);
            var ctx = KeptContext.For(idx.Entries);
            Eq("merge: resolved family follows", "Nighthawk", ctx.FamilyOf(E("Nighthawk DMD")));
            Eq("merge: Families group them", 2, Families.Find(idx.Entries, "Nighthawk").Members.Count);
            Eq("merge again: nothing to change", 0, p.MergeIntoFamily(idx, new[] { dmd }, "Nighthawk").Count);

            // retention follows the manual family: both snapshots land in .history\Nighthawk and the cap is kept
            h.FamilyOf = d => { var e = idx.Find(d); return e == null ? null : ctx.FamilyOf(e); };
            h.KeptLookup = n => ctx.Family(n);
            File.SetLastWriteTimeUtc(Path.Combine(E("Nighthawk").Path, "bp.sbc"), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));   // Nighthawk is the older one
            File.SetLastWriteTimeUtc(Path.Combine(dmd, "bp.sbc"), new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc));          // DMD the newest
            idx.Refresh(); BlueprintIndex.ReadSidecars(idx.Entries);
            ctx = KeptContext.For(idx.Entries);
            h.Snapshot(dmd, "s-b", null); System.Threading.Thread.Sleep(25);   // the newest one first, then the edited older one: both stay
            h.Snapshot(E("Nighthawk").Path, "s-a", null);
            Check("retention: snapshots of both go to the merged family's folder", h.List("Nighthawk").Any(s => s.Trigger == "s-a") && h.List("Nighthawk").Any(s => s.Trigger == "s-b"), string.Join(",", h.List().Select(s => s.Family + ":" + s.Trigger)));

            // keep-newest / older-than see one family of two and keep the newest
            File.SetLastWriteTimeUtc(Path.Combine(E("Nighthawk").Path, "bp.sbc"), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(Path.Combine(dmd, "bp.sbc"), new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc));
            idx.Refresh(); BlueprintIndex.ReadSidecars(idx.Entries);
            var plan = Families.KeepNewest(Families.Find(idx.Entries, "Nighthawk"), idx.Entries, KeptContext.For(idx.Entries));
            Eq("keep-newest: the merged family deletes the older one, keeps the newer", "Nighthawk", string.Join(",", plan.Delete.Select(x => x.Name)));
            Check("keep-newest: the merged blueprint is kept", plan.Keep.Any(x => x.Name == "Nighthawk DMD"));

            // unmerge: back to the automatic family
            var un = p.UnmergeFamily(idx, new[] { dmd });
            Eq("unmerge: one blueprint changed", 1, un.Count);
            idx.UpdateSidecars();
            Eq("unmerge: automatic family again", "Nighthawk DMD", E("Nighthawk DMD").Family);
            Check("unmerge: override gone from the file", !File.ReadAllText(Sidecar.PathIn(dmd)).Contains("familyOverride"));
            Eq("unmerge again: nothing to change", 0, p.UnmergeFamily(idx, new[] { dmd }).Count);
            Eq("merging into the automatic family itself stores nothing", 0, p.MergeIntoFamily(idx, new[] { dmd }, "Nighthawk DMD").Count);

            // a notes file family (the old field) is kept and used again after unmerge
            var sc = Sidecar.New("Nighthawk DMD", "Hawks", null, null); sc.Save(dmd);
            idx.UpdateSidecars();
            p.MergeIntoFamily(idx, new[] { dmd }, "Nighthawk"); idx.UpdateSidecars();
            Eq("notes family + override: the override wins", "Nighthawk", E("Nighthawk DMD").Family);
            Eq("notes family + override: the notes family is the automatic one", "Hawks", E("Nighthawk DMD").AutoFamily);
            p.UnmergeFamily(idx, new[] { dmd }); idx.UpdateSidecars();
            Eq("notes family back after unmerge", "Hawks", E("Nighthawk DMD").Family);

            // an old notes file (no new fields) still reads; unknown future fields are not required
            var old = Sidecar.Parse("{\"family\":\"Old\",\"version\":\"1\",\"canonical\":false,\"scripts\":[],\"tags\":[],\"notes\":\"\",\"created\":\"2026-01-01T00:00:00Z\",\"source\":null,\"lastPushed\":{}}");
            Check("old notes file: no override, no dismissals", old.FamilyOverride == null && old.DismissedWith == null && old.Family == "Old");

            // grid identity never moves a manual blueprint: an exact copy by name elsewhere follows the baseline, the manual one stays
            var a = PartE("Alpha", "Alpha", Range(1, 6), new[] { "ga" }, "hx", Days(5), 6);
            var b = PartE("Alpha copy x", "Alpha copy x", Range(1, 6), new[] { "ga" }, "hx", Days(6), 6);
            var all = new List<BpEntry> { a, b };
            Eq("grid identity: the copy joins the baseline's family", KeptContext.For(all).FamilyOf(a), KeptContext.For(all).FamilyOf(b));
            b.FamilyOverride = "Mine"; b.Family = "Mine";
            Eq("manual family: grid identity leaves it alone", "Mine", KeptContext.For(all).FamilyOf(b));
            Check("manual placement says so", FamilyResolver.Resolve(all, Duplicates.Find(all))[b.Path].Manual);
        }

        static BpEntry SuggE(string name, int i)
        {
            return PartE(name, name, Range(10000 + i * 100, 20), new[] { "gs" + i }, "hs" + i, Days(10 + i), 100);
        }

        static void FamilySuggestTests()
        {
            Eq("stem: tag and prefix", "nighthawk atmo", FamilySuggest.Stem("[SHS] Nighthawk atmo"));
            Eq("stem: prefix word and suffix", "nighthawk", FamilySuggest.Stem("TOG Nighthawk_3"));
            Eq("stem: TORCH", "nighthawk", FamilySuggest.Stem("TORCH Nighthawk"));
            Check("stems: one inside the other", FamilySuggest.StemsMatch("nighthawk", "smart ai sender nighthawk"));
            Check("stems: same first word", FamilySuggest.StemsMatch("nighthawk dmd", "nighthawk moc nan rotor"));
            Check("stems: a generic first word alone is not enough", !FamilySuggest.StemsMatch("large cargo ship", "large mining rig"));
            Check("stems: unrelated names", !FamilySuggest.StemsMatch("warthog", "nighthawk"));

            // Nighthawk-like fixtures: ion builds, atmospheric builds, and one hybrid that overlaps both by more than 60 %
            var comp = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
            Func<int, int, int, Dictionary<string, int>> D = (a, b, c) => { var d = new Dictionary<string, int>(); if (a > 0) d["A"] = a; if (b > 0) d["B"] = b; if (c > 0) d["C"] = c; return d; };
            comp["Nighthawk"] = D(1000, 1000, 0);
            comp["Nighthawk DMD"] = D(960, 1000, 0);
            comp["TOG Nighthawk"] = D(980, 1000, 0);
            comp["Smart AI Sender Nighthawk"] = D(1000, 990, 0);
            comp["Nighthawk atmo"] = D(1000, 0, 200);
            comp["[SHS] Nighthawk"] = D(1000, 0, 210);
            comp["TORCH Nighthawk"] = D(1000, 600, 150);   // overlaps ion and atmo by more than 60 %
            comp["Big base"] = D(0, 0, 5000);
            Func<BpEntry, Dictionary<string, int>> types = e => comp[e.Name];
            var ion = comp["Nighthawk"]; var atmo = comp["Nighthawk atmo"];
            var ov = FamilySuggest.Overlap(ion, atmo);
            Check("fixture: ion vs atmo is about 46 %", ov > 0.44 && ov < 0.48, ov.ToString("P1"));
            Check("fixture: the hybrid is over 60 % to both", FamilySuggest.Overlap(comp["TORCH Nighthawk"], ion) > 0.6 && FamilySuggest.Overlap(comp["TORCH Nighthawk"], atmo) > 0.6);

            var all = comp.Keys.Select((n, i) => SuggE(n, i)).ToList();
            var ctx = KeptContext.For(all);
            var sug = FamilySuggest.Find(ctx, types);
            Func<BpEntry, bool> inIon = e => false;
            Check("suggestions found", sug.Count >= 1, sug.Count.ToString());
            var ionS = sug.FirstOrDefault(s => s.Families.Any(f => f.Name == "Nighthawk"));
            var atmoS = sug.FirstOrDefault(s => s.Families.Any(f => f.Name == "Nighthawk atmo"));
            Check("ion builds are suggested together", ionS != null && new[] { "Nighthawk", "Nighthawk DMD", "TOG Nighthawk", "Smart AI Sender Nighthawk" }.All(n => ionS.Families.Any(f => f.Name == n)), ionS == null ? "none" : ionS.Key);
            Check("atmospheric builds are suggested together", atmoS != null && atmoS.Families.Any(f => f.Name == "[SHS] Nighthawk"), atmoS == null ? "none" : atmoS.Key);
            Check("ion and atmo are NEVER in one suggestion (46 %), even with a hybrid between them", ionS != atmoS && sug.All(s => !(s.Families.Any(f => f.Name == "Nighthawk") && s.Families.Any(f => f.Name == "Nighthawk atmo"))));
            Check("the hybrid joins at most one of them", sug.Count(s => s.Families.Any(f => f.Name == "TORCH Nighthawk")) <= 1);
            Check("every pair in a suggestion is at least 60 %", sug.All(s => s.MinOverlap >= FamilySuggest.MinOverlap));
            Check("an unrelated blueprint is in no suggestion", sug.All(s => s.Families.All(f => f.Name != "Big base")));
            Eq("the suggested name is the biggest family's", ionS.Families[0].Name, ionS.SuggestedName);

            // the real library: ion and atmospheric Nighthawks share most armour (67 % by composition), but the thrusters tell them apart
            Func<int, int, int, Dictionary<string, int>> R = (armor, ionT, atmoT) => { var d = new Dictionary<string, int> { { "SmallBlockArmorBlock", armor }, { "Window", 150 } }; if (ionT > 0) d["SmallBlockLargeModularThruster"] = ionT; if (atmoT > 0) d["SmallBlockLargeAtmosphericThrustSciFi"] = atmoT; return d; };
            var realComp = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase)
            {
                { "Falcon", R(1000, 96, 8) }, { "Falcon MOC", R(980, 96, 8) }, { "Falcon atmo", R(1000, 0, 26) }, { "[SHS] Falcon", R(1000, 0, 28) }, { "Falcon Mixed", R(1000, 20, 20) }, { "Falcon Tiny", R(1000, 0, 2) }
            };
            Check("real-like: ion vs atmo overlap is above 60 % by composition alone", FamilySuggest.Overlap(realComp["Falcon"], realComp["Falcon atmo"]) > 0.8);
            Eq("propulsion: ion", "ion", FamilySuggest.Propulsion(realComp["Falcon"]));
            Eq("propulsion: atmospheric", "atmo", FamilySuggest.Propulsion(realComp["Falcon atmo"]));
            Eq("propulsion: a mix is not decided", (string)null, FamilySuggest.Propulsion(realComp["Falcon Mixed"]));
            Eq("propulsion: too few thrusters is not decided", (string)null, FamilySuggest.Propulsion(realComp["Falcon Tiny"]));
            Eq("different propulsion: never suggested together", 0.0, FamilySuggest.SuggestOverlap(realComp["Falcon"], realComp["Falcon atmo"]));
            var rAll = realComp.Keys.Select((k, i) => SuggE(k, 50 + i)).ToList();
            var rSug = FamilySuggest.Find(KeptContext.For(rAll), e => realComp[e.Name]);
            Check("real-like: ion builds together, atmo builds together, never both", rSug.Any(s => s.Families.Any(f => f.Name == "Falcon") && s.Families.Any(f => f.Name == "Falcon MOC"))
                && rSug.Any(s => s.Families.Any(f => f.Name == "Falcon atmo") && s.Families.Any(f => f.Name == "[SHS] Falcon"))
                && rSug.All(s => !(s.Families.Any(f => f.Name == "Falcon") && s.Families.Any(f => f.Name == "Falcon atmo"))), string.Join(" ; ", rSug.Select(s => s.Key)));

            // merged entries disappear: the ion builds put into one family by hand
            foreach (var e in all.Where(e => ionS.Families.Any(f => f.Name == e.Name))) { e.FamilyOverride = "Nighthawk"; e.Family = "Nighthawk"; }
            var after = FamilySuggest.Find(KeptContext.For(all), types);
            Check("after the merge the ion group is no longer suggested", after.All(s => s.Families.Count(f => f.Name == "Nighthawk") <= 1 && !s.Families.Any(f => f.Name == "Nighthawk DMD")));
            Check("the atmo group is still suggested", after.Any(s => s.Families.Any(f => f.Name == "Nighthawk atmo")));

            // dismissals persist in the notes files (real folders)
            var root = Path.Combine(Tmp, "suggest-fam");
            var h = Store(root); var local = h.LocalRoot;
            WriteBp(Path.Combine(local, "Falcon"), Grid("Falcon", "0", Comp("Armor", 12, 0) + Comp("Ion", 4, 20)));
            WriteBp(Path.Combine(local, "Falcon MOC"), Grid("Falcon MOC", "0", Comp("Armor", 12, 0) + Comp("Ion", 5, 20)));
            WriteBp(Path.Combine(local, "Cargo"), Grid("Cargo", "0", Comp("Box", 9, 0)));
            var p = new Pusher(new AppSettings { BlueprintsDir = local }) { History = h };
            var idx = new BlueprintIndex(Path.Combine(root, "bpindex.json"), local);
            idx.Refresh(); BlueprintIndex.ReadSidecars(idx.Entries);
            var real = FamilySuggest.Find(KeptContext.For(idx.Entries));
            Eq("real files: one suggestion", 1, real.Count);
            Eq("real files: Falcon and Falcon MOC", "Falcon|Falcon MOC", real[0].Key);
            var nd = p.DismissSuggestion(idx, real[0].Reps);
            Eq("dismiss writes one notes file", 1, nd);
            Check("the dismissal is in the notes file", File.ReadAllText(Sidecar.PathIn(real[0].Reps[0].Path)).Contains("dismissedFamilySuggestions"));
            idx.UpdateSidecars();
            Eq("dismissed: no suggestion", 0, FamilySuggest.Find(KeptContext.For(idx.Entries)).Count);
            var idx2 = new BlueprintIndex(Path.Combine(root, "bpindex2.json"), local);   // a fresh index (a restart)
            idx2.Refresh(); BlueprintIndex.ReadSidecars(idx2.Entries);
            Eq("dismissed: still gone after a restart", 0, FamilySuggest.Find(KeptContext.For(idx2.Entries)).Count);
            Eq("dismiss again writes nothing", 0, p.DismissSuggestion(idx2, real[0].Reps));
        }
    }
}
