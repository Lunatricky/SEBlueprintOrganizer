using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer.Core.Tests
{
    static partial class Program
    {
        /// <summary>v15: the wheel step, size clamping, splitter shares and remembered dialog places (settings.json round trip, %TEMP% only).</summary>
        static void UiPlaceTests()
        {
            Eq("wheel: 3 rows visible, Windows 3 lines -> 2 per notch", 2, UiRules.WheelStep(3, 3));
            Eq("wheel: 1 row visible -> 1", 1, UiRules.WheelStep(1, 3));
            Eq("wheel: 2 rows visible -> 1", 1, UiRules.WheelStep(2, 3));
            Eq("wheel: 0 rows (not laid out) -> 1", 1, UiRules.WheelStep(0, 3));
            Eq("wheel: 20 rows visible, Windows 3 lines -> 3 (the Windows setting caps it)", 3, UiRules.WheelStep(20, 3));
            Eq("wheel: 20 rows visible, Windows 'one screen' (-1) -> 19", 19, UiRules.WheelStep(20, -1));
            Eq("wheel: 4 rows visible, Windows 10 lines -> 3", 3, UiRules.WheelStep(4, 10));
            Eq("wheel target: down one notch from 0 (3 visible, 10 rows)", 2, UiRules.WheelTarget(0, 1, 3, 10, 3));
            Eq("wheel target: never past the end (last full page starts at 7)", 7, UiRules.WheelTarget(6, 1, 3, 10, 3));
            Eq("wheel target: up from 1 stops at 0", 0, UiRules.WheelTarget(1, -1, 3, 10, 3));
            Eq("wheel target: every row is seen when scrolling 3 visible rows by 2", "0,2,4,6,7", string.Join(",", Steps(0, 3, 10)));

            int w = 3000, h = 2000; UiRules.ClampSize(ref w, ref h, 640, 420, 1920, 1040);
            Check("clamp: a remembered size bigger than the screen is cut to the working area", w == 1920 && h == 1040, w + "x" + h);
            w = 300; h = 200; UiRules.ClampSize(ref w, ref h, 640, 420, 1920, 1040);
            Check("clamp: never smaller than the minimum size", w == 640 && h == 420, w + "x" + h);

            Eq("split: 300 permille of 608 (8 px splitter) = 180", 180, UiRules.SplitDistance(300, 608, 8, 60, 60));
            Eq("split: kept above the first panel's minimum", 90, UiRules.SplitDistance(10, 608, 8, 90, 60));
            Eq("split: kept below the second panel's minimum", 480, UiRules.SplitDistance(990, 608, 8, 60, 120));
            Eq("split: round trip pixels -> permille", 300, UiRules.Permille(180, 608, 8));

            var s = new AppSettings();
            Check("no places by default", UiRules.FindPlace(s, "UpdateDialog") == null);
            UiRules.Remember(s, new DialogPlace { Key = "UpdateDialog", Width = 1300, Height = 950, Maximized = true, Splits = new List<SplitPlace> { new SplitPlace { Name = "updateTop", Permille = 222 } } });
            UiRules.Remember(s, new DialogPlace { Key = "FindGridsDialog", Width = 1000, Height = 600 });
            UiRules.Remember(s, new DialogPlace { Key = "UpdateDialog", Width = 1200, Height = 900, Splits = new List<SplitPlace> { new SplitPlace { Name = "updateTop", Permille = 250 }, new SplitPlace { Name = "updatePbsMerge", Permille = 400 } } });
            Eq("remember replaces the place of the same dialog type", 2, s.DialogPlaces.Count);
            var dir = Path.Combine(Path.GetTempPath(), "bpo-tests-v15-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            try
            {
                var path = Path.Combine(dir, "settings.json");
                s.Save(path);
                bool created;
                var back = AppSettings.Load(path, out created);
                var p = UiRules.FindPlace(back, "UpdateDialog");
                Check("settings.json keeps the dialog place (size, state, splitters)", p != null && p.Width == 1200 && p.Height == 900 && !p.Maximized && p.Split("updateTop") == 250 && p.Split("updatePbsMerge") == 400, p == null ? "missing" : p.Width + "x" + p.Height);
                Check("an unknown splitter has no remembered position", p != null && p.Split("nope") == null);
                Check("the other dialog type is kept apart", UiRules.FindPlace(back, "FindGridsDialog") != null && UiRules.FindPlace(back, "FindGridsDialog").Width == 1000);
                var json = File.ReadAllText(path);
                Check("settings without places write no DialogPlaces key", !Save(new AppSettings(), Path.Combine(dir, "plain.json")).Contains("DialogPlaces") && json.Contains("DialogPlaces"));
            }
            finally { try { Directory.Delete(dir, true); } catch { } }
        }

        static string Save(AppSettings s, string path) { s.Save(path); return File.ReadAllText(path); }

        static IEnumerable<int> Steps(int first, int visible, int rows)
        {
            var seen = new List<int> { first };
            for (var i = 0; i < 20; i++) { var n = UiRules.WheelTarget(seen[seen.Count - 1], 1, visible, rows, 3); if (n == seen[seen.Count - 1]) break; seen.Add(n); }
            return seen;
        }
    }
}
