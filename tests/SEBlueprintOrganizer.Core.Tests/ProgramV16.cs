using System;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer.Core.Tests
{
    static partial class Program
    {
        /// <summary>v16: where a dialog goes over a minimized owner (restore position, clamped to the screen) and when the taskbar button flashes.</summary>
        static void PopupRuleTests()
        {
            int x, y;
            // work area 0,0 1920x1040; owner restore bounds 400,100 1000x700; dialog 474x134 -> centred on the owner
            UiRules.CenterOver(400, 100, 1000, 700, 474, 134, 0, 0, 1920, 1040, out x, out y);
            Eq("popup over a minimized owner: centred on the restore position (x)", 663, x);
            Eq("popup over a minimized owner: centred on the restore position (y)", 383, y);
            // an owner that reaches off the left / top: the dialog is pulled to the working area, never to a negative corner of the desktop
            UiRules.CenterOver(-900, -500, 1000, 700, 474, 134, 0, 0, 1920, 1040, out x, out y);
            Eq("popup: restore position off the left edge -> x = 0", 0, x);
            Eq("popup: restore position off the top edge -> y = 0", 0, y);
            // off the right / bottom
            UiRules.CenterOver(1800, 1000, 1000, 700, 474, 134, 0, 0, 1920, 1040, out x, out y);
            Eq("popup: restore position off the right edge -> right edge of the area", 1920 - 474, x);
            Eq("popup: restore position off the bottom edge -> bottom edge of the area", 1040 - 134, y);
            // a second monitor to the left (working area starts at -1920)
            UiRules.CenterOver(-1700, 200, 1000, 700, 474, 134, -1920, 0, 1920, 1040, out x, out y);
            Eq("popup on a monitor with negative coordinates (x)", -1700 + (1000 - 474) / 2, x);
            Eq("popup on a monitor with negative coordinates (y)", 200 + (700 - 134) / 2, y);
            // bigger than the area: the left / top edge wins (the title bar stays reachable)
            UiRules.CenterOver(0, 0, 800, 600, 2500, 1500, 0, 0, 1920, 1040, out x, out y);
            Eq("popup bigger than the screen: left edge wins", 0, x);
            Eq("popup bigger than the screen: top edge wins", 0, y);

            Eq("flash: a short job never flashes", false, UiRules.ShouldFlash(true, false, UiRules.LongJobMs - 1));
            Eq("flash: a long job that ends minimized", true, UiRules.ShouldFlash(true, true, UiRules.LongJobMs));
            Eq("flash: a long job that ends with the app in the background", true, UiRules.ShouldFlash(false, false, 60000));
            Eq("flash: a long job that ends with the app in front does not flash", false, UiRules.ShouldFlash(false, true, 600000));
        }
    }
}
