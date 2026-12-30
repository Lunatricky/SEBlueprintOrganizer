using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;
using CheckState = System.Windows.Forms.CheckState;

namespace SEBlueprintOrganizer
{
    /// <summary>One older copy under a v18 family header on the Duplicates tab. Not a DupRow, so the copies-group actions leave it alone.</summary>
    sealed class RootDupHit
    {
        public RootDupGroup Group;
        public RootRow Row;
        public BpEntry E { get { return Row == null ? null : Row.E; } }
    }

    /// <summary>v18 M: possible duplicates grouped by family on the Duplicates tab, and Kill all older copies in this family.</summary>
    partial class OrganizerForm
    {
        List<RootDupGroup> _rootDups = new List<RootDupGroup>();
        Button _dupKillFamily;

        /// <summary>Paths Kill selected may kill: the older copies only. Keepers and different-grid rows are not in the groups.</summary>
        IEnumerable<string> RootDupPaths()
        {
            if (_rootDups == null) yield break;
            foreach (var g in _rootDups)
                foreach (var r in g.Older)
                    if (r != null && r.E != null && !string.IsNullOrEmpty(r.E.Path)) yield return r.E.Path;
        }

        /// <summary>v18 O: older copies of this family that the search, folder and Selected only filters are showing.</summary>
        List<RootRow> VisibleRootDups(RootDupGroup g)
        {
            if (g == null) return new List<RootRow>();
            var folder = _dupFilters == null ? null : _dupFilters.Folder;
            var selectedOnly = _dupFilters != null && _dupFilters.SelectedOnly;
            return RootDupGroups.Visible(g, _dupQuery, folder, selectedOnly, _dupTicked);
        }

        /// <summary>The family of the current Duplicates row when it is a v18 header or one of its older copies.</summary>
        RootDupGroup RootDupCurrent()
        {
            var row = _dupGrid == null ? null : _dupGrid.CurrentRow;
            if (row == null) return null;
            var g = row.Tag as RootDupGroup;
            if (g != null) return g;
            var hit = row.Tag as RootDupHit;
            return hit == null ? null : hit.Group;
        }

        static TickState RootDupHeaderState(IList<RootRow> visible, ICollection<string> ticked)
        {
            int n = 0, on = 0;
            if (visible == null) return TickState.None;
            foreach (var r in visible)
            {
                if (r == null || r.E == null || string.IsNullOrEmpty(r.E.Path)) continue;
                n++;
                if (ticked.Contains(r.E.Path)) on++;
            }
            if (on == 0 || n == 0) return TickState.None;
            return on == n ? TickState.All : TickState.Some;
        }

        void ToggleRootDup(RootDupGroup g)
        {
            if (g == null) return;
            var paths = new List<string>();
            foreach (var r in VisibleRootDups(g)) if (r != null && r.E != null && !string.IsNullOrEmpty(r.E.Path) && !paths.Contains(r.E.Path)) paths.Add(r.E.Path);
            var allOn = paths.Count > 0 && paths.All(_dupTicked.Contains);
            foreach (var p in paths) { if (allOn) _dupTicked.Remove(p); else _dupTicked.Add(p); }
            RefreshDupTicks();
        }

        /// <summary>Kill the visible safe older copies of this family through the existing confirm. Each one is snapshotted into the 30-day bin first. Numbered-series and more-blocks rows are left.</summary>
        void KillOlderInFamily(RootDupGroup g)
        {
            if (g == null) return;
            List<RootRow> killRows, skipped;
            RootDupGroups.Partition(VisibleRootDups(g), out killRows, out skipped);
            var list = new List<BpEntry>();
            foreach (var r in killRows)
            {
                if (r == null || r.E == null) continue;
                if (!list.Any(e => string.Equals(e.Path, r.E.Path, StringComparison.OrdinalIgnoreCase))) list.Add(r.E);
            }
            var note = RootDupGroups.SkipNote(skipped);
            if (list.Count == 0)
            {
                if (!string.IsNullOrEmpty(note)) SetStatus(note);
                return;
            }
            DeleteBlueprints(list, note);
            foreach (var e in list) _dupTicked.Remove(e.Path);
        }

        /// <summary>v18 family sections, after the copies groups and before Possible copies. Hidden when the type filter is neither possible nor older, or when matched-by is on.</summary>
        void AddRootDupRows(List<DataGridViewRow> rows, string dq)
        {
            if (_rootDups == null || _rootDups.Count == 0 || _dupGrid == null) return;
            if (_dupFilters.Matched.Active) return;
            if (!_dupFilters.Type.Passes(DupFilters.Possible) && !_dupFilters.Type.Passes(DupFilters.Older)) return;
            dq = dq ?? "";
            foreach (var g in _rootDups)
            {
                var members = RootDupGroups.Visible(g, dq, _dupFilters.Folder, _dupFilters.SelectedOnly, _dupTicked);
                if (members.Count == 0) continue;
                var collapsed = dq.Length == 0 && _dupCollapsed.Contains(g.CollapseKey);
                var why = "possible duplicates  ·  box: select the older copies  ·  Kill all older copies in this family keeps the newest and the most complete";
                var hr = new DataGridViewRow();
                hr.CreateCells(_dupGrid, ToCheck(RootDupHeaderState(members, _dupTicked)),
                    (collapsed ? "▸ " : "▾ ") + g.Name + "   " + Plural.N(members.Count, "older copy", "older copies") + (collapsed ? "  · collapsed" : ""),
                    "", members.Where(r => r != null && r.E != null).Sum(r => r.E.Blocks).ToString("N0"), "", "", "older copies", why);
                hr.Tag = g;
                rows.Add(hr);
                if (collapsed) continue;
                foreach (var r in members)
                {
                    var e = r.E;
                    var note = r.Reason ?? "";
                    if (!string.IsNullOrEmpty(r.Flag)) note = note.Length == 0 ? r.Flag : note + "  ·  " + r.Flag;
                    var folder = LibraryScan.FolderOf(e.RelPath);
                    var row = new DataGridViewRow();
                    row.CreateCells(_dupGrid, _dupTicked.Contains(e.Path) ? CheckState.Checked : CheckState.Unchecked,
                        "     " + e.Name + (e.Error != null ? "  (unreadable)" : ""),
                        folder.Length == 0 ? "local" : folder,
                        e.Blocks.ToString("N0"), "", e.Changed.ToString("yyyy-MM-dd HH:mm"), "Possible duplicate", note);
                    row.Tag = new RootDupHit { Group = g, Row = r };
                    rows.Add(row);
                }
            }
        }
    }
}
