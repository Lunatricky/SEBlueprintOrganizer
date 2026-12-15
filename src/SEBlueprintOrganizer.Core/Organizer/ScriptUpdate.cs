using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>INI defaults for a script from its optional recipe.json: every setup's customData items for its own sections, combined.</summary>
    public class RecipeDefaults
    {
        public class Item
        {
            public string Section, BlockName, Body;
            public List<KeyValuePair<string, string>> Pairs = new List<KeyValuePair<string, string>>();
        }

        public Project Project;
        public string RecipePath;
        /// <summary>False when the project has no recipe.json: recipe steps are skipped, not errors.</summary>
        public bool HasRecipe;
        public string Error;
        public List<string> SetupNames = new List<string>();
        public List<Item> Items = new List<Item>();
        public List<string> Problems = new List<string>();

        public static RecipeDefaults For(Project p)
        {
            var d = new RecipeDefaults { Project = p, RecipePath = Recipes.PathFor(p) };
            if (!File.Exists(d.RecipePath)) return d;
            d.HasRecipe = true;
            Recipe r;
            try { r = Recipe.Load(d.RecipePath); }
            catch (Exception ex) { d.Error = d.RecipePath + ": " + ex.Message; return d; }
            d.SetupNames = r.Setups.Keys.ToList();
            // Minimal first, then Full, then the named setups: the first value seen for a key wins (they should agree anyway)
            var order = r.Setups.OrderBy(kv => string.Equals(kv.Key, "Minimal", StringComparison.OrdinalIgnoreCase) ? 0 : string.Equals(kv.Key, "Full", StringComparison.OrdinalIgnoreCase) ? 1 : 2);
            foreach (var kv in order)
                foreach (var cd in kv.Value.CustomData ?? new List<RecipeCustomData>())
                {
                    if (string.IsNullOrWhiteSpace(cd.Section)) continue;
                    if (!string.IsNullOrWhiteSpace(cd.Code) && !string.Equals(cd.Code.Trim(), p.Code, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!p.Owns(cd.Section)) { var msg = p.Code + " does not own [" + cd.Section.Trim() + "]; not written"; if (!d.Problems.Contains(msg)) d.Problems.Add(msg); continue; }
                    var key = (cd.BlockName ?? "").Trim();
                    var it = d.Items.FirstOrDefault(x => string.Equals(x.Section, cd.Section.Trim(), StringComparison.OrdinalIgnoreCase) && string.Equals(x.BlockName ?? "", key, StringComparison.OrdinalIgnoreCase));
                    if (it == null) { it = new Item { Section = cd.Section.Trim(), BlockName = key.Length == 0 ? null : key }; d.Items.Add(it); }
                    foreach (var pr in IniSections.BodyPairs(cd.Text))
                        if (!it.Pairs.Any(x => string.Equals(x.Key, pr.Key, StringComparison.OrdinalIgnoreCase))) it.Pairs.Add(pr);
                }
            foreach (var it in d.Items) it.Body = string.Join("\n", it.Pairs.Select(x => x.Key + "=" + x.Value));
            return d;
        }
    }

    public class UpdateOptions
    {
        /// <summary>Project codes to update; null = every open project the blueprint carries.</summary>
        public List<string> Codes;
        /// <summary>Remove the script's own sections first, so they are rewritten from the INI defaults (open decision: reset toggle).</summary>
        public bool ResetOwnSections;
        /// <summary>Empty the Custom Data of every block first (explicit opt-in).</summary>
        public bool WipeAll;
        /// <summary>Overwrite a PB holding another script's stamp.</summary>
        public bool Force;
        /// <summary>Plan only: nothing is written.</summary>
        public bool DryRun;
        /// <summary>Use these files instead of the MDK deploy output (code -> script.cs), for tests.</summary>
        public Dictionary<string, string> ScriptPaths;
        /// <summary>Find grids: PBs (by #N) to tag for a code before the update, in the same pass and snapshot. The name is reset to the
        /// default block name plus the tag, like Assign script. Picked PBs may hold an older or unstamped copy of the script.</summary>
        public Dictionary<string, List<int>> TagPicks;
        /// <summary>A picked PB that carries another open project's tag gets this project's tag instead (the user confirmed).</summary>
        public bool ReplaceOtherTags;
        /// <summary>v13: Custom Data values edited in the Update scripts dialog: blueprint folder -> overrides (block ordinal, section, key, value).
        /// Written once, after the snapshot, only on that block of that blueprint; never stored anywhere else.</summary>
        public Dictionary<string, List<CdOverride>> Overrides;
        /// <summary>v14: remove the projections nested inside projections first (after the snapshot, with the scripts), so only first-level
        /// projected PBs are updated. On by default.</summary>
        public bool StripNested = true;
        /// <summary>v14: also offer untagged PBs that run a version of the script (content match); exact / stamped / likely ones are selected.</summary>
        public bool MatchUntagged = true;
        /// <summary>v14: the PBs chosen in the dialog per blueprint folder ("FS#3", PB numbers after the nested projections are stripped).
        /// A folder that is not listed gets the default selection.</summary>
        public Dictionary<string, List<string>> PbPicks;

        public UpdateOptions Copy() { return (UpdateOptions)MemberwiseClone(); }
    }

    public class CdMergeRow
    {
        public string Code, Section, Block, Key, Current, Default, Result;
        public bool Fill, Fresh;
        /// <summary>v13: the block in the blueprint (index in AllBlocks), whether it is one of the script's PBs (tagged or its projected copy), and the
        /// value that will be written when nothing is edited (the player's value, or the default when the key is missing).</summary>
        public int Ordinal = -1;
        public bool OnPb;
        public string Value;
        /// <summary>v14: a script PB inside a projection (shown under its script, "in Projector Bay"), its projector and PB number.</summary>
        public bool Projected;
        public string Projector;
        public int Pb = -1;
    }

    /// <summary>v14: a PB Update scripts can write a script to: tagged, a projected copy of a tagged one, or found by its program (ScriptMatch).</summary>
    public class PbCandidate
    {
        public string Code, Name, Projector, Reason;
        /// <summary>Why it is not selected by default (null when it is).</summary>
        public string Why;
        /// <summary>PB number (#N) after the nested projections are stripped.</summary>
        public int Pb;
        public bool Projected, Tagged, OnMainGrid, DefaultSelected, Selected;
        /// <summary>A projected copy of the ship's main grid (whole-ship projection).</summary>
        public bool ShipCopy;
        /// <summary>Content match (null for a tagged PB or the projected copy of one).</summary>
        public ScriptMatch.Result Match;
        public int Pct { get { return Match == null ? 100 : (int)Math.Round(Match.Score * 100); } }
        public string Key { get { return Code + "#" + Pb; } }
        public string Where { get { return Projected ? "in Projector " + Projector : "live"; } }
        public string Label { get { return Name + (Projected ? " (in Projector " + Projector + ")" : ""); } }
        public string Kind { get { return Match == null ? (Tagged ? "tagged" : "copy") : Match.Kind == ScriptMatch.Kind.Exact ? "exact" : Match.Kind == ScriptMatch.Kind.Stamp ? "stamp" : Match.IsLikely ? "likely" : "possible"; } }

        public static PbCandidate Of(PbBlock b, string code, ScriptMatch.Result m, string reason, bool selected, string why)
        {
            return new PbCandidate { Code = code, Pb = b.Index, Name = b.DisplayName, Projector = b.Projector, Projected = b.Projected, OnMainGrid = b.OnMainGrid, Tagged = m == null && reason.StartsWith("tagged"), Match = m, Reason = reason, DefaultSelected = selected, Why = why };
        }

        /// <summary>"2 possible matches, 1 projected copy of the ship listed" for a script with nothing selected.</summary>
        public static string ListedText(IEnumerable<PbCandidate> list)
        {
            var l = list.ToList();
            var parts = new List<string>();
            int pos = l.Count(c => c.Match != null && !c.Match.IsLikely), ship = l.Count(c => c.ShipCopy), better = l.Count(c => c.Why != null && c.Why.Contains("better")), other = l.Count - pos - ship - better;
            if (pos > 0) parts.Add(Plural.N(pos, "possible match", "possible matches"));
            if (ship > 0) parts.Add(Plural.N(ship, "projected copy of the ship", "projected copies of the ship"));
            if (better > 0) parts.Add(Plural.N(better, "PB another script matches better", "PBs another script matches better"));
            if (other > 0) parts.Add(Plural.N(other, "PB left out", "PBs left out"));
            return string.Join(", ", parts) + " listed; select them to update";
        }

        public override string ToString() { return (Selected ? "[x] " : "[ ] ") + "#" + Pb + " " + Label + "  " + Reason + (!Selected && Why != null ? "  - " + Why : Selected && !DefaultSelected ? "  - selected (not by default)" : !Selected && DefaultSelected ? "  - left out (selected by default)" : ""); }
    }

    public class CodeUpdate
    {
        public string Code, Name, Status, Message, Stamp;
        public List<string> Blocks = new List<string>();
        public bool RecipeSkipped;
        /// <summary>PBs tagged in this update (Find grids).</summary>
        public int Tagged;
        public string RecipeNote;
        public int OwnedKeys, MissingKeys;
        public List<string> FreshSections = new List<string>();
        /// <summary>v14: every PB listed for this script with its reason and whether it is selected.</summary>
        public List<PbCandidate> Candidates = new List<PbCandidate>();
        public bool Ok { get { return Status == "Updated" || Status == "Preview"; } }
        public string CdSummary { get { return RecipeSkipped ? "no recipe.json: INI defaults skipped" : MissingKeys == 0 ? (OwnedKeys == 0 ? "no owned keys in recipe" : "owned keys complete") : OwnedKeys + " owned keys, " + MissingKeys + " missing"; } }
    }

    public class GridUpdateResult
    {
        public string Dir, Name, RelPath;
        /// <summary>Updated | Preview | Skipped | Failed</summary>
        public string Status;
        public string Message;
        public SnapshotInfo Snapshot;
        public bool Restored;
        /// <summary>v13: edited Custom Data values written.</summary>
        public int Edited;
        /// <summary>v14: nested projections stripped (or to strip, in a preview): the outermost ones, all of them, their projected blocks.</summary>
        public int NestedStripped, NestedProjections, NestedBlocks;
        public string NestedText { get { return NestedStripped == 0 ? "no nested projections" : Plural.N(NestedStripped, "nested projection") + (NestedProjections > NestedStripped ? " (" + NestedProjections + " with the ones inside them)" : "") + ", " + NestedBlocks.ToString("N0") + (NestedBlocks == 1 ? " projected block" : " projected blocks"); } }
        public List<CodeUpdate> Codes = new List<CodeUpdate>();
        public List<CdMergeRow> Merge = new List<CdMergeRow>();
        public bool Ok { get { return Status == "Updated" || Status == "Preview" || Status == "Linked" || Status == "Unlinked" || Status == "Unchanged"; } }
        public override string ToString() { return (RelPath ?? Name) + ": " + Status + (string.IsNullOrEmpty(Message) ? "" : " - " + Message); }
    }

    /// <summary>
    /// Update scripts: pushes the current local builds into each script's tagged programmable blocks. Per blueprint: save the scripts' own
    /// Custom Data sections, snapshot to .history, write the scripts, merge the owned Custom Data (only missing keys get the INI default,
    /// existing player values and key order stay), check by reading the file back, restore from the snapshot if a check fails.
    /// Every blueprint is independent (bulk update = one call per grid).
    /// </summary>
    public class ScriptUpdater
    {
        /// <summary>One write at a time to any blueprint (Update scripts, tagging, projection cleaner, thumbnails).</summary>
        internal static readonly object WriteLock = new object();
        public readonly AppSettings S;
        public readonly HistoryStore History;
        readonly Pusher _pusher;
        /// <summary>Family name for the snapshot of a blueprint folder (the window passes the index's family).</summary>
        public Func<string, string> FamilyOf;

        public ScriptUpdater(AppSettings s, HistoryStore history)
        {
            S = s; History = history; _pusher = new Pusher(s) { History = history };
        }

        /// <summary>Update every blueprint in turn. codesFor (optional) gives the scripts to update on each one (null = the options' codes);
        /// all scripts of one blueprint are written in one pass with one snapshot.</summary>
        public List<GridUpdateResult> UpdateAll(IEnumerable<string> dirs, UpdateOptions o, Action<GridUpdateResult> progress = null, Func<string, List<string>> codesFor = null, Action<int, string> starting = null)
        {
            var res = new List<GridUpdateResult>();
            var i = 0;
            foreach (var d in dirs)
            {
                GridUpdateResult r;
                if (starting != null) starting(i, d);   // v13: the status bar says which blueprint is being updated before the work starts
                i++;
                try
                {
                    var oo = o;
                    var cf = codesFor == null ? null : codesFor(d);
                    if (cf != null) { oo = o.Copy(); oo.Codes = cf; }
                    r = Update(d, oo);
                }
                catch (Exception ex) { r = new GridUpdateResult { Dir = d, Name = Path.GetFileName(d), Status = "Failed", Message = ex.Message }; }
                res.Add(r);
                if (progress != null) progress(r);
            }
            return res;
        }

        public GridUpdateResult Preview(string dir, UpdateOptions o)
        {
            var p = o.Copy(); p.DryRun = true;
            return Update(dir, p);
        }

        class Plan
        {
            public Project P;
            public PreparedScript Ps;
            public List<PbBlock> Targets;
            public RecipeDefaults Defaults;
            public CodeUpdate Result;
            /// <summary>v14: targets whose name carries the tag (checked after the update); content-matched PBs keep their name.</summary>
            public HashSet<int> Tagged = new HashSet<int>();
        }

        static string RelOf(AppSettings s, string dir) { return LibraryScan.RelPath(AppSettings.Expand(s.BlueprintsDir), dir); }

        public GridUpdateResult Update(string dir, UpdateOptions o)
        {
            dir = Path.GetFullPath(dir).TrimEnd('\\', '/');
            var r = new GridUpdateResult { Dir = dir, Name = Path.GetFileName(dir), RelPath = RelOf(S, dir) };
            lock (WriteLock)
            {
                BlueprintFile bp = null, chk = null;
                byte[] original = null;
                bool written = false;
                var ovr = OverridesFor(o, dir);
                try
                {
                    bp = BlueprintFile.Load(dir);
                    original = bp.OriginalBytes;
                    // ---- Find grids: tag the picked PBs first (same DOM, same snapshot); their numbers are those of the file as it is
                    var pickedByCode = TagPicked(bp, o, r);
                    var pickedEls = pickedByCode.ToDictionary(kv => kv.Key, kv => kv.Value.Select(i => bp.Pbs[i].El).ToList(), StringComparer.OrdinalIgnoreCase);
                    // ---- v14: strip the nested projections in memory (written with the scripts, after the snapshot); only first-level projected PBs remain
                    if (o.StripNested)
                    {
                        var st = Projections.StripNested(bp, true);
                        r.NestedStripped = st.Removed; r.NestedProjections = st.Nested; r.NestedBlocks = st.Blocks;
                        if (st.Removed > 0) bp.Rescan();
                    }
                    var doc = bp;
                    pickedByCode = pickedEls.ToDictionary(kv => kv.Key, kv => kv.Value.Select(el => doc.Pbs.FindIndex(b => b.El == el)).Where(i => i >= 0).ToList(), StringComparer.OrdinalIgnoreCase);

                    var sigs = new Dictionary<int, ScriptMatch.Sig>();
                    Func<PbBlock, ScriptMatch.Sig> sigOf = b => { ScriptMatch.Sig sg; if (!sigs.TryGetValue(b.Index, out sg)) sigs[b.Index] = sg = string.IsNullOrWhiteSpace(b.Program) ? null : ScriptMatch.Compute(b.Program); return sg; };
                    var prepared = new Dictionary<string, PreparedScript>(StringComparer.OrdinalIgnoreCase);
                    var prepErrors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    Func<string, PreparedScript> prep = c =>
                    {
                        PreparedScript x;
                        if (prepared.TryGetValue(c, out x)) return x;
                        if (prepErrors.ContainsKey(c)) return null;
                        try { string sp = null; if (o.ScriptPaths != null) o.ScriptPaths.TryGetValue(c, out sp); x = _pusher.Prepare(c, sp); prepared[c] = x; return x; }
                        catch (Exception ex) { prepErrors[c] = ex.Message; return null; }
                    };
                    var codes = o.Codes != null ? o.Codes.Select(c => c.Trim().ToUpperInvariant()).Distinct().ToList() : CarriedCodes(bp, dir, o, prep, sigOf);
                    if (o.Codes == null) foreach (var c in pickedByCode.Keys) if (!codes.Contains(c)) codes.Add(c);
                    if (codes.Count == 0) { r.Status = "Skipped"; r.Message = "no open project's tag, stamp, notes-file script or matching program in this blueprint"; return Done(r); }

                    // ---- v14: untagged PBs running a version of a script (the Find blueprints matcher), each PB offered to its best script
                    var matches = o.MatchUntagged ? MatchUntagged(bp, codes, prep, sigOf) : new Dictionary<int, Dictionary<string, ScriptMatch.Result>>();
                    var picks = PicksFor(o, dir);

                    // ---- plan every script
                    var plans = new List<Plan>();
                    foreach (var code in codes)
                    {
                        var cu = new CodeUpdate { Code = code };
                        r.Codes.Add(cu);
                        var p = S.Find(code);
                        if (p == null) { cu.Status = "Skipped"; cu.Message = code + " is not an open project"; continue; }
                        cu.Name = p.Name;
                        var ps = prep(code);
                        if (ps == null) { cu.Status = "Failed"; string pe; cu.Message = prepErrors.TryGetValue(code, out pe) ? pe : "the script could not be read"; continue; }
                        cu.Stamp = ps.Git.Sha;
                        List<int> picked;
                        if (!pickedByCode.TryGetValue(code, out picked)) picked = new List<int>();
                        cu.Candidates = Candidates(bp, p, matches, picked, picks);
                        var targets = cu.Candidates.Where(c => c.Selected).Select(c => bp.Pbs[c.Pb]).ToList();
                        if (targets.Count == 0)
                        {
                            cu.Status = "Skipped";
                            cu.Message = cu.Candidates.Count == 0 ? "no PB tagged " + p.PbTag + (o.MatchUntagged ? " and no PB runs a version of it" : "") : "nothing selected (" + PbCandidate.ListedText(cu.Candidates) + ")";
                            continue;
                        }
                        // a PB the user picked in Find grids may hold another stamp (an old fork): picking it is the confirmation
                        var conflicts = targets.Where(t => t.StampCode != null && t.StampCode != code && !picked.Contains(t.Index)).ToList();
                        if (conflicts.Count > 0 && !o.Force) { cu.Status = "Skipped"; cu.Message = string.Join(", ", conflicts.Select(t => "'" + t.DisplayName + "' holds a " + t.StampCode + " script")) + " (use force to overwrite)"; continue; }
                        cu.Blocks = targets.Select(t => t.Label).ToList();
                        if (picked.Count > 0) cu.Tagged = picked.Count;
                        var defs = RecipeDefaults.For(p);
                        if (!defs.HasRecipe) { cu.RecipeSkipped = true; cu.RecipeNote = "no recipe.json: recipe steps and INI defaults skipped (not an error)"; }
                        else if (defs.Error != null) { cu.RecipeSkipped = true; cu.RecipeNote = "recipe.json unreadable: " + defs.Error; }
                        plans.Add(new Plan { P = p, Ps = ps, Targets = targets, Defaults = defs, Result = cu, Tagged = new HashSet<int>(targets.Where(t => t.HasTag(p.PbTag)).Select(t => t.Index)) });
                    }
                    if (plans.Count == 0) { r.Status = r.Codes.Any(c => c.Status == "Failed") ? "Failed" : "Skipped"; r.Message = string.Join("; ", r.Codes.Select(c => c.Code + ": " + c.Message)); return Done(r); }

                    // ---- Custom Data plan (preview rows) on the text as it is now
                    foreach (var pl in plans) PlanMerge(bp, pl, o, r.Merge);
                    foreach (var pl in plans)
                    {
                        var rows = r.Merge.Where(m => m.Code == pl.P.Code).ToList();
                        pl.Result.OwnedKeys = rows.Count; pl.Result.MissingKeys = rows.Count(m => m.Fill);
                    }
                    if (o.DryRun)
                    {
                        foreach (var pl in plans) { pl.Result.Status = "Preview"; pl.Result.Message = "would push " + pl.Ps.Stamp.Substring(3) + " to " + string.Join(", ", pl.Result.Blocks) + (pl.Result.Tagged > 0 ? " (tagging " + Plural.N(pl.Result.Tagged, "PB") + " first)" : ""); }
                        r.Status = "Preview"; r.Message = Plural.N(plans.Count, "script") + " would be pushed" + (r.NestedStripped > 0 ? "; will strip " + r.NestedText + " first" : "");
                        return r;
                    }

                    // ---- save owned sections, snapshot
                    var all = bp.AllBlocks().ToList();
                    var saved = new List<SavedSection>();
                    for (int i = 0; i < all.Count; i++)
                    {
                        var text = BlueprintFile.GetCustomData(all[i]) ?? "";
                        if (text.Length == 0) continue;
                        foreach (var sec in IniSections.SectionNames(text))
                            if (plans.Any(pl => pl.P.Owns(sec)))
                                saved.Add(new SavedSection { Block = BlueprintFile.BlockLabel(all[i]), Ordinal = i, Section = sec, Text = SectionText(text, sec) });
                    }
                    r.Snapshot = History.Snapshot(dir, "Before Update scripts (" + string.Join(", ", plans.Select(x => x.P.Code)) + ")", FamilyOf != null ? FamilyOf(dir) : null, saved);

                    // ---- write
                    var before = all.Select(b => BlueprintFile.GetCustomData(b) ?? "").ToList();
                    if (o.WipeAll)
                        foreach (var b in all) if (BlueprintFile.ClearCustomData(b)) Log.Warn(bp.Name + ": wiped all Custom Data of '" + BlueprintFile.BlockLabel(b) + "'");
                    if (o.ResetOwnSections)
                        foreach (var pl in plans)
                            foreach (var b in all)
                            {
                                if (pl.P.OwnsWholePb && pl.Targets.Any(t => t.El == b)) BlueprintFile.ClearCustomData(b);
                                else if (pl.P.Sections.Count > 0) BlueprintFile.RemoveCustomDataSections(b, pl.P.Sections);
                            }
                    var appliedOvr = new HashSet<CdOverride>();
                    var badOvr = ovr.Where(x => x.Problem != null || CdEdits.ProblemOfValue(x.Value) != null).ToList();
                    if (badOvr.Count > 0) throw new InvalidOperationException("edited values cannot be written: " + string.Join(", ", badOvr) + " (nothing written)");
                    foreach (var pl in plans)
                    {
                        foreach (var t in pl.Targets) t.SetProgram(pl.Ps.Text);
                        if (pl.Result.RecipeSkipped) continue;
                        foreach (var it in pl.Defaults.Items)
                            foreach (var el in TargetsFor(bp, all, pl, it))
                            {
                                int ord = all.IndexOf(el);
                                var cur = BlueprintFile.GetCustomData(el) ?? "";
                                bool freshBefore = IniSections.KeysOf(ord >= 0 ? before[ord] : cur, it.Section) == null;
                                IniSections.MergeResult mr;
                                var nt = IniSections.Merge(cur, it.Section, it.Body, false, out mr);
                                if (mr != IniSections.MergeResult.Unchanged) BlueprintFile.SetCustomData(el, nt);
                                // v13: values edited in the dialog: this block only, keys of this section the script owns only
                                foreach (var ov in ovr.Where(x => x.Ordinal == ord && string.Equals(x.Section, it.Section, StringComparison.OrdinalIgnoreCase) && it.Pairs.Any(p => string.Equals(p.Key, x.Key, StringComparison.OrdinalIgnoreCase))))
                                {
                                    BlueprintFile.SetCustomData(el, IniSections.SetValue(BlueprintFile.GetCustomData(el) ?? "", it.Section, ov.Key, ov.Value));
                                    appliedOvr.Add(ov);
                                }
                                if ((freshBefore || o.ResetOwnSections || o.WipeAll) && !pl.Result.FreshSections.Contains(it.Section, StringComparer.OrdinalIgnoreCase)) pl.Result.FreshSections.Add(it.Section);
                            }
                    }
                    var lost = ovr.Where(x => !appliedOvr.Contains(x)).ToList();
                    if (lost.Count > 0) throw new InvalidOperationException("edited values no longer match the blueprint: " + string.Join(", ", lost) + " (nothing written)");
                    r.Edited = appliedOvr.Count;
                    written = true;
                    bp.Save();
                    var b5 = bp.B5Path;
                    bool hadB5 = File.Exists(b5);
                    if (hadB5) File.Delete(b5);
                    var checks = plans.Select(pl => new { pl, idx = pl.Targets.Select(t => t.Index).ToList() }).ToList();
                    bp.Release(); bp = null; Mem.Release();

                    // ---- post-push checks (read back)
                    chk = BlueprintFile.Load(dir);
                    var chkAll = chk.AllBlocks().ToList();
                    foreach (var c in checks)
                    {
                        foreach (var i in c.idx)
                        {
                            var pb = chk.Pbs[i];
                            if (pb.Program != c.pl.Ps.Text) throw new InvalidDataException("check failed: script read back from '" + pb.DisplayName + "' differs from what was written");
                            if (c.pl.Tagged.Contains(i) && !pb.HasTag(c.pl.P.PbTag)) throw new InvalidDataException("check failed: '" + pb.DisplayName + "' has no " + c.pl.P.PbTag + " tag after the update");
                        }
                        if (c.pl.Result.RecipeSkipped) continue;
                        foreach (var it in c.pl.Defaults.Items)
                            foreach (var el in TargetsFor(chk, chkAll, c.pl, it, c.idx))
                            {
                                var pairs = IniSections.Pairs(BlueprintFile.GetCustomData(el) ?? "", it.Section);
                                var label = BlueprintFile.BlockLabel(el);
                                var ordc = chkAll.IndexOf(el);
                                if (pairs == null) throw new InvalidDataException("check failed: [" + it.Section + "] missing in '" + label + "' after the update");
                                foreach (var kv in it.Pairs)
                                {
                                    var have = pairs.FirstOrDefault(x => string.Equals(x.Key, kv.Key, StringComparison.OrdinalIgnoreCase));
                                    if (have.Key == null) throw new InvalidDataException("check failed: [" + it.Section + "] " + kv.Key + " missing in '" + label + "'");
                                    var ovc = ovr.FirstOrDefault(x => x.Ordinal == ordc && string.Equals(x.Section, it.Section, StringComparison.OrdinalIgnoreCase) && string.Equals(x.Key, kv.Key, StringComparison.OrdinalIgnoreCase));
                                    if (ovc != null) { if (have.Value != ovc.Value.Trim()) throw new InvalidDataException("check failed: edited [" + it.Section + "] " + kv.Key + " in '" + label + "' reads back " + have.Value + ", not " + ovc.Value); continue; }
                                    // INI defaults are only checked on a fresh install; existing player values win
                                    if (c.pl.Result.FreshSections.Contains(it.Section, StringComparer.OrdinalIgnoreCase) && have.Value != kv.Value)
                                        throw new InvalidDataException("check failed: fresh install of [" + it.Section + "] in '" + label + "' has " + kv.Key + "=" + have.Value + ", default is " + kv.Value);
                                }
                            }
                    }
                    if (File.Exists(b5)) throw new IOException("check failed: bp.sbcB5 still exists");
                    if (r.NestedStripped > 0 && Projections.List(chk, false).Any(x => x.HasProjection && x.Nested)) throw new InvalidDataException("check failed: a nested projection is still there");
                    chk.Release(); chk = null; Mem.Release();

                    // ---- sidecar
                    string scNote = RecordInSidecar(dir, plans);
                    foreach (var pl in plans)
                    {
                        pl.Result.Status = "Updated";
                        pl.Result.Message = "pushed " + pl.Ps.Stamp.Substring(3) + " to " + string.Join(", ", pl.Result.Blocks) + (pl.Result.Tagged > 0 ? " (" + Plural.N(pl.Result.Tagged, "PB") + " tagged)" : "") + (pl.Result.RecipeSkipped ? "; " + pl.Result.RecipeNote : pl.Result.MissingKeys > 0 ? "; " + Plural.N(pl.Result.MissingKeys, "missing key") + " filled" : "");
                    }
                    var skipped = r.Codes.Where(c => c.Status == "Skipped" || c.Status == "Failed").ToList();
                    r.Status = "Updated";
                    r.Message = string.Join(", ", plans.Select(x => x.P.Code)) + " updated (" + (r.Edited > 0 ? Plural.N(r.Edited, "edited value") + ", " : "") + "snapshot " + r.Snapshot.ArchiveName + (r.NestedStripped > 0 ? ", " + Plural.N(r.NestedStripped, "nested projection") + " stripped" : "") + (hadB5 ? ", bp.sbcB5 deleted" : "") + scNote + ")" + (skipped.Count > 0 ? "; " + string.Join("; ", skipped.Select(c => c.Code + " " + c.Status.ToLowerInvariant() + ": " + c.Message)) : "");
                    return Done(r);
                }
                catch (Exception ex)
                {
                    r.Status = "Failed"; r.Message = ex.Message;
                    if (bp != null) { bp.Release(); bp = null; }
                    if (chk != null) { chk.Release(); chk = null; }
                    Mem.Release();
                    if (written)
                    {
                        try
                        {
                            if (r.Snapshot != null) { History.Restore(r.Snapshot, dir, false); r.Message += " (restored from snapshot " + r.Snapshot.ArchiveName + ")"; }
                            else { File.WriteAllBytes(Path.Combine(dir, "bp.sbc"), original); r.Message += " (bp.sbc restored)"; }
                            r.Restored = true;
                        }
                        catch (Exception rex) { r.Message += " (RESTORE FAILED: " + rex.Message + (r.Snapshot != null ? "; snapshot " + r.Snapshot.ArchivePath : "") + ")"; }
                    }
                    foreach (var c in r.Codes.Where(c => c.Status == null)) { c.Status = "Failed"; c.Message = ex.Message; }
                    return Done(r);
                }
                finally
                {
                    if (bp != null) bp.Release();
                    if (chk != null) chk.Release();
                }
            }
        }

        /// <summary>Renames the TagPicks PBs to their default name + the project's tag. Returns code -> picked PB numbers. Throws when a
        /// picked PB carries another open project's tag and ReplaceOtherTags is off (nothing is written then).</summary>
        Dictionary<string, List<int>> TagPicked(BlueprintFile bp, UpdateOptions o, GridUpdateResult r)
        {
            var res = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
            if (o.TagPicks == null) return res;
            foreach (var kv in o.TagPicks)
            {
                var p = S.Find(kv.Key);
                if (p == null) throw new ArgumentException(kv.Key + " is not an open project");
                var list = new List<int>();
                foreach (var i in kv.Value.Distinct().OrderBy(x => x))
                {
                    if (i < 0 || i >= bp.Pbs.Count) throw new ArgumentException("no PB #" + i + " (this blueprint has " + bp.Pbs.Count + " PBs)");
                    var b = bp.Pbs[i];
                    var other = S.Projects.Where(x => x.Code != p.Code && b.HasTag(x.PbTag)).Select(x => x.Code).ToList();
                    if (other.Count > 0 && !o.ReplaceOtherTags) throw new InvalidOperationException("PB #" + i + " '" + b.DisplayName + "' carries " + string.Join(", ", other) + " (confirm the replacement)");
                    var nn = PbTagging.TaggedName(b, p.PbTag);
                    if (b.DisplayName != nn && !(other.Count == 0 && b.HasTag(p.PbTag))) b.SetCustomName(nn);
                    list.Add(i);
                }
                if (list.Count > 0) res[p.Code] = list;
            }
            return res;
        }

        /// <summary>v13: the dialog's edited values for this blueprint folder (empty list when none).</summary>
        static List<CdOverride> OverridesFor(UpdateOptions o, string dir)
        {
            if (o == null || o.Overrides == null) return new List<CdOverride>();
            foreach (var kv in o.Overrides)
                if (kv.Value != null && string.Equals(CdEdits.Norm(kv.Key), dir, StringComparison.OrdinalIgnoreCase)) return kv.Value.Where(x => x != null).ToList();
            return new List<CdOverride>();
        }

        /// <summary>The scripts of a blueprint when none are named: tags in PB names, the build stamp of an untagged PB, the notes file's
        /// "scripts" list, and (v14) an untagged PB that runs an exact, stamped or likely version of an open project. Project order.</summary>
        List<string> CarriedCodes(BlueprintFile bp, string dir, UpdateOptions o, Func<string, PreparedScript> prep, Func<PbBlock, ScriptMatch.Sig> sigOf)
        {
            var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in S.Projects)
                if (bp.Pbs.Any(b => b.HasTag(p.PbTag))) codes.Add(p.Code);
            foreach (var b in bp.Pbs)
                if (b.StampCode != null && S.Find(b.StampCode) != null && !S.Projects.Any(p => b.HasTag(p.PbTag))) codes.Add(b.StampCode);
            try
            {
                string err;
                var sc = Sidecar.TryLoad(dir, out err);
                if (sc != null && sc.Scripts != null) foreach (var c in sc.Scripts) { var cc = (c ?? "").Trim().ToUpperInvariant(); if (S.Find(cc) != null) codes.Add(cc); }
            }
            catch (Exception ex) { Log.Warn(Path.GetFileName(dir) + ": notes file not read for its scripts: " + ex.Message); }
            if (o.MatchUntagged)
            {
                var rest = S.Projects.Select(p => p.Code).Where(c => !codes.Contains(c)).ToList();
                if (rest.Count > 0)
                {
                    var m = MatchUntagged(bp, rest, prep, sigOf);
                    foreach (var c in rest) if (m.Values.Any(d => { ScriptMatch.Result x; return d.TryGetValue(c, out x) && x.IsLikely; })) codes.Add(c);
                }
            }
            return S.Projects.Select(p => p.Code).Where(codes.Contains).Distinct().ToList();
        }

        /// <summary>v14: untagged PB number -> script code -> match, for the PBs that run an exact, stamped, likely or possible version of a script
        /// (ScriptMatch, the Find blueprints matcher). A PB tagged for any open project, or stamped by another open project, is left out.</summary>
        Dictionary<int, Dictionary<string, ScriptMatch.Result>> MatchUntagged(BlueprintFile bp, IEnumerable<string> codes, Func<string, PreparedScript> prep, Func<PbBlock, ScriptMatch.Sig> sigOf)
        {
            var res = new Dictionary<int, Dictionary<string, ScriptMatch.Result>>();
            var scripts = new List<KeyValuePair<string, ScriptMatch.Sig>>();
            foreach (var c in codes)
            {
                if (S.Find(c) == null) continue;
                var ps = prep(c);
                if (ps != null) scripts.Add(new KeyValuePair<string, ScriptMatch.Sig>(c, ScriptMatch.Compute(ps.Text)));
            }
            if (scripts.Count == 0) return res;
            foreach (var b in bp.Pbs)
            {
                if (S.Projects.Any(p => b.HasTag(p.PbTag))) continue;
                var stamp = b.StampCode;
                bool otherStamp = stamp != null && S.Find(stamp) != null;
                var sg = sigOf(b);
                if (sg == null || sg.Empty) continue;
                foreach (var s in scripts)
                {
                    if (otherStamp && !string.Equals(stamp, s.Key, StringComparison.OrdinalIgnoreCase)) continue;
                    var m = ScriptMatch.Compare(s.Value, sg, stamp, s.Key);
                    if (m.Kind == ScriptMatch.Kind.None) continue;
                    Dictionary<string, ScriptMatch.Result> d;
                    if (!res.TryGetValue(b.Index, out d)) res[b.Index] = d = new Dictionary<string, ScriptMatch.Result>(StringComparer.OrdinalIgnoreCase);
                    d[s.Key] = m;
                }
            }
            return res;
        }

        /// <summary>
        /// v14: the PBs this script can be written to and which are selected by default: tagged PBs and the projected copies of tagged ones (as
        /// before), then untagged PBs found by content: exact, build stamp and likely are selected, possible ones only listed, and a PB another
        /// script of this update matches better is listed for that one. When the script runs on the live main grid (the ship's own script, e.g.
        /// FS, MS), its PBs on a projected copy of the main grid (whole-ship projection: same grid name as the main grid, or a PB with the name and
        /// position of one on the main grid) are not selected by default: they do not run in a printed missile. picks (the dialog's choice for this blueprint) replaces the defaults; PBs picked in Find
        /// blueprints are always selected.
        /// </summary>
        static List<PbCandidate> Candidates(BlueprintFile bp, Project p, Dictionary<int, Dictionary<string, ScriptMatch.Result>> matches, List<int> picked, HashSet<string> picks)
        {
            var code = p.Code;
            var list = new List<PbCandidate>();
            var tagged = bp.Pbs.Where(b => b.HasTag(p.PbTag)).ToList();
            var withCopies = tagged.Count == 0 ? tagged : Pusher.WithProjectedCopies(bp, tagged, tagged);
            foreach (var b in withCopies.GroupBy(x => x.Index).Select(g => g.First()).OrderBy(x => x.Index))
                list.Add(PbCandidate.Of(b, code, null, b.HasTag(p.PbTag) ? "tagged " + p.PbTag : "projected copy of a tagged PB", true, null));
            foreach (var kv in matches.OrderBy(k => k.Key))
            {
                ScriptMatch.Result m;
                if (!kv.Value.TryGetValue(code, out m) || list.Any(c => c.Pb == kv.Key)) continue;
                var best = kv.Value.OrderByDescending(x => x.Value.Score).ThenBy(x => string.Equals(x.Key, code, StringComparison.OrdinalIgnoreCase) ? 0 : 1).First();
                string why = null;
                if (!string.Equals(best.Key, code, StringComparison.OrdinalIgnoreCase) && best.Value.Score > m.Score) why = best.Key + " matches it better (" + Math.Round(best.Value.Score * 100) + "%): not selected";
                else if (!m.IsLikely) why = "possible match: listed, not selected";
                list.Add(PbCandidate.Of(bp.Pbs[kv.Key], code, m, m.Text, why == null, why));
            }
            var mainName = bp.MainGridName;
            var mainPbs = bp.Pbs.Where(b => b.OnMainGrid).ToList();
            // only for the ship's own script: one that runs on the live main grid (a missile blueprint that prints copies of itself keeps them)
            bool shipScript = list.Any(c => !c.Projected && c.OnMainGrid && c.DefaultSelected);
            foreach (var c in list.Where(c => shipScript && c.Projected && c.DefaultSelected))
            {
                var b = bp.Pbs[c.Pb];
                bool copy = (mainName != null && string.Equals(b.GridName, mainName, StringComparison.Ordinal)) || mainPbs.Any(x => x.Position.Length > 0 && x.Position == b.Position && x.DisplayName == b.DisplayName);
                if (copy) { c.DefaultSelected = false; c.ShipCopy = true; c.Why = "projected copy of the ship's main grid (whole-ship projection): not selected"; }
            }
            foreach (var c in list) c.Selected = picks != null ? picks.Contains(c.Key) : c.DefaultSelected;
            foreach (var c in list) if (picked.Contains(c.Pb)) c.Selected = true;
            return list;
        }

        /// <summary>v14: the dialog's PB choice for this blueprint folder ("FS#3"), or null for the defaults.</summary>
        static HashSet<string> PicksFor(UpdateOptions o, string dir)
        {
            if (o == null || o.PbPicks == null) return null;
            foreach (var kv in o.PbPicks)
                if (kv.Value != null && string.Equals(CdEdits.Norm(kv.Key), dir, StringComparison.OrdinalIgnoreCase)) return new HashSet<string>(kv.Value.Select(x => x.Trim()), StringComparer.OrdinalIgnoreCase);
            return null;
        }

        static IEnumerable<XmlElement> TargetsFor(BlueprintFile bp, List<XmlElement> all, Plan pl, RecipeDefaults.Item it, List<int> pbIdx = null)
        {
            if (!string.IsNullOrWhiteSpace(it.BlockName))
                return all.Where(b => { var cn = BlueprintFile.ChildEl(b, "CustomName"); return cn != null && string.Equals(cn.InnerText.Trim(), it.BlockName, StringComparison.OrdinalIgnoreCase); }).ToList();
            var idx = pbIdx ?? pl.Targets.Select(t => t.Index).ToList();
            return idx.Select(i => bp.Pbs[i].El).ToList();
        }

        static void PlanMerge(BlueprintFile bp, Plan pl, UpdateOptions o, List<CdMergeRow> rows)
        {
            if (pl.Result.RecipeSkipped) return;
            var all = bp.AllBlocks().ToList();
            var pbOf = new Dictionary<XmlElement, PbBlock>();
            foreach (var b in bp.Pbs) pbOf[b.El] = b;
            foreach (var it in pl.Defaults.Items)
                foreach (var el in TargetsFor(bp, all, pl, it))
                {
                    PbBlock pbk;
                    pbOf.TryGetValue(el, out pbk);
                    var cur = o.WipeAll ? "" : BlueprintFile.GetCustomData(el) ?? "";
                    var pairs = o.ResetOwnSections ? null : IniSections.Pairs(cur, it.Section);
                    var label = BlueprintFile.BlockLabel(el) + (pbk != null && pbk.Projected ? " in Projector " + pbk.Projector : "");
                    foreach (var kv in it.Pairs)
                    {
                        var have = pairs == null ? default(KeyValuePair<string, string>) : pairs.FirstOrDefault(x => string.Equals(x.Key, kv.Key, StringComparison.OrdinalIgnoreCase));
                        var row = new CdMergeRow { Code = pl.P.Code, Section = it.Section, Block = label, Key = kv.Key, Default = kv.Value, Fresh = pairs == null, Ordinal = all.IndexOf(el), OnPb = pl.Targets.Any(t => t.El == el), Projected = pbk != null && pbk.Projected, Projector = pbk == null ? null : pbk.Projector, Pb = pbk == null ? -1 : pbk.Index };
                        row.Value = have.Key == null ? kv.Value : have.Value;
                        if (have.Key == null) { row.Fill = true; row.Current = null; row.Result = "Fill default " + kv.Value + (pairs == null ? " (new section)" : " (appended)"); }
                        else { row.Current = have.Value; row.Result = have.Value == kv.Value ? "Keep player value" : "Keep player value " + have.Value; }
                        rows.Add(row);
                    }
                }
        }

        /// <summary>The section's text (header and body, no trailing blank lines).</summary>
        static string SectionText(string text, string section)
        {
            var lines = IniSections.SplitKeepEnds(text);
            var sb = new System.Text.StringBuilder();
            bool inside = false;
            foreach (var l in lines)
            {
                var c = l.TrimEnd('\r', '\n');
                if (c.Trim() == "---") break;
                var t = c.Trim();
                if (t.StartsWith("[") && t.EndsWith("]")) inside = string.Equals(t.Substring(1, t.Length - 2).Trim(), section, StringComparison.OrdinalIgnoreCase);
                if (inside) sb.Append(l);
            }
            return sb.ToString().TrimEnd('\r', '\n', ' ');
        }

        static string RecordInSidecar(string dir, List<Plan> plans)
        {
            try
            {
                string err;
                var sc = Sidecar.TryLoad(dir, out err);
                if (err != null) { Log.Warn(err + " (left as it is; update not recorded)"); return ", notes file unreadable"; }
                bool created = sc == null;
                if (created) sc = Sidecar.New(Path.GetFileName(dir), null, null, null);
                foreach (var pl in plans)
                {
                    sc.RecordPush(pl.P.Code, pl.Ps.Git);
                    if (pl.Result.FreshSections.Count > 0) sc.LastPushed[pl.P.Code].FreshSections = new List<string>(pl.Result.FreshSections);
                }
                sc.Save(dir);
                return created ? ", notes file created" : ", notes file updated";
            }
            catch (Exception ex) { Log.Warn(Path.GetFileName(dir) + ": could not write " + Sidecar.FileName + ": " + ex.Message); return ", notes file NOT written"; }
        }

        static GridUpdateResult Done(GridUpdateResult r)
        {
            var line = "Update scripts " + (r.RelPath ?? r.Name) + ": " + r.Status.ToUpperInvariant() + " - " + r.Message;
            if (r.Status == "Failed") Log.Error(line); else if (r.Status == "Skipped") Log.Warn(line); else Log.Info(line);
            return r;
        }
    }
}
