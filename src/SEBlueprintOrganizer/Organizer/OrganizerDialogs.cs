using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;
using CheckState = SEBlueprintOrganizer.Core.CheckState;

namespace SEBlueprintOrganizer
{
    static class Dlg
    {
        public static DataGridView Grid()
        {
            var g = new DataGridView();
            Theme.StyleGrid(g);
            g.Dock = DockStyle.Fill;
            g.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
            GridSort.Enable(g);
            return g;
        }

        public static Label Title(string t) { return new Label { Text = t, AutoSize = true, Font = new Font("Segoe UI Semibold", 12f), ForeColor = Theme.Txt, Margin = new Padding(0, 0, 0, 4) }; }
        public static Label Note(string t, Color? c = null, int max = 900) { return new Label { Text = t, AutoSize = true, MaximumSize = new Size(max, 0), ForeColor = c ?? Theme.Dim, Margin = new Padding(0, 2, 0, 6) }; }

        public static void Sizable(Form f, int w, int h)
        {
            Theme.Dialog(f);
            f.FormBorderStyle = FormBorderStyle.Sizable; f.MaximizeBox = true;
            f.Size = new Size(w, h); f.MinimumSize = new Size(Math.Min(w, 640), Math.Min(h, 420));
            f.Padding = new Padding(14, 10, 14, 10);
        }

        public static Color StateColor(CheckState s)
        {
            return s == CheckState.Ok ? Theme.Ok : s == CheckState.Fail ? Theme.Bad : s == CheckState.Warn ? Theme.Warn : Theme.Dim;
        }
    }

