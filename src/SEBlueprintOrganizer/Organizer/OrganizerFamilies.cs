using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>Header row of a "Possible family" suggestion in the Duplicates grid.</summary>
    sealed class SuggestGroup { public FamilySuggestion S; public string CollapseKey { get { return "suggest:" + S.Key; } } }
    /// <summary>One blueprint under a suggestion; Overlap is its block-type overlap with the suggestion's first family (0..1).</summary>
    sealed class SuggestRow { public FamilySuggestion S; public BpEntry E; public string Family; public double Overlap; }

    /// <summary>v12e: manual families (Merge into family / Remove from family) and the "Possible family" suggestions.</summary>
    partial class OrganizerForm
    {
        // ---------- the picker dialog (built here so the dialog audit can check it) ----------

        /// <summary>"Merge into family": pick an existing family or type a new name. Merge / Cancel (Esc / ✕ = Cancel). The chosen name is in Tag.</summary>
        internal static Form MergeDialog(string title, string prompt, IList<string> families, string suggested)
        {
            var d = new Form();
            Theme.Dialog(d);
            d.Text = title; d.ClientSize = new Size(520, 190);
            d.Controls.Add(new Label { Text = prompt, Left = 14, Top = 14, Width = 490, Height = 62, ForeColor = Theme.Txt });
            d.Controls.Add(new Label { Text = "Family (pick one or type a new name):", Left = 14, Top = 82, Width = 400, ForeColor = Theme.Dim });
            var cb = new ComboBox { Left = 14, Top = 104, Width = 490, DropDownStyle = ComboBoxStyle.DropDown, BackColor = Theme.Panel, ForeColor = Theme.Txt, FlatStyle = FlatStyle.Flat, MaxDropDownItems = 14 };
            cb.AccessibleName = "Family";
            cb.Items.AddRange(families.Cast<object>().ToArray());
            cb.AutoCompleteMode = AutoCompleteMode.SuggestAppend; cb.AutoCompleteSource = AutoCompleteSource.ListItems;
            cb.Text = suggested ?? "";
            d.Controls.Add(cb);
            ComboFrame.Wrap(cb);   // v12f: border on all four sides, no flicker when the list drops down
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 10, 4, 0), BackColor = Theme.Panel };
            var ok = Theme.Button("Merge", true); ok.DialogResult = DialogResult.OK; ok.AccessibleName = "Merge";
            var cancel = Theme.Button("Cancel"); cancel.DialogResult = DialogResult.Cancel; cancel.AccessibleName = "Cancel";
            bar.Controls.Add(cancel); bar.Controls.Add(ok); d.Controls.Add(bar);
            d.AcceptButton = ok; d.CancelButton = cancel;
            d.Tag = (suggested ?? "").Trim();
            ok.Enabled = ((string)d.Tag).Length > 0;
            cb.TextChanged += (o, e) => { d.Tag = cb.Text.Trim(); ok.Enabled = ((string)d.Tag).Length > 0; };
            return d;
        }

        List<string> AllFamilyNames()
        {
            return Entries.Select(FamilyOf).Where(f => !string.IsNullOrEmpty(f)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Library / Duplicates right-click: put the selected blueprints into one family (stored in their notes files; reversible).</summary>
        internal void MergeIntoFamilyUi(List<BpEntry> list, string suggested = null, IList<string> choices = null)
        {
            list = list.Where(e => e != null).GroupBy(e => e.Path, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
            if (list.Count == 0) return;
            var names = choices != null ? choices.Concat(AllFamilyNames()).Distinct(StringComparer.OrdinalIgnoreCase).ToList() : AllFamilyNames();
            var cur = list.Select(FamilyOf).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var prompt = "Put " + Plural.N(list.Count, "selected blueprint") + " into one family" + (cur.Count == 1 ? " (now in \"" + cur[0] + "\")" : "") + ". It is saved in each blueprint's notes file, a snapshot is taken first, and Remove from family undoes it. Nothing is deleted.";
            using (var d = MergeDialog("Merge into family", prompt, names, suggested ?? (cur.Count == 1 ? cur[0] : names.FirstOrDefault(n => cur.Contains(n, StringComparer.OrdinalIgnoreCase)))))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                var family = (string)d.Tag;
                Bg("Merging " + Plural.N(list.Count, "blueprint") + " into " + family, () => P.MergeIntoFamily(Idx, list.Select(e => e.Path), family),
                    changed => { Idx.UpdateSidecars(); Reload(); SetStatus(changed.Count == 0 ? "Nothing to change: already in family " + family : "Merged " + Plural.N(changed.Count, "blueprint") + " into family " + family); });
            }
        }

        internal void UnmergeUi(List<BpEntry> list)
        {
            list = list.Where(e => e != null && e.FamilyOverride != null).ToList();
            if (list.Count == 0) { SetStatus("None of the selected blueprints was put in a family by hand."); return; }
            Bg("Removing " + Plural.N(list.Count, "blueprint") + " from its family", () => P.UnmergeFamily(Idx, list.Select(e => e.Path)),
                changed => { Idx.UpdateSidecars(); Reload(); SetStatus(Plural.N(changed.Count, "blueprint") + " back in the automatic family"); });
        }

        // ---------- "Possible family" suggestions (Duplicates tab) ----------

        List<FamilySuggestion> _suggestions;
        bool _suggBusy;

        /// <summary>Computes the suggestions off the UI thread (it reads the block types of the few blueprints with related names) and refreshes the tab.</summary>
        void EnsureSuggestions()
        {
            if (_suggestions != null || _suggBusy || Kept == null) return;
            _suggBusy = true;
            var k = Kept;
            Task.Run(() =>
            {
                List<FamilySuggestion> r = null;
                try { r = FamilySuggest.Find(k); } catch (Exception ex) { Log.Warn("Family suggestions: " + ex.Message); }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        _suggBusy = false;
                        if (IsDisposed) return;
                        if (!ReferenceEquals(k, Kept)) { EnsureSuggestions(); return; }
                        _suggestions = r ?? new List<FamilySuggestion>();
                        if (_tab == "dup") RebuildDups();
                        UpdateDupButton();
                    }));
                }
                catch { _suggBusy = false; }
            });
        }

        /// <summary>The suggestion the highlighted row belongs to.</summary>
        FamilySuggestion CurrentSuggestion()
        {
            var row = _dupGrid == null ? null : _dupGrid.CurrentRow;
            if (row == null) return null;
            var g = row.Tag as SuggestGroup; if (g != null) return g.S;
            var r = row.Tag as SuggestRow; return r == null ? null : r.S;
        }

        void MergeSuggestion()
        {
            var s = CurrentSuggestion();
            if (s == null) return;
            MergeIntoFamilyUi(s.Members, s.SuggestedName, s.Families.Select(f => f.Name).ToList());
        }

        void DismissSuggestion()
        {
            var s = CurrentSuggestion();
            if (s == null) return;
            if (!ChoiceDialog.YesCancel(this, "Stop suggesting these " + s.Families.Count + " families as one family?\n\n" + string.Join("\n", s.Families.Select(f => "  " + f.Name)) + "\n\nThe choice is saved in the notes files, so it stays after a restart. Nothing else changes.", "Possible family", false, "Dismiss")) return;
            var reps = s.Reps.ToList();
            Bg("Dismissing a family suggestion", () => P.DismissSuggestion(Idx, reps),
                n => { Idx.UpdateSidecars(); Reload(); SetStatus("Suggestion dismissed"); });
        }

        /// <summary>Entries behind the highlighted rows (duplicate rows and suggestion rows).</summary>
        List<BpEntry> DupHighlightedEntries()
        {
            var res = new List<BpEntry>();
            if (_dupGrid == null) return res;
            foreach (var row in _dupGrid.SelectedRows.Cast<DataGridViewRow>().OrderBy(r => r.Index))
            {
                var d = row.Tag as DupRow; var s = row.Tag as SuggestRow;
                var e = d != null ? d.E : s != null ? s.E : null;
                if (e != null && !res.Any(x => x.Path == e.Path)) res.Add(e);
            }
            return res;
        }

        /// <summary>The suggestion rows of the Duplicates grid (search, filters and collapsing applied).</summary>
        void AddSuggestionRows(List<DataGridViewRow> rows, string dq, ref int shown)
        {
            if (_suggestions == null || _suggestions.Count == 0) return;
            if (_dupFilters.Matched.Active || _dupFilters.SelectedOnly) return;
            if (_dupFilters.Type.Active && !_dupFilters.Type.Selected.Contains(DupFilters.Possible)) return;
            foreach (var s in _suggestions)
            {
                var members = s.Members.Where(e => _dupFilters.Folder.Passes(DupFilters.FolderOf(e.RelPath))).ToList();
                var hit = dq.Length == 0 || TabSearch.Matches(dq, s.SuggestedName, "possible family");
                if (!hit) members = members.Where(e => TabSearch.Matches(dq, e.Name, e.RelPath, FamilyOf(e), "possible family")).ToList();
                if (members.Count == 0) continue;
                shown++;
                var g = new SuggestGroup { S = s };
                var collapsed = dq.Length == 0 && _dupCollapsed.Contains(g.CollapseKey);
                var hr = new DataGridViewRow();
                hr.CreateCells(_dupGrid, System.Windows.Forms.CheckState.Unchecked,
                    (collapsed ? "▸ " : "▾ ") + "Possible family: " + s.SuggestedName + (collapsed ? "  · collapsed" : ""),
                    Plural.N(s.Families.Count, "family", "families") + ", " + Plural.N(s.Members.Count, "blueprint"), s.Members.Sum(x => x.Blocks).ToString("N0"), "", "", "possible family",
                    "same build under different names; every pair of families has at least " + Math.Round(s.MinOverlap * 100) + " % block overlap  ·  right-click: Merge / Dismiss");
                hr.Tag = g;
                rows.Add(hr);
                if (collapsed) continue;
                var rep0 = s.Reps[0];
                foreach (var e in members)
                {
                    var fam = FamilyOf(e);
                    var ov = ReferenceEquals(e, rep0) ? 1.0 : FamilySuggest.Overlap(rep0, e);
                    var row = new DataGridViewRow();
                    row.CreateCells(_dupGrid, System.Windows.Forms.CheckState.Unchecked,
                        "     " + (e.Canonical ? "★ " : "") + e.Name + (e.Error != null ? "  (unreadable)" : ""),
                        LibraryScan.FolderOf(e.RelPath) == "" ? "local" : LibraryScan.FolderOf(e.RelPath),
                        e.Blocks.ToString("N0"), ReferenceEquals(e, rep0) ? "" : Math.Round(ov * 100) + " %", e.Changed.ToString("yyyy-MM-dd HH:mm"),
                        "Possible family", "family \"" + fam + "\"" + (e.FamilyOverride != null ? " (by hand)" : "") + (ReferenceEquals(e, rep0) ? "  ·  the one the others are compared with" : ""));
                    row.Tag = new SuggestRow { S = s, E = e, Family = fam, Overlap = ov };
                    rows.Add(row);
                }
            }
        }
    }
}
