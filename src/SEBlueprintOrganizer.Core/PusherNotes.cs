using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml;

namespace SEBlueprintOrganizer.Core
{
    public class ApplyResult
    {
        public SetupReport Before, After;
        public string Error, BackupDir;
        /// <summary>Snapshot in Blueprints\.history taken before the write (BackupDir is only the temporary working copy).</summary>
        public string SnapshotId;
        public bool DryRun;
        public List<string> Wrote = new List<string>();
        public bool Ok { get { return Error == null && After != null && After.Error == null && After.RequiredMissing == 0; } }
    }

    public partial class Pusher
    {
        /// <summary>After a verified push: create the blueprint's sidecar if it has none, and record what was pushed. Never fails the push.</summary>
        string RecordPushInSidecar(string dir, PreparedScript ps)
        {
            try
            {
                string err;
                var sc = Sidecar.TryLoad(dir, out err);
                if (err != null) { Log.Warn(err + " (left as it is; push not recorded)"); return ", notes file unreadable"; }
                bool created = sc == null;
                if (created) sc = Sidecar.New(Path.GetFileName(dir.TrimEnd('\\', '/')), null, null, null);
                sc.RecordPush(ps.Def.Code, ps.Git);
                sc.Save(dir);
                return created ? ", notes file created" : ", notes file updated";
            }
            catch (Exception ex) { Log.Warn(Path.GetFileName(dir) + ": could not write " + Sidecar.FileName + ": " + ex.Message); return ", notes file NOT written"; }
        }

        // ---------------- blueprint notes (bpo-notes.json) ----------------

        /// <summary>
        /// Saves the notes file. Every change of a notes file is snapshotted to .history first (the rule: bp.sbc, the notes file and the
        /// thumbnail are snapshotted before a write). Nothing is snapshotted when the content does not change.
        /// </summary>
        public void SaveSidecar(string dir, Sidecar sc) { SaveSidecar(dir, sc, "Before saving notes", true); }

        public void SaveSidecar(string dir, Sidecar sc, string trigger, bool snapshot)
        {
            if (snapshot && NotesWouldChange(dir, sc)) History.Snapshot(dir, trigger);
            sc.Save(dir);
        }

        /// <summary>True when saving sc would write something different from the notes file on disk (or create it).</summary>
        public static bool NotesWouldChange(string dir, Sidecar sc)
        {
            try
            {
                var p = Sidecar.PathIn(dir);
                return !File.Exists(p) || File.ReadAllText(p) != sc.ToJson();
            }
            catch { return true; }
        }

        /// <summary>Sets canonical on one blueprint and clears it on every other blueprint of the family that has a sidecar.</summary>
        public List<string> SetCanonical(BlueprintIndex index, string dir)
        {
            var changed = new List<string>();
            dir = ResolveBlueprintDir(dir);
            var me = index.Find(dir);
            string err;
            var sc = Sidecar.TryLoad(dir, out err);
            if (err != null) throw new InvalidDataException(err);
            if (sc == null) sc = Sidecar.New(Path.GetFileName(dir), me != null ? (me.AutoFamily ?? me.Family) : null, null, null);
            var fam = sc.Family;
            if (!sc.Canonical) { sc.Canonical = true; SaveSidecar(dir, sc, "Before setting canonical", true); changed.Add(Path.GetFileName(dir) + ": canonical"); }
            foreach (var e in index.Entries.Where(x => !string.Equals(x.Path, dir, StringComparison.OrdinalIgnoreCase) && string.Equals(x.Family, fam, StringComparison.OrdinalIgnoreCase)))
            {
                var o = Sidecar.TryLoad(e.Path, out err);
                if (o == null || !o.Canonical) continue;
                o.Canonical = false; SaveSidecar(e.Path, o, "Before clearing canonical", true); changed.Add(e.Name + ": no longer canonical");
            }
            return changed;
        }

        // ---------- v12e: manual families ----------

        static Sidecar LoadOrNew(string dir, string name)
        {
            string err;
            var sc = Sidecar.TryLoad(dir, out err);
            if (err != null) throw new InvalidDataException(err);
            if (sc == null) { sc = Sidecar.New(name, null, null, null); sc.Family = null; }   // no family of its own: the name still decides the automatic one
            return sc;
        }

