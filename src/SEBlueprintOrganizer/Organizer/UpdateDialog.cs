
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>
    /// Update scripts: what will be pushed, the Custom Data merge preview, reset / wipe toggles.
    /// v13: the merge preview has one tab per tagged PB ("Helm [FS] (12 filled)"; no tab strip when there is only one) and its Result
    /// column can be edited (a dark true / false list for switches, text otherwise). Edited values are highlighted, right-click gives
    /// Use current / Use default, invalid values are marked and block the update. They are written only by Snapshot and update (after the
    /// snapshot), only to that PB of that blueprint, and never remembered. A bulk update lists every blueprint with a Select box (all
    /// selected): a blueprint left out is not updated; clicking one shows its PB tabs, and edits stay per blueprint while the dialog is open.
    /// v14: "Programmable blocks per script" lists every PB a script can be written to with the reason and match % and a Select box
    /// (tagged / exact / likely selected; possible matches and projected copies of the ship's main grid listed only), and says how many nested
    /// projections will be stripped first. Projected PBs appear under their script ("in Projector Bay"): in the tab of the script's live PB,
    /// or one tab for the script, never a tab per projector.
    /// </summary>
    class UpdateDialog : QuietForm
    {
        static readonly Color EditBg = ColorTranslator.FromHtml("#3a3320");
        static readonly Color BadBg = ColorTranslator.FromHtml("#4a1f25");

        readonly OrganizerForm F;
        readonly List<BpEntry> T;
        readonly List<string> Codes;   // the selected scripts (null = every script on each grid)
        string Code { get { return Codes != null && Codes.Count == 1 ? Codes[0] : null; } }
        readonly bool _single;
        public UpdateOptions Options;
        /// <summary>v13: the blueprints to update (a bulk update can leave some out).</summary>
        public List<BpEntry> SelectedTargets;
        /// <summary>v13: edited values and the selected blueprints; lives only as long as this dialog.</summary>
        internal readonly CdEdits Edits = new CdEdits();
        CheckBox _reset, _wipe, _force;
        DataGridView _codes, _merge, _picker, _pbs;
        Label _mergeNote, _editNote, _pbNote;
        /// <summary>v14: tab key -> the block ordinals it shows (a script's projected PBs share the tab of its live PB, or one tab per script).</summary>
        readonly Dictionary<int, List<int>> _tabMembers = new Dictionary<int, List<int>>();
        Button _ok;
        CdTabStrip _tabs;
        readonly Dictionary<string, GridUpdateResult> _previews = new Dictionary<string, GridUpdateResult>(StringComparer.OrdinalIgnoreCase);
        string _shownDir;
        readonly List<int> _tabOrdinals = new List<int>();
        int _previewGen, _optGen;
        ContextMenuStrip _cellMenu;
        DataGridViewRow _menuRow;

        public UpdateDialog(OrganizerForm f, List<BpEntry> targets, string code) : this(f, targets, code == null ? null : new List<string> { code }) { }

        public UpdateDialog(OrganizerForm f, List<BpEntry> targets, List<string> codeList)
        {
            F = f; T = targets; Codes = codeList != null && codeList.Count == 0 ? null : codeList;
            _single = targets.Count == 1;
            var plan = UpdatePlan.Build(targets, Codes);
            Text = "Update scripts";
            Dlg.Sizable(this, 1100, 900);

            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
            top.Controls.Add(Dlg.Title(_single ? "Update scripts · " + targets[0].Name : "Update scripts · " + UpdatePlan.Summary(plan) + (Codes != null ? "  (" + string.Join(", ", Codes) + ")" : "")));
            var codes = Codes != null ? string.Join(" + ", Codes) : "every project code found in the blueprint";
            top.Controls.Add(Dlg.Note("Pushes the local build of " + codes + " into its PBs: tagged ones and their projected copies, plus untagged PBs that run a version of the script (exact, build stamp and likely are selected; possible matches are listed, not selected). The projections nested inside projections are stripped first, after the snapshot. Custom Data: only missing keys of the script's own sections are filled from recipe.json; player values and key order stay. " +
                "Each blueprint: one snapshot to .history before its first write → write all its scripts → read back and check → restore from the snapshot if the check fails."));
            top.Controls.Add(Dlg.Note("The Result column can be edited for this update only (it is not remembered): edited values are highlighted; right-click one for Use current / Use default.", Theme.Txt));

            // v15: three sections (scripts or blueprints / PBs per script / Custom Data merge preview) with dark splitters between them, so the
            // user picks which one gets the room; the splitter positions and the window size are remembered (DialogLayout)
            TableLayoutPanel Section(params SizeType[] rows)
            {
                var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = rows.Length, BackColor = Theme.Bg, Margin = Padding.Empty };
                foreach (var r in rows) t.RowStyles.Add(r == SizeType.Percent ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
                return t;
            }
            var s1 = Section(SizeType.AutoSize, SizeType.Percent);
            var s2 = Section(SizeType.AutoSize, SizeType.Percent);
            var s3 = Section(SizeType.AutoSize, SizeType.AutoSize, SizeType.Percent, SizeType.AutoSize);
            if (_single)
            {
                s1.Controls.Add(Theme.Label("Scripts to push", Theme.Txt, Theme.UiBold), 0, 0);
                _codes = Dlg.Grid();
                OrganizerForm.AddCol(_codes, "code", "Script", 70);
                OrganizerForm.AddCol(_codes, "blocks", "Blocks", 260);
                OrganizerForm.AddCol(_codes, "stamp", "New stamp", 120);
                OrganizerForm.AddCol(_codes, "status", "Plan", 260, fill: true);
                OrganizerForm.AddCol(_codes, "cd", "Custom Data", 230);
                _codes.Rows.Add("", "Reading the blueprint…", "", "", "");
                s1.Controls.Add(_codes, 0, 1);
            }
            else
            {
                var ph = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Bg, Margin = new Padding(0, 0, 0, 8) };
                ph.Controls.Add(new Label { Text = "Blueprints: the selected ones are updated (all by default); click one to see and edit its Custom Data", AutoSize = true, ForeColor = Theme.Txt, Font = Theme.UiBold, Margin = new Padding(0, 6, 8, 0) });
                var all = Theme.Button("Select all"); all.Margin = new Padding(0, 0, 8, 0); all.Click += (o, e) => SelectAllBlueprints(true);
                var none = Theme.Button("Select none"); none.Margin = new Padding(0, 0, 8, 0); none.Click += (o, e) => SelectAllBlueprints(false);
                ph.Controls.Add(all); ph.Controls.Add(none);
                s1.Controls.Add(ph, 0, 0);
                _picker = Dlg.Grid(); _picker.Name = "picker";
                _picker.Columns.Add(new DataGridViewCheckBoxColumn { Name = "tick", HeaderText = "Select", Width = 54 });
                OrganizerForm.AddCol(_picker, "bp", "Blueprint", 280);
                OrganizerForm.AddCol(_picker, "folder", "Folder", 180);
                OrganizerForm.AddCol(_picker, "codes", "Scripts to update", 150);
                OrganizerForm.AddCol(_picker, "pb", "Stamp now", 240, fill: true);
                OrganizerForm.AddCol(_picker, "edits", "Edited", 80);
                foreach (var row in plan)
                {
                    var e = row.E;
                    var stamps = row.Codes.Select(c => { var pb = e.Pbs == null ? null : e.Pbs.FirstOrDefault(x => string.Equals(x.Code, c, StringComparison.OrdinalIgnoreCase)); return pb == null || string.IsNullOrEmpty(pb.Stamp) ? null : pb.Stamp.StartsWith(c + " ", StringComparison.OrdinalIgnoreCase) ? pb.Stamp : c + " " + pb.Stamp; }).Where(x => x != null);
                    var i = _picker.Rows.Add(true, e.Name, LibraryScan.FolderOf(e.RelPath) == "" ? "local" : LibraryScan.FolderOf(e.RelPath), string.Join(", ", row.Codes), string.Join(" · ", stamps), "");
                    _picker.Rows[i].Tag = e;
                }
                _picker.CellMouseClick += (o, e) =>
                {
                    if (e.RowIndex < 0 || e.ColumnIndex < 0 || e.Button != MouseButtons.Left || _picker.Columns[e.ColumnIndex].Name != "tick") return;
                    ToggleBlueprint(e.RowIndex);
                };
                _picker.KeyDown += (o, e) => { if (e.KeyCode == Keys.Space && _picker.CurrentRow != null) { ToggleBlueprint(_picker.CurrentRow.Index); e.Handled = true; } };
                _picker.SelectionChanged += (o, e) => { var r = _picker.CurrentRow; if (r != null && r.Tag is BpEntry && IsHandleCreated) ShowBlueprint((BpEntry)r.Tag); };
                s1.Controls.Add(_picker, 0, 1);
            }

            // v14: every PB each script can be written to: tagged ones, their projected copies and untagged PBs found by their program
            var pbh = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Bg, Margin = new Padding(0, 8, 0, 8) };
            pbh.Controls.Add(new Label { Text = "Programmable blocks per script", AutoSize = true, ForeColor = Theme.Txt, Font = Theme.UiBold, Margin = new Padding(0, 0, 8, 0) });
            _pbNote = new Label { Name = "pbNote", Text = "", AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(0, 3, 8, 0) };
            new ToolTip().SetToolTip(_pbNote, "Tagged PBs, exact, build stamp and likely matches are selected; possible matches and projected copies of the ship's main grid are listed, not selected. Select a row to change it for this update.");
            pbh.Controls.Add(_pbNote);
            s2.Controls.Add(pbh, 0, 0);
            _pbs = Dlg.Grid(); _pbs.Name = "pbs"; _pbs.AccessibleName = "Programmable blocks per script";
            _pbs.Columns.Add(new DataGridViewCheckBoxColumn { Name = "tick", HeaderText = "Select", Width = 54 });
            OrganizerForm.AddCol(_pbs, "code", "Script", 60);
            OrganizerForm.AddCol(_pbs, "pb", "Programmable block", 260);
            OrganizerForm.AddCol(_pbs, "where", "Where", 200);
            OrganizerForm.AddCol(_pbs, "match", "Why it is listed (match %)", 280);
            OrganizerForm.AddCol(_pbs, "note", "Note", 200, fill: true);
            _pbs.CellMouseClick += (o, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0 || e.Button != MouseButtons.Left || _pbs.Columns[e.ColumnIndex].Name != "tick") return;
                TogglePb(e.RowIndex);
            };
            _pbs.KeyDown += (o, e) => { if (e.KeyCode == Keys.Space && _pbs.CurrentRow != null) { TogglePb(_pbs.CurrentRow.Index); e.Handled = true; } };
            _pbs.CellFormatting += (o, e) =>
            {
                if (e.RowIndex < 0) return;
                var c = _pbs.Rows[e.RowIndex].Tag as PbCandidate;
                if (c == null) { e.CellStyle.ForeColor = Theme.Dim; return; }
                var col = _pbs.Columns[e.ColumnIndex].Name;
                if (col == "match") e.CellStyle.ForeColor = c.Match == null || c.Match.Kind == ScriptMatch.Kind.Exact || c.Match.Kind == ScriptMatch.Kind.Stamp ? Theme.Ok : c.Match.IsLikely ? Theme.Acc : Theme.Warn;
                else if (col == "note" || col == "where") e.CellStyle.ForeColor = Theme.Dim;
            };
            s2.Controls.Add(_pbs, 0, 1);

            var mh = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Bg, Margin = new Padding(0, 8, 0, 8) };
            mh.Controls.Add(new Label { Text = "Custom Data merge preview", AutoSize = true, ForeColor = Theme.Txt, Font = Theme.UiBold, Margin = new Padding(0, 0, 8, 0) });
            _mergeNote = new Label { Text = "", AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(0, 3, 8, 0) };
            mh.Controls.Add(_mergeNote);
            s3.Controls.Add(mh, 0, 0);

            _tabs = new CdTabStrip { Dock = DockStyle.Fill, Visible = false };
            _tabs.SelectedChanged += (o, e) => FillMerge();
            s3.Controls.Add(_tabs, 0, 1);

            _merge = Dlg.Grid(); _merge.Name = "merge";
            _merge.ReadOnly = false;
            _merge.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
            OrganizerForm.AddCol(_merge, "sec", "Section", 110);
            OrganizerForm.AddCol(_merge, "block", "Block", 190);
            OrganizerForm.AddCol(_merge, "key", "Key", 160);
            OrganizerForm.AddCol(_merge, "cur", "Current", 140);
            OrganizerForm.AddCol(_merge, "def", "Recipe default", 140);
            OrganizerForm.AddCol(_merge, "res", "Result (editable)", 170);
            OrganizerForm.AddCol(_merge, "note", "Plan", 200, fill: true);
            foreach (DataGridViewColumn c in _merge.Columns) c.ReadOnly = c.Name != "res";
            _merge.CellBeginEdit += (o, e) => { if (e.RowIndex < 0 || _merge.Columns[e.ColumnIndex].Name != "res" || !(_merge.Rows[e.RowIndex].Tag is CdMergeRow)) e.Cancel = true; };
            _merge.CellClick += (o, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0 || _merge.Columns[e.ColumnIndex].Name != "res" || !(_merge.Rows[e.RowIndex].Tag is CdMergeRow)) return;
                _merge.CurrentCell = _merge.Rows[e.RowIndex].Cells[e.ColumnIndex];
                if (_merge.BeginEdit(true)) { var cb = _merge.EditingControl as ComboBox; if (cb != null) cb.DroppedDown = true; }
            };
            _merge.EditingControlShowing += (o, e) =>
            {
                var cb = e.Control as ComboBox;
                if (cb != null) { cb.BackColor = Theme.Panel; cb.ForeColor = Theme.Txt; cb.FlatStyle = FlatStyle.Flat; return; }
                var tb = e.Control as TextBox;
                if (tb != null) { tb.BackColor = Theme.Panel; tb.ForeColor = Theme.Txt; tb.BorderStyle = BorderStyle.None; }
            };
            _merge.CurrentCellDirtyStateChanged += (o, e) =>
            {
                if (_merge.IsCurrentCellDirty && _merge.CurrentCell is DataGridViewComboBoxCell) _merge.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            _merge.CellValueChanged += (o, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0 || _merge.Columns[e.ColumnIndex].Name != "res") return;
                var row = _merge.Rows[e.RowIndex];
                var m = row.Tag as CdMergeRow;
                if (m == null || _shownDir == null) return;
                Edits.Set(_shownDir, m, row.Cells[e.ColumnIndex].Value as string);
                Restyle(row);
                RefreshCounts();
            };
            _merge.CellFormatting += (o, e) =>
            {
                if (e.RowIndex < 0) return;
                var m = _merge.Rows[e.RowIndex].Tag as CdMergeRow;
                if (m == null) { e.CellStyle.ForeColor = Theme.Dim; return; }
                var col = _merge.Columns[e.ColumnIndex].Name;
                if (col == "res")
                {
                    var ov = _shownDir == null ? null : Edits.Get(_shownDir, m);
                    if (ov != null && ov.Problem != null) { e.CellStyle.BackColor = BadBg; e.CellStyle.SelectionBackColor = BadBg; e.CellStyle.ForeColor = Theme.Bad; e.CellStyle.SelectionForeColor = Theme.Bad; }
                    else if (ov != null) { e.CellStyle.BackColor = EditBg; e.CellStyle.SelectionBackColor = EditBg; e.CellStyle.ForeColor = Theme.Warn; e.CellStyle.SelectionForeColor = Theme.Warn; }
                    else e.CellStyle.ForeColor = m.Fill ? Theme.Acc : Theme.Txt;
                }
                else if (col == "cur" && m.Current == null) e.CellStyle.ForeColor = Theme.Dim;
                else if (col != "key") e.CellStyle.ForeColor = Theme.Dim;
            };
            // the true / false cells draw a dark drop-down button (the grid's own flat button is system-light)
            _merge.CellPainting += (o, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0 || !(_merge.Rows[e.RowIndex].Cells[e.ColumnIndex] is DataGridViewComboBoxCell)) return;
                if (_merge.IsCurrentCellInEditMode && _merge.CurrentCell != null && _merge.CurrentCell.RowIndex == e.RowIndex && _merge.CurrentCell.ColumnIndex == e.ColumnIndex) return;
                e.Paint(e.ClipBounds, DataGridViewPaintParts.All);
                var b = new Rectangle(e.CellBounds.Right - 18, e.CellBounds.Top + 2, 16, e.CellBounds.Height - 5);
                using (var fill = new SolidBrush(Theme.Btn)) e.Graphics.FillRectangle(fill, b);
                using (var pen = new Pen(Theme.BtnLine)) e.Graphics.DrawRectangle(pen, b);
                int cx = b.Left + b.Width / 2, cy = b.Top + b.Height / 2;
                using (var arrow = new SolidBrush(Theme.Txt)) e.Graphics.FillPolygon(arrow, new[] { new Point(cx - 4, cy - 2), new Point(cx + 4, cy - 2), new Point(cx, cy + 2) });
                e.Handled = true;
            };
            _merge.DataError += (o, e) => { e.ThrowException = false; };
            _cellMenu = new ContextMenuStrip { Renderer = new ToolStripProfessionalRenderer(new OrganizerForm.DarkColors()), BackColor = Theme.Panel, ForeColor = Theme.Txt };
            var useCur = new ToolStripMenuItem("Use current") { ForeColor = Theme.Txt };
            var useDef = new ToolStripMenuItem("Use default") { ForeColor = Theme.Txt };
            useCur.Click += (o, e) => { var m = _menuRow == null ? null : _menuRow.Tag as CdMergeRow; if (m != null && m.Current != null) SetResult(_menuRow, m.Current); };
            useDef.Click += (o, e) => { var m = _menuRow == null ? null : _menuRow.Tag as CdMergeRow; if (m != null) SetResult(_menuRow, m.Default); };
            _cellMenu.Items.Add(useCur); _cellMenu.Items.Add(useDef);
            _merge.CellMouseDown += (o, e) =>
            {
                if (e.Button != MouseButtons.Right || e.RowIndex < 0 || e.ColumnIndex < 0) return;
                var row = _merge.Rows[e.RowIndex];
                var m = row.Tag as CdMergeRow;
                if (m == null) return;
                if (_merge.IsCurrentCellInEditMode) _merge.EndEdit();
                _merge.CurrentCell = row.Cells["res"];
                _menuRow = row;
                useCur.Enabled = m.Current != null;
                useCur.Text = m.Current != null ? "Use current (" + m.Current + ")" : "Use current (the key is missing)";
                useDef.Text = "Use default (" + m.Default + ")";
                _cellMenu.Show(_merge, _merge.PointToClient(Cursor.Position));
            };
            s3.Controls.Add(_merge, 0, 2);
            _editNote = new Label { Text = "", AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(0, 8, 0, 0) };
            s3.Controls.Add(_editNote, 0, 3);

            var opts = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg, Padding = new Padding(0, 8, 0, 0) };
            var r1 = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Bg };
            _reset = new CheckBox { Text = "Reset the script's own sections to recipe defaults", AutoSize = true, ForeColor = Theme.Txt, Margin = new Padding(0, 4, 8, 0) };
            r1.Controls.Add(_reset);
            r1.Controls.Add(Theme.Label("off = keep player values (default)", Theme.Dim));
            opts.Controls.Add(r1);
            _wipe = new CheckBox { Text = "Wipe ALL Custom Data on the script PBs (every script's sections), then fill defaults", AutoSize = true, ForeColor = Theme.Bad, Margin = new Padding(0, 4, 0, 0) };
            opts.Controls.Add(_wipe);
            _force = new CheckBox { Text = "Also overwrite PBs whose program is stamped by another project", AutoSize = true, ForeColor = Theme.Txt, Margin = new Padding(0, 4, 0, 0) };
            opts.Controls.Add(_force);
            _reset.CheckedChanged += (o, e) => OptionsChanged();
            _wipe.CheckedChanged += (o, e) => { if (_wipe.Checked && !ChoiceDialog.YesCancel(this, "Wipe ALL Custom Data on the script PBs? Other scripts' settings on those PBs are lost (the snapshot keeps them).", Text, true, "Wipe ALL")) _wipe.Checked = false; OptionsChanged(); };
            _force.CheckedChanged += (o, e) => OptionsChanged();

            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Bg, Padding = new Padding(0, 10, 0, 0) };
            _ok = Theme.Button(_single ? "Snapshot and update" : "Snapshot and update " + UpdatePlan.Short(plan), true);
            _ok.Margin = new Padding(8, 0, 0, 0);
            _ok.Click += (o, e) => Accept();
            var cancel = Theme.Button("Cancel");
            cancel.Click += (o, e) => { DialogResult = DialogResult.Cancel; };
            buttons.Controls.Add(_ok); buttons.Controls.Add(cancel);
            AcceptButton = _ok; CancelButton = cancel;

            var lower = DialogLayout.Split("updatePbsMerge", s2, s3, _single ? 380 : 360, 90, 120);   // about 4 PB rows by default
            var body = DialogLayout.Split("updateTop", s1, lower, _single ? 160 : 260, 70, 220);
            Controls.Add(body);
            Controls.Add(top);
            Controls.Add(opts);
            Controls.Add(buttons);
            Shown += (o, e) =>
            {
                if (_single) ShowBlueprint(T[0]);
                else if (_picker.Rows.Count > 0) { _picker.CurrentCell = _picker.Rows[0].Cells["bp"]; ShowBlueprint((BpEntry)_picker.Rows[0].Tag); }
            };
            RefreshCounts();
        }

        UpdateOptions MakeOptions(bool dry)
        {
            return new UpdateOptions
            {
                Codes = Codes == null ? null : T.Count == 1 ? (UpdatePlan.CodesFor(T[0], Codes) ?? Codes) : Codes,
                ResetOwnSections = _reset.Checked, WipeAll = _wipe.Checked, Force = _force.Checked, DryRun = dry,
                PbPicks = Edits.PbPicksForUpdate(AllDirs()),
            };
        }

        List<string> AllDirs() { return T.Select(t => t.Path).ToList(); }

        void Accept()
        {
            var dirs = AllDirs();
            if (Edits.Invalid(dirs).Count > 0 || Edits.Selected(dirs).Count == 0) { RefreshCounts(); return; }
            if (_merge.IsCurrentCellInEditMode) _merge.EndEdit();
            SelectedTargets = T.Where(t => Edits.IsSelected(t.Path)).ToList();
            Options = MakeOptions(false);
            Options.Overrides = Edits.ForUpdate(dirs);
            Options.PbPicks = Edits.PbPicksForUpdate(dirs);
            DialogResult = DialogResult.OK;
        }

        // ---------- bulk: the blueprint picker ----------

        void ToggleBlueprint(int rowIndex)
        {
            var row = _picker.Rows[rowIndex];
            var e = row.Tag as BpEntry;
            if (e == null) return;
            var on = !Edits.IsSelected(e.Path);
            Edits.Select(e.Path, on);
            SetTick(rowIndex, on);
            RefreshCounts();
        }

        void SetTick(int rowIndex, bool on)
        {
            _picker.Rows[rowIndex].Cells["tick"].Value = on;
            if (_picker.IsHandleCreated) _picker.InvalidateRow(rowIndex);   // a grid without a window yet must not be made to create one
        }

        internal void SelectAllBlueprints(bool on)
        {
            if (_picker == null) return;
            for (int i = 0; i < _picker.Rows.Count; i++)
            {
                var e = _picker.Rows[i].Tag as BpEntry;
                if (e == null) continue;
                Edits.Select(e.Path, on);
                SetTick(i, on);
            }
            RefreshCounts();
        }

        // ---------- preview ----------

        void OptionsChanged()
        {
            _optGen++;
            _previews.Clear();
            if (_shownDir != null) { var e = T.FirstOrDefault(t => string.Equals(t.Path, _shownDir, StringComparison.OrdinalIgnoreCase)); if (e != null) Preview(e); }
        }

        internal void ShowBlueprint(BpEntry e)
        {
            if (e == null) return;
            if (_merge.IsCurrentCellInEditMode) _merge.EndEdit();
            _shownDir = e.Path;
            GridUpdateResult r;
            if (_previews.TryGetValue(e.Path, out r)) ShowPreview(e, r); else Preview(e);
        }

        void Preview(BpEntry e)
        {
            var gen = ++_previewGen; var og = _optGen;
            var o = MakeOptions(true);
            if (!_single) o.Codes = UpdatePlan.CodesFor(e, Codes);
            var dir = e.Path;
            BusyCursor.On(this);
            var reading = "Reading " + e.Name + (e.SbcSize > 0 ? " (" + BlueprintIndex.FormatBytes(e.SbcSize) + ")" : "") + " for the preview…";
            if (_single) { _codes.Rows.Clear(); _codes.Rows.Add("", reading, "", "", ""); }
            _tabs.Visible = false; _tabOrdinals.Clear(); _tabMembers.Clear();
            _pbs.Rows.Clear(); _pbs.Rows.Add(false, "", reading, "", "", ""); _pbNote.Text = "";
            _merge.Rows.Clear(); _merge.Rows.Add("", "", reading, "", "", "", "");
            _mergeNote.Text = reading;
            Task.Run(() =>
            {
                GridUpdateResult r = null; Exception err = null;
                try { r = F.Up.Preview(dir, o); } catch (Exception ex) { err = ex; }
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        if (IsDisposed) return;
                        if (err == null && og == _optGen) _previews[dir] = r;
                        if (gen != _previewGen) return;
                        BusyCursor.Off(this);
                        if (err != null)
                        {
                            if (_single) { _codes.Rows.Clear(); _codes.Rows.Add("", "Preview failed: " + err.Message, "", "", ""); }
                            _merge.Rows.Clear(); _merge.Rows.Add("", "", "Preview failed: " + err.Message, "", "", "", ""); _mergeNote.Text = "";
                            return;
                        }
                        ShowPreview(e, r);
                    }));
                }
                catch { }
            });
        }

        void ShowPreview(BpEntry e, GridUpdateResult r)
        {
            if (_single)
            {
                _codes.Rows.Clear();
                if (r.Codes.Count == 0) _codes.Rows.Add("", r.Message ?? "No tagged PB on this blueprint.", "", r.Status, "");
                foreach (var c in r.Codes)
                    _codes.Rows.Add(c.Code, string.Join(", ", c.Blocks), c.Stamp ?? "", c.Status + (string.IsNullOrEmpty(c.Message) ? "" : ": " + c.Message), c.CdSummary);
            }
            if (Edits.Prune(e.Path, r.Merge) > 0) RefreshCounts();   // edits of a PB that was left out go with it
            FillPbs(e, r);
            var keep = _tabs.SelectedIndex >= 0 && _tabs.SelectedIndex < _tabOrdinals.Count ? _tabOrdinals[_tabs.SelectedIndex] : int.MinValue;
            BuildTabs(r);
            var sel = Math.Max(0, _tabOrdinals.IndexOf(keep));
            _tabs.SetTabs(_tabOrdinals.Select(TabTitle), sel);
            _tabs.Visible = _tabOrdinals.Count > 1;
            var skipped = r.Codes.Where(c => c.RecipeSkipped).Select(c => c.Code).ToList();
            var note = Plural.N(r.Merge.Count(m => m.Fill), "key") + " will be filled, " + r.Merge.Count(m => !m.Fill) + " kept" + (_tabOrdinals.Count > 1 ? " on " + Plural.N(_tabOrdinals.Count, "block") : "") + (skipped.Count > 0 ? " · no recipe.json: " + string.Join(", ", skipped) : "");
            if (!_single) note = e.Name + ": " + note + (r.Codes.Count > 0 ? " · " + string.Join("; ", r.Codes.Select(c => c.Code + " " + c.Status + (string.IsNullOrEmpty(c.Message) ? "" : ": " + c.Message))) : "");
            _mergeNote.Text = note;
            FillMerge();
        }

        /// <summary>v14: tabs = one per live block; a script's projected PBs go into the tab of its (first) live PB, or one tab per script
        /// when it has no live PB, never a tab per projector.</summary>
        void BuildTabs(GridUpdateResult r)
        {
            _tabOrdinals.Clear(); _tabMembers.Clear();
            var codes = r.Merge.Select(m => m.Code).Distinct().ToList();
            Func<CdMergeRow, int> keyOf = m =>
            {
                if (!(m.OnPb && m.Projected)) return m.Ordinal;
                var live = r.Merge.Where(x => x.Code == m.Code && x.OnPb && !x.Projected).Select(x => x.Ordinal).DefaultIfEmpty(int.MinValue).Min();
                return live != int.MinValue ? live : -1000 - codes.IndexOf(m.Code);
            };
            foreach (var g in r.Merge.GroupBy(keyOf).OrderBy(g => g.Any(m => m.OnPb) ? 0 : 1).ThenBy(g => g.Key < 0 ? int.MaxValue + g.Key : g.Key))
            {
                _tabOrdinals.Add(g.Key);
                _tabMembers[g.Key] = g.Select(m => m.Ordinal).Distinct().ToList();
            }
        }

        List<int> MembersOf(int key) { List<int> l; return _tabMembers.TryGetValue(key, out l) ? l : new List<int> { key }; }

        /// <summary>v14: the PB list of the shown blueprint, grouped by script (live PBs first, then the projected ones "in Projector X").</summary>
        void FillPbs(BpEntry e, GridUpdateResult r)
        {
            _pbs.Rows.Clear();
            var cands = r.Codes.SelectMany(c => c.Candidates).ToList();
            foreach (var c in cands.OrderBy(x => r.Codes.FindIndex(k => k.Code == x.Code)).ThenBy(x => x.Projected ? 1 : 0).ThenBy(x => x.Pb))
            {
                var on = Edits.IsPbSelected(e.Path, c);
                var note = !on && c.Why != null ? c.Why : on && !c.DefaultSelected ? "selected by you (not by default)" : !on && c.DefaultSelected ? "left out by you" : "";
                var i = _pbs.Rows.Add(on, c.Code, "#" + c.Pb + " " + c.Name, c.Projected ? c.Where : "live", c.Reason + (c.Reason != null && c.Reason.Contains("%") ? "" : " (" + c.Pct + "%)"), note);
                _pbs.Rows[i].Tag = c;
            }
            if (cands.Count == 0) _pbs.Rows.Add(false, "", r.Codes.Count == 0 ? (r.Message ?? "No script found on this blueprint.") : "No PB found for " + string.Join(", ", r.Codes.Select(c => c.Code)) + ".", "", "", "");
            var sel = cands.Count(c => Edits.IsPbSelected(e.Path, c));
            _pbNote.Text = Plural.N(sel, "PB") + " selected of " + cands.Count + " listed"
                + (r.NestedStripped > 0 ? " · will strip " + r.NestedText + " first (after the snapshot)" : "");
        }

        void TogglePb(int rowIndex)
        {
            var row = _pbs.Rows[rowIndex];
            var c = row.Tag as PbCandidate;
            var r = Shown_;
            if (c == null || r == null || _shownDir == null) return;
            var on = !Edits.IsPbSelected(_shownDir, c);
            Edits.SelectPb(_shownDir, r.Codes.SelectMany(x => x.Candidates), c, on);
            row.Cells["tick"].Value = on;
            if (_pbs.IsHandleCreated) _pbs.InvalidateRow(rowIndex);
            // the targets changed: read the preview again for this blueprint (its Custom Data rows follow the selected PBs)
            _previews.Remove(_shownDir);
            var e = T.FirstOrDefault(t => string.Equals(t.Path, _shownDir, StringComparison.OrdinalIgnoreCase));
            if (e != null) Preview(e);
        }

        GridUpdateResult Shown_ { get { GridUpdateResult r; return _shownDir != null && _previews.TryGetValue(_shownDir, out r) ? r : null; } }

        /// <summary>"Helm [FS] (12 filled)", "Helm [FS] (12 filled, 2 edited)".</summary>
        string TabTitle(int ordinal)
        {
            var r = Shown_;
            var members = MembersOf(ordinal);
            var rows = r == null ? new List<CdMergeRow>() : r.Merge.Where(m => members.Contains(m.Ordinal)).ToList();
            if (rows.Count == 0) return "#" + ordinal;
            var own = rows.Where(m => m.Ordinal == ordinal).ToList();
            var projected = rows.Where(m => m.Projected && m.Ordinal != ordinal).Select(m => m.Ordinal).Distinct().Count();
            var first = own.Count > 0 ? own[0] : rows[0];
            var label = own.Count > 0 ? (first.Block ?? ("#" + ordinal)) : first.Code + " in projectors";
            if (own.Count > 0 && first.OnPb && label.IndexOf("[" + first.Code + "]", StringComparison.OrdinalIgnoreCase) < 0) label += " [" + first.Code + "]";
            if (own.Count > 0 && projected > 0) label += " + " + projected + " in projectors";
            var edited = _shownDir == null ? 0 : members.Sum(o => Edits.CountOn(_shownDir, o));
            return label + " (" + rows.Count(m => m.Fill) + " filled" + (edited > 0 ? ", " + edited + " edited" : "") + ")";
        }

        void FillMerge()
        {
            var r = Shown_;
            if (r == null) return;
            if (_merge.IsCurrentCellInEditMode) _merge.EndEdit();
            _merge.Rows.Clear();
            var ord = _tabOrdinals.Count > 1 && _tabs.SelectedIndex < _tabOrdinals.Count ? _tabOrdinals[_tabs.SelectedIndex] : (int?)null;
            var members = ord == null ? null : MembersOf(ord.Value);
            var rows = r.Merge.Where(m => members == null || members.Contains(m.Ordinal)).ToList();
            var skipped = r.Codes.Where(c => c.RecipeSkipped).Select(c => c.Code).ToList();
            if (rows.Count == 0) { _merge.Rows.Add("", "", skipped.Count > 0 ? "Skipped: " + string.Join(", ", skipped) + " has no recipe.json (not an error)." : "No owned keys to merge.", "", "", "", ""); return; }
            foreach (var m in rows)
            {
                var row = new DataGridViewRow();
                var val = Edits.ValueOf(_shownDir, m);
                row.CreateCells(_merge, "[" + m.Section + "]", m.Block, m.Key, m.Current ?? "(missing)", m.Default ?? "", val ?? "", m.Result ?? "");
                if (CdEdits.IsBool(m))
                {
                    var cc = new DataGridViewComboBoxCell { FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing };
                    // the list follows the spelling the blueprint uses (True / False or true / false), so the current value is one of the two
                    var cap = (val ?? m.Default ?? "").Length > 0 && char.IsUpper((val ?? m.Default)[0]);
                    var tv = cap ? "True" : "true"; var fv = cap ? "False" : "false";
                    if (val != null && string.Equals(val, "true", StringComparison.OrdinalIgnoreCase)) val = tv;
                    else if (val != null && string.Equals(val, "false", StringComparison.OrdinalIgnoreCase)) val = fv;
                    cc.Items.Add(tv); cc.Items.Add(fv);
                    if (val != null && val != tv && val != fv) cc.Items.Add(val);
                    cc.Value = val;
                    cc.Style.Padding = new Padding(0, 0, 18, 0);
                    row.Cells[_merge.Columns["res"].Index] = cc;
                }
                row.Tag = m;
                _merge.Rows.Add(row);
                Restyle(row);
            }
        }

        void Restyle(DataGridViewRow row)
        {
            var m = row.Tag as CdMergeRow;
            if (m == null || _shownDir == null) return;
            var ov = Edits.Get(_shownDir, m);
            var cell = row.Cells["res"];
            cell.ToolTipText = ov == null ? (CdEdits.IsBool(m) ? "Click to pick true or false" : CdEdits.IsNumber(m) ? "Type a number to change it (this update only)" : "Type to change it (this update only)")
                : ov.Problem != null ? "Can't be written: " + ov.Problem + ". Right-click: Use current / Use default"
                : "Edited (planned: " + m.Value + "). Right-click: Use current / Use default";
            _merge.InvalidateRow(row.Index);
        }

        void SetResult(DataGridViewRow row, string value)
        {
            if (row == null || row.Index < 0) return;
            var cell = row.Cells["res"];
            var cc = cell as DataGridViewComboBoxCell;
            if (cc != null && value != null && !cc.Items.Contains(value)) cc.Items.Add(value);
            cell.Value = value;   // CellValueChanged records it
        }

        /// <summary>Tab titles, the Edited column of the picker, the note under the table and the update button.</summary>
        void RefreshCounts()
        {
            for (int i = 0; i < _tabOrdinals.Count; i++) _tabs.SetTitle(i, TabTitle(_tabOrdinals[i]));
            if (_picker != null)
                foreach (DataGridViewRow row in _picker.Rows)
                {
                    var e = row.Tag as BpEntry;
                    if (e == null) continue;
                    var n = Edits.Count(e.Path);
                    row.Cells["edits"].Value = n == 0 ? "" : n.ToString();
                }
            var dirs = AllDirs();
            var sel = Edits.Selected(dirs);
            var bad = Edits.Invalid(dirs);
            var edited = sel.Sum(d => Edits.Count(d));
            if (bad.Count > 0) { _editNote.ForeColor = Theme.Bad; _editNote.Text = Plural.N(bad.Count, "edited value") + " can't be written (" + string.Join(", ", bad.Select(b => b.Key + ": " + b.Problem).Take(3)) + (bad.Count > 3 ? ", …" : "") + "). Fix them or right-click: Use current / Use default."; }
            else if (sel.Count == 0) { _editNote.ForeColor = Theme.Warn; _editNote.Text = "No blueprint selected: select at least one to update."; }
            else { _editNote.ForeColor = Theme.Dim; _editNote.Text = edited == 0 ? "No values edited." : Plural.N(edited, "edited value") + (_single ? "" : " in " + Plural.N(sel.Count(d => Edits.Count(d) > 0), "blueprint")) + ", written by Snapshot and update (after the snapshot) and not remembered."; }
            _ok.Enabled = bad.Count == 0 && sel.Count > 0;
            if (!_single) _ok.Text = "Snapshot and update " + UpdatePlan.Short(UpdatePlan.Build(T.Where(t => Edits.IsSelected(t.Path)), Codes));
        }
    }
}
