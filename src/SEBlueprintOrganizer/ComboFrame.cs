using System;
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

        const int WM_NCCALCSIZE = 0x83, WM_NCPAINT = 0x85;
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
            }
            return frame;
        }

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
