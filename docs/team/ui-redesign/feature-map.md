# SE Blueprint Organizer: feature map for redesign B ("library plus details")

Source: repo `Lunatricky/SEBlueprintOrganizer`, `master` at `417b6d2` (read from a box clone). Mock: `/workspace/bpo-mocks/B-library-details.png` / `.html` (1600 × 1000). The mock HTML has no written feature map, so this map is built from the code.

Line numbers are from `417b6d2`. "Phase" is the redesign phase that moves or restyles the item (see `plan.md`).

Legend for **Mock**: ✅ placed in mock B · ⚠️ placed but differs from the code or the rules · ❌ not placed in mock B (needs a home; the recommendation is given).

## A. Window chrome

| # | Feature / control (today) | Where today | New home in B | Mock | Phase |
|---|---|---|---|---|---|
| A1 | Menu **File**: Refresh library (F5), Open local blueprints folder, Open .history folder, Exit | `OrganizerForm.cs` 287-292 | Unchanged menu bar | ✅ | 01 |
| A2 | Menu **Tools**: Push and watch window…, Show hidden Workshop scripts (n), Suggested families…, Guided cleanup…, Family rules…, Open settings.json, Open log (bpo.log) | 293-307 | Unchanged menu bar; the four tool items are also in the left Tools group | ✅ (menu kept) | 01 |
| A3 | Menu **Help**: About | 308-311 | Unchanged | ✅ | 01 |
| A4 | Top bar with **Guided cleanup…** button + tab buttons Library, Duplicates (n), Projections (n), History, Publish | 314-331 | Top bar removed. Tabs become left nav items; Guided cleanup moves to the Tools group | ✅ | 01 |
| A5 | Tab badges: Duplicates count, Projections nested count | `Reload` 537-539 | Count badges on the nav items | ✅ | 01 |
| A6 | Loading banner with progress bar and **Retry** | `BuildBanner` 159-173 | Unchanged, above the three panes | ❌ (not drawn) | 01 (keep) |
| A7 | Status strip: status text, **Abort** for batches, right-hand totals (blueprints · blocks · .history format) | 333-338 | Unchanged at the bottom | ✅ (no Abort drawn) | 01 (keep) |
| A8 | Taskbar flash after long jobs, busy cursor handling on switched-out tabs (`ResetBusyCursors` 388-391) | Program/TaskbarFlash | Must keep working when panels move | n/a | 01 |

## B. Left side today: folders

| # | Feature / control | Where today | New home in B | Mock | Phase |
|---|---|---|---|---|---|
| B1 | Label "BLUEPRINTS" | 582 | Section caption "FOLDERS" | ✅ | 01 |
| B2 | Hint "Click a folder to list it (clears the script filter)." | 583 | Removed; the folder rows behave the same, tooltip on the section caption if needed | ✅ (gone) | 01 |
| B3 | **Search folders** box (shared `SearchBox`) | 587-593 | Left pane, Folders section | ✅ | 01 |
| B4 | Folder tree: All blueprints, local, subfolders; click filters and clears the script filter; re-click on the selected node navigates | 584-596, 827-838 | Left pane, Folders section, collapsible section | ✅ (flat list with counts) | 01 |
| B5 | Folder counts next to each folder | not shown today | Mock shows counts (412, 31, …) | ✅ new | 01 optional (cheap from the index) or 02 |

## C. Right side today: Scripts panel

