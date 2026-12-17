using System;
using System.Drawing;
using System.Collections.Generic;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>
    /// v10: the one place that decides the space under a head (title, notes, button row) that sits above a table. Every tab and every
    /// dialog with a button row over a grid calls <see cref="Head"/> or <see cref="FitHead"/>; none sets its own height.
    /// The rule (see <see cref="UiLayout"/>): <see cref="Gap"/> px free between the bottom of the buttons and the top of the table.
    /// </summary>
    static class HeadLayout
    {
        public const int Gap = UiLayout.ButtonGap;

        /// <summary>
        /// A top-docked flow panel (children stacked top to bottom): it sizes itself to its content plus <see cref="Gap"/> below.
        /// Call it after the last child is added. The last child's own bottom margin is dropped so the gap is exactly <see cref="Gap"/>.
        /// </summary>
        public static void Head(FlowLayoutPanel head)
        {
            head.AutoSize = true;
            head.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            head.Padding = new Padding(head.Padding.Left, head.Padding.Top, head.Padding.Right, Gap);
            AlignRows(head);   // v12c: buttons in a head row share top and height; shorter controls are centred
            if (head.Controls.Count > 0)
            {
                var last = head.Controls[head.Controls.Count - 1];
                last.Margin = new Padding(last.Margin.Left, last.Margin.Top, last.Margin.Right, 0);
            }
        }

        /// <summary>A top-docked panel whose children are placed by hand: its height becomes the lowest visible child plus <see cref="Gap"/>.</summary>
        public static void FitHead(Control head)
        {
            var bottom = 0;
            foreach (Control c in head.Controls)
            {
                if (!c.Visible) continue;
                var h = c.AutoSize ? c.GetPreferredSize(Size.Empty).Height : c.Height;
                if (c.Top + h > bottom) bottom = c.Top + h;
            }
            head.Height = UiLayout.HeadHeight(bottom);
            AlignRows(head);   // v12c
        }

        static readonly HashSet<FlowLayoutPanel> _hooked = new HashSet<FlowLayoutPanel>();
        static readonly HashSet<FlowLayoutPanel> _aligning = new HashSet<FlowLayoutPanel>();

        /// <summary>
        /// v12c: controls in a head row. Every button in a left-to-right / right-to-left row shares the same top and height (the top of the
        /// row); shorter controls in that row (the search box, filter labels, combo boxes, check boxes) are vertically centred on the
        /// buttons. Applied to every button row inside a head, and again whenever the row lays out (filter labels come and go).
        /// </summary>
        public static void AlignRows(Control head)
        {
            foreach (Control c in head.Controls)
            {
                var flp = c as FlowLayoutPanel;
                if (flp != null && flp.FlowDirection != FlowDirection.TopDown && flp.FlowDirection != FlowDirection.BottomUp && HasButton(flp))
                {
                    if (_hooked.Add(flp)) flp.Layout += (o, e) => AlignRow(flp);
                    AlignRow(flp);
                }
                AlignRows(c);
            }
        }

        static bool HasButton(Control p)
        {
            foreach (Control c in p.Controls) if (c is Button) return true;
            return false;
        }

        /// <summary>The control's own Visible setting (Control.Visible is also false while the window is not shown).</summary>
        static bool OwnVisible(Control c)
        {
            var m = typeof(Control).GetMethod("GetState", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            return m == null || (bool)m.Invoke(c, new object[] { 2 });
        }

        /// <summary>Aligns one button row (see <see cref="AlignRows"/>).</summary>
        public static void AlignRow(FlowLayoutPanel row)
        {
            if (!_aligning.Add(row)) return;
            try
            {
                // v16: the row's Layout event comes BEFORE the layout engine runs, so one pass reads the positions of the layout before (a button
                // that wrapped for a moment kept the 8 px top margin of a wrapped line until something laid the row out again: the Clear nested
                // projections button sat lower than Select all / Select none after its count changed). So: lay out, read the fresh positions,
                // align, and repeat until a pass changes nothing (at most 4), with a last layout when the final pass still changed something.
                var changed = true;
                // (Control.PerformLayout does nothing while the row is already inside its Layout event, so the layout engine is called directly.)
var parentNeedsLayout = false;
                for (var pass = 0; pass < 4 && changed; pass++) { parentNeedsLayout |= row.LayoutEngine.Layout(row, new LayoutEventArgs(row, "Margin")); changed = AlignPass(row); }
                if (changed) parentNeedsLayout |= row.LayoutEngine.Layout(row, new LayoutEventArgs(row, "Margin"));
                row.PerformLayout();
                // an AutoSize row that grew or shrank (a line wrapped) tells its parent, as the engine would after the Layout event
                if (parentNeedsLayout && row.Parent != null) row.Parent.PerformLayout(row, "Bounds");
            }
            finally { _aligning.Remove(row); }
        }

        /// <summary>One alignment pass over the positions as they are now; true when a margin or a minimum size changed (the row then needs a layout).</summary>
        static bool AlignPass(FlowLayoutPanel row)
        {
            {
                var buttons = new List<Button>();
                foreach (Control c in row.Controls) { var b = c as Button; if (b != null && OwnVisible(b)) buttons.Add(b); }
                if (buttons.Count == 0) return false;
                var h = 0;
                foreach (var b in buttons) h = Math.Max(h, b.Height);
                var changed = false;
                foreach (var b in buttons)
                    if (b.Height < h) { b.MinimumSize = new Size(b.MinimumSize.Width, h); changed = true; }   // keeps AutoSize width (button texts change)

                // v12f: neighbouring controls keep ControlGap px between them (horizontal); a wrapped line keeps ControlGap px under the line above
                var rtl = row.FlowDirection == FlowDirection.RightToLeft;
                var lines = Lines(row);
                for (int li = 0; li < lines.Count; li++)
                {
                    var line = lines[li];
                    var lineH = 0;
                    foreach (var c in line) lineH = Math.Max(lineH, c.Height);
                    for (int i = 0; i < line.Count; i++)
                    {
                        var c = line[i];
                        var m = c.Margin;
                        // horizontal: the gap is the right margin of the left neighbour plus the left margin of the right one; put it all on the trailing side
                        int lead, trail;
                        if (rtl) { lead = i == 0 ? m.Right : UiLayout.ControlGap; trail = m.Left; }
                        else { lead = i == 0 ? m.Left : UiLayout.ControlGap; trail = i == line.Count - 1 ? m.Right : 0; }
                        var top = li == 0 ? 0 : UiLayout.ControlGap;
                        if (c.Height < lineH) top += (lineH - c.Height) / 2;   // v12c: shorter controls are vertically centred on the buttons
                        var nm = rtl ? new Padding(trail, top, lead, m.Bottom) : new Padding(lead, top, trail, m.Bottom);
                        if (nm != m) { c.Margin = nm; changed = true; }
                    }
                }
                return changed;
            }
        }

        /// <summary>
        /// The visible controls of a left-to-right / right-to-left flow row, split into its lines (a wrapped row has several), in flow order.
        /// A control starts a new line when it is laid out below the line before it.
        /// </summary>
        public static List<List<Control>> Lines(FlowLayoutPanel row)
        {
            var lines = new List<List<Control>>();
            List<Control> cur = null; var curBottom = 0;
            foreach (Control c in row.Controls)
            {
                if (!OwnVisible(c)) continue;
                // the top of the control without its margin tells which line it is on
                var top = c.Top - c.Margin.Top;
                if (cur == null || top >= curBottom - 1)
                {
                    cur = new List<Control>(); lines.Add(cur); curBottom = 0;
                }
                cur.Add(c);
                curBottom = Math.Max(curBottom, c.Bottom + c.Margin.Bottom);
            }
            return lines;
        }

        /// <summary>The free space between a button row and the control below it, in px (negative = they overlap). Used by the checks.</summary>
        public static int GapBelow(Control bar, Control below)
        {
            var b = bar.Parent == null ? bar.Bottom : bar.Parent.RectangleToScreen(bar.Bounds).Bottom;
            var t = below.Parent == null ? below.Top : below.Parent.RectangleToScreen(below.Bounds).Top;
            return UiLayout.GapBetween(b, t);
        }
    }
}
