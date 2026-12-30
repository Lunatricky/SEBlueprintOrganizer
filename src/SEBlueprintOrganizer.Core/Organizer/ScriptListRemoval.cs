using System;
using System.Collections.Generic;
using System.Linq;

namespace SEBlueprintOrganizer.Core
{
    /// <summary>
    /// "Remove from list" on the Scripts panel when several rows are selected (Ctrl / Shift): one confirmation for all of them.
    /// Local projects are removed from settings.json; Workshop scripts are only hidden (Tools > Show hidden Workshop scripts).
    /// Nothing on disk is deleted either way.
    /// </summary>
    public static class ScriptListRemoval
    {
        /// <summary>One selected row: a local project (Code) or a Workshop script (WorkshopId).</summary>
        public class Item
        {
            public string Code;
            public string Name;
            public string WorkshopId;
            public bool IsWorkshop { get { return WorkshopId != null; } }
            public string Label { get { return IsWorkshop ? "\"" + Name + "\" (workshop " + WorkshopId + ")" : (Code + (string.IsNullOrEmpty(Name) ? "" : " · " + Name)); } }
        }

        /// <summary>Ctrl+A alone, while the scripts list has the keyboard focus. Other controls (search boxes) keep their own Ctrl+A.</summary>
        public static bool IsSelectAllKey(bool listFocused, bool aKey, bool control, bool shift, bool alt)
        {
            return listFocused && aKey && control && !shift && !alt;
        }

        /// <summary>
        /// Ctrl+A: highlights every script row the list holds now (the list contains only the rows left by its filter and search).
        /// Section headers are deselected. Only the selection changes; the rows' filter check boxes are separate and stay as they are.
        /// </summary>
        public static void SelectAll(IList<bool> scriptRows, Action<int, bool> setSelected)
        {
            for (int i = 0; i < scriptRows.Count; i++) setSelected(i, scriptRows[i]);
        }

        /// <summary>The confirmation text for removing <paramref name="items"/> (two or more) from the list.</summary>
        public static string ConfirmText(IList<Item> items)
        {
            var local = items.Count(i => !i.IsWorkshop);
            var ws = items.Count(i => i.IsWorkshop);
            var lines = items.Take(14).Select(i => "• " + i.Label).ToList();
            if (items.Count > 14) lines.Add("… +" + (items.Count - 14) + " more");
            var what = new List<string>();
            if (local > 0) what.Add(Plural.N(local, "local project"));
            if (ws > 0) what.Add(Plural.N(ws, "Workshop script"));
            var text = "Remove " + string.Join(" and ", what) + " from the list?\n\n" + string.Join("\n", lines) + "\n\n";
            if (local > 0) text += "Local projects are only removed from this list. No files, blueprints or snapshots are deleted, and their manifests stay in the project folders.\n";
            if (ws > 0) text += "Workshop scripts are only hidden in this list. The Steam workshop folders, your blueprints and the links recorded in their notes files are not touched. Tools > Show hidden Workshop scripts brings them back.\n";
            return text.TrimEnd('\n');
        }

        /// <summary>The status line after the removal.</summary>
        public static string DoneText(int local, int workshop)
        {
            var what = new List<string>();
            if (local > 0) what.Add(Plural.N(local, "local project"));
            if (workshop > 0) what.Add(Plural.N(workshop, "Workshop script"));
            if (what.Count == 0) return "Nothing removed from the list";
            return "Removed " + string.Join(" and ", what) + " from the list" + (workshop > 0 ? " (Tools > Show hidden Workshop scripts brings the Workshop scripts back)" : "");
        }
    }
}