        /// <summary>
        /// "Merge into family": every blueprint gets the family in its notes file (familyOverride; a snapshot of the folder is taken first). The automatic family
        /// is kept, so <see cref="UnmergeFamily"/> undoes it. Blueprints already in that family by themselves are left alone. Returns what changed.
        /// </summary>
        public List<string> MergeIntoFamily(BlueprintIndex index, IEnumerable<string> dirs, string family)
        {
            family = (family ?? "").Trim();
            if (family.Length == 0) throw new ArgumentException("Give the family a name.");
            var changed = new List<string>();
            foreach (var d0 in dirs.ToList())
            {
                var dir = ResolveBlueprintDir(d0);
                var e = index == null ? null : index.Find(dir);
                var sc = LoadOrNew(dir, Path.GetFileName(dir));
                var auto = e != null ? (e.AutoFamily ?? e.Family) : null;
                var target = auto != null && string.Equals(auto, family, StringComparison.OrdinalIgnoreCase) ? null : family;   // the automatic family itself: nothing to store
                if (string.Equals(sc.FamilyOverride, target, StringComparison.OrdinalIgnoreCase)) continue;   // nothing to change
                sc.FamilyOverride = target;
                SaveSidecar(dir, sc, "Before merging into family " + family, true);
                changed.Add(Path.GetFileName(dir) + (target == null ? ": back in its own family" : ": family " + family));
            }
            return changed;
        }

        /// <summary>"Remove from family": clears the manual family, so grid identity / the notes file / the name decide again.</summary>
        public List<string> UnmergeFamily(BlueprintIndex index, IEnumerable<string> dirs)
        {
            var changed = new List<string>();
            foreach (var d0 in dirs.ToList())
            {
                var dir = ResolveBlueprintDir(d0);
                string err;
                var sc = Sidecar.TryLoad(dir, out err);
                if (err != null) throw new InvalidDataException(err);
                if (sc == null || sc.FamilyOverride == null) continue;
                sc.FamilyOverride = null;
                SaveSidecar(dir, sc, "Before removing from family", true);
                changed.Add(Path.GetFileName(dir) + ": automatic family again");
            }
            return changed;
        }

        /// <summary>
        /// Dismisses a "Possible family" suggestion: for every pair of the given blueprints (the suggestion's representatives) the first one's notes file lists the
        /// second's folder, so the pair is never suggested again. Returns how many notes files were written.
        /// </summary>
        public int DismissSuggestion(BlueprintIndex index, IList<BpEntry> reps)
        {
            int n = 0;
            for (int i = 0; i < reps.Count - 1; i++)
            {
                var sc = LoadOrNew(reps[i].Path, reps[i].Name);
                var list = sc.DismissedWith ?? new List<string>();
                var before = list.Count;
                for (int j = i + 1; j < reps.Count; j++)
                {
                    var rel = (reps[j].RelPath ?? LibraryScan.RelPath(BlueprintsDir, reps[j].Path)).Replace('\\', '/');
                    if (!list.Any(x => string.Equals(x, rel, StringComparison.OrdinalIgnoreCase))) list.Add(rel);
                }
                if (list.Count == before) continue;
                sc.DismissedWith = list;
                SaveSidecar(reps[i].Path, sc, "Before dismissing a family suggestion", true);
                n++;
            }
            return n;
        }

        // ---------- v13: user-made families ----------

        /// <summary>
        /// v13 "Add to family…": puts each blueprint in the user-made family (notes file "userFamily"; the folder is snapshotted first, and that snapshot is the
        /// member's own persistent one). A member is never offered as a near / possible copy again. Returns what changed.
        /// </summary>
        public List<string> AddToFamily(BlueprintIndex index, IEnumerable<string> dirs, string family)
        {
            family = (family ?? "").Trim();
            if (family.Length == 0) throw new ArgumentException("Give the family a name.");
            var changed = new List<string>();
            foreach (var d0 in dirs.ToList())
            {
                var dir = ResolveBlueprintDir(d0);
                var sc = LoadOrNew(dir, Path.GetFileName(dir));
                if (string.Equals(sc.UserFamily, family, StringComparison.Ordinal)) continue;
                var was = sc.UserFamily;
                sc.UserFamily = family;
                SaveSidecar(dir, sc, "Before adding to family " + family, true);
                changed.Add(Path.GetFileName(dir) + ": family " + family + (was != null ? " (was " + was + ")" : ""));
            }
            return changed;
        }

