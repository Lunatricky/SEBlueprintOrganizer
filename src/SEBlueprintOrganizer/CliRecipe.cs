using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    static partial class Cli
    {
        static int RecipeCmd(AppSettings s, Args a)
        {
            var sub = a.Pos.Count > 0 ? a.Pos[0].ToLowerInvariant() : "scan";
            if (sub != "scan" && sub != "drift" && sub != "review" && sub != "decide" && sub != "gone" && sub != "accept" && sub != "accept-drift")
            {
                Console.Error.WriteLine("Usage: bpo recipe scan [<code>|--folder DIR] [--dry-run]");
                Console.Error.WriteLine("       bpo recipe drift [<code>]");
                Console.Error.WriteLine("       bpo recipe review [<code>|--folder DIR]");
                Console.Error.WriteLine("       bpo recipe decide [<code>|--folder DIR] --item KEY --required|--optional|--exclude [--type T] [--group G]");
                Console.Error.WriteLine("       bpo recipe gone [<code>|--folder DIR] --item KEY --keep|--remove");
                Console.Error.WriteLine("       bpo recipe accept [<code>|--folder DIR] --item KEY");
                Console.Error.WriteLine("       bpo recipe accept-drift [<code>|--folder DIR]");
                return 1;
            }
            var folderFlag = a.Get("--folder");
            Project p = null;
            string folder = null;
            Manifest manifest = null;
            if (!string.IsNullOrWhiteSpace(folderFlag))
            {
                folder = Path.GetFullPath(AppSettings.Expand(folderFlag));
                var mp = Manifest.FindIn(folder);
                if (mp != null) try { manifest = Manifest.Load(mp); } catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
            }
            else
            {
                string code = a.Pos.Count > 1 ? a.Pos[1] : (a.Pos.Count > 0 && sub != a.Pos[0].ToLowerInvariant() ? a.Pos[0] : null);
                if (a.Pos.Count > 1) code = a.Pos[1];
                else if (s.Projects.Count == 1) code = s.Projects[0].Code;
                if (string.IsNullOrWhiteSpace(code))
                {
                    Console.Error.WriteLine("Pass a project code, or --folder DIR.");
                    return 1;
                }
                p = s.Find(code);
                if (p == null) { Console.Error.WriteLine("'" + code + "' is not a project in the list. Workshop scripts are not scanned."); return 1; }
                folder = p.Folder;
                manifest = p.M;
            }
            if (folder == null || !Directory.Exists(folder)) { Console.Error.WriteLine("Folder not found."); return 1; }

            if (sub == "drift")
            {
                var scan = RecipeScanner.ScanProject(folder, manifest, msg => Console.Error.WriteLine(msg));
                if (scan.Error != null) { Console.Error.WriteLine(scan.Error); return 1; }
                Recipe recipe = null;
                var rp = Path.Combine(folder, Recipe.FileName);
                if (File.Exists(rp)) try { recipe = Recipe.Load(rp); } catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
                if (recipe == null) { Console.WriteLine("No recipe.json. Drift is not checked until a recipe exists."); return 0; }
                System.Collections.Generic.List<string> looseHit, looseMiss, looseExtra, strictHit, strictMiss, strictExtra;
                RecipeApply.Compare(recipe, scan, false, out looseHit, out looseMiss, out looseExtra);
                RecipeApply.Compare(recipe, scan, true, out strictHit, out strictMiss, out strictExtra);
                Console.WriteLine("Loose (type): reproduced " + looseHit.Count + ", missing " + looseMiss.Count + ", extra " + looseExtra.Count);
                Console.WriteLine("Strict (type, tag, tagIn, group): reproduced " + strictHit.Count + ", missing " + strictMiss.Count + ", extra " + strictExtra.Count);
                foreach (var x in strictMiss) Console.WriteLine("  strict missing  " + x);
                foreach (var x in strictExtra) Console.WriteLine("  strict extra    " + x);
                foreach (var x in looseMiss) Console.WriteLine("  loose missing   " + x);
                foreach (var x in scan.Review) Console.WriteLine("  review   " + RecipeApply.Describe(x) + (x.Why != null ? " (" + x.Why + ")" : ""));
                return (strictMiss.Count + strictExtra.Count) > 0 ? 2 : 0;
            }

            if (sub == "review")
            {
                RecipeApply.ApplyFolder(folder, manifest, false, msg => Console.Error.WriteLine(msg));
                var state = RecipeReview.Load(folder, manifest, msg => Console.Error.WriteLine(msg));
                Console.WriteLine((state.Code ?? Path.GetFileName(folder)) + ": " + state.NeedReview + " need review" + (state.Drift ? ", recipe drift" : "") + (state.UserOwned ? ", hand-written recipe" : ""));
                foreach (var row in state.Rows)
                {
                    var flag = row.Uncertain ? "review" : (row.HandDiff ? "diff" : (row.Need ?? ""));
                    Console.WriteLine("  " + flag.PadRight(8) + " " + row.What + "  " + (row.Reason ?? "") + (string.IsNullOrEmpty(row.Where) ? "" : "  @ " + row.Where) + "  key=" + row.Key);
                }
                return state.NeedReview > 0 ? 2 : 0;
            }

            if (sub == "decide" || sub == "gone" || sub == "accept")
            {
                var keys = Items(a);
                if (keys.Count == 0) { Console.Error.WriteLine("Pass --item KEY (repeat for several)."); return 1; }
                bool dry = a.Has("--dry-run");
                string msg;
                if (sub == "decide")
                {
                    string need = a.Has("--required") ? "required" : a.Has("--optional") ? "optional" : a.Has("--exclude") ? "excluded" : null;
                    if (need == null && a.Get("--type") == null && a.Get("--group") == null)
                    {
                        Console.Error.WriteLine("Pass --required, --optional or --exclude, and optionally --type or --group.");
                        return 1;
                    }
                    msg = RecipeReview.Decide(folder, manifest, keys, need, a.Get("--type"), a.Has("--group") ? (a.Get("--group") ?? "") : null, dry);
                }
                else if (sub == "gone")
                {
                    if (!a.Has("--keep") && !a.Has("--remove")) { Console.Error.WriteLine("Pass --keep or --remove."); return 1; }
                    msg = RecipeReview.Gone(folder, manifest, keys, a.Has("--remove"), dry);
                }
                else msg = RecipeReview.AcceptHand(folder, manifest, keys, dry);
                Console.WriteLine(msg);
                return 0;
            }

            if (sub == "accept-drift")
            {
                Console.WriteLine(RecipeReview.AcceptDrift(folder, manifest, a.Has("--dry-run")));
                return 0;
            }

            bool dryScan = a.Has("--dry-run");
            var result = p != null ? RecipeApply.ApplyProject(p, dryScan, msg => Console.Error.WriteLine(msg))
                                   : RecipeApply.ApplyFolder(folder, manifest, dryScan, msg => Console.Error.WriteLine(msg));
            Console.WriteLine(result.Message ?? "");
            if (result.Scan != null)
            {
                foreach (var f in result.Scan.Findings)
                {
                    if (f.Kind == "igc") continue;
                    Console.WriteLine("  " + (f.Need ?? "review").PadRight(8) + " " + RecipeApply.Describe(f) + (f.NeedReason != null ? " (" + f.NeedReason + ")" : ""));
                }
            }
            return result.Skipped ? 1 : 0;
        }

        static List<string> Items(Args a)
        {
            var list = new List<string>();
            var one = a.Get("--item");
            if (!string.IsNullOrWhiteSpace(one))
                foreach (var p in one.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                    list.Add(p.Trim());
            return list;
        }
    }
}
