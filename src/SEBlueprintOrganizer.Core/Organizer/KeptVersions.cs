using System;
using System.Collections.Generic;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>
    /// v12d: one family (the resolved one: grid identity included) with the versions the app keeps. The kept set is the canonical version, the newest FULL
    /// blueprint, and the newest one overall when that is only a "Part of" subgrid part. A blueprint that is "Docked in" a bigger build is not a part: it is
    /// an ordinary member of its own family.
    /// </summary>
    public class KeptFamily
    {
        public string Name;
        /// <summary>Newest first (bp.sbc time).</summary>
        public List<BpEntry> Members = new List<BpEntry>();
        /// <summary>Paths of the members that are only a "Part of" another member's blueprint.</summary>
        public HashSet<string> PartPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public BpEntry Newest { get { return Members.FirstOrDefault(); } }
        public bool IsPart(BpEntry e) { return e != null && e.Path != null && PartPaths.Contains(e.Path); }
        /// <summary>The newest blueprint that is not a part (the newest overall when every member is a part).</summary>
        public BpEntry NewestFull { get { return Members.FirstOrDefault(m => !IsPart(m)) ?? Newest; } }
        /// <summary>True when the newest blueprint is a part and a full one is older: both are kept.</summary>
        public bool NewestIsPart { get { var n = Newest; return n != null && IsPart(n) && !ReferenceEquals(NewestFull, n); } }
        public bool Contains(BpEntry e) { return e != null && Members.Any(m => string.Equals(m.Path, e.Path, StringComparison.OrdinalIgnoreCase)); }

        /// <summary>The kept versions: canonical ones, the newest full blueprint, and the newest one when it is a part.</summary>
        public List<BpEntry> Kept
        {
            get
            {
                var k = new List<BpEntry>();
                foreach (var m in Members) if (m.Canonical) k.Add(m);
                var nf = NewestFull; if (nf != null && !k.Contains(nf)) k.Add(nf);
                var n = Newest; if (n != null && NewestIsPart && !k.Contains(n)) k.Add(n);
                return k.OrderByDescending(e => e.SbcTicks).ToList();
            }
        }

        public bool IsKept(BpEntry e) { return Kept.Any(k => ReferenceEquals(k, e) || (k.Path != null && string.Equals(k.Path, e.Path, StringComparison.OrdinalIgnoreCase))); }
    }

    /// <summary>
    /// v12d: the library's resolved families and subgrid parts, ready to ask "which versions are kept". One instance is built from one index snapshot;
    /// the window passes the families and parts it already computed, the CLI builds them with <see cref="For"/>.
    /// </summary>
    public class KeptContext
    {
        readonly IDictionary<string, FamilyPlacement> _placement;
        readonly IDictionary<string, PartLink> _parts;
        readonly List<BpEntry> _entries;
        Dictionary<string, KeptFamily> _families;

        public KeptContext(IEnumerable<BpEntry> entries, IDictionary<string, FamilyPlacement> placement, IDictionary<string, PartLink> parts)
        {
            _entries = (entries ?? new BpEntry[0]).Where(e => e != null && e.Path != null).ToList();
            _placement = placement;
            _parts = parts;
        }

        /// <summary>Builds the resolved families and parts the way the library table does (grid identity, subgrid parts, docked builds).</summary>
        public static KeptContext For(IEnumerable<BpEntry> entries)
        {
            var list = (entries ?? new BpEntry[0]).Where(e => e != null).ToList();
            var dups = Duplicates.Find(list);
            var place = FamilyResolver.Resolve(list, dups);
            var parts = SubgridParts.BestLinks(SubgridParts.Find(list));
            SubgridParts.MarkDocked(parts.Values, place);
            return new KeptContext(list, place, parts);
        }

        /// <summary>The family the blueprint is listed under (resolved).</summary>
        public string FamilyOf(BpEntry e) { return e == null ? null : FamilyResolver.FamilyOf(_placement, e); }

        /// <summary>True for a "Part of X" blueprint (a "Docked in X" one is not a part).</summary>
        public bool IsPart(BpEntry e)
        {
            PartLink l;
            return e != null && e.Path != null && _parts != null && _parts.TryGetValue(e.Path, out l) && !l.Docked;
        }

        Dictionary<string, KeptFamily> Families_()
        {
            if (_families != null) return _families;
            var d = new Dictionary<string, KeptFamily>(StringComparer.OrdinalIgnoreCase);
            foreach (var g in _entries.GroupBy(e => FamilyOf(e) ?? e.Name, StringComparer.OrdinalIgnoreCase))
            {
                var kf = new KeptFamily { Name = g.First() == null ? g.Key : (FamilyOf(g.First()) ?? g.Key) };
                kf.Members = g.OrderByDescending(e => e.SbcTicks).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
                foreach (var m in kf.Members) if (IsPart(m)) kf.PartPaths.Add(m.Path);
                d[g.Key] = kf;
            }
            return _families = d;
        }

        /// <summary>Every resolved family.</summary>
        public List<KeptFamily> AllFamilies() { return Families_().Values.ToList(); }

        /// <summary>A resolved family by name; null when there is none.</summary>
        public KeptFamily Family(string name)
        {
            KeptFamily f;
            return name != null && Families_().TryGetValue(name, out f) ? f : null;
        }

        /// <summary>The resolved family a blueprint belongs to.</summary>
        public KeptFamily FamilyFor(BpEntry e)
        {
            return e == null ? null : Family(FamilyOf(e) ?? e.Name);
        }

        /// <summary>The newest full blueprint of a list that is newest first (a part is skipped; the newest overall when all are parts).</summary>
        public BpEntry NewestFull(IEnumerable<BpEntry> newestFirst)
        {
            var l = newestFirst.ToList();
            return l.FirstOrDefault(m => !IsPart(m)) ?? l.FirstOrDefault();
        }

        /// <summary>
        /// Why a blueprint must be kept in the family-delete plans, or null: it is the newest full blueprint of its resolved family while a newer one is
        /// only a part of it, or it is that newer part (the newest one of the family).
        /// </summary>
        public string KeptReason(BpEntry e)
        {
            var kf = FamilyFor(e);
            if (kf == null || !kf.NewestIsPart) return null;
            if (ReferenceEquals(kf.NewestFull, e) || string.Equals(kf.NewestFull.Path, e.Path, StringComparison.OrdinalIgnoreCase))
                return "newest full blueprint (\"" + kf.Newest.Name + "\" is newer, but only a part of it)";
            if (ReferenceEquals(kf.Newest, e) || string.Equals(kf.Newest.Path, e.Path, StringComparison.OrdinalIgnoreCase)) return "newest version (a part of \"" + kf.NewestFull.Name + "\")";
            return null;
        }
    }
}