        /// <summary>v13 "Remove from family": clears the user-made family (snapshot first). The blueprint is a possible copy again; v17 D: never suggested for a family again.</summary>
        public List<string> RemoveFromFamily(BlueprintIndex index, IEnumerable<string> dirs)
        {
            var changed = new List<string>();
            foreach (var d0 in dirs.ToList())
            {
                var dir = ResolveBlueprintDir(d0);
                string err;
                var sc = Sidecar.TryLoad(dir, out err);
                if (err != null) throw new InvalidDataException(err);
                if (sc == null || sc.UserFamily == null) continue;
                var was = sc.UserFamily;
                sc.UserFamily = null;
                sc.NoFamilySuggestion = true;   // v17 D: taken out of a family = never suggested for one again (same write, same snapshot)
                SaveSidecar(dir, sc, "Before removing from family " + was, true);
                changed.Add(Path.GetFileName(dir) + ": no longer in family " + was);
            }
            return changed;
        }

        // ---------- v17 D: declined family suggestions, remembered in the notes file ----------

        /// <summary>
        /// v17 D: never suggest this blueprint for a family again (a Suggested families member left unselected): "noFamilySuggestion" in its notes file, so the
        /// decline travels with the blueprint (another PC, a rename or a move). Snapshot first, like every notes change. Returns the blueprints that changed.
        /// </summary>
        public List<string> DeclineFamilySuggestions(BlueprintIndex index, IEnumerable<string> dirs)
        {
            var changed = new List<string>();
            foreach (var d0 in (dirs ?? new string[0]).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            {
                var dir = ResolveBlueprintDir(d0);
                var sc = LoadOrNew(dir, Path.GetFileName(dir));
                if (sc.NoFamilySuggestion) continue;
                sc.NoFamilySuggestion = true;
                SaveSidecar(dir, sc, "Before remembering a declined family suggestion", true);
                changed.Add(Path.GetFileName(dir));
            }
            return changed;
        }

        /// <summary>
        /// v17 D: moves the declines the first v17 builds kept in settings.json (FamilySuggestDeclined, folder paths) into the blueprints' notes files and clears
        /// the list. Folders that are no longer in the library are dropped (<paramref name="dropped"/>). Returns how many notes files were written. The caller
        /// saves settings.json.
        /// </summary>
        public int MigrateFamilyDeclines(BlueprintIndex index, AppSettings s, out int dropped)
        {
            dropped = 0;
            if (s == null) return 0;
            if (s.FamilySuggestDeclined == null || s.FamilySuggestDeclined.Count == 0) { s.FamilySuggestDeclined = null; return 0; }
            var byKey = new Dictionary<string, BpEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in index.Entries) { var k = FamilyProposals.DeclineKey(e); if (k.Length > 0 && !byKey.ContainsKey(k)) byKey[k] = e; }
            var dirs = new List<string>();
            foreach (var k0 in s.FamilySuggestDeclined)
            {
                var k = (k0 ?? "").Replace('\\', '/').Trim('/').ToLowerInvariant();
                BpEntry e;
                if (k.Length > 0 && byKey.TryGetValue(k, out e)) dirs.Add(e.Path); else dropped++;
            }
            var n = DeclineFamilySuggestions(index, dirs).Count;
            s.FamilySuggestDeclined = null;
            return n;
        }