    /// <summary>Per-grid results of Update scripts.</summary>
    class ResultsDialog : QuietForm
    {
        public ResultsDialog(List<GridUpdateResult> results)
        {
            Text = "Update scripts · results";
            Dlg.Sizable(this, 1060, 520);
            var ok = results.Count(r => r.Ok);
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, BackColor = Theme.Bg };
            top.Controls.Add(Dlg.Title(ok + " of " + Plural.N(results.Count, "blueprint") + " updated"));
            if (results.Any(r => r.Restored)) top.Controls.Add(Dlg.Note("Failed checks were restored from their snapshot.", Theme.Warn));
            var g = Dlg.Grid();
            OrganizerForm.AddCol(g, "bp", "Blueprint", 260);
            OrganizerForm.AddCol(g, "status", "Result", 110);
            OrganizerForm.AddCol(g, "codes", "Scripts", 300, fill: true);
            OrganizerForm.AddCol(g, "cd", "Custom Data", 230);
            OrganizerForm.AddCol(g, "snap", "Snapshot", 210);
            foreach (var r in results)
            {
                var codes = string.Join("; ", r.Codes.Select(c => c.Code + " " + c.Status + (string.IsNullOrEmpty(c.Message) ? "" : " (" + c.Message + ")")));
                var i = g.Rows.Add(r.RelPath ?? r.Name, r.Status + (r.Restored ? " (restored)" : ""), codes.Length > 0 ? codes : r.Message ?? "",
                    string.Join("; ", r.Codes.Select(c => c.CdSummary)), r.Snapshot == null ? "" : r.Snapshot.ArchiveName);
                g.Rows[i].Tag = r;
                if (!string.IsNullOrEmpty(r.Message) && codes.Length > 0) g.Rows[i].Cells["codes"].ToolTipText = r.Message;
            }
            g.CellFormatting += (o, e) =>
            {
                if (e.RowIndex < 0 || g.Columns[e.ColumnIndex].Name != "status") return;
                var r = g.Rows[e.RowIndex].Tag as GridUpdateResult;
                e.CellStyle.ForeColor = r != null && r.Ok ? Theme.Ok : Theme.Bad;
            };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Bg, Padding = new Padding(0, 10, 0, 0) };
            var close = Theme.Button("Close", true);
            close.Click += (o, e) => Close();
            buttons.Controls.Add(close);
            AcceptButton = close; CancelButton = close;
            Controls.Add(g); Controls.Add(top); Controls.Add(buttons);
        }
    }

    /// <summary>Static test (read-only) and the runtime checklist (stub: records "tested" in the sidecar).</summary>
    class TestsDialog : QuietForm
    {
        readonly OrganizerForm F;
        readonly BpEntry E;
        ComboBox _setup, _code;
        DataGridView _checks;
        ListBox _foreign;
        Label _when;
        CheckedListBox _runtime;
        Button _done;

        public TestsDialog(OrganizerForm f, BpEntry e, string code)
        {
            F = f; E = e;
            Text = "Tests · " + e.Name;
            Dlg.Sizable(this, 1180, 640);
            var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, BackColor = Theme.Bg };
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64));
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));

            var left = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, BackColor = Theme.Bg, Margin = new Padding(0, 0, 12, 0) };
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));   // v15: the checks and the flagged list, with a splitter between them
            var head = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
            head.Controls.Add(Dlg.Title("Static test"));
            head.Controls.Add(Dlg.Note("Reads the file only: it never writes, fixes or restores.", Theme.Dim, 640));
            left.Controls.Add(head, 0, 0);
            var bar = new FlowLayoutPanel { AutoSize = true, WrapContents = false, BackColor = Theme.Bg };
            _code = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 110, BackColor = Theme.Panel, ForeColor = Theme.Txt, FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 3, 8, 0) };
            _code.Items.Add("All codes");
            foreach (var c in e.Codes) _code.Items.Add(c);
            _code.SelectedIndex = code != null && e.Codes.Contains(code) ? _code.Items.IndexOf(code) : 0;
            _setup = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, Width = 120, BackColor = Theme.Panel, ForeColor = Theme.Txt, FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 3, 8, 0), Text = "Full" };
            foreach (var c in e.Codes)
            {
                var p = f.S.Find(c);
                if (p == null) continue;
                foreach (var s in RecipeDefaults.For(p).SetupNames) if (!_setup.Items.Contains(s)) _setup.Items.Add(s);
            }
            var run = Theme.Button("Run static test", true);
            run.Click += (o, ev) => Run();
            _when = Theme.Label("", Theme.Dim);
            bar.Controls.AddRange(new Control[] { Theme.Label("Script"), _code, Theme.Label("Recipe setup"), _setup, run, _when });
            ComboFrame.Wrap(_setup);   // v12f: editable combo: border on all four sides, no flicker
            left.Controls.Add(bar, 0, 1);
            _checks = Dlg.Grid();
            OrganizerForm.AddCol(_checks, "mark", "", 30, DataGridViewContentAlignment.MiddleCenter);
            OrganizerForm.AddCol(_checks, "code", "Script", 60);
            OrganizerForm.AddCol(_checks, "check", "Check", 200);
            OrganizerForm.AddCol(_checks, "result", "Result", 300, fill: true).DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            _checks.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
            _checks.CellFormatting += (o, ev) =>
            {
                if (ev.RowIndex < 0) return;
                var c = _checks.Rows[ev.RowIndex].Tag as StaticCheck;
                if (c == null) return;
                var col = _checks.Columns[ev.ColumnIndex].Name;
                if (col == "mark") ev.CellStyle.ForeColor = Dlg.StateColor(c.State);
                else if (col == "result" && c.State == CheckState.Skipped) ev.CellStyle.ForeColor = Theme.Dim;
            };
            var flagged = Theme.Label("Flagged for manual review: other scripts' sections in a script PB (never removed automatically)", Theme.Warn);
            _foreign = new ListBox { Dock = DockStyle.Fill, BackColor = Theme.Panel, ForeColor = Theme.Txt, BorderStyle = BorderStyle.None, IntegralHeight = false };
            var fpane = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, BackColor = Theme.Bg, Margin = Padding.Empty };
            fpane.RowStyles.Add(new RowStyle(SizeType.AutoSize)); fpane.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            fpane.Controls.Add(flagged, 0, 0); fpane.Controls.Add(_foreign, 0, 1);
            var checksSplit = DialogLayout.Split("testsChecks", _checks, fpane, 700, 90, 60);
            checksSplit.Margin = Padding.Empty;
            left.Controls.Add(checksSplit, 0, 2);

            var right = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Panel, Padding = new Padding(12) };
            right.Controls.Add(Dlg.Title("Runtime test"));
            right.Controls.Add(Dlg.Note("Done by hand in a test world. Selecting all and pressing the button marks the scripts on this blueprint as tested in its notes file.", Theme.Dim, 360));
            _runtime = new CheckedListBox { Width = 370, Height = 200, BackColor = Theme.Panel, ForeColor = Theme.Txt, BorderStyle = BorderStyle.None, CheckOnClick = true };
            _runtime.Items.AddRange(new object[] {
                "Paste the blueprint in a test world (creative)",
                "The PB compiles without errors",
                "Script echo shows the new stamp",
                "Custom Data looks right (own sections, player values kept)",
                "The script finds its groups and blocks",
                "Main function works in flight / in use",
                "No exceptions after a few minutes",
            });
            _runtime.ItemCheck += (o, ev) => BeginInvoke((Action)(() => _done.Enabled = _runtime.CheckedItems.Count == _runtime.Items.Count && E.Codes.Count > 0));
            right.Controls.Add(_runtime);
            _done = Theme.Button("Mark runtime test done", true);
            _done.Enabled = false;
            _done.Click += (o, ev) => MarkTested();
            right.Controls.Add(_done);

            split.Controls.Add(left, 0, 0);
            split.Controls.Add(right, 1, 0);
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Bg, Padding = new Padding(0, 10, 0, 0) };
            var close = Theme.Button("Cancel");
            close.Click += (o, ev) => Close();
            buttons.Controls.Add(close);
            CancelButton = close;
            Controls.Add(split); Controls.Add(buttons);
            Shown += (o, ev) => Run();
        }

        void Run()
        {
            var setup = string.IsNullOrWhiteSpace(_setup.Text) ? null : _setup.Text.Trim();
            var codes = _code.SelectedIndex > 0 ? new[] { (string)_code.SelectedItem } : null;
            var dir = E.Path;
            var s = F.S;
            BusyCursor.On(this);
            _checks.Rows.Clear();
            _checks.Rows.Add("", "", "Reading…", "");
            Task.Run(() =>
            {
                StaticReport r = null; Exception err = null;
                try { r = StaticTest.Run(s, dir, setup, codes); } catch (Exception ex) { err = ex; }
                try { BeginInvoke((Action)(() => Show(r, err))); } catch { }
            });
        }

        void Show(StaticReport r, Exception err)
        {
            if (IsDisposed) return;
            BusyCursor.Off(this);
            _checks.Rows.Clear(); _foreign.Items.Clear();
            if (err != null || r.Error != null) { _checks.Rows.Add("✗", "", "Static test", err != null ? err.Message : r.Error); _when.Text = ""; return; }
            foreach (var c in r.Checks) { var i = _checks.Rows.Add(c.Mark, c.Code ?? "", c.Name, c.Result); _checks.Rows[i].Tag = c; }
            foreach (var x in r.Foreign) _foreign.Items.Add(x.ToString());
            if (r.Foreign.Count == 0) _foreign.Items.Add("Nothing flagged.");
            _when.Text = r.Summary + " · " + r.When.ToString("HH:mm:ss");
            _when.ForeColor = r.Ok ? Theme.Ok : Theme.Bad;
        }

        void MarkTested()
        {
            try
            {
                string err;
                var sc = Sidecar.TryLoad(E.Path, out err);
                if (err != null) throw new InvalidOperationException(err);
                if (sc == null) sc = Sidecar.New(E.Name, E.Family, E.Codes, null);
                var codes = _code.SelectedIndex > 0 ? new List<string> { (string)_code.SelectedItem } : E.Codes;
                foreach (var c in codes)
                {
                    LastPush lp;
                    if (!sc.LastPushed.TryGetValue(c, out lp) || lp == null) { lp = new LastPush { PushedAt = null }; sc.LastPushed[c] = lp; }
                    lp.Tested = true;
                }
                F.P.SaveSidecar(E.Path, sc);
                F.SetStatus("Runtime test recorded for " + string.Join(", ", codes) + " on " + E.Name);
                F.RefreshIndex();
                _done.Enabled = false;
                _done.Text = "Recorded";
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error); }
        }
    }

    /// <summary>Static test across the ticked grids of a script view.</summary>
    class StaticSummaryDialog : QuietForm
    {
        public StaticSummaryDialog(List<StaticReport> reports)
        {
            Text = "Static test · " + Plural.N(reports.Count, "blueprint");
            Dlg.Sizable(this, 1060, 560);
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, BackColor = Theme.Bg };
            top.Controls.Add(Dlg.Title(reports.Count(r => r.Ok) + " of " + reports.Count + " passed"));
            top.Controls.Add(Dlg.Note("Read-only. Open a blueprint's details for the full report and the runtime checklist."));
            var g = Dlg.Grid();
            OrganizerForm.AddCol(g, "bp", "Blueprint", 280);
            OrganizerForm.AddCol(g, "sum", "Summary", 260);
            OrganizerForm.AddCol(g, "fails", "Failed / flagged checks", 400, fill: true);
            foreach (var r in reports)
            {
                var bad = r.Checks.Where(c => c.State == CheckState.Fail || c.State == CheckState.Warn).Select(c => c.ToString()).Concat(r.Foreign.Select(x => "flag: " + x)).ToList();
                var i = g.Rows.Add(r.RelPath ?? r.Name, r.Summary, bad.Count == 0 ? "" : string.Join(" | ", bad));
                g.Rows[i].Tag = r;
            }
            g.CellFormatting += (o, e) =>
            {
                if (e.RowIndex < 0 || g.Columns[e.ColumnIndex].Name != "sum") return;
                var r = g.Rows[e.RowIndex].Tag as StaticReport;
                e.CellStyle.ForeColor = r != null && r.Ok ? (r.Warns > 0 || r.Foreign.Count > 0 ? Theme.Warn : Theme.Ok) : Theme.Bad;
            };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Bg, Padding = new Padding(0, 10, 0, 0) };
            var close = Theme.Button("Close", true);
            close.Click += (o, e) => Close();
            buttons.Controls.Add(close);
            AcceptButton = close; CancelButton = close;
            Controls.Add(g); Controls.Add(top); Controls.Add(buttons);
        }
    }

    /// <summary>Pick a folder under local (existing or new).</summary>
    class MoveDialog : QuietForm
    {
        ComboBox _folder;
        public string Folder { get { return (_folder.Text ?? "").Trim().Replace('\\', '/').Trim('/') == "(local)" ? "" : (_folder.Text ?? "").Trim().Replace('\\', '/').Trim('/'); } }

        public MoveDialog(BpEntry e, List<string> folders)
        {
            Theme.Dialog(this);
            Text = "Move " + e.Name;
            Size = new Size(560, 230);
            Padding = new Padding(14);
            var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
            flow.Controls.Add(Dlg.Note("Now: " + e.RelPath, Theme.Txt, 500));
            flow.Controls.Add(Dlg.Note("Folder under local (pick one or type a new one, e.g. Ships/Miners). Source paths that point here are updated.", Theme.Dim, 500));
            _folder = new ComboBox { Width = 500, BackColor = Theme.Panel, ForeColor = Theme.Txt, FlatStyle = FlatStyle.Flat, AutoCompleteMode = AutoCompleteMode.SuggestAppend, AutoCompleteSource = AutoCompleteSource.ListItems };
            _folder.Items.Add("(local)");
            foreach (var f in folders) _folder.Items.Add(f);
            _folder.Text = LibraryScan.FolderOf(e.RelPath) == "" ? "(local)" : LibraryScan.FolderOf(e.RelPath);
            flow.Controls.Add(_folder);
            ComboFrame.Wrap(_folder);   // v12f: editable combo: border on all four sides, no flicker
            DialogLayout.StretchFlow(flow);   // v15: the notes and the folder box widen with the window
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Bg };
            var ok = Theme.Button("Move", true);
            ok.Click += (o, ev) => { if (Folder.Contains("..")) { MessageBox.Show(this, "Stay inside local."); return; } DialogResult = DialogResult.OK; };
            var cancel = Theme.Button("Cancel");
            cancel.Click += (o, ev) => DialogResult = DialogResult.Cancel;
            buttons.Controls.Add(ok); buttons.Controls.Add(cancel);
            AcceptButton = ok; CancelButton = cancel;
            Controls.Add(flow); Controls.Add(buttons);
        }
    }
}
