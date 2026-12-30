using System.Collections.Generic;
using System.Windows.Forms;

namespace SEBlueprintOrganizer
{
    /// <summary>
    /// v13: the one way to show and clear the wait cursor. Why: a DataGridView remembers the cursor it had when the cursor last changed and puts it
    /// back on the next mouse move (column-resize hover etc.). If the form's UseWaitCursor was on at that moment, the grid stores the wait cursor as
    /// its own Cursor, and clearing UseWaitCursor afterwards leaves the grid showing the busy cursor for good, although nothing is loading
    /// (the Update scripts dialog after its preview, the Library / History grids after a background job). Off() clears UseWaitCursor, puts every
    /// grid that kept the wait cursor back to the default one and resets Cursor.Current.
    /// </summary>
    static class BusyCursor
    {
        public static void On(Control c)
        {
            if (c == null || c.IsDisposed) return;
            c.UseWaitCursor = true;
            Cursor.Current = Cursors.WaitCursor;
        }

        public static void Off(Control c)
        {
            if (c == null || c.IsDisposed) return;
            c.UseWaitCursor = false;
            if (c.Cursor == Cursors.WaitCursor) c.Cursor = Cursors.Default;
            ResetKept(c);
            Cursor.Current = Cursors.Default;
        }

        /// <summary>
        /// v16: puts the default cursor back on every control under <paramref name="root"/> that kept the wait cursor, also when <paramref name="root"/>
        /// is not part of a window right now (a tab panel that is switched out of the main window is not walked by <see cref="Off"/>: it would show
        /// the busy cursor for good when the tab is shown again).
        /// </summary>
        public static void Reset(Control root)
        {
            if (root == null || root.IsDisposed) return;
            // UseWaitCursor is set on each control (the setter passes it to the children that exist at that moment), so a panel that was in the window
            // when the job started and was switched out before it ended still has the flag on: its table shows the busy cursor when the tab comes back
            if (root.UseWaitCursor) root.UseWaitCursor = false;
            if (root.Cursor == Cursors.WaitCursor) root.Cursor = Cursors.Default;
            ResetKept(root);
        }

        static void ResetKept(Control p)
        {
            foreach (Control k in p.Controls)
            {
                if (!k.UseWaitCursor && k.Cursor == Cursors.WaitCursor) k.Cursor = Cursors.Default;   // (Reset clears a child's own flag too, below)
                ResetKept(k);
            }
        }

        /// <summary>Controls under root that still show the wait cursor although root's UseWaitCursor is off (empty = none stuck).</summary>
        public static List<string> Stuck(Control root)
        {
            var res = new List<string>();
            if (root.UseWaitCursor) return res;
            Walk(root, res);
            return res;
        }

        static void Walk(Control p, List<string> res)
        {
            foreach (Control k in p.Controls)
            {
                if (k.Cursor == Cursors.WaitCursor && p.Cursor != Cursors.WaitCursor) res.Add(k.GetType().Name + (string.IsNullOrEmpty(k.Name) ? "" : " " + k.Name));
                Walk(k, res);
            }
        }
    }
}