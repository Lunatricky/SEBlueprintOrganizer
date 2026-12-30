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
    /// v17 C: "Family rules". Three plain word lists (Words to ignore, Words that split, Names kept together) with Reset to defaults and a live preview of
    /// how Suggested families would change. Saving never changes a family; the caller stores the lists in settings.json and only the suggestions follow.
    /// </summary>
    class FamilyRulesDialog : QuietForm
    {
        readonly List<BpEntry> _entries;
        readonly List<string> _declined;
        readonly TextBox _ignore, _split, _together;
        readonly Label _sum;
        readonly ListBox _changes;
        readonly Timer _timer = new Timer { Interval = 450 };
        Dictionary<string, int> _base;
        int _version;

        /// <summary>The lists as edited (set when the dialog closes with Save).</summary>
        public FamilyRules Rules { get; private set; }

        public FamilyRulesDialog(List<BpEntry> entries, List<string> declined, FamilyRules current)
        {
            _entries = entries ?? new List<BpEntry>();
            _declined = declined ?? new List<string>();
            current = current ?? FamilyRules.Defaults();
            Name = "FamilyRulesDialog";
            Dlg.Sizable(this, 900, 600);
            MinimizeBox = false;
            Text = "Family rules";
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Theme.Bg };
            top.Controls.Add(Dlg.Title("Family rules"));
            top.Controls.Add(Dlg.Note("How names are compared for Suggested families and the one-click Add to <family>. Case, extra spaces, underscores, version marks (2, v3, Mk2, (1), - Copy), " +
                "work words (old, new, fixed, final, WIP, backup) and dates at the end of a name are always ignored. One word per line; one pair per line for names kept together. " +
                "Saving changes only the suggestions: the families you made are never changed.", null, 860));
            HeadLayout.Head(top);

            var lists = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2, BackColor = Theme.Bg, Padding = new Padding(0) };
            for (int i = 0; i < 3; i++) lists.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
            lists.RowStyles.Add(new RowStyle(SizeType.AutoSize)); lists.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _ignore = Box("Words to ignore", string.Join(Environment.NewLine, current.Ignore));
            _split = Box("Words that split", string.Join(Environment.NewLine, current.Split));
            _together = Box("Names kept together", string.Join(Environment.NewLine, current.KeepTogether));
            lists.Controls.Add(Head("Words to ignore", "Dropped from names, wherever they are (creator tags like SHS). Never a word that splits."), 0, 0);
            lists.Controls.Add(Head("Words that split", "Always a separate family (Carrier Mini is never Carrier): never ignored, never kept together."), 1, 0);
            lists.Controls.Add(Head("Names kept together", "One family anyway, one pair per line: Name A = Name B."), 2, 0);
            lists.Controls.Add(_ignore, 0, 1); lists.Controls.Add(_split, 1, 1); lists.Controls.Add(_together, 2, 1);

            var prev = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
            _sum = new Label { Dock = DockStyle.Top, AutoSize = false, Height = 40, ForeColor = Theme.Txt, Padding = new Padding(0, 8, 0, 0), Text = "Working out the suggestions…" };
            _changes = new ListBox { Dock = DockStyle.Fill, BackColor = Theme.Panel, ForeColor = Theme.Txt, BorderStyle = BorderStyle.None, IntegralHeight = false, AccessibleName = "Changes to the suggestions" };
            prev.Controls.Add(_changes); prev.Controls.Add(_sum);
            var split = DialogLayout.Split("familyRules", lists, prev, 520, 120, 90);

            var bottom = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft, BackColor = Theme.Bg, Padding = new Padding(0, 8, 0, 0) };
            var cancel = Theme.Button("Cancel"); cancel.DialogResult = DialogResult.Cancel; cancel.AccessibleName = "Cancel";
            var save = Theme.Button("Save", true); save.AccessibleName = "Save";
            save.Click += (o, e) => { Rules = Edited(); DialogResult = DialogResult.OK; };
            var reset = Theme.Button("Reset to defaults"); reset.AccessibleName = "Reset to defaults";
            reset.Click += (o, e) =>
            {
                var d = FamilyRules.Defaults();
                _ignore.Text = string.Join(Environment.NewLine, d.Ignore); _split.Text = string.Join(Environment.NewLine, d.Split); _together.Text = string.Join(Environment.NewLine, d.KeepTogether);
            };
            bottom.Controls.Add(cancel); bottom.Controls.Add(save); bottom.Controls.Add(reset);
            CancelButton = cancel;
            Controls.Add(split); Controls.Add(bottom); Controls.Add(top);

            _timer.Tick += (o, e) => { _timer.Stop(); Preview(); };
            foreach (var tb in new[] { _ignore, _split, _together }) tb.TextChanged += (o, e) => { _timer.Stop(); _timer.Start(); };
            var cur = current;
            Shown += (o, e) => Task.Run(() => Counts(FamilyProposals.Build(_entries, _declined, null, cur))).ContinueWith(t =>
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke(new Action(() => { _base = t.Status == TaskStatus.RanToCompletion ? t.Result : new Dictionary<string, int>(); Preview(); }));
            });
            FormClosed += (o, e) => _timer.Dispose();
        }

        static TextBox Box(string name, string text)
        {
            return new TextBox { Multiline = true, ScrollBars = ScrollBars.Vertical, AcceptsReturn = true, WordWrap = false, Dock = DockStyle.Fill, BackColor = Theme.Panel, ForeColor = Theme.Txt,
                BorderStyle = BorderStyle.FixedSingle, Text = text, AccessibleName = name, Margin = new Padding(0, 0, 8, 0) };
        }

        static Control Head(string title, string hint)
        {
            var p = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoSize = true, Dock = DockStyle.Fill, BackColor = Theme.Bg, Margin = new Padding(0, 0, 8, 4) };
            p.Controls.Add(new Label { Text = title, AutoSize = true, ForeColor = Theme.Txt, Font = new Font("Segoe UI Semibold", 9.5f) });
            p.Controls.Add(new Label { Text = hint, AutoSize = true, MaximumSize = new Size(270, 0), ForeColor = Theme.Dim });
            return p;
        }

        FamilyRules Edited()
        {
            List<string> bad;
            return new FamilyRules(FamilyRules.ParseWords(_ignore.Text), FamilyRules.ParseWords(_split.Text), FamilyRules.ParsePairs(_together.Text, out bad));
        }

        /// <summary>Suggestion name -> number of blueprints.</summary>
        static Dictionary<string, int> Counts(List<ProposedFamily> l)
        {
            var d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in l) { int n; d.TryGetValue(p.Name, out n); d[p.Name] = n + p.Members.Count; }
            return d;
        }

        void Preview()
        {
            if (_base == null) return;
            var v = ++_version;
            List<string> bad;
            FamilyRules.ParsePairs(_together.Text, out bad);
            var rules = Edited();
            Task.Run(() => Counts(FamilyProposals.Build(_entries, _declined, null, rules))).ContinueWith(t =>
            {
                if (IsDisposed || !IsHandleCreated || t.Status != TaskStatus.RanToCompletion) return;
                BeginInvoke(new Action(() => { if (v == _version && !IsDisposed) ShowChanges(t.Result, rules, bad); }));
            });
        }

        void ShowChanges(Dictionary<string, int> now, FamilyRules rules, List<string> bad)
        {
            var lines = FamilyRulesPreview.Lines(_base, now);
            _changes.BeginUpdate();
            _changes.Items.Clear();
            foreach (var b in bad) _changes.Items.Add("! not a pair (use Name A = Name B): " + b);
            foreach (var r in rules.Refused) _changes.Items.Add("! kept together refused, the names differ in a word that splits: " + r);
            foreach (var l in lines) _changes.Items.Add(l);
            _changes.EndUpdate();
            _sum.Text = "Suggested families now: " + _base.Count + " (" + Plural.N(_base.Values.Sum(), "blueprint") + ").  With these lists: " + now.Count + " (" + Plural.N(now.Values.Sum(), "blueprint") + ")" +
                        (lines.Count == 0 ? ", no change." : ", " + Plural.N(lines.Count, "change") + ":");
        }
    }
}
