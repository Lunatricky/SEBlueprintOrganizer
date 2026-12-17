using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>
    /// v15: a dialog's remembered window size, maximized state and splitter positions (per dialog type, in settings.json in data\).
    /// A UI preference only: nothing in a blueprint depends on it.
    /// </summary>
    [DataContract]
    public class DialogPlace
    {
        /// <summary>The dialog type (class name, or the Name of a dialog built by a helper).</summary>
        [DataMember(Order = 1)] public string Key;
        /// <summary>Window size in the normal (not maximized) state.</summary>
        [DataMember(Order = 2)] public int Width;
        [DataMember(Order = 3)] public int Height;
        [DataMember(Order = 4, EmitDefaultValue = false)] public bool Maximized;
        [DataMember(Order = 5, EmitDefaultValue = false)] public List<SplitPlace> Splits;

        public int? Split(string name)
        {
            var s = Splits == null ? null : Splits.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.Ordinal));
            return s == null ? (int?)null : s.Permille;
        }
    }

    /// <summary>v15: where a splitter sits, in thousandths of the space its two panels share (so it survives a different window size).</summary>
    [DataContract]
    public class SplitPlace
    {
        [DataMember(Order = 1)] public string Name;
        [DataMember(Order = 2)] public int Permille;
    }

    /// <summary>v15: the pure rules behind resizable dialogs and the capped mouse wheel (tested without windows).</summary>
    public static class UiRules
    {
        /// <summary>
        /// Rows one mouse-wheel notch scrolls: at most the fully visible rows minus one (so the row at the edge stays in view and nothing is
        /// skipped), never more than the Windows setting (<paramref name="windowsLines"/>; -1 or 0 = "one screen", no extra cap), at least 1.
        /// </summary>
        public static int WheelStep(int visibleFullRows, int windowsLines)
        {
            var cap = Math.Max(1, visibleFullRows - 1);
            if (windowsLines > 0) cap = Math.Min(cap, windowsLines);
            return Math.Max(1, cap);
        }

        /// <summary>The new first row after <paramref name="notches"/> notches (positive = down), clamped so the list never scrolls past its end.</summary>
        public static int WheelTarget(int first, int notches, int visibleFullRows, int rowCount, int windowsLines)
        {
            var step = WheelStep(visibleFullRows, windowsLines);
            var max = Math.Max(0, rowCount - Math.Max(1, visibleFullRows));
            return Math.Max(0, Math.Min(max, first + notches * step));
        }

        /// <summary>A remembered size, clamped to the screen's working area and to the dialog's minimum size (the minimum wins only if it fits).</summary>
        public static void ClampSize(ref int w, ref int h, int minW, int minH, int areaW, int areaH)
        {
            w = Math.Min(Math.Max(w, minW), Math.Max(areaW, 1));
            h = Math.Min(Math.Max(h, minH), Math.Max(areaH, 1));
        }

        /// <summary>
        /// v16: where a dialog goes over an owner rectangle: centred on it, then moved so the whole dialog is inside the screen's working area
        /// (the left / top edge wins when the dialog is bigger than the area). Used with the owner's normal (restore) bounds when the owner is
        /// minimized: Windows keeps a minimized window at about (-32000, -32000), and centring on that put the dialog in the screen's corner.
        /// </summary>
        public static void CenterOver(int ownerX, int ownerY, int ownerW, int ownerH, int w, int h, int areaX, int areaY, int areaW, int areaH, out int x, out int y)
        {
            x = ownerX + (ownerW - w) / 2;
            y = ownerY + (ownerH - h) / 2;
            x = Math.Max(areaX, Math.Min(x, areaX + areaW - w));
            y = Math.Max(areaY, Math.Min(y, areaY + areaH - h));
        }

        /// <summary>A job that ran at least this long (ms) is "long": when it ends while the main window is minimized or in the background, the taskbar button flashes.</summary>
        public const int LongJobMs = 5000;

        /// <summary>v16: flash the main window's taskbar button? Only for a long job (<see cref="LongJobMs"/>) that ends with the window minimized or the app in the background.</summary>
        public static bool ShouldFlash(bool minimized, bool appInForeground, long elapsedMs)
        {
            return elapsedMs >= LongJobMs && (minimized || !appInForeground);
        }

        /// <summary>A splitter position in pixels for <paramref name="permille"/> of the shared length, kept between the two panels' minimum sizes.</summary>
        public static int SplitDistance(int permille, int length, int splitterWidth, int min1, int min2)
        {
            var avail = Math.Max(0, length - splitterWidth);
            var d = (int)Math.Round(avail * Math.Max(0, Math.Min(1000, permille)) / 1000.0);
            var hi = avail - min2;
            if (hi < min1) return Math.Max(0, Math.Min(avail, min1));   // too small for both minimums: the first panel keeps its minimum
            return Math.Max(min1, Math.Min(hi, d));
        }

        public static int Permille(int distance, int length, int splitterWidth)
        {
            var avail = length - splitterWidth;
            return avail <= 0 ? 500 : Math.Max(0, Math.Min(1000, (int)Math.Round(distance * 1000.0 / avail)));
        }

        public static DialogPlace FindPlace(AppSettings s, string key)
        {
            return s == null || s.DialogPlaces == null ? null : s.DialogPlaces.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.Ordinal));
        }

        /// <summary>Stores (replaces) the place of one dialog type. The caller saves settings.json.</summary>
        public static void Remember(AppSettings s, DialogPlace place)
        {
            if (s == null || place == null || string.IsNullOrEmpty(place.Key)) return;
            if (s.DialogPlaces == null) s.DialogPlaces = new List<DialogPlace>();
            s.DialogPlaces.RemoveAll(p => string.Equals(p.Key, place.Key, StringComparison.Ordinal));
            s.DialogPlaces.Add(place);
            s.DialogPlaces.Sort((a, b) => string.CompareOrdinal(a.Key, b.Key));
        }
    }
}