        /// <summary>
        /// v13 "Keep separate" on one Possible copies row: the blueprint's notes file lists the other blueprints of the group (keptSeparateFrom), so only this row
        /// leaves the group. Snapshot first. Returns true when the notes file changed.
        /// </summary>
        public bool KeepSeparate(BlueprintIndex index, BpEntry row, IEnumerable<BpEntry> others)
        {
            var sc = LoadOrNew(row.Path, row.Name);
            var list = sc.KeptSeparateFrom ?? new List<string>();
            var before = list.Count;
            var mine = (row.RelPath ?? LibraryScan.RelPath(BlueprintsDir, row.Path)).Replace('\\', '/');
            foreach (var o in others)
            {
                if (o == null || string.Equals(o.Path, row.Path, StringComparison.OrdinalIgnoreCase)) continue;
                var rel = (o.RelPath ?? LibraryScan.RelPath(BlueprintsDir, o.Path)).Replace('\\', '/');
                if (string.Equals(rel, mine, StringComparison.OrdinalIgnoreCase)) continue;
                if (!list.Any(x => string.Equals(x, rel, StringComparison.OrdinalIgnoreCase))) list.Add(rel);
            }
            if (list.Count == before) return false;
            sc.KeptSeparateFrom = list;
            SaveSidecar(row.Path, sc, "Before keeping separate from possible copies", true);
            return true;
        }

