using System;
using System.Collections.Generic;
using System.Linq;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer.Core.Tests
{
    static partial class Program
    {
        /// <summary>Folder search above the folder tree, "Remove from list" for several selected scripts, Scripts panel button widths.</summary>
        static void ListFixesTests()
        {
            var folders = new List<string> { "Ships", "Stations", "Missiles", "Ship parts", "Drones/Small", "Drones" };

            var all = FolderSearch.VisibleFolders(folders, "");
            Check("folder search: empty text keeps every folder", folders.All(all.Contains) && all.Contains(""), string.Join(",", all));
            Check("folder search: blank text keeps every folder", FolderSearch.VisibleFolders(folders, "   ").Contains("Stations"));

            var ship = FolderSearch.VisibleFolders(folders, "ship");
            Check("folder search: 'ship' keeps Ships and Ship parts, drops the rest", ship.Contains("Ships") && ship.Contains("Ship parts") && !ship.Contains("Stations") && !ship.Contains("Missiles"), string.Join(",", ship));
            Check("folder search: case-insensitive", FolderSearch.VisibleFolders(folders, "STATIONS").Contains("Stations"));

            var small = FolderSearch.VisibleFolders(folders, "small");
            Check("folder search: a nested match keeps its parent folder", small.Contains("Drones/Small") && small.Contains("Drones") && small.Contains(""), string.Join(",", small));
            Check("folder search: a nested match does not pull in other folders", !small.Contains("Ships"));

            var none = FolderSearch.VisibleFolders(folders, "zzz");
            Check("folder search: no match leaves no folder (only 'local' if it matches)", !none.Contains("Ships") && !none.Contains("Stations") && !none.Contains(""), string.Join(",", none));
            Check("folder search: 'loc' matches the local root", FolderSearch.VisibleFolders(folders, "loc").Contains(""));
            Check("folder search: the leaf name is matched, not the parent path", !FolderSearch.VisibleFolders(new List<string> { "Drones", "Drones/Small" }, "drones").Contains("Drones/Small"));

            var items = new List<ScriptListRemoval.Item>
            {
                new ScriptListRemoval.Item { Code = "FS", Name = "Flight Systems" },
                new ScriptListRemoval.Item { Code = "GM", Name = "GPS Manager" },
                new ScriptListRemoval.Item { WorkshopId = "123456", Name = "Some Workshop script" },
            };
            var text = ScriptListRemoval.ConfirmText(items);
            Check("multi remove: one confirmation names every selected script", text.Contains("FS · Flight Systems") && text.Contains("GM · GPS Manager") && text.Contains("workshop 123456"), text);
            Check("multi remove: counts local projects and Workshop scripts", text.StartsWith("Remove 2 local projects and 1 Workshop script from the list?"), text);
            Check("multi remove: says nothing is deleted", text.Contains("No files, blueprints or snapshots are deleted") && text.Contains("Show hidden Workshop scripts"), text);
            Check("multi remove: wording is select, never tick", text.IndexOf("tick", StringComparison.OrdinalIgnoreCase) < 0);
            var many = Enumerable.Range(1, 20).Select(i => new ScriptListRemoval.Item { Code = "P" + i, Name = "Project " + i }).ToList();
            Check("multi remove: long lists are shortened", ScriptListRemoval.ConfirmText(many).Contains("… +6 more"));
            Eq("multi remove: status after removing", "Removed 2 local projects and 1 Workshop script from the list (Tools > Show hidden Workshop scripts brings the Workshop scripts back)", ScriptListRemoval.DoneText(2, 1));
            Eq("multi remove: status for local only", "Removed 3 local projects from the list", ScriptListRemoval.DoneText(3, 0));

            Check("scripts Ctrl+A: works when the list has focus", ScriptListRemoval.IsSelectAllKey(true, true, true, false, false));
            Check("scripts Ctrl+A: other controls such as search boxes keep Ctrl+A for their text", !ScriptListRemoval.IsSelectAllKey(false, true, true, false, false));
            Check("scripts Ctrl+A: only Ctrl+A alone", !ScriptListRemoval.IsSelectAllKey(true, true, false, false, false)
                && !ScriptListRemoval.IsSelectAllKey(true, true, true, true, false)
                && !ScriptListRemoval.IsSelectAllKey(true, true, true, false, true)
                && !ScriptListRemoval.IsSelectAllKey(true, false, true, false, false));

            // header, local script, local script, header, Workshop script; the header was selected before
            var shown = new[] { false, true, true, false, true };
            var selected = new[] { true, false, true, false, false };
            ScriptListRemoval.SelectAll(shown, (i, on) => selected[i] = on);
            Eq("scripts Ctrl+A: highlights every listed script and no header", "False,True,True,False,True", string.Join(",", selected));
            ScriptListRemoval.SelectAll(shown, (i, on) => selected[i] = on);
            Eq("scripts Ctrl+A: pressing it again keeps the same selection", "False,True,True,False,True", string.Join(",", selected));

            var filtered = new bool[2];
            ScriptListRemoval.SelectAll(new[] { false, true }, (i, on) => filtered[i] = on);
            Eq("scripts Ctrl+A: a filtered list selects only its remaining scripts", "False,True", string.Join(",", filtered));
            int calls = 0;
            ScriptListRemoval.SelectAll(new bool[0], (i, on) => calls++);
            Eq("scripts Ctrl+A: an empty list does nothing", 0, calls);
            var headers = new[] { true };
            ScriptListRemoval.SelectAll(new[] { false }, (i, on) => headers[i] = on);
            Check("scripts Ctrl+A: a list with only headers selects nothing", !headers[0]);

            foreach (var w in new[] { 284, 200, 301, 8 })
            {
                int l, r;
                ScriptButtonLayout.PairWidths(w, out l, out r);
                Check("button layout: the two-button row spans the full width " + w, l + ScriptButtonLayout.PairGap + r == ScriptButtonLayout.FullWidth(w) && Math.Abs(l - r) <= 1, l + "+" + r);
            }
        }
    }
}
