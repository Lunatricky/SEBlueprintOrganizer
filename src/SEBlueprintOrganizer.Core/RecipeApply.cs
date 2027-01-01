using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>Sidecar written next to recipe.json. Holds review items, gone items and the last source hash. Current recipe checks ignore it.</summary>
    [DataContract]
    public class RecipeScanFile
    {
        public const string FileName = "recipe.scan.json";
        [DataMember(Name = "sourceHash", Order = 1)] public string SourceHash;
        [DataMember(Name = "userOwned", Order = 2)] public bool UserOwned;
        [DataMember(Name = "generated", Order = 3)] public bool Generated;
        [DataMember(Name = "drift", Order = 4)] public bool Drift;
        [DataMember(Name = "driftReasons", Order = 5, EmitDefaultValue = false)] public List<string> DriftReasons;
        [DataMember(Name = "review", Order = 6, EmitDefaultValue = false)] public List<RecipeScanNote> Review;
        [DataMember(Name = "gone", Order = 7, EmitDefaultValue = false)] public List<RecipeScanNote> Gone;
        [DataMember(Name = "skippedSections", Order = 8, EmitDefaultValue = false)] public List<string> SkippedSections;
        [DataMember(Name = "files", Order = 9, EmitDefaultValue = false)] public List<string> Files;
        [DataMember(Name = "scannerVersion", Order = 10)] public int ScannerVersion;
        [DataMember(Name = "recipeHash", Order = 11, EmitDefaultValue = false)] public string RecipeHash;
        /// <summary>Differences found on the first scan of a hand-written recipe. Later scans flag only differences that are not in this list.</summary>
        [DataMember(Name = "acceptedBaseline", Order = 12, EmitDefaultValue = false)] public List<string> AcceptedBaseline;
        /// <summary>User decisions. Never overwritten by a rescan or a scanner upgrade.</summary>
        [DataMember(Name = "decisions", Order = 13, EmitDefaultValue = false)] public List<RecipeDecision> Decisions;
        [DataMember(Name = "inferVersion", Order = 14)] public int InferVersion;
        [DataMember(Name = "needReview", Order = 15, EmitDefaultValue = false)] public int NeedReview;
        [DataMember(Name = "decisionsHash", Order = 16, EmitDefaultValue = false)] public string DecisionsHash;
        public string Path;

        public static RecipeScanFile Load(string path)
        {
            if (!File.Exists(path)) return null;
            var json = File.ReadAllText(path);
            using (var ms = new MemoryStream(new UTF8Encoding(false).GetBytes(json)))
            {
                var f = (RecipeScanFile)new DataContractJsonSerializer(typeof(RecipeScanFile)).ReadObject(ms);
                if (f != null) f.Path = path;
                return f;
            }
        }

        public string ToJson()
        {
            using (var ms = new MemoryStream())
            {
                using (var w = JsonReaderWriterFactory.CreateJsonWriter(ms, new UTF8Encoding(false), false, true, "  "))
                    new DataContractJsonSerializer(typeof(RecipeScanFile)).WriteObject(w, this);
                return Encoding.UTF8.GetString(ms.ToArray()).Replace("\\/", "/") + "\n";
            }
        }

        public void Save(string path)
        {
            Path = path;
            RecipeApply.WriteIfChanged(path, ToJson());
        }
    }

    [DataContract]
    public class RecipeScanNote
    {
        [DataMember(Name = "kind", Order = 1, EmitDefaultValue = false)] public string Kind;
        [DataMember(Name = "what", Order = 2, EmitDefaultValue = false)] public string What;
        [DataMember(Name = "why", Order = 3, EmitDefaultValue = false)] public string Why;
        [DataMember(Name = "note", Order = 4, EmitDefaultValue = false)] public string Note;
    }

    public class RecipeApplyResult
    {
        public string Code;
        public string Folder;
        public bool Skipped;
        public string SkipReason;
        public bool RecipeWritten;
        public bool ScanWritten;
        public bool Unchanged;
        public bool Drift;
        public bool UserOwned;
        public int Confident;
        public int Review;
        public int Gone;
        public string Message;
        public RecipeScanResult Scan;
    }

    /// <summary>
    /// Writes confident scan findings into recipe.json, keeps user-owned content, records review and gone items
    /// in recipe.scan.json, and reports drift. Rescanning unchanged source writes nothing.
    /// </summary>
    public static class RecipeApply
    {
        public const string GeneratedSetup = "Scanned";
        public const string SafeDefaultNote = "Items the scanner could not decide stay optional (required: false) until review. Optional items warn; they do not fail a recipe check. A user decision is kept across rescans.";

        public static string ScanPath(string folder) { return Path.Combine(folder, RecipeScanFile.FileName); }

        public static RecipeApplyResult ApplyProject(Project p, bool dryRun = false, Action<string> progress = null)
        {
            if (p == null) return new RecipeApplyResult { Skipped = true, SkipReason = "no project" };
            return ApplyFolder(p.Folder, p.M, dryRun, progress);
        }

        public static RecipeApplyResult ApplyFolder(string folder, Manifest manifest, bool dryRun = false, Action<string> progress = null)
        {
            var r = new RecipeApplyResult { Folder = folder, Code = manifest != null ? manifest.Code : null };
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            {
                r.Skipped = true; r.SkipReason = "folder not found"; r.Message = r.SkipReason; return r;
            }
            if (progress != null) progress("Scanning " + (r.Code ?? Path.GetFileName(folder)));
            var scan = RecipeScanner.ScanProject(folder, manifest, progress);
            r.Scan = scan;
            if (scan.Error != null) { r.Skipped = true; r.SkipReason = scan.Error; r.Message = scan.Error; return r; }
            RecipeReview.ApplyStored(scan, RecipeScanFile.Load(ScanPath(folder)));
            r.Confident = scan.Confident.Count();
            r.Review = scan.Findings.Count(f => (f.Need ?? "review") == "review" && !f.UserDecided);

            var recipePath = Path.Combine(folder, Recipe.FileName);
            var scanPath = ScanPath(folder);
            Recipe existing = null;
            if (File.Exists(recipePath))
            {
                try { existing = Recipe.Load(recipePath); }
                catch (Exception ex) { r.Skipped = true; r.SkipReason = "recipe.json could not be read: " + ex.Message; r.Message = r.SkipReason; return r; }
            }
            var prev = RecipeScanFile.Load(scanPath);
            bool generated = prev != null && prev.Generated && !prev.UserOwned;
            bool userOwned = existing != null && !generated;
            r.UserOwned = userOwned;

            var recipeHash = File.Exists(recipePath) ? RecipeScanner.HashOf(File.ReadAllText(recipePath)) : "";
            // Same source, same recipe, same scanner: leave every file as it is.
            var decisionsHash = DecisionsStamp(prev);
            if (prev != null && prev.SourceHash == scan.SourceHash && prev.RecipeHash == recipeHash && prev.ScannerVersion == RecipeScanner.Version && prev.InferVersion == RecipeInfer.Version && prev.DecisionsHash == decisionsHash && File.Exists(scanPath))
            {
                r.Unchanged = true;
                r.Drift = prev.Drift;
                r.Gone = prev.Gone == null ? 0 : prev.Gone.Count;
                r.Message = (r.Code ?? "project") + ": source and recipe unchanged, recipe files left as they are" + (r.Drift ? " (recipe drift)" : "");
                return r;
            }

            var gone = new List<RecipeScanNote>();
            var driftReasons = new List<string>();
            Recipe next = existing;
            bool writeRecipe = false;

            if (existing == null)
            {
                next = BuildGenerated(manifest, scan);
                writeRecipe = true;
            }
            else if (!userOwned)
            {
                bool versionChanged = prev == null || prev.ScannerVersion != RecipeScanner.Version || prev.InferVersion != RecipeInfer.Version;
                bool noDecisions = prev == null || prev.Decisions == null || prev.Decisions.Count == 0;
                if (versionChanged && noDecisions)
                {
                    next = BuildGenerated(manifest, scan);
                    KeepUserContent(existing, next);
                }
                else next = MergeGenerated(existing, scan, gone, prev);
                writeRecipe = true;
            }
            else
            {
                // Hand-written recipe: never rewrite recipe.json. Drift is computed against it.
                next = existing;
            }

            CoverAndDrift(next, scan, gone, driftReasons, userOwned);
            DropGoneHandled(prev, gone);
            List<string> baseline = prev != null ? prev.AcceptedBaseline : null;
            bool versionsChanged = prev != null && (prev.ScannerVersion != RecipeScanner.Version || prev.InferVersion != RecipeInfer.Version);
            bool noUserDecisions = prev == null || prev.Decisions == null || prev.Decisions.Count == 0;
            if (userOwned && versionsChanged && noUserDecisions) baseline = new List<string>(driftReasons);
            if (baseline == null && userOwned) baseline = new List<string>(driftReasons);
            if (baseline != null)
            {
                var fresh = driftReasons.Where(d => !baseline.Contains(d, StringComparer.OrdinalIgnoreCase)).ToList();
                driftReasons.Clear();
                driftReasons.AddRange(fresh);
            }
            r.Gone = gone.Count;
            r.Drift = driftReasons.Count > 0;

            var reviewNotes = scan.Findings.Where(f => (f.Need ?? "review") == "review" && !f.UserDecided)
                .Select(f => new RecipeScanNote { Kind = f.Kind, What = Describe(f), Why = f.NeedReason ?? f.Why, Note = f.Note }).ToList();
            var scanFile = new RecipeScanFile
            {
                SourceHash = scan.SourceHash,
                RecipeHash = recipeHash,
                ScannerVersion = RecipeScanner.Version,
                InferVersion = RecipeInfer.Version,
                AcceptedBaseline = baseline,
                Decisions = prev != null ? prev.Decisions : null,
                DecisionsHash = DecisionsStamp(prev),
                UserOwned = userOwned,
                Generated = !userOwned,
                Drift = r.Drift,
                DriftReasons = driftReasons.Count > 0 ? driftReasons : null,
                Review = reviewNotes.Count > 0 ? reviewNotes : null,
                Gone = gone.Count > 0 ? gone : null,
                SkippedSections = scan.SkippedSections.Count > 0 ? scan.SkippedSections : null,
                Files = scan.Files
            };
            scanFile.NeedReview = reviewNotes.Count + gone.Count;

            if (dryRun)
            {
                r.Message = DryMessage(r, writeRecipe, userOwned);
                return r;
            }

            if (writeRecipe)
            {
                var before = File.Exists(recipePath) ? File.ReadAllText(recipePath) : null;
                var json = WriteRecipe(next, scan, !userOwned);
                if (before != null) json = PreserveUnknownTopLevel(before, json);
                r.RecipeWritten = WriteIfChanged(recipePath, json);
                recipeHash = RecipeScanner.HashOf(File.Exists(recipePath) ? File.ReadAllText(recipePath) : json);
                scanFile.RecipeHash = recipeHash;
            }
            var scanJson = scanFile.ToJson();
            r.ScanWritten = WriteIfChanged(scanPath, scanJson);
            r.Unchanged = !r.RecipeWritten && !r.ScanWritten;
            r.Message = DoneMessage(r, userOwned);
            return r;
        }

        static string DecisionsStamp(RecipeScanFile file)
        {
            if (file == null || file.Decisions == null || file.Decisions.Count == 0) return "";
            var bits = file.Decisions.Select(d => (d.Key ?? "") + "=" + (d.Need ?? "") + "/" + (d.Type ?? "") + "/" + (d.Group ?? "") + "/" + (d.Gone ?? "") + "/" + d.Accept);
            return RecipeScanner.HashOf(string.Join(";", bits));
        }

        public static bool HasDrift(string folder)
        {
            var f = RecipeScanFile.Load(ScanPath(folder));
            return f != null && f.Drift;
        }

        static string DryMessage(RecipeApplyResult r, bool writeRecipe, bool userOwned)
        {
            return (r.Code ?? "project") + ": dry run, " + r.Confident + " confident, " + r.Review + " need review"
                + (userOwned ? ", hand-written recipe left unchanged" : writeRecipe ? ", would write recipe.json" : "")
                + (r.Drift ? ", drift" : "");
        }

        static string DoneMessage(RecipeApplyResult r, bool userOwned)
        {
            var bits = new List<string>();
            bits.Add((r.Code ?? "project") + ": " + r.Confident + " confident, " + r.Review + " need review");
            if (userOwned) bits.Add("hand-written recipe left unchanged");
            else if (r.RecipeWritten) bits.Add("recipe.json updated");
            if (r.ScanWritten) bits.Add("recipe.scan.json updated");
            if (r.Gone > 0) bits.Add(r.Gone + " gone from code (kept, listed)");
            if (r.Drift) bits.Add("recipe drift");
            if (r.Unchanged) bits.Add("no file change");
            return string.Join("; ", bits);
        }

        static Recipe BuildGenerated(Manifest manifest, RecipeScanResult scan)
        {
            var rec = new Recipe
            {
                Code = manifest != null ? manifest.Code : null,
                Name = manifest != null ? manifest.Name : null,
                Setups = new Dictionary<string, RecipeSetup>(StringComparer.OrdinalIgnoreCase)
            };
            var st = new RecipeSetup
            {
                Description = "Drafted by the recipe scanner from the project's C# source. " + SafeDefaultNote,
                Notes = SafeDefaultNote + (scan.SkippedSections.Count > 0 ? " Runtime sections left out: " + string.Join(", ", scan.SkippedSections) + "." : "")
            };
            st.Fix();
            foreach (var f in scan.Confident) if ((f.Need ?? "") != "excluded") AddFinding(st, f);
            rec.Setups[GeneratedSetup] = st;
            return rec;
        }

        static void KeepUserContent(Recipe existing, Recipe fresh)
        {
            if (existing == null || fresh == null) return;
            existing.Fix();
            RecipeSetup src, dst;
            if (!existing.Setups.TryGetValue(GeneratedSetup, out src) || !fresh.Setups.TryGetValue(GeneratedSetup, out dst)) return;
            dst.Fix();
            foreach (var b in src.Blocks)
                if (b.Note == null || !b.Note.StartsWith("Scan:", StringComparison.Ordinal)) dst.Blocks.Add(b);
            foreach (var g in src.Groups)
                if (g.Note == null || !g.Note.StartsWith("Scan:", StringComparison.Ordinal)) dst.Groups.Add(g);
            foreach (var c in src.CustomData)
                if (c.Note == null || !c.Note.StartsWith("Scan:", StringComparison.Ordinal)) dst.CustomData.Add(c);
            foreach (var kv in existing.Setups)
                if (!string.Equals(kv.Key, GeneratedSetup, StringComparison.OrdinalIgnoreCase) && !fresh.Setups.ContainsKey(kv.Key))
                    fresh.Setups[kv.Key] = kv.Value;
        }

        static Recipe MergeGenerated(Recipe existing, RecipeScanResult scan, List<RecipeScanNote> gone, RecipeScanFile prev)
        {
            existing.Fix();
            RecipeSetup st;
            if (!existing.Setups.TryGetValue(GeneratedSetup, out st))
            {
                st = new RecipeSetup { Description = "Drafted by the recipe scanner from the project's C# source. " + SafeDefaultNote };
                st.Fix();
                existing.Setups[GeneratedSetup] = st;
            }
            st.Fix();
            var have = KeysOf(existing);
            foreach (var f in scan.Confident)
            {
                if ((f.Need ?? "") == "excluded") continue;
                if (Covered(have, f)) { ApplyNeed(existing, f); continue; }
                AddFinding(st, f);
            }
            DropExcluded(existing, scan);
            DropUntouchedGenerated(existing, scan, prev);
            RefreshGenerated(existing, scan);
            // Items the scanner wrote earlier that the code no longer shows stay in the file and are listed.
            var scanKeys = new HashSet<string>(scan.Findings.Select(f => f.Key), StringComparer.OrdinalIgnoreCase);
            foreach (var item in AllItems(existing))
            {
                if (item.Note == null || !item.Note.StartsWith("Scan:", StringComparison.Ordinal)) continue;
                var key = KeyOf(item);
                if (key != null && !scanKeys.Contains(key) && !scan.Findings.Any(f => CoversFinding(item, f)))
                    gone.Add(new RecipeScanNote { Kind = item.Kind, What = item.What, Note = item.Note, Why = "listed in recipe.json, not found in the current source" });
            }
            return existing;
        }

        class ItemRef
        {
            public string Kind, What, Note, Type, Tag, TagIn, Group, Section, Name, NameContains, Subtype, PbName;
        }

        static List<ItemRef> AllItems(Recipe rec)
        {
            var list = new List<ItemRef>();
            if (rec == null || rec.Setups == null) return list;
            foreach (var st in rec.Setups.Values)
            {
                foreach (var b in st.Blocks)
                    list.Add(new ItemRef { Kind = string.IsNullOrEmpty(b.Tag) ? "block" : "tag", What = DescribeBlock(b), Note = b.Note, Type = b.Type, Tag = b.Tag, TagIn = b.TagIn, Group = b.Group, Name = b.Name, NameContains = b.NameContains, Subtype = b.Subtype });
                foreach (var g in st.Groups)
                    list.Add(new ItemRef { Kind = "group", What = "group " + g.Name, Note = g.Note, Group = g.Name });
                foreach (var c in st.CustomData)
                    list.Add(new ItemRef { Kind = "customData", What = "[" + c.Section + "]", Note = c.Note, Section = c.Section });
                foreach (var t in st.PbTags)
                    list.Add(new ItemRef { Kind = "pbTag", What = t.PbName, Note = t.Note, PbName = t.PbName });
            }
            return list;
        }

        static HashSet<string> KeysOf(Recipe rec)
        {
            var h = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var i in AllItems(rec))
            {
                if (!string.IsNullOrEmpty(i.Tag)) h.Add("tag|" + i.Tag);
                if (!string.IsNullOrEmpty(i.Type) && string.IsNullOrEmpty(i.Name)) h.Add("block|" + i.Type + "|" + (i.Subtype ?? "") + "|" + (i.NameContains ?? "") + "|" + (i.Group ?? ""));
                if (!string.IsNullOrEmpty(i.Group) && i.Kind == "group") h.Add("group|" + i.Group);
                if (!string.IsNullOrEmpty(i.Section)) h.Add("customData|" + i.Section);
                if (!string.IsNullOrEmpty(i.PbName)) h.Add("pbTag|" + i.PbName);
                if (!string.IsNullOrEmpty(i.Name)) h.Add("name|" + i.Name);
            }
            return h;
        }

        static bool Covered(HashSet<string> have, RecipeFinding f)
        {
            if (f.Kind == "tag") return have.Contains("tag|" + f.Tag);
            if (f.Kind == "block")
            {
                if (have.Contains("block|" + f.Type + "|" + (f.Subtype ?? "") + "|" + (f.NameContains ?? "") + "|" + (f.Group ?? "")) || have.Contains("block|" + f.Type + "|||")) return true;
                foreach (var k in have)
                {
                    if (!k.StartsWith("block|", StringComparison.OrdinalIgnoreCase)) continue;
                    var parts = k.Split('|');
                    if (parts.Length > 1 && TypeSame(parts[1], f.Type)) return true;
                }
                return false;
            }
            if (f.Kind == "group") return have.Contains("group|" + f.Group) || GroupLoose(have, f.Group);
            if (f.Kind == "customData") return have.Contains("customData|" + f.Section);
            if (f.Kind == "pbTag") return have.Any(k => k.StartsWith("pbTag|", StringComparison.OrdinalIgnoreCase));
            if (f.Kind == "name") return have.Contains("name|" + f.Name);
            return false;
        }

        static bool GroupLoose(HashSet<string> have, string group)
        {
            if (string.IsNullOrEmpty(group)) return false;
            foreach (var k in have)
            {
                if (!k.StartsWith("group|", StringComparison.OrdinalIgnoreCase)) continue;
                var n = k.Substring(6);
                if (string.Equals(n, group, StringComparison.OrdinalIgnoreCase)) return true;
                // "Missile 1" covers prefix "Missile"
                if (group.EndsWith(" 1") && n.StartsWith(group.Substring(0, group.Length - 2), StringComparison.OrdinalIgnoreCase)) return true;
                if (n.EndsWith(" 1") && group.StartsWith(n.Substring(0, n.Length - 2), StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        static void CoverAndDrift(Recipe rec, RecipeScanResult scan, List<RecipeScanNote> gone, List<string> reasons, bool userOwned)
        {
            var have = KeysOf(rec);
            foreach (var f in scan.Findings)
            {
                if (f.Kind == "igc") continue;
                // A generated recipe writes confident findings. Review-only findings are not drift.
                if (!userOwned && !f.Confident) continue;
                if (!Covered(have, f))
                    reasons.Add("code has " + Describe(f) + ", recipe does not");
            }
            foreach (var item in AllItems(rec))
            {
                // Test-bed items (exact block names, grids, absent sections) are user setups, not code lookups.
                if (!string.IsNullOrEmpty(item.Name)) continue;
                if (item.Kind == "pbTag") continue;
                bool found = scan.Findings.Any(f => CoversFinding(item, f));
                if (!found)
                {
                    gone.Add(new RecipeScanNote { Kind = item.Kind, What = item.What, Note = item.Note, Why = "in recipe.json, not found in the current source" });
                    reasons.Add("recipe has " + item.What + ", code does not");
                }
            }
            // de-dup reasons
            var uniq = reasons.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            reasons.Clear(); reasons.AddRange(uniq);
            var goneUniq = gone.GroupBy(g => (g.Kind ?? "") + "|" + (g.What ?? ""), StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
            gone.Clear(); gone.AddRange(goneUniq);
        }

        static bool CoversFinding(ItemRef item, RecipeFinding f)
        {
            if (f.Kind == "tag" && !string.IsNullOrEmpty(item.Tag) && string.Equals(item.Tag, f.Tag, StringComparison.OrdinalIgnoreCase)) return true;
            if (f.Kind == "block" && item.Kind == "block" && TypeSame(item.Type, f.Type)
                && (string.IsNullOrEmpty(f.Subtype) || string.Equals(item.Subtype, f.Subtype, StringComparison.OrdinalIgnoreCase))
                && (string.IsNullOrEmpty(f.NameContains) || string.Equals(item.NameContains, f.NameContains, StringComparison.OrdinalIgnoreCase)))
                return true;
            if (f.Kind == "group" && !string.IsNullOrEmpty(item.Group) && (string.Equals(item.Group, f.Group, StringComparison.OrdinalIgnoreCase) || LooseGroup(item.Group, f.Group))) return true;
            if (f.Kind == "customData" && string.Equals(item.Section, f.Section, StringComparison.OrdinalIgnoreCase)) return true;
            if (f.Kind == "pbTag" && item.Kind == "pbTag") return true;
            if (f.Kind == "pbTag" && !string.IsNullOrEmpty(item.Tag) && (f.PbName ?? "").IndexOf(item.Tag, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (f.Kind == "name" && string.Equals(item.Name, f.Name, StringComparison.OrdinalIgnoreCase)) return true;
            // a tagged block in the recipe covers a plain type the scanner found
            if (f.Kind == "block" && !string.IsNullOrEmpty(item.Type) && TypeSame(item.Type, f.Type) && string.IsNullOrEmpty(f.NameContains) && string.IsNullOrEmpty(f.Subtype)) return true;
            return false;
        }

        static bool TypeSame(string a, string b)
        {
            if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
            Func<string, string> norm = t =>
            {
                t = (t ?? "").Trim();
                if (t.Equals("TextPanel", StringComparison.OrdinalIgnoreCase) || t.Equals("LCD", StringComparison.OrdinalIgnoreCase)) return "LCD";
                if (t.Equals("RemoteControl", StringComparison.OrdinalIgnoreCase) || t.Equals("Remote", StringComparison.OrdinalIgnoreCase)) return "Remote";
                return t;
            };
            return string.Equals(norm(a), norm(b), StringComparison.OrdinalIgnoreCase);
        }

        static bool LooseGroup(string a, string b)
        {
            if (a == null || b == null) return false;
            if (a.EndsWith(" 1") && b.StartsWith(a.Substring(0, a.Length - 2), StringComparison.OrdinalIgnoreCase)) return true;
            if (b.EndsWith(" 1") && a.StartsWith(b.Substring(0, b.Length - 2), StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static string KeyOf(ItemRef item)
        {
            if (item.Kind == "tag") return "tag||||||" + (item.Tag ?? "") + "||||||";
            return null;
        }

        static bool IsRequiredNeed(RecipeFinding f)
        {
            return f != null && f.Need == "required";
        }

        static string NoteWithNeed(RecipeFinding f)
        {
            var note = f.Note ?? "";
            if (!string.IsNullOrEmpty(f.NeedReason)) note += " " + (f.Need ?? "review") + ": " + f.NeedReason;
            if (!string.IsNullOrEmpty(f.NeedFile)) note += " (" + f.NeedFile.Replace('\\', '/') + (f.NeedLine > 0 ? ":" + f.NeedLine : "") + ")";
            return note;
        }

        static void ApplyNeed(Recipe rec, RecipeFinding f)
        {
            if (rec == null || f == null || !f.UserDecided) return;
            bool? req = f.Need == "required" ? (bool?)null : false;
            foreach (var st in rec.Setups.Values)
            {
                foreach (var b in st.Blocks)
                    if (ItemMatches(b.Type, b.Tag, b.Group, null, f))
                    {
                        b.Required = req;
                        if (!string.IsNullOrEmpty(f.Type)) b.Type = f.Type;
                        if (f.Group != null) b.Group = f.Group;
                    }
                foreach (var g in st.Groups)
                    if (f.Kind == "group" && string.Equals(g.Name, f.Group, StringComparison.OrdinalIgnoreCase)) g.Required = req;
                foreach (var c in st.CustomData)
                    if (f.Kind == "customData" && string.Equals(c.Section, f.Section, StringComparison.OrdinalIgnoreCase)) c.Required = req;
            }
        }

        static bool ItemMatches(string type, string tag, string group, string section, RecipeFinding f)
        {
            if (!string.IsNullOrEmpty(f.Tag)) return string.Equals(tag, f.Tag, StringComparison.OrdinalIgnoreCase);
            if (f.Kind == "block" || f.Kind == "name") return TypeSame(type, f.Type) && string.Equals(group ?? "", f.Group ?? "", StringComparison.OrdinalIgnoreCase);
            return false;
        }

        static void RefreshGenerated(Recipe rec, RecipeScanResult scan)
        {
            foreach (var st in rec.Setups.Values)
            {
                st.Fix();
                foreach (var b in st.Blocks)
                {
                    if (b.Note == null || !b.Note.StartsWith("Scan:", StringComparison.Ordinal)) continue;
                    var f = scan.Confident.FirstOrDefault(x => CoversFinding(new ItemRef { Kind = string.IsNullOrEmpty(b.Tag) ? (string.IsNullOrEmpty(b.Name) ? "block" : "name") : "tag", Type = b.Type, Tag = b.Tag, Group = b.Group, Name = b.Name, NameContains = b.NameContains, Subtype = b.Subtype }, x)
                        || (!string.IsNullOrEmpty(b.Name) && x.Kind == "name" && string.Equals(x.Name, b.Name, StringComparison.OrdinalIgnoreCase)));
                    if (f == null) continue;
                    if (!string.IsNullOrEmpty(f.Type)) b.Type = f.Type;
                    b.Note = NoteWithNeed(f);
                    if (!scan.Findings.Any(x => x.UserDecided && CoversFinding(new ItemRef { Kind = "name", Name = b.Name, Type = b.Type, Tag = b.Tag }, x)))
                        b.Required = IsRequiredNeed(f) ? (bool?)null : false;
                }
                foreach (var c in st.CustomData)
                {
                    if (c.Note == null || !c.Note.StartsWith("Scan:", StringComparison.Ordinal)) continue;
                    var f = scan.Confident.FirstOrDefault(x => x.Kind == "customData" && string.Equals(x.Section, c.Section, StringComparison.OrdinalIgnoreCase));
                    if (f == null) continue;
                    c.Text = f.Text;
                    c.Note = NoteWithNeed(f);
                }
            }
        }

        static void DropUntouchedGenerated(Recipe rec, RecipeScanResult scan, RecipeScanFile prev)
        {
            // A generated item the user never decided should not linger as gone after a scanner upgrade.
            if (prev != null && prev.Decisions != null && prev.Decisions.Count > 0) return;
            foreach (var st in rec.Setups.Values)
            {
                st.Blocks.RemoveAll(b => b.Note != null && b.Note.StartsWith("Scan:", StringComparison.Ordinal) && !scan.Findings.Any(f => CoversFinding(new ItemRef { Kind = string.IsNullOrEmpty(b.Tag) ? "block" : "tag", Type = b.Type, Tag = b.Tag, Group = b.Group, Name = b.Name, NameContains = b.NameContains, Subtype = b.Subtype }, f)));
                st.Groups.RemoveAll(g => g.Note != null && g.Note.StartsWith("Scan:", StringComparison.Ordinal) && !scan.Findings.Any(f => f.Kind == "group" && string.Equals(f.Group, g.Name, StringComparison.OrdinalIgnoreCase)));
                st.CustomData.RemoveAll(c => c.Note != null && c.Note.StartsWith("Scan:", StringComparison.Ordinal) && !scan.Findings.Any(f => f.Kind == "customData" && string.Equals(f.Section, c.Section, StringComparison.OrdinalIgnoreCase)));
            }
        }

        static void DropExcluded(Recipe rec, RecipeScanResult scan)
        {
            var excluded = scan.Findings.Where(f => f.Need == "excluded").ToList();
            if (excluded.Count == 0) return;
            foreach (var st in rec.Setups.Values)
            {
                st.Blocks.RemoveAll(b => excluded.Any(f => ItemMatches(b.Type, b.Tag, b.Group, null, f) && b.Note != null && b.Note.StartsWith("Scan:", StringComparison.Ordinal)));
                st.Groups.RemoveAll(g => excluded.Any(f => f.Kind == "group" && string.Equals(g.Name, f.Group, StringComparison.OrdinalIgnoreCase)));
                st.CustomData.RemoveAll(c => excluded.Any(f => f.Kind == "customData" && string.Equals(c.Section, f.Section, StringComparison.OrdinalIgnoreCase)));
            }
        }

        static void DropGoneHandled(RecipeScanFile prev, List<RecipeScanNote> gone)
        {
            if (prev == null || prev.Decisions == null) return;
            gone.RemoveAll(g =>
            {
                var key = "gone|" + (g.Kind ?? "") + "|" + (g.What ?? "");
                var d = RecipeReview.FindDecision(prev, key);
                return d != null && (d.Gone == "keep" || d.Gone == "remove");
            });
        }

        public static void AddFindingPublic(RecipeSetup st, RecipeFinding f) { AddFinding(st, f); }

        public static string DescribeBlockPublic(RecipeBlock b) { return DescribeBlock(b); }

        public class HandItem
        {
            public string Kind, Type, Tag, Group, Section;
            public bool Required;
        }

        public static List<HandItem> HandItems(Recipe rec)
        {
            var list = new List<HandItem>();
            if (rec == null) return list;
            rec.Fix();
            foreach (var st in rec.Setups.Values)
            {
                foreach (var b in st.Blocks)
                    list.Add(new HandItem { Kind = string.IsNullOrEmpty(b.Tag) ? "block" : "tag", Type = b.Type, Tag = b.Tag, Group = b.Group, Required = b.IsRequired });
                foreach (var g in st.Groups)
                    list.Add(new HandItem { Kind = "group", Group = g.Name, Required = g.IsRequired });
                foreach (var c in st.CustomData)
                    list.Add(new HandItem { Kind = "customData", Section = c.Section, Required = c.IsRequired });
            }
            return list;
        }

        public static bool SameItem(string type, string tag, string group, string section, string kind, RecipeFinding f)
        {
            if (f == null) return false;
            if (kind == "tag") return string.Equals(tag, f.Tag, StringComparison.OrdinalIgnoreCase) && (string.IsNullOrEmpty(f.Type) || string.IsNullOrEmpty(type) || TypeSame(type, f.Type));
            if (kind == "block") return f.Kind == "block" && TypeSame(type, f.Type) && string.Equals(group ?? "", f.Group ?? "", StringComparison.OrdinalIgnoreCase);
            if (kind == "group") return f.Kind == "group" && (string.Equals(group, f.Group, StringComparison.OrdinalIgnoreCase) || LooseGroup(group, f.Group));
            if (kind == "customData") return string.Equals(section, f.Section, StringComparison.OrdinalIgnoreCase);
            return false;
        }

        static void AddFinding(RecipeSetup st, RecipeFinding f)
        {
            if (f.Kind == "block" || f.Kind == "tag" || f.Kind == "name")
            {
                var b = new RecipeBlock
                {
                    Type = f.Type, Subtype = f.Subtype, Name = f.Name, NameContains = f.NameContains,
                    Tag = f.Tag, TagIn = f.Tag == null ? null : (f.TagIn ?? "name"), CdMatchMode = f.CdMatch,
                    Group = f.Group, Required = IsRequiredNeed(f) ? (bool?)null : false, Note = NoteWithNeed(f)
                };
                st.Blocks.Add(b);
            }
            else if (f.Kind == "group")
                st.Groups.Add(new RecipeGroup { Name = f.Group, Required = IsRequiredNeed(f) ? (bool?)null : false, Note = NoteWithNeed(f) });
            else if (f.Kind == "customData")
                st.CustomData.Add(new RecipeCustomData { Section = f.Section, Text = f.Text, Required = IsRequiredNeed(f) ? (bool?)null : false, Note = NoteWithNeed(f) });
            else if (f.Kind == "pbTag")
                st.PbTags.Add(new RecipePbTag { PbName = f.PbName, Required = IsRequiredNeed(f) ? (bool?)null : false, Note = NoteWithNeed(f) });
        }

        public static string Describe(RecipeFinding f)
        {
            if (f.Kind == "tag") return (f.Type ?? "block") + " tagged " + f.Tag + " (" + (f.TagIn ?? "name") + ")";
            if (f.Kind == "block") return (f.Type ?? "block") + (f.Subtype != null ? " subtype " + f.Subtype : "") + (f.NameContains != null ? " name containing " + f.NameContains : "") + (f.Group != null ? " in " + f.Group : "");
            if (f.Kind == "group") return "group " + f.Group;
            if (f.Kind == "customData") return "Custom Data [" + f.Section + "]";
            if (f.Kind == "pbTag") return "PB tag " + f.PbName;
            if (f.Kind == "name") return "block named " + f.Name;
            if (f.Kind == "igc") return "IGC" + (f.Tag != null ? " " + f.Tag : "");
            return f.Kind;
        }

        static string DescribeBlock(RecipeBlock b)
        {
            var p = new List<string>();
            p.Add(b.Type ?? "block");
            if (!string.IsNullOrEmpty(b.Tag)) p.Add("tagged " + b.Tag);
            if (!string.IsNullOrEmpty(b.Name)) p.Add("named " + b.Name);
            if (!string.IsNullOrEmpty(b.Group)) p.Add("in " + b.Group);
            return string.Join(" ", p);
        }

        /// <summary>Stable recipe.json text. Optional scan metadata is stored only in recipe.scan.json so current readers stay unchanged.</summary>
        public static string WriteRecipe(Recipe rec, RecipeScanResult scan, bool generated)
        {
            rec.Fix();
            return rec.ToJson();
        }

        public static bool WriteIfChanged(string path, string text)
        {
            text = text ?? "";
            if (File.Exists(path))
            {
                var old = File.ReadAllText(path);
                if (old == text) return false;
            }
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, text, new UTF8Encoding(false));
            return true;
        }

        /// <summary>Loose compare: a block matches on type alone. Kept for the older drift view.</summary>
        public static void Compare(Recipe recipe, RecipeScanResult scan, out List<string> reproduced, out List<string> missed, out List<string> extra)
        {
            List<string> sr, sm, se;
            Compare(recipe, scan, false, out reproduced, out missed, out extra);
            Compare(recipe, scan, true, out sr, out sm, out se);
        }

        /// <summary>strict = type, tag, tagIn and group must match. Otherwise a block matches on type alone.</summary>
        public static void Compare(Recipe recipe, RecipeScanResult scan, bool strict, out List<string> reproduced, out List<string> missed, out List<string> extra)
        {
            reproduced = new List<string>(); missed = new List<string>(); extra = new List<string>();
            foreach (var item in AllItems(recipe))
            {
                if (!string.IsNullOrEmpty(item.Name)) continue;
                bool hit = scan.Findings.Any(f => strict ? StrictMatch(item, f) : CoversFinding(item, f));
                if (hit) reproduced.Add(item.What);
                else missed.Add(item.What);
            }
            foreach (var f in scan.Confident)
            {
                if (f.Kind == "igc") continue;
                bool hit = AllItems(recipe).Any(item => strict ? StrictMatch(item, f) : CoversFinding(item, f));
                if (!hit) extra.Add(Describe(f));
            }
        }

        static bool StrictMatch(ItemRef item, RecipeFinding f)
        {
            if (f.Kind == "tag")
                return !string.IsNullOrEmpty(item.Tag) && string.Equals(item.Tag, f.Tag, StringComparison.OrdinalIgnoreCase)
                    && (string.IsNullOrEmpty(f.Type) || string.IsNullOrEmpty(item.Type) || TypeSame(item.Type, f.Type))
                    && string.Equals(item.TagIn ?? "name", f.TagIn ?? "name", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(item.Group ?? "", f.Group ?? "", StringComparison.OrdinalIgnoreCase);
            if (f.Kind == "block")
                return item.Kind == "block" && string.IsNullOrEmpty(item.Tag) && TypeSame(item.Type, f.Type)
                    && string.Equals(item.Group ?? "", f.Group ?? "", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(item.Subtype ?? "", f.Subtype ?? "", StringComparison.OrdinalIgnoreCase);
            if (f.Kind == "group") return string.Equals(item.Group, f.Group, StringComparison.OrdinalIgnoreCase) && item.Kind == "group";
            if (f.Kind == "customData") return string.Equals(item.Section, f.Section, StringComparison.OrdinalIgnoreCase);
            if (f.Kind == "pbTag") return item.Kind == "pbTag";
            return false;
        }

        static string PreserveUnknownTopLevel(string original, string rewritten)
        {
            // Keep top-level keys the recipe model does not know, so a user addition survives a generated rewrite.
            foreach (Match m in Regex.Matches(original, "\"([^\"]+)\"\\s*:"))
            {
                var key = m.Groups[1].Value;
                if (key == "code" || key == "name" || key == "setups") continue;
                if (rewritten.IndexOf("\"" + key + "\"", StringComparison.Ordinal) >= 0) continue;
                // Only top-level: the match must sit before "setups" or after the setups object at depth 1. A simple check: key appears at indent of 2 spaces.
                if (!Regex.IsMatch(original, "(?m)^  \"" + Regex.Escape(key) + "\"\\s*:")) continue;
                var value = ExtractTopValue(original, key);
                if (value == null) continue;
                int at = rewritten.LastIndexOf('}');
                if (at < 0) continue;
                rewritten = rewritten.Substring(0, at).TrimEnd() + ",\n  \"" + key + "\": " + value + "\n}\n";
            }
            return rewritten;
        }

        static string ExtractTopValue(string json, string key)
        {
            var m = Regex.Match(json, "(?m)^  \"" + Regex.Escape(key) + "\"\\s*:\\s*");
            if (!m.Success) return null;
            int i = m.Index + m.Length;
            if (i >= json.Length) return null;
            if (json[i] == '"')
            {
                int j = i + 1;
                while (j < json.Length && !(json[j] == '"' && json[j - 1] != '\\')) j++;
                return json.Substring(i, Math.Min(json.Length, j + 1) - i);
            }
            int depth = 0, k = i;
            for (; k < json.Length; k++)
            {
                if (json[k] == '{' || json[k] == '[') depth++;
                else if (json[k] == '}' || json[k] == ']') { if (depth == 0) break; depth--; }
                else if (json[k] == ',' && depth == 0) break;
            }
            return json.Substring(i, k - i).Trim();
        }
    }

    static class RecipeFixExt
    {
        public static void Fix(this Recipe r)
        {
            if (r.Setups == null) r.Setups = new Dictionary<string, RecipeSetup>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in r.Setups.Values) if (s != null) s.Fix();
        }
    }
}
