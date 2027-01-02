using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using SEBlueprintOrganizer.Core;

namespace SEBlueprintOrganizer
{
    /// <summary>
    /// Scripts panel multi-selection and "Remove from list" for several rows, the full-width button layout under the list,
    /// the blueprint search row with "Rescan library" above the blueprint list, and the folder search above the folder tree.
    /// </summary>
    partial class OrganizerForm
    {
        FlowLayoutPanel _pbtns, _fbtns;

        // ---------- scripts list selection ----------

        /// <summary>Ctrl+A in the scripts list: highlights every listed script (local and Workshop, as filtered), keeps the scroll position and the filter check boxes.</summary>
        void SelectAllScripts()
        {
            var rows = _scripts.Items.Cast<object>().Select(x =>
            {
                var it = x as SideItem;
                return it != null && !it.Header && (it.Code != null || it.Ws != null);
            }).ToList();
            if (rows.Count == 0) return;
            var top = _scripts.TopIndex;
            var syncing = _syncing;
            _syncing = true;
            _scripts.BeginUpdate();
            try
            {
                ScriptListRemoval.SelectAll(rows, (i, on) => { if (_scripts.GetSelected(i) != on) _scripts.SetSelected(i, on); });
                if (_scripts.TopIndex != top) _scripts.TopIndex = top;
            }
            finally
            {
                _scripts.EndUpdate();
                _scripts.Invalidate();
                _syncing = syncing;
                UpdateCloseEnabled();
            }
        }

        /// <summary>The selected script rows (local projects and Workshop scripts), headers skipped, in list order.</summary>
        List<SideItem> SelectedScripts()
        {
            var list = new List<SideItem>();
            if (_scripts == null) return list;
            foreach (int i in _scripts.SelectedIndices.Cast<int>().OrderBy(x => x))
            {
                var it = _scripts.Items[i] as SideItem;
                if (it == null || it.Header) continue;
                if (it.Code != null || it.Ws != null) list.Add(it);
            }
            return list;
        }

