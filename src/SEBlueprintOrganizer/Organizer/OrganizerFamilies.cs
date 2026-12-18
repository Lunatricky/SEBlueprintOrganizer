using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>Header row of a "Possible copies" group in the Duplicates grid.</summary>
    sealed class SuggestGroup { public FamilySuggestion S; public PossibleGroup G; public string CollapseKey { get { return "suggest:" + S.Key; } } }
    /// <summary>One blueprint under a Possible copies group; Overlap is its block-type overlap with the group's first copies group (0..1).</summary>
    sealed class SuggestRow { public FamilySuggestion S; public PossibleRow R; public BpEntry E; public string Family; public double Overlap; }

    /// <summary>
    /// v12e: manual copies groups (Mark as copies of / Remove from copies group, the old "Merge into family"). v13: user-made FAMILIES (Add to family… /
    /// Remove from family) and the "Possible copies" groups (check boxes, select all, a family dropdown per row, Keep separate).
    /// </summary>
    partial class OrganizerForm
    {
        // ---------- the picker dialog (built here so the dialog audit can check it) ----------

        /// <summary>Pick an existing name or type a new one. OK / Cancel (Esc / ✕ = Cancel). The chosen name is in Tag.</summary>
        internal static Form MergeDialog(string title, string prompt, IList<string> families, string suggested, string okText = "Merge", string fieldLabel = "Family (pick one or type a new name):", string newFamilyName = null, int newFamilyAt = 0)
        {
            var d = new QuietForm { Name = "MergeDialog" };   // v15: one remembered size for Merge / Add to family / Mark as copies of
            Theme.Dialog(d);
            d.Text = title; d.ClientSize = new Size(520, 190);
            d.Controls.Add(new Label { Text = prompt, Left = 14, Top = 14, Width = 490, Height = 62, ForeColor = Theme.Txt });
            d.Controls.Add(new Label { Text = fieldLabel, Left = 14, Top = 82, Width = 400, Height = 20, ForeColor = Theme.Dim });   // v13: ends above the combo's frame (82..102; the frame starts at 103)
            var cb = new ComboBox { Left = 14, Top = 104, Width = 490, DropDownStyle = ComboBoxStyle.DropDown, BackColor = Theme.Panel, ForeColor = Theme.Txt, FlatStyle = FlatStyle.Flat, MaxDropDownItems = 14 };
            cb.AccessibleName = "Family";
            cb.Items.AddRange(families.Cast<object>().ToArray());
            if (newFamilyName != null) cb.Items.Insert(Math.Max(0, Math.Min(newFamilyAt, cb.Items.Count)), UserFamilies.NewFamily);   // v17: after the matching families
            cb.AutoCompleteMode = AutoCompleteMode.SuggestAppend; cb.AutoCompleteSource = AutoCompleteSource.ListItems;
            cb.Text = suggested ?? "";
            d.Controls.Add(cb);
            ComboFrame.Wrap(cb);   // v12f: border on all four sides, no flicker when the list drops down
            var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 10, 4, 0), BackColor = Theme.Panel };
            var ok = Theme.Button(okText, true); ok.DialogResult = DialogResult.OK; ok.AccessibleName = okText;
            var cancel = Theme.Button("Cancel"); cancel.DialogResult = DialogResult.Cancel; cancel.AccessibleName = "Cancel";
            bar.Controls.Add(cancel); bar.Controls.Add(ok); d.Controls.Add(bar);
            d.AcceptButton = ok; d.CancelButton = cancel;
            d.Tag = (suggested ?? "").Trim();
            ok.Enabled = ((string)d.Tag).Length > 0;
            cb.TextChanged += (o, e) => { var t = cb.Text.Trim(); d.Tag = t == UserFamilies.NewFamily ? "" : t; ok.Enabled = ((string)d.Tag).Length > 0; };
            if (newFamilyName != null)
                cb.SelectionChangeCommitted += (o, e) =>
                {
                    if (!Equals(cb.SelectedItem, UserFamilies.NewFamily)) return;
                    d.BeginInvoke(new Action(() => { cb.Text = newFamilyName; cb.SelectAll(); }));   // v17: "New family…" puts a name to start from in the box
                };
            return d;
        }

        List<string> AllFamilyNames()
        {
            return Entries.Select(FamilyOf).Where(f => !string.IsNullOrEmpty(f)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>v13: the user-made families.</summary>
        List<string> UserFamilyNames() { return UserFamilies.Build(Entries).Select(f => f.Name).ToList(); }

        /// <summary>Library / Duplicates right-click "Mark as copies of…": put the selected blueprints into one copies group (notes file familyOverride; reversible).</summary>
        internal void MergeIntoFamilyUi(List<BpEntry> list, string suggested = null, IList<string> choices = null)
        {
            list = list.Where(e => e != null).GroupBy(e => e.Path, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
            if (list.Count == 0) return;
            var names = choices != null ? choices.Concat(AllFamilyNames()).Distinct(StringComparer.OrdinalIgnoreCase).ToList() : AllFamilyNames();
            var cur = list.Select(FamilyOf).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var prompt = "Mark " + Plural.N(list.Count, "selected blueprint") + " as copies of one group" + (cur.Count == 1 ? " (now in \"" + cur[0] + "\")" : "") + ". Copies can be killed; a family keeps related builds instead (Add to family…). Saved in each notes file, a snapshot is taken first, and Remove from copies group undoes it.";
            using (var d = MergeDialog("Mark as copies of", prompt, names, suggested ?? (cur.Count == 1 ? cur[0] : names.FirstOrDefault(n => cur.Contains(n, StringComparer.OrdinalIgnoreCase))), "Mark as copies", "Copies group (pick one or type a new name):"))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                var family = (string)d.Tag;
                Bg("Marking " + Plural.N(list.Count, "blueprint") + " as copies of " + family, () => P.MergeIntoFamily(Idx, list.Select(e => e.Path), family),
                    changed => { Idx.UpdateSidecars(); Reload(); SetStatus(changed.Count == 0 ? "Nothing to change: already copies of " + family : Plural.N(changed.Count, "blueprint") + " marked as copies of " + family); });
            }
        }

        internal void UnmergeUi(List<BpEntry> list)
        {
            list = list.Where(e => e != null && e.FamilyOverride != null).ToList();
            if (list.Count == 0) { SetStatus("None of the selected blueprints was marked as copies by hand."); return; }
            Bg("Removing " + Plural.N(list.Count, "blueprint") + " from its copies group", () => P.UnmergeFamily(Idx, list.Select(e => e.Path)),
                changed => { Idx.UpdateSidecars(); Reload(); SetStatus(Plural.N(changed.Count, "blueprint") + " back in the automatic copies group"); });
        }

        // ---------- v13: user-made families ----------

        /// <summary>
        /// "Add to family…": every blueprint goes to the family its row's dropdown names (Possible copies rows); the rest (dropdown on "New family…", or a row
        /// without a dropdown) to the family picked once in the dialog. Each notes file is snapshotted first. Afterwards everything is scored again.
        /// </summary>
        internal void AddToFamilyUi(List<BpEntry> list, bool useRowChoices)
        {
            list = list.Where(e => e != null).GroupBy(e => e.Path, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
            if (list.Count == 0) { SetStatus("Select the blueprints to add to a family first."); return; }
            var direct = new Dictionary<string, List<BpEntry>>(StringComparer.OrdinalIgnoreCase);
            var ask = new List<BpEntry>();
            string suggested = null;
            foreach (var e in list)
            {
                var row = useRowChoices ? PossibleRowOf(e.Path) : null;
                var fam = row == null ? null : PossibleCopies.FamilyOfChoice(ChoiceOf(row));
                if (fam != null) { List<BpEntry> l; if (!direct.TryGetValue(fam, out l)) direct[fam] = l = new List<BpEntry>(); l.Add(e); }
                else { ask.Add(e); if (suggested == null && row != null) suggested = row.S.SuggestedName; }
            }
            if (ask.Count > 0)
            {
                var ufs = UserFamilies.Build(Entries);
                var names = FamilyProposals.PickerOrder(ask, ufs);   // v17: the families the names match first, then the rest A-Z
                var nm = FamilyProposals.MatchingCount(ask, ufs);
                var newName = FamilyProposals.Clean(ask[0].Name);
                var prompt = "Add " + Plural.N(ask.Count, "blueprint") + " to one family: related but different builds you want to keep. Members are never offered as near or possible copies again (exact copies and _1 / (2) copies still are). Saved in each notes file, a snapshot is taken first; Remove from family undoes it.";
                prompt += nm == 0 ? " No family matches the name: pick New family… or type a name." : nm == 1 ? " The family the name matches is listed first." : " The " + nm + " families the names match are listed first.";
                using (var d = MergeDialog("Add to family", prompt, names, suggested ?? (nm > 0 ? names[0] : newName), "Add to family", "Family (pick one or type a new name):", newName, nm))
                {
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    var fam = (string)d.Tag;
                    List<BpEntry> l; if (!direct.TryGetValue(fam, out l)) direct[fam] = l = new List<BpEntry>();
                    l.AddRange(ask);
                }
            }
            var plan = direct.Select(kv => new KeyValuePair<string, List<string>>(kv.Key, kv.Value.Select(x => x.Path).ToList())).ToList();
            Bg("Adding " + Plural.N(list.Count, "blueprint") + " to " + Plural.N(plan.Count, "family", "families"), () =>
            {
                var changed = new List<string>();
                foreach (var kv in plan) changed.AddRange(P.AddToFamily(Idx, kv.Value, kv.Key));
                return changed;
            }, changed =>
            {
                foreach (var e in list) { _dupTicked.Remove(e.Path); _rowChoice.Remove(e.Path); }
                Idx.UpdateSidecars(); Reload();   // re-scores every remaining row (best member, chaining)
                SetStatus(changed.Count == 0 ? "Nothing to change: already in that family" : "Added " + Plural.N(changed.Count, "blueprint") + " to " + string.Join(", ", plan.Select(kv => kv.Key)) + "; the remaining rows were scored again");
            });
        }

        // ---------- v17: suggested families and the one-click Add to <Family> ----------

        void SaveSettingsQuiet() { try { S.Save(); } catch (Exception ex) { Log.Warn("Could not save settings.json: " + ex.Message); } }

        HashSet<string> DeclinedSet() { return new HashSet<string>(S.FamilySuggestDeclined ?? new List<string>(), StringComparer.OrdinalIgnoreCase); }

        /// <summary>
        /// v17: works out the suggestions off the UI thread and opens Suggested families. Create selected adds each selected suggestion's selected blueprints
        /// to its family (each notes file snapshotted first) and remembers what was left unselected. <paramref name="auto"/>: the one automatic opening after
        /// the first scan (only when there is something to suggest).
        /// </summary>
        internal void ShowSuggestedFamilies(bool auto = false)
        {
            if (Idx == null) return;
            var ents = Entries.ToList();
            var declined = (S.FamilySuggestDeclined ?? new List<string>()).ToList();
            if (auto) { S.FamilySuggestShown = true; SaveSettingsQuiet(); }
            Bg("Finding suggested families", () => FamilyProposals.Build(ents, declined), props =>
            {
                if (auto && props.Count == 0) return;
                BeginInvoke(new Action(() =>
                {
                    if (IsDisposed) return;
                    var actions = new SuggestedFamilyActions
                    {
                        Assign = AssignSuggestedNow,
                        RenameExisting = RenameSuggestedFamily,
                        FamilyNames = () => UserFamilyNames(),
                        Library = () => Entries.ToList(),
                        Rules = RootRules.From(S),
                    };
                    using (var d = new SuggestedFamiliesDialog(props, actions))
                    {
                        var ok = d.ShowDialog(this) == DialogResult.OK;
                        var willWrite = FamilyProposals.Plan(d.Proposals).Count > 0 || FamilyProposals.DeclinedEntries(d.Proposals).Any(e => !e.NoFamilySuggestion);
                        if (ok) CreateSuggestedFamilies(d.Proposals);
                        if (d.Changed && (!ok || !willWrite)) { Idx.UpdateSidecars(); Reload(); }
                    }
                }));
            });
        }

        /// <summary>
        /// v18 V: Guided cleanup over the whole library. Families and kills use the snapshot-first paths. <paramref name="auto"/> is the one opening
        /// after the first scan; a test run or a command that must not wait on a window returns without showing it. Opening it remembers that it was shown.
        /// </summary>
        internal void ShowGuidedCleanup(bool auto = false)
        {
            if (Idx == null) return;
            if (auto && (Program.NoActivate || Environment.GetEnvironmentVariable("BPO_NO_PROMPT") == "1")) return;
            if (S.Guided == null) S.Guided = new GuidedProgress();
            GuidedCleanup.MarkShown(S.Guided);
            SaveSettingsQuiet();
            var actions = new GuidedCleanupActions
            {
                Assign = AssignSuggestedNow,
                RenameExisting = RenameSuggestedFamily,
                FamilyNames = () => UserFamilyNames(),
                Library = () => Entries.ToList(),
                Rules = RootRules.From(S),
                Kill = KillGuidedCopies,
                AfterJob = ResetBusyCursors,
                Save = SaveSettingsQuiet,
            };
            using (var d = new GuidedCleanupDialog(Entries.ToList(), S.Guided, RootRules.From(S), actions))
            {
                d.ShowDialog(this);
                SaveSettingsQuiet();
                if (d.Changed) { Idx.UpdateSidecars(); Reload(); }
            }
        }

        /// <summary>v18 N: write userFamily now (snapshot first). Used by Make separate family and Move to family while Suggested families is open.</summary>
        internal bool AssignSuggestedNow(List<BpEntry> list, string family)
        {
            list = (list ?? new List<BpEntry>()).Where(e => e != null && !string.IsNullOrEmpty(e.Path)).GroupBy(e => e.Path, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
            family = (family ?? "").Trim();
            if (list.Count == 0 || family.Length == 0 || Idx == null) return false;
            try
            {
                P.AddToFamily(Idx, list.Select(e => e.Path).ToList(), family);
                Idx.UpdateSidecars();
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn("Suggested families: " + ex.Message);
                SetStatus("Could not update the family: " + ex.Message);
                return false;
            }
        }

        /// <summary>v18 N: rename an existing user family by rewriting userFamily on its current members.</summary>
        internal bool RenameSuggestedFamily(string oldName, string newName)
        {
            oldName = (oldName ?? "").Trim();
            newName = (newName ?? "").Trim();
            if (oldName.Length == 0 || newName.Length == 0 || string.Equals(oldName, newName, StringComparison.Ordinal) || Idx == null) return false;
            var dirs = Entries.Where(e => e != null && e.UserFamily != null && string.Equals(e.UserFamily.Trim(), oldName, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(e.Path)).Select(e => e.Path).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (dirs.Count == 0) return false;
            try
            {
                P.AddToFamily(Idx, dirs, newName);
                Idx.UpdateSidecars();
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn("Suggested families rename: " + ex.Message);
                SetStatus("Could not rename the family: " + ex.Message);
                return false;
            }
        }

        void CreateSuggestedFamilies(List<ProposedFamily> shown)
        {
            var plan = FamilyProposals.WithoutKeeperFollowers(FamilyProposals.Plan(shown), Entries.ToList(), RootRules.From(S));
            // v17 D: what was left unselected is remembered in each blueprint's notes file (it travels with the blueprint), snapshotted first
            var decl = FamilyProposals.DeclinedEntries(shown).Where(e => !e.NoFamilySuggestion).Select(e => e.Path).ToList();
            if (plan.Count == 0 && decl.Count == 0) { SetStatus("No family created"); return; }
            var n = plan.Sum(kv => kv.Value.Count);
            Bg(plan.Count == 0 ? "Remembering " + Plural.N(decl.Count, "blueprint") + " not to suggest again" : "Creating " + Plural.N(plan.Count, "family", "families") + " (" + Plural.N(n, "blueprint") + ")", () =>
            {
                var changed = new List<string>();
                foreach (var kv in plan) changed.AddRange(P.AddToFamily(Idx, kv.Value, kv.Key));
                var declined = decl.Count == 0 ? 0 : P.DeclineFamilySuggestions(Idx, decl).Count;
                return new KeyValuePair<List<string>, int>(changed, declined);
            }, r =>
            {
                Idx.UpdateSidecars(); Reload();
                var tail = r.Value > 0 ? "; " + Plural.N(r.Value, "blueprint") + " not suggested again (remembered in its notes file)" : "";
                SetStatus(plan.Count == 0 ? "No family created" + tail : Plural.N(r.Key.Count, "blueprint") + " put in " + Plural.N(plan.Count, "family", "families") + " (" + string.Join(", ", plan.Select(kv => kv.Key)) + ")" + tail);
            });
        }

        /// <summary>
        /// v17 D: the first v17 builds kept the declined blueprints in settings.json; after a scan they move into the blueprints' notes files (each snapshotted
        /// first) and settings.json drops the list. <paramref name="then"/> runs afterwards (the automatic Suggested families).
        /// </summary>
        void MigrateFamilyDeclines(Action then)
        {
            Bg("Moving declined family suggestions into the notes files", () => { int dropped; var n = P.MigrateFamilyDeclines(Idx, S, out dropped); return new[] { n, dropped }; }, r =>
            {
                SaveSettingsQuiet(); Idx.UpdateSidecars(); Reload();
                SetStatus(Plural.N(r[0], "declined family suggestion") + " moved from settings.json into the blueprints' notes files" + (r[1] > 0 ? " (" + Plural.N(r[1], "folder") + " no longer in the library dropped)" : ""));
                if (then != null) then();
            });
        }

        /// <summary>v17: the family all the blueprints' names match (exactly one existing family each, the same one); null otherwise (then Add to family… is the way).</summary>
        internal UserFamily OneClickFamily(List<BpEntry> list)
        {
            if (list == null || list.Count == 0) return null;
            return FamilyProposals.OneClickAll(list, UserFamilies.Build(Entries), DeclinedSet());
        }

        /// <summary>v17: the one-click "Add to &lt;Family&gt;": straight into that family, no dialog (each notes file snapshotted first).</summary>
        internal void AddToFamilyDirect(List<BpEntry> list, string family)
        {
            list = list.Where(e => e != null).GroupBy(e => e.Path, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
            if (list.Count == 0 || string.IsNullOrWhiteSpace(family)) return;
            var dirs = list.Select(e => e.Path).ToList();
            Bg("Adding " + Plural.N(list.Count, "blueprint") + " to " + family, () => P.AddToFamily(Idx, dirs, family), changed =>
            {
                foreach (var e in list) { _dupTicked.Remove(e.Path); _rowChoice.Remove(e.Path); }
                Idx.UpdateSidecars(); Reload();
                SetStatus(changed.Count == 0 ? "Nothing to change: already in " + family : "Added " + Plural.N(changed.Count, "blueprint") + " to " + family);
            });
        }

        /// <summary>
        /// v17 C: Family rules. The three word lists with a live preview; Save stores them in settings.json and makes them the lists in use. Families are never
        /// changed; only Suggested families and the one-click family follow the new lists.
        /// </summary>
        internal void ShowFamilyRules()
        {
            var ents = Entries.ToList();
            var declined = (S.FamilySuggestDeclined ?? new List<string>()).ToList();
            using (var d = new FamilyRulesDialog(ents, declined, FamilyRules.From(S)))
            {
                if (d.ShowDialog(this) != DialogResult.OK || d.Rules == null) return;
                d.Rules.SaveTo(S); SaveSettingsQuiet();
                FamilyRules.Current = d.Rules;
                Reload();   // v17 F: Possible copies follow the words that split too (recomputed when the Duplicates tab is shown)
                SetStatus("Family rules saved (" + Plural.N(d.Rules.Ignore.Count, "word") + " ignored, " + Plural.N(d.Rules.Split.Count, "word") + " that split, " + Plural.N(d.Rules.KeepTogether.Count, "pair") + " kept together). Families are not changed; Suggested families and Possible copies use the new lists.");
            }
        }

        internal void RemoveFromFamilyUi(List<BpEntry> list)
        {
            list = list.Where(e => e != null && e.UserFamily != null).ToList();
            if (list.Count == 0) { SetStatus("None of the selected blueprints is in a family."); return; }
            Bg("Removing " + Plural.N(list.Count, "blueprint") + " from its family", () => P.RemoveFromFamily(Idx, list.Select(e => e.Path)),
                changed =>
                {
                    Idx.UpdateSidecars(); Reload(); SetStatus(Plural.N(changed.Count, "blueprint") + " taken out of its family (not suggested for a family again: noted in its notes file)");
                });
        }

        /// <summary>"Keep separate" on one Possible copies row: only that row leaves the group (saved in its notes file).</summary>
        void KeepSeparateUi(PossibleRow r)
        {
            if (r == null) return;
            if (!ChoiceDialog.YesCancel(this, "Keep \"" + r.E.Name + "\" separate from this Possible copies group?\n\nOnly this row leaves the group; the others stay. Saved in its notes file (a snapshot is taken first), so it stays after a restart.", "Keep separate", false, "Keep separate")) { RebuildDups(); return; }
            var others = r.S.Members.Where(x => !string.Equals(x.Path, r.E.Path, StringComparison.OrdinalIgnoreCase)).ToList();
            Bg("Keeping " + r.E.Name + " separate", () => P.KeepSeparate(Idx, r.E, others),
                ch => { _dupTicked.Remove(r.E.Path); _rowChoice.Remove(r.E.Path); Idx.UpdateSidecars(); Reload(); SetStatus(r.E.Name + " is kept separate from that group"); });
        }

        // ---------- "Possible copies" (Duplicates tab) ----------

        List<FamilySuggestion> _suggestions;
        List<PossibleGroup> _possible = new List<PossibleGroup>();
        /// <summary>v13: the dropdown choice per row (path -> label); a row without an entry uses its default (the best family, else New family…).</summary>
        readonly Dictionary<string, string> _rowChoice = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        bool _suggBusy;

        string ChoiceOf(PossibleRow r)
        {
            string c;
            if (_rowChoice.TryGetValue(r.E.Path, out c) && r.Choices.Contains(c)) return c;
            return r.DefaultChoice;
        }

        PossibleRow PossibleRowOf(string path)
        {
            return _possible.SelectMany(g => g.Rows).FirstOrDefault(r => string.Equals(r.E.Path, path, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Computes the groups off the UI thread (it reads the block types of the few blueprints with related names) and refreshes the tab.</summary>
        void EnsureSuggestions()
        {
            if (_suggestions != null || _suggBusy || Kept == null) return;
            _suggBusy = true;
            var k = Kept;
            var ents = Entries.ToList();
            Task.Run(() =>
            {
                List<FamilySuggestion> r = null; List<PossibleGroup> pg = null;
                try { r = FamilySuggest.Find(k); pg = PossibleCopies.Build(r, ents, k); } catch (Exception ex) { Log.Warn("Possible copies: " + ex.Message); }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        _suggBusy = false;
                        if (IsDisposed) return;
                        if (!ReferenceEquals(k, Kept)) { EnsureSuggestions(); return; }
                        _suggestions = r ?? new List<FamilySuggestion>();
                        _possible = pg ?? new List<PossibleGroup>();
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

        void DismissSuggestion()
        {
            var s = CurrentSuggestion();
            if (s == null) return;
            if (!ChoiceDialog.YesCancel(this, "Stop suggesting these " + s.Families.Count + " copies groups as possible copies of each other?\n\n" + string.Join("\n", s.Families.Select(f => "  " + f.Name)) + "\n\nThe choice is saved in the notes files, so it stays after a restart. Nothing else changes. (Keep separate in a row's dropdown takes out only that row.)", "Possible copies", false, "Dismiss")) return;
            var reps = s.Reps.ToList();
            Bg("Dismissing a Possible copies group", () => P.DismissSuggestion(Idx, reps),
                n => { Idx.UpdateSidecars(); Reload(); SetStatus("Possible copies group dismissed"); });
        }

        /// <summary>Entries behind the highlighted rows (duplicate rows and Possible copies rows).</summary>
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

        /// <summary>The Possible copies rows of the Duplicates grid (search, filters and collapsing applied).</summary>
        void AddSuggestionRows(List<DataGridViewRow> rows, string dq, ref int shown)
        {
            if (_possible == null || _possible.Count == 0) return;
            if (_dupFilters.Matched.Active) return;
            if (_dupFilters.Type.Active && !_dupFilters.Type.Selected.Contains(DupFilters.Possible)) return;
            var addCol = _dupGrid.Columns["addto"].Index;
            foreach (var pg in _possible)
            {
                var s = pg.S;
                var members = pg.Rows.Where(r => _dupFilters.Folder.Passes(DupFilters.FolderOf(r.E.RelPath))).ToList();
                var hit = dq.Length == 0 || TabSearch.Matches(dq, s.SuggestedName, "possible copies");
                if (!hit) members = members.Where(r => TabSearch.Matches(dq, r.E.Name, r.E.RelPath, FamilyOf(r.E), r.E.UserFamily ?? "", "possible copies", r.Why)).ToList();
                if (_dupFilters.SelectedOnly) members = members.Where(r => _dupTicked.Contains(r.E.Path)).ToList();
                if (members.Count == 0) continue;
                shown++;
                var g = new SuggestGroup { S = s, G = pg };
                var collapsed = dq.Length == 0 && _dupCollapsed.Contains(g.CollapseKey);
                var hr = new DataGridViewRow();
                hr.CreateCells(_dupGrid, ToCheck(PossibleCopies.HeaderState(pg, _dupTicked)),
                    (collapsed ? "▸ " : "▾ ") + "Possible copies: " + s.SuggestedName + (collapsed ? "  · collapsed" : ""),
                    Plural.N(s.Families.Count, "copies group", "copies groups") + ", " + Plural.N(pg.Rows.Count, "blueprint"), pg.Rows.Sum(x => x.E.Blocks).ToString("N0"), "", "", "possible copies",
                    "same build under different names; every pair has at least " + Math.Round(s.MinOverlap * 100) + " % block overlap  ·  box: select all but the newest full blueprint");
                hr.Tag = g;
                rows.Add(hr);
                if (collapsed) continue;
                foreach (var r in members)
                {
                    var e = r.E;
                    var row = new DataGridViewRow();
                    row.CreateCells(_dupGrid, _dupTicked.Contains(e.Path) ? System.Windows.Forms.CheckState.Checked : System.Windows.Forms.CheckState.Unchecked,
                        "     " + (e.Canonical ? "★ " : "") + e.Name + (e.Error != null ? "  (unreadable)" : ""),
                        LibraryScan.FolderOf(e.RelPath) == "" ? "local" : LibraryScan.FolderOf(e.RelPath),
                        e.Blocks.ToString("N0"), r.Overlap >= 0.9995 && ReferenceEquals(e, s.Reps[0]) ? "" : Math.Round(r.Overlap * 100) + " %", e.Changed.ToString("yyyy-MM-dd HH:mm"),
                        r.CanSelect ? "Possible copy" : r.IsNewest ? "Newest (kept)" : e.UserFamily != null ? "In family" : "Kept",
                        r.Why + "  ·  copies group \"" + r.CopiesOf + "\"" + (e.FamilyOverride != null ? " (by hand)" : ""));
                    var cc = new DataGridViewComboBoxCell { FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing };   // v13: the grid paints a light system button; CellPainting draws a dark one
                    cc.Items.AddRange(r.Choices.Cast<object>().ToArray());
                    cc.Value = ChoiceOf(r);
                    cc.Style.BackColor = Theme.Panel; cc.Style.ForeColor = Theme.Txt; cc.Style.Padding = new Padding(0, 0, 18, 0);
                    cc.ToolTipText = r.Candidates.Count == 0 ? "No family matches yet: New family… makes one with Add to family…; Keep separate takes only this row out of the group." : "Families ranked by block similarity to their best-matching member (then more builds, then newest). Add to family… uses this choice; Keep separate takes only this row out of the group.";
                    row.Cells[addCol] = cc;
                    row.Tag = new SuggestRow { S = s, R = r, E = e, Family = r.CopiesOf, Overlap = r.Overlap };
                    rows.Add(row);
                }
            }
        }
    }
}
