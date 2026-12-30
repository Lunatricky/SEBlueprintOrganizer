using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>
    /// v16: when a long job (UiRules.LongJobMs or more) ends while the main window is minimized or the app is in the background, the main window's
    /// taskbar button flashes until the window is brought to the front, so the user notices that the job is done (its summary dialog is hidden
    /// with a minimized owner). The decision is UiRules.ShouldFlash; this class only reads the window state and calls FlashWindowEx.
    /// </summary>
    static class TaskbarFlash
    {
        [StructLayout(LayoutKind.Sequential)]
        struct FLASHWINFO { public uint cbSize; public IntPtr hwnd; public uint dwFlags; public uint uCount; public uint dwTimeout; }

        [DllImport("user32.dll")] static extern bool FlashWindowEx(ref FLASHWINFO pwfi);

        const uint FLASHW_ALL = 3, FLASHW_TIMERNOFG = 12;   // caption + taskbar button, until the window is in the foreground

        /// <summary>True when the main window should flash now (no handle / disposed: false).</summary>
        public static bool Needed(Form main, long elapsedMs)
        {
            if (main == null || main.IsDisposed || !main.IsHandleCreated) return false;
            return UiRules.ShouldFlash(main.WindowState == FormWindowState.Minimized, Form.ActiveForm != null, elapsedMs);   // ActiveForm is null while another app is in front
        }

        /// <summary>Call on the UI thread when a job ends (before its summary opens).</summary>
        public static void JobEnded(Form main, long elapsedMs)
        {
            if (!Needed(main, elapsedMs)) return;
            try
            {
                var fi = new FLASHWINFO { cbSize = (uint)Marshal.SizeOf(typeof(FLASHWINFO)), hwnd = main.Handle, dwFlags = FLASHW_ALL | FLASHW_TIMERNOFG, uCount = uint.MaxValue, dwTimeout = 0 };
                FlashWindowEx(ref fi);
            }
            catch { }
        }
    }
}
