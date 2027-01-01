using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>One user decision. Stored in recipe.scan.json so recipe.json stays readable by older apps.</summary>
    [DataContract]
    public class RecipeDecision
    {
        [DataMember(Name = "key", Order = 1)] public string Key;
        [DataMember(Name = "need", Order = 2, EmitDefaultValue = false)] public string Need;
        [DataMember(Name = "type", Order = 3, EmitDefaultValue = false)] public string Type;
        [DataMember(Name = "group", Order = 4, EmitDefaultValue = false)] public string Group;
        [DataMember(Name = "gone", Order = 5, EmitDefaultValue = false)] public string Gone;
        [DataMember(Name = "accept", Order = 6, EmitDefaultValue = false)] public bool Accept;
    }

    /// <summary>One row on the review screen.</summary>
    public class RecipeReviewRow
    {
        public string Key;
        public string Kind;
        public string What;
        public string Type;
        public string Group;
        public string Tag;
        public string Section;
        public string Need;
        public string Reason;
        public string Where;
        public bool UserDecided;
        public bool Uncertain;
        public bool Gone;
        public bool HandDiff;
        public string HandChange;
        public RecipeFinding Finding;
    }

    public class RecipeReviewState
    {
        public string Folder;
        public string Code;
        public bool UserOwned;
        public bool Drift;
        public List<string> DriftReasons = new List<string>();
        public List<RecipeReviewRow> Rows = new List<RecipeReviewRow>();
        public int NeedReview;
        public RecipeScanFile ScanFile;
        public Recipe Recipe;
        public RecipeScanResult Scan;
    }

    /// <summary>
    /// Review list, persisted user decisions, gone items, hand-written differences, and drift accept.
    /// User decisions survive rescans and scanner upgrades and are never overwritten automatically.
    /// </summary>
    public static class RecipeReview
    {
        public static RecipeReviewState Load(string folder, Manifest manifest, Action<string> progress = null)
        {
            var state = new RecipeReviewState { Folder = folder, Code = manifest != null ? manifest.Code : null };
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return state;
            var scan = RecipeScanner.ScanProject(folder, manifest, progress);
            state.Scan = scan;
            var scanPath = RecipeApply.ScanPath(folder);
            var file = RecipeScanFile.Load(scanPath) ?? new RecipeScanFile();
            state.ScanFile = file;
            Recipe recipe = null;
            var rp = Path.Combine(folder, Recipe.FileName);
            if (File.Exists(rp)) try { recipe = Recipe.Load(rp); } catch { }
            state.Recipe = recipe;
            state.UserOwned = file.UserOwned || (recipe != null && !file.Generated);
            state.Drift = file.Drift;
            if (file.DriftReasons != null) state.DriftReasons.AddRange(file.DriftReasons);
            ApplyStored(scan, file);
            state.Rows = BuildRows(scan, recipe, file, state.UserOwned);
            state.NeedReview = state.Rows.Count(r => r.Uncertain || (r.Gone && string.IsNullOrEmpty(GoneState(file, r.Key))));
            return state;
        }

        public static int NeedReviewCount(string folder)
        {
            var file = RecipeScanFile.Load(RecipeApply.ScanPath(folder));
            if (file == null) return 0;
            if (file.NeedReview > 0) return file.NeedReview;
            int n = 0;
            if (file.Review != null) n += file.Review.Count;
            if (file.Gone != null) n += file.Gone.Count;
            return n;
        }

        public static void ApplyStored(RecipeScanResult scan, RecipeScanFile file)
        {
            if (scan == null || file == null || file.Decisions == null) return;
            foreach (var f in scan.Findings)
            {
                var d = FindDecision(file, f.Key);
                if (d == null) continue;
                f.UserDecided = true;
                if (!string.IsNullOrEmpty(d.Need)) f.Need = d.Need;
                if (!string.IsNullOrEmpty(d.Type)) f.Type = d.Type;
                if (d.Group != null) f.Group = d.Group.Length == 0 ? null : d.Group;
                if (f.Need == "excluded") f.NeedReason = "excluded by the user";
                else if (f.UserDecided) f.NeedReason = "set by the user" + (string.IsNullOrEmpty(f.NeedReason) ? "" : "; scanner said: " + f.NeedReason);
            }
        }

        public static string Decide(string folder, Manifest manifest, IList<string> keys, string need, string type, string group, bool dryRun = false)
        {
            var state = Load(folder, manifest);
            var file = state.ScanFile ?? new RecipeScanFile();
            if (file.Decisions == null) file.Decisions = new List<RecipeDecision>();
            int n = 0;
            foreach (var key in keys ?? new string[0])
            {
                var row = state.Rows.FirstOrDefault(r => string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(r.What, key, StringComparison.OrdinalIgnoreCase));
                var k = row != null ? row.Key : key;
                var d = FindDecision(file, k);
                if (d == null) { d = new RecipeDecision { Key = k }; file.Decisions.Add(d); }
                if (!string.IsNullOrEmpty(need)) d.Need = need;
                if (type != null) d.Type = type;
                if (group != null) d.Group = group;
                n++;
            }
            if (dryRun) return n + " decision(s) would be saved";
            file.Save(RecipeApply.ScanPath(folder));
            RecipeApply.ApplyFolder(folder, manifest, false, null);
            return n + " item(s) set to " + (need ?? "corrected");
        }

        public static string Gone(string folder, Manifest manifest, IList<string> keys, bool remove, bool dryRun = false)
        {
            var file = RecipeScanFile.Load(RecipeApply.ScanPath(folder)) ?? new RecipeScanFile();
            if (file.Decisions == null) file.Decisions = new List<RecipeDecision>();
            int n = 0;
            foreach (var key in keys ?? new string[0])
            {
                var d = FindDecision(file, key);
                if (d == null) { d = new RecipeDecision { Key = key }; file.Decisions.Add(d); }
                d.Gone = remove ? "remove" : "keep";
                n++;
            }
            if (dryRun) return n + " gone item(s) would be " + (remove ? "removed" : "kept");
            file.Save(RecipeApply.ScanPath(folder));
            if (remove) RemoveGoneFromRecipe(folder, keys);
            RecipeApply.ApplyFolder(folder, manifest, false, null);
            return n + " gone item(s) " + (remove ? "removed" : "kept");
        }

        public static string AcceptHand(string folder, Manifest manifest, IList<string> keys, bool dryRun = false)
        {
            var state = Load(folder, manifest);
            if (!state.UserOwned) return "this recipe was generated; use required / optional / exclude instead";
            var file = state.ScanFile ?? new RecipeScanFile();
            if (file.Decisions == null) file.Decisions = new List<RecipeDecision>();
            var recipe = state.Recipe;
            if (recipe == null) return "no recipe.json";
            recipe.Fix();
            int n = 0;
            foreach (var key in keys ?? new string[0])
            {
                var row = state.Rows.FirstOrDefault(r => r.HandDiff && (string.Equals(r.Key, key, StringComparison.OrdinalIgnoreCase) || string.Equals(r.What, key, StringComparison.OrdinalIgnoreCase)));
                if (row == null) continue;
                ApplyHandRow(recipe, row, state.Scan);
                var d = FindDecision(file, row.Key);
                if (d == null) { d = new RecipeDecision { Key = row.Key }; file.Decisions.Add(d); }
                d.Accept = true;
                n++;
            }
            if (dryRun) return n + " difference(s) would be written to recipe.json";
            if (n > 0)
            {
                var path = Path.Combine(folder, Recipe.FileName);
                File.WriteAllText(path, recipe.ToJson());
            }
            file.Save(RecipeApply.ScanPath(folder));
            RecipeApply.ApplyFolder(folder, manifest, false, null);
            return n + " difference(s) accepted into recipe.json";
        }

        public static string AcceptDrift(string folder, Manifest manifest, bool dryRun = false)
        {
            var state = Load(folder, manifest);
            var file = state.ScanFile ?? new RecipeScanFile();
            var reasons = new List<string>();
            if (file.AcceptedBaseline != null) reasons.AddRange(file.AcceptedBaseline);
            if (file.DriftReasons != null)
                foreach (var r in file.DriftReasons)
                    if (!reasons.Contains(r, StringComparer.OrdinalIgnoreCase)) reasons.Add(r);
            file.AcceptedBaseline = reasons;
            file.Drift = false;
            file.DriftReasons = null;
            if (dryRun) return "drift would be cleared by accepting the current state";
            file.Save(RecipeApply.ScanPath(folder));
            return "drift cleared: current code and recipe accepted";
        }

        static List<RecipeReviewRow> BuildRows(RecipeScanResult scan, Recipe recipe, RecipeScanFile file, bool userOwned)
        {
            var rows = new List<RecipeReviewRow>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (scan != null && !userOwned)
            {
                foreach (var f in scan.Findings)
                {
                    if (f.Kind == "igc") continue;
                    var need = f.Need ?? "review";
                    if (need == "excluded") continue;
                    if (!seen.Add(f.Key ?? "")) continue;
                    rows.Add(new RecipeReviewRow
                    {
                        Key = f.Key,
                        Kind = f.Kind,
                        What = RecipeApply.Describe(f),
                        Type = f.Type,
                        Group = f.Group,
                        Tag = f.Tag,
                        Section = f.Section,
                        Need = need,
                        Reason = f.NeedReason ?? f.Why ?? f.Note,
                        Where = Where(f),
                        UserDecided = f.UserDecided,
                        Uncertain = need == "review" && !f.UserDecided,
                        Finding = f
                    });
                }
            }
            if (file != null && file.Gone != null)
            {
                foreach (var g in file.Gone)
                {
                    var key = "gone|" + (g.Kind ?? "") + "|" + (g.What ?? "");
                    if (!seen.Add(key)) continue;
                    var kept = GoneState(file, key);
                    if (kept == "remove") continue;
                    rows.Add(new RecipeReviewRow
                    {
                        Key = key,
                        Kind = g.Kind,
                        What = g.What,
                        Need = kept == "keep" ? "kept" : "gone",
                        Reason = g.Why ?? "listed in recipe.json, not found in the current source",
                        Gone = true,
                        Uncertain = kept != "keep"
                    });
                }
            }
            if (userOwned && recipe != null && scan != null)
            {
                // The hand-written recipe already decides its items. Differences are listed once, below.
                List<string> reproduced, missed, extra;
                // Same coverage as gone checks: a recipe item is present when any finding covers it.
                RecipeApply.Compare(recipe, scan, false, out reproduced, out missed, out extra);
                foreach (var m in missed)
                {
                    if (rows.Any(r => r.Gone && string.Equals(r.What, m, StringComparison.OrdinalIgnoreCase))) continue;
                    AddHand(rows, file, seen, "missing|" + m, m, "recipe has this, the scan does not", "missing", true);
                }
                foreach (var x in extra)
                {
                    bool settled = BaselineHas(file, "code has " + x) || BaselineHas(file, x);
                    AddHand(rows, file, seen, "extra|" + x, x, "the scan found this, the recipe does not", "extra", !settled);
                }
                var needSeen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in RecipeApply.HandItems(recipe))
                {
                    var match = scan.Findings.FirstOrDefault(f => RecipeApply.SameItem(item.Type, item.Tag, item.Group, item.Section, item.Kind, f));
                    if (match == null || string.IsNullOrEmpty(match.Need) || match.Need == "review") continue;
                    bool recipeReq = item.Required;
                    bool inferReq = match.Need == "required";
                    if (recipeReq == inferReq) continue;
                    var key = "need|" + match.Key;
                    if (!needSeen.Add(key)) continue;
                    // The recipe decision stands. The disagreement stays visible and does not add to the review count.
                    AddHand(rows, file, seen, key, RecipeApply.Describe(match),
                        "recipe says " + (recipeReq ? "required" : "optional") + ", scan says " + match.Need + ". " + (match.NeedReason ?? ""),
                        "required", false);
                }
            }
            return rows.OrderByDescending(r => r.Uncertain).ThenByDescending(r => r.Gone).ThenBy(r => r.What ?? "").ToList();
        }

        static bool RecipeCovers(Recipe recipe, RecipeFinding f)
        {
            foreach (var item in RecipeApply.HandItems(recipe))
                if (RecipeApply.SameItem(item.Type, item.Tag, item.Group, item.Section, item.Kind, f)) return true;
            return false;
        }

        static bool BaselineHas(RecipeScanFile file, string reason)
        {
            if (file == null || file.AcceptedBaseline == null) return false;
            return file.AcceptedBaseline.Any(b => string.Equals(b, reason, StringComparison.OrdinalIgnoreCase)
                || (b ?? "").IndexOf(reason, StringComparison.OrdinalIgnoreCase) >= 0);
        }

        static void AddHand(List<RecipeReviewRow> rows, RecipeScanFile file, HashSet<string> seen, string key, string what, string reason, string change, bool counts)
        {
            if (Accepted(file, key)) return;
            if (!seen.Add(key)) return;
            rows.Add(new RecipeReviewRow
            {
                Key = key,
                What = what,
                Need = counts ? "review" : "diff",
                Reason = reason,
                HandDiff = true,
                HandChange = change,
                Uncertain = counts
            });
        }

        static void ApplyHandRow(Recipe recipe, RecipeReviewRow row, RecipeScanResult scan)
        {
            RecipeSetup st;
            if (!recipe.Setups.TryGetValue("Minimal", out st))
                st = recipe.Setups.Values.FirstOrDefault();
            if (st == null)
            {
                st = new RecipeSetup { Description = "Accepted from recipe review." };
                recipe.Setups["Minimal"] = st;
            }
            st.Fix();
            if (row.HandChange == "extra" && row.Finding != null)
            {
                RecipeApply.AddFindingPublic(st, row.Finding);
                return;
            }
            if (row.HandChange == "extra")
            {
                var f = scan.Findings.FirstOrDefault(x => RecipeApply.Describe(x) == row.What);
                if (f != null) RecipeApply.AddFindingPublic(st, f);
                return;
            }
            if (row.HandChange == "required")
            {
                var f = scan.Findings.FirstOrDefault(x => "need|" + x.Key == row.Key);
                if (f == null) return;
                SetRequired(st, f, f.Need == "required");
            }
        }

        static void SetRequired(RecipeSetup st, RecipeFinding f, bool required)
        {
            foreach (var b in st.Blocks)
            {
                if (!string.IsNullOrEmpty(f.Tag) && string.Equals(b.Tag, f.Tag, StringComparison.OrdinalIgnoreCase))
                    b.Required = required ? (bool?)null : false;
                else if (string.IsNullOrEmpty(f.Tag) && string.Equals(b.Type, f.Type, StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(b.Tag))
                    b.Required = required ? (bool?)null : false;
            }
            foreach (var g in st.Groups)
                if (f.Kind == "group" && string.Equals(g.Name, f.Group, StringComparison.OrdinalIgnoreCase))
                    g.Required = required ? (bool?)null : false;
            foreach (var c in st.CustomData)
                if (f.Kind == "customData" && string.Equals(c.Section, f.Section, StringComparison.OrdinalIgnoreCase))
                    c.Required = required ? (bool?)null : false;
        }

        static void RemoveGoneFromRecipe(string folder, IList<string> keys)
        {
            var path = Path.Combine(folder, Recipe.FileName);
            if (!File.Exists(path)) return;
            Recipe recipe;
            try { recipe = Recipe.Load(path); } catch { return; }
            recipe.Fix();
            foreach (var st in recipe.Setups.Values)
            {
                st.Blocks.RemoveAll(b => keys.Any(k => GoneMatches(k, RecipeApply.DescribeBlockPublic(b))));
                st.Groups.RemoveAll(g => keys.Any(k => GoneMatches(k, "group " + g.Name)));
                st.CustomData.RemoveAll(c => keys.Any(k => GoneMatches(k, "[" + c.Section + "]")));
            }
            File.WriteAllText(path, recipe.ToJson());
        }

        static bool GoneMatches(string key, string what)
        {
            return key != null && what != null && key.IndexOf(what, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static RecipeDecision FindDecision(RecipeScanFile file, string key)
        {
            if (file == null || file.Decisions == null || key == null) return null;
            return file.Decisions.FirstOrDefault(d => string.Equals(d.Key, key, StringComparison.OrdinalIgnoreCase));
        }

        static string GoneState(RecipeScanFile file, string key)
        {
            var d = FindDecision(file, key);
            return d != null ? d.Gone : null;
        }

        static bool Accepted(RecipeScanFile file, string key)
        {
            var d = FindDecision(file, key);
            return d != null && d.Accept;
        }

        static string Where(RecipeFinding f)
        {
            var file = f.NeedFile ?? f.File ?? "";
            var line = f.NeedLine > 0 ? f.NeedLine : f.Line;
            if (string.IsNullOrEmpty(file)) return "";
            return line > 0 ? file.Replace('\\', '/') + ":" + line : file.Replace('\\', '/');
        }
    }
}
