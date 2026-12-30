using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer.Core.Tests
{
    /// <summary>v12d: kept versions (newest FULL blueprint + newest part), snapshot retention across folders, keep-newest / older-than plans.</summary>
    static partial class Program
    {
        static long Days(int d) { return new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(d).Ticks; }

        static void KeptVersionsTests()
        {
            // Daniel's case: the full turret is older, the hinge part (a subgrid of it) was saved later
            var full = PartE("Turret 4 railgun", "Turret 4 railgun", Range(1, 19), new[] { "g-base", "g-mid", "g-top" }, "hf", Days(10), 53);
            var part = PartE("Turret 4 railgun hinge part", "Turret 4 railgun", Range(1, 11), new[] { "g-top" }, "hp", Days(20), 45);
            var old = PartE("Turret 4 railgun_1", "Turret 4 railgun", Range(1, 19), new[] { "g-base", "g-mid", "g-top" }, "hf", Days(2), 53);
            var all = new List<BpEntry> { full, part, old };
            var ctx = KeptContext.For(all);
            var kf = ctx.Family("Turret 4 railgun");
            Check("kept: the family is found", kf != null && kf.Members.Count == 3);
            Check("kept: the hinge part is a part", ctx.IsPart(part) && !ctx.IsPart(full));
            Check("kept: newest full blueprint skips the newer part", kf.NewestFull == full, kf.NewestFull == null ? "" : kf.NewestFull.Name);
            Check("kept: the newest overall is the part", kf.Newest == part && kf.NewestIsPart);
            Eq("kept set = newest full + newest part", "Turret 4 railgun,Turret 4 railgun hinge part", string.Join(",", kf.Kept.Select(e => e.Name).OrderBy(x => x)));
            Check("kept: an older copy is not kept", !kf.IsKept(old));

            // keep-newest: never deletes the full turret, only the older copy
            var fam = Families.Build(all).First();
            Eq("FamilyInfo.NewestFull skips the part", "Turret 4 railgun", fam.NewestFull(ctx).Name);
            var plan = Families.KeepNewest(fam, all, ctx);
            Eq("keep-newest deletes only the older copy", "Turret 4 railgun_1", string.Join(",", plan.Delete.Select(e => e.Name)));
            Check("keep-newest keeps the full turret and says why", plan.Keep.Contains(full) && plan.Protected.Any(p => p.Key == full && p.Value.Contains("newest full")), string.Join(";", plan.Protected.Select(p => p.Key.Name + "=" + p.Value)));
            Check("keep-newest keeps the newest part", plan.Keep.Contains(part));
            // no context given: built from the entries
            var plan2 = Families.KeepNewest(fam, all);
            Check("keep-newest builds its own context", !plan2.Delete.Contains(full) && plan2.Delete.Contains(old));
            // older than: a cutoff after the full turret's date must not select it either
            var cut = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(15).ToLocalTime();
            var op = Families.OlderThan(fam, all, cut, ctx);
            Check("older-than never selects the newest full blueprint", !op.Delete.Contains(full) && op.Delete.Contains(old) && op.Keep.Contains(full), string.Join(",", op.Delete.Select(e => e.Name)));
            Check("older-than says why", op.Protected.Any(p => p.Key == full && p.Value.Contains("newest full")));
            // explicit "keep selected" is the user's own choice and is not overridden
            var ks = Families.KeepSelected(fam, all, new[] { "Turret 4 railgun hinge part" });
            Check("keep-selected stays the user's choice", ks.Delete.Contains(full));

            // when the newest is a full blueprint, nothing changes
            var plain = new List<BpEntry> { PartE("Nau", "Nau", Range(1, 5), new[] { "g" }, "h1", Days(9), 5), PartE("Nau_1", "Nau", Range(1, 5), new[] { "g" }, "h1", Days(1), 5) };
            var pp = Families.KeepNewest(Families.Build(plain).First(), plain, KeptContext.For(plain));
            Eq("plain family: keep-newest as before", "Nau_1", string.Join(",", pp.Delete.Select(e => e.Name)));

            // the Duplicates tab: a newer part never makes the full blueprint an "older version"
            var fams = DupFamilies.Build(all, Duplicates.Find(all));
            var f0 = fams.First();
            Eq("duplicates: the newest version skips the part", "Turret 4 railgun", f0.Newest.Name);

            // docked: a blueprint docked in a bigger build keeps its own family and is never touched
            var baseB = PartE("Big base", "Big base", Range(500, 60), new[] { "bb1", "bb2", "bb3", "bb4" }, "hbb", Days(5), 5000);
            var miner = PartE("Atmo miner", "Atmo miner", Range(500, 12), new[] { "bb3" }, "hm", Days(30), 240);
            var miner0 = PartE("Atmo miner_1", "Atmo miner", Range(500, 12), new[] { "bb3" }, "hm", Days(3), 240);
            var all2 = new List<BpEntry> { baseB, miner, miner0 };
            var c2 = KeptContext.For(all2);
            Check("docked: not a part", !c2.IsPart(miner));
            Eq("docked: keeps its own family", "Atmo miner", c2.FamilyOf(miner));
            var mk = c2.Family("Atmo miner");
            Check("docked: newest full of its family is itself", mk.NewestFull == miner && !mk.NewestIsPart);
            var dp = Families.KeepNewest(Families.Build(all2).First(f => f.Name == "Atmo miner"), all2, c2);
            Eq("docked: keep-newest only drops the older miner", "Atmo miner_1", string.Join(",", dp.Delete.Select(e => e.Name)));
            var bp = Families.KeepNewest(Families.Build(all2).First(f => f.Name == "Big base"), all2, c2);
            Check("docked: the big build is untouched", bp.Delete.Count == 0 && bp.Keep.Contains(baseB));
        }

        static void KeptSnapshotTests()
        {
            var root = Path.Combine(Tmp, "kept-snap");
            var local = Path.Combine(root, "Blueprints", "local");
            var history = Path.Combine(root, "Blueprints", ".history");
            Func<string, string> mk = n => WriteBp(Path.Combine(local, "Ships", n), Grid("g", "0", Block("MyObjectBuilder_CubeBlock", "LargeBlockArmorBlock", 0, 0, 0)));
            var fullDir = mk("Turret 4 railgun"); var partDir = mk("Turret 4 railgun hinge part"); var minerDir = mk("Atmo miner");
            var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(Path.Combine(fullDir, "bp.sbc"), t0);
            File.SetLastWriteTimeUtc(Path.Combine(partDir, "bp.sbc"), t0.AddDays(10));
            File.SetLastWriteTimeUtc(Path.Combine(minerDir, "bp.sbc"), t0.AddDays(11));
            var full = new BpEntry { Name = "Turret 4 railgun", Path = fullDir, SbcTicks = t0.Ticks, Family = "Turret 4 railgun" };
            var part = new BpEntry { Name = "Turret 4 railgun hinge part", Path = partDir, SbcTicks = t0.AddDays(10).Ticks, Family = "Hinge" };   // own family differs: another .history folder
            var miner = new BpEntry { Name = "Atmo miner", Path = minerDir, SbcTicks = t0.AddDays(11).Ticks, Family = "Atmo miner" };
            var place = new Dictionary<string, FamilyPlacement>(StringComparer.OrdinalIgnoreCase)
            {
                { full.Path, new FamilyPlacement { E = full, Family = "Turret 4 railgun", Own = "Turret 4 railgun" } },
                { part.Path, new FamilyPlacement { E = part, Family = "Turret 4 railgun", Own = "Hinge", ByGrid = true } },
                { miner.Path, new FamilyPlacement { E = miner, Family = "Atmo miner", Own = "Atmo miner" } },
            };
            var parts = new Dictionary<string, PartLink>(StringComparer.OrdinalIgnoreCase) { { part.Path, new PartLink { Part = part, Whole = full, ByGrids = true } } };
            var ctx = new KeptContext(new[] { full, part, miner }, place, parts);
            var h = new HistoryStore(history, local, 2, "zip");
            h.FamilyOf = d => { var e = new[] { full, part, miner }.FirstOrDefault(x => string.Equals(x.Path, d, StringComparison.OrdinalIgnoreCase)); return e == null ? null : ctx.FamilyOf(e); };
            h.KeptLookup = n => ctx.Family(n);
            Func<string> kept = () => string.Join(",", h.List("Turret 4 railgun").Select(x => x.Trigger).OrderBy(x => x));
            Action nap = () => System.Threading.Thread.Sleep(25);

            h.Snapshot(minerDir, "miner", "Turret 4 railgun"); nap();   // a live blueprint of another family sits in this folder
            h.Snapshot(fullDir, "f1", null); nap();
            Eq("full turret snapshot goes to the resolved family's folder (the other family's snapshot stays)", "f1,miner", kept());
            var old = h.Snapshot(partDir, "old-own", "Hinge"); nap();   // an older snapshot in the part's own-family folder
            h.Snapshot(partDir, "p1", null); nap();
            Eq("part edited: the full turret's snapshot stays, plus the part's", "f1,miner,p1", kept());
            h.Snapshot(partDir, "p2", null); nap();
            Eq("part edited again: the full turret's latest stays, the part's earlier one goes", "f1,miner,p2", kept());
            Check("the part's snapshot landed in the resolved family's folder, not its own", h.List("Hinge").Count == 1 && h.List("Hinge")[0].Trigger == "old-own");
            h.Snapshot(fullDir, "f2", null); nap();
            Eq("full turret edited: its latest and the newest part's stay, the other family's snapshot is never pruned", "f2,miner,p2", kept());
            Check("the older own-folder snapshot was not touched", h.List("Hinge").Any(x => x.Trigger == "old-own"));
        }
    }
}
