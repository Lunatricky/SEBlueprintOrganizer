using System;
using System.Windows.Forms;

namespace SEBlueprintOrganizer
{
    /// <summary>
    /// Base of every window of the app. Normally it behaves like a Form. When the process was started with
    /// <c>--no-activate</c> (a test-only switch, also set by tools\bpo-gui-shots.ps1) windows are shown without being
    /// activated, so automated runs never take the keyboard focus from whatever the user is doing.
    /// v15: every grid / list / tree added anywhere in the window gets the capped mouse wheel, and a resizable dialog gets its minimum size,
    /// right-edge anchors and its remembered size / splitters before it is shown, and remembers them when it closes (DialogLayout).
    /// v16: a dialog whose owner is minimized opens centred on the owner's restore position (DialogLayout.CenterOverMinimizedOwner), for every dialog.
    /// </summary>
    public class QuietForm : Form
    {
        protected override bool ShowWithoutActivation { get { return Program.NoActivate; } }

        public QuietForm() { DialogLayout.Track(this); }

        protected override void OnLoad(EventArgs e)
        {
            DialogLayout.Prepare(this);
            DialogLayout.Restore(this);
            base.OnLoad(e);   // centres a modal dialog on its owner, at the restored size
            DialogLayout.CenterOverMinimizedOwner(this);   // v16: owner minimized: centred on its restore position, not in the screen corner
            DialogLayout.KeepOnScreen(this);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (!DialogLayout.IsMainWindow(this)) DialogLayout.ApplySplits(this, DialogLayout.ContentSized.Contains(DialogLayout.KeyOf(this)) ? null : SEBlueprintOrganizer.Core.UiRules.FindPlace(DialogLayout.Settings, DialogLayout.KeyOf(this)));
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (!e.Cancel) DialogLayout.Remember(this);
        }
    }
}
