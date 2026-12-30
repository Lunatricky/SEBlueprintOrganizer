using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer.Core.Tests
{
    /// <summary>v13: user-made families vs copies, Possible copies rows (candidates, select all, re-scoring), group splitting, recycle bin, Created date, migration.</summary>
    static partial class Program
    {
        static Dictionary<string, int> Mix(int a, int b, int c) { var d = new Dictionary<string, int>(); if (a > 0) d["A"] = a; if (b > 0) d["B"] = b; if (c > 0) d["C"] = c; return d; }

        static void FamilyOptOutTests()
        {
            // Nau + near copy Nau rebuilt (shares the grid id) + exact copy Nau_1 + older plain version Nau_2
            var nau = PartE("Nau", "Nau", Range(1, 40), new[] { "g-nau" }, "h-nau", Days(30), 40);
            var near = PartE("Nau rebuilt", "Nau rebuilt", Range(1, 30), new[] { "g-nau" }, "h-reb", Days(20), 38);
            var exact = PartE("Nau_1", "Nau", Range(1, 40), new[] { "g-nau" }, "h-nau", Days(10), 40);
            var older = PartE("Nau mk2", "Nau", Range(500, 40), new[] { "g-mk2" }, "h-mk2", Days(5), 40);
            var all = new List<BpEntry> { nau, near, exact, older };
            Func<List<DupFamily>> build = () => DupFamilies.Build(all, Duplicates.Find(all));
            Func<List<DupFamily>, BpEntry, DupRow> row = (fs, e) => fs.SelectMany(f => f.Rows).FirstOrDefault(r => ReferenceEquals(r.E, e));
            var before = build();
            Eq("before: the rebuilt one is a near copy", DupKind.Near, row(before, near).Kind);
            Eq("before: Nau mk2 is an older version", DupKind.Older, row(before, older).Kind);
            // the user puts Nau, Nau rebuilt, Nau_1 and Nau mk2 in family "Nau line"
            foreach (var e in all) e.UserFamily = "Nau line";
            var after = build();
            var nr = row(after, near);
            Eq("family: a member is never a near copy (opted out)", DupKind.InFamily, nr.Kind);
            Check("family: the opted-out row has no check box", !nr.CanSelect && nr.Why.Contains("in family \"Nau line\""), nr.Why);
            Eq("family: an exact duplicate of a member is still flagged", DupKind.Exact, row(after, exact).Kind);
            Check("family: an older member is kept, not offered", row(after, older).Kind == DupKind.None && row(after, older).Why.Contains("in family"), row(after, older).Kind + " " + row(after, older).Why);
            Check("family: Select all duplicates never selects the member", !DupFamilies.AllSelectable(after).Contains(near.Path) && DupFamilies.AllSelectable(after).Contains(exact.Path));
            // suffix copies of a member are still flagged
            var ship = new BpEntry { Name = "Ship", Path = "C:\\x\\Ship", SbcTicks = Days(1), UserFamily = "F" };
            var ship1 = new BpEntry { Name = "Ship_1", Path = "C:\\x\\Ship_1", SbcTicks = Days(9), UserFamily = "F" };
            var ship2 = new BpEntry { Name = "Ship (2)", Path = "C:\\x\\Ship (2)", SbcTicks = Days(3), UserFamily = "F" };
            var other = new BpEntry { Name = "Ship hauler", Path = "C:\\x\\Ship hauler", SbcTicks = Days(2), UserFamily = "F" };
            var ms = new List<BpEntry> { ship, ship1, ship2, other };
            Check("suffix: Ship_1 is a name copy of Ship (still flagged even when newer)", UserFamilies.IsSuffixCopy(ship1, ms));
            Check("suffix: Ship (2) is a name copy of Ship", UserFamilies.IsSuffixCopy(ship2, ms));
            Check("suffix: Ship itself is not a copy", !UserFamilies.IsSuffixCopy(ship, ms));
            Check("suffix: Ship hauler is a related build, not a name copy", !UserFamilies.IsSuffixCopy(other, ms));
            Check("opt-out: Ship_1 is not opted out, Ship hauler is", UserFamilies.OptOutReason(ship1, ms) == null && UserFamilies.OptOutReason(other, ms) != null);
            var a1 = new BpEntry { Name = "Rig_1", Path = "C:\\x\\Rig_1", SbcTicks = Days(1), UserFamily = "G" };
            var a2 = new BpEntry { Name = "Rig_2", Path = "C:\\x\\Rig_2", SbcTicks = Days(2), UserFamily = "G" };
            Check("suffix: of two name copies without the original, the older one is the copy", UserFamilies.IsSuffixCopy(a1, new[] { a1, a2 }) && !UserFamilies.IsSuffixCopy(a2, new[] { a1, a2 }));
            Check("protect: Families.ProtectReason keeps a member out of Keep newest", Families.ProtectReason(other, ms) != null && Families.ProtectReason(ship1, ms) == null);
        }

        static void FamilyCandidateTests()
        {
            var comp = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
            comp["Nighthawk row"] = Mix(1000, 1000, 0);
            comp["Nighthawk old"] = Mix(1000, 100, 0);    // the family representative (newest) is far off (55 %)
            comp["Nighthawk moc2"] = Mix(1000, 950, 0);
            comp["Nighthawk dmd"] = Mix(1000, 950, 0);    // an older member is very close
            comp["Nighthawk moc"] = Mix(1000, 950, 0);
            comp["Nighthawk xl"] = Mix(1000, 950, 0);
            comp["Nighthawk sx"] = Mix(1000, 950, 0);
            comp["Nighthawk atmo"] = Mix(1000, 0, 900);   // atmospheric: never a candidate
            Func<BpEntry, Dictionary<string, int>> T = e => comp[e.Name];
            Func<string, string, int, BpEntry> E = (n, f, d) => new BpEntry { Name = n, Path = "C:\\x\\" + n, RelPath = n, Family = n, SbcTicks = Days(d), UserFamily = f };
            var row = E("Nighthawk row", null, 50);
            var famA = new[] { E("Nighthawk old", "Line A", 40), E("Nighthawk dmd", "Line A", 10) };
            var fams = UserFamilies.Build(famA);
            var c = UserFamilies.Candidates(row, fams, T);
            var repScore = FamilySuggest.SuggestOverlap(T(row), T(famA[0]));
            Check("candidates: scored against the BEST member, not the representative", c.Count == 1 && c[0].BestMember.Name == "Nighthawk dmd" && c[0].Pct == 98 && repScore < 0.6, c.Count == 0 ? "none (rep " + repScore + ")" : c[0].Label);
            Eq("candidates: the label shows the family and %", "Line A · 98 %", c.Count > 0 ? c[0].Label : "");
            // tie-break: same %, more builds first, then the newest family
            var big = new[] { E("Nighthawk moc", "Line B", 5), E("Nighthawk moc2", "Line B", 6) };   // 2 builds, newest day 6
            var newer = new[] { E("Nighthawk xl", "Line C", 30) };   // 1 build, day 30
            var older = new[] { E("Nighthawk sx", "Line D", 20) };   // 1 build, day 20
            var all = famA.Concat(big).Concat(newer).Concat(older).ToList();   // Line A: 2 builds, newest day 40
            var ranked = UserFamilies.Candidates(row, UserFamilies.Build(all), T);
            Eq("tie-break: same 98 %: more builds first (A, B), then the newest (A day 40 before B day 6; C before D)", "Line A,Line B,Line C,Line D", string.Join(",", ranked.Select(x => x.Family.Name)));
            var r2 = UserFamilies.Rank(new[] {
                new FamilyCandidate { Family = new UserFamily { Name = "Solo new", Members = { E("x1", null, 90) } }, Score = 0.95 },
                new FamilyCandidate { Family = new UserFamily { Name = "Pair", Members = { E("x2", null, 10), E("x3", null, 11) } }, Score = 0.951 },
                new FamilyCandidate { Family = new UserFamily { Name = "Solo old", Members = { E("x4", null, 5) } }, Score = 0.949 },
                new FamilyCandidate { Family = new UserFamily { Name = "Best", Members = { E("x5", null, 1) } }, Score = 0.99 } });
            Eq("tie-break: whole % first, then builds, then newest", "Best,Pair,Solo new,Solo old", string.Join(",", r2.Select(x => x.Family.Name)));
            var atmo = E("Nighthawk atmo", null, 60);
            Eq("candidates: an atmospheric build never matches an ion family", 0, UserFamilies.Candidates(atmo, fams, T).Count);
            Eq("choice text back to the family", "Line A", PossibleCopies.FamilyOfChoice("Line A · 98 %"));
            Check("choice: New family… / Keep separate are no family", PossibleCopies.FamilyOfChoice(UserFamilies.NewFamily) == null && PossibleCopies.FamilyOfChoice(UserFamilies.KeepSeparate) == null);
        }

        static void PossibleCopiesTests()
        {
            var comp = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
            comp["Cicada"] = Mix(1000, 1000, 0);
            comp["Cicada tanker"] = Mix(1000, 900, 0);
            comp["Cicada freighter"] = Mix(1000, 800, 0);
            comp["Cicada jumper"] = Mix(1000, 300, 0);
            comp["Cicada refinery"] = Mix(1000, 700, 0);
            Func<BpEntry, Dictionary<string, int>> T = e => comp[e.Name];
            var all = comp.Keys.Select((n, i) => SuggE(n, i)).ToList();
            Func<List<PossibleGroup>> build = () => { var ctx = KeptContext.For(all); return PossibleCopies.Build(FamilySuggest.Find(ctx, T), all, ctx, T); };
            var g0 = build();
            var grp = g0.FirstOrDefault(g => g.Rows.Any(r => r.E.Name == "Cicada tanker"));
            Check("possible copies: a group is found", grp != null, g0.Count.ToString());
            if (grp == null) return;
            Check("select all skips the newest full blueprint", grp.Rows.Any(r => r.IsNewest && !r.CanSelect) && PossibleCopies.Selectable(grp).Count == grp.Rows.Count - 1);
            var sel = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Eq("header box: none selected", TickState.None, PossibleCopies.HeaderState(grp, sel));
            PossibleCopies.Toggle(grp, sel);
            Eq("header box: selects every selectable row", TickState.All, PossibleCopies.HeaderState(grp, sel));
            sel.Remove(grp.Selectable.First().E.Path);
            Eq("header box: one row unselected -> mixed", TickState.Some, PossibleCopies.HeaderState(grp, sel));
            PossibleCopies.Toggle(grp, sel); PossibleCopies.Toggle(grp, sel);
            Eq("header box: all, then clear", 0, sel.Count);
            Eq("Select all: every selectable row of every group", PossibleCopies.AllSelectable(g0).Count, PossibleCopies.SelectAll(g0, sel));
            var tank = grp.Rows.First(r => r.E.Name == "Cicada tanker");
            Eq("no family yet: the dropdown default is New family…", UserFamilies.NewFamily, tank.DefaultChoice);
            Check("the dropdown always offers New family… and Keep separate", tank.Choices.Contains(UserFamilies.NewFamily) && tank.Choices.Contains(UserFamilies.KeepSeparate));
            // add Cicada refinery to a family "Cicada line": the remaining rows are scored again (chaining)
            var jumper = all.First(e => e.Name == "Cicada jumper");
            all.First(e => e.Name == "Cicada refinery").UserFamily = "Cicada line";
            var g1 = build();
            var rows1 = g1.SelectMany(g => g.Rows).ToList();
            var refRow = rows1.FirstOrDefault(r => r.E.Name == "Cicada refinery");
            Check("re-score: the added row is no longer selectable", refRow == null || !refRow.CanSelect);
            var tank1 = rows1.FirstOrDefault(r => r.E.Name == "Cicada tanker");
            Check("re-score: another row now has the new family as its best candidate", tank1 != null && tank1.Candidates.Count > 0 && tank1.Candidates[0].Family.Name == "Cicada line" && tank1.DefaultChoice.StartsWith("Cicada line"), tank1 == null ? "gone" : string.Join(";", tank1.Candidates.Select(x => x.Label)));
            // the family grows by the tanker: the jumper (30 % to the refinery... ) is scored against the best member again
            all.First(e => e.Name == "Cicada tanker").UserFamily = "Cicada line";
            var j0 = UserFamilies.Candidates(jumper, UserFamilies.Build(all), T);
            Check("re-score: candidates follow the family's best-matching member", j0.Count == 0 || j0[0].Pct == (int)Math.Round(Math.Max(FamilySuggest.SuggestOverlap(comp["Cicada jumper"], comp["Cicada refinery"]), FamilySuggest.SuggestOverlap(comp["Cicada jumper"], comp["Cicada tanker"])) * 100));
            foreach (var e in all) e.UserFamily = null;
            // Keep separate: only that row leaves the group
            var fr = all.First(e => e.Name == "Cicada freighter");
            fr.KeptSeparateFrom = all.Where(e => e != fr).Select(e => e.RelPath).ToList();
            var g2 = build();
            Check("keep separate: the row is gone, the group stays", g2.SelectMany(g => g.Rows).All(r => r.E.Name != "Cicada freighter") && g2.Any(g => g.Rows.Any(r => r.E.Name == "Cicada tanker")));
            fr.KeptSeparateFrom = null;
        }

        static void GroupSplitTests()
        {
            var comp = new Dictionary<string, Dictionary<string, int>>(StringComparer.OrdinalIgnoreCase);
            Func<int, string> word = i => "q" + (char)('a' + i / 26) + (char)('a' + i % 26);
            for (int i = 0; i < 40; i++) comp["Warthog " + word(i)] = Mix(1000, 1000 - i, 0);
            comp["Beluga"] = Mix(10, 0, 1000);
            for (int i = 0; i < 30; i++) comp["Beluga " + word(i)] = Mix(10, 0, 1000 - i);
            comp["Warthog Beluga"] = Mix(1000, 990, 0);   // the bridge that chains both names into one group of 72
            Func<BpEntry, Dictionary<string, int>> T = e => comp[e.Name];
            var all = comp.Keys.Select((n, i) => SuggE(n, i)).ToList();
            var ctx = KeptContext.For(all);
            var sug = FamilySuggest.Find(ctx, T);
            Check("split: the 72-family name chain was split, not skipped", FamilySuggest.LastSplit.Contains(72), string.Join(",", FamilySuggest.LastSplit));
            Check("split: the warthogs get a suggestion", sug.Any(s => s.Families.Count(f => f.Name.StartsWith("Warthog")) >= 10));
            Check("split: the belugas get a suggestion", sug.Any(s => s.Families.Count(f => f.Name.StartsWith("Beluga")) >= 10));
            Check("split: no suggestion mixes the two pieces", sug.All(s => !(s.Families.Any(f => f.Name.StartsWith("Beluga")) && s.Families.Any(f => f.Name.StartsWith("Warthog q")))));
            var ids = Enumerable.Range(0, 130).ToList();
            var pieces = FamilySuggest.SplitByName(ids, i => "Same name " + i, 60);
            Check("split: names that share every word are cut into pieces of at most 60", pieces.All(p => p.Count <= 60) && pieces.Sum(p => p.Count) == 130, string.Join(",", pieces.Select(p => p.Count)));
            var small = FamilySuggest.SplitByName(Enumerable.Range(0, 10).ToList(), i => "Alpha " + i, 60);
            Check("split: a group within the cap stays whole", small.Count == 1 && small[0].Count == 10);
        }

        static void RecycleBinTests()
        {
            var root = Path.Combine(Tmp, "v13-bin");
            var h = Store(root);
            var p = new Pusher(new AppSettings { BlueprintsDir = h.LocalRoot }) { History = h };
            var victim = WriteBp(Path.Combine(h.LocalRoot, "Bin victim"), Grid("g", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0)));
            new Sidecar { Family = "Bin victim", Notes = "from the bin" }.Save(victim);
            var killed = DateTime.UtcNow;
            var done = p.DeleteBlueprints(new List<BpEntry> { BlueprintIndex.Parse(victim) });
            Check("kill: the folder is gone and the snapshot is in the recycle bin", !Directory.Exists(victim) && done.Count == 1 && h.Find(done[0].SnapshotId) != null && h.Find(done[0].SnapshotId).InBin, done.Count == 0 ? "" : done[0].SnapshotId);
            Check("kill: the bin is Blueprints\\.history\\.bin", File.Exists(done[0].Zip) && Path.GetDirectoryName(done[0].Zip).EndsWith(Path.Combine(".history", ".bin")));
            var exp = h.Find(done[0].SnapshotId).ExpiresUtc;
            Check("kill: expires 30 days after the kill", exp.HasValue && Math.Abs((exp.Value - killed.AddDays(30)).TotalMinutes) < 5, exp.ToString());
            Check("kill: the family retention never lists the bin", h.List().All(s => !s.InBin));
            Check("kill: the deleted list shows it with its expiry", p.DeletedList().Any(r => r.Name == "Bin victim" && r.Expiring));
            // restore from the bin (the app's Restore uses RestoreDeleted)
            var back = p.RestoreDeleted("Bin victim");
            Check("restore from the bin: the folder and its notes file are back", File.Exists(Path.Combine(back, "bp.sbc")) && Sidecar.Load(back).Notes == "from the bin");
            bool threw = false; try { p.RestoreDeleted("Bin victim"); } catch (IOException) { threw = true; }
            Check("restore from the bin: never over an existing folder", threw);
            // expiry on start: nothing before 30 days, everything after (and it is logged)
            Eq("purge on start before the expiry: nothing", 0, h.PurgeBin(DateTime.UtcNow).Count);
            LibraryOps.Delete(h, back, "Bin victim");
            Eq("bin holds two kills", 2, h.ListBin().Count);
            var purged = h.PurgeBin(DateTime.UtcNow.AddDays(31));
            Eq("purge on start after 30 days: both expired entries go", 2, purged.Count);
            Check("purge: archives and .json files are gone", h.ListBin().Count == 0 && Directory.GetFiles(h.BinRoot).Length == 0);
            var log = File.ReadAllText(Path.Combine(Tmp, "test.log"));
            Check("purge: logged", log.Contains("Recycle bin: purged"));
            // an old delete snapshot moved into the bin by the migration
            var d2 = WriteBp(Path.Combine(h.LocalRoot, "Old gone"), Grid("g", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0)));
            var legacy = h.Snapshot(d2, "Before delete of Old gone", "Old gone"); Directory.Delete(d2, true);
            var moved = h.MoveToBin(h.Find(legacy.Id), DateTime.UtcNow.AddDays(30));
            Check("migration: an old delete snapshot moves into the bin with an expiry", moved.InBin && h.ListBin().Count == 1 && h.List().All(s => s.Blueprint != "Old gone") && moved.ExpiresUtc.HasValue);
            Check("migration: it can still be restored", File.Exists(Path.Combine(p.RestoreDeleted("Old gone"), "bp.sbc")));
        }

        /// <summary>v13: edited Custom Data values in Update scripts: written only to the chosen PB of the chosen blueprint, after the snapshot;
        /// a blueprint left out is not written; invalid values block; nothing is remembered.</summary>
        static void CdEditTests()
        {
            // the INI helper
            Eq("SetValue keeps the key spelling and spacing", "[FS]\nSpeed = 40\nX=1\n", IniSections.SetValue("[FS]\nSpeed = 25\nX=1\n", "FS", "speed", "40"));
            Eq("SetValue: a missing key is added to the section", "[FS]\nX=1\nSpeed=40\n", IniSections.SetValue("[FS]\nX=1\n", "FS", "Speed", "40"));
            Eq("SetValue: other sections stay", "[A]\nSpeed=1\n\n[FS]\nSpeed=2\n", IniSections.SetValue("[A]\nSpeed=1\n\n[FS]\nSpeed=9\n", "FS", "Speed", "2"));
            var num = new CdMergeRow { Section = "FS", Key = "Speed", Default = "10", Value = "25", Ordinal = 3 };
            var flag = new CdMergeRow { Section = "FS", Key = "Enabled", Default = "true", Value = "true", Ordinal = 3 };
            var txt = new CdMergeRow { Section = "FS", Key = "Name", Default = "Ship", Value = "Ship", Ordinal = 3 };
            Check("kinds: number, bool, text", CdEdits.IsNumber(num) && CdEdits.IsBool(flag) && !CdEdits.IsNumber(txt) && !CdEdits.IsBool(txt) && !CdEdits.IsNumber(flag));
            Check("validation: numbers where the default is a number, true / false for bools, one line", CdEdits.Problem(num, "fast") != null && CdEdits.Problem(num, "-2.5") == null && CdEdits.Problem(flag, "yes") != null && CdEdits.Problem(flag, "False") == null && CdEdits.Problem(txt, "a\nb") != null && CdEdits.Problem(txt, "anything") == null);

            // two blueprints, the first with two FS PBs
            var root = Path.Combine(Tmp, "v13-cdedits");
            var h = Store(root);
            var local = h.LocalRoot;
            var s = new AppSettings { BlueprintsDir = local, HistoryDir = Path.Combine(root, "Blueprints", ".history"), IngameScriptsDir = Path.Combine(root, "scripts"), GitExe = "git-not-installed-here" };
            var fsDir = Path.Combine(root, "projects", "FS"); Directory.CreateDirectory(fsDir);
            var fsM = new Manifest { Code = "FS", Name = "Flight Systems", PbTag = "[FS]", Deploy = "FS", CustomData = new List<string> { "FS" } }; fsM.Save(Path.Combine(fsDir, "blueprint-organizer.json"));
            s.Projects.Add(new Project(s, fsDir, fsM));
            File.WriteAllText(Path.Combine(fsDir, "recipe.json"), "{\"code\":\"FS\",\"setups\":{\"Minimal\":{\"customData\":[{\"section\":\"FS\",\"text\":\"Speed=10\\nEnabled=true\\nName=Ship\"}]}}}");
            var deploy = Path.Combine(root, "scripts", "FS", "script.cs"); Directory.CreateDirectory(Path.GetDirectoryName(deploy));
            File.WriteAllText(deploy, FakeScript("Fs", i => true));
            var a = WriteBp(Path.Combine(local, "Ships", "Two PBs"), Grid("Two", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0), Pb("Helm [FS]", 1), Pb("Nav [FS]", 2)));
            var b = WriteBp(Path.Combine(local, "Ships", "Left out"), Grid("Out", "0", Pb("PB [FS]", 1)));
            var bf = BlueprintFile.Load(a); BlueprintFile.SetCustomData(bf.Pbs[0].El, "[FS]\nSpeed=25\n"); bf.Save(); bf.Release();
            var up = new ScriptUpdater(s, h);
            var pa = up.Preview(a, new UpdateOptions());
            var pb = up.Preview(b, new UpdateOptions());
            Eq("preview: 3 keys on each of the 2 PBs", 6, pa.Merge.Count);
            var ords = pa.Merge.Select(m => m.Ordinal).Distinct().ToList();
            Check("preview rows carry their block (2 PB ordinals) and are on a PB", ords.Count == 2 && pa.Merge.All(m => m.OnPb && m.Ordinal >= 0), string.Join(",", ords));
            var helmSpeed = pa.Merge.First(m => m.Block.StartsWith("Helm") && m.Key == "Speed");
            var navSpeed = pa.Merge.First(m => m.Block.StartsWith("Nav") && m.Key == "Speed");
            var navEnabled = pa.Merge.First(m => m.Block.StartsWith("Nav") && m.Key == "Enabled");
            Check("planned values: the player's value, else the default", helmSpeed.Value == "25" && navSpeed.Value == "10" && navEnabled.Value == "true");

            var ed = new CdEdits();
            ed.Set(a, helmSpeed, "40");
            ed.Set(a, navEnabled, "false");
            ed.Set(b, pb.Merge.First(m => m.Key == "Speed"), "99");
            Check("edits are kept per blueprint and block", ed.Count(a) == 2 && ed.Count(b) == 1 && ed.CountOn(a, helmSpeed.Ordinal) == 1 && ed.CountOn(a, navSpeed.Ordinal) == 1 && !ed.IsEdited(a, navSpeed));
            ed.Set(a, navSpeed, "fast");
            Check("an invalid edit is reported and blocks the update", ed.Invalid(new[] { a, b }).Count == 1);
            bool threw = false; try { ed.ForUpdate(new[] { a, b }); } catch (InvalidOperationException) { threw = true; }
            Check("ForUpdate throws while an edit is invalid", threw);
            ed.Set(a, navSpeed, "10");
            Check("setting the planned value again removes the edit (Use current / Use default)", !ed.IsEdited(a, navSpeed) && ed.Invalid(new[] { a, b }).Count == 0);
            ed.Set(a, helmSpeed, "41"); ed.Revert(a, helmSpeed); ed.Set(a, helmSpeed, "40");
            Check("all blueprints are selected by default", ed.IsSelected(a) && ed.IsSelected(b));
            ed.Select(b, false);
            Check("a blueprint left out: not selected, its edits do not count", !ed.IsSelected(b) && ed.Selected(new[] { a, b }).Count == 1);
            ed.Set(b, pb.Merge.First(m => m.Key == "Enabled"), "maybe");
            Check("an invalid edit in a blueprint that is left out does not block", ed.Invalid(new[] { a, b }).Count == 0);
            Check("a blueprint listed twice counts once", ed.Selected(new[] { a, a, b }).Count == 1 && ed.Invalid(new[] { a, a }).Count == 0);
            var ovr = ed.ForUpdate(new[] { a, b });
            Check("overrides go to the selected blueprint only", ovr.Count == 1 && ovr.ContainsKey(CdEdits.Norm(a)) && ovr[CdEdits.Norm(a)].Count == 2);

            var bBefore = File.ReadAllBytes(Path.Combine(b, "bp.sbc"));
            var snapsBefore = h.List().Count;
            var res = up.UpdateAll(ed.Selected(new[] { a, b }), new UpdateOptions { Overrides = ovr });
            Check("update: one blueprint updated with 2 edited values", res.Count == 1 && res[0].Status == "Updated" && res[0].Edited == 2, res.Count == 0 ? "" : res[0].ToString());
            Check("update: the snapshot still comes first", h.List().Count == snapsBefore + 1);
            Check("the blueprint that was left out is not written", File.ReadAllBytes(Path.Combine(b, "bp.sbc")).SequenceEqual(bBefore));
            var after = BlueprintFile.Load(a);
            var helmCd = BlueprintFile.GetCustomData(after.Pbs[0].El); var navCd = BlueprintFile.GetCustomData(after.Pbs[1].El);
            after.Release();
            var hp = IniSections.Pairs(helmCd, "FS").ToDictionary(x => x.Key, x => x.Value); var np = IniSections.Pairs(navCd, "FS").ToDictionary(x => x.Key, x => x.Value);
            Check("Helm gets its edit (Speed 40), the rest merged as usual", hp["Speed"] == "40" && hp["Enabled"] == "true" && hp["Name"] == "Ship", helmCd);
            Check("Nav gets only its own edit (Enabled false); Helm's Speed edit does not reach it", np["Speed"] == "10" && np["Enabled"] == "false" && np["Name"] == "Ship", navCd);
            var sc = Path.Combine(a, Sidecar.FileName);
            Check("nothing remembered: the notes file has no edited values", !File.Exists(sc) || !File.ReadAllText(sc).Contains("Speed"));
            Check("nothing remembered: a new dialog starts with no edits and every blueprint selected", new CdEdits().Count(a) == 0 && new CdEdits().IsSelected(b));
            var again = up.Preview(a, new UpdateOptions());
            Check("the next preview just shows the values now in the blueprint", again.Merge.First(m => m.Block.StartsWith("Helm") && m.Key == "Speed").Value == "40");

            // an override whose block is gone: nothing is written
            var aBefore = File.ReadAllBytes(Path.Combine(a, "bp.sbc"));
            var stale = new Dictionary<string, List<CdOverride>> { { a, new List<CdOverride> { new CdOverride { Ordinal = 99, Section = "FS", Key = "Speed", Value = "5" } } } };
            var rs = up.Update(a, new UpdateOptions { Overrides = stale });
            Check("an edit that no longer matches the blueprint fails the update and writes nothing", rs.Status == "Failed" && File.ReadAllBytes(Path.Combine(a, "bp.sbc")).SequenceEqual(aBefore), rs.ToString());
            var bad = new Dictionary<string, List<CdOverride>> { { a, new List<CdOverride> { new CdOverride { Ordinal = helmSpeed.Ordinal, Section = "FS", Key = "Speed", Value = "x\ny" } } } };
            rs = up.Update(a, new UpdateOptions { Overrides = bad });
            Check("a value with a line break is refused and nothing is written", rs.Status == "Failed" && File.ReadAllBytes(Path.Combine(a, "bp.sbc")).SequenceEqual(aBefore), rs.ToString());
        }

        /// <summary>v13: Update scripts tells the status bar which blueprint it starts on, before the work, also when one fails.</summary>
        static void UpdateAllStatusTests()
        {
            var root = Path.Combine(Tmp, "v13-updstatus");
            var h = Store(root);
            var up = new ScriptUpdater(null, h);
            var seen = new List<string>(); var done = new List<string>();
            var dirs = new List<string> { Path.Combine(h.LocalRoot, "Missing one"), Path.Combine(h.LocalRoot, "Missing two") };
            var res = up.UpdateAll(dirs, new UpdateOptions(), r => done.Add(r.Name), null, (i, d) => seen.Add(i + ":" + Path.GetFileName(d) + ":" + done.Count));
            Eq("update all: one result per blueprint", 2, res.Count);
            Check("update all: starting is called before each blueprint with its index (0, 1) and before its result", seen.SequenceEqual(new[] { "0:Missing one:0", "1:Missing two:1" }), string.Join(" | ", seen));
            Check("update all: a failing blueprint still reports and the next one starts", done.Count == 2);
        }

        /// <summary>v13 fix: the History tab's load never waits behind a running snapshot (the store lock), and the purge is only postponed.</summary>
        static void HistoryLoadNoWaitTests()
        {
            var root = Path.Combine(Tmp, "v13-histload");
            var h = Store(root);
            var d = WriteBp(Path.Combine(h.LocalRoot, "Load victim"), Grid("g", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0)));
            h.Snapshot(d, "Manual snapshot", "Load victim");
            h.SnapshotToBin(d, "Before delete of Load victim", "Load victim", DateTime.UtcNow.AddDays(-40));   // already expired
            var held = new System.Threading.ManualResetEvent(false); var release = new System.Threading.ManualResetEvent(false);
            var t = new System.Threading.Thread(() => HistoryStore.WithStoreLock(() => { held.Set(); release.WaitOne(20000); }));
            t.Start(); held.WaitOne(5000);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            List<SnapshotInfo> view = null;
            var loader = System.Threading.Tasks.Task.Run(() => view = h.LoadForView(DateTime.UtcNow));
            var finished = loader.Wait(3000);
            sw.Stop();
            Check("history load while a snapshot holds the store lock: returns at once (no freeze)", finished && view != null, sw.ElapsedMilliseconds + " ms");
            Check("history load while locked: lists the snapshot and the (not yet purged) bin entry", view != null && view.Any(s => !s.InBin) && view.Any(s => s.InBin));
            Eq("history load while locked: the purge is postponed, nothing deleted", 1, h.ListBin().Count);
            release.Set(); t.Join(5000);
            view = h.LoadForView(DateTime.UtcNow);
            Check("history load once the lock is free: the expired entry is purged", h.ListBin().Count == 0 && view.All(s => !s.InBin));
            Check("history load: purge postponed is logged", File.ReadAllText(Path.Combine(Tmp, "test.log")).Contains("purge postponed"));
            Eq("try purge with nothing expired: nothing locked, nothing purged", 0, h.TryPurgeBin(DateTime.UtcNow, 0).Count);
        }

        static void CreatedDateTests()
        {
            var dir = WriteBp(Path.Combine(Tmp, "v13-created", "Unzipped"), Grid("g", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0)));
            var sbc = Path.Combine(dir, "bp.sbc");
            var unzip = new DateTime(2026, 12, 9, 22, 53, 0, DateTimeKind.Utc);
            var orig = new DateTime(2024, 3, 25, 12, 13, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(sbc, orig); File.SetCreationTimeUtc(sbc, unzip); Directory.SetCreationTimeUtc(dir, unzip);
            Eq("created: the oldest of folder created / bp.sbc created / bp.sbc modified", orig.Ticks, BlueprintIndex.CreatedTicksOf(dir, null));
            var e = BlueprintIndex.Parse(dir);
            Eq("created: Parse uses it", orig.Ticks, e.CreatedTicks);
            Eq("created: Changed (newest, Keep newest) still uses bp.sbc modified", orig.Ticks, e.SbcTicks);
            var idx = new BlueprintIndex(Path.Combine(Tmp, "v13-created", "i.json"), Path.Combine(Tmp, "v13-created"));
            idx.Refresh();
            Directory.SetCreationTimeUtc(dir, unzip.AddDays(1)); File.SetCreationTimeUtc(sbc, unzip.AddDays(1));
            idx.Refresh();   // a reused (cached) entry gets the date again
            Eq("created: a cached entry on refresh uses it too", orig.Ticks, idx.Entries.First().CreatedTicks);
            // a normal blueprint: created before it was modified
            File.SetLastWriteTimeUtc(sbc, unzip.AddDays(3)); File.SetCreationTimeUtc(sbc, unzip); Directory.SetCreationTimeUtc(dir, unzip);
            Eq("created: a normal save keeps the folder's creation time", unzip.Ticks, BlueprintIndex.CreatedTicksOf(dir, null));
        }

        static void FamilySnapshotTests()
        {
            var root = Path.Combine(Tmp, "v13-famsnap");
            var h = Store(root);
            var p = new Pusher(new AppSettings { BlueprintsDir = h.LocalRoot }) { History = h };
            var g = Grid("g", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0));
            var a = WriteBp(Path.Combine(h.LocalRoot, "Kite"), g);
            var b = WriteBp(Path.Combine(h.LocalRoot, "Kite_1"), g);
            var c = WriteBp(Path.Combine(h.LocalRoot, "Kite_2"), g);
            File.SetLastWriteTimeUtc(Path.Combine(a, "bp.sbc"), new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(Path.Combine(b, "bp.sbc"), new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc));
            File.SetLastWriteTimeUtc(Path.Combine(c, "bp.sbc"), new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            var ch = p.AddToFamily(null, new[] { b }, "Kite line");
            Check("add to family: one changed, snapshot first", ch.Count == 1 && h.List().Any(s => (s.Trigger ?? "").StartsWith("Before adding to family")));
            Check("add to family: the notes file holds userFamily", File.ReadAllText(Sidecar.PathIn(b)).Contains("\"userFamily\": \"Kite line\""));
            Eq("add again: nothing to change", 0, p.AddToFamily(null, new[] { b }, "Kite line").Count);
            var memberSnap = h.List().First(s => s.Blueprint == "Kite_1").Id;
            for (int i = 0; i < 3; i++) { h.Snapshot(a, "edit a " + i, "Kite"); System.Threading.Thread.Sleep(15); h.Snapshot(c, "edit c " + i, "Kite"); System.Threading.Thread.Sleep(15); }
            Check("retention: the family member keeps its own snapshot", h.List("Kite").Any(s => s.Id == memberSnap), string.Join(",", h.List("Kite").Select(s => s.Blueprint + ":" + s.Trigger)));
            Check("retention: the others keep the newest 1-2", h.List("Kite").Count(s => s.Blueprint != "Kite_1") <= 2);
            var rm = p.RemoveFromFamily(null, new[] { b });
            Check("remove from family: cleared (snapshot first)", rm.Count == 1 && !File.ReadAllText(Sidecar.PathIn(b)).Contains("userFamily"));
            var row = BlueprintIndex.Parse(c); row.RelPath = "Kite_2";
            var others = new[] { BlueprintIndex.Parse(a), BlueprintIndex.Parse(b) }; others[0].RelPath = "Kite"; others[1].RelPath = "Kite_1";
            Check("keep separate: written to the notes file", p.KeepSeparate(null, row, others) && File.ReadAllText(Sidecar.PathIn(c)).Contains("keptSeparateFrom"));
            Check("keep separate again: nothing to change", !p.KeepSeparate(null, row, others));
        }

        static void FamilyMigrationTests()
        {
            var root = Path.Combine(Tmp, "v13-migrate");
            var h = Store(root);
            var local = h.LocalRoot;
            var p = new Pusher(new AppSettings { BlueprintsDir = local }) { History = h };
            WriteBp(Path.Combine(local, "Raven"), Grid("Raven", "0", Comp("Armor", 20, 0) + Comp("IonThruster", 4, 30)));
            WriteBp(Path.Combine(local, "Raven heavy"), Grid("Raven heavy", "0", Comp("Armor", 20, 0) + Comp("IonThruster", 4, 30) + Comp("Gyro", 9, 60)));
            WriteBp(Path.Combine(local, "Raven twin"), Grid("Raven twin", "0", Comp("Armor", 20, 0) + Comp("IonThruster", 4, 30)));
            WriteBp(Path.Combine(local, "Barge"), Grid("Barge", "0", Comp("Cargo", 20, 0)));
            var idx = new BlueprintIndex(Path.Combine(root, "bpindex.json"), local);
            idx.Refresh(); BlueprintIndex.ReadSidecars(idx.Entries);
            p.MergeIntoFamily(idx, new[] { idx.Find("Raven heavy").Path, idx.Find("Raven twin").Path, idx.Find("Barge").Path }, "Raven");
            idx.UpdateSidecars();
            Func<string> hashes = () => string.Join("|", Directory.GetFiles(local, "*", SearchOption.AllDirectories).OrderBy(x => x).Select(f => f + ":" + new FileInfo(f).Length + ":" + File.GetLastWriteTimeUtc(f).Ticks));
            var snapsBefore = h.List().Count; var filesBefore = hashes();
            var plan = FamilyMigration.Plan(idx.Entries, h, DateTime.UtcNow);
            Eq("migrate dry run: the three manual merges are listed", 3, plan.Merges.Count);
            Check("migrate dry run: nothing written", hashes() == filesBefore && h.List().Count == snapsBefore);
            Func<string, ManualMerge> M = n => plan.Merges.First(m => m.E.Name == n);
            Eq("recommend: the same blocks + related name -> copies", "copies", M("Raven twin").Recommend);
            Eq("recommend: a variant (about 69 %) -> family", "family", M("Raven heavy").Recommend);
            Eq("recommend: an unrelated build grouped by hand -> family", "family", M("Barge").Recommend);
            Check("dry run counts the Created date changes and the bin", plan.CreatedChanged >= 0 && plan.BinNow != null);
            bool threw = false; try { FamilyMigration.Apply(p, plan, new[] { "No such" }, null, false, DateTime.UtcNow); } catch (ArgumentException) { threw = true; }
            Check("apply: an unknown name stops before anything is written", threw && hashes() == filesBefore);
            var res = FamilyMigration.Apply(p, plan, new[] { "Raven heavy" }, new[] { "Raven twin" }, false, DateTime.UtcNow);
            idx.UpdateSidecars();
            Check("apply: a mandatory snapshot first", h.List().Any(s => s.Blueprint == "Raven heavy" && (s.Trigger ?? "").StartsWith("Before family migration")));
            Check("apply: family choice -> userFamily, the manual copies group cleared", idx.Find("Raven heavy").UserFamily == "Raven" && idx.Find("Raven heavy").FamilyOverride == null);
            Check("apply: copies choice changes nothing", idx.Find("Raven twin").FamilyOverride == "Raven" && idx.Find("Raven twin").UserFamily == null && res.Any(x => x.Contains("stays copies")));
            Check("apply: an undecided one is left alone", idx.Find("Barge").FamilyOverride == "Raven" && idx.Find("Barge").UserFamily == null);
        }
    }
}
