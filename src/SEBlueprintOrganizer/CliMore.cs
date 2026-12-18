using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>Blueprint notes, families, deleted-blueprint snapshots and recipes (check-setup / apply-setup).</summary>
    static partial class Cli
    {
        const string UsageMore = @"
Blueprint notes (bpo-notes.json next to bp.sbc: family, version, canonical, scripts, tags, notes, last push per script, workshop links):
  bpo notes show <blueprint>
  bpo notes set <blueprint> [--family F] [--version V] [--canonical true|false] [--add-tag T] [--remove-tag T]
                     [--scripts FS,MS] [--notes TEXT] [--tested FS=true|false|null]
  bpo notes missing             blueprints whose notes file disappeared (e.g. the game re-saved them)
  bpo notes restore <blueprint>     write it back from the index, else from the newest snapshot
  bpo notes forget <blueprint>      stop offering to restore it

Families (versions of the same blueprint; from the notes file, else names: Ship_2, Ship (3), Ship - Copy, Ship v2):
  bpo family list [--name TEXT] [--multi]
  bpo family show <family>
  bpo family canonical <blueprint>      mark it canonical (clears the others in its family)
  bpo family tag <family> --add-tag T | --remove-tag T
  bpo family merge <blueprint> [<blueprint>...] --into <group> [--dry-run]    mark them as copies of one group by hand (notes file familyOverride; a snapshot first)
  bpo family unmerge <blueprint> [<blueprint>...] [--dry-run]                 back to the automatic copies group
  bpo family suggest [--name TEXT] [--dismiss N]   Possible copies (read only): rows, Select all count, family candidates; --dismiss N stops suggesting group N
v13 user-made FAMILIES (related but different builds; members are never offered as near / possible copies; exact and _1 / (2) copies still are):
  bpo family add <blueprint> [<blueprint>...] --to <family> [--dry-run]     add to a family (notes file userFamily; a snapshot first)
  bpo family remove <blueprint> [<blueprint>...] [--dry-run]                take out of its family
  bpo family candidates <blueprint>     the families it could join, best first (best-matching member; then more builds, then newest), and its one-click family
  bpo family propose [--name TEXT]      Suggested families (read only): blueprints in no family that share a name, as families to create
  bpo family plan [--name TEXT] [--guided]   Guided cleanup plan (read only): one family per root, keepers, possible duplicates and grid-id matches. --guided prints the six steps. Writes nothing
  bpo family rules                      the Family rules lists in use (words to ignore, words that split, names kept together)
  bpo family migrate-declines [--dry-run]  move declined suggestions kept in settings.json (first v17 builds) into the notes files
  bpo family migrate [--as-family B[,B]] [--as-copies B[,B]] [--bin] [--apply]
                                   without --apply: a read-only dry run (copies groups, Select all counts, the manual merges with a
                                   recommendation, Created date changes, the recycle bin). --apply writes only the named choices
                                   (snapshot first); --bin moves old delete snapshots into the recycle bin (30 days from now).
  bpo family keep-newest <family> [--yes]
  bpo family keep <family> --keep NAME[,NAME] [--yes]
  bpo family delete-older <family> --before 2026-11-01 | --older-than 30d [--yes]
                                   without --yes only the plan is printed (exit 2). Each deleted folder is snapshotted to
                                   Blueprints\.history first (per-family retention, like every other write).
                                   Canonical blueprints and ones another notes file names as its source are never deleted.
  bpo deleted list | restore <name>   killed blueprints (recycle bin) and older delete snapshots in .history
  bpo bin list | purge | restore <name|id>   v13 recycle bin (Blueprints\.history\.bin): kills are kept 30 days; expired ones are
                                   purged when the app starts and by purge (logged)

Recipes (recipe.json next to a project's blueprint-organizer.json):
  bpo check-setup <blueprint> [--code FS] [--setup DockShip]
                                   read-only: what the test needs and what is there (exit 0 ok, 2 something required missing)
  bpo apply-setup <blueprint> [--code ..] [--setup ..] [--tag FS=#3[,MS=#1]] [--replace-customdata] [--dry-run]
                                   writes PB tags, the Custom Data sections the scripts own, and the notes file.
                                   Never creates blocks. One snapshot first; checked again afterwards.
";

        static readonly string[] MoreValueFlags = { "--notes", "--family", "--version", "--canonical", "--add-tag", "--remove-tag", "--scripts", "--tested", "--before", "--older-than", "--tag", "--keep", "--into", "--dismiss", "--to", "--as-family", "--as-copies" };
        static readonly string[] RepeatFlags = { "--pick", "--tag", "--tested", "--keep", "--as-family", "--as-copies" };

        static int MoreCommand(string cmd, Pusher p, Args a, out bool handled)
        {
            handled = true;
            switch (cmd)
            {
                case "notes": return NotesCmd(p, a);
                case "family": case "families": return FamilyCmd(p, a);
                case "deleted": return DeletedCmd(p, a);
                case "bin": return BinCmd(p, a);
                case "check-setup": case "check": return CheckSetupCmd(p, a, false);
                case "apply-setup": case "apply": return CheckSetupCmd(p, a, true);
            }
            handled = false;
            return 0;
        }

        static List<string> CommaList(string v)
        {
            return (v ?? "").Split(new[] { ',', ';', '+', ' ' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        }

        // ---------------- blueprint notes ----------------

        static BlueprintIndex FreshIndex(Pusher p, Args a)
        {
            var idx = OpenIndex(p);
            if (!a.Has("--no-refresh") || idx.Entries.Count == 0) idx.Refresh();
            return idx;
        }

        static void PrintNotes(Sidecar sc)
        {
            Console.WriteLine("    family:    " + sc.Family);
            Console.WriteLine("    version:   " + sc.Version);
            Console.WriteLine("    canonical: " + (sc.Canonical ? "yes ★" : "no"));
            Console.WriteLine("    scripts:   " + string.Join(", ", sc.Scripts));
            Console.WriteLine("    tags:      " + string.Join(", ", sc.Tags));
            if (!string.IsNullOrEmpty(sc.Source)) Console.WriteLine("    source:    " + sc.Source);
            if (!string.IsNullOrEmpty(sc.Created)) Console.WriteLine("    created:   " + sc.Created);
            if (!string.IsNullOrEmpty(sc.Notes)) Console.WriteLine("    notes:     " + sc.Notes.Replace("\n", "\n               "));
            foreach (var kv in sc.LastPushed.OrderBy(k => k.Key))
            {
                var t = kv.Value.PushedAtLocal;
                Console.WriteLine("    pushed " + kv.Key.PadRight(4) + " " + kv.Value.Sha + " " + kv.Value.Branch + (kv.Value.Dirty ? " +dirty" : "") + "  at " + (t.HasValue ? t.Value.ToString("yyyy-MM-dd HH:mm") : kv.Value.PushedAt) + "  tested: " + kv.Value.TestedText);
            }
        }

        static bool? ParseTri(string v)
        {
            switch ((v ?? "").Trim().ToLowerInvariant())
            {
                case "true": case "yes": case "1": case "ok": case "pass": return true;
                case "false": case "no": case "0": case "fail": return false;
                case "null": case "": case "unknown": case "-": return null;
            }
            throw new ArgumentException("'" + v + "' is not true, false or null");
        }

        static int NotesCmd(Pusher p, Args a)
        {
            var sub = a.Pos.Count > 0 ? a.Pos[0].ToLowerInvariant() : "";
            switch (sub)
            {
                case "show":
                    {
                        if (a.Pos.Count < 2) { Console.Error.WriteLine("Usage: bpo notes show <blueprint>"); return 1; }
                        var dir = p.ResolveBlueprintDir(a.Pos[1]);
                        var sc = Sidecar.Load(dir);
                        Console.WriteLine(Path.GetFileName(dir) + (sc == null ? ": no " + Sidecar.FileName + " (family guessed from the name: " + FamilyName.Guess(Path.GetFileName(dir)) + ")" : ""));
                        if (sc != null) PrintNotes(sc);
                        return 0;
                    }
                case "set":
                    {
                        if (a.Pos.Count < 2) { Console.Error.WriteLine("Usage: bpo notes set <blueprint> [--family F] [--canonical true|false] [--add-tag T] ..."); return 1; }
                        var dir = p.ResolveBlueprintDir(a.Pos[1]);
                        var sc = Sidecar.Load(dir) ?? Sidecar.New(Path.GetFileName(dir), null, null, null);
                        if (a.Get("--family") != null) sc.Family = a.Get("--family").Trim();
                        if (a.Get("--version") != null) sc.Version = a.Get("--version").Trim();
                        if (a.Get("--notes") != null) sc.Notes = a.Get("--notes");
                        if (a.Get("--scripts") != null) sc.Scripts = CommaList(a.Get("--scripts")).Select(x => x.ToUpperInvariant()).ToList();
                        foreach (var t in CommaList(a.Get("--add-tag"))) sc.AddTag(t);
                        foreach (var t in CommaList(a.Get("--remove-tag"))) sc.RemoveTag(t);
                        foreach (var t in CommaList(a.Get("--tested")))
                        {
                            var kv = t.Split('=');
                            if (kv.Length != 2) { Console.Error.WriteLine("--tested CODE=true|false|null"); return 1; }
                            LastPush lp;
                            if (!sc.LastPushed.TryGetValue(kv[0].Trim(), out lp)) { Console.Error.WriteLine("No push of " + kv[0].Trim().ToUpperInvariant() + " recorded in this notes file yet."); return 1; }
                            lp.Tested = ParseTri(kv[1]);
                        }
                                                if (a.Get("--canonical") != null)
                        {
                            var want = ParseTri(a.Get("--canonical")) == true;
                            if (want)
                            {
                                p.SaveSidecar(dir, sc);
                                var idx = FreshIndex(p, a);
                                foreach (var c in p.SetCanonical(idx, dir)) Console.WriteLine("  " + c);
                                idx.UpdateSidecars();
                                sc = Sidecar.Load(dir);
                            }
                            else sc.Canonical = false;
                        }
                        p.SaveSidecar(dir, sc);
                        Console.WriteLine("Saved " + Sidecar.PathIn(dir));
                        PrintNotes(sc);
                        return 0;
                    }
                case "missing":
                    {
                        var idx = FreshIndex(p, a);
                        var list = idx.Entries.Where(e => e.SidecarMissing).ToList();
                        if (list.Count == 0) { Console.WriteLine("No missing notes files."); return 0; }
                        foreach (var e in list) Console.WriteLine(e.Name + "   last seen " + new DateTime(e.SidecarTicks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm") + "   (bpo notes restore \"" + e.Name + "\")");
                        return 0;
                    }
                case "restore":
                    {
                        if (a.Pos.Count < 2) { Console.Error.WriteLine("Usage: bpo notes restore <blueprint>"); return 1; }
                        var idx = OpenIndex(p);
                        string from;
                        var path = p.RestoreSidecar(idx, a.Pos[1], out from);
                        Console.WriteLine("Restored " + path + " from " + from);
                        idx.UpdateSidecars();
                        return 0;
                    }
                case "forget":
                    {
                        if (a.Pos.Count < 2) { Console.Error.WriteLine("Usage: bpo notes forget <blueprint>"); return 1; }
                        var idx = OpenIndex(p);
                        idx.ForgetSidecar(p.ResolveBlueprintDir(a.Pos[1]));
                        Console.WriteLine("Forgot the missing notes file of " + a.Pos[1] + ".");
                        return 0;
                    }
                default: Console.Error.WriteLine("Usage: bpo notes show|set|missing|restore|forget ..."); return 1;
            }
        }

        // ---------------- families ----------------

        static void PrintFamily(FamilyInfo f, IEnumerable<BpEntry> all)
        {
            Console.WriteLine(f.Name + "   (" + Plural.N(f.Members.Count, "version") + ", " + BlueprintIndex.FormatBytes(f.Bytes) + ")");
            var allList = all.ToList();
            foreach (var m in f.Members)
            {
                var why = Families.ProtectReason(m, allList);
                Console.WriteLine(string.Format("  {0} {1,-44} {2,-16} {3,9}  {4}{5}{6}", m.Canonical ? "★" : " ", m.Name.Length > 44 ? m.Name.Substring(0, 43) + "…" : m.Name,
                    m.Changed.ToString("yyyy-MM-dd HH:mm"), BlueprintIndex.FormatBytes(m.FolderBytes),
                    m.HasSidecar ? "notes file" + (m.Version != null ? " " + m.Version : "") : m.SidecarMissing ? "Notes file missing" : "name guess",
                    m.Tags.Count > 0 ? "  tags " + m.TagsText : "", why != null && !m.Canonical ? "  (kept: " + why + ")" : ""));
            }
        }

        static void PrintPlan(DeletePlan plan)
        {
            foreach (var d in plan.Delete) Console.WriteLine("  delete  " + d.Name + "   " + d.Changed.ToString("yyyy-MM-dd HH:mm") + "   " + BlueprintIndex.FormatBytes(d.FolderBytes));
            foreach (var k in plan.Keep) Console.WriteLine("  keep    " + k.Name);
            foreach (var pr in plan.Protected) Console.WriteLine("          " + pr.Key.Name + " is kept: " + pr.Value);
            Console.WriteLine(plan.Summary);
        }

        /// <summary>v18: the guided-cleanup plan. Read only: no family, no notes file and no blueprint is written.</summary>
        static int FamilyPlan(BlueprintIndex idx, Pusher p, Args a)
        {
            FillPlanCores(idx);
            if (a.Has("--guided")) return GuidedPlan(idx, p, a);
            var plan = RootFamilies.Build(idx.Entries, RootRules.From(p.S));
            var q = a.Get("--name");
            var fams = plan.Families.Where(f => f.Suggested && PlanMatch(f, q)).ToList();
            int k = 0;
            foreach (var f in fams)
            {
                k++;
                var head = "#" + k + "  family \"" + f.Name + "\"   root " + f.Root + "   round " + f.Round + "   " + Plural.N(f.Count, "blueprint");
                if (f.Wide) head += "   wide";
                if (!string.IsNullOrEmpty(f.Existing)) head += "   offered to \"" + f.Existing + "\"";
                if (!string.IsNullOrEmpty(f.Note)) head += "   ! " + f.Note;
                Console.WriteLine(head);
                foreach (var row in f.Rows.Concat(f.AlsoRows)) Console.WriteLine("    " + PlanLine(row));
            }
            Console.WriteLine(Plural.N(fams.Count, "family", "families") + ". Read only: nothing was written.");
            PrintJoins(plan.Merges, q);
            PrintIdLines("Same build: ", plan.IdGroups.Where(g => g.SameBuild && IdHit(g, q)));
            PrintIdLines("Docked grid: ", plan.IdGroups.Where(g => !g.SameBuild && IdHit(g, q)));
            return 0;
        }

        /// <summary>v18 S: the six-step preview. The name filter is applied after the plan is built. Settings and blueprints are not written.</summary>
        static int GuidedPlan(BlueprintIndex idx, Pusher p, Args a)
        {
            var flow = GuidedCleanup.Build(idx.Entries, null, new GuidedOptions { Rules = RootRules.From(p.S), Name = a.Get("--name") });
            Console.WriteLine(GuidedCleanup.Format(flow));
            Console.WriteLine("Read only: nothing was written.");
            return 0;
        }

        static void FillPlanCores(BlueprintIndex idx)
        {
            foreach (var e in idx.Entries)
            {
                if (e == null || e.Error != null || e.CoreIdsV == CoreGrids.Version || string.IsNullOrEmpty(e.Path)) continue;
                var read = BlueprintIndex.Parse(e.Path);
                if (read.Error != null) continue;
                e.CoreGridIds = read.CoreGridIds; e.LooseGridIds = read.LooseGridIds; e.MainGridId = read.MainGridId; e.CoreBlocks = read.CoreBlocks; e.CoreIdsV = read.CoreIdsV;
            }
        }

        static bool PlanMatch(RootFamily f, string q)
        {
            if (string.IsNullOrEmpty(q)) return true;
            if (f.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || f.Root.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (!string.IsNullOrEmpty(f.Existing) && f.Existing.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            // Primary rows only. A secondary "also in this family" row must not pull that other family in
            // (Mini Rover also contains the root rover, and --name "Mini Rover" is not the Rover family).
            return f.Rows.Any(r => r.E != null && ((r.E.Name ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || (r.E.RelPath ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0));
        }

        static bool IdHit(RootIdGroup g, string q)
        {
            if (string.IsNullOrEmpty(q)) return true;
            return g.Members.Any(e => e != null && ((e.Name ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || (e.RelPath ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0));
        }

        static void PrintJoins(IEnumerable<RootMerge> merges, string q)
        {
            if (merges == null) return;
            foreach (var m in merges)
            {
                if (m == null || m.Lone == null) continue;
                if (!string.IsNullOrEmpty(q) && !JoinHit(m, q)) continue;
                Console.WriteLine("Join? " + m.Lone.Name + " -> " + m.Family + " (" + m.Note + ")");
            }
        }

        static bool JoinHit(RootMerge m, string q)
        {
            if ((m.Lone.Name ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if ((m.Lone.RelPath ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if ((m.Family ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if ((m.Root ?? "").IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        static void PrintIdLines(string label, IEnumerable<RootIdGroup> groups)
        {
            var list = groups.ToList();
            if (list.Count == 0) { Console.WriteLine(label + "none"); return; }
            foreach (var g in list)
            {
                var names = g.Members.Where(e => e != null).Select(e => string.IsNullOrEmpty(e.RelPath) ? e.Name : e.RelPath).OrderBy(s => s, StringComparer.OrdinalIgnoreCase).ToArray();
                Console.WriteLine(label + string.Join(", ", names));
            }
        }

        static string PlanLine(RootRow row)
        {
            var e = row.E;
            var rel = e == null ? "?" : (string.IsNullOrEmpty(e.RelPath) ? e.Name : e.RelPath);
            var variant = string.IsNullOrEmpty(row.Variant) ? "plain" : row.Variant;
            var s = (row.Selected ? "[x] " : "[ ] ") + rel + "   " + variant + "   " + row.Status + "   " + row.Reason;
            if (!string.IsNullOrEmpty(row.Flag)) s += "   ! " + row.Flag;
            if (!string.IsNullOrEmpty(row.Also)) s += "   " + row.Also;
            if (!string.IsNullOrEmpty(row.IdNote)) s += "   id: " + row.IdNote;
            return s;
        }

        static int FamilyCmd(Pusher p, Args a)
        {
            var sub = a.Pos.Count > 0 ? a.Pos[0].ToLowerInvariant() : "list";
            FamilyRules.Current = FamilyRules.From(p.S);   // v17 C: the Family rules lists from settings.json
            if (sub == "rules")
            {
                var fr = FamilyRules.Current;
                Console.WriteLine("Words to ignore:     " + string.Join(", ", fr.Ignore) + (p.S.FamilyIgnoreWords == null ? "   (defaults)" : ""));
                Console.WriteLine("Words that split:    " + string.Join(", ", fr.Split) + (p.S.FamilySplitWords == null ? "   (defaults)" : ""));
                Console.WriteLine("Names kept together: " + (fr.KeepTogether.Count == 0 ? "(none)" : string.Join("; ", fr.KeepTogether)) + (p.S.FamilyKeepTogether == null ? "   (defaults)" : ""));
                FamilyNames.Stem("x", fr);
                foreach (var rf in fr.Refused) Console.WriteLine("  refused (the names differ in a word that splits): " + rf);
                Console.WriteLine("Change them in the window (Duplicates tab > Family rules…) or in settings.json (FamilyIgnoreWords, FamilySplitWords, FamilyKeepTogether). Families are never changed by them.");
                return 0;
            }
            var idx = FreshIndex(p, a);
            var fams = Families.Build(idx.Entries);
            KeptContext kept = null; bool keptDone = false;
            Func<KeptContext> ctx = () => { if (!keptDone) { keptDone = true; try { kept = KeptContext.For(idx.Entries); } catch (Exception ex) { Log.Warn("Kept versions: " + ex.Message); } } return kept; };
            Func<FamilyInfo> fam = () =>
            {
                if (a.Pos.Count < 2) throw new ArgumentException("Which family? (bpo family list)");
                var f = fams.FirstOrDefault(x => string.Equals(x.Name, a.Pos[1], StringComparison.OrdinalIgnoreCase));
                if (f == null)
                {
                    var e = idx.Find(a.Pos[1]);
                    if (e != null) f = fams.FirstOrDefault(x => string.Equals(x.Name, e.Family, StringComparison.OrdinalIgnoreCase));
                }
                if (f == null) throw new ArgumentException("No family or blueprint '" + a.Pos[1] + "'");
                return f;
            };
            switch (sub)
            {
                case "list":
                    {
                        var list = fams.Where(f => a.Get("--name") == null || f.Name.IndexOf(a.Get("--name"), StringComparison.OrdinalIgnoreCase) >= 0)
                                       .Where(f => !a.Has("--multi") || f.Members.Count > 1).ToList();
                        Console.WriteLine(string.Format("{0,-40} {1,8} {2,10}  {3,-16}  {4}", "Family", "Versions", "Size", "Newest", "Canonical"));
                        var lc = list.Count > 0 ? ctx() : null;   // v12d: "Newest" skips a newer "Part of" part
                        foreach (var f in list)
                            Console.WriteLine(string.Format("{0,-40} {1,8} {2,10}  {3,-16}  {4}", f.Name.Length > 40 ? f.Name.Substring(0, 39) + "…" : f.Name, f.Members.Count, BlueprintIndex.FormatBytes(f.Bytes),
                                f.NewestFull(lc).Changed.ToString("yyyy-MM-dd HH:mm"), f.Canonical != null ? "★ " + f.Canonical.Name : ""));
                        Console.WriteLine(list.Count + " families (" + list.Sum(f => f.Members.Count) + " blueprints)");
                        return 0;
                    }
                case "show": PrintFamily(fam(), idx.Entries); return 0;
                case "merge": case "unmerge":
                    {
                        var into = a.Get("--into");
                        var names = a.Pos.Skip(1).ToList();
                        if (names.Count == 0 || (sub == "merge" && string.IsNullOrWhiteSpace(into))) { Console.Error.WriteLine(sub == "merge" ? "Usage: bpo family merge <blueprint> [<blueprint>...] --into <family> [--dry-run]" : "Usage: bpo family unmerge <blueprint> [<blueprint>...] [--dry-run]"); return 1; }
                        var dirs = names.Select(n => FindBp(p, idx, n)).ToList();
                        foreach (var d in dirs)
                        {
                            var e = idx.Find(d);
                            Console.WriteLine("  " + (e == null ? d : e.RelPath) + "   now in family \"" + (e == null ? "?" : e.Family) + "\"" + (e != null && e.FamilyOverride != null ? " (by hand)" : "") + (sub == "merge" ? "  ->  \"" + into.Trim() + "\"" : "  ->  automatic family" + (e != null && e.AutoFamily != null ? " \"" + e.AutoFamily + "\"" : "")));
                        }
                        if (a.Has("--dry-run")) { Console.WriteLine("PREVIEW: nothing written."); return 0; }
                        WireHistory(p.History, idx);
                        var changed = sub == "merge" ? p.MergeIntoFamily(idx, dirs, into) : p.UnmergeFamily(idx, dirs);
                        idx.UpdateSidecars();
                        foreach (var c in changed) Console.WriteLine("  " + c);
                        Console.WriteLine(changed.Count == 0 ? "Nothing to change." : Plural.N(changed.Count, "blueprint") + " changed (each snapshotted first); undo with: bpo family " + (sub == "merge" ? "unmerge" : "merge") + " ...");
                        return 0;
                    }
                case "suggest":
                    {
                        var ctxS = KeptContext.For(idx.Entries);
                        var sugg = FamilySuggest.Find(ctxS).Where(s => a.Get("--name") == null || s.Families.Any(f => f.Name.IndexOf(a.Get("--name"), StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
                        if (a.Get("--dismiss") != null)
                        {
                            int n;
                            if (!int.TryParse(a.Get("--dismiss"), out n) || n < 1 || n > sugg.Count) { Console.Error.WriteLine("--dismiss: give a group number from the list (1.." + sugg.Count + ")"); return 1; }
                            WireHistory(p.History, idx);
                            var w = p.DismissSuggestion(idx, sugg[n - 1].Reps);
                            idx.UpdateSidecars();
                            Console.WriteLine("Group " + n + " (" + sugg[n - 1].SuggestedName + ") dismissed; " + Plural.N(w, "notes file") + " written.");
                            return 0;
                        }
                        int k = 0;
                        var groups = PossibleCopies.Build(sugg, idx.Entries, ctxS);
                        foreach (var s in sugg)
                        {
                            k++;
                            Console.WriteLine("#" + k + "  Possible copies \"" + s.SuggestedName + "\"   " + Plural.N(s.Families.Count, "group") + ", " + Plural.N(s.Members.Count, "blueprint") + ", every pair of groups at least " + Math.Round(s.MinOverlap * 100) + " % alike in block types");
                            foreach (var f in s.Families)
                                Console.WriteLine("      " + string.Format("{0,-40} {1,2} version(s)  newest full: {2}  ({3} %)", f.Name.Length > 40 ? f.Name.Substring(0, 39) + "…" : f.Name, f.Members.Count, f.NewestFull.Name, Math.Round(FamilySuggest.Overlap(s.Reps[0], f.NewestFull) * 100)));
                            var g = groups.FirstOrDefault(x => ReferenceEquals(x.S, s));
                            if (g == null) { Console.WriteLine("      (nothing left to decide: kept separate or all in one family)"); continue; }
                            foreach (var r in g.Rows)
                                Console.WriteLine("      " + (r.CanSelect ? "[ ] " : "    ") + r.E.RelPath + "   " + r.Why + "   add to: " + r.DefaultChoice);
                        }
                        Console.WriteLine(sugg.Count + " possible copies groups (" + sugg.Sum(s => s.Families.Count) + " copies groups, " + sugg.Sum(s => s.Members.Count) + " blueprints); Select all would select " + PossibleCopies.AllSelectable(groups).Count + ". Nothing is killed or added unless you say so: bpo family add <blueprint>... --to <family>");
                        return 0;
                    }
                case "add": case "remove":
                    {
                        var names = a.Pos.Skip(1).ToList();
                        var to = a.Get("--to");
                        if (names.Count == 0 || (sub == "add" && string.IsNullOrWhiteSpace(to))) { Console.Error.WriteLine(sub == "add" ? "Usage: bpo family add <blueprint> [<blueprint>...] --to <family> [--dry-run]" : "Usage: bpo family remove <blueprint> [<blueprint>...] [--dry-run]"); return 1; }
                        var dirs = names.Select(n => FindBp(p, idx, n)).ToList();
                        foreach (var d in dirs) { var e = idx.Find(d); Console.WriteLine("  " + (e == null ? d : e.RelPath) + "   family: " + (e == null || e.UserFamily == null ? "(none)" : "\"" + e.UserFamily + "\"") + (sub == "add" ? "  ->  \"" + to.Trim() + "\"" : "  ->  (none)")); }
                        if (a.Has("--dry-run")) { Console.WriteLine("PREVIEW: nothing written."); return 0; }
                        WireHistory(p.History, idx);
                        var changed = sub == "add" ? p.AddToFamily(idx, dirs, to) : p.RemoveFromFamily(idx, dirs);
                        idx.UpdateSidecars();
                        foreach (var c in changed) Console.WriteLine("  " + c);
                        Console.WriteLine(changed.Count == 0 ? "Nothing to change." : Plural.N(changed.Count, "blueprint") + " changed (each snapshotted first).");
                        return 0;
                    }
                case "migrate-declines":
                    {
                        // v17 D: the declines the first v17 builds kept in settings.json -> the blueprints' notes files (the window does this by itself after a scan)
                        var had = p.S.FamilySuggestDeclined == null ? 0 : p.S.FamilySuggestDeclined.Count;
                        if (had == 0) { Console.WriteLine("Nothing to move: settings.json lists no declined family suggestions."); return 0; }
                        if (a.Has("--dry-run")) { Console.WriteLine("PREVIEW: " + Plural.N(had, "declined blueprint") + " in settings.json would move into the notes files; nothing written."); return 0; }
                        WireHistory(p.History, idx);
                        int dropped;
                        var n = p.MigrateFamilyDeclines(idx, p.S, out dropped);
                        try { p.S.Save(); } catch (Exception ex) { Log.Warn("Could not save settings.json: " + ex.Message); }
                        idx.UpdateSidecars();
                        Console.WriteLine(Plural.N(n, "notes file") + " written (each snapshotted first)" + (dropped > 0 ? ", " + Plural.N(dropped, "folder") + " no longer in the library dropped" : "") + "; settings.json lists no declined suggestions any more.");
                        return 0;
                    }
                case "plan": return FamilyPlan(idx, p, a);
                case "propose":
                    {
                        // v17: read only: the Suggested families the window would show (Create selected in the window is what creates them)
                        var q = a.Get("--name");
                        var props = FamilyProposals.Build(idx.Entries, p.S.FamilySuggestDeclined)
                            .Where(x => q == null || x.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 || x.Members.Any(m => m.E.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0)).ToList();
                        int k = 0;
                        foreach (var x in props)
                        {
                            k++;
                            Console.WriteLine("#" + k + "  " + (x.Existing != null ? "add to family \"" + x.Existing + "\"" : "new family \"" + x.Name + "\"") + "   " + Plural.N(x.Members.Count, "blueprint") +
                                (x.Selected ? "" : "   (starts unselected)") + (x.Warning != null ? "   ! " + x.Warning : ""));
                            foreach (var m in x.Members)
                                Console.WriteLine("      " + (x.Selected && m.Selected ? "[x] " : "[ ] ") + m.E.RelPath + "   " + (string.IsNullOrEmpty(m.E.GridSize) ? "?" : m.E.GridSize) + " " + (GridKind.IsStation(m.E) == true ? "station" : "ship") + ", " + m.E.Blocks.ToString("N0") + " blocks");
                        }
                        var inFam = idx.Entries.Count(e => e != null && !string.IsNullOrWhiteSpace(e.UserFamily));
                        var dec = idx.Entries.Count(e => e != null && e.NoFamilySuggestion) + (p.S.FamilySuggestDeclined == null ? 0 : p.S.FamilySuggestDeclined.Count);   // v17 D: notes files (+ old settings.json ones not moved yet)
                        Console.WriteLine(props.Count + " suggested families (" + props.Count(x => x.Existing == null) + " new, " + props.Count(x => x.Existing != null) + " for an existing family; " +
                            Plural.N(props.Sum(x => x.Members.Count), "blueprint") + "); " + Plural.N(inFam, "blueprint") + " already in a family, " + dec + " declined. Read only: nothing was created.");
                        return 0;
                    }
                case "candidates":
                    {
                        if (a.Pos.Count < 2) { Console.Error.WriteLine("Usage: bpo family candidates <blueprint>"); return 1; }
                        var e = idx.Find(FindBp(p, idx, a.Pos[1]));
                        var cands = UserFamilies.Candidates(e, UserFamilies.Build(idx.Entries));
                        Console.WriteLine(e.RelPath + (e.UserFamily != null ? "   (in family \"" + e.UserFamily + "\")" : ""));
                        foreach (var c in cands) Console.WriteLine("  " + c.Label + "   " + Plural.N(c.Family.Members.Count, "build") + ", best match " + c.BestMember.Name);
                        {
                            var ufs = UserFamilies.Build(idx.Entries);
                            var one = FamilyProposals.OneClick(e, ufs, p.S.FamilySuggestDeclined);
                            var mc = FamilyProposals.Matching(e, ufs).Count;
                            Console.WriteLine(one != null ? "One-click: Add to " + one.Name : mc > 1 ? "The name matches " + mc + " families: no one-click; Add to family… lists them first" : "No one-click: " + (mc == 0 ? "the name matches no family" : "in a family already or not suggested again"));
                        }
                        Console.WriteLine(cands.Count == 0 ? "No family matches (the dropdown offers New family… and Keep separate)." : Plural.N(cands.Count, "candidate family", "candidate families") + "; the first one is the dropdown default.");
                        return 0;
                    }
                case "migrate":
                    {
                        Func<string, List<string>> names = f => (a.Get(f) ?? "").Split(new[] { ',', '|' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                        var plan = FamilyMigration.Plan(idx.Entries, p.History, DateTime.UtcNow);
                        PrintMigration(plan);
                        var asF = names("--as-family"); var asC = names("--as-copies");
                        if (!a.Has("--apply")) { Console.WriteLine("DRY RUN: nothing written." + (asF.Count + asC.Count > 0 || a.Has("--bin") ? " Add --apply to write the choices given." : "")); return 0; }
                        if (asF.Count + asC.Count == 0 && !a.Has("--bin")) { Console.WriteLine("Nothing chosen: give --as-family / --as-copies (and/or --bin). Nothing written."); return 0; }
                        WireHistory(p.History, idx);
                        var res = FamilyMigration.Apply(p, plan, asF, asC, a.Has("--bin"), DateTime.UtcNow);
                        idx.UpdateSidecars();
                        foreach (var r in res) Console.WriteLine("  " + r);
                        Console.WriteLine("Migration applied: " + Plural.N(res.Count, "change") + ".");
                        return 0;
                    }
                case "canonical":
                    {
                        if (a.Pos.Count < 2) { Console.Error.WriteLine("Usage: bpo family canonical <blueprint>"); return 1; }
                        foreach (var c in p.SetCanonical(idx, a.Pos[1])) Console.WriteLine("  " + c);
                        idx.UpdateSidecars();
                        return 0;
                    }
                case "tag":
                    {
                        var f = fam();
                        if (a.Get("--add-tag") == null && a.Get("--remove-tag") == null) { Console.Error.WriteLine("Usage: bpo family tag <family> --add-tag T | --remove-tag T"); return 1; }
                        var n = p.TagFamily(idx, f.Name, a.Get("--add-tag"), a.Get("--remove-tag"));
                        idx.UpdateSidecars();
                        Console.WriteLine(Plural.N(n, "notes file") + " written in family " + f.Name);
                        return 0;
                    }
                case "keep-newest": case "keep": case "delete-older":
                    {
                        var f = fam();
                        DeletePlan plan;
                        if (sub == "keep-newest") plan = Families.KeepNewest(f, idx.Entries, ctx());
                        else if (sub == "keep")
                        {
                            var keep = CommaList(a.Get("--keep"));
                            if (keep.Count == 0) { Console.Error.WriteLine("Usage: bpo family keep <family> --keep NAME[,NAME]"); return 1; }
                            var unknown = keep.Where(k => !f.Members.Any(m => string.Equals(m.Name, k, StringComparison.OrdinalIgnoreCase))).ToList();
                            if (unknown.Count > 0) { Console.Error.WriteLine("Not in family " + f.Name + ": " + string.Join(", ", unknown)); return 1; }
                            plan = Families.KeepSelected(f, idx.Entries, keep);
                        }
                        else
                        {
                            DateTime cut;
                            if (a.Get("--before") != null) { if (!DateTime.TryParse(a.Get("--before"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out cut)) { Console.Error.WriteLine("--before: use a date like 2026-11-01"); return 1; } }
                            else if (a.Get("--older-than") != null) { if (!ParseSince(a.Get("--older-than"), out cut)) { Console.Error.WriteLine("--older-than: use 30d, 12h or 2w"); return 1; } }
                            else { Console.Error.WriteLine("Usage: bpo family delete-older <family> --before DATE | --older-than 30d"); return 1; }
                            plan = Families.OlderThan(f, idx.Entries, cut, ctx());
                        }
                        PrintPlan(plan);
                        if (plan.Delete.Count == 0) return 0;
                        if (!a.Has("--yes")) { Console.WriteLine("Nothing deleted. Re-run with --yes to delete (each folder is snapshotted to " + p.History.Root + " first)."); return 2; }
                        var stop = new BatchStop();
                        var batch = new BatchResult<BpEntry>();
                        List<DeletedRecord> done;
                        using (CliStop.Watch(stop)) done = p.DeleteBlueprints(plan.Delete, m => Console.WriteLine("  " + m), stop, batch);
                        idx.Refresh();
                        if (batch.Stopped || batch.NotStarted > 0) Console.WriteLine("Delete: " + batch.Summary("deleted"));
                        Console.WriteLine("Deleted " + Plural.N(done.Count, "blueprint") + "; snapshots " + string.Join(", ", done.Select(d => d.SnapshotId)) + ". Undo with: bpo deleted restore <name>");
                        return 0;
                    }
                default: Console.Error.WriteLine("Unknown family command '" + sub + "'. Use list, show, canonical, tag, plan, keep-newest, keep or delete-older."); return 1;
            }
        }

        static int DeletedCmd(Pusher p, Args a)
        {
            var sub = a.Pos.Count > 0 ? a.Pos[0].ToLowerInvariant() : "list";
            switch (sub)
            {
                case "list":
                    {
                        var list = p.DeletedList();
                        if (list.Count == 0) { Console.WriteLine("No deleted blueprints (delete snapshots are kept in " + p.History.Root + ")."); return 0; }
                        foreach (var r in list)
                            Console.WriteLine(string.Format("{0,-44} deleted {1:yyyy-MM-dd HH:mm}  {2,9} -> {3,9}  {4}{5}", r.Name, SafeDeleted(r), BlueprintIndex.FormatBytes(r.Bytes), BlueprintIndex.FormatBytes(r.ZipBytes),
                                "snapshot " + r.SnapshotId, File.Exists(r.Zip) ? (Directory.Exists(r.Path) ? "  (folder exists again)" : "") : "  (ARCHIVE MISSING)"));
                        return 0;
                    }
                case "restore":
                    {
                        if (a.Pos.Count < 2) { Console.Error.WriteLine("Usage: bpo deleted restore <name | snapshot id>"); return 1; }
                        var dest = p.RestoreDeleted(a.Pos[1]);
                        Console.WriteLine("Restored " + dest);
                        return 0;
                    }
                default: Console.Error.WriteLine("Usage: bpo deleted list | restore <name>"); return 1;
            }
        }

        static DateTime SafeDeleted(DateTime? d) { return d.HasValue ? d.Value.ToLocalTime() : DateTime.MinValue; }
        static DateTime SafeDeleted(DeletedRecord r) { try { return r.Deleted.ToLocalTime(); } catch { return DateTime.MinValue; } }

        /// <summary>v13: expired recycle bin entries are purged whenever the app starts (window or command line). Never throws.</summary>
        internal static int PurgeBinOnStart(Pusher p) { try { return PurgeBinOnStart(p.History); } catch (Exception ex) { Log.Warn("Recycle bin purge: " + ex.Message); return 0; } }

        internal static int PurgeBinOnStart(HistoryStore h)
        {
            try { return h == null ? 0 : h.PurgeBin(DateTime.UtcNow).Count; }
            catch (Exception ex) { Log.Warn("Recycle bin purge: " + ex.Message); return 0; }
        }

        static int BinCmd(Pusher p, Args a)
        {
            var sub = a.Pos.Count > 0 ? a.Pos[0].ToLowerInvariant() : "list";
            var h = p.History;
            switch (sub)
            {
                case "list":
                    {
                        var list = h.ListBin();
                        Console.WriteLine("Recycle bin: " + h.BinRoot);
                        foreach (var s in list)
                            Console.WriteLine(string.Format("{0,-44} killed {1:yyyy-MM-dd HH:mm}  expires {2:yyyy-MM-dd}  {3,9}  {4}{5}", s.RelPath ?? s.Blueprint, s.CreatedLocal, SafeDeleted(s.ExpiresUtc), BlueprintIndex.FormatBytes(s.PackedBytes), s.Id,
                                Directory.Exists(LibraryScan.FullPath(p.BlueprintsDir, s.RelPath ?? s.Blueprint)) ? "  (folder exists again)" : ""));
                        Console.WriteLine(Plural.N(list.Count, "killed blueprint") + " in the recycle bin, " + BlueprintIndex.FormatBytes(list.Sum(s => s.PackedBytes)) + "; each one is purged " + HistoryStore.BinDays + " days after the kill.");
                        return 0;
                    }
                case "purge":
                    {
                        var n = h.PurgeBin(DateTime.UtcNow);
                        Console.WriteLine(n.Count == 0 ? "Nothing expired." : Plural.N(n.Count, "expired entry", "expired entries") + " purged (see the log).");
                        return 0;
                    }
                case "restore":
                    {
                        if (a.Pos.Count < 2) { Console.Error.WriteLine("Usage: bpo bin restore <name | id>"); return 1; }
                        Console.WriteLine("Restored " + p.RestoreDeleted(a.Pos[1]));
                        return 0;
                    }
                default: Console.Error.WriteLine("Usage: bpo bin list | purge | restore <name|id>"); return 1;
            }
        }

        static void PrintMigration(MigrationPlan m)
        {
            Console.WriteLine("Family / copies migration (" + Plural.N(m.Blueprints, "blueprint") + ")");
            Console.WriteLine("Copies (Duplicates tab): " + Plural.N(m.CopiesGroups, "group") + ", " + m.ExactRows + " exact, " + m.NearRows + " near, " + m.OlderRows + " older; Select all duplicates + older versions: " + m.DupSelectable + (m.InFamilyRows > 0 ? "; " + m.InFamilyRows + " near rows opted out by a family" : ""));
            Console.WriteLine("Possible copies: " + Plural.N(m.PossibleGroups, "group") + ", " + Plural.N(m.PossibleRows, "row") + "; Select all would select " + m.PossibleSelectable + " (never a group's newest full blueprint, a canonical one, a part or a family member); " + m.PossibleWithCandidates + " rows have a family candidate"
                + (m.SplitSizes.Count > 0 ? "; split by name: " + string.Join(", ", m.SplitSizes) + " related families" : ""));
            Console.WriteLine("Manual merges (familyOverride): " + m.Merges.Count + "   (recommendations only; you choose with --as-family / --as-copies)");
            foreach (var x in m.Merges)
                Console.WriteLine("  " + x.E.RelPath + "   merged into \"" + x.Target + "\"   auto: " + (x.Auto ?? "?") + "   best match: " + (x.BestMember == null ? "-" : x.BestMember.Name + " " + Math.Round(x.BestOverlap * 100) + " %")
                    + (x.SameBuild ? "   same build (exact/near)" : "") + "   -> " + x.Recommend.ToUpperInvariant() + ": " + x.Why);
            Console.WriteLine("Created date (min of folder created, bp.sbc created, bp.sbc modified): " + Plural.N(m.CreatedChanged, "blueprint") + " get an older date");
            foreach (var kv in m.CreatedExamples)
            {
                DateTime folder; try { folder = Directory.GetCreationTime(kv.Key.Path); } catch { folder = kv.Key.Created; }
                Console.WriteLine("  " + kv.Key.RelPath + ": folder created " + folder.ToString("yyyy-MM-dd HH:mm") + " -> Created " + new DateTime(kv.Value, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm"));
            }
            Console.WriteLine("Recycle bin now: " + Plural.N(m.BinNow.Count, "entry", "entries") + "; old delete snapshots that --bin would move in: " + m.LegacyDeletes.Count + " (" + BlueprintIndex.FormatBytes(m.LegacyBytes) + ", " + m.LegacyOlderThanBinDays + " killed more than " + HistoryStore.BinDays + " days ago; they would expire " + HistoryStore.BinDays + " days after the migration)");
        }

        // ---------------- recipes ----------------

        static SetupOptions SetupOpts(Args a, out string error)
        {
            error = null;
            var o = new SetupOptions { Code = a.Get("--code"), Setup = a.Get("--setup"), ReplaceCustomData = a.Has("--replace-customdata") };
            foreach (var t in CommaList(a.Get("--tag")))
            {
                var kv = t.Split('=');
                int i;
                if (kv.Length != 2 || !int.TryParse(kv[1].Trim().TrimStart('#'), out i)) { error = "--tag CODE=#INDEX (for example --tag MS=#3); see the PB list in check-setup"; return null; }
                List<int> l;
                if (!o.TagPicks.TryGetValue(kv[0].Trim(), out l)) o.TagPicks[kv[0].Trim()] = l = new List<int>();
                l.Add(i);
            }
            return o;
        }

        public static void PrintReport(SetupReport r, TextWriter w)
        {
            w.WriteLine(r.Blueprint + " · " + r.Target + " · setup " + (r.SetupName ?? "?") + (string.IsNullOrEmpty(r.Description) ? "" : " — " + r.Description));
            foreach (var s in r.Sources) w.WriteLine("  recipe: " + s);
            foreach (var pr in r.Problems) w.WriteLine("  recipe problem: " + pr);
            if (r.Error != null) { w.WriteLine("  " + r.Error); return; }
            foreach (var i in r.Items)
                w.WriteLine("  " + (i.Ok && !i.Fixable ? "OK      " : i.Fixable ? "WRITE   " : i.Required ? "MISSING " : "optional") + " " + (i.Code != null ? "[" + i.Code + "] " : "") + i.What + (string.IsNullOrEmpty(i.Found) ? "" : " — " + i.Found) + (string.IsNullOrEmpty(i.Note) ? "" : "   (" + i.Note + ")"));
            if (r.HasWrites)
            {
                w.WriteLine("  Apply setup would write:");
                foreach (var t in r.Tags) w.WriteLine("    tag PB #" + t.PbIndex + " '" + t.PbName + "' with " + t.Tag);
                foreach (var t in r.BlockTags) w.WriteLine("    tag " + t.Tag + " into the " + t.Where + " of " + t.Label);
                foreach (var c in r.CustomData) w.WriteLine("    [" + c.Section + "] in " + c.Label + ": " + (c.Result == IniSections.MergeResult.Added ? "add section" : c.Result == IniSections.MergeResult.KeysAdded ? "add keys " + string.Join(", ", c.Keys) : "replace section"));
                if (r.SidecarChanges) w.WriteLine("    " + Sidecar.FileName + (r.SidecarBefore == null ? " (new)" : "") + ": family " + r.SidecarAfter.Family + ", scripts " + string.Join(", ", r.SidecarAfter.Scripts) + (r.SidecarAfter.Tags.Count > 0 ? ", tags " + string.Join(", ", r.SidecarAfter.Tags) : ""));
            }
            w.WriteLine("  " + (r.RequiredMissing == 0 ? "ready" : Plural.N(r.RequiredMissing, "required item") + " missing (build them in game; Apply setup never creates blocks)") + (r.OptionalMissing > 0 ? ", " + r.OptionalMissing + " optional missing" : ""));
        }

        static int CheckSetupCmd(Pusher p, Args a, bool apply)
        {
            if (a.Pos.Count < 1) { Console.Error.WriteLine("Usage: bpo " + (apply ? "apply-setup" : "check-setup") + " <blueprint> [--code FS] [--setup NAME]"); return 1; }
            string err;
            var o = SetupOpts(a, out err);
            if (o == null) { Console.Error.WriteLine(err); return 1; }
            var dir = p.ResolveBlueprintDir(a.Pos[0]);
            if (!apply)
            {
                var r = SetupChecker.Check(p.S, dir, o);
                PrintReport(r, Console.Out);
                Mem.Release();
                return r.Error != null ? 1 : r.RequiredMissing > 0 ? 2 : 0;
            }
            var ar = p.ApplySetup(dir, o, a.Has("--dry-run"));
            if (ar.DryRun) { PrintReport(ar.Before, Console.Out); Console.WriteLine("Dry run: nothing written."); return ar.Before.Error != null ? 1 : ar.Before.RequiredMissing > 0 ? 2 : 0; }
            if (ar.Wrote.Count > 0) { Console.WriteLine("Wrote:"); foreach (var x in ar.Wrote) Console.WriteLine("  " + x); }
            else if (ar.Error == null) Console.WriteLine("Nothing to write.");
            if (ar.SnapshotId != null) Console.WriteLine("Snapshot: " + ar.SnapshotId);
            if (ar.Error != null) { Console.Error.WriteLine(ar.Error); if (ar.Before != null && ar.Before.Error == null) PrintReport(ar.Before, Console.Out); return 1; }
            Console.WriteLine("After:");
            PrintReport(ar.After, Console.Out);
            return ar.After.RequiredMissing > 0 ? 2 : 0;
        }
    }
}
