using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>
    /// v17: "Suggested families". One row per suggested family (its name can be edited) with its blueprints under it, everything selected. The user clears
    /// what should not become a family and clicks Create selected; nothing is created or merged otherwise. The caller creates the families and remembers
    /// what was left unselected (<see cref="FamilyProposals.Declines"/>).
    /// </summary>
    class SuggestedFamiliesDialog : QuietForm
    {
        readonly List<ProposedFamily> _props;
        readonly DataGridView _g;
        readonly Button _create;
        readonly Label _sum;
        bool _filling;

        public List<ProposedFamily> Proposals { get { return _props; } }

        public SuggestedFamiliesDialog(List<ProposedFamily> props)
        {
            _props = props ?? new List<ProposedFamily>();
            Name = "SuggestedFamiliesDialog";
            Dlg.Sizable(this, 900, 600);   // fits over a half-screen main window; the size is remembered
            MinimizeBox = false;
            Text = "Suggested families";
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
            top.Controls.Add(Dlg.Title("Suggested families"));
            top.Controls.Add(Dlg.Note("Blueprints that share a name and are in no family yet. Most are selected: clear what should not become a family, then Create selected. " +
                "A family keeps related builds together; its members are never offered as near or possible copies. Nothing is created or merged on its own, and what you clear " +
                "is not suggested again. A suggestion that starts unselected (a numbered series, block counts far apart) and that you leave alone is only skipped this time. You can change a family's name in its row.", null, 860));
            var bar = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Bg, Margin = new Padding(0, 4, 0, 0) };
            var all = Theme.Button("Select all"); all.AccessibleName = "Select all";
            all.Click += (o, e) => { foreach (var p in _props) { p.Selected = true; foreach (var m in p.Members) m.Selected = true; } Fill(); };
            var none = Theme.Button("Select none"); none.AccessibleName = "Select none";
            none.Click += (o, e) => { foreach (var p in _props) { p.Selected = false; foreach (var m in p.Members) m.Selected = false; } Fill(); };
            _sum = new Label { AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(8, 9, 0, 0) };
            bar.Controls.AddRange(new Control[] { all, none, _sum });
            top.Controls.Add(bar);
            HeadLayout.Head(top);

            _g = new DataGridView();
            Theme.StyleGrid(_g);
            _g.Dock = DockStyle.Fill;
            _g.AccessibleName = "Suggested families";
            _g.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
            _g.MultiSelect = true;
            _g.ReadOnly = false;
            _g.Columns.Add(new DataGridViewCheckBoxColumn { Name = "tick", HeaderText = "Select", Width = 56, ReadOnly = true });
            OrganizerForm.AddCol(_g, "name", "Name", 190);
            OrganizerForm.AddCol(_g, "folder", "Folder", 110);
            OrganizerForm.AddCol(_g, "grid", "Grid", 90);
            OrganizerForm.AddCol(_g, "blocks", "Blocks", 60, DataGridViewContentAlignment.MiddleRight);
            OrganizerForm.AddCol(_g, "changed", "Changed", 105);
            OrganizerForm.AddCol(_g, "note", "Note", 220, fill: true);   // the notes ("numbered series (1 to 3): may be copies; check before you select it") wrap and follow the window; the other columns stay narrow so the note column is wide at the default 900 px
            _g.Columns["note"].DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            _g.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.DisplayedCellsExceptHeaders;   // a wrapped note gets the lines it needs; only the shown rows are measured
            foreach (DataGridViewColumn c in _g.Columns) { c.SortMode = DataGridViewColumnSortMode.NotSortable; if (c.Name != "name") c.ReadOnly = true; }
            _g.CellMouseClick += (o, e) =>
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0 || _g.Columns[e.ColumnIndex].Name != "tick") return;
                Toggle(_g.Rows[e.RowIndex].Tag);
            };
            _g.KeyDown += (o, e) =>
            {
                if (e.KeyCode != Keys.Space || _g.IsCurrentCellInEditMode) return;
                var tags = _g.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Tag).ToList();
                foreach (var t in tags) Toggle(t, false);
                Fill(); e.Handled = true;
            };
            _g.CellEndEdit += (o, e) =>
            {
                if (_filling || e.RowIndex < 0) return;
                var p = _g.Rows[e.RowIndex].Tag as ProposedFamily;
                if (p == null) return;
                var v = Convert.ToString(_g.Rows[e.RowIndex].Cells["name"].Value).Trim();
                if (v.Length > 0) p.Name = v;
                Fill();
            };
            _g.CellFormatting += (o, e) =>
            {
                if (e.RowIndex < 0) return;
                var tag = _g.Rows[e.RowIndex].Tag;
                var p = tag as ProposedFamily;
                if (p != null)
                {
                    e.CellStyle.Font = new Font(_g.Font, FontStyle.Bold);
                    e.CellStyle.BackColor = Theme.Panel;
                    if (_g.Columns[e.ColumnIndex].Name == "note" && p.Warning != null) e.CellStyle.ForeColor = Theme.Warn;
                }
                else if (tag is ProposedMember && !((ProposedMember)tag).Selected) e.CellStyle.ForeColor = Theme.Dim;
            };

            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Bg, Padding = new Padding(0, 8, 0, 0) };
            var cancel = Theme.Button("Cancel"); cancel.DialogResult = DialogResult.Cancel; cancel.AccessibleName = "Cancel";
            _create = Theme.Button("Create selected", true); _create.AccessibleName = "Create selected";
            _create.Click += (o, e) => { if (_g.IsCurrentCellInEditMode) _g.EndEdit(); if (_props.Any(p => p.WillCreate)) DialogResult = DialogResult.OK; };
            bottom.Controls.Add(cancel); bottom.Controls.Add(_create);
            CancelButton = cancel;
            Controls.Add(_g); Controls.Add(bottom); Controls.Add(top);
            Fill();
        }

        void Toggle(object tag, bool refill = true)
        {
            var p = tag as ProposedFamily;
            if (p != null)
            {
                var on = !(p.Selected && p.Members.All(m => m.Selected));
                p.Selected = on; foreach (var m in p.Members) m.Selected = on;
            }
            var mm = tag as ProposedMember;
            if (mm != null)
            {
                mm.Selected = !mm.Selected;
                var owner = _props.FirstOrDefault(x => x.Members.Contains(mm));
                if (owner != null) owner.Selected = owner.Members.Any(m => m.Selected);
            }
            if (refill) Fill();
        }

        /// <summary>0 = none selected, 1 = all, 2 = some.</summary>
        static int StateOf(ProposedFamily p)
        {
            var n = p.Members.Count(m => m.Selected);
            return !p.Selected || n == 0 ? 0 : n == p.Members.Count ? 1 : 2;
        }

        void Fill()
        {
            _filling = true;
            try
            {
                var first = _g.FirstDisplayedScrollingRowIndex;
                _g.Rows.Clear();
                if (_props.Count == 0)
                {
                    var i = _g.Rows.Add(false, "No suggestions: every blueprint that shares a name with another one is already in a family (or was left out before).", "", "", "", "", "");
                    _g.Rows[i].ReadOnly = true;
                }
                foreach (var p in _props)
                {
                    var st = StateOf(p);
                    var note = p.Warning ?? (p.Existing != null ? "adds to the existing family" : "new family");
                    if (p.Selected && !p.WillCreate) note = (p.Existing == null ? "select at least 2 blueprints to make a family" : "select at least 1 blueprint") + (p.Warning != null ? "; " + p.Warning : "");
                    var i = _g.Rows.Add(st == 1, p.Name, "", "", "", "", note);
                    var row = _g.Rows[i]; row.Tag = p;
                    row.Cells["note"].ToolTipText = note;
                    if (st == 2) row.Cells["tick"].ToolTipText = "Some of its blueprints are selected";
                    row.Cells["name"].ReadOnly = p.Existing != null;
                    row.Cells["name"].ToolTipText = p.Existing != null ? "An existing family: the selected blueprints are added to it." : "Click to change the name of the new family.";
                    foreach (var m in p.Members)
                    {
                        var e = m.E;
                        var j = _g.Rows.Add(m.Selected, "      " + e.Name, FolderOf(e), KindOf(e), e.Blocks.ToString("N0"), e.Changed.ToString("yyyy-MM-dd HH:mm"), "");
                        _g.Rows[j].Tag = m; _g.Rows[j].Cells["name"].ReadOnly = true;
                    }
                }
                if (first >= 0 && first < _g.Rows.Count) _g.FirstDisplayedScrollingRowIndex = first;
            }
            finally { _filling = false; }
            var fams = _props.Count(p => p.WillCreate);
            var bps = _props.Where(p => p.WillCreate).Sum(p => p.SelectedMembers.Count);
            _sum.Text = _props.Count == 0 ? "" : Plural.N(_props.Count, "suggestion") + " · " + fams + " selected (" + Plural.N(bps, "blueprint") + ")";
            _create.Text = fams == 0 ? "Create selected" : "Create selected (" + fams + ")";
            _create.Enabled = fams > 0;
        }

        /// <summary>v17: "Large ship", "Small station" (grid size and station / ship split a family).</summary>
        static string KindOf(BpEntry e)
        {
            var s = GridKind.IsStation(e);
            return ((e.GridSize ?? "") + " " + (s == true ? "station" : s == false ? "ship" : "")).Trim();
        }

        static string FolderOf(BpEntry e)
        {
            var r = (e.RelPath ?? "").Replace('\\', '/');
            var i = r.LastIndexOf('/');
            return i > 0 ? r.Substring(0, i) : "";
        }
    }
}