        /// <summary>Adds (or removes) a tag on every blueprint of a family, creating notes files where needed.</summary>
        public int TagFamily(BlueprintIndex index, string family, string addTag, string removeTag)
        {
            int n = 0;
            foreach (var e in index.Entries.Where(x => string.Equals(x.Family, family, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                string err;
                var sc = Sidecar.TryLoad(e.Path, out err);
                if (err != null) { Log.Warn(err); continue; }
                if (sc == null) sc = Sidecar.New(e.Name, e.AutoFamily ?? e.Family, null, null);
                bool ch = false;
                if (!string.IsNullOrWhiteSpace(addTag)) ch |= sc.AddTag(addTag);
                if (!string.IsNullOrWhiteSpace(removeTag)) ch |= sc.RemoveTag(removeTag);
                if (ch || !Sidecar.Exists(e.Path)) { SaveSidecar(e.Path, sc, "Before changing family tags", true); n++; }
            }
            return n;
        }

        /// <summary>Writes back a notes file that went missing (for example after the game re-saved the blueprint) from the index, else the newest snapshot.</summary>
        public string RestoreSidecar(BlueprintIndex index, string dir, out string from)
        {
            dir = ResolveBlueprintDir(dir);
            from = null;
            if (Sidecar.Exists(dir)) throw new InvalidOperationException(Path.GetFileName(dir) + " already has a " + Sidecar.FileName);
            var e = index == null ? null : index.Find(dir);
            string json = null;
            if (e != null && !string.IsNullOrEmpty(e.SidecarJson)) { json = e.SidecarJson; from = "index (last seen " + new DateTime(e.SidecarTicks, DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd HH:mm") + ")"; }
            else
            {
                // the newest snapshot of this blueprint that holds a notes file
                var name = Path.GetFileName(dir);
                foreach (var s in History.List().Concat(History.ListBin()).Where(s => string.Equals(s.Blueprint, name, StringComparison.OrdinalIgnoreCase)).OrderByDescending(s => s.Created, StringComparer.Ordinal).Take(10))   // v13: the recycle bin too
                {
                    string t = null;
                    try { t = History.ReadText(s, Sidecar.FileName); } catch (Exception ex) { Log.Warn("could not read " + s.Id + ": " + ex.Message); }
                    if (t != null) { json = t; from = "snapshot " + s.Id; break; }
                }
            }
            if (json == null) throw new FileNotFoundException("No earlier " + Sidecar.FileName + " for " + Path.GetFileName(dir) + " in the index or in the snapshots in " + History.Root);
            var sc = Sidecar.Parse(json);
            History.Snapshot(dir, "Before restoring the notes file");
            sc.Save(dir);
            Log.Info(Path.GetFileName(dir) + ": restored " + Sidecar.FileName + " from " + from);
            return Sidecar.PathIn(dir);
        }

        // ---------------- Apply setup ----------------

        /// <summary>
        /// Writes what Check setup planned: PB tags, Custom Data sections the scripts own, and the notes file. Never creates blocks.
        /// One load, one backup, verify by re-checking; restores the backup if the write cannot be verified.
        /// </summary>
        public ApplyResult ApplySetup(string nameOrDir, SetupOptions o, bool dryRun)
        {
            var dir = ResolveBlueprintDir(nameOrDir);
            var ar = new ApplyResult { DryRun = dryRun };
            ar.Before = SetupChecker.Check(S, dir, o);
            if (ar.Before.Error != null) { ar.Error = ar.Before.Error; return ar; }
            if (dryRun || !ar.Before.HasWrites) { ar.After = ar.Before; return ar; }
            var plan = ar.Before;
            var sbc = Path.Combine(dir, "bp.sbc");
            lock (PushLock)
            {
                if (plan.WritesSbc)
                {
                    BlueprintFile bp = null;
                    bool written = false;
                    try
                    {
                        bp = BlueprintFile.Load(dir);
                        SnapshotTrigger = "Before Apply recipe" + (plan.SetupName != null ? " (" + plan.SetupName + ")" : "");
                        ar.BackupDir = Backup(bp);
                        ar.SnapshotId = LastSnapshot == null ? null : LastSnapshot.Id;
                        foreach (var t in plan.Tags)
                        {
                            if (t.PbIndex < 0 || t.PbIndex >= bp.Pbs.Count) throw new InvalidDataException("PB #" + t.PbIndex + " is not in " + bp.Name + " any more");
                            var pb = bp.Pbs[t.PbIndex];
                            if (pb.HasTag(t.Tag)) continue;
                            var old = pb.DisplayName;
                            var nn = pb.AppendTag(t.Tag);
                            ar.Wrote.Add("renamed '" + old + "' to '" + nn + "'");
                        }
                        foreach (var cd in plan.CustomData)
                        {
                            List<XmlElement> els;
                            if (cd.PbIndex >= 0) els = new List<XmlElement> { bp.Pbs[cd.PbIndex].El };
                            else els = bp.AllBlocks().Where(b => { var cn = BlueprintFile.ChildEl(b, "CustomName"); return cn != null && string.Equals(cn.InnerText.Trim(), (cd.BlockName ?? "").Trim(), StringComparison.OrdinalIgnoreCase); }).ToList();
                            foreach (var el in els)
                            {
                                IniSections.MergeResult mr;
                                var cur = BlueprintFile.GetCustomData(el) ?? "";
                                var nt = IniSections.Merge(cur, cd.Section, cd.Body, o != null && o.ReplaceCustomData, out mr);
                                if (mr == IniSections.MergeResult.Unchanged) continue;
                                BlueprintFile.SetCustomData(el, nt);
                                ar.Wrote.Add(BlueprintFile.BlockLabel(el) + ": [" + cd.Section + "] " + (mr == IniSections.MergeResult.Added ? "added" : mr == IniSections.MergeResult.KeysAdded ? "missing keys added" : "replaced"));
                            }
                        }
                        if (plan.BlockTags.Count > 0)
                        {
                            // tags for existing non-PB blocks (also blocks inside projector projections): the block is found by its position
                            // in document order and double-checked by type and name; the name gets " TAG" appended, the Custom Data gets the
                            // tag as a new last line. Nothing else in either is touched, and a tag already there is left alone.
                            var all = bp.AllBlocks().ToList();
                            var touched = new HashSet<int>();
                            foreach (var t in plan.BlockTags)
                            {
                                if (t.Ordinal < 0 || t.Ordinal >= all.Count) throw new InvalidDataException("block " + t.Label + " is not in " + bp.Name + " any more");
                                var el = all[t.Ordinal];
                                var cn = BlueprintFile.ChildEl(el, "CustomName");
                                var curName = cn == null ? "" : cn.InnerText;
                                if (!touched.Contains(t.Ordinal) && (BlueprintScan.ShortType(el.GetAttribute("type", BlueprintFile.XsiNs) ?? "") != t.BlockType || !string.Equals(curName, t.BlockName ?? "", StringComparison.Ordinal)))
                                    throw new InvalidDataException("block " + t.Label + " changed since the check; run check setup again");
                                touched.Add(t.Ordinal);
                                if (t.WriteName)
                                {
                                    if (cn == null || curName.Length == 0) throw new InvalidDataException(t.Label + " has no custom name to add " + t.Tag + " to");
                                    if (curName.IndexOf(t.Tag, StringComparison.OrdinalIgnoreCase) < 0)
                                    {
                                        cn.InnerText = curName + " " + t.Tag;
                                        ar.Wrote.Add("renamed '" + curName + "' to '" + cn.InnerText + "'" + (t.Label.Contains("Projector \"") ? " (inside a projection)" : ""));
                                    }
                                }
                                if (t.WriteCd)
                                {
                                    var cur = BlueprintFile.GetCustomData(el) ?? "";
                                    if (!CdTags.Has(cur, t.Tag, t.Match))
                                    {
                                        BlueprintFile.SetCustomData(el, CdTags.AppendLine(cur, t.Tag));
                                        ar.Wrote.Add(BlueprintFile.BlockLabel(el) + ": added the line " + t.Tag + " to its Custom Data" + (t.Label.Contains("Projector \"") ? " (inside a projection)" : ""));
                                    }
                                }
                            }
                        }
                        written = true;
                        bp.Save();
                        if (File.Exists(bp.B5Path)) { File.Delete(bp.B5Path); ar.Wrote.Add("bp.sbcB5 deleted (the game rebuilds it)"); }
                    }
                    catch (Exception ex)
                    {
                        ar.Error = ex.Message;
                        if (written && ar.BackupDir != null) RestoreSbc(ar, sbc);
                        return ar;
                    }
                    finally { if (bp != null) bp.Release(); Mem.Release(); }
                }
                // notes file (re-read: the planned one was made before the write)
                try
                {
                    string err;
                    var cur = Sidecar.TryLoad(dir, out err);
                    var after = plan.SidecarAfter;
                    if (cur != null && after != null) { after.LastPushed = cur.LastPushed; }
                    if (after != null && (cur == null || cur.ToJson() != after.ToJson()))
                    {
                        SaveSidecar(dir, after, "Before Apply recipe (notes file)", !plan.WritesSbc);
                        ar.Wrote.Add(Sidecar.FileName + (cur == null ? " created" : " updated") + " (scripts " + string.Join(", ", after.Scripts) + (after.Tags.Count > 0 ? "; tags " + string.Join(", ", after.Tags) : "") + ")");
                    }
                }
                catch (Exception ex) { ar.Wrote.Add(Sidecar.FileName + " NOT written: " + ex.Message); }
            }
            ar.After = SetupChecker.Check(S, dir, o);
            if (ar.After.Error != null) { ar.Error = "re-check failed: " + ar.After.Error; if (plan.WritesSbc && ar.BackupDir != null) RestoreSbc(ar, sbc); return ar; }
            var healed = ar.Before.Items.Where(i => i.Kind == CheckKind.Block && i.Fixable).Select(i => i.What).ToList();
            var stillOpen = ar.After.Items.Where(i => i.Kind == CheckKind.Block && !i.Ok && healed.Contains(i.What)).Select(i => i.What).ToList();
            if (plan.WritesSbc && (ar.After.BlockTags.Count > 0 || stillOpen.Count > 0))
            {
                ar.Error = "verify failed: " + (stillOpen.Count > 0 ? string.Join(", ", stillOpen) : string.Join(", ", ar.After.BlockTags.Select(c => c.Tag + " in " + c.Label))) + " still not satisfied after the write";
                RestoreSbc(ar, sbc);
                return ar;
            }
            var notWritten = ar.After.CustomData.Where(c => c.Result == IniSections.MergeResult.Added).ToList();
            if (plan.WritesSbc && notWritten.Count > 0)
            {
                ar.Error = "verify failed: " + string.Join(", ", notWritten.Select(c => "[" + c.Section + "] in " + c.Label)) + " still missing after the write";
                RestoreSbc(ar, sbc);
            }
            Log.Info(plan.Blueprint + ": apply setup " + (plan.SetupName ?? "") + ": " + (ar.Wrote.Count == 0 ? "nothing to write" : string.Join("; ", ar.Wrote)) + (ar.BackupDir != null ? " (backup " + ar.BackupDir + ")" : ""));
            return ar;
        }

        static void RestoreSbc(ApplyResult ar, string sbc)
        {
            try
            {
                File.Copy(Path.Combine(ar.BackupDir, "bp.sbc"), sbc, true);
                var b5 = Path.Combine(ar.BackupDir, "bp.sbcB5");
                if (File.Exists(b5)) File.Copy(b5, sbc + "B5", true);
                ar.Error += " (restored from backup " + ar.BackupDir + ")";
            }
            catch (Exception rex) { ar.Error += " (RESTORE FAILED: " + rex.Message + "; backup is in " + ar.BackupDir + ")"; }
        }
    }
}
