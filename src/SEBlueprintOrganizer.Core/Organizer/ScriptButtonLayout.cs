using System;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>
    /// The buttons under the Scripts panel: every single button is the full width of the panel, and the bottom row of two
    /// buttons ("Add project…", "Remove from list") splits that same width, with <see cref="PairGap"/> px between them, so the
    /// outer edges line up with the buttons above.
    /// </summary>
    public static class ScriptButtonLayout
    {
        /// <summary>Space between the two buttons of the bottom row (px).</summary>
        public const int PairGap = 8;

        /// <summary>Width of one full-width button for a panel content width.</summary>
        public static int FullWidth(int contentWidth) { return Math.Max(0, contentWidth); }

        /// <summary>Widths of the left and right button of the two-button row; together with the gap they span the full width.</summary>
        public static void PairWidths(int contentWidth, out int left, out int right)
        {
            var w = Math.Max(0, contentWidth - PairGap);
            left = w / 2;
            right = w - left;
        }
    }
}