| # | Feature / control | Where today | New home in B | Mock | Phase |
|---|---|---|---|---|---|
| C1 | Label "Select scripts to filter blueprints" | 604 | "SCRIPTS · select to filter" caption (mock says "tick": change to "select") | ⚠️ wording | 01 move, 04 caption |
| C2 | **All of them** / **Any** match radios | 606-607 | Scripts section | ✅ | 01 move, 04 compact |
| C3 | **Clear** script filter | 608-613 | Scripts caption row, right side | ✅ | 01 move, 04 |
| C4 | Scripts list (owner-drawn, check box per row, highlight, multi-select, Ctrl+A, Space toggles, accent bar) | 615-687, `DrawSideItem` 979+ | Scripts section of the left pane | ✅ | 01 move |
| C5 | Script row sub-line: recipe.json / no recipe.json, "n need review", "recipe drift", build stamp, edited date; Workshop: id, linked count, updated date | `OrganizerScripts.cs` 111, 134 | Kept. Mock shows one line per script with a "drift"/"review" tag | ⚠️ mock drops the sub-line | 04 (decide: keep sub-line or move to tooltip) |
| C6 | Section headers "LOCAL PROJECTS (n)", "WORKSHOP (n)", "none found", "all hidden" | 103, 120, 137-138 | Kept | ✅ | 01 |
| C7 | **All / Local / Workshop** radios (remembered in settings `ScriptsShow`) | `OrganizerScripts.cs` 33-50 | Scripts section | ✅ | 01 move, 04 compact |
| C8 | **Search scripts** box | 53-57 | Scripts section | ✅ | 01 move, 04 |
| C9 | **Sort** combo: Name / Blueprints using it / Date (remembered `ScriptsSort`) | 60-75 | Scripts section | ✅ | 01 move, 04 |
| C10 | Hint "Select a script's check box to filter blueprints. A click on the row only highlights it. Right-click or double-click…" | `OrganizerForm.cs` 731 | Removed; replaced by clearer affordance (e.g. row click selects the filter too, or a visible filter toggle) | ✅ (gone) | 04 |
| C11 | **Find blueprints using it…** | 703-707 | Scripts actions row | ✅ "Find using it…" | 01 move, 04 compact |
| C12 | **Review recipe…** | 708-712 | Scripts actions row | ✅ | 01 move, 04 |
| C13 | **Find blueprints for all Workshop scripts…** | 713-717 | Scripts actions; mock hides it behind "…" | ⚠️ in "…" menu | 04 |
| C14 | **Update titles from Workshop** | 722-725 | Scripts actions; mock "…" | ⚠️ in "…" menu | 04 |
| C15 | **Rescan Workshop folder** | 726-729 | Scripts actions; mock "…" | ⚠️ in "…" menu | 04 |
| C16 | **Add project…** | 689 | Scripts actions row | ✅ | 01 move, 04 |
| C17 | **Remove from list** (multi-selection aware) | 690, 951-964 | Scripts actions row | ✅ | 01 move, 04 |
| C18 | Script right-click menu: Find blueprints using this script…, Select/Unselect (filter), Scan recipe…, Review recipe…, Accept current recipe state, Open project folder, Remove from list…; Workshop: Update linked blueprints…, Open workshop folder, Open the Steam Workshop page | `OrganizerScripts.cs` 173-197 | Unchanged menu on the moved list | ❌ (menus not drawn) | 01 (keep) |
| C19 | Workshop double-click = Find blueprints | 667-672 | Kept | n/a | 01 |
| C20 | Enabled-state logic (`UpdateCloseEnabled`, `UpdateWorkshopButtons`) | 870-893 | Kept | n/a | 01 |

## D. Library head and list (middle)

