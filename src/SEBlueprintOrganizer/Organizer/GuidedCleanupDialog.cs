using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;
using CheckState = System.Windows.Forms.CheckState;

namespace SEBlueprintOrganizer
{
    /// <summary>
    /// v18 U: the writes behind Guided cleanup. Null in the audits, which only read the window.
    /// Assign and RenameExisting are the snapshot-first family paths. Kill starts the 30-day bin batch and calls back with what was deleted.
    /// </summary>
    class GuidedCleanupActions
    {
        public Func<List<BpEntry>, string, bool> Assign;
        public Func<string, string, bool> RenameExisting;
        public Func<IList<string>> FamilyNames;
        public Func<IList<BpEntry>> Library;
        public RootRules Rules;
        public Func<List<BpEntry>, Action<List<BpEntry>>, bool> Kill;
        public Action AfterJob;
        public Action Save;
    }

    /// <summary>One grid row: a block header, or one blueprint under it.</summary>
    sealed class GuidedHit
    {
        public bool Header;
        public GuidedBlock Block;
        public GuidedVariant Variant;
        public GuidedRow Row;
        /// <summary>The name cell expands or folds this variant's older copies.</summary>
        public bool Fold;
    }

    /// <summary>
    /// v18 U: Guided cleanup. Six steps over <see cref="GuidedCleanup"/>. Families and kills go through the existing snapshot-first paths.
    /// Nothing is written until the player moves forward. Cancel writes nothing new. Save &amp; stop keeps the step for later.
    /// </summary>
    class GuidedCleanupDialog : QuietForm
    {
        readonly List<BpEntry> _entries = new List<BpEntry>();
        readonly GuidedProgress _progress;
        readonly RootRules _rules;
        readonly GuidedCleanupActions _actions;
        readonly GuidedDecisions _decisions;
        readonly HashSet<string> _handled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> _expanded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> _existingNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> _rowChoice = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> _headerChoice = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        readonly Label _title;
        readonly Label _story;
        readonly Label _extra;
        readonly Label _sum;
        readonly FlowLayoutPanel _pass;
        readonly RadioButton _onlyNew;
        readonly RadioButton _full;
        readonly FlowLayoutPanel _selBar;
        readonly DataGridView _g;
        readonly Button _go;
        readonly Button _skip;
        readonly Button _stop;
        readonly Button _cancel;

        GuidedFlow _flow;
        int _step = 1;
        int _screen;
        int _leftAtOpen;
        int _familiesCreated;
        int _joined;
        int _binned;
        int _skipped;
        bool _filling;
        bool _finished;
        bool _busyKill;
        bool _ran;

        /// <summary>True after a family write or a kill. The caller reloads even when the dialog is cancelled.</summary>
        public bool Changed { get; private set; }

        public GuidedCleanupDialog(IList<BpEntry> entries) : this(entries, null, null, null) { }

        public GuidedCleanupDialog(IList<BpEntry> entries, GuidedProgress progress, RootRules rules, GuidedCleanupActions actions)
        {
            _actions = actions;
            _rules = rules ?? RootRules.Defaults();
            _progress = progress ?? new GuidedProgress();
            GuidedCleanup.Ensure(_progress);
            _decisions = new GuidedDecisions
            {
                AcceptedFamilies = new List<string>(),
                AcceptedJoins = new List<string>(),
                Moves = new List<GuidedMove>(),
                Binned = new List<string>(),
                ConfirmedRound1Families = new List<string>(),
            };
            foreach (var e in entries ?? new BpEntry[0])
            {
                if (e == null) continue;
                var copy = e.Clone();
                _entries.Add(copy);
                if (!string.IsNullOrWhiteSpace(copy.UserFamily)) _existingNames.Add(copy.UserFamily.Trim());
            }
            _leftAtOpen = _progress.LeftAlone == null ? 0 : _progress.LeftAlone.Count;
            RecoverCompletedDecisions();

            Name = "GuidedCleanupDialog";
            Text = "Guided cleanup";
            Dlg.Sizable(this, 900, 600);
            MinimizeBox = false;

            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
            _title = Dlg.Title("Guided cleanup");
            _story = Dlg.Note("", null, 860);
            _extra = Dlg.Note("", null, 860);
            top.Controls.Add(_title);
            top.Controls.Add(_story);
            top.Controls.Add(_extra);

            _pass = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Bg, Margin = new Padding(0, 0, 0, 4) };
            _onlyNew = new RadioButton { Text = "Only what's new", AutoSize = true, ForeColor = Theme.Txt, BackColor = Theme.Bg, Margin = new Padding(0, 4, 16, 0) };
            _full = new RadioButton { Text = "Full pass", AutoSize = true, ForeColor = Theme.Txt, BackColor = Theme.Bg, Margin = new Padding(0, 4, 8, 0) };
            _onlyNew.AccessibleName = "Only what's new";
            _full.AccessibleName = "Full pass";
            _pass.Controls.Add(_onlyNew);
            _pass.Controls.Add(_full);
            top.Controls.Add(_pass);

            _selBar = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Bg, Margin = new Padding(0, 4, 0, 0) };
            var all = Theme.Button("Select all"); all.AccessibleName = "Select all";
            all.Click += (o, e) => SelectVisible(true);
            var none = Theme.Button("Select none"); none.AccessibleName = "Select none";
            none.Click += (o, e) => SelectVisible(false);
            _sum = new Label { AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(8, 9, 0, 0) };
            _selBar.Controls.AddRange(new Control[] { all, none, _sum });
            top.Controls.Add(_selBar);
            HeadLayout.Head(top);

