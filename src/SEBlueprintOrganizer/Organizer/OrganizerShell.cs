using System;
using System.Drawing;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>Phase 01: three-pane shell, left navigation, collapsible Tools / Folders / Scripts, collapsed details placeholder.</summary>
    partial class OrganizerForm
    {
        Panel _leftPane, _middle, _rightPane;
        SplitContainer _leftSplit, _rightSplit, _sectionSplit;
        Panel _toolsSection, _foldersSection, _scriptsSection, _toolsBody, _foldersBody, _scriptsBody;
        Label _toolsHead, _foldersHead, _scriptsHead;
        Panel _folderPanel, _scriptsPanel;
        bool _toolsOpen = true, _foldersOpen = true, _scriptsOpen = true;
        const int LeftDefault = 300, LeftMin = 240, NavItemH = 31, SectionHeadH = 24;

        /// <summary>The middle pane holds the current page. ShowTab, ShowDetail and CloseDetail swap pages here so the left pane stays put.</summary>
        void ShowPage(Control page)
        {
            if (_middle == null) return;
            _middle.SuspendLayout();
            _middle.Controls.Clear();
            if (page != null) _middle.Controls.Add(page);
            _middle.ResumeLayout();
        }

        void BuildShell()
        {
            _leftPane = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Side, Padding = new Padding(8, 8, 8, 8) };
            _middle = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Bg };
            _rightPane = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Panel, Padding = new Padding(16) };
            var placeholder = new Label
            {
                Text = "Details", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
                ForeColor = Theme.Dim, Font = Theme.Ui, AccessibleName = "Details placeholder",
            };
            _rightPane.Controls.Add(placeholder);

            BuildLeftNav();
            BuildToolsSection();
            BuildFoldersSection();
            BuildScriptsSection();

            _toolsSection.Dock = DockStyle.Top;
            _sectionSplit = new SplitContainer
            {
                Dock = DockStyle.Fill, Orientation = Orientation.Horizontal, SplitterWidth = 6,
                BackColor = Theme.Side, Size = new Size(280, 600), Panel1MinSize = 40, Panel2MinSize = 40,
            };
            _sectionSplit.Panel1.BackColor = Theme.Side;
            _sectionSplit.Panel2.BackColor = Theme.Side;
            _sectionSplit.Panel1.Controls.Add(_foldersSection);
            _sectionSplit.Panel2.Controls.Add(_scriptsSection);

            _leftPane.Controls.Add(_sectionSplit);
            _leftPane.Controls.Add(_toolsSection);
            _leftPane.Controls.Add(_tabs);

            _rightSplit = new SplitContainer
            {
                Dock = DockStyle.Fill, Orientation = Orientation.Vertical, SplitterWidth = 6,
                BackColor = Theme.Bg, Size = new Size(1000, 800), Panel1MinSize = 200, Panel2MinSize = 0,
            };
            _rightSplit.Panel1.Controls.Add(_middle);
            _rightSplit.Panel2.Controls.Add(_rightPane);
            _rightSplit.Panel2Collapsed = true;   // D-R2: phase 01 keeps the details pane collapsed

            _leftSplit = new SplitContainer
            {
                Dock = DockStyle.Fill, Orientation = Orientation.Vertical, SplitterWidth = 6,
                BackColor = Theme.Bg, Size = new Size(1360, 800), Panel1MinSize = LeftMin, Panel2MinSize = 200,
            };
            _leftSplit.Panel1.BackColor = Theme.Side;
            _leftSplit.Panel1.Controls.Add(_leftPane);
            _leftSplit.Panel2.Controls.Add(_rightSplit);

            _content.Controls.Add(_leftSplit);
            Load += (o, e) => ApplyShellSplitters();
            Resize += (o, e) => { if (IsHandleCreated) ApplyShellSplitters(); };
            _leftPane.ClientSizeChanged += (o, e) => LayoutLeftSections();
        }

        bool _shellSized;
        void ApplyShellSplitters()
        {
            try
            {
                if (_leftSplit != null && _leftSplit.Width > LeftMin + 220)
                {
                    if (!_shellSized)
                    {
                        var d = Math.Min(LeftDefault, _leftSplit.Width - 220);
                        if (d >= LeftMin) _leftSplit.SplitterDistance = d;
                        _shellSized = true;
                    }
                    else if (_leftSplit.SplitterDistance < LeftMin)
                        _leftSplit.SplitterDistance = LeftMin;
                }
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            LayoutLeftSections();
        }

        void BuildLeftNav()
        {
            _tabs = new FlowLayoutPanel
            {
                Dock = DockStyle.Top, Height = 5 * NavItemH + 4, WrapContents = false,
                FlowDirection = FlowDirection.TopDown, BackColor = Theme.Side, Padding = new Padding(0, 0, 0, 4),
            };
            foreach (var t in new[] { "lib|Library|\u25A6", "dup|Duplicates|\u2750", "proj|Projections|\u25A3", "hist|History|\u21BB", "work|Publish|\u21E7" })
            {
                var parts = t.Split('|');
                var key = parts[0];
                var b = new NavButton(parts[1], parts[2]) { AccessibleName = parts[1] };
                var navKey = key;
                b.Click += (o, e) => ShowTab(navKey);
                _tabButtons[key] = b;
                _tabs.Controls.Add(b);
            }
        }

        void BuildToolsSection()
        {
            _toolsSection = NewSection(out _toolsHead, out _toolsBody, "TOOLS", "Tools");
            _toolsHead.Click += (o, e) => ToggleSection("tools");
            var body = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false,
                BackColor = Theme.Side, Padding = new Padding(0, 2, 0, 4),
            };
            body.Controls.Add(ToolRow("Guided cleanup\u2026", "Guided cleanup", () => ShowGuidedCleanup(false)));
            body.Controls.Add(ToolRow("Suggested families\u2026", "Suggested families", () => ShowSuggestedFamilies(false)));
            body.Controls.Add(ToolRow("Family rules\u2026", "Family rules", ShowFamilyRules));
            body.Controls.Add(ToolRow("Push and watch window\u2026", "Push and watch window", () => new MainForm(S).Show()));
            _toolsBody.Controls.Add(body);
            _toolsSection.Height = SectionHeadH + 4 * NavItemH + 10;
        }

        Button ToolRow(string text, string accessible, Action click)
        {
            var b = Theme.Button(text);
            b.AccessibleName = accessible;
            b.AutoSize = false;
            b.Height = NavItemH;
            b.Width = 240;
            b.TextAlign = ContentAlignment.MiddleLeft;
            b.Margin = new Padding(0, 0, 0, 2);
            b.FlatAppearance.BorderSize = 0;
            b.BackColor = Theme.Side;
            b.Click += (o, e) => click();
            return b;
        }

        void BuildFoldersSection()
        {
            _foldersSection = NewSection(out _foldersHead, out _foldersBody, "FOLDERS", "Folders");
            _foldersHead.Click += (o, e) => ToggleSection("folders");
            new ToolTip().SetToolTip(_foldersHead, "Click a folder to list it. That also clears the script filter.");
        }

        void BuildScriptsSection()
        {
            _scriptsSection = NewSection(out _scriptsHead, out _scriptsBody, "SCRIPTS", "Scripts");
            _scriptsHead.Click += (o, e) => ToggleSection("scripts");
        }

        static Panel NewSection(out Label head, out Panel body, string caption, string accessible)
        {
            var section = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Side };
            head = new Label
            {
                Text = "\u25BE  " + caption, Dock = DockStyle.Top, Height = SectionHeadH,
                ForeColor = Theme.Dim, Font = new Font("Segoe UI Semibold", 8f),
                TextAlign = ContentAlignment.MiddleLeft, Cursor = Cursors.Hand, AccessibleName = accessible,
            };
            body = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Side };
            section.Controls.Add(body);
            section.Controls.Add(head);
            return section;
        }

        internal void AttachLibrarySidePanels(Panel folders, Panel scripts)
        {
            _folderPanel = folders;
            _scriptsPanel = scripts;
            folders.Dock = DockStyle.Fill;
            scripts.Dock = DockStyle.Fill;
            _foldersBody.Controls.Add(folders);
            _scriptsBody.Controls.Add(scripts);
            scripts.ClientSizeChanged += (o, e) => LayoutScriptButtons();
            LayoutLeftSections();
            LayoutScriptButtons();
        }

        void ToggleSection(string which)
        {
            if (which == "tools") _toolsOpen = !_toolsOpen;
            else if (which == "folders") _foldersOpen = !_foldersOpen;
            else if (which == "scripts") _scriptsOpen = !_scriptsOpen;
            ApplySectionOpen();
        }

        void ApplySectionOpen()
        {
            SetSection(_toolsHead, _toolsBody, _toolsOpen, "TOOLS");
            SetSection(_foldersHead, _foldersBody, _foldersOpen, "FOLDERS");
            SetSection(_scriptsHead, _scriptsBody, _scriptsOpen, "SCRIPTS");
            if (_toolsSection != null)
                _toolsSection.Height = SectionHeadH + (_toolsOpen ? 4 * NavItemH + 10 : 0);
            if (_sectionSplit != null)
            {
                _sectionSplit.Panel1Collapsed = !_foldersOpen && _scriptsOpen;
                _sectionSplit.Panel2Collapsed = !_scriptsOpen && _foldersOpen;
                _sectionSplit.Visible = _foldersOpen || _scriptsOpen;
            }
            LayoutLeftSections();
            LayoutScriptButtons();
        }

        static void SetSection(Label head, Panel body, bool open, string caption)
        {
            if (head != null) head.Text = (open ? "\u25BE  " : "\u25B8  ") + caption;
            if (body != null) body.Visible = open;
        }

        void LayoutLeftSections()
        {
            if (_leftPane == null || _toolsSection == null) return;
            var inner = Math.Max(80, _leftPane.ClientSize.Width - _leftPane.Padding.Horizontal);
            foreach (Control c in _tabs.Controls)
            {
                var b = c as Button;
                if (b != null) b.Width = inner;
            }
            if (_toolsBody != null)
                foreach (Control c in _toolsBody.Controls)
                {
                    var flp = c as FlowLayoutPanel;
                    if (flp == null) continue;
                    foreach (Control x in flp.Controls)
                    {
                        var b = x as Button;
                        if (b != null) b.Width = inner;
                    }
                }
            try
            {
                if (_sectionSplit != null && _foldersOpen && _scriptsOpen && _sectionSplit.Height > 120)
                {
                    var want = Math.Max(80, _sectionSplit.Height * 38 / 100);
                    if (want < _sectionSplit.Height - 80) _sectionSplit.SplitterDistance = want;
                }
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
        }

        internal void PaintNav()
        {
            foreach (var kv in _tabButtons)
            {
                var on = kv.Key == _tab;
                var nav = kv.Value as NavButton;
                if (nav != null) { nav.Active = on; nav.Invalidate(); }
                else
                {
                    kv.Value.BackColor = on ? Theme.Sel : Theme.Side;
                    kv.Value.ForeColor = on ? Theme.Acc : Theme.Dim;
                }
            }
        }
    }

    /// <summary>Left-nav item: 31 px row, glyph, label, optional count badge, Theme.Sel fill and a 3 px Theme.Acc bar when active.</summary>
    sealed class NavButton : Button
    {
        public readonly string Glyph;
        public bool Active;
        public NavButton(string label, string glyph)
        {
            Glyph = glyph;
            Text = label;
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            Height = 31;
            Width = 240;
            Margin = new Padding(0, 0, 0, 0);
            Cursor = Cursors.Hand;
            BackColor = Theme.Side;
            ForeColor = Theme.Txt;
            TabStop = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var r = ClientRectangle;
            using (var b = new SolidBrush(Active ? Theme.Sel : Theme.Side)) g.FillRectangle(b, r);
            if (Active)
                using (var b = new SolidBrush(Theme.Acc)) g.FillRectangle(b, 0, 8, 3, Math.Max(4, r.Height - 16));
            var label = Text ?? "";
            var badge = "";
            var open = label.LastIndexOf(" (", StringComparison.Ordinal);
            if (open > 0 && label.EndsWith(")", StringComparison.Ordinal))
            {
                badge = label.Substring(open + 2, label.Length - open - 3);
                label = label.Substring(0, open);
            }
            var ic = Active ? Theme.Acc : Theme.Dim;
            TextRenderer.DrawText(g, Glyph ?? "", Theme.Ui, new Rectangle(10, 0, 18, r.Height), ic, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix);
            var badgeW = 0;
            if (badge.Length > 0)
            {
                var sz = TextRenderer.MeasureText(badge, Theme.Ui);
                badgeW = Math.Max(18, sz.Width + 8);
                var br = new Rectangle(r.Width - badgeW - 8, (r.Height - 16) / 2, badgeW, 16);
                using (var fill = new SolidBrush(Theme.Btn)) g.FillRectangle(fill, br);
                TextRenderer.DrawText(g, badge, Theme.Ui, br, Theme.Txt, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            }
            TextRenderer.DrawText(g, label, Theme.Ui, new Rectangle(32, 0, r.Width - 40 - badgeW, r.Height), Active ? Theme.Txt : Theme.Txt, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            if (Focused)
                ControlPaint.DrawFocusRectangle(g, new Rectangle(4, 3, r.Width - 8, r.Height - 6));
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { PerformClick(); e.Handled = true; return; }
            base.OnKeyDown(e);
        }
    }
}