| # | Feature / control | Where today | New home in B | Mock | Phase |
|---|---|---|---|---|---|
| D1 | Title (All blueprints / folder / script filter title) | 749, 1127-1157 | Middle head, first row | ✅ | 01 (layout panels) |
| D2 | Subtitle: counts, families, search text, "double-click for details", local build stamps, recipe note, "n selected" | 750, 1156, 1331-1337 | Middle head, second line; "n selected" moves to the selection bar | ✅ | 01 / 02 |
| D3 | **Missing or outdated .sbcB5 (n)** check box filter, turns warn colour when stale exist | 764-768, 1100-1106 | Middle head, right side | ✅ | 01 (layout panels), 02 |
| D4 | **Thumbnails** check box | 759-763 | Middle head, right side | ✅ | 01, 02 |
| D5 | Blueprint search **Search name, family, tag, code, folder** | 771-774 | Middle head row | ✅ | 01 |
| D6 | **Rescan library** (disabled "Rescanning…" while loading) | 775-779, `OrganizerListFixes.cs` 150-165 | Next to the search | ✅ | 01 |
| D7 | Script bar (only with a local script filter): **Update all selected (t of n)**, **Select all**, **Select none**, **Static test selected**, note "Each selected blueprint gets its own snapshot…" | 751-757 | Selection bar above the list | ✅ (note dropped) | 01 keep in place, 02 move |
| D8 | Hand-positioned header (`_libHead` fixed height 92, `PlaceLibrarySearch`, anchored right check boxes) | 747-784, `OrganizerListFixes.cs` 137-147 | Layout panels (`TableLayoutPanel`/`FlowLayoutPanel` + `HeadLayout`) | n/a | 01 |
| D9 | Check box column (visible only with a local script filter; family header box selects the family) | 792, 1122, 1286-1310 | Always visible? Mock shows it always | ⚠️ | 02 (decision) |
| D10 | Thumbnail column (lazy, `SmallThumb`) | 802-805 | Kept, second column | ✅ | 02 |
| D11 | Blueprint column: name, ★ canonical, "(unreadable)", indent under family | 793, 1192 | Name with folder · changed date under it | ✅ | 02 |
| D12 | Folder column | 795 | Under the name | ✅ | 02 |
| D13 | Blocks column | 796 | Kept | ✅ | 02 |
| D14 | Scripts column with ✓ current / ↑ behind | 797, 1213-1223 | Kept | ✅ | 02 |
| D15 | Changed column | 798 | Under the name | ✅ | 02 |
| D16 | Status column (coloured text: Error, Exact/Near duplicate, Canonical, Notes file unreadable, Missing/Outdated .sbcB5, Part of / Docked in, by grid) | 799, 1225-1238, 1254-1255 | Coloured chips (text + colour) | ✅ | 02 |
| D17 | Tags column | 800, 1198 | **Not in mock** | ❌ | 02: keep the Tags column (recommended) or show tags only in details |
| D18 | Family header rows: ▸/▾ arrow (only the arrow toggles), "n versions", totals, badges (exact, near, no recipe.json, missing/outdated .sbcB5), collapsed state | 1165-1187, 1274-1280 | Kept, restyled | ✅ | 02 |
| D19 | Column sorting (`GridSort`) | 816 | Kept; sorting by the merged name column needs a rule | n/a | 02 |
| D20 | Multi-select (Ctrl, Shift, Ctrl+A), right-click selects row first | 789, 818 | Kept | ✅ | 02 |
| D21 | Double-click / Enter opens details; Space toggles the check box in script view | 808-813 | Single click selects and fills the details pane; double-click / Enter / **Open details** opens the full page | ✅ | 03 |
| D22 | Row right-click menu: Open details, Update scripts…, Static test…, Assign script to PBs…, Compare with… (or Compare the two selected…), Projections…, Export preview JPG…, Add to family…, Remove from family, Mark as copies of…, Remove from copies group, Move to folder…, Snapshot now, Delete stale bp.sbcB5…, Kill…, Open folder in Explorer | 1354-1408 | Unchanged; the selection bar "More ▾" shows the same menu | ❌ | 02 (More ▾), 03 |
| D23 | Placement note tooltip ("by grid") on the name | 1200-1201 | Kept | n/a | 02 |
| D24 | Active script filter shown in the title | 1127-1152 | Removable chip "Combat Drone + Dock Pilot · all of them ✕" | ✅ | 02 |

## E. Details page (today a full page that replaces the library)

