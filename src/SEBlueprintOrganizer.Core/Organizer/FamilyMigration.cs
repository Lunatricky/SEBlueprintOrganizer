using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>v13 migration: one manual "Merge into family" (notes file familyOverride) made before families became user-made groups.</summary>
    public class ManualMerge
    {
        public BpEntry E;
        /// <summary>The family it was merged into by hand.</summary>
        public string Target;
        /// <summary>The automatic group it would be in without the merge.</summary>
        public string Auto;
        /// <summary>Other blueprints now in <see cref="Target"/>.</summary>
        public List<BpEntry> Mates = new List<BpEntry>();
        public double BestOverlap;
        public BpEntry BestMember;
        /// <summary>An exact or near duplicate (shared ids) of one of the mates: the same build.</summary>
        public bool SameBuild;
        public bool NamesRelated;
        /// <summary>"family" (related but different builds) or "copies" (the same build). Only a recommendation: the user decides.</summary>
        public string Recommend;
        public string Why;
    }

    /// <summary>v13 migration dry run: what the family / copies change means for one library. Nothing is written by <see cref="FamilyMigration.Plan"/>.</summary>
    public class MigrationPlan
    {
        public int Blueprints;
        public List<ManualMerge> Merges = new List<ManualMerge>();
        // Duplicates tab: the copies groups
        public int CopiesGroups, ExactRows, NearRows, OlderRows, DupSelectable, InFamilyRows;
        // Possible copies
        public int PossibleGroups, PossibleRows, PossibleSelectable, PossibleWithCandidates;
        public List<int> SplitSizes = new List<int>();
        // Created date
        public int CreatedChanged;
        public List<KeyValuePair<BpEntry, long>> CreatedExamples = new List<KeyValuePair<BpEntry, long>>();
        // recycle bin
        public List<SnapshotInfo> BinNow = new List<SnapshotInfo>();
        public List<SnapshotInfo> LegacyDeletes = new List<SnapshotInfo>();
        public long LegacyBytes;
        public int LegacyOlderThanBinDays;
    }

    /// <summary>
    /// v13: migration of the old families. The automatic families (same name, grid identity, duplicates, Possible family) are now COPIES; nothing has to be
    /// written for them. A manual "Merge into family" (familyOverride) is listed with a recommendation; only the blueprints the user names become family
    /// members (notes file userFamily = the merged family, familyOverride cleared), each one snapshotted first. --bin also moves the old delete snapshots
    /// into the recycle bin (expiry: 30 days after the migration, so nothing expires at once).
    /// </summary>
    public static class FamilyMigration
    {
        public static MigrationPlan Plan(IList<BpEntry> entries, HistoryStore h, DateTime nowUtc, Func<BpEntry, Dictionary<string, int>> types = null)
        {
            var list = (entries ?? new BpEntry[0]).Where(e => e != null && e.Path != null).ToList();
            var plan = new MigrationPlan { Blueprints = list.Count };
            Func<BpEntry, Dictionary<string, int>> T = types ?? FamilySuggest.BlockTypes;
            var dups = Duplicates.Find(list);
            var place = FamilyResolver.Resolve(list, dups);
            var parts = SubgridParts.BestLinks(SubgridParts.Find(list));
            SubgridParts.MarkDocked(parts.Values, place);
            var ctx = new KeptContext(list, place, parts);
            var dupFams = DupFamilies.Build(list, dups, place, parts);
            plan.CopiesGroups = dupFams.Count;
            plan.ExactRows = dupFams.Sum(f => f.ExactCount); plan.NearRows = dupFams.Sum(f => f.NearCount); plan.OlderRows = dupFams.Sum(f => f.OlderCount);
            plan.InFamilyRows = dupFams.Sum(f => f.Rows.Count(r => r.IsInFamily));
            plan.DupSelectable = DupFamilies.AllSelectable(dupFams).Count;
            var sugg = FamilySuggest.Find(ctx, T);
            plan.SplitSizes = new List<int>(FamilySuggest.LastSplit);
            var groups = PossibleCopies.Build(sugg, list, ctx, T);
            plan.PossibleGroups = groups.Count; plan.PossibleRows = groups.Sum(g => g.Rows.Count);
            plan.PossibleSelectable = PossibleCopies.AllSelectable(groups).Count;
            plan.PossibleWithCandidates = groups.Sum(g => g.Rows.Count(r => r.Candidates.Count > 0));

            foreach (var e in list.Where(x => x.FamilyOverride != null).OrderBy(x => x.FamilyOverride, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.RelPath, StringComparer.OrdinalIgnoreCase))
            {
                var m = new ManualMerge { E = e, Target = e.FamilyOverride, Auto = e.AutoFamily };
                m.Mates = list.Where(x => !ReferenceEquals(x, e) && string.Equals(FamilyResolver.FamilyOf(place, x), m.Target, StringComparison.OrdinalIgnoreCase)).ToList();
                var mates = new HashSet<string>(m.Mates.Select(x => x.Path), StringComparer.OrdinalIgnoreCase);
                m.SameBuild = dups.Any(g => g.Members.Any(x => ReferenceEquals(x.E, e)) && g.Members.Any(x => mates.Contains(x.E.Path)));
                var stem = FamilySuggest.Stem(e.Name);
                m.NamesRelated = FamilySuggest.StemsMatch(stem, FamilySuggest.Stem(m.Target)) || m.Mates.Any(x => FamilySuggest.StemsMatch(stem, FamilySuggest.Stem(x.Name)));
                if (e.Error == null)
                    foreach (var x in m.Mates.Where(x => x.Error == null))
                    {
                        var v = FamilySuggest.SuggestOverlap(T(e), T(x));
                        if (v > m.BestOverlap || m.BestMember == null) { m.BestOverlap = v; m.BestMember = x; }
                    }
                if (m.Mates.Count == 0) { m.Recommend = "family"; m.Why = "no other blueprint is in \"" + m.Target + "\" now: nothing it could be a copy of"; }
                else if (m.SameBuild) { m.Recommend = "copies"; m.Why = "an exact or near duplicate (shared block / grid ids) of " + (m.BestMember != null ? "\"" + m.BestMember.Name + "\"" : "a blueprint") + " in that family: the same build"; }
                else if (m.BestOverlap >= 0.90 && m.NamesRelated) { m.Recommend = "copies"; m.Why = Math.Round(m.BestOverlap * 100) + " % block overlap with \"" + m.BestMember.Name + "\" and a related name: very likely the same build"; }
                else if (m.BestOverlap >= FamilySuggest.MinOverlap) { m.Recommend = "family"; m.Why = Math.Round(m.BestOverlap * 100) + " % block overlap with \"" + m.BestMember.Name + "\": related, but a different build (variant)"; }
                else { m.Recommend = "family"; m.Why = "at most " + Math.Round(m.BestOverlap * 100) + " % block overlap with the others: a different build grouped on purpose"; }
                plan.Merges.Add(m);
            }

            foreach (var e in list)
            {
                try
                {
                    var folder = Directory.GetCreationTimeUtc(e.Path).Ticks;
                    var created = BlueprintIndex.CreatedTicksOf(e.Path, null);
                    if (folder - created > TimeSpan.FromSeconds(2).Ticks)
                    {
                        plan.CreatedChanged++;
                        if (plan.CreatedExamples.Count < 5) plan.CreatedExamples.Add(new KeyValuePair<BpEntry, long>(e, created));
                    }
                }
                catch { }
            }

            if (h != null)
            {
                plan.BinNow = h.ListBin();
                var live = new HashSet<string>(list.Select(e => (e.RelPath ?? "").Replace('\\', '/').Trim('/')), StringComparer.OrdinalIgnoreCase);
                plan.LegacyDeletes = h.List().Where(s => (s.Trigger ?? "").StartsWith("Before delete of ", StringComparison.Ordinal) && !live.Contains((s.RelPath ?? s.Blueprint ?? "").Replace('\\', '/').Trim('/'))).ToList();
                plan.LegacyBytes = plan.LegacyDeletes.Sum(s => s.PackedBytes);
                plan.LegacyOlderThanBinDays = plan.LegacyDeletes.Count(s => { DateTime d; return DateTime.TryParse(s.Created, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out d) && d.AddDays(HistoryStore.BinDays) <= nowUtc; });
            }
            return plan;
        }

        /// <summary>
        /// Applies the user's choices. Every name must be a listed manual merge (checked before anything is written). A "family" choice: the folder is
        /// snapshotted first (always), then userFamily = the merged family and familyOverride is cleared. A "copies" choice changes nothing (the merge stays a
        /// copies group). moveDeletesToBin: the old delete snapshots move into the recycle bin, expiring 30 days after <paramref name="nowUtc"/>. Returns what changed.
        /// </summary>
        public static List<string> Apply(Pusher p, MigrationPlan plan, ICollection<string> asFamily, ICollection<string> asCopies, bool moveDeletesToBin, DateTime nowUtc)
        {
            var res = new List<string>();
            Func<string, ManualMerge> find = n =>
            {
                var k = (n ?? "").Trim().Replace('\\', '/');
                var hits = plan.Merges.Where(m => string.Equals(m.E.Name, k, StringComparison.OrdinalIgnoreCase) || string.Equals((m.E.RelPath ?? "").Replace('\\', '/'), k, StringComparison.OrdinalIgnoreCase)).ToList();
                if (hits.Count == 0) throw new ArgumentException("'" + n + "' is not one of the manual merges (bpo family migrate lists them)");
                if (hits.Count > 1) throw new ArgumentException("'" + n + "' is ambiguous; use the relative path");
                return hits[0];
            };
            var fam = (asFamily ?? new string[0]).Select(find).ToList();
            var cop = (asCopies ?? new string[0]).Select(find).ToList();
            var both = fam.Intersect(cop).ToList();
            if (both.Count > 0) throw new ArgumentException("chosen as family and as copies: " + string.Join(", ", both.Select(m => m.E.Name)));
            foreach (var m in fam)
            {
                var dir = m.E.Path;
                var snap = p.History.Snapshot(dir, "Before family migration (family " + m.Target + ")");   // mandatory snapshot first
                string err;
                var sc = Sidecar.TryLoad(dir, out err);
                if (err != null) throw new InvalidDataException(err);
                if (sc == null) { sc = Sidecar.New(m.E.Name, null, null, null); sc.Family = null; }
                sc.UserFamily = m.Target;
                sc.FamilyOverride = null;
                p.SaveSidecar(dir, sc, null, false);
                res.Add(m.E.RelPath + ": family \"" + m.Target + "\" (snapshot " + snap.Id + ")");
                Log.Info("Family migration: " + m.E.RelPath + " -> family " + m.Target + " (snapshot " + snap.Id + ")");
            }
            foreach (var m in cop) res.Add(m.E.RelPath + ": stays copies of \"" + m.Target + "\" (nothing written)");
            if (moveDeletesToBin)
                foreach (var s in plan.LegacyDeletes.ToList())
                {
                    var b = p.History.MoveToBin(s, nowUtc.AddDays(HistoryStore.BinDays));
                    res.Add("recycle bin: " + (s.RelPath ?? s.Blueprint) + " (expires " + b.Expires + ")");
                }
            return res;
        }
    }
}
