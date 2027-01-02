using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;
using CheckState = System.Windows.Forms.CheckState;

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
            // phase 01: the library head is layout panels; the search row keeps 8 px to Rescan library and 12 px under the head
            f.ShowTab("lib");
            f.Size = new Size(2400, 900);
            f.PerformLayout();
            CallPlaceLibrarySearch(f);
            rows++;
            bad += CheckLibraryHead(f, "library (wide)");
            f.Size = new Size(1000, 600);
            f.PerformLayout();
            CallPlaceLibrarySearch(f);
            rows++;
            bad += CheckLibraryHead(f, "library (narrow window)");
            Console.WriteLine(rows + " head rows checked, " + bad + " break the head-row rule");
            return bad;
        }

        static void CallPlaceLibrarySearch(OrganizerForm f)
        {
            var m = typeof(OrganizerForm).GetMethod("PlaceLibrarySearch", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            if (m != null) m.Invoke(f, null);
            f.PerformLayout();
        }

        static int CheckLibraryHead(OrganizerForm f, string name)
        {
            var problems = new List<string>();
            var head = Field(f, "_libHead") as Control;
            var grid = Field(f, "_grid") as Control;
            var search = Field(f, "_searchBox") as Control;
            var rescan = Field(f, "_btnRescanLibrary") as Control;
            var scriptBar = Field(f, "_scriptBar") as Control;
            if (head == null || grid == null || search == null || rescan == null) { Console.WriteLine("FAIL  head row " + name + ": library head controls not found"); return 1; }
            foreach (Control c in Descendants(head))
            {
                if (c.Left < 0 || c.Top < 0) problems.Add(c.GetType().Name + " has a negative position");
            }
            var lowest = 0;
            var getState = typeof(Control).GetMethod("GetState", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            foreach (Control c in head.Controls)
            {
                var shown = getState != null ? OwnVisible(c) : !(c == scriptBar && scriptBar != null && c.Top == 0 && head.Controls.Count > 0 && head.Controls[0].Top == 0 && c != head.Controls[0]);
                if (!shown) continue;
                if (c.Bottom > lowest) lowest = c.Bottom;
            }
            var innerGap = grid.Top - (head.Top + lowest);
            if (innerGap < UiLayout.ButtonGap) problems.Add("gap under the head is " + innerGap + " px (minimum " + UiLayout.ButtonGap + ")");
            if (head.Padding.Bottom < UiLayout.ButtonGap) problems.Add("head padding under the controls is " + head.Padding.Bottom + " px (minimum " + UiLayout.ButtonGap + ")");
            var searchMid = search.Top + search.Height / 2.0;
            var rescanMid = rescan.Top + rescan.Height / 2.0;
            if (Math.Abs(searchMid - rescanMid) > 2) problems.Add("search box and Rescan library are not on the same row");
            var hgap = rescan.Left - search.Right;
            if (hgap < UiLayout.ControlGap) problems.Add("search box and Rescan library are " + hgap + " px apart (minimum " + UiLayout.ControlGap + ")");
            var bar = scriptBar as FlowLayoutPanel;
            if (bar != null && OwnVisible(bar)) problems.AddRange(RowProblems(bar));
            Console.WriteLine((problems.Count == 0 ? "ok    " : "FAIL  ") + "head row " + name + ": gap under head " + innerGap + " px, search-rescan " + hgap + " px"
                + (problems.Count == 0 ? "" : "\n        " + string.Join("; ", problems)));
            return problems.Count == 0 ? 0 : 1;
        }

        static List<string> RowProblems(FlowLayoutPanel bar)
        {
            var problems = new List<string>();
            var lines = HeadLayout.Lines(bar);
            for (int li = 0; li < lines.Count; li++)
            {
                var line = lines[li];
                var buttons = line.Where(c => c is Button).ToList();
                if (buttons.Count == 0) continue;
                var top = buttons[0].Top; var h = buttons[0].Height;
                foreach (var b in buttons)
                {
                    if (b.Top != top) problems.Add("button '" + b.Text + "' top " + b.Top + " differs from " + top);
                    if (b.Height != h) problems.Add("button '" + b.Text + "' height " + b.Height + " differs from " + h);
                }
            }
            return problems;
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
        /// <summary>v17: a small Suggested families list for the audits (never shown).</summary>
        internal static List<ProposedFamily> SampleProposals()
        {
            Func<string, int, BpEntry> bp = (n, b) => new BpEntry { Name = n, Path = Path.Combine(Path.GetTempPath(), "bpo-audit-fam", n), RelPath = "Ships/" + n, GridSize = "Large", Blocks = b, SbcTicks = DateTime.UtcNow.Ticks - b };
            return new List<ProposedFamily>
            {
                new ProposedFamily { Key = "carrier", Name = "Carrier", Members = new List<ProposedMember> { new ProposedMember { E = bp("Carrier", 900) }, new ProposedMember { E = bp("carrier_2", 880) } } },
                new ProposedFamily { Key = "warthog", Name = "Warthog line", Existing = "Warthog line", Members = new List<ProposedMember> { new ProposedMember { E = bp("Warthog 2", 400) } } },
            };
        }

        /// <summary>v18 W: a small library for the Guided cleanup audits (never shown, nothing written).</summary>
        internal static List<BpEntry> SampleGuided()
        {
            Func<string, long, int, BpEntry> bp = (n, t, blocks) => new BpEntry
            {
                Name = n, RelPath = "Ships/" + n, Path = Path.Combine(Path.GetTempPath(), "bpo-audit-guided", n),
                SbcTicks = t, Grids = 1, Blocks = blocks, GridSize = "Large",
            };
            var wing = bp("Wing ship", 8, 500); wing.UserFamily = "SHS Oddball";
            var pike = bp("Pike", 5, 500); pike.CoreGridIds = "77";
            var pike2 = bp("Pike_2", 4, 500); pike2.CoreGridIds = "77";
            var skiff = bp("Exploration Skiff", 6, 500); skiff.CoreGridIds = "77";
            return new List<BpEntry>
            {
                bp("GAU", 4, 500), bp("GAU_2", 3, 500), bp("GAU Turret", 2, 500), bp("GAU Turret_2", 1, 500),
                pike, pike2, skiff,
                bp("Missile 1", 1, 500), bp("Missile 2", 2, 500), bp("Missile 3", 3, 500),
                bp("Oddball", 7, 500), wing,
                bp("Beluga", 10, 500), bp("Beluga_2", 11, 500), bp("Beluga_3", 12, 500), bp("Carminho Beluga", 13, 500),
                bp("Calypso", 20, 400), bp("Calypso_1", 19, 400), bp("Calypso_2", 18, 900),
            };
        }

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
            cases.Add(new DialogCase { Name = "Suggested families (SuggestedFamiliesDialog)", Make = () => new SuggestedFamiliesDialog(SampleProposals()) });   // v17
            cases.Add(new DialogCase { Name = "Family rules (FamilyRulesDialog)", Make = () => new FamilyRulesDialog(new List<BpEntry>(), new List<string>(), FamilyRules.Defaults()) });   // v17 C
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

        /// <summary>
        /// v16: <c>bpo projection-head-audit</c> (no window handles, nothing shown). On the Projections tab, Select all / Select none change the text
        /// (and so the width) of the "Clear nested projections (n)" button. Whatever the count, that button keeps the same top and height as
        /// Select all / Select none (the head-row rule), also when the count goes up and down again.
        /// </summary>
        public static int ProjectionHeadAudit(AppSettings s)
        {
            var bad = 0;
            Action<bool, string> chk = (ok, what) => { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) bad++; };
            using (var f = new OrganizerForm(s))
            {
                f.Size = new Size(1500, 900);
                f.ShowTab("proj");
                f.PerformLayout();
                var bar = HeadBarOf(f, "proj");
                var clean = Field(f, "_projClean") as Button;
                if (bar == null || clean == null) { Console.WriteLine("FAIL  projection head: button row or Clear button not found"); return 1; }
                var none = bar.Controls.OfType<Button>().FirstOrDefault(b => b.AccessibleName == "Select none");
                var all = bar.Controls.OfType<Button>().FirstOrDefault(b => b.AccessibleName == "Select all shown");
                if (none == null || all == null) { Console.WriteLine("FAIL  projection head: Select all / Select none not found"); return 1; }
                var ticked = (HashSet<string>)Field(f, "_projTicked");
                var update = f.GetType().GetMethod("UpdateProjButton", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                Func<string, bool> aligned = (when) =>
                {
                    var ok = clean.Top == none.Top && clean.Top == all.Top && clean.Height == none.Height && clean.Height == all.Height && HeadLayout.Lines(bar).Count == 1;
                    Console.WriteLine((ok ? "ok    " : "FAIL  ") + when + ": '" + clean.Text + "' top " + clean.Top + " h " + clean.Height + " | Select all top " + all.Top + " h " + all.Height + " | Select none top " + none.Top + " h " + none.Height + " | lines " + HeadLayout.Lines(bar).Count);
                    return ok;
                };
                // v16: a layout is stable: a second layout pass of the row moves nothing (the Layout event comes before the layout engine runs, so an
                // alignment pass that reads the positions of the layout before leaves a stale extra top margin behind until something lays out again)
                Func<string> snap = () => string.Join(" | ", bar.Controls.Cast<Control>().Where(c => c.Visible || c is Button).Select(c => Label(c) + " top " + c.Top + " mt " + c.Margin.Top + " h " + c.Height));
                bar.PerformLayout();   // the row is laid out for real (a form that is not shown only lays it out when asked)
                var s1 = snap(); bar.PerformLayout(); var s2 = snap(); bar.PerformLayout(); var s3 = snap();
                chk(s1 == s2 && s2 == s3, "the row layout is stable: a second and third layout move nothing" + (s1 == s3 ? "" : "\n        first : " + s1 + "\n        second: " + s2 + "\n        third : " + s3));
                chk(aligned("0 selected"), "Clear button aligned with Select all / Select none at 0 selected");
                foreach (var n in new[] { 110, 3, 1234, 0, 110 })
                {
                    ticked.Clear();
                    for (var i = 0; i < n; i++) ticked.Add("bp" + i);
                    update.Invoke(f, null);      // what Select all / Select none do after they change the selection
                    bar.PerformLayout(); f.PerformLayout();
                    chk(aligned(n + " selected"), "Clear button aligned after the count changed to " + n);
                }
                // sweep: the same after a count change at many window widths (a row at the edge of wrapping), one line or wrapped
                var sweepBad = 0; var tried = 0;
                for (var wdt = 700; wdt <= 1800; wdt += 20)
                {
                    f.Size = new Size(wdt, 900);
                    foreach (var n in new[] { 0, 110, 5, 110, 0 })
                    {
                        ticked.Clear();
                        for (var i = 0; i < n; i++) ticked.Add("bp" + i);
                        update.Invoke(f, null);
                        bar.PerformLayout(); f.PerformLayout();
                        tried++;
                        var lines = HeadLayout.Lines(bar);
                        var okRow = true;
                        foreach (var line in lines)
                        {
                            var bs = line.OfType<Button>().ToList();
                            if (bs.Count > 0 && bs.Any(b => b.Top != bs[0].Top || b.Height != bs[0].Height)) okRow = false;
                        }
                        if (!okRow) { sweepBad++; if (sweepBad <= 6) Console.WriteLine("FAIL  width " + wdt + ", " + n + " selected: " + string.Join(" | ", bar.Controls.Cast<Control>().Where(c => c.Visible || true).Select(c => Label(c) + " top " + c.Top + " mt " + c.Margin.Top + " h " + c.Height))); }
                    }
                }
                chk(sweepBad == 0, "buttons of every line share one top at " + tried + " width / count combinations (" + sweepBad + " differ)");
                // v16: a row that wrapped for a moment (the window got narrow, or the Clear button grew by a few characters at the edge of a line)
                // and is one line again must not keep the extra top margin of a wrapped line: the Layout event comes before the layout engine
                // runs, so a single alignment pass reads the positions of the layout before.
                f.Size = new Size(1500, 900);
                ticked.Clear(); update.Invoke(f, null); bar.MaximumSize = Size.Empty; bar.PerformLayout(); f.PerformLayout();
                var fullW = bar.Width;
                var wrapBad = 0; var sawWrap = false;
                foreach (var cut in new[] { 4, 20, 60, 150, 300 })
                {
                    ticked.Clear(); update.Invoke(f, null);
                    bar.MaximumSize = new Size(fullW - cut, 0);     // too narrow for one line: the last control(s) wrap
                    bar.PerformLayout(); f.PerformLayout();
                    if (HeadLayout.Lines(bar).Count > 1) sawWrap = true;
                    bar.MaximumSize = Size.Empty;                   // wide again
                    for (var i = 0; i < 110; i++) ticked.Add("bp" + i);
                    update.Invoke(f, null);                         // the count changes: the Clear button gets wider
                    bar.PerformLayout(); f.PerformLayout();
                    if (!aligned("after a wrap (cut " + cut + " px), 110 selected")) wrapBad++;
                }
                chk(sawWrap, "the narrow row did wrap (the test reaches the wrapped state)");
                chk(wrapBad == 0, "Clear button aligned again once the row is back to one line (" + wrapBad + " of 5 stayed lower)");
                chk(!f.IsHandleCreated, "no window handle created");
            }
            Console.WriteLine(bad == 0 ? "projection head audit: 0 problems" : "projection head audit: " + bad + " problems");
            return bad == 0 ? 0 : 1;
        }

        /// <summary>
        /// v16: <c>bpo popup-audit</c> (no window handles, nothing shown). The popup rule: when the owner is minimized, a dialog is centred on the
        /// owner's restore position (clamped to the screen's working area), not in the screen corner. Checked for the real dialogs of the app, a
        /// restore position that reaches off the screen, an owner that is not minimized, and the taskbar-flash decision.
        /// </summary>
        public static int PopupAudit()
        {
            var bad = 0;
            Action<bool, string> chk = (ok, what) => { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) bad++; };
            var work = Screen.PrimaryScreen.WorkingArea;
            var wantOwner = new Rectangle(work.X + work.Width / 4, work.Y + 73, Math.Min(1360, work.Width / 2), Math.Min(840, work.Height * 3 / 4));
            using (var owner = new Form { StartPosition = FormStartPosition.Manual, Bounds = wantOwner })
            {
                owner.WindowState = FormWindowState.Minimized;
                chk(owner.RestoreBounds == wantOwner, "a minimized owner reports its normal position (" + owner.RestoreBounds + ")");
                var dialogs = new List<KeyValuePair<string, Func<Form>>>
                {
                    new KeyValuePair<string, Func<Form>>("batch summary (Clear nested projections)", () => new BatchSummaryDialog("Clear nested projections", "Clear nested projections: 92 cleared", new List<string>())),
                    new KeyValuePair<string, Func<Form>>("Add to family dialog", () => OrganizerForm.MergeDialog("Add to family", "x", new List<string> { "Warthog" }, "Warthog", "Add to family")),
                    new KeyValuePair<string, Func<Form>>("Suggested families dialog", () => new SuggestedFamiliesDialog(SampleProposals())),
                    new KeyValuePair<string, Func<Form>>("Family rules dialog", () => new FamilyRulesDialog(new List<BpEntry>(), new List<string>(), FamilyRules.Defaults())),
                    new KeyValuePair<string, Func<Form>>("Guided cleanup dialog", () => new GuidedCleanupDialog(SampleGuided())),
                };
                foreach (var kv in dialogs)
                {
                    Form d = null;
                    try { d = kv.Value(); }
                    catch (Exception ex) { Console.WriteLine("note  " + kv.Key + " not built here (" + ex.GetType().Name + "); skipped"); continue; }
                    using (d)
                    {
                        d.Owner = owner;
                        var did = DialogLayout.CenterOverMinimizedOwner(d);
                        int ex, ey; UiRules.CenterOver(wantOwner.X, wantOwner.Y, wantOwner.Width, wantOwner.Height, d.Width, d.Height, work.X, work.Y, work.Width, work.Height, out ex, out ey);
                        chk(did && d.Location == new Point(ex, ey) && wantOwner.Contains(new Rectangle(d.Location, d.Size)) && d.Location != Point.Empty,
                            kv.Key + ": owner minimized -> centred on the owner's restore position (" + d.Location + ", owner " + wantOwner + ")");
                        d.Owner = null;
                    }
                }
                // a restore position that reaches off the screen: the dialog is pulled inside the working area
                owner.Bounds = new Rectangle(work.Right - 300, work.Bottom - 200, 1360, 840);
                using (var d = new BatchSummaryDialog("Clear nested projections", "Clear nested projections: 92 cleared", new List<string>()))
                {
                    d.Owner = owner;
                    var did = DialogLayout.CenterOverMinimizedOwner(d);
                    chk(did && work.Contains(new Rectangle(d.Location, d.Size)), "owner partly off the screen: the dialog stays inside the working area (" + d.Location + ")");
                    d.Owner = null;
                }
                owner.Bounds = wantOwner;
                owner.WindowState = FormWindowState.Normal;
                using (var d = new BatchSummaryDialog("Clear nested projections", "x", new List<string>()))
                {
                    d.Owner = owner;
                    var at = d.Location;
                    chk(!DialogLayout.CenterOverMinimizedOwner(d) && d.Location == at, "owner not minimized: nothing is moved (WinForms centres on the owner)");
                    d.Owner = null;
                }
                using (var d = new BatchSummaryDialog("Clear nested projections", "x", new List<string>()))
                    chk(!DialogLayout.CenterOverMinimizedOwner(d), "no owner: nothing is moved");
            }
            // the placement is in the shared base, so every popup gets it; the flash decision is a pure rule
            chk(UiRules.ShouldFlash(true, true, UiRules.LongJobMs) && UiRules.ShouldFlash(false, false, UiRules.LongJobMs + 1)
                && !UiRules.ShouldFlash(true, true, UiRules.LongJobMs - 1) && !UiRules.ShouldFlash(false, true, 600000),
                "taskbar flash: only a long job that ends minimized or in the background");
            using (var f = new Form()) chk(!TaskbarFlash.Needed(f, 600000), "taskbar flash: a window without a handle is never flashed");
            Console.WriteLine(bad == 0 ? "popup audit: 0 problems" : "popup audit: " + bad + " problems");
            return bad == 0 ? 0 : 1;
        }

        /// <summary>v13: BusyCursor.Off clears the wait cursor everywhere, also on a grid that kept it as its own Cursor (no window handles).</summary>
        public static int CursorAudit(AppSettings s)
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
            // v16: a tab panel that is switched out of the main window is not walked by BusyCursor.Off; ResetBusyCursors clears it too
            using (var f = new OrganizerForm(s))
            {
                f.ShowTab("proj");
                var grid = (DataGridView)Field(f, "_projGrid");
                var projPanel = (Control)Field(f, "_projPanel");
                var busyField = typeof(OrganizerForm).GetField("_busy", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                busyField.SetValue(f, 1);              // a job is running (Bg counts it)
                BusyCursor.On(f);
                grid.Cursor = Cursors.WaitCursor;      // what the table keeps when the mouse moves over it during the job
                f.ShowTab("lib");                      // the Projections panel leaves the window while the job runs
                busyField.SetValue(f, 0);              // the job ends
                BusyCursor.Off(f);                     // what the old completion did: only the controls that are in the window
                var stuck = BusyCursor.Stuck(projPanel).Count + (projPanel.UseWaitCursor ? 1 : 0) + (grid.UseWaitCursor ? 1 : 0);   // the flag stays on the switched-out panel and its table
                if (stuck == 0) { bad++; Console.WriteLine("FAIL  the switched-out tab case is not reproduced (nothing stuck after Off)"); }
                f.ResetBusyCursors();
                var left = BusyCursor.Stuck(projPanel).Count + (projPanel.UseWaitCursor ? 1 : 0) + (grid.UseWaitCursor ? 1 : 0);
                if (left > 0 || grid.Cursor == Cursors.WaitCursor) { bad++; Console.WriteLine("FAIL  the switched-out Projections tab still shows the wait cursor after ResetBusyCursors"); }
                if (f.IsHandleCreated) { bad++; Console.WriteLine("FAIL  a window handle was created"); }
                Console.WriteLine("switched-out tab: stuck after Off " + stuck + ", after ResetBusyCursors " + left);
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
            add("Guided cleanup (GuidedCleanupDialog)", () => new GuidedCleanupDialog(SampleGuided()));   // v18 W
            add("Review recipe (RecipeReviewDialog)", () => RecipeReviewDialog.ForAudit());
            return list;
        }

        /// <summary>v18 W: Guided cleanup follows the dialog rules. Nothing is shown and nothing is written.</summary>
        static int GuidedCleanupAudit(OrganizerForm f)
        {
            var bad = 0;
            Action<string> fail = m => { bad++; Console.WriteLine("FAIL  guided " + m); };
            try
            {
                var button = Descendants(f).OfType<Button>().FirstOrDefault(b => b.AccessibleName == "Guided cleanup");
                if (button == null) fail("the main window has no Guided cleanup button");
                else if ((button.Text ?? "").IndexOf("tick", StringComparison.OrdinalIgnoreCase) >= 0) fail("the Guided cleanup button says tick");
                else
                {
                    var tabs = Field(f, "_tabButtons") as System.Collections.IDictionary;
                    var library = tabs == null ? null : tabs["lib"] as Button;
                    var duplicates = tabs == null ? null : tabs["dup"] as Button;
                    var projections = tabs == null ? null : tabs["proj"] as Button;
                    var history = tabs == null ? null : tabs["hist"] as Button;
                    var publish = tabs == null ? null : tabs["work"] as Button;
                    if (library != null && button.Parent == library.Parent) fail("Guided cleanup is still a nav item");
                    if (library == null || duplicates == null || projections == null || history == null || publish == null
                        || library.Parent == null
                        || library.Parent.Controls.IndexOf(library) != 0
                        || library.Parent.Controls.IndexOf(duplicates) != 1
                        || library.Parent.Controls.IndexOf(projections) != 2
                        || library.Parent.Controls.IndexOf(history) != 3
                        || library.Parent.Controls.IndexOf(publish) != 4)
                        fail("the nav items are not Library, Duplicates, Projections, History, Publish");
                    var toolsBody = Field(f, "_toolsBody") as Control;
                    if (toolsBody == null || !Descendants(toolsBody).Contains(button)) fail("Guided cleanup is not in the Tools group");
                }
                bool tools = false;
                if (f.MainMenuStrip != null)
                {
                    foreach (ToolStripItem top in f.MainMenuStrip.Items)
                    {
                        var drop = top as ToolStripMenuItem;
                        if (drop == null) continue;
                        foreach (ToolStripItem item in drop.DropDownItems)
                            if (item.Text != null && item.Text.IndexOf("Guided cleanup", StringComparison.Ordinal) >= 0) tools = true;
                    }
                }
                if (!tools) fail("Tools has no Guided cleanup item");

                using (var d = new GuidedCleanupDialog(SampleGuided()))
                {
                    if (!(d is QuietForm)) fail("does not derive from QuietForm");
                    if (d.FormBorderStyle != FormBorderStyle.Sizable || !d.MaximizeBox || d.MinimizeBox) fail("not resizable with a maximize box and no minimize box");
                    if (d.IsHandleCreated) fail("building it created the window");
                    FlowLayoutPanel head = null;
                    foreach (Control c in d.Controls)
                    {
                        var panel = c as FlowLayoutPanel;
                        if (panel != null && panel.Dock == DockStyle.Top) head = panel;
                    }
                    if (head == null || head.Padding.Bottom < UiLayout.ButtonGap) fail("the head gap is under " + UiLayout.ButtonGap + " px");
                    var grid = Field(d, "_g") as DataGridView;
                    if (grid == null) fail("no grid");
                    else
                    {
                        if (!DialogLayout.HasCappedWheel(grid)) fail("the grid has no capped mouse wheel");
                        var note = grid.Columns.Cast<DataGridViewColumn>().FirstOrDefault(c => c.Name == "note");
                        if (note == null || note.DefaultCellStyle.WrapMode != DataGridViewTriState.True) fail("notes do not wrap");
                        if (grid.AutoSizeRowsMode != DataGridViewAutoSizeRowsMode.DisplayedCellsExceptHeaders) fail("a wrapped note does not grow the row");
                        var sel = grid.Columns.Cast<DataGridViewColumn>().FirstOrDefault(c => c.Name == "sel");
                        if (sel == null || sel.HeaderText != "Select") fail("the select column is missing");
                        foreach (DataGridViewColumn c in grid.Columns)
                            if (HasTick(c.Name) || HasTick(c.HeaderText)) fail("a column says tick (" + c.HeaderText + ")");
                    }
                    if (HasTick(d.Text)) fail("the title says tick");
                    foreach (var b in Buttons(d)) if (HasTick(b.Text) || HasTick(b.AccessibleName)) fail("a button says tick (" + b.Text + ")");
                    if (!Buttons(d).Any(b => b.Text == "Cancel")) fail("step 1 has no Cancel");
                    if (!Buttons(d).Any(b => b.Text == "Start" || b.Text == "Resume")) fail("step 1 has no Start or Resume");
                    var step1 = d.AcceptButton as Button;
                    if (step1 != null && step1.Text == "Cancel") fail("step 1 uses Cancel as the default");
                    var menu = grid == null ? null : grid.ContextMenuStrip;
                    if (menu == null) fail("no right-click menu");
                    else
                    {
                        var text = "";
                        foreach (ToolStripItem it in menu.Items)
                        {
                            text += " | " + it.Text;
                            if (HasTick(it.Text)) fail("a menu item says tick (" + it.Text + ")");
                        }
                        if (text.IndexOf("Make separate family", StringComparison.Ordinal) < 0) fail("the menu is missing Make separate family");
                        if (text.IndexOf("Move to family", StringComparison.Ordinal) < 0) fail("the menu is missing Move to family");
                        if (text.IndexOf("Rename family", StringComparison.Ordinal) < 0) fail("the menu is missing Rename family");
                    }

                    d.ShowStep(2);
                    if (d.IsHandleCreated) fail("showing step 2 created the window");
                    bool seriesOff = false, newestOn = false;
                    if (grid != null)
                    {
                        foreach (DataGridViewRow row in grid.Rows)
                        {
                            var noteText = Convert.ToString(row.Cells["note"].Value ?? "");
                            if (HasTick(noteText)) fail("a note says tick");
                            var on = CellSelected(row.Cells["sel"].Value);
                            if (noteText.IndexOf("check before you select it", StringComparison.OrdinalIgnoreCase) >= 0 && !on) seriesOff = true;
                            if (noteText.IndexOf("newest", StringComparison.OrdinalIgnoreCase) >= 0 && on) newestOn = true;
                        }
                    }
                    if (!seriesOff) fail("step 2 has no unselected numbered series");
                    if (!newestOn) fail("step 2 has no selected newest row");

                    d.ShowStep(4);
                    if (d.IsHandleCreated) fail("showing step 4 created the window");
                    if (grid == null || !grid.Columns.Contains("family") || !grid.Columns["family"].Visible) fail("step 4 hides the family column");
                    bool leave = false;
                    if (grid != null)
                    {
                        foreach (DataGridViewRow row in grid.Rows)
                        {
                            var cell = row.Cells["family"] as DataGridViewComboBoxCell;
                            if (cell == null || cell.Items.Count == 0) continue;
                            if (Convert.ToString(cell.Items[cell.Items.Count - 1]) == GuidedCleanup.LeaveAloneLabel) leave = true;
                            else fail("a family list does not end with " + GuidedCleanup.LeaveAloneLabel);
                        }
                    }
                    if (!leave) fail("step 4 has no family list");
                    bool oddball = false, turret = false;
                    if (grid != null)
                    {
                        foreach (DataGridViewRow row in grid.Rows)
                        {
                            var hit = row.Tag as GuidedHit;
                            if (hit == null || !hit.Header || hit.Block == null) continue;
                            var name = hit.Block.Name ?? "";
                            var note = Convert.ToString(row.Cells["note"].Value ?? "");
                            if (name == "Oddball")
                            {
                                oddball = true;
                                if (note.IndexOf("offered to join", StringComparison.OrdinalIgnoreCase) < 0 || note.IndexOf("SHS Oddball", StringComparison.Ordinal) < 0)
                                    fail("Oddball header note does not name the family (" + note + ")");
                                if (!CellSelected(row.Cells["sel"].Value))
                                    fail("Oddball header box does not match its selected row (" + row.Cells["sel"].Value + ")");
                            }
                            if (name == "GAU Turret")
                            {
                                turret = true;
                                if (string.IsNullOrWhiteSpace(note)) fail("GAU Turret header has no note");
                                var box = row.Cells["sel"].Value;
                                if (!(box is CheckState) || (CheckState)box != CheckState.Indeterminate)
                                    fail("GAU Turret header box is not mixed (" + (box == null ? "null" : box.ToString()) + ")");
                            }
                        }
                    }
                    if (!oddball) fail("step 4 has no Oddball header");
                    if (!turret) fail("step 4 has no GAU Turret header");

                    d.ShowStep(3);
                    if (d.IsHandleCreated) fail("showing step 3 created the window");
                    var killDefault = d.AcceptButton as Button;
                    if (killDefault == null || killDefault.Text != "Cancel") fail("duplicates do not default to Cancel");
                }
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner is System.Reflection.TargetInvocationException && inner.InnerException != null) inner = inner.InnerException;
                fail(inner.GetType().Name + ": " + inner.Message);
            }
            Console.WriteLine("guided cleanup: " + bad + " problems");
            return bad == 0 ? 0 : 1;
        }

        static bool HasTick(string text) { return text != null && text.IndexOf("tick", StringComparison.OrdinalIgnoreCase) >= 0; }

        static bool CellSelected(object value)
        {
            if (value is bool) return (bool)value;
            return value is CheckState && (CheckState)value == CheckState.Checked;
        }

        /// <summary>v18 M: the Duplicates tab has Kill all older copies in this family, on the button and on the menu. Nothing is killed.</summary>
        static int V18SurfaceCheck(OrganizerForm f)
        {
            var bad = 0;
            Action<string> fail = m => { bad++; Console.WriteLine("FAIL  v18 " + m); };
            try
            {
                f.ShowTab("dup");
                f.PerformLayout();
                var kill = Descendants(f).OfType<Button>().FirstOrDefault(b => b.AccessibleName == "Kill all older copies in this family");
                if (kill == null) fail("Duplicates is missing the button Kill all older copies in this family");
                else if ((kill.Text ?? "").IndexOf("tick", StringComparison.OrdinalIgnoreCase) >= 0) fail("the family kill button says tick");
                var grid = Field(f, "_dupGrid") as DataGridView;
                if (grid == null || grid.ContextMenuStrip == null) fail("Duplicates grid has no menu");
                else
                {
                    var why = grid.Columns.Cast<DataGridViewColumn>().FirstOrDefault(c => c.Name == "why");
                    if (why == null || why.DefaultCellStyle.WrapMode != DataGridViewTriState.True) fail("the Why column does not wrap");
                    else if (why.MinimumWidth < 200) fail("the Why column is too narrow to read");
                    var longNote = "possible duplicates  ·  box: select the older copies  ·  Kill all older copies in this family keeps the newest and the most complete";
                    int grown = OrganizerForm.WhyRowHeight(longNote, grid.Font, 220, grid.RowTemplate.Height);
                    if (grown <= grid.RowTemplate.Height) fail("a wrapped Why does not grow the row");
                    f.FitDupWhyRows(true);
                    foreach (DataGridViewRow row in grid.Rows)
                    {
                        var text = Convert.ToString(row.Cells["why"].Value ?? "");
                        if (text.IndexOf("keeps the newest and the most complete", StringComparison.Ordinal) < 0) continue;
                        int need = OrganizerForm.WhyRowHeight(text, grid.Font, why.Width, grid.RowTemplate.Height);
                        if (row.Height < need) fail("a Why row is shorter than its note (" + row.Height + " < " + need + ", column " + why.Width + ")");
                    }
                    ToolStripItem found = null;
                    foreach (ToolStripItem it in grid.ContextMenuStrip.Items)
                    {
                        if (it.Text != null && it.Text.IndexOf("Kill all older copies in this family", StringComparison.Ordinal) >= 0) found = it;
                        if (it.Text != null && it.Text.IndexOf("tick", StringComparison.OrdinalIgnoreCase) >= 0) fail("a Duplicates menu item says tick: " + it.Text);
                    }
                    if (found == null) fail("the Duplicates menu is missing Kill all older copies in this family");
                }
                using (var sugg = new SuggestedFamiliesDialog(SampleProposals()))
                {
                    DataGridView sg = null;
                    foreach (var g in Descendants(sugg).OfType<DataGridView>()) if (g.ContextMenuStrip != null) sg = g;
                    if (sg == null) fail("Suggested families has no menu");
                    else
                    {
                        var text = "";
                        foreach (ToolStripItem it in sg.ContextMenuStrip.Items)
                        {
                            text += " | " + it.Text;
                            if (it.Text != null && it.Text.IndexOf("tick", StringComparison.OrdinalIgnoreCase) >= 0) fail("a Suggested families menu item says tick: " + it.Text);
                        }
                        if (text.IndexOf("Make separate family", StringComparison.Ordinal) < 0) fail("Suggested families menu is missing Make separate family");
                        if (text.IndexOf("Move to family", StringComparison.Ordinal) < 0) fail("Suggested families menu is missing Move to family");
                        if (text.IndexOf("Rename family", StringComparison.Ordinal) < 0) fail("Suggested families menu is missing Rename family");
                    }
                }
            }
            catch (Exception ex) { fail(ex.GetType().Name + ": " + ex.Message); }
            Console.WriteLine("v18 suggestion menu: Make separate family, Move to family, Rename family");
            Console.WriteLine("v18 suggestions and duplicates: " + bad + " problems");
            return bad;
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

            var v18Bad = 0;
            try { v18Bad = V18SurfaceCheck(form()); }
            catch (Exception ex) { Console.WriteLine("FAIL  v18 surface could not be checked: " + ex.GetType().Name + ": " + ex.Message); v18Bad = 1; }

            var guidedBad = 0;
            try { guidedBad = GuidedCleanupAudit(form()); }
            catch (Exception ex) { Console.WriteLine("FAIL  guided cleanup could not be checked: " + ex.GetType().Name + ": " + ex.Message); guidedBad = 1; }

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
            return bad == 0 && headBad == 0 && comboBad == 0 && v18Bad == 0 && guidedBad == 0 ? 0 : 1;
        }
    }
}