            _g = new DataGridView();
            Theme.StyleGrid(_g);
            _g.Dock = DockStyle.Fill;
            _g.AccessibleName = "Guided cleanup";
            _g.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
            _g.MultiSelect = true;
            _g.ReadOnly = false;
            _g.ShowCellToolTips = true;
            _g.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
            var selCol = new DataGridViewCheckBoxColumn { Name = "sel", HeaderText = "Select", Width = 64, ReadOnly = true, ThreeState = true };
            selCol.TrueValue = true;   // member rows stay bool, so a selected row is still true
            selCol.FalseValue = false;
            selCol.IndeterminateValue = CheckState.Indeterminate;   // a header with only some rows selected
            _g.Columns.Add(selCol);
            OrganizerForm.AddCol(_g, "name", "Name", 240);
            OrganizerForm.AddCol(_g, "family", "Family", 180);
            OrganizerForm.AddCol(_g, "note", "Note", 280, fill: true);
            _g.Columns["note"].DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            _g.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.DisplayedCellsExceptHeaders;
            foreach (DataGridViewColumn c in _g.Columns) c.SortMode = DataGridViewColumnSortMode.NotSortable;
            _g.Columns["name"].ReadOnly = true;
            _g.Columns["note"].ReadOnly = true;
            _g.CellBeginEdit += (o, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0 || _g.Columns[e.ColumnIndex].Name != "family" || !(_g.Rows[e.RowIndex].Cells[e.ColumnIndex] is DataGridViewComboBoxCell))
                    e.Cancel = true;
            };
            _g.CellEndEdit += OnCellEndEdit;
            _g.EditingControlShowing += OnEditing;
            _g.DataError += (o, e) => { e.ThrowException = false; };
            _g.CellMouseClick += OnGridClick;
            _g.CellClick += (o, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0 || _g.Columns[e.ColumnIndex].Name != "family") return;
                if (_g.Rows[e.RowIndex].Cells[e.ColumnIndex] is DataGridViewComboBoxCell) _g.BeginEdit(true);
            };
            _g.KeyDown += (o, e) =>
            {
                if (e.KeyCode != Keys.Space || _g.IsCurrentCellInEditMode) return;
                var hits = _g.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Tag as GuidedHit).Where(h => h != null).ToList();
                foreach (var h in hits)
                {
                    if (h.Header) FlipHeader(h.Block);
                    else if (h.Row != null && !h.Row.Context && !h.Row.Repeated) h.Row.Selected = !h.Row.Selected;
                }
                Fill();
                e.Handled = true;
            };
            _g.CellMouseDown += (o, e) =>
            {
                if (e.Button != MouseButtons.Right || e.RowIndex < 0 || e.ColumnIndex < 0) return;
                if (!_g.Rows[e.RowIndex].Selected) _g.CurrentCell = _g.Rows[e.RowIndex].Cells[e.ColumnIndex];
            };
            _g.CellFormatting += OnFormat;
            _g.ContextMenuStrip = BuildMenu();

            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Bg, Padding = new Padding(0, 8, 0, 0) };
            _cancel = Theme.Button("Cancel"); _cancel.DialogResult = DialogResult.Cancel; _cancel.AccessibleName = "Cancel";
            _go = Theme.Button("Start", true); _go.AccessibleName = "Start";
            _go.Click += (o, e) => OnGo();
            _skip = Theme.Button("Skip step"); _skip.AccessibleName = "Skip step";
            _skip.Click += (o, e) => OnSkip();
            _stop = Theme.Button("Save && stop"); _stop.AccessibleName = "Save & stop";
            _stop.Click += (o, e) => OnStop();
            bottom.Controls.Add(_cancel);
            bottom.Controls.Add(_go);
            bottom.Controls.Add(_skip);
            bottom.Controls.Add(_stop);
            CancelButton = _cancel;

            Controls.Add(_g);
            Controls.Add(bottom);
            Controls.Add(top);

            _filling = true;
            if (_progress.FullPass) _full.Checked = true; else _onlyNew.Checked = true;
            _filling = false;
            _onlyNew.CheckedChanged += (o, e) => OnPassChanged();
            _full.CheckedChanged += (o, e) => OnPassChanged();
            ShowStep(GuidedCleanup.MeetStep);
        }

        /// <summary>Fills a step without showing the window. The audits and the GUI shots use it.</summary>
        internal void ShowStep(int step)
        {
            if (step < 1) step = 1;
            if (step > GuidedCleanup.StepCount) step = GuidedCleanup.StepCount;
            _step = step;
            _screen = 0;
            _expanded.Clear();
            SeedHandled();
            Rebuild();
            ApplyChrome();
            Fill();
            RememberHere();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_finished) RememberHere();
            SaveProgress();
            base.OnFormClosing(e);
        }

        void OnPassChanged()
        {
            if (_filling || _step != GuidedCleanup.MeetStep || !ShowPassChoice()) return;
            Rebuild();
            ApplyChrome();
        }

        void OnGo()
        {
            if (_busyKill) return;
            EndEdit();
            if (_step == GuidedCleanup.MeetStep) { OnMeet(); return; }
            if (_step == GuidedCleanup.WrapStep) { OnDone(); return; }
            if (IsDup(_step)) { CommitDups(); return; }
            CommitFamilyScreen();
            AdvanceAfterCommit();
        }

        void OnMeet()
        {
            if (SavedProgress() && !_ran)
            {
                _ran = true;
                var resume = GuidedCleanup.NextStep(_progress);
                ShowStep(resume == 0 ? GuidedCleanup.WrapStep : resume);
                return;
            }
            GuidedCleanup.BeginRun(_progress, ShowPassChoice() && _full.Checked);
            GuidedCleanup.CompleteStep(_progress, GuidedCleanup.MeetStep);
            _ran = true;
            SaveProgress();
            var next = GuidedCleanup.NextStep(_progress);
            ShowStep(next == 0 ? GuidedCleanup.WrapStep : next);
        }

        void OnSkip()
        {
            if (_busyKill || _step < GuidedCleanup.Families1 || _step > GuidedCleanup.Duplicates2) return;
            var step = CurrentStepObj();
            if (step != null)
            {
                foreach (var row in GuidedCleanup.DecisionRows(step))
                {
                    if (row == null || Handled(row)) continue;
                    _skipped++;
                    MarkHandled(row);
                }
            }
            GuidedCleanup.SkipStep(_progress, _step);
            SaveProgress();
            var next = GuidedCleanup.NextStep(_progress);
            ShowStep(next == 0 ? GuidedCleanup.WrapStep : next);
        }

        void OnStop()
        {
            if (_busyKill) return;
            RememberHere();
            SaveProgress();
            DialogResult = DialogResult.Cancel;
        }

        void OnDone()
        {
            _finished = true;
            GuidedCleanup.FinishRun(_progress, GuidedCleanup.ShownKeys(_flow, _progress));
            SaveProgress();
            DialogResult = DialogResult.OK;
        }

        void AdvanceAfterCommit()
        {
            var step = CurrentStepObj();
            int screens = step == null || step.Screens == null ? 0 : step.Screens.Count;
            if (_screen + 1 < screens)
            {
                _screen++;
                ApplyChrome();
                Fill();
                return;
            }
            GuidedCleanup.CompleteStep(_progress, _step);
            SaveProgress();
            var next = GuidedCleanup.NextStep(_progress);
            ShowStep(next == 0 ? GuidedCleanup.WrapStep : next);
        }

        void Rebuild()
        {
            var opt = new GuidedOptions { Rules = _rules, Decisions = _decisions };
            if (ShowPassChoice())
            {
                opt.FullPass = _full.Checked;
                opt.OnlyNew = !_full.Checked;
            }
            _flow = GuidedCleanup.Build(_entries, _progress, opt);
        }

        void ApplyChrome()
        {
            var step = CurrentStepObj();
            int screens = step == null || step.Screens == null ? 0 : step.Screens.Count;
            var title = step == null ? "Guided cleanup" : "Step " + _step + " of " + GuidedCleanup.StepCount + "  ·  " + step.Title;
            if (screens > 1) title += "  ·  screen " + (_screen + 1) + " of " + screens;
            var screen = CurrentScreen();
            if (screen != null && screen.OwnFamily && !string.IsNullOrEmpty(screen.FamilyName)) title += "  ·  " + screen.FamilyName;
            _title.Text = title;
            _story.Text = step == null ? "" : (step.Story ?? "");
            _extra.Text = ExtraText(step, screen);
            _pass.Visible = ShowPassChoice();
            bool table = _step >= GuidedCleanup.Families1 && _step <= GuidedCleanup.Duplicates2;
            _selBar.Visible = table;
            _g.Visible = table;
            _skip.Visible = table;
            _stop.Visible = table;
            if (_g.Columns.Contains("family")) _g.Columns["family"].Visible = _step == GuidedCleanup.Families2;
            _go.Text = GoText(screens);
            _go.AccessibleName = _go.Text;
            bool kill = IsDup(_step);
            AcceptButton = kill ? (IButtonControl)_cancel : _go;
        }

        string GoText(int screens)
        {
            if (_step == GuidedCleanup.MeetStep) return SavedProgress() && !_ran ? "Resume" : "Start";
            if (_step == GuidedCleanup.WrapStep) return "Done";
            if (screens > 1 && _screen < screens - 1) return "Next";
            return "Continue";
        }

        string ExtraText(GuidedStep step, GuidedScreen screen)
        {
            if (_step == GuidedCleanup.MeetStep)
            {
                var text = MeetText(step == null ? null : step.Meet) + " Cancel closes this and writes nothing.";
                if (SavedProgress() && !_ran)
                {
                    var n = GuidedCleanup.NextStep(_progress);
                    if (n == 0) n = GuidedCleanup.WrapStep;
                    text += " Saved progress: resume at step " + n + ".";
                }
                return text;
            }
            if (_step == GuidedCleanup.WrapStep)
            {
                var line = TallyLine();
                if (_joined > 0) line += " " + Plural.N(_joined, "blueprint") + " added to a family that already existed.";
                return line;
            }
            if (step == null) return "";
            if (IsDup(_step))
            {
                var text = Plural.N(step.SafeKills, "safe copy", "safe copies") + " for the " + HistoryStore.BinDays + "-day bin";
                if (step.NeedsCheck > 0) text += ", " + Plural.N(step.NeedsCheck, "copy", "copies") + " left for you to check";
                return text + ".";
            }
            var rows = screen == null ? step.Rows : screen.RowCount;
            var textF = Plural.N(rows, "row") + " on this screen.";
            if (screen != null && screen.OwnFamily) textF += " Older copies are folded under each keeper. Select the name to show them.";
            if (_step == GuidedCleanup.Families2) textF += " Matching roots are listed first. Leave it alone skips that row.";
            return textF;
        }

        static string MeetText(GuidedMeet meet)
        {
            if (meet == null) return "";
            var blueprints = meet.OnlyNew
                ? Plural.N(meet.Blueprints, "new blueprint") + " (of " + meet.LibraryBlueprints + ")"
                : Plural.N(meet.Blueprints, "blueprint");
            return blueprints + ", " + Plural.N(meet.ExistingFamilies, "existing family", "existing families")
                + ", " + Plural.N(meet.Round1Families, "round-1 family", "round-1 families")
                + ", " + Plural.N(meet.SafeDuplicates, "safe possible duplicate")
                + ", " + Plural.N(meet.Round2Items, "round-2 item")
                + " (" + meet.Ambiguous + " ambiguous, " + meet.MultiFamily + " multi-family, " + Plural.N(meet.Joins, "join") + ").";
        }

        string TallyLine()
        {
            return Plural.N(_familiesCreated, "family", "families") + " created, "
                + Plural.N(_binned, "copy", "copies") + " binned, "
                + LeftShown() + " left alone, "
                + _skipped + " skipped.";
        }

        int LeftShown()
        {
            if (_progress == null || _progress.FullPass || _progress.LeftAlone == null) return 0;
            return Math.Max(0, _progress.LeftAlone.Count - _leftAtOpen);
        }

        void Fill()
        {
            EndEdit();
            _filling = true;
            _g.Rows.Clear();
            var screen = CurrentScreen();
            int shown = 0, selected = 0;
            if (screen != null && screen.Blocks != null && _step >= GuidedCleanup.Families1 && _step <= GuidedCleanup.Duplicates2)
            {
                foreach (var block in screen.Blocks)
                {
                    if (block == null) continue;
                    AddHeader(screen, block);
                    foreach (var variant in block.Variants ?? new List<GuidedVariant>())
                    {
                        if (variant == null) continue;
                        int olderLeft = 0;
                        foreach (var olderRow in variant.Older ?? new List<GuidedRow>())
                            if (olderRow != null && !Handled(olderRow)) olderLeft++;
                        bool fold = FoldsOlder(screen) && olderLeft > 0;
                        bool open = !fold || _expanded.Contains(VariantKey(block, variant));
                        int keepers = 0;
                        if (block.ShowKeepers)
                        {
                            foreach (var row in variant.Keepers ?? new List<GuidedRow>())
                            {
                                if (row == null || Handled(row)) continue;
                                AddBlueprint(screen, block, variant, row, false, fold && keepers == 0, open, olderLeft);
                                keepers++;
                                if (!row.Context && !row.Repeated) { shown++; if (row.Selected) selected++; }
                            }
                        }
                        if (!fold || open || keepers == 0)
                        {
                            foreach (var row in variant.Older ?? new List<GuidedRow>())
                            {
                                if (row == null || Handled(row)) continue;
                                AddBlueprint(screen, block, variant, row, true, false, true, 0);
                                if (!row.Context && !row.Repeated) { shown++; if (row.Selected) selected++; }
                            }
                        }
                    }
                }
            }
            _sum.Text = Plural.N(shown, "row") + ", " + Plural.N(selected, "selected", "selected");
            _filling = false;
        }

        void AddHeader(GuidedScreen screen, GuidedBlock block)
        {
            var decisions = DecisionRows(block).Where(r => !Handled(r)).ToList();
            bool dup = IsDup(_step);
            var relevant = dup ? decisions.Where(r => !r.NeedsCheck).ToList() : decisions;
            var state = GuidedCleanup.HeaderSelect(relevant);
            var name = HeaderName(block);
            var note = GuidedCleanup.HeaderNote(block);
            object box = state == TickState.All ? (object)true : state == TickState.Some ? (object)CheckState.Indeterminate : false;
            int i = _g.Rows.Add(box, name, "", note);
            var gridRow = _g.Rows[i];
            gridRow.Tag = new GuidedHit { Header = true, Block = block };
            gridRow.Cells["note"].ToolTipText = note;
            if (state == TickState.Some) gridRow.Cells["sel"].ToolTipText = "Some of these rows are selected";
            if (_step == GuidedCleanup.Families2) SetFamilyCell(gridRow, block, null, Choices(block), HeaderChoice(block));
        }

        void AddBlueprint(GuidedScreen screen, GuidedBlock block, GuidedVariant variant, GuidedRow row, bool older, bool fold, bool open, int olderLeft)
        {
            bool decision = row != null && !row.Context && !row.Repeated;
            var name = row.Name ?? "";
            if (older) name = "    " + name;
            if (fold) name = (open ? "▾ " : "▸ ") + name + "  (" + Plural.N(olderLeft, "older copy", "older copies") + ")";
            var note = NoteOf(row);
            int i = _g.Rows.Add(decision && row.Selected, name, "", note);
            var gridRow = _g.Rows[i];
            gridRow.Tag = new GuidedHit { Block = block, Variant = variant, Row = row, Fold = fold };
            gridRow.Cells["note"].ToolTipText = note;
            if (_step == GuidedCleanup.Families2 && decision) SetFamilyCell(gridRow, block, row, Choices(block), RowChoice(block, row));
        }

        void SetFamilyCell(DataGridViewRow gridRow, GuidedBlock block, GuidedRow row, List<string> choices, string value)
        {
            if (choices == null || choices.Count == 0) return;
            var cell = new DataGridViewComboBoxCell { DisplayStyle = DataGridViewComboBoxDisplayStyle.ComboBox, FlatStyle = FlatStyle.Flat };
            foreach (var item in choices) cell.Items.Add(item);
            if (!string.IsNullOrEmpty(value) && !cell.Items.Contains(value)) cell.Items.Insert(Math.Max(0, cell.Items.Count - 1), value);
            cell.Value = string.IsNullOrEmpty(value) ? choices[0] : value;
            gridRow.Cells["family"] = cell;
        }

        static string HeaderName(GuidedBlock block)
        {
            if (block == null) return "";
            if (block.Kind == "join") return "Join? " + (block.Name ?? "") + " → " + (block.Existing ?? "");
            if (block.Kind == "multi") return "Also fits another family · " + (block.Name ?? "");
            if (block.Kind == "duplicates") return block.Name ?? "";
            return block.Name ?? "";
        }

        static string NoteOf(GuidedRow row)
        {
            if (row == null) return "";
            var reason = row.Reason ?? "";
            if (!string.IsNullOrEmpty(row.Flag) && reason.IndexOf(row.Flag, StringComparison.OrdinalIgnoreCase) < 0)
                reason = reason.Length == 0 ? row.Flag : reason + " · " + row.Flag;
            return reason;
        }

        List<string> Choices(GuidedBlock block)
        {
            var list = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (block != null && block.Picker != null)
            {
                foreach (var raw in block.Picker)
                {
                    var text = (raw ?? "").Trim();
                    if (text.Length == 0 || IsLeave(text) || !seen.Add(text)) continue;
                    list.Add(text);
                }
            }
            list.Add(GuidedCleanup.LeaveAloneLabel);
            return list;
        }

        string HeaderChoice(GuidedBlock block)
        {
            if (block == null) return "";
            string stored;
            if (_headerChoice.TryGetValue(block.Key ?? "", out stored) && !string.IsNullOrWhiteSpace(stored)) return stored;
            return DefaultChoice(block, Choices(block));
        }

        string RowChoice(GuidedBlock block, GuidedRow row)
        {
            string stored;
            if (row != null && _rowChoice.TryGetValue(ChoiceKey(block, row), out stored) && !string.IsNullOrWhiteSpace(stored)) return stored;
            return HeaderChoice(block);
        }

        static string DefaultChoice(GuidedBlock block, List<string> choices)
        {
            var want = block == null ? "" : (string.IsNullOrWhiteSpace(block.Existing) ? (block.Name ?? "") : block.Existing.Trim());
            if (choices != null)
            {
                foreach (var c in choices)
                    if (!IsLeave(c) && string.Equals(c, want, StringComparison.OrdinalIgnoreCase)) return c;
                foreach (var c in choices)
                    if (!IsLeave(c)) return c;
                if (choices.Count > 0) return choices[0];
            }
            return want;
        }

        void OnCellEndEdit(object sender, DataGridViewCellEventArgs e)
        {
            if (_filling || e.RowIndex < 0 || e.ColumnIndex < 0 || _g.Columns[e.ColumnIndex].Name != "family") return;
            var hit = _g.Rows[e.RowIndex].Tag as GuidedHit;
            if (hit == null || hit.Block == null) return;
            var value = Convert.ToString(_g.Rows[e.RowIndex].Cells[e.ColumnIndex].Value ?? "").Trim();
            if (value.Length == 0) return;
            if (hit.Header)
            {
                _headerChoice[hit.Block.Key ?? ""] = value;
                _filling = true;
                foreach (DataGridViewRow gridRow in _g.Rows)
                {
                    var other = gridRow.Tag as GuidedHit;
                    if (other == null || other.Header || other.Block != hit.Block || other.Row == null) continue;
                    _rowChoice[ChoiceKey(hit.Block, other.Row)] = value;
                    var cell = gridRow.Cells["family"] as DataGridViewComboBoxCell;
                    if (cell == null) continue;
                    if (!cell.Items.Contains(value)) cell.Items.Add(value);
                    cell.Value = value;
                }
                _filling = false;
                return;
            }
            if (hit.Row != null) _rowChoice[ChoiceKey(hit.Block, hit.Row)] = value;
            if (IsLeave(HeaderChoice(hit.Block)) && !IsLeave(value))
            {
                _headerChoice[hit.Block.Key ?? ""] = value;
                _filling = true;
                foreach (DataGridViewRow gridRow in _g.Rows)
                {
                    var other = gridRow.Tag as GuidedHit;
                    if (other == null || !other.Header || other.Block != hit.Block) continue;
                    var cell = gridRow.Cells["family"] as DataGridViewComboBoxCell;
                    if (cell == null) continue;
                    if (!cell.Items.Contains(value)) cell.Items.Add(value);
                    cell.Value = value;
                }
                _filling = false;
            }
        }

        void OnEditing(object sender, DataGridViewEditingControlShowingEventArgs e)
        {
            var box = e.Control as ComboBox;
            if (box == null) return;
            box.DropDownStyle = ComboBoxStyle.DropDown;
            box.AutoCompleteMode = AutoCompleteMode.SuggestAppend;
            box.AutoCompleteSource = AutoCompleteSource.ListItems;
            box.Validating -= PickerValidating;
            box.Validating += PickerValidating;
        }

        static void PickerValidating(object sender, System.ComponentModel.CancelEventArgs e)
        {
            var box = sender as ComboBox;
            if (box == null) return;
            var text = (box.Text ?? "").Trim();
            if (text.Length == 0) return;
            foreach (var item in box.Items)
                if (string.Equals(Convert.ToString(item), text, StringComparison.OrdinalIgnoreCase)) return;
            box.Items.Add(text);
        }

        void OnGridClick(object sender, DataGridViewCellMouseEventArgs e)
        {
            if (e.RowIndex < 0 || e.ColumnIndex < 0 || e.Button != MouseButtons.Left) return;
            var hit = _g.Rows[e.RowIndex].Tag as GuidedHit;
            if (hit == null) return;
            var col = _g.Columns[e.ColumnIndex].Name;
            if (col == "name" && hit.Fold && hit.Block != null && hit.Variant != null)
            {
                var key = VariantKey(hit.Block, hit.Variant);
                if (!_expanded.Add(key)) _expanded.Remove(key);
                Fill();
                return;
            }
            if (col != "sel") return;
            if (hit.Header) ToggleHeader(hit.Block);
            else ToggleRow(hit.Row);
        }

        void OnFormat(object sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0) return;
            var hit = _g.Rows[e.RowIndex].Tag as GuidedHit;
            if (hit == null) return;
            if (hit.Header)
            {
                e.CellStyle.Font = new Font(_g.Font, FontStyle.Bold);
                e.CellStyle.BackColor = Theme.Panel;
                return;
            }
            if (hit.Row != null && (hit.Row.Context || hit.Row.Repeated || !hit.Row.Selected)) e.CellStyle.ForeColor = Theme.Dim;
        }

        void SelectVisible(bool on)
        {
            var screen = CurrentScreen();
            if (screen == null || screen.Blocks == null) return;
            bool dup = IsDup(_step);
            foreach (var block in screen.Blocks)
            {
                foreach (var row in DecisionRows(block))
                {
                    if (Handled(row)) continue;
                    if (!on) row.Selected = false;
                    else if (dup && row.NeedsCheck) row.Selected = false;
                    else row.Selected = true;
                }
            }
            Fill();
        }

        void ToggleHeader(GuidedBlock block)
        {
            FlipHeader(block);
            Fill();
        }

        void FlipHeader(GuidedBlock block)
        {
            if (block == null) return;
            bool dup = IsDup(_step);
            var rows = DecisionRows(block).Where(r => !Handled(r) && (!dup || !r.NeedsCheck)).ToList();
            bool allOn = rows.Count > 0 && rows.All(r => r.Selected);
            foreach (var row in rows) row.Selected = !allOn;
        }

        void ToggleRow(GuidedRow row)
        {
            if (row == null || row.Context || row.Repeated) return;
            row.Selected = !row.Selected;
            Fill();
        }

        void CommitFamilyScreen()
        {
            var screen = CurrentScreen();
            if (screen == null || screen.Blocks == null) return;
            foreach (var block in screen.Blocks)
            {
                if (block == null) continue;
                if (_step == GuidedCleanup.Families2 && IsLeave(HeaderChoice(block)))
                {
                    GuidedCleanup.LeaveAlone(_progress, block.Key);
                    foreach (var row in DecisionRows(block)) MarkHandled(row);
                    continue;
                }
                if (block.Kind == "join") CommitJoin(block);
                else if (block.Kind == "multi") CommitMulti(block);
                else CommitFamily(block);
            }
        }

        void CommitFamily(GuidedBlock block)
        {
            if (_step != GuidedCleanup.Families2)
            {
                var name = string.IsNullOrWhiteSpace(block.Existing) ? (block.Name ?? "") : block.Existing.Trim();
                var rows = DecisionRows(block).Where(r => r.Selected && !Handled(r)).ToList();
                if (AssignRows(rows, name, true) && _step == GuidedCleanup.Families1)
                {
                    AddKey(_decisions.AcceptedFamilies, block.Key);
                    AddKey(_decisions.ConfirmedRound1Families, block.Key);
                }
                return;
            }
            var groups = new Dictionary<string, List<GuidedRow>>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in DecisionRows(block))
            {
                if (Handled(row) || !row.Selected) continue;
                var choice = RowChoice(block, row);
                if (IsLeave(choice))
                {
                    GuidedCleanup.LeaveAlone(_progress, GuidedCleanup.RowKey(row.Key));
                    MarkHandled(row);
                    continue;
                }
                if (string.IsNullOrWhiteSpace(choice)) continue;
                List<GuidedRow> list;
                if (!groups.TryGetValue(choice, out list)) groups[choice] = list = new List<GuidedRow>();
                list.Add(row);
            }
            var target = string.IsNullOrWhiteSpace(block.Existing) ? (block.Name ?? "") : block.Existing.Trim();
            bool accepted = false;
            foreach (var kv in groups)
            {
                if (!AssignRows(kv.Value, kv.Key, true)) continue;
                if (string.Equals(kv.Key, target, StringComparison.OrdinalIgnoreCase)) accepted = true;
            }
            if (accepted) AddKey(_decisions.AcceptedFamilies, block.Key);
        }

        void CommitJoin(GuidedBlock block)
        {
            foreach (var row in DecisionRows(block))
            {
                if (Handled(row)) continue;
                var choice = RowChoice(block, row);
                if (!row.Selected || IsLeave(choice))
                {
                    if (IsLeave(choice)) GuidedCleanup.LeaveAlone(_progress, block.Key);
                    MarkHandled(row);
                    continue;
                }
                var family = string.IsNullOrWhiteSpace(choice) ? (block.Existing ?? "") : choice;
                if (AssignRows(new List<GuidedRow> { row }, family, true)) AddKey(_decisions.AcceptedJoins, block.Key);
            }
        }

        void CommitMulti(GuidedBlock block)
        {
            var groups = new Dictionary<string, List<GuidedRow>>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in DecisionRows(block))
            {
                if (Handled(row) || !row.Selected) continue;
                var choice = RowChoice(block, row);
                if (IsLeave(choice))
                {
                    GuidedCleanup.LeaveAlone(_progress, GuidedCleanup.RowKey(row.Key));
                    MarkHandled(row);
                    continue;
                }
                if (string.IsNullOrWhiteSpace(choice)) continue;
                List<GuidedRow> list;
                if (!groups.TryGetValue(choice, out list)) groups[choice] = list = new List<GuidedRow>();
                list.Add(row);
            }
            foreach (var kv in groups) AssignRows(kv.Value, kv.Key, true);
        }

        void CommitDups()
        {
            var kill = new List<BpEntry>();
            var killRows = new List<GuidedRow>();
            var checkSkipped = new List<GuidedRow>();
            var leftOut = new List<GuidedRow>();
            foreach (var row in ScreenDecisions(CurrentScreen()))
            {
                if (Handled(row) || row.Entry == null) continue;
                if (row.Selected) { kill.Add(row.Entry); killRows.Add(row); }
                else if (row.NeedsCheck) checkSkipped.Add(row);
                else leftOut.Add(row);
            }
            if (kill.Count == 0)
            {
                NoteDupSkips(checkSkipped, leftOut);
                AdvanceAfterCommit();
                return;
            }
            if (_actions == null || _actions.Kill == null)
            {
                NoteDupSkips(checkSkipped, leftOut);
                AdvanceAfterCommit();
                return;
            }
            if (Environment.GetEnvironmentVariable("BPO_NO_PROMPT") != "1" &&
                !ChoiceDialog.YesCancel(this, KillMessage(kill, checkSkipped, leftOut), "Guided cleanup", true, "Kill"))
            {
                BusyCursor.Off(this);
                return;
            }
            _busyKill = true;
            _go.Enabled = false;
            BusyCursor.On(this);
            var started = _actions.Kill(kill, done => OnKilled(done, killRows, checkSkipped, leftOut));
            if (!started)
            {
                _busyKill = false;
                _go.Enabled = true;
                BusyCursor.Off(this);
            }
        }

        void OnKilled(List<BpEntry> done, List<GuidedRow> killRows, List<GuidedRow> checkSkipped, List<GuidedRow> leftOut)
        {
            if (IsDisposed) return;
            _busyKill = false;
            _go.Enabled = true;
            BusyCursor.Off(this);
            if (_actions != null && _actions.AfterJob != null) _actions.AfterJob();
            var killed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (done != null)
            {
                foreach (var e in done)
                {
                    if (e == null) continue;
                    var key = GuidedCleanup.BlueprintKey(e);
                    if (key.Length == 0) continue;
                    killed.Add(key);
                }
            }
            if (killed.Count == 0)
            {
                Fill();
                return;
            }
            foreach (var row in killRows)
            {
                if (row == null || !killed.Contains(row.Key ?? "")) continue;
                AddKey(_decisions.Binned, row.Key);
                MarkHandled(row);
                _entries.RemoveAll(e => e != null && string.Equals(GuidedCleanup.BlueprintKey(e), row.Key, StringComparison.OrdinalIgnoreCase));
            }
            _binned += killed.Count;
            Changed = true;
            bool all = killRows.All(r => r != null && killed.Contains(r.Key ?? ""));
            if (!all)
            {
                Rebuild();
                Fill();
                return;
            }
            NoteDupSkips(checkSkipped, leftOut);
            AdvanceAfterCommit();
        }

        void NoteDupSkips(List<GuidedRow> checkSkipped, List<GuidedRow> leftOut)
        {
            foreach (var row in checkSkipped) { if (row == null || Handled(row)) continue; _skipped++; MarkHandled(row); }
            foreach (var row in leftOut) { if (row == null || Handled(row)) continue; _skipped++; MarkHandled(row); }
        }

        static string KillMessage(List<BpEntry> kill, List<GuidedRow> checkSkipped, List<GuidedRow> leftOut)
        {
            var names = string.Join("\n", kill.Take(12).Select(e => "  " + (string.IsNullOrEmpty(e.RelPath) ? e.Name : e.RelPath)).ToArray());
            if (kill.Count > 12) names += "\n  … and " + (kill.Count - 12) + " more";
            var msg = "Kill " + Plural.N(kill.Count, "blueprint") + "? They'll be deleted.\n\n" + names
                + "\n\nEach one is snapshotted into the recycle bin (Blueprints\\.history\\.bin) first: restorable from the History tab for " + HistoryStore.BinDays + " days, then purged. There are no other guards.";
            var note = CheckNote(checkSkipped);
            if (!string.IsNullOrEmpty(note)) msg += "\n\n" + note;
            if (leftOut != null && leftOut.Count > 0) msg += "\n\n" + Plural.N(leftOut.Count, "copy", "copies") + " left unselected, so they stay.";
            return msg;
        }

        static string CheckNote(List<GuidedRow> skipped)
        {
            if (skipped == null || skipped.Count == 0) return null;
            int series = 0, blocks = 0;
            foreach (var row in skipped)
            {
                if (row != null && row.Reason != null && row.Reason.IndexOf("check before you select it", StringComparison.OrdinalIgnoreCase) >= 0) series++;
                if (row != null && row.Flag != null && row.Flag.IndexOf("older copy has more blocks", StringComparison.OrdinalIgnoreCase) >= 0) blocks++;
            }
            var why = new List<string>();
            if (series > 0) why.Add("numbered series");
            if (blocks > 0) why.Add("older copy has more blocks");
            var tail = why.Count == 0 ? "" : " (" + string.Join("; ", why.ToArray()) + ")";
            return Plural.N(skipped.Count, "copy", "copies") + " skipped and left for you to check" + tail + ".";
        }

        bool AssignRows(List<GuidedRow> rows, string family, bool requireSelected)
        {
            family = (family ?? "").Trim();
            if (family.Length == 0 || rows == null) return false;
            var entries = new List<BpEntry>();
            var use = new List<GuidedRow>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
            {
                if (row == null || row.Entry == null || string.IsNullOrEmpty(row.Key) || row.Repeated || Handled(row)) continue;
                if (requireSelected && !row.Selected) continue;
                if (!seen.Add(row.Key)) continue;
                entries.Add(row.Entry);
                use.Add(row);
            }
            if (entries.Count == 0) return false;
            if (_actions == null || _actions.Assign == null) return false;
            BusyCursor.On(this);
            bool ok;
            try { ok = _actions.Assign(entries, family); }
            finally
            {
                BusyCursor.Off(this);
                if (_actions != null && _actions.AfterJob != null) _actions.AfterJob();
            }
            if (!ok) return false;
            if (_existingNames.Contains(family)) _joined += use.Count;
            else
            {
                _familiesCreated++;
                _existingNames.Add(family);
            }
            foreach (var row in use)
            {
                RecordMove(row, family);
                MarkHandled(row);
            }
            Changed = true;
            return true;
        }

        void RecordMove(GuidedRow row, string family)
        {
            if (row == null || string.IsNullOrEmpty(row.Key)) return;
            if (_decisions.Moves == null) _decisions.Moves = new List<GuidedMove>();
            _decisions.Moves.Add(new GuidedMove { Key = row.Key, Family = family });
            if (row.Entry != null) row.Entry.UserFamily = family;
        }

        ContextMenuStrip BuildMenu()
        {
            var menu = new ContextMenuStrip { Renderer = new ToolStripProfessionalRenderer(new OrganizerForm.DarkColors()), BackColor = Theme.Panel, ForeColor = Theme.Txt };
            var separate = new ToolStripMenuItem("Make separate family");
            var move = new ToolStripMenuItem("Move to family");
            var rename = new ToolStripMenuItem("Rename family");
            separate.Click += (o, e) => MakeSeparate();
            move.Click += (o, e) => MoveHighlighted();
            rename.Click += (o, e) => RenameCurrent();
            menu.Items.AddRange(new ToolStripItem[] { separate, move, rename });
            menu.Opening += (o, e) =>
            {
                bool familyStep = _step == GuidedCleanup.Families1 || _step == GuidedCleanup.Families2;
                var n = HighlightedRows().Count;
                separate.Enabled = move.Enabled = familyStep && n > 0;
                separate.Text = n > 1 ? "Make separate family (" + n + ")" : "Make separate family";
                move.Text = n > 1 ? "Move to family (" + n + ")" : "Move to family";
                rename.Enabled = familyStep && CurrentBlock() != null;
                // A duplicate step has no family actions, so the menu stays closed.
                if (!familyStep || (n == 0 && CurrentBlock() == null)) e.Cancel = true;
            };
            return menu;
        }

        List<GuidedRow> HighlightedRows()
        {
            return _g.SelectedRows.Cast<DataGridViewRow>().OrderBy(r => r.Index).Select(r => r.Tag as GuidedHit)
                .Where(h => h != null && !h.Header && h.Row != null && h.Row.Entry != null && !h.Row.Repeated)
                .Select(h => h.Row).ToList();
        }

        GuidedBlock CurrentBlock()
        {
            var row = _g.CurrentRow;
            if (row == null) return null;
            var hit = row.Tag as GuidedHit;
            return hit == null ? null : hit.Block;
        }

        void MakeSeparate()
        {
            var rows = HighlightedRows();
            if (rows.Count == 0) return;
            var first = FamilyProposals.SeparateName(rows[0].Entry.Name);
            using (var d = OrganizerForm.MergeDialog("Make separate family", Plural.N(rows.Count, "blueprint") + " will be its own family, named after the first blueprint without a trailing copy number. You can change the name.", new[] { first }, first, "Make separate family", "Family name:"))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                if (AssignRows(rows, (string)d.Tag, false)) Fill();
            }
        }

        void MoveHighlighted()
        {
            var rows = HighlightedRows();
            if (rows.Count == 0) return;
            IList<string> names = _actions != null && _actions.FamilyNames != null ? _actions.FamilyNames() : new List<string>();
            var rules = _actions != null && _actions.Rules != null ? _actions.Rules : _rules;
            var order = RootFamilies.PickerOrder(rows.Select(r => r.Entry).ToList(), names, rules);
            var first = order.Count > 0 ? order[0] : (rows[0].Entry.Name ?? "");
            using (var d = OrganizerForm.MergeDialog("Move to family", "Matching roots are listed first. Type to search.", order, first, "Move to family", "Family (matching roots first; type to search):"))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                if (AssignRows(rows, (string)d.Tag, false)) Fill();
            }
        }

        void RenameCurrent()
        {
            var block = CurrentBlock();
            if (block == null) return;
            var current = string.IsNullOrWhiteSpace(block.Existing) ? (block.Name ?? "") : block.Existing.Trim();
            using (var d = OrganizerForm.MergeDialog("Rename family", "Type the new name. A family that already exists is renamed in the notes files now. A suggestion that is not created yet only changes in this list.", new[] { current }, current, "Rename family", "Family name:"))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                var name = ((string)d.Tag ?? "").Trim();
                if (!FamilyProposals.RenameChanges(current, name)) return;
                bool real = !string.IsNullOrWhiteSpace(block.Existing) || _existingNames.Contains(current);
                if (!real)
                {
                    RenameInFlow(current, name);
                    Fill();
                    return;
                }
                IList<string> families = _actions != null && _actions.FamilyNames != null ? _actions.FamilyNames() : new List<string>();
                var merge = FamilyProposals.MergeWarningName(current, name, families);
                if (merge != null && !ChoiceDialog.YesCancel(this, "\"" + current + "\" will be merged into \"" + merge + "\".", "Rename family", true, "Rename")) return;
                if (_actions == null || _actions.RenameExisting == null || !CallRename(current, name)) return;
                _existingNames.Remove(current);
                _existingNames.Add(name);
                RenameInFlow(current, name);
                Changed = true;
                Fill();
            }
        }

        bool CallRename(string oldName, string newName)
        {
            BusyCursor.On(this);
            try { return _actions.RenameExisting(oldName, newName); }
            finally
            {
                BusyCursor.Off(this);
                if (_actions.AfterJob != null) _actions.AfterJob();
            }
        }

        void RenameInFlow(string oldName, string newName)
        {
            if (_flow == null || _flow.Steps == null) return;
            foreach (var step in _flow.Steps)
            {
                if (step == null || step.Screens == null) continue;
                foreach (var screen in step.Screens)
                {
                    if (screen == null || screen.Blocks == null) continue;
                    if (string.Equals(screen.FamilyName, oldName, StringComparison.OrdinalIgnoreCase)) screen.FamilyName = newName;
                    foreach (var block in screen.Blocks)
                    {
                        if (block == null) continue;
                        if (string.Equals(block.Name, oldName, StringComparison.OrdinalIgnoreCase)) block.Name = newName;
                        if (string.Equals(block.Existing, oldName, StringComparison.OrdinalIgnoreCase)) block.Existing = newName;
                        if (block.Picker == null) continue;
                        for (int i = 0; i < block.Picker.Count; i++)
                            if (string.Equals(block.Picker[i], oldName, StringComparison.OrdinalIgnoreCase)) block.Picker[i] = newName;
                    }
                }
            }
        }

        /// <summary>
        /// Decisions are not stored in settings. A step that was already completed comes back from the families written on the blueprints:
        /// a round-1 family with a member in that family is confirmed, so its older copies are still offered, and a round-2 choice already written is accepted.
        /// </summary>
        void RecoverCompletedDecisions()
        {
            bool step2 = Has(_progress.CompletedSteps, GuidedCleanup.Families1) && !Has(_progress.SkippedSteps, GuidedCleanup.Families1);
            bool step4 = Has(_progress.CompletedSteps, GuidedCleanup.Families2) && !Has(_progress.SkippedSteps, GuidedCleanup.Families2);
            if (!step2 && !step4) return;
            var probe = GuidedCleanup.Build(_entries, _progress, new GuidedOptions
            {
                Rules = _rules,
                FullPass = true,
                Decisions = new GuidedDecisions
                {
                    ConfirmedRound1Families = null,
                    AcceptedFamilies = null,
                    AcceptedJoins = null,
                    Moves = new List<GuidedMove>(),
                    Binned = new List<string>(),
                },
            });
            if (step2) RecoverStep(probe == null ? null : probe.Step(GuidedCleanup.Families1), true);
            if (step4) RecoverStep(probe == null ? null : probe.Step(GuidedCleanup.Families2), false);
        }

        void RecoverStep(GuidedStep step, bool round1)
        {
            if (step == null || step.Screens == null) return;
            foreach (var screen in step.Screens)
            {
                if (screen == null || screen.Blocks == null) continue;
                foreach (var block in screen.Blocks)
                {
                    if (block == null) continue;
                    if (block.Kind == "join")
                    {
                        if (!round1 && JoinWritten(block)) AddKey(_decisions.AcceptedJoins, block.Key);
                        continue;
                    }
                    if (block.Kind == "multi")
                    {
                        if (!round1) RecoverMoves(block, null);
                        continue;
                    }
                    if (block.Kind != "family") continue;
                    var target = string.IsNullOrWhiteSpace(block.Existing) ? (block.Name ?? "").Trim() : block.Existing.Trim();
                    if (!RecoverMoves(block, target)) continue;
                    if (round1) AddKey(_decisions.ConfirmedRound1Families, block.Key);
                    else AddKey(_decisions.AcceptedFamilies, block.Key);
                }
            }
        }

        bool RecoverMoves(GuidedBlock block, string target)
        {
            bool any = false;
            foreach (var row in AllRows(block))
            {
                if (row == null || row.Repeated || row.Entry == null || string.IsNullOrWhiteSpace(row.Entry.UserFamily)) continue;
                var family = row.Entry.UserFamily.Trim();
                if (target != null && !string.Equals(family, target, StringComparison.OrdinalIgnoreCase)) continue;
                any = true;
                bool have = false;
                foreach (var move in _decisions.Moves)
                    if (move != null && string.Equals(move.Key, row.Key, StringComparison.OrdinalIgnoreCase)) have = true;
                if (!have) _decisions.Moves.Add(new GuidedMove { Key = row.Key, Family = family });
            }
            return any;
        }

        static bool JoinWritten(GuidedBlock block)
        {
            if (block == null || string.IsNullOrWhiteSpace(block.Existing)) return false;
            foreach (var row in AllRows(block))
            {
                if (row == null || row.Entry == null || string.IsNullOrWhiteSpace(row.Entry.UserFamily)) continue;
                if (string.Equals(row.Entry.UserFamily.Trim(), block.Existing.Trim(), StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        void SeedHandled()
        {
            _handled.Clear();
            if (_decisions.Moves != null)
                foreach (var move in _decisions.Moves)
                    if (move != null && !string.IsNullOrEmpty(move.Key)) _handled.Add(move.Key);
            if (_decisions.Binned != null)
                foreach (var key in _decisions.Binned)
                    if (!string.IsNullOrEmpty(key)) _handled.Add(key);
        }

        void RememberHere()
        {
            if (_finished || _progress == null) return;
            if (_step >= 1 && _step <= GuidedCleanup.StepCount && !Has(_progress.CompletedSteps, _step) && !Has(_progress.SkippedSteps, _step))
                _progress.CurrentStep = _step;
        }

        void SaveProgress()
        {
            if (_actions != null && _actions.Save != null) _actions.Save();
        }

        bool SavedProgress()
        {
            if (_progress == null || _progress.Completed) return false;
            if (HasAny(_progress.CompletedSteps) || HasAny(_progress.SkippedSteps)) return true;
            return _progress.CurrentStep > 1;
        }

        bool ShowPassChoice()
        {
            if (_step != GuidedCleanup.MeetStep || _ran || SavedProgress()) return false;
            return _progress.RunsCompleted > 0 || _progress.Completed || (_progress.SeenKeys != null && _progress.SeenKeys.Count > 0);
        }

        GuidedStep CurrentStepObj()
        {
            return _flow == null ? null : _flow.Step(_step);
        }

        GuidedScreen CurrentScreen()
        {
            var step = CurrentStepObj();
            if (step == null || step.Screens == null || _screen < 0 || _screen >= step.Screens.Count) return null;
            return step.Screens[_screen];
        }

        static bool IsDup(int step) { return step == GuidedCleanup.Duplicates1 || step == GuidedCleanup.Duplicates2; }

        /// <summary>Older copies fold under the keeper only on a family's own screen. Duplicate screens always show the copies that can be binned.</summary>
        bool FoldsOlder(GuidedScreen screen)
        {
            return screen != null && screen.OwnFamily && (_step == GuidedCleanup.Families1 || _step == GuidedCleanup.Families2);
        }

        static string VariantKey(GuidedBlock block, GuidedVariant variant)
        {
            return (block == null ? "" : block.Key ?? "") + "|" + (variant == null ? "" : variant.Name ?? "");
        }

        static string ChoiceKey(GuidedBlock block, GuidedRow row)
        {
            return (block == null ? "" : block.Key ?? "") + "|" + (row == null ? "" : row.Key ?? "");
        }

        static bool IsLeave(string value)
        {
            return string.Equals((value ?? "").Trim(), GuidedCleanup.LeaveAloneLabel, StringComparison.OrdinalIgnoreCase);
        }

        static bool Has(List<int> list, int step) { return list != null && list.Contains(step); }

        static bool HasAny(List<int> list) { return list != null && list.Count > 0; }

        static void AddKey(List<string> list, string key)
        {
            if (list == null || string.IsNullOrEmpty(key)) return;
            foreach (var item in list)
                if (string.Equals(item, key, StringComparison.OrdinalIgnoreCase)) return;
            list.Add(key);
        }

        void MarkHandled(GuidedRow row)
        {
            if (row != null && !string.IsNullOrEmpty(row.Key)) _handled.Add(row.Key);
        }

        bool Handled(GuidedRow row)
        {
            return row != null && !string.IsNullOrEmpty(row.Key) && _handled.Contains(row.Key);
        }

        void EndEdit()
        {
            if (_g.IsCurrentCellInEditMode) _g.EndEdit();
        }

        static IEnumerable<GuidedRow> DecisionRows(GuidedBlock block)
        {
            foreach (var row in AllRows(block))
                if (row != null && !row.Context && !row.Repeated) yield return row;
        }

        static IEnumerable<GuidedRow> ScreenDecisions(GuidedScreen screen)
        {
            if (screen == null || screen.Blocks == null) yield break;
            foreach (var block in screen.Blocks)
                foreach (var row in DecisionRows(block)) yield return row;
        }

        static IEnumerable<GuidedRow> AllRows(GuidedBlock block)
        {
            if (block == null || block.Variants == null) yield break;
            foreach (var variant in block.Variants)
            {
                if (variant == null) continue;
                if (variant.Keepers != null) foreach (var row in variant.Keepers) yield return row;
                if (variant.Older != null) foreach (var row in variant.Older) yield return row;
            }
        }
    }
}
