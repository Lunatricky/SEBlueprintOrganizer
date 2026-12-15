using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>
    /// v12 rule: every dialog that offers actions has an explicit Cancel button, and Esc / the title-bar ✕ are Cancel (CancelButton set).
    /// Cancel does nothing. Cancel is never the default (blue / Enter) button unless the action is destructive.
    /// A dialog whose only button dismisses it (a results view) may say Close. Used by <c>bpo dialog-audit</c>.
    /// </summary>
    static class DialogAudit
    {
        public sealed class Row
        {
            public string Name, Title, Buttons, Problem;
            public bool OffersActions, HasCancel, EscIsCancel, CancelIsDefault;
        }

        /// <summary>
        /// v12c: head-row layout. On Duplicates, History and Projections (with and without filter labels) every button in the head row shares the
        /// same Top and Height, and the search box and the filter labels are vertically centred on the buttons (within ±1 px). Prints the values.
        /// </summary>
        static int HeadRowCheck(OrganizerForm f)
        {
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(-20000, 100);
            f.ShowInTaskbar = false;
            f.Size = new Size(2400, 900);   // wide, so a head row does not wrap to a second line
            var _ = f.Handle;   // lays out without showing the window
            var bad = 0; var rows = 0;
            foreach (var tab in new[] { "dup", "hist", "proj" })
            {
                f.ShowTab(tab);
                f.PerformLayout();
                var bar = HeadBarOf(f, tab);
                if (bar == null) { Console.WriteLine("FAIL  head row " + tab + ": button row not found"); bad++; continue; }
                foreach (var withChips in new[] { false, true })
                {
                    SetChips(f, tab, withChips);
                    bar.PerformLayout();
                    rows++;
                    bad += CheckRow(tab + (withChips ? " (with filter labels)" : ""), bar);
                }
                SetChips(f, tab, false);
            }
            // v12f: narrow window, so the head rows wrap: the lines must keep the vertical gap, and neighbours the horizontal gap
            f.Size = new Size(1000, 900);
            foreach (var tab in new[] { "dup", "hist", "proj" })
            {
                f.ShowTab(tab);
                f.PerformLayout();
                var bar = HeadBarOf(f, tab);
                if (bar == null) continue;
                bar.PerformLayout();
                rows++;
                var lines = HeadLayout.Lines(bar).Count;
                bad += CheckRow(tab + " (narrow window, " + lines + (lines == 1 ? " line)" : " lines)"), bar);
            }
            Console.WriteLine(rows + " head rows checked, " + bad + " break the head-row rule");
            return bad;
        }

        static FlowLayoutPanel HeadBarOf(OrganizerForm f, string tab)
        {
            var name = tab == "dup" ? "_dupSearch" : tab == "hist" ? "_histSearch" : "_projSearch";
            var sb = Field(f, name) as Control;
            return sb == null ? null : sb.Parent as FlowLayoutPanel;
        }

        static object Field(object o, string name)
        {
            var fi = o.GetType().GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            return fi == null ? null : fi.GetValue(o);
        }

        /// <summary>Turns on one filter of the tab (so its removable label shows) or clears them.</summary>
        static void SetChips(OrganizerForm f, string tab, bool on)
        {
            var filters = Field(f, tab == "dup" ? "_dupFilters" : tab == "hist" ? "_histFilters" : "_projFilters");
            var fb = Field(f, tab == "dup" ? "_dupFilterBar" : tab == "hist" ? "_histFilterBar" : "_projFilterBar");
            if (filters == null || fb == null) return;
            var choiceName = tab == "dup" ? "Type" : tab == "hist" ? "Action" : "Depth";
            var choice = filters.GetType().GetField(choiceName).GetValue(filters);
            var sel = (HashSet<string>)choice.GetType().GetField("Selected").GetValue(choice);
            var opts = (System.Collections.IList)choice.GetType().GetField("Options").GetValue(choice);
            sel.Clear();
            if (on && opts.Count > 0) sel.Add((string)opts[opts.Count - 1]);
            fb.GetType().GetMethod("Refresh", Type.EmptyTypes).Invoke(fb, null);
        }

        /// <summary>The control's own Visible setting (Control.Visible is also false while the window is not shown).</summary>
        static bool OwnVisible(Control c)
        {
            var m = typeof(Control).GetMethod("GetState", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            return m == null || (bool)m.Invoke(c, new object[] { 2 });
        }

        static int CheckRow(string name, FlowLayoutPanel bar)
        {
            var problems = new List<string>();
            var vals = new List<string>();
            var lines = HeadLayout.Lines(bar);
            if (lines.Count == 0 || !lines.Any(l => l.Any(c => c is Button))) problems.Add("no buttons");
            for (int li = 0; li < lines.Count; li++)
            {
                var line = lines[li];
                var buttons = line.Where(c => c is Button).ToList();
                if (buttons.Count == 0) continue;
                var top = buttons[0].Top; var h = buttons[0].Height;
                foreach (var b in buttons)
                {
                    vals.Add(b.Text + " top " + b.Top + " h " + b.Height);
                    if (b.Top != top) problems.Add("button '" + b.Text + "' top " + b.Top + " differs from " + top);
                    if (b.Height != h) problems.Add("button '" + b.Text + "' height " + b.Height + " differs from " + h);
                }
                var centre = top + h / 2.0;
                foreach (var c in line)
                {
                    if (c is Button || c.Height >= h) continue;
                    var cc = c.Top + c.Height / 2.0;
                    var label = c is SearchBox ? "search box" : "'" + c.Text.Trim() + "'";
                    vals.Add(label + " top " + c.Top + " h " + c.Height + " centre off " + (cc - centre).ToString("+0.#;-0.#;0"));
                    if (Math.Abs(cc - centre) > 1) problems.Add(label + " is not centred (off by " + (cc - centre).ToString("0.#") + " px)");
                }
                // v12f: horizontal gap between neighbouring controls of the line
                var byX = line.OrderBy(c => c.Left).ToList();
                for (int i = 1; i < byX.Count; i++)
                {
                    var gap = byX[i].Left - byX[i - 1].Right;
                    if (gap < UiLayout.ControlGap) problems.Add("'" + Label(byX[i - 1]) + "' and '" + Label(byX[i]) + "' are " + gap + " px apart (minimum " + UiLayout.ControlGap + ")");
                }
                // v12f: vertical gap between this line and the one above
                if (li > 0)
                {
                    var above = lines[li - 1].Max(c => c.Bottom);
                    var here = line.Min(c => c.Top);
                    var vgap = here - above;
                    vals.Add("line " + (li + 1) + " is " + vgap + " px under the line above");
                    if (vgap < UiLayout.ControlGap) problems.Add("line " + (li + 1) + " is only " + vgap + " px under the line above (minimum " + UiLayout.ControlGap + ")");
                }
            }
            Console.WriteLine((problems.Count == 0 ? "ok    " : "FAIL  ") + "head row " + name + ": " + string.Join(" | ", vals)
                + (problems.Count == 0 ? "" : "\n        " + string.Join("; ", problems)));
            return problems.Count == 0 ? 0 : 1;
        }

        static string Label(Control c) { return c is SearchBox ? "search box" : (c.Text ?? "").Trim(); }

        /// <summary>
        /// v12f: every ComboBox that can be typed in (DropDown) sits inside a ComboFrame, which draws its border on all four sides outside the control
        /// (the control's own top border line is covered by its edit control). Checks the control tree only; nothing is shown.
        /// </summary>
        static int ComboBorderCheck()
        {
            var bad = 0; var n = 0;
            Action<string, Control> check = (name, root) =>
            {
                n += Combos(root).Count(cb => cb.DropDownStyle == ComboBoxStyle.DropDown);
                var probs = ComboFrame.Problems(root);
                bad += probs.Count;
                foreach (var pr in probs) Console.WriteLine("FAIL  combo border " + name + ": " + pr);
                if (probs.Count == 0) Console.WriteLine("ok    combo border " + name);
            };
            foreach (var kv in ComboDialogs())
                using (var d = kv.Value()) check(kv.Key, d);
            Console.WriteLine(n + " editable combos checked, " + bad + " without a clear border frame");
            return bad;
        }

        /// <summary>v13: the dialogs with an editable combo, built with dummy data (never shown).</summary>
        static List<KeyValuePair<string, Func<Form>>> ComboDialogs()
        {
            var names = new List<string> { "Warthog", "Warthog II" };
            var e = new BpEntry { Name = "Sample", Path = Path.Combine(Path.GetTempPath(), "bpo-combo-audit", "Sample"), RelPath = "Ships/Sample" };
            return new List<KeyValuePair<string, Func<Form>>>
            {
                new KeyValuePair<string, Func<Form>>("Mark as copies of", () => OrganizerForm.MergeDialog("Mark as copies of", "x", names, "Warthog", "Mark as copies", "Copies group (pick one or type a new name):")),
                new KeyValuePair<string, Func<Form>>("Add to family", () => OrganizerForm.MergeDialog("Add to family", "x", names, "Warthog", "Add to family")),
                new KeyValuePair<string, Func<Form>>("Merge (default texts)", () => OrganizerForm.MergeDialog("Merge into family", "x", names, "Warthog")),
                new KeyValuePair<string, Func<Form>>("Move (MoveDialog)", () => new MoveDialog(e, new List<string> { "Ships" })),
            };
        }

        /// <summary>
        /// v15: <c>bpo layout-audit</c> (no window handles, safe while someone works at the PC). Every dialog is resizable (sizable border,
        /// maximize box, a minimum size no bigger than its size) unless it is listed in DialogLayout.FixedDialogs; every grid / list / tree in
        /// every dialog and in the main window has the capped mouse wheel; a dialog with two or more tables has a splitter; and the wheel step
        /// rule holds. 0 = no problems.
        /// </summary>
        public static int LayoutAudit(AppSettings s)
        {
            var sandbox = Path.Combine(Path.GetTempPath(), "bpo-layout-audit");
            var bpDir = Path.Combine(sandbox, "Blueprints", "local", "Sample");
            Directory.CreateDirectory(bpDir);
            var keep = DialogLayout.Settings;
            var p = new Pusher(s);
            var index = new BlueprintIndex(Path.Combine(sandbox, "bpindex.json"), Path.Combine(sandbox, "Blueprints", "local"));
            var e = new BpEntry { Name = "Sample", Path = bpDir, RelPath = "Sample" };
            OrganizerForm f = null;
            Func<OrganizerForm> form = () => f ?? (f = new OrganizerForm(s));
            var cases = Cases(s, sandbox, bpDir, e, p, index, form);
            var cd = typeof(ChoiceDialog);
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var names = string.Join("\n", Enumerable.Range(1, 40).Select(i => "Ships/Blueprint " + i));
            cases.Add(new DialogCase { Name = "Kill confirm (ChoiceDialog, 40 names)", Make = () => (Form)Activator.CreateInstance(cd, flags, null, new object[] { "Kill", "Kill 40 blueprints?\n\n" + names, true, new[] { ChoiceDialog.Action("Kill", DialogResult.Yes) } }, null) });
            cases.Add(new DialogCase { Name = "Batch summary (BatchSummaryDialog)", Make = () => new BatchSummaryDialog("Kill", "Kill: 3 deleted", new List<string> { "a", "b" }) });
            cases.Add(new DialogCase { Name = "Add to family (MergeDialog)", Make = () => OrganizerForm.MergeDialog("Add to family", "x", new List<string> { "Warthog" }, "Warthog", "Add to family") });
            var bad = 0; var grids = 0; var fixedN = 0;
            Action<string> fail = m => { bad++; Console.WriteLine("FAIL  " + m); };
            Func<Control, List<Control>> tables = root => Descendants(root).Where(DialogLayout.IsWheelTarget).ToList();
            foreach (var c in cases)
            {
                Form d;
                try { d = c.Make(); }
                catch (Exception ex)
                {
                    var inner = ex; while (inner is System.Reflection.TargetInvocationException && inner.InnerException != null) inner = inner.InnerException;
                    fail(c.Name + ": could not be built: " + inner.GetType().Name + ": " + inner.Message); continue;
                }
                using (d)
                {
                    var key = DialogLayout.KeyOf(d);
                    var probs = new List<string>();
                    string why;
                    if (DialogLayout.FixedDialogs.TryGetValue(key, out why))
                    {
                        fixedN++;
                        Console.WriteLine("fixed " + c.Name + " [" + key + "]: " + why);
                    }
                    else
                    {
                        if (d.FormBorderStyle != FormBorderStyle.Sizable) probs.Add("border is " + d.FormBorderStyle + ", not Sizable");
                        if (!d.MaximizeBox) probs.Add("no maximize box");
                        DialogLayout.Prepare(d);
                        if (d.MinimumSize.IsEmpty) probs.Add("no minimum size");
                        else if (d.MinimumSize.Width > d.Width || d.MinimumSize.Height > d.Height) probs.Add("minimum size " + d.MinimumSize + " is bigger than its size " + d.Size);
                    }
                    var ts = tables(d);
                    grids += ts.Count;
                    foreach (var g in ts.Where(x => !DialogLayout.HasCappedWheel(x))) probs.Add(g.GetType().Name + " '" + (g.Name ?? "") + "' has no capped mouse wheel");
                    // panes that compete for height: tables, and read-only multi-line text boxes (output / preview areas)
                    var stacked = ts.Count(x => x is DataGridView || x is ListView) + Descendants(d).OfType<TextBox>().Count(x => x.Multiline && x.ReadOnly);
                    if (stacked >= 2 && !DialogLayout.Splits(d).Any() && !SideBySide.ContainsKey(key)) probs.Add(stacked + " tables / output boxes but no splitter between them");
                    if (d.IsHandleCreated) probs.Add("the dialog window was created (the audit must not show anything)");   // a DataGridView makes its own parked handles; no window
                    if (probs.Count == 0) Console.WriteLine("ok    " + c.Name + " [" + key + "]" + (ts.Count > 0 ? "  " + Plural.N(ts.Count, "table") : "") + (DialogLayout.Splits(d).Any() ? ", " + Plural.N(DialogLayout.Splits(d).Count(), "splitter") : ""));
                    foreach (var pr in probs) fail(c.Name + " [" + key + "]: " + pr);
                }
            }
            try
            {
                var main = form();
                var ts = tables(main);
                grids += ts.Count;
                foreach (var g in ts.Where(x => !DialogLayout.HasCappedWheel(x))) fail("main window: " + g.GetType().Name + " '" + (g.Name ?? "") + "' has no capped mouse wheel");
                Console.WriteLine("main window: " + Plural.N(ts.Count, "grid / list / tree", "grids / lists / trees") + " checked");
                main.Dispose();
            }
            catch (Exception ex) { fail("main window could not be checked: " + ex.GetType().Name + ": " + ex.Message); }
            DialogLayout.Settings = keep;
            // the wheel step: (fully visible rows - 1), at least 1, never more than the Windows setting
            var steps = new[] { new[] { 3, 3, 2 }, new[] { 1, 3, 1 }, new[] { 2, 3, 1 }, new[] { 10, 3, 3 }, new[] { 10, -1, 9 }, new[] { 0, 3, 1 }, new[] { 4, 10, 3 } };
            foreach (var st in steps)
                if (UiRules.WheelStep(st[0], st[1]) != st[2]) fail("wheel step for " + st[0] + " visible rows, Windows " + st[1] + " lines: " + UiRules.WheelStep(st[0], st[1]) + ", expected " + st[2]);
            Console.WriteLine("wheel step: 3 rows visible, Windows 3 lines -> " + UiRules.WheelStep(3, 3) + " row(s) per notch");
            Console.WriteLine(cases.Count + " dialogs checked (" + fixedN + " fixed by design), " + grids + " grids / lists / trees");
            Console.WriteLine("layout audit: " + bad + " problems");
            return bad == 0 ? 0 : 1;
        }

        /// <summary>v15: dialogs whose tables sit side by side (or one is a small field of a form), so they need no splitter.</summary>
        static readonly Dictionary<string, string> SideBySide = new Dictionary<string, string>();

        /// <summary>v13: BusyCursor.Off clears the wait cursor everywhere, also on a grid that kept it as its own Cursor (no window handles).</summary>
        public static int CursorAudit()
        {
            var bad = 0;
            using (var f = new Form())
            {
                var g = new DataGridView { Name = "grid" };
                var inner = new Panel(); var g2 = new DataGridView { Name = "nested" }; inner.Controls.Add(g2);
                f.Controls.Add(g); f.Controls.Add(inner);
                BusyCursor.On(f);
                if (!f.UseWaitCursor || g.Cursor != Cursors.WaitCursor) { bad++; Console.WriteLine("FAIL  On: the form and its grids show the wait cursor"); }
                g.Cursor = Cursors.WaitCursor; g2.Cursor = Cursors.WaitCursor;   // what a DataGridView stores when the cursor changes while UseWaitCursor is on
                f.UseWaitCursor = false;
                var before = BusyCursor.Stuck(f).Count;
                if (before != 2) { bad++; Console.WriteLine("FAIL  the stuck-grid case is not reproduced (" + before + " stuck)"); }
                BusyCursor.On(f); BusyCursor.Off(f);
                var after = BusyCursor.Stuck(f);
                if (f.UseWaitCursor || after.Count > 0) { bad++; Console.WriteLine("FAIL  Off left the wait cursor on: " + string.Join(", ", after)); }
                if (Descendants(f).Any(c => c.IsHandleCreated) || f.IsHandleCreated) { bad++; Console.WriteLine("FAIL  a window handle was created"); }
                Console.WriteLine("stuck before Off: " + before + ", after Off: " + after.Count);
            }
            Console.WriteLine(bad == 0 ? "cursor audit: 0 problems" : "cursor audit: " + bad + " problems");
            return bad == 0 ? 0 : 1;
        }

        /// <summary>
        /// v13: <c>bpo combo-audit</c>: the combo border check alone, without dialog-audit's head-row check. Builds the dialogs but never creates a
        /// window handle (checked) and never shows anything, so it is safe while someone is working at the PC. 0 = every editable combo is framed
        /// and nothing covers a frame.
        /// </summary>
        /// <summary>
        /// v13: <c>bpo update-dialog-audit</c>: the Update scripts dialog's blueprint picker and PB tab strip, built but never shown (no window
        /// handle): every blueprint selected by default, Select none blocks the update, the tabs overflow with arrow buttons, the mouse wheel
        /// moves to the previous / next tab, and an invalid edit blocks the update while a valid one does not.
        /// </summary>
        public static int UpdateDialogAudit(AppSettings s)
        {
            var bad = 0;
            Action<bool, string> chk = (ok, what) => { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) bad++; };
            var root = Path.Combine(Path.GetTempPath(), "bpo-update-dialog-audit");
            var a = new BpEntry { Name = "Alpha", Path = Path.Combine(root, "Alpha"), RelPath = "Ships/Alpha", Codes = new List<string> { "FS" } };
            var b = new BpEntry { Name = "Bravo", Path = Path.Combine(root, "Bravo"), RelPath = "Ships/Bravo", Codes = new List<string> { "FS" } };
            using (var f = new OrganizerForm(s))
            using (var d = new UpdateDialog(f, new List<BpEntry> { a, b }, (List<string>)null))
            {
                var picker = (DataGridView)typeof(UpdateDialog).GetField("_picker", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(d);
                var ok = (Button)typeof(UpdateDialog).GetField("_ok", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(d);
                chk(picker.Rows.Count == 2 && picker.Columns["tick"].HeaderText == "Select", "picker: one row per blueprint, a Select column");
                chk(picker.Rows.Cast<DataGridViewRow>().All(r => Equals(r.Cells["tick"].Value, true)) && d.Edits.IsSelected(a.Path) && d.Edits.IsSelected(b.Path), "picker: every blueprint selected by default");
                chk(ok.Enabled && ok.Text.Contains("2 blueprints"), "update button counts the selected blueprints (" + ok.Text + ")");
                d.SelectAllBlueprints(false);
                chk(!ok.Enabled, "Select none: the update is blocked");
                d.SelectAllBlueprints(true);
                chk(ok.Enabled, "Select all: the update is possible again");
                var row = new CdMergeRow { Section = "FS", Key = "Speed", Default = "10", Value = "10", Ordinal = 2 };
                d.Edits.Set(a.Path, row, "fast");
                var rc = typeof(UpdateDialog).GetMethod("RefreshCounts", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                rc.Invoke(d, null);
                chk(!ok.Enabled, "an invalid edit (a word where the default is a number) blocks the update");
                d.Edits.Select(a.Path, false); rc.Invoke(d, null);
                chk(ok.Enabled, "the invalid edit no longer blocks once its blueprint is left out");
                d.Edits.Select(a.Path, true); d.Edits.Set(a.Path, row, "12"); rc.Invoke(d, null);
                chk(ok.Enabled && d.Edits.Count(a.Path) == 1, "a valid edit does not block");
                // the grids get hidden child handles (parked, never on screen) as they are filled; the dialog window itself is never created
                chk(!d.IsHandleCreated, "the dialog window is never created (nothing shown)");
            }
            using (var t = new CdTabStrip { Width = 320 })
            {
                t.SetTabs(Enumerable.Range(1, 10).Select(i => "Programmable Block " + i + " [FS] (" + i + " filled)"), 0);
                chk(t.Overflow, "tab strip: 10 tabs in 320 px overflow (the arrow buttons show)");
                t.Wheel(-120); chk(t.SelectedIndex == 1, "tab strip: wheel down moves to the next tab");
                t.Wheel(120); chk(t.SelectedIndex == 0, "tab strip: wheel up moves to the previous tab");
                t.Wheel(120); chk(t.SelectedIndex == 0, "tab strip: wheel up on the first tab stays there");
                t.SelectedIndex = 9; chk(t.FirstVisible > 0 && t.TabRects().Any(r => r.Key == 9), "tab strip: the selected last tab is scrolled into view");
                var first = t.FirstVisible; t.ScrollBy(-1); chk(t.FirstVisible == first - 1 && t.SelectedIndex == 9, "tab strip: an arrow button scrolls the strip, the selected tab stays");
                var gaps = t.TabRects(); chk(gaps.Count < 2 || gaps[1].Value.Left - gaps[0].Value.Right == CdTabStrip.Gap, "tab strip: 8 px between tabs");
                chk(!t.IsHandleCreated, "tab strip: no window handle created");
            }
            Console.WriteLine(bad == 0 ? "update dialog audit: 0 problems" : "update dialog audit: " + bad + " problems");
            return bad == 0 ? 0 : 1;
        }

        public static int ComboAudit()
        {
            var handles = 0;
            foreach (var kv in ComboDialogs())
                using (var d = kv.Value()) if (d.IsHandleCreated || Descendants(d).Any(c => c.IsHandleCreated)) { handles++; Console.WriteLine("FAIL  " + kv.Key + ": a window handle was created while building it"); }
            var bad = ComboBorderCheck();
            Console.WriteLine(handles == 0 ? "no window handle created" : handles + " dialogs created a window handle");
            return bad == 0 && handles == 0 ? 0 : 1;
        }

        static IEnumerable<Control> Descendants(Control root)
        {
            foreach (Control c in root.Controls) { yield return c; foreach (var x in Descendants(c)) yield return x; }
        }

        static IEnumerable<ComboBox> Combos(Control root)
        {
            foreach (Control c in root.Controls)
            {
                var cb = c as ComboBox;
                if (cb != null) yield return cb;
                foreach (var x in Combos(c)) yield return x;
            }
        }

        public static IEnumerable<Button> Buttons(Control root)
        {
            foreach (Control c in root.Controls)
            {
                var b = c as Button;
                if (b != null) yield return b;
                foreach (var x in Buttons(c)) yield return x;
            }
        }

        static bool IsDismiss(Button b) { var t = b.Text ?? ""; return t == "Cancel" || t == "Close" || t.Contains("Back to library"); }

        /// <summary>Buttons inside the dialog that are not on its button row (add tag, browse, scan, select all...).</summary>
        static bool IsToolButton(Button b)
        {
            var t = b.Text ?? "";
            return t.StartsWith("+") || t.StartsWith("Browse") || t.StartsWith("Scan") || t.StartsWith("Change") || t.StartsWith("Re-check") || t.StartsWith("Pick PB") || t.StartsWith("Select all") || t.StartsWith("Select none") || t.StartsWith("Copy report") || t == "Compare" || t == "Run static test" || t == "Abort";
        }

        public static Row Check(string name, Form f, bool destructiveDefaultAllowed = false, bool displayOnly = false)
        {
            var buttons = Buttons(f).Where(b => b is Button).Distinct().ToList();
            var dismiss = buttons.Where(IsDismiss).ToList();
            var actions = buttons.Where(b => !IsDismiss(b) && !IsToolButton(b)).ToList();
            var r = new Row
            {
                Name = name,
                Title = f.Text,
                Buttons = string.Join(" | ", buttons.Select(b => b.Text)),
                OffersActions = actions.Count > 0,
                HasCancel = buttons.Any(b => b.Text == "Cancel"),
                EscIsCancel = f.CancelButton != null,
                CancelIsDefault = f.AcceptButton != null && IsDismiss(f.AcceptButton as Button),
            };
            var problems = new List<string>();
            if (dismiss.Count == 0) problems.Add("no Cancel button");
            if (f.CancelButton == null) problems.Add("Esc / ✕ are not Cancel (no CancelButton)");
            if (actions.Count > 0 && !r.HasCancel && !displayOnly) problems.Add("offers actions but no button labelled Cancel");
            if (r.CancelIsDefault && actions.Count > 0 && !destructiveDefaultAllowed) problems.Add("Cancel is the default button");
            r.Problem = problems.Count == 0 ? null : string.Join("; ", problems);
            return r;
        }

        /// <summary>Null when the dialog follows the rule, else what is wrong.</summary>
        public static string Problem(Form f) { return Check("", f).Problem; }

        /// <summary>
        /// Builds every dialog of the app (never shown) with dummy data in a sandbox folder and checks the Cancel rule.
        /// Returns 0 when all follow the rule.
        /// </summary>
        /// <summary>v15: one dialog the audits build (never shown).</summary>
        public sealed class DialogCase { public string Name; public Func<Form> Make; public bool Destructive, DisplayOnly; }

        /// <summary>v15: every dialog of the app with dummy data, shared by dialog-audit (Cancel rule) and layout-audit (resizable, wheel cap).</summary>
        static List<DialogCase> Cases(AppSettings s, string sandbox, string bpDir, BpEntry e, Pusher p, BlueprintIndex index, Func<OrganizerForm> form)
        {
            var list = new List<DialogCase>();
            void add(string name, Func<Form> make, bool destructive = false, bool displayOnly = false) { list.Add(new DialogCase { Name = name, Make = make, Destructive = destructive, DisplayOnly = displayOnly }); }
            var cd = typeof(ChoiceDialog);
            var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            add("ChoiceDialog: Yes / Cancel", () => (Form)Activator.CreateInstance(cd, flags, null, new object[] { "Snapshot and delete?", "Delete 3 blueprints?", false, new[] { ChoiceDialog.Action("Delete", DialogResult.Yes) } }, null));
            add("ChoiceDialog: destructive, Cancel is the default", () => (Form)Activator.CreateInstance(cd, flags, null, new object[] { "Snapshot and delete?", "Delete 3 blueprints?", true, new[] { ChoiceDialog.Action("Snapshot and delete", DialogResult.Yes) } }, null), true);
            add("ChoiceDialog: three choices (Replace tags?)", () => (Form)Activator.CreateInstance(cd, flags, null, new object[] { "Replace tags?", "Some PBs carry another tag.", false, new[] { ChoiceDialog.Action("Replace", DialogResult.Yes), ChoiceDialog.Action("Leave those PBs out", DialogResult.No) } }, null));
            add("Clean up first? (CleanupAdviceDialog)", () => new CleanupAdviceDialog(new CleanupAdvice { ExactGroups = 1, ExactCopies = 1, NestedBlueprints = 1 }));
            add("Tag replace (TagReplaceDialog)", () => new TagReplaceDialog("Sample", new Project(s, sandbox, new Manifest { Code = "FS" }), new List<TagConflict>()));
            add("Pick programmable blocks (PickerForm)", () => new PickerForm("Pick", "Pick the PBs", new List<PbInfo>(), "OK"));
            add("Push to all or one (AllOrOneForm)", () => new AllOrOneForm("Sample", "[FS]", 2));
            add("Blueprint chooser / Families (BlueprintChooser)", () => new BlueprintChooser(index, new List<Project>()));
            add("Families (BlueprintChooser, families mode)", () => new BlueprintChooser(index, new List<Project>(), p, null, null, true));
            add("New project (NewProjectForm)", () => new NewProjectForm(sandbox, s));
            add("Make test copy (CopyTestForm)", () => new CopyTestForm(new List<Project>(), null, "Sample", "TEST-"));
            add("Notes file (SidecarForm)", () => new SidecarForm(p, index, bpDir, new List<Project>(), null));
            add("Check / apply setup (SetupForm)", () => new SetupForm(p, bpDir, null));
            add("Merge into family (Library / Duplicates)", () => OrganizerForm.MergeDialog("Merge into family", "Put 2 selected blueprints into one family. It is saved in each blueprint's notes file, a snapshot is taken first, and Remove from family undoes it. Nothing is deleted.", new List<string> { "Sample family", "Other family" }, "Sample family"));
            add("Delete older versions: date (Families dialog)", () => BlueprintChooser.OlderThanDialog("Sample family", DateTime.Today));
            add("Missing notes files (MissingSidecarsForm)", () => new MissingSidecarsForm(p, index));
            add("Find projects (ProjectFinderDialog)", () => new ProjectFinderDialog(s));
            add("Move (MoveDialog)", () => new MoveDialog(e, new List<string> { "Ships" }));
            add("Update scripts (UpdateDialog)", () => new UpdateDialog(form(), new List<BpEntry> { e }, (List<string>)null));
            add("Tests (TestsDialog)", () => new TestsDialog(form(), e, null));
            add("Assign script (AssignScriptDialog)", () => new AssignScriptDialog(form(), e, null));
            add("Projections (ProjectionsDialog)", () => new ProjectionsDialog(form(), e));
            add("Compare (CompareDialog)", () => new CompareDialog(form(), e, null, null));
            add("Find blueprints (FindGridsDialog)", () => new FindGridsDialog(form(), new FindResult { Script = new ScriptSource { Title = "Sample", Text = "" } }));
            add("Find blueprints for all Workshop scripts (FindAllDialog)", () => new FindAllDialog(form(), new BulkFindResult()));
            add("Results (ResultsDialog, display only)", () => new ResultsDialog(new List<GridUpdateResult>()), false, true);
            add("Static test summary (StaticSummaryDialog, display only)", () => new StaticSummaryDialog(new List<StaticReport>()), false, true);
            return list;
        }

        public static int Run(AppSettings s)
        {
            var sandbox = Path.Combine(Path.GetTempPath(), "bpo-dialog-audit");
            var bpDir = Path.Combine(sandbox, "Blueprints", "local", "Sample");
            Directory.CreateDirectory(bpDir);
            var p = new Pusher(s);
            var index = new BlueprintIndex(Path.Combine(sandbox, "bpindex.json"), Path.Combine(sandbox, "Blueprints", "local"));
            var e = new BpEntry { Name = "Sample", Path = bpDir, RelPath = "Sample" };
            var rows = new List<Row>();
            OrganizerForm f = null;
            Func<OrganizerForm> form = () => f ?? (f = new OrganizerForm(s));

            void Try(string name, Func<Form> make, bool destructive = false, bool displayOnly = false)
            {
                try
                {
                    using (var d = make()) rows.Add(Check(name, d, destructive, displayOnly));
                }
                catch (Exception ex)
                {
                    var inner = ex;
                    while (inner is System.Reflection.TargetInvocationException && inner.InnerException != null) inner = inner.InnerException;
                    rows.Add(new Row { Name = name, Problem = "could not be built: " + inner.GetType().Name + ": " + inner.Message });
                }
            }

            foreach (var c in Cases(s, sandbox, bpDir, e, p, index, form)) Try(c.Name, c.Make, c.Destructive, c.DisplayOnly);

            var headBad = 0;
            try { headBad = HeadRowCheck(form()); }
            catch (Exception ex) { Console.WriteLine("FAIL  head rows could not be checked: " + ex.GetType().Name + ": " + ex.Message); headBad = 1; }

            var comboBad = 0;
            try { comboBad = ComboBorderCheck(); }
            catch (Exception ex) { Console.WriteLine("FAIL  combo borders could not be checked: " + ex.GetType().Name + ": " + ex.Message); comboBad = 1; }

            try { if (f != null) { f.Dispose(); } } catch { }

            int bad = 0;
            foreach (var r in rows)
            {
                var ok = r.Problem == null;
                if (!ok) bad++;
                Console.WriteLine((ok ? "ok    " : "FAIL  ") + r.Name + (string.IsNullOrEmpty(r.Title) ? "" : "  [" + r.Title + "]")
                    + (string.IsNullOrEmpty(r.Buttons) ? "" : "\n        buttons: " + r.Buttons)
                    + (ok ? "" : "\n        " + r.Problem));
            }
            Console.WriteLine(rows.Count + " dialogs checked, " + bad + " break the Cancel rule");
            return bad == 0 && headBad == 0 && comboBad == 0 ? 0 : 1;
        }
    }
}
