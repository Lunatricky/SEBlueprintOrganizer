using System;
using System.IO;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    static partial class Cli
    {
        static int RecipeCmd(AppSettings s, Args a)
        {
            var sub = a.Pos.Count > 0 ? a.Pos[0].ToLowerInvariant() : "scan";
            if (sub != "scan" && sub != "drift")
            {
                Console.Error.WriteLine("Usage: bpo recipe scan [<code>|--folder DIR] [--dry-run]");
                Console.Error.WriteLine("       bpo recipe drift [<code>]");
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
                System.Collections.Generic.List<string> reproduced, missed, extra;
                RecipeApply.Compare(recipe, scan, out reproduced, out missed, out extra);
                Console.WriteLine("Reproduced " + reproduced.Count + ", missing from scan " + missed.Count + ", extra in scan " + extra.Count);
                foreach (var x in missed) Console.WriteLine("  missing  " + x);
                foreach (var x in extra) Console.WriteLine("  extra    " + x);
                foreach (var x in scan.Review) Console.WriteLine("  review   " + RecipeApply.Describe(x) + (x.Why != null ? " (" + x.Why + ")" : ""));
                return (missed.Count + extra.Count) > 0 ? 2 : 0;
            }

            bool dry = a.Has("--dry-run");
            var result = p != null ? RecipeApply.ApplyProject(p, dry, msg => Console.Error.WriteLine(msg))
                                   : RecipeApply.ApplyFolder(folder, manifest, dry, msg => Console.Error.WriteLine(msg));
            Console.WriteLine(result.Message ?? "");
            if (result.Scan != null)
            {
                foreach (var f in result.Scan.Confident) Console.WriteLine("  " + RecipeApply.Describe(f));
                foreach (var f in result.Scan.Review) Console.WriteLine("  review  " + RecipeApply.Describe(f) + (f.Why != null ? " (" + f.Why + ")" : ""));
            }
            return result.Skipped ? 1 : 0;
        }
    }
}
