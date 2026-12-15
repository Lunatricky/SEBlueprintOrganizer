using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace SEBlueprintOrganizer
{
    /// <summary>
    /// v13: the dark tab strip of the Update scripts dialog (one tab per tagged PB). Drawn like the main window's tabs: the selected tab on
    /// Theme.Sel with an accent line, the others dim. When the tabs do not fit, two arrow buttons scroll the strip; the mouse wheel over
    /// the strip (and Left / Right) moves to the previous / next tab. Tabs are 8 px apart.
    /// </summary>
    class CdTabStrip : Control
    {
        public const int Gap = 8, ArrowW = 24, PadX = 12;
        public readonly List<string> Titles = new List<string>();
        int _sel, _first;
        public event EventHandler SelectedChanged;

        public CdTabStrip()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Height = 30; BackColor = Theme.Side; ForeColor = Theme.Txt; Font = Theme.Ui; TabStop = true;
            Margin = new Padding(0, 0, 0, 8);
        }

        public int SelectedIndex
        {
            get { return _sel; }
            set
            {
                if (Titles.Count == 0) { _sel = 0; return; }
                var v = Math.Max(0, Math.Min(Titles.Count - 1, value));
                if (v == _sel) { EnsureVisible(v); return; }
                _sel = v; EnsureVisible(v); Invalidate();
                if (SelectedChanged != null) SelectedChanged(this, EventArgs.Empty);
            }
        }

        public int FirstVisible { get { return _first; } }

        public void SetTabs(IEnumerable<string> titles, int select)
        {
            Titles.Clear(); Titles.AddRange(titles);
            _sel = Titles.Count == 0 ? 0 : Math.Max(0, Math.Min(Titles.Count - 1, select));
            _first = 0; EnsureVisible(_sel); Invalidate();
        }

        public void SetTitle(int i, string t) { if (i >= 0 && i < Titles.Count && Titles[i] != t) { Titles[i] = t; EnsureVisible(_sel); Invalidate(); } }

        int TabWidth(int i) { return TextRenderer.MeasureText(Titles[i], Font).Width + 2 * PadX; }
        int Total() { int w = 0; for (int i = 0; i < Titles.Count; i++) w += TabWidth(i) + (i > 0 ? Gap : 0); return w; }
        /// <summary>The tabs do not fit: the arrow buttons show.</summary>
        public bool Overflow { get { return Width > 0 && Total() > Width; } }
        int Avail { get { return Overflow ? Width - 2 * ArrowW - Gap : Width; } }

        bool Fits(int first, int last)
        {
            int w = 0;
            for (int i = first; i <= last; i++) w += TabWidth(i) + (i > first ? Gap : 0);
            return w <= Avail;
        }

        void EnsureVisible(int i)
        {
            if (Titles.Count == 0 || Width <= 0) return;
            if (!Overflow) { _first = 0; return; }
            if (i < _first) _first = i;
            while (_first < i && !Fits(_first, i)) _first++;
        }

        /// <summary>Mouse wheel over the strip: up = previous tab, down = next tab.</summary>
        public void Wheel(int delta) { if (Titles.Count > 0 && delta != 0) SelectedIndex = _sel + (delta > 0 ? -1 : 1); }

        /// <summary>The arrow buttons: scroll the strip by one tab (the selected tab stays).</summary>
        public void ScrollBy(int d) { if (Titles.Count == 0) return; _first = Math.Max(0, Math.Min(Titles.Count - 1, _first + d)); Invalidate(); }

        Rectangle LeftArrow { get { return new Rectangle(Width - 2 * ArrowW, 0, ArrowW, Height - 1); } }
        Rectangle RightArrow { get { return new Rectangle(Width - ArrowW, 0, ArrowW, Height - 1); } }

        /// <summary>Index and bounds of each tab that is (at least partly) visible.</summary>
        internal List<KeyValuePair<int, Rectangle>> TabRects()
        {
            var res = new List<KeyValuePair<int, Rectangle>>();
            int x = 0, limit = Avail;
            for (int i = _first; i < Titles.Count && x < limit; i++)
            {
                var w = TabWidth(i);
                res.Add(new KeyValuePair<int, Rectangle>(i, new Rectangle(x, 0, Math.Min(w, limit - x), Height - 1)));
                x += w + Gap;
            }
            return res;
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            Wheel(e.Delta);
            var h = e as HandledMouseEventArgs; if (h != null) h.Handled = true;
            base.OnMouseWheel(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            Focus();
            if (Overflow && LeftArrow.Contains(e.Location)) { ScrollBy(-1); return; }
            if (Overflow && RightArrow.Contains(e.Location)) { ScrollBy(1); return; }
            foreach (var t in TabRects()) if (t.Value.Contains(e.Location)) { SelectedIndex = t.Key; return; }
        }

        protected override bool IsInputKey(Keys k) { return k == Keys.Left || k == Keys.Right || base.IsInputKey(k); }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left) { SelectedIndex = _sel - 1; e.Handled = true; }
            else if (e.KeyCode == Keys.Right) { SelectedIndex = _sel + 1; e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); EnsureVisible(_sel); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Side);
            foreach (var t in TabRects())
            {
                var r = t.Value; var sel = t.Key == _sel;
                if (sel) using (var b = new SolidBrush(Theme.Sel)) g.FillRectangle(b, r);
                if (sel) using (var b = new SolidBrush(Theme.Acc)) g.FillRectangle(b, r.X, r.Bottom - 2, r.Width, 2);
                TextRenderer.DrawText(g, Titles[t.Key], Font, new Rectangle(r.X + PadX, r.Y, r.Width - PadX, r.Height), sel ? Theme.Txt : Theme.Dim,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            if (!Overflow) return;
            DrawArrow(g, LeftArrow, true, _first > 0);
            DrawArrow(g, RightArrow, false, _first < Titles.Count - 1);
        }

        static void DrawArrow(Graphics g, Rectangle r, bool left, bool enabled)
        {
            using (var b = new SolidBrush(Theme.Btn)) g.FillRectangle(b, r);
            using (var p = new Pen(Theme.BtnLine)) g.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);
            int cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
            var pts = left ? new[] { new Point(cx + 3, cy - 5), new Point(cx + 3, cy + 5), new Point(cx - 3, cy) } : new[] { new Point(cx - 3, cy - 5), new Point(cx - 3, cy + 5), new Point(cx + 3, cy) };
            using (var b = new SolidBrush(enabled ? Theme.Txt : Theme.Line)) g.FillPolygon(b, pts);
        }
    }
}