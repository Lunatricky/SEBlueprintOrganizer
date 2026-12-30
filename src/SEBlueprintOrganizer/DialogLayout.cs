using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>
    /// v15 UI rules, applied once for every window (QuietForm calls in here):
    /// <list type="bullet">
    /// <item>Mouse wheel: every grid / list / tree scrolls at most (fully visible rows - 1) per notch, at least 1, never more than the Windows
    /// setting, so no row is ever skipped (UiRules.WheelStep). Hooked on every such control added anywhere under a QuietForm.</item>
    /// <item>Dialogs are resizable (sizable border, maximize box, a minimum size), their tables dock or anchor so they follow the window,
    /// stacked tables get a dark draggable splitter (Split), and each dialog type's size, maximized state and splitter positions are
    /// remembered in settings.json (data\) and restored clamped to the screen. The few dialogs that stay fixed are listed in FixedDialogs.</item>
    /// </list>
    /// </summary>
    static class DialogLayout
    {
        /// <summary>Where sizes are remembered (the app's settings; set by the main window). Null = nothing is remembered (CLI, audits).</summary>
        public static AppSettings Settings;

        /// <summary>Dialogs that keep a fixed border, with the reason (checked by <c>bpo layout-audit</c>).</summary>
        public static readonly Dictionary<string, string> FixedDialogs = new Dictionary<string, string>
        {
            { "AllOrOneForm", "a two-line question and three buttons: there is nothing that could use more room" },
            { "OlderThanDialog", "one date picker and two buttons: there is nothing that could use more room" },
            { "CleanupAdviceDialog", "a short fixed message and three buttons (message-box style): there is nothing that could use more room" },
        };

        /// <summary>Resizable dialogs whose size follows their text each time; their size is not remembered (only the user's drag of this one window counts).</summary>
        public static readonly HashSet<string> ContentSized = new HashSet<string> { "ChoiceDialog", "BatchSummaryDialog" };

        public static string KeyOf(Form f) { return string.IsNullOrEmpty(f.Name) ? f.GetType().Name : f.Name; }

        /// <summary>Main windows keep their own layout (no remembered dialog size, no auto anchors); they still get the wheel cap.</summary>
        public static bool IsMainWindow(Form f) { return f is OrganizerForm || f is MainForm; }

        // ---- mouse wheel ----

        static readonly ConditionalWeakTable<Control, int[]> Capped = new ConditionalWeakTable<Control, int[]>();

        public static bool IsWheelTarget(Control c) { return c is DataGridView || c is ListBox || c is ListView || c is TreeView; }

        public static bool HasCappedWheel(Control c) { int[] a; return Capped.TryGetValue(c, out a); }

        /// <summary>Caps the mouse wheel of a grid / list / tree (once; any other control is left alone).</summary>
        public static void CapWheel(Control c)
        {
            if (c == null || !IsWheelTarget(c) || HasCappedWheel(c)) return;
            Capped.Add(c, new int[1]);
            c.MouseWheel += OnWheel;
        }

        /// <summary>Caps every grid / list / tree under <paramref name="root"/> now and whenever one is added later (no window handle needed).</summary>
        public static void Track(Control root)
        {
            if (root == null) return;
            CapWheel(root);
            root.ControlAdded -= OnControlAdded;
            root.ControlAdded += OnControlAdded;
            foreach (Control c in root.Controls) Track(c);
        }

        static void OnControlAdded(object sender, ControlEventArgs e) { Track(e.Control); }

        static void OnWheel(object sender, MouseEventArgs e)
        {
            var c = (Control)sender;
            int[] acc;
            if (!Capped.TryGetValue(c, out acc)) return;
            acc[0] += e.Delta;
            var notches = acc[0] / 120;   // 120 = one notch; high-resolution wheels send smaller steps that add up
            acc[0] -= notches * 120;
            var handled = notches == 0 ? CanScroll(c) : Scroll(c, -notches, SystemInformation.MouseWheelScrollLines);
            var h = e as HandledMouseEventArgs;
            if (handled && h != null) h.Handled = true;
        }

        static bool CanScroll(Control c)
        {
            var g = c as DataGridView; if (g != null) return g.Rows.Count > 0;
            var lb = c as ListBox; if (lb != null) return lb.Items.Count > 0;
            var lv = c as ListView; if (lv != null) return lv.View == View.Details && lv.Items.Count > 0;
            var tv = c as TreeView; return tv != null && tv.Nodes.Count > 0;
        }

        /// <summary>Fully visible rows of a grid / list / tree (from its size when it has no window yet).</summary>
        public static int VisibleFullRows(Control c)
        {
            var g = c as DataGridView;
            if (g != null)
            {
                if (g.IsHandleCreated && g.Visible) { var n = g.DisplayedRowCount(false); if (n > 0) return n; }
                var h = g.ClientSize.Height - (g.ColumnHeadersVisible ? g.ColumnHeadersHeight : 0);
                return Math.Max(0, h / Math.Max(1, g.RowTemplate.Height));
            }
            var lb = c as ListBox;
            if (lb != null) return Math.Max(0, lb.ClientSize.Height / Math.Max(1, lb.ItemHeight));
            var lv = c as ListView;
            if (lv != null)
            {
                int rowH = lv.Font.Height + 4, top = 0;
                if (lv.IsHandleCreated && lv.Items.Count > 0)
                {
                    var ti = lv.TopItem ?? lv.Items[0];
                    var r = lv.GetItemRect(ti.Index); rowH = Math.Max(1, r.Height); top = Math.Max(0, r.Top);
                }
                return Math.Max(0, (lv.ClientSize.Height - top) / rowH);
            }
            var tv = c as TreeView;
            if (tv != null) return tv.IsHandleCreated ? tv.VisibleCount : Math.Max(0, tv.ClientSize.Height / Math.Max(1, tv.ItemHeight));
            return 0;
        }

        /// <summary>Scrolls by <paramref name="notches"/> (positive = down) with the capped step. False when the control has nothing to scroll.</summary>
        public static bool Scroll(Control c, int notches, int windowsLines)
        {
            var full = VisibleFullRows(c);
            var g = c as DataGridView;
            if (g != null)
            {
                if (g.Rows.Count == 0) return false;
                var all = g.Rows.GetRowCount(DataGridViewElementStates.Visible) == g.Rows.Count;
                var vis = all ? null : Enumerable.Range(0, g.Rows.Count).Where(i => g.Rows[i].Visible).ToList();
                var count = all ? g.Rows.Count : vis.Count;
                if (count == 0) return false;
                var first = Math.Max(0, g.FirstDisplayedScrollingRowIndex);
                var pos = all ? first : Math.Max(0, vis.IndexOf(first));
                var np = UiRules.WheelTarget(pos, notches, full, count, windowsLines);
                if (np != pos) { try { g.FirstDisplayedScrollingRowIndex = all ? np : vis[np]; } catch (InvalidOperationException) { } catch (ArgumentOutOfRangeException) { } }
                return true;
            }
            var lb = c as ListBox;
            if (lb != null)
            {
                if (lb.Items.Count == 0) return false;
                var np = UiRules.WheelTarget(lb.TopIndex, notches, full, lb.Items.Count, windowsLines);
                if (np != lb.TopIndex) lb.TopIndex = np;
                return true;
            }
            var lv = c as ListView;
            if (lv != null)
            {
                if (lv.View != View.Details || lv.Items.Count == 0) return false;   // icon views keep the native wheel
                var top = lv.TopItem == null ? 0 : lv.TopItem.Index;
                var np = UiRules.WheelTarget(top, notches, full, lv.Items.Count, windowsLines);
                if (np != top) { try { lv.TopItem = lv.Items[np]; } catch (InvalidOperationException) { } }
                return true;
            }
            var tv = c as TreeView;
            if (tv != null)
            {
                var nodes = new List<TreeNode>();
                for (var n = tv.Nodes.Count > 0 ? tv.Nodes[0] : null; n != null; n = n.NextVisibleNode) nodes.Add(n);
                if (nodes.Count == 0) return false;
                var top = tv.TopNode == null ? 0 : Math.Max(0, nodes.IndexOf(tv.TopNode));
                var np = UiRules.WheelTarget(top, notches, full, nodes.Count, windowsLines);
                if (np != top) tv.TopNode = nodes[np];
                return true;
            }
            return false;
        }

        // ---- resizable dialogs ----

        /// <summary>Sizable border and a maximize box. No minimize box: a minimized modal dialog leaves the app blocked with no taskbar button.</summary>
        public static void Resizable(Form f)
        {
            f.FormBorderStyle = FormBorderStyle.Sizable; f.MaximizeBox = true; f.MinimizeBox = false;
        }

        /// <summary>A fixed border; only for the dialogs in FixedDialogs.</summary>
        public static void Fixed(Form f)
        {
            f.FormBorderStyle = FormBorderStyle.FixedDialog; f.MaximizeBox = false; f.MinimizeBox = false;
        }

        public static bool IsResizable(Form f) { return f.FormBorderStyle == FormBorderStyle.Sizable && f.MaximizeBox; }

        /// <summary>
        /// Before a dialog is shown (also run by the audit, without a window): a minimum size when it has none (its built size, at most
        /// 640 x 420), and controls placed at absolute positions that reach the right edge are anchored to it, so they widen with the window.
        /// </summary>
        public static void Prepare(Form f)
        {
            if (IsMainWindow(f) || !IsResizable(f)) return;
            if (f.MinimumSize.IsEmpty) f.MinimumSize = new Size(Math.Min(f.Width, 640), Math.Min(f.Height, 420));
            AnchorRight(f);
        }

        static void AnchorRight(Control parent)
        {
            if (parent is FlowLayoutPanel || parent is TableLayoutPanel || parent is SplitContainer || parent is ComboFrame || parent is DataGridView) return;
            var w = parent.ClientSize.Width;
            foreach (Control c in parent.Controls)
            {
                if (c.Dock == DockStyle.None && c.Anchor == (AnchorStyles.Top | AnchorStyles.Left) && w > 0 && c.Right >= w - 48 && c.Left < w / 2)
                    c.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
                if (c is Panel && !(c is FlowLayoutPanel) && !(c is TableLayoutPanel) && !(c is SplitterPanel) && c.Dock != DockStyle.None) AnchorRight(c);
            }
        }

        /// <summary>Restores the remembered size (clamped to the screen) and maximized state; called before the dialog is centred and shown.</summary>
        public static void Restore(Form f)
        {
            if (IsMainWindow(f) || !IsResizable(f)) return;
            var p = ContentSized.Contains(KeyOf(f)) ? null : UiRules.FindPlace(Settings, KeyOf(f));
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            int w = p != null ? p.Width : f.Width, h = p != null ? p.Height : f.Height;
            UiRules.ClampSize(ref w, ref h, f.MinimumSize.Width, f.MinimumSize.Height, area.Width, area.Height);
            if (w != f.Width || h != f.Height) f.Size = new Size(w, h);
            ApplySplits(f, p);
            if (p != null && p.Maximized) f.WindowState = FormWindowState.Maximized;
        }

        /// <summary>
        /// v16: a dialog's owner (the Form passed to ShowDialog / Show, or the window's native owner), null for a window without one.
        /// </summary>
        public static Form OwnerOf(Form f)
        {
            if (f.Owner != null) return f.Owner;
            if (!f.IsHandleCreated) return null;
            var h = GetWindow(f.Handle, 4);   // GW_OWNER
            return h == IntPtr.Zero ? null : Control.FromHandle(h) as Form;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

        /// <summary>
        /// v16 rule for every popup (QuietForm calls it): when the owner is minimized, the dialog is centred on the owner's normal (restore) position,
        /// clamped to that screen's working area. WinForms centres on the owner's current rectangle, and a minimized window sits at about
        /// (-32000, -32000), which put the dialog in the corner of the screen. False = nothing to do (owner normal / maximized, no owner).
        /// </summary>
        public static bool CenterOverMinimizedOwner(Form f) { return CenterOverMinimizedOwner(f, OwnerOf(f)); }

        public static bool CenterOverMinimizedOwner(Form f, Form owner)
        {
            if (owner == null || owner.IsDisposed || owner.WindowState != FormWindowState.Minimized || f.WindowState != FormWindowState.Normal) return false;
            var rb = owner.RestoreBounds;
            var area = Screen.FromRectangle(rb).WorkingArea;
            int x, y;
            UiRules.CenterOver(rb.X, rb.Y, rb.Width, rb.Height, f.Width, f.Height, area.X, area.Y, area.Width, area.Height, out x, out y);
            if (x != f.Left || y != f.Top) f.Location = new Point(x, y);
            return true;
        }

        /// <summary>After the dialog is placed: keeps it on the screen (the title bar always reachable).</summary>
        public static void KeepOnScreen(Form f)
        {
            if (IsMainWindow(f) || f.WindowState != FormWindowState.Normal || f.StartPosition == FormStartPosition.Manual) return;   // Manual: the caller placed it (tests park windows off-screen)
            var area = Screen.FromControl(f).WorkingArea;
            int x = Math.Max(area.Left, Math.Min(f.Left, area.Right - f.Width)), y = Math.Max(area.Top, Math.Min(f.Top, area.Bottom - f.Height));
            if (x != f.Left || y != f.Top) f.Location = new Point(x, y);
        }

        /// <summary>Remembers the dialog type's size, maximized state and splitters, and saves settings.json (failures are logged, never shown).</summary>
        public static void Remember(Form f)
        {
            if (Settings == null || IsMainWindow(f) || !IsResizable(f) || ContentSized.Contains(KeyOf(f))) return;
            var b = f.WindowState == FormWindowState.Normal ? f.Bounds : f.RestoreBounds;
            if (b.Width <= 0 || b.Height <= 0) return;
            var p = new DialogPlace { Key = KeyOf(f), Width = b.Width, Height = b.Height, Maximized = f.WindowState == FormWindowState.Maximized };
            foreach (var s in Splits(f))
            {
                if (p.Splits == null) p.Splits = new List<SplitPlace>();
                p.Splits.Add(new SplitPlace { Name = s.Name, Permille = UiRules.Permille(s.SplitterDistance, s.Orientation == Orientation.Horizontal ? s.Height : s.Width, s.SplitterWidth) });
            }
            UiRules.Remember(Settings, p);
            try { Settings.Save(); } catch (Exception ex) { Log.Warn("Could not save settings.json (dialog size): " + ex.Message); }
        }

        /// <summary>v15: a long text in a dialog: the label wraps to the area's width and the area scrolls when the text is taller.</summary>
        public static Panel TextArea(Label lbl)
        {
            var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, BackColor = Theme.Bg };
            lbl.Location = new Point(18, 16);
            scroll.Controls.Add(lbl);
            scroll.Resize += (o, e) => { var w = Math.Max(120, scroll.ClientSize.Width - 36); if (lbl.MaximumSize.Width != w) lbl.MaximumSize = new Size(w, 0); };
            return scroll;
        }

        /// <summary>v15: in a top-down flow, wrapping notes and editable combo frames take the flow's width when the window is resized.</summary>
        public static void StretchFlow(FlowLayoutPanel flow)
        {
            flow.Resize += (o, e) =>
            {
                var w = flow.ClientSize.Width - flow.Padding.Horizontal;
                if (w < 120) return;
                foreach (Control c in flow.Controls)
                {
                    var inner = w - c.Margin.Horizontal;
                    if (c is ComboFrame) c.Width = inner;
                    else { var l = c as Label; if (l != null && l.AutoSize && l.MaximumSize.Width > 0) l.MaximumSize = new Size(inner, 0); }
                }
            };
        }

        /// <summary>A content-sized dialog's client height, at most 70 % of the screen (the rest scrolls).</summary>
        public static int TextHeight(int wanted) { return Math.Min(wanted, Screen.PrimaryScreen.WorkingArea.Height * 7 / 10); }

        // ---- splitters ----

        public static IEnumerable<DarkSplit> Splits(Control root)
        {
            foreach (Control c in root.Controls)
            {
                var s = c as DarkSplit;
                if (s != null) yield return s;
                foreach (var x in Splits(c)) yield return x;
            }
        }

        /// <summary>
        /// Two stacked panes with a dark 8 px splitter the user drags (the gap between them). <paramref name="permille"/> = the first pane's default
        /// share; a remembered position wins. Both panes keep their share when the window is resized.
        /// </summary>
        public static DarkSplit Split(string name, Control first, Control second, int permille, int min1 = 60, int min2 = 60, Orientation orientation = Orientation.Horizontal)
        {
            var s = new DarkSplit(name, permille, min1, min2) { Orientation = orientation };
            first.Dock = DockStyle.Fill; second.Dock = DockStyle.Fill;
            s.Panel1.Controls.Add(first); s.Panel2.Controls.Add(second);
            return s;
        }

        /// <summary>Puts every splitter at its remembered (else default) share of the current size.</summary>
        public static void ApplySplits(Form f, DialogPlace p)
        {
            var list = Splits(f).ToList();
            if (list.Count == 0) return;
            f.PerformLayout();
            foreach (var s in list)   // outer splitters first (pre-order), so the inner ones see their final size
            {
                if (s.Parent != null) s.Parent.PerformLayout();
                var saved = p == null ? null : p.Split(s.Name);
                s.SetShare(saved ?? s.DefaultPermille);
            }
        }
    }

    /// <summary>v15: a SplitContainer in the dark theme: an 8 px gap with a small grip, never takes the focus (no dotted focus box after a drag).</summary>
    sealed class DarkSplit : SplitContainer
    {
        public readonly int DefaultPermille, Min1, Min2;

        public DarkSplit(string name, int permille, int min1, int min2)
        {
            Name = name; AccessibleName = name; DefaultPermille = permille; Min1 = min1; Min2 = min2;
            SetStyle(ControlStyles.Selectable, false);
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true);
            TabStop = false;
            Dock = DockStyle.Fill; BackColor = Theme.Bg; Panel1.BackColor = Theme.Bg; Panel2.BackColor = Theme.Bg;
            Size = new Size(1200, 1200);   // room for the minimum sizes before the real size is known
            SplitterWidth = 8; FixedPanel = FixedPanel.None;
            Panel1MinSize = min1; Panel2MinSize = min2;
            SplitterMoved += (o, e) => Invalidate();
        }

        public int Length { get { return Orientation == Orientation.Horizontal ? Height : Width; } }

        public void SetShare(int permille)
        {
            var len = Length;
            if (len <= SplitterWidth + 2) return;
            var d = UiRules.SplitDistance(permille, len, SplitterWidth, Panel1MinSize, Panel2MinSize);
            try { if (d != SplitterDistance) SplitterDistance = d; } catch (ArgumentException) { } catch (InvalidOperationException) { }
        }

        public int Share { get { return UiRules.Permille(SplitterDistance, Length, SplitterWidth); } }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.Bg);
            var r = SplitterRectangle;
            using (var b = new SolidBrush(Theme.BtnLine))
            {
                if (Orientation == Orientation.Horizontal) e.Graphics.FillRectangle(b, r.Left + r.Width / 2 - 20, r.Top + r.Height / 2 - 1, 40, 2);
                else e.Graphics.FillRectangle(b, r.Left + r.Width / 2 - 1, r.Top + r.Height / 2 - 20, 2, 40);
            }
        }
    }
}