        /// <summary>Several selected rows: one confirmation, then every selected local project leaves the list and every selected Workshop script is hidden.</summary>
        void RemoveScripts(List<SideItem> picked)
        {
            var items = new List<ScriptListRemoval.Item>();
            foreach (var it in picked)
            {
                if (it.Ws != null) items.Add(new ScriptListRemoval.Item { WorkshopId = it.Ws.Id, Name = it.Ws.Title });
                else
                {
                    var p = S.Find(it.Code);
                    if (p != null) items.Add(new ScriptListRemoval.Item { Code = p.Code, Name = p.Name });
                }
            }
            if (items.Count == 0) { MessageBox.Show(this, "Click a script in the list on the right first (the selected ones are the ones removed).", "Remove from list", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            if (items.Count == 1)
            {
                var only = picked.First(x => x.Ws != null || S.Find(x.Code) != null);
                if (only.Ws != null) { RemoveWorkshopScript(only.Ws); return; }
            }
            if (!ChoiceDialog.OkCancel(this, ScriptListRemoval.ConfirmText(items), "Remove from list", false, "Remove from list")) return;
            int local = 0, ws = 0;
            bool filterChanged = false;
            foreach (var x in items)
            {
                if (x.IsWorkshop)
                {
                    if (_view.WorkshopIds.Contains(x.WorkshopId)) { _view.ToggleWorkshop(x.WorkshopId); filterChanged = true; }
                    if (S.HideWorkshop(x.WorkshopId)) ws++;
                    Log.Info("Removed Workshop script " + x.WorkshopId + " from the list");
                }
                else if (S.RemoveProject(x.Code))
                {
                    local++;
                    Log.Info("Removed project " + x.Code);
                    _hasRecipe.Remove(x.Code); _recipeDrift.Remove(x.Code); _recipeReview.Remove(x.Code); _latestStamp.Remove(x.Code);
                    if (_view.Codes.Contains(x.Code)) filterChanged = true;
                    _view.SetScript(x.Code, false);
                }
            }
            if (ws > 0) S.Save();
            if (local > 0) { RefreshProjectInfo(); Reload(); }
            else RebuildSidebar();
            if (filterChanged) ScriptFilterChanged(); else UpdateCloseEnabled();
            SetStatus(ScriptListRemoval.DoneText(local, ws));
        }

        // ---------- button layout under the scripts list ----------

        /// <summary>Every single button gets the full content width; the Add project / Remove from list pair splits it, outer edges aligned.</summary>
        void LayoutScriptButtons()
        {
            if (_pbtns == null || _fbtns == null || _wsButtons == null) return;
            foreach (var panel in new[] { _fbtns, _wsButtons })
            {
                var w = ScriptButtonLayout.FullWidth(panel.ClientSize.Width - panel.Padding.Horizontal);
                foreach (Control c in panel.Controls)
                {
                    var b = c as Button;
                    if (b == null) continue;
                    if (b.AutoSize) { var h = b.Height > 0 ? b.Height : b.PreferredSize.Height; b.AutoSize = false; b.Height = Math.Max(h, b.PreferredSize.Height); }
                    if (b.Width != w) b.Width = w;
                    b.Margin = new Padding(0, b.Margin.Top, 0, b.Margin.Bottom);
                }
            }
            var pw = _pbtns.ClientSize.Width - _pbtns.Padding.Horizontal;
            int left, right;
            ScriptButtonLayout.PairWidths(pw, out left, out right);
            if (_btnAddProject.AutoSize) { var h = Math.Max(_btnAddProject.Height, _btnAddProject.PreferredSize.Height); _btnAddProject.AutoSize = false; _btnCloseProject.AutoSize = false; _btnAddProject.Height = h; _btnCloseProject.Height = h; }
            _btnAddProject.Width = left; _btnCloseProject.Width = right;
            _btnAddProject.Margin = new Padding(0, 0, ScriptButtonLayout.PairGap, 0);
            _btnCloseProject.Margin = new Padding(0);
        }

        // ---------- blueprint search row + Rescan library ----------

        /// <summary>The blueprint search row sits in the library head layout, under the title, subtitle and (when shown) the script update bar. Width follows the head; no absolute positions.</summary>
        void PlaceLibrarySearch()
        {
            if (_libSearchRow == null || _libHead == null || _searchBox == null || _btnRescanLibrary == null) return;
            var host = _libHead.Parent;
            var w = host == null ? _libHead.Width : Math.Max(160, host.ClientSize.Width - host.Padding.Horizontal);
            if (w > 0)
            {
                if (_libHead.Width != w) _libHead.Width = w;
                if (_libTitleRow != null && _libTitleRow.Width != w) _libTitleRow.Width = w;
                if (_scriptBar != null && _scriptBar.Width != w) _scriptBar.Width = w;
                if (_libSearchRow.Width != w) _libSearchRow.Width = w;
            }
            var bh = Math.Max(_btnRescanLibrary.Height, _btnRescanLibrary.PreferredSize.Height);
            _searchBox.AutoSize = false;
            _searchBox.MinimumSize = new Size(160, bh);
            if (_searchBox.Height != bh) _searchBox.Height = bh;
            var sw = Math.Max(160, _libSearchRow.ClientSize.Width - _btnRescanLibrary.Width - UiLayout.ControlGap);
            if (_searchBox.Width != sw) _searchBox.Width = sw;
            _libSearchRow.PerformLayout();
        }

        /// <summary>"Rescan library": the same as File > Refresh library and F5. The button stays disabled while the library is being read.</summary>
        void RescanLibrary()
        {
            if (Idx == null) return;
            if (Idx.IsRefreshing) { SetStatus("The library is already being read…"); return; }
            _btnRescanLibrary.Enabled = false;
            _btnRescanLibrary.Text = "Rescanning…";
            RefreshIndex();
            if (!Idx.IsRefreshing) RescanLibraryDone();
        }

        void RescanLibraryDone()
        {
            if (_btnRescanLibrary == null) return;
            _btnRescanLibrary.Enabled = true;
            _btnRescanLibrary.Text = "Rescan library";
        }
    }
}
