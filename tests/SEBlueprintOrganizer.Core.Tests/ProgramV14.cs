using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer.Core.Tests
{
    /// <summary>v14: Update scripts for untagged PBs (content match), live and projected; nested projections stripped first; projected PBs under their script.</summary>
    static partial class Program
    {
        static Project AddProject(AppSettings s, string root, string code, string deployText, string recipe = null)
        {
            var d = Path.Combine(root, "projects", code); Directory.CreateDirectory(d);
            var m = new Manifest { Code = code, Name = code + " script", PbTag = "[" + code + "]", Deploy = code, CustomData = new List<string> { code == "MG" ? "Missile" : code } };
            m.Save(Path.Combine(d, "blueprint-organizer.json"));
            if (recipe != null) File.WriteAllText(Path.Combine(d, "recipe.json"), recipe);
            var dep = Path.Combine(root, "scripts", code, "script.cs"); Directory.CreateDirectory(Path.GetDirectoryName(dep));
            File.WriteAllText(dep, deployText);
            var p = new Project(s, d, m); s.Projects.Add(p);
            return p;
        }

        static void UntaggedUpdateTests()
        {
            Func<string, string> X = t => System.Security.SecurityElement.Escape(t);
            var root = Path.Combine(Tmp, "v14-untagged");
            if (Directory.Exists(root)) Directory.Delete(root, true);
            var h = Store(root);
            var local = h.LocalRoot;
            var s = new AppSettings { BlueprintsDir = local, HistoryDir = Path.Combine(root, "Blueprints", ".history"), IngameScriptsDir = Path.Combine(root, "scripts"), GitExe = "git-not-installed-here" };
            AddProject(s, root, "FS", FakeScript("Fs", i => true));
            AddProject(s, root, "MS", FakeScript("Lamp", i => true));
            AddProject(s, root, "MG", FakeScript("Mg", i => true), "{\"code\":\"MG\",\"setups\":{\"Minimal\":{\"customData\":[{\"section\":\"Missile\",\"text\":\"Speed=100\"}]}}}");
            AddProject(s, root, "TC", FakeScript("Tc", i => true));
            var fsOld = X(FakeScript("Fs", i => i < 30, 2));         // an older FS: likely
            var lamp = X(FakeScript("Lamp", i => true));            // MS: exact
            var mgOld = X(FakeScript("Mg", i => i < 32, 3));         // an older MG: likely
            var mgFar = X(FakeScript("Mg", i => i % 4 == 0, 7) + FakeScript("Other", i => true));   // a far MG: possible at best
            Func<string> shipCopy = () => Grid("Nau", "0", Pb("Flight", 1, fsOld), Pb("Lamp", 2, lamp));
            // Nau: main grid (FS, Lamp, a missile bay projecting the WHOLE ship: Nau copy + the missile, whose copy holds a nested printer) + a live missile subgrid
            var nested = Projector("Inner printer", 9, Grid("Nau", "0", Pb("Flight", 1, fsOld), Pb("Deep missile PB", 3, mgOld)));
            var dir = WriteBp(Path.Combine(local, "Nau"),
                Grid("Nau", "0", Pb("Flight", 1, fsOld), Pb("Lamp", 2, lamp), Projector("Missile bay", 3, shipCopy(), Grid("Missile 1", "0", Pb("Missile PB", 1, mgOld), nested))),
                Grid("Missile 1", "0", Pb("Missile PB", 1, mgOld), Pb("Odd PB", 2, mgFar)));
            Sidecar.New("Nau", null, new[] { "FS", "MG", "MS", "TC" }, null).Save(dir);

            var bp = BlueprintFile.Load(dir);
            Check("PB depth, projector and main grid", bp.Pbs[0].OnMainGrid && bp.Pbs[0].Depth == 0 && bp.Pbs.Any(b => b.Depth == 1 && b.Projector == "Missile bay") && bp.Pbs.Any(b => b.Depth == 2 && b.Projector == "Inner printer") && !bp.Pbs.Last().OnMainGrid, string.Join(";", bp.Pbs.Select(b => b.DisplayName + "/" + b.Depth + "/" + b.Projector + "/" + b.OnMainGrid)));
            Eq("main grid name", "Nau", bp.MainGridName);
            var pbsBefore = bp.Pbs.Count;
            var ns = Projections.StripNested(bp, false);
            Check("nested plan: 1 projection to strip, nothing removed by a plan-only call", ns.Removed == 1 && bp.Pbs.Count == pbsBefore, ns.Text);
            bp.Release();
            var before = File.ReadAllBytes(Path.Combine(dir, "bp.sbc"));

            var up = new ScriptUpdater(s, h);
            var pv = up.Preview(dir, new UpdateOptions());
            Func<string, CodeUpdate> C = c => pv.Codes.FirstOrDefault(x => x.Code == c);
            Check("scripts: FS, MS, MG from content, TC from the notes file", C("FS") != null && C("MS") != null && C("MG") != null && C("TC") != null, string.Join(",", pv.Codes.Select(c => c.Code)));
            Check("preview: writes nothing", File.ReadAllBytes(Path.Combine(dir, "bp.sbc")).SequenceEqual(before));
            Check("preview: will strip the nested projection", pv.NestedStripped == 1 && pv.Message.Contains("will strip 1 nested projection"), pv.Message);
            var all = pv.Codes.SelectMany(c => c.Candidates).ToList();
            Check("a PB inside the nested projection is not listed", all.All(c => c.Name != "Deep missile PB"), string.Join("; ", all));
            var fsLive = C("FS").Candidates.FirstOrDefault(c => !c.Projected);
            var fsCopy = C("FS").Candidates.FirstOrDefault(c => c.Projected);
            Check("FS: the live untagged PB is selected (likely)", fsLive != null && fsLive.Selected && fsLive.Match != null && fsLive.Match.IsLikely && fsLive.Reason.StartsWith("likely"), fsLive == null ? "none" : fsLive.ToString());
            Check("FS: its copy in the whole-ship projection is listed, not selected", fsCopy != null && !fsCopy.Selected && fsCopy.ShipCopy && fsCopy.Where == "in Projector Missile bay", fsCopy == null ? "none" : fsCopy.ToString());
            var ms = C("MS").Candidates;
            Check("MS (Lamp): live exact selected, projected copy not", ms.Any(c => !c.Projected && c.Selected && c.Match.Kind == ScriptMatch.Kind.Exact) && ms.Any(c => c.Projected && !c.Selected), string.Join("; ", ms));
            var mg = C("MG").Candidates;
            var mgLive = mg.FirstOrDefault(c => !c.Projected && c.Name == "Missile PB");
            var mgProj = mg.FirstOrDefault(c => c.Projected && c.Name == "Missile PB");
            var odd = mg.FirstOrDefault(c => c.Name == "Odd PB");
            Check("MG: the live missile PB is selected", mgLive != null && mgLive.Selected, string.Join("; ", mg));
            Check("MG: the projected missile PB (first level) is selected", mgProj != null && mgProj.Selected && mgProj.Projected, string.Join("; ", mg));
            Check("MG: a possible match is listed, not selected, with its %", odd == null || (!odd.Selected && odd.Reason.StartsWith("possible") && odd.Reason.Contains("%")), odd == null ? "no odd" : odd.ToString());
            Check("TC: in the notes file, nothing found: skipped with the reason", C("TC").Status == "Skipped" && C("TC").Message.Contains("no PB runs a version"), C("TC").Message);
            Check("blocks list: the projected PB is labelled in Projector <name>", C("MG").Blocks.Any(b => b == "Missile PB (in Projector Missile bay)"), string.Join(", ", C("MG").Blocks));
            var mgRows = pv.Merge.Where(m => m.Code == "MG").ToList();
            Check("Custom Data rows: the projected PB's rows are under MG, labelled in Projector", mgRows.Any(m => m.Projected && m.Block.EndsWith("in Projector Missile bay") && m.OnPb) && mgRows.Any(m => !m.Projected), string.Join("; ", mgRows.Select(m => m.Block)));

            // options
            var tagOnly = up.Preview(dir, new UpdateOptions { Codes = new List<string> { "FS" }, MatchUntagged = false });
            Check("tagged only: FS skipped (no tag)", tagOnly.Codes[0].Status == "Skipped" && tagOnly.Codes[0].Message.StartsWith("no PB tagged [FS]"), tagOnly.Codes[0].Message);
            var keep = up.Preview(dir, new UpdateOptions { Codes = new List<string> { "MG" }, StripNested = false });
            Check("keep nested: nothing stripped, the deep PB is listed", keep.NestedStripped == 0 && keep.Codes[0].Candidates.Any(c => c.Name == "Deep missile PB"), string.Join("; ", keep.Codes[0].Candidates));
            var picks = new Dictionary<string, List<string>> { { dir, new List<string> { fsCopy.Key } } };
            var pk = up.Preview(dir, new UpdateOptions { Codes = new List<string> { "FS", "MG" }, PbPicks = picks });
            Check("picks replace the defaults: only the FS copy, MG skipped", pk.Codes[0].Candidates.Single(c => c.Selected).Key == fsCopy.Key && pk.Codes[1].Status == "Skipped" && pk.Codes[1].Message.StartsWith("nothing selected"), pk.Codes[1].Message);

            // the update
            var r = up.Update(dir, new UpdateOptions());
            Check("update: done with a snapshot, nested projection stripped", r.Status == "Updated" && r.Snapshot != null && File.Exists(r.Snapshot.ArchivePath) && r.Message.Contains("1 nested projection stripped"), r.ToString());
            bp = BlueprintFile.Load(dir);
            Check("after: no nested projection, the first-level one stays", !Projections.List(bp).Any(x => x.Nested && x.HasProjection) && Projections.List(bp).Any(x => !x.Nested && x.HasProjection));
            var mgText = File.ReadAllText(Path.Combine(root, "scripts", "MG", "script.cs")).Replace("\r\n", "\n");
            var livePb = bp.Pbs.First(b => !b.Projected && b.DisplayName == "Missile PB");
            var projPb = bp.Pbs.First(b => b.Projected && b.DisplayName == "Missile PB");
            var fsCopyAfter = bp.Pbs.First(b => b.Projected && b.DisplayName == "Flight");
            Check("after: MG written to the live and the projected missile PB, names kept (no tag)", livePb.Program.StartsWith("// MG ") && projPb.Program.StartsWith("// MG ") && livePb.Program.Contains("MgHandleWheel39") && !livePb.HasTag("[MG]"));
            Check("after: the FS copy in the whole-ship projection is unchanged", !fsCopyAfter.Program.StartsWith("// FS ") && bp.Pbs.First(b => !b.Projected && b.DisplayName == "Flight").Program.StartsWith("// FS "));
            Check("after: the possible match is unchanged", bp.Pbs.First(b => b.DisplayName == "Odd PB").Program.Contains("OtherHandle") && !bp.Pbs.First(b => b.DisplayName == "Odd PB").Program.StartsWith("// MG"));
            bp.Release();
            Check("snapshot holds the file as it was (restore gives the nested projection back)", h.Restore(r.Snapshot, dir, false) != null && Projections.List(dir).Any(x => x.Nested && x.HasProjection));

            // a tagged ship: its tagged copy in a whole-ship projection is not selected, a drone's tagged PB in a printer is
            var tdir = WriteBp(Path.Combine(local, "Tagged"), Grid("Carrier", "0", Pb("Helm [FS]", 1), Projector("Bay", 2, Grid("Carrier", "0", Pb("Helm [FS]", 1)), Grid("Drone", "0", Pb("Drone [FS]", 1)))));
            var tp = up.Preview(tdir, new UpdateOptions { Codes = new List<string> { "FS" } });
            var tc = tp.Codes[0].Candidates;
            var mdir = WriteBp(Path.Combine(local, "Self printer"), Grid("Missile", "0", Projector("Bay", 2, Grid("Missile", "0", Pb("WHAM [FS]", 1)))));
            var mp = up.Preview(mdir, new UpdateOptions { Codes = new List<string> { "FS" } });
            Check("a missile that prints a copy of itself: FS does not run on its live main grid, so the projected PB stays selected", mp.Codes[0].Status == "Preview" && mp.Codes[0].Candidates.Single().Selected, string.Join("; ", mp.Codes[0].Candidates) + " " + mp.Codes[0].Message);
            Check("tagged: live selected, ship copy listed only, drone PB selected", tc.Any(c => !c.Projected && c.Selected) && tc.Any(c => c.Projected && c.ShipCopy && !c.Selected) && tc.Any(c => c.Name == "Drone [FS]" && c.Selected), string.Join("; ", tc));
        }

        static void PbPickEditTests()
        {
            var ed = new CdEdits();
            var dir = Path.Combine(Tmp, "v14-picks", "A");
            var a = new PbCandidate { Code = "MG", Pb = 4, DefaultSelected = true, Selected = true };
            var b = new PbCandidate { Code = "MG", Pb = 9, DefaultSelected = false, Selected = false };
            var all = new[] { a, b };
            Check("defaults until the user changes something", ed.IsPbSelected(dir, a) && !ed.IsPbSelected(dir, b) && !ed.HasPbPicks(dir) && ed.PbPicksForUpdate(new[] { dir }) == null);
            ed.SelectPb(dir, all, b, true);
            Check("selecting one keeps the others as they were", ed.IsPbSelected(dir, a) && ed.IsPbSelected(dir, b));
            ed.SelectPb(dir, all, a, false);
            var pu = ed.PbPicksForUpdate(new[] { dir });
            Check("for the update: the folder's chosen PBs", pu != null && pu.Values.Single().SequenceEqual(new[] { "MG#9" }), pu == null ? "null" : string.Join(",", pu.Values.Single()));
            ed.Select(dir, false);
            Check("a blueprint left out sends no picks", ed.PbPicksForUpdate(new[] { dir }) == null);
            var row = new CdMergeRow { Section = "Missile", Key = "Speed", Default = "100", Value = "100", Ordinal = 7 };
            ed.Set(dir, row, "120");
            Eq("prune: an edit of a row no longer in the preview goes", 1, ed.Prune(dir, new CdMergeRow[0]));
            Eq("prune: nothing left", 0, ed.Count(dir));
        }
    }
}
