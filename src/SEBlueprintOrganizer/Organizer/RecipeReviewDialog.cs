using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>Review scanned recipe items: required / optional, exclude, correct type or group, gone items, hand-written differences.</summary>
    class RecipeReviewDialog : QuietForm
    {
        readonly string _folder;
        readonly Manifest _manifest;
        readonly DataGridView _g;
        readonly Label _sum;
        readonly TextBox _type, _group;
        readonly Button _required, _optional, _exclude, _correct, _keepGone, _removeGone, _accept, _acceptDrift;
        RecipeReviewState _state;
        bool _filling;

        public bool Changed { get; private set; }

        public RecipeReviewDialog(string folder, Manifest manifest, RecipeReviewState state)
        {
            _folder = folder;
            _manifest = manifest;
            _state = state ?? new RecipeReviewState();
            Name = "RecipeReviewDialog";
            Dlg.Sizable(this, 980, 640);
            MinimizeBox = false;
            Text = "Review recipe" + (manifest != null && !string.IsNullOrEmpty(manifest.Code) ? " · " + manifest.Code : "");

            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
            top.Controls.Add(Dlg.Title(Text));
            top.Controls.Add(Dlg.Note("Uncertain items are listed first. Set required or optional, exclude an item, or correct a block type or group. " +
                "Several selected rows can be changed at once. A user decision is kept across rescans. " +
                "A hand-written recipe.json is changed only when you accept a difference. Accept current state clears a drift warning.", null, 920));

            var bar = new FlowLayoutPanel { AutoSize = true, WrapContents = true, BackColor = Theme.Bg, Margin = new Padding(0, 4, 0, 0) };
            var all = Theme.Button("Select all"); all.AccessibleName = "Select all";
            all.Click += (o, e) => SetAll(true);
            var none = Theme.Button("Select none"); none.AccessibleName = "Select none";
            none.Click += (o, e) => SetAll(false);
            _required = Theme.Button("Required", true); _required.AccessibleName = "Required";
            _required.Click += (o, e) => Act(() => RecipeReview.Decide(_folder, _manifest, SelectedKeys(), "required", null, null));
            _optional = Theme.Button("Optional"); _optional.AccessibleName = "Optional";
            _optional.Click += (o, e) => Act(() => RecipeReview.Decide(_folder, _manifest, SelectedKeys(), "optional", null, null));
            _exclude = Theme.Button("Exclude"); _exclude.AccessibleName = "Exclude";
            _exclude.Click += (o, e) => Act(() => RecipeReview.Decide(_folder, _manifest, SelectedKeys(), "excluded", null, null));
            _keepGone = Theme.Button("Keep gone"); _keepGone.AccessibleName = "Keep gone";
            _keepGone.Click += (o, e) => Act(() => RecipeReview.Gone(_folder, _manifest, SelectedKeys(), false));
            _removeGone = Theme.Button("Remove gone"); _removeGone.AccessibleName = "Remove gone";
            _removeGone.Click += (o, e) => Act(() => RecipeReview.Gone(_folder, _manifest, SelectedKeys(), true));
            _accept = Theme.Button("Accept selected"); _accept.AccessibleName = "Accept selected";
            _accept.Click += (o, e) => Act(() => RecipeReview.AcceptHand(_folder, _manifest, SelectedKeys()));
            _acceptDrift = Theme.Button("Accept current state"); _acceptDrift.AccessibleName = "Accept current state";
            _acceptDrift.Click += (o, e) => Act(() => RecipeReview.AcceptDrift(_folder, _manifest));
            _sum = new Label { AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(8, 9, 0, 0) };
            bar.Controls.AddRange(new Control[] { all, none, _required, _optional, _exclude, _keepGone, _removeGone, _accept, _acceptDrift, _sum });
            top.Controls.Add(bar);

            var corr = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Bg, Margin = new Padding(0, 4, 0, 0) };
            corr.Controls.Add(new Label { Text = "Correct type", AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(0, 8, 6, 0) });
            _type = new TextBox { Width = 120, BackColor = Theme.Panel, ForeColor = Theme.Txt, BorderStyle = BorderStyle.FixedSingle, AccessibleName = "Correct type" };
            corr.Controls.Add(_type);
            corr.Controls.Add(new Label { Text = "Correct group", AutoSize = true, ForeColor = Theme.Dim, Margin = new Padding(12, 8, 6, 0) });
            _group = new TextBox { Width = 140, BackColor = Theme.Panel, ForeColor = Theme.Txt, BorderStyle = BorderStyle.FixedSingle, AccessibleName = "Correct group" };
            corr.Controls.Add(_group);
            _correct = Theme.Button("Apply correction"); _correct.AccessibleName = "Apply correction";
            _correct.Click += (o, e) => Act(() => RecipeReview.Decide(_folder, _manifest, SelectedKeys(), null, string.IsNullOrWhiteSpace(_type.Text) ? null : _type.Text.Trim(), _group.Text));
            corr.Controls.Add(_correct);
            top.Controls.Add(corr);
            HeadLayout.Head(top);

            _g = Dlg.Grid();
            _g.AccessibleName = "Recipe review";
            _g.MultiSelect = true;
            _g.ReadOnly = false;
            _g.Columns.Add(new DataGridViewCheckBoxColumn { Name = "sel", HeaderText = "Select", Width = 56, ReadOnly = false });
            OrganizerForm.AddCol(_g, "what", "Item", 220);
            OrganizerForm.AddCol(_g, "need", "Decision", 90);
            OrganizerForm.AddCol(_g, "reason", "Reason", 280, fill: true);
            OrganizerForm.AddCol(_g, "where", "Code", 160);
            OrganizerForm.AddCol(_g, "type", "Type", 90);
            OrganizerForm.AddCol(_g, "group", "Group", 100);
            _g.Columns["reason"].DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            _g.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.DisplayedCellsExceptHeaders;
            _g.CurrentCellDirtyStateChanged += (o, e) => { if (_g.IsCurrentCellDirty) _g.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            _g.CellValueChanged += (o, e) => { if (!_filling) UpdateButtons(); };
            _g.SelectionChanged += (o, e) => UpdateButtons();

            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = 48, FlowDirection = FlowDirection.RightToLeft, Padding = new Padding(10, 10, 4, 0), BackColor = Theme.Panel };
            var close = Theme.Button("Cancel"); close.DialogResult = DialogResult.Cancel; close.AccessibleName = "Cancel";
            bottom.Controls.Add(close);
            CancelButton = close;

            Controls.Add(_g);
            Controls.Add(bottom);
            Controls.Add(top);
            Fill();
        }

        public static RecipeReviewDialog ForAudit()
        {
            var state = new RecipeReviewState { Code = "DM", NeedReview = 1 };
            state.Rows.Add(new RecipeReviewRow { Key = "k", What = "Gyro", Need = "review", Reason = "needs review", Uncertain = true, Type = "Gyro" });
            return new RecipeReviewDialog(System.IO.Path.GetTempPath(), new Manifest { Code = "DM", Name = "Demo" }, state);
        }

        void Fill()
        {
            _filling = true;
            _g.Rows.Clear();
            foreach (var r in _state.Rows ?? new List<RecipeReviewRow>())
            {
                int i = _g.Rows.Add(false, r.What, r.Need, r.Reason, r.Where, r.Type, r.Group);
                _g.Rows[i].Tag = r;
                if (r.Uncertain) _g.Rows[i].DefaultCellStyle.ForeColor = Theme.Warn;
            }
            _filling = false;
            _sum.Text = _state.NeedReview + " need review" + (_state.Drift ? " · recipe drift" : "") + (_state.UserOwned ? " · hand-written recipe" : "");
            _accept.Enabled = _state.UserOwned;
            _acceptDrift.Enabled = _state.Drift;
            UpdateButtons();
        }

        void SetAll(bool on)
        {
            _filling = true;
            foreach (DataGridViewRow row in _g.Rows) row.Cells["sel"].Value = on;
            _filling = false;
            UpdateButtons();
        }

        List<string> SelectedKeys()
        {
            var keys = new List<string>();
            foreach (DataGridViewRow row in _g.Rows)
            {
                bool sel = row.Cells["sel"].Value is bool && (bool)row.Cells["sel"].Value;
                if (!sel && !row.Selected) continue;
                var r = row.Tag as RecipeReviewRow;
                if (r != null) keys.Add(r.Key);
            }
            return keys.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }

        void UpdateButtons()
        {
            int n = SelectedKeys().Count;
            _required.Enabled = n > 0;
            _optional.Enabled = n > 0;
            _exclude.Enabled = n > 0;
            _correct.Enabled = n > 0;
            _keepGone.Enabled = n > 0;
            _removeGone.Enabled = n > 0;
            if (_state.UserOwned) _accept.Enabled = n > 0;
        }

        void Act(Func<string> work)
        {
            var keys = SelectedKeys();
            if (keys.Count == 0 && work != null)
            {
                // Accept current state does not need a selection.
            }
            UseWaitCursor = true;
            foreach (var b in new[] { _required, _optional, _exclude, _correct, _keepGone, _removeGone, _accept, _acceptDrift }) b.Enabled = false;
            _sum.Text = "Saving…";
            try
            {
                var msg = work();
                Changed = true;
                _state = RecipeReview.Load(_folder, _manifest);
                Fill();
                _sum.Text = msg + " · " + _sum.Text;
            }
            catch (Exception ex)
            {
                _sum.Text = ex.Message;
            }
            finally
            {
                UseWaitCursor = false;
                UpdateButtons();
            }
        }
    }
}