| # | Feature / control | Where today | New home in B | Mock | Phase |
|---|---|---|---|---|---|
| E1 | **← Back to library** (Esc / Backspace) | `OrganizerViews.cs` 32-35, 320-328 | Full page keeps it; the pane needs no Back | n/a | 03 |
| E2 | Name with ★, path, blocks · grids · grid size, size, changed, dup status, errors | 38-40, 161-163 | Pane header (thumb, name, folder · grid · grids, chips, blocks) | ✅ | 03 |
| E3 | bp.sbcB5 warning label | 41, 164-168 | Pane header chip | ⚠️ not drawn | 03 |
| E4 | Thumbnail + note | 43-44, `OrganizerV2.cs` 64 | Pane header thumbnail | ✅ | 03 |
| E5 | Actions: Update scripts…, Apply recipe…, Assign script to PBs… (n untagged), Static test / Runtime test…, Compare with…, Projections…, Set thumbnail…, Export preview JPG…, Snapshot now, Delete stale bp.sbcB5… (only when stale), Move to folder…, Open folder in Explorer, Kill… | 47-69 | Actions tab, two-column grid; Apply recipe only once (in the recipe check) | ✅ (Apply recipe… removed) | 03 |
| E6 | Note "Every change to bp.sbc snapshots…" | 70 | Actions tab footer | ✅ | 03 |
| E7 | Notes editor: Path (read-only), Copies group, Version, Source, Scripts, Tags, Notes, Canonical check box, **Save notes** / **Create notes**, unsaved "*" and discard prompt | 77-109, 153, 157-158, 271-301 | Notes tab | ⚠️ mock Overview shows notes read-only + "Edit in Notes tab" | 03 |
| E8 | Scripts on this blueprint table: PB, Script, Stamp, vs local build, Where | 117-133, 186-194 | Scripts & recipe tab | ✅ (Overview in mock) | 03 |
| E9 | Recipe setup: script combo, setup combo, **Apply recipe**, note | 134-145, 211-236 | Scripts & recipe tab, recipe check with one Apply recipe | ✅ | 03 |
| E10 | Recipe check list (ok / missing / optional) | not shown today (only in the Apply confirm text, 249-253) | New list in Scripts & recipe | ✅ new | 03 |
| E11 | Unsaved notes prompt when switching blueprint | 157-158 | Also when the pane selection changes | n/a | 03 |

## F. Other pages (navigation only now; restyle later)

| # | Page | Where | Phase 01 change | Later |
|---|---|---|---|---|
| F1 | Duplicates (search, Filters…, Kill selected, Kill all older copies in this family, select buttons, Add to family, suggestions, Possible copies Add to column) | `OrganizerViews.cs` 343+ | Opened from left nav; content unchanged; the left pane stays visible beside it | Phase 06 |
| F2 | Projections (search, Select all/none, Clear nested projections, Filters…) | `OrganizerBulk.cs` 95+ | Same | Phase 06 |
| F3 | History (family combo, search, Filters…, Restore selected, Restore as a copy, Compare with current, recycle bin) | `OrganizerViews.cs` 939+ | Same | Phase 06 |
| F4 | Publish (placeholder text, Export preview JPG for the selected library blueprint…) | 1098-1122 | Same | Phase 06 |
| F5 | Find blueprints results page (Back to library, Show possible matches, select buttons, Update selected, Record link only, Unlink, Tag selected only) | `OrganizerScripts.cs` 373+ | Must still open and go back | 01 regression check |

## G. Dialogs and windows opened from the main window (unchanged)

Guided cleanup, Suggested families, Family rules, Push and watch (`MainForm`), Update scripts (`UpdateDialog`), Static / Runtime test, Compare, Projections of one blueprint, Move to folder, Add to family / Mark as copies, Kill confirm, Review recipe, Find blueprints (all Workshop), recipe drift accept. All stay reachable from their new homes.

## Items mock B does not place, or places differently

1. **Tags column** (D17): not in the mock. Recommend keeping it.
2. **Script row sub-line** (C5): recipe / review / drift / build info. Recommend keeping it (or a tooltip), since Review recipe counts live there.
3. **Loading banner and Retry** (A6), **Abort** (A7): keep.
4. **Workshop list actions** (C13-C15): mock puts them in "…". Fine, but the "…" must be a real menu with those three items.
5. **Notes editing** (E7): mock shows notes read-only in Overview. The Notes tab must hold every editable field (Path, Copies group, Version, Source, Scripts, Tags, Notes, Canonical, Save/Create notes).
6. **Scripts table placement** (E8): mock shows it in Overview; the vision lists a "Scripts & recipe" tab. Recommend Overview = summary + notes read-only; Scripts & recipe = PB table + recipe check.
7. **Check box column always visible** (D9): today only with a local script filter, and "Update all selected" acts on the checked rows, while the row menu acts on the highlighted rows. Two selection models exist. Decide in phase 02 (see plan).
8. **Mock wording "tick to filter"**: must read "select to filter".
9. **Mock size 1600 × 1000** vs app default 1360 × 840 and minimum 1000 × 600: the three panes need a narrow-window rule (plan, risks).
