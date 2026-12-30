using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace SEBlueprintOrganizer
{
    /// <summary>
    /// v12f: a 1 px border around a ComboBox, drawn by a panel around it instead of by the ComboBox itself.
    /// Why: a FlatStyle.Flat ComboBox that can be typed in (DropDown) has an edit control inside it that starts at its top edge, so the top
    /// line of its own border is covered (no visible top border); and when its list drops down it repaints, which flickers.
    /// The panel draws the border in its own non-client area, outside the ComboBox, so nothing inside can cover it and the ComboBox's
    /// repaints do not touch it. The ComboBox's own (flat) border is pushed 1 px outside the panel and clipped away, so there is no double border.
    /// Use <see cref="Wrap"/> once, when the ComboBox is created.
    /// </summary>
    sealed class ComboFrame : Panel
    {
        public readonly ComboBox Combo;
        public Color BorderColor = Theme.BtnLine;

        const int WM_NCCALCSIZE = 0x83, WM_NCPAINT = 0x85, WM_PRINT = 0x317, PRF_NONCLIENT = 0x4;
        const int WS_CLIPCHILDREN = 0x02000000;

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")] static extern IntPtr GetWindowDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);

        ComboFrame(ComboBox combo)
        {
            Combo = combo;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
            BackColor = combo.BackColor;
            TabStop = false;
            Margin = combo.Margin;
            combo.Margin = Padding.Empty;
            // the ComboBox is 1 px larger than the inside of the frame on every side: its own border falls outside and is clipped
            combo.Dock = DockStyle.None;
            combo.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            Controls.Add(combo);
            Size = new Size(combo.Width + 2, combo.Height + 2);
            Place();
            SizeChanged += (o, e) => Place();
            combo.SizeChanged += (o, e) => { if (combo.Height + 2 != Height && !combo.DroppedDown) Height = combo.Height + 2; };
        }

        void Place()
        {
            Combo.SetBounds(-1, -1, Math.Max(1, ClientSize.Width + 2), Math.Max(1, ClientSize.Height + 2));
        }

        /// <summary>Puts <paramref name="combo"/> inside a frame at the same place in its parent. Returns the frame (add that to the parent).</summary>
        public static ComboFrame Wrap(ComboBox combo)
        {
            var parent = combo.Parent;
            var index = parent == null ? -1 : parent.Controls.GetChildIndex(combo);
            var bounds = combo.Bounds;
            var dock = combo.Dock;
            var anchor = combo.Anchor;
            var frame = new ComboFrame(combo);
            if (parent != null)
            {
                parent.Controls.Remove(combo);
                frame.Dock = dock;
                if (dock == DockStyle.None)
                {
                    frame.Anchor = anchor;
                    frame.Bounds = new Rectangle(bounds.X - 1, bounds.Y - 1, bounds.Width + 2, bounds.Height + 2);
                }
                parent.Controls.Add(frame);
                if (index >= 0) parent.Controls.SetChildIndex(frame, index);
                // v13: in a parent with absolute positions a sibling added earlier sits in front of the frame; one that reaches into the frame's
                // 1 px border (a label above the combo is 23 px tall by default) paints over the top line and repaints over it when the list drops
                // down (flicker). The frame goes to the front; flow / table layouts never overlap, and their order is their layout, so they keep it.
                if (dock == DockStyle.None && !(parent is FlowLayoutPanel) && !(parent is TableLayoutPanel)) frame.BringToFront();
            }
            return frame;
        }

        /// <summary>
        /// v13: what is wrong with the editable combos under <paramref name="root"/>: one that can be typed in (DropDown) without a frame, or a frame
        /// with a visible sibling in front of it that overlaps it (that sibling paints over the border). Reads the control tree only: no window handle
        /// is created and nothing is shown.
        /// </summary>
        public static List<string> Problems(Control root)
        {
            var res = new List<string>();
            Walk(root, res);
            return res;
        }

        static void Walk(Control parent, List<string> res)
        {
            foreach (Control c in parent.Controls)
            {
                var cb = c as ComboBox;
                if (cb != null && cb.DropDownStyle == ComboBoxStyle.DropDown && !(cb.Parent is ComboFrame))
                    res.Add("editable combo '" + ComboName(cb) + "' has no ComboFrame (its top border can be covered and flickers)");
                var fr = c as ComboFrame;
                if (fr != null && fr.Dock == DockStyle.None && !(parent is FlowLayoutPanel) && !(parent is TableLayoutPanel))
                {
                    var mine = parent.Controls.GetChildIndex(fr);
                    foreach (Control s in parent.Controls)
                    {
                        if (ReferenceEquals(s, fr) || !s.Visible || parent.Controls.GetChildIndex(s) > mine) continue;   // lower index = in front
                        if (s.Bounds.IntersectsWith(fr.Bounds))
                            res.Add("'" + (string.IsNullOrEmpty(s.Text) ? s.GetType().Name : s.Text) + "' (" + s.Bounds + ") is in front of the frame of combo '" + ComboName(fr.Combo) + "' (" + fr.Bounds + ") and covers its border");
                    }
                }
                if (!(c is ComboBox)) Walk(c, res);
            }
        }

        // not Name: that hid Control.Name (CS0108)
        static string ComboName(ComboBox cb) { return !string.IsNullOrEmpty(cb.AccessibleName) ? cb.AccessibleName : !string.IsNullOrEmpty(cb.Name) ? cb.Name : "(unnamed)"; }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.Style |= WS_CLIPCHILDREN;   // the ComboBox never paints over the frame's border
                return cp;
            }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_NCCALCSIZE && m.WParam != IntPtr.Zero)
            {
                base.WndProc(ref m);
                var r = (RECT)Marshal.PtrToStructure(m.LParam, typeof(RECT));
                r.Left += 1; r.Top += 1; r.Right -= 1; r.Bottom -= 1;   // 1 px non-client border on every side
                Marshal.StructureToPtr(r, m.LParam, false);
                return;
            }
            base.WndProc(ref m);
            if (m.Msg == WM_NCPAINT) PaintBorder();
            // v13: printed captures (DrawToBitmap, the GUI-shot pass) get the border too; Windows only prints the standard non-client area
            if (m.Msg == WM_PRINT && m.WParam != IntPtr.Zero && (m.LParam.ToInt64() & PRF_NONCLIENT) != 0)
                using (var g = Graphics.FromHdc(m.WParam))
                using (var p = new Pen(BorderColor))
                    g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
        }

        void PaintBorder()
        {
            var dc = GetWindowDC(Handle);
            if (dc == IntPtr.Zero) return;
            try
            {
                using (var g = Graphics.FromHdc(dc))
                using (var p = new Pen(BorderColor))
                    g.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            }
            finally { ReleaseDC(Handle, dc); }
        }
    }
}
