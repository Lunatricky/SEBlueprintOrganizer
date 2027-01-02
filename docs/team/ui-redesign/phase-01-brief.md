# Phase brief

Draft by the analyst. Not committed. Target path in the repo: `docs/team/ui-redesign/phase-01-brief.md`.

## Phase

- Number: 01
- Name: Shell and left pane

## Goal

Turn the main window into the mock B shell without losing any feature:
1. Three-pane layout (left pane, middle, right pane) built with layout panels and splitters.
2. The library header moves from hand-placed positions to layout panels.
3. The top tab bar goes away. A left navigation lists Library, Duplicates, Projections, History, Publish, with count badges and an accent bar on the active item.
4. A Tools group under the navigation: Guided cleanup…, Suggested families…, Family rules…, Push and watch window…. Guided cleanup no longer looks like a tab.
5. Folders (with Search folders) and the Scripts panel move into the left pane, keeping every control and behaviour as it is today.
6. Left-pane sections (Tools, Folders, Scripts) collapse and expand, so the folder list is not starved.
7. The right pane exists but stays collapsed, with a placeholder; phase 03 fills it.

Look: `/workspace/bpo-mocks/B-library-details.png` (agreed mock). Feature map: `feature-map.md`.

## Inputs

- Repo `Lunatricky/SEBlueprintOrganizer`, branch `feat/ui-redesign-b` created from `master` at `417b6d2`.
- Plan: `plan.md` (phases, risks, decisions D-R1 to D-R5).
- Feature map: `feature-map.md` (every control and its new home).
- Mock files: `B-library-details.html` (sizes: left pane 264 px, right pane 392 px, nav item 31 px, accent bar 3 px; colours equal `Theme`).
- Code at `417b6d2` (line numbers below are from that commit):
  - `src/SEBlueprintOrganizer/Organizer/OrganizerForm.cs`: fields 42-75; constructor 77-108; banner 159-173; `BuildChrome` 284-348 (menu 286-312, top bar and tabs 314-331, status strip 333-338, content 340-347); `ShowTab` 363-382; `ResetBusyCursors` 388-391; `Reload` 514-552 (tab badges 537-539); `BuildLibrary` 576-825 (folders 580-600, Scripts panel 602-744, middle and header 746-821); folder select 827-838; script filter 840-893; `RebuildGrid` 1116-1211 (head fit 1125); row menu 1354-1408.
  - `Organizer/OrganizerListFixes.cs`: `LayoutScriptButtons` 110-132, `PlaceLibrarySearch` 137-147, `RescanLibrary` 150-165.
  - `Organizer/OrganizerScripts.cs`: `BuildScriptFilters` 30-77, `FillScriptItems` 82-140, `ScriptMenu` 173-197.
  - `Organizer/OrganizerViews.cs`: details page 27-151, `ShowDetail` 155-209, `CloseDetail` 330-337, Duplicates 343+, History 939+, Publish 1098-1122.
  - `Organizer/OrganizerBulk.cs`: Projections 95+, Find results page 385+.
  - Shared UI: `Theme.cs`, `HeadLayout.cs`, `SearchBox.cs`, `Checks.cs`, `ComboFrame.cs`, `FilterBar.cs`, `DialogLayout.cs` (wheel cap, splitters `DarkSplit`), `QuietForm.cs`, Core `UiLayout.cs` (`ControlGap` 8, `HeadGap` 12).
  - Tests and tools: `tests/SEBlueprintOrganizer.Core.Tests`, `tools/bpo-selftest.ps1`, `tools/bpo-gui-shots.ps1`, `src/SEBlueprintOrganizer/DialogAudit.cs`.

## Required behaviour

### Layout
- `_content` holds one three-pane container: left pane | middle | right pane, using `SplitContainer` (or `DialogLayout.Split` / `DarkSplit` if it fits) so the user can drag the boundaries. Left default about 300 px (Scripts panel is not compacted yet), minimum about 240 px. Right pane collapsed in this phase.
- Menu bar, loading banner and status strip stay where they are and keep working (banner progress and Retry, Abort, totals).
- The middle shows the current page: Library, or Duplicates / Projections / History / Publish, or the full details page, exactly as `ShowTab` and `ShowDetail` do today. Keep `_tabButtons`, `ShowTab`, `_content` panel swapping semantics, or adapt them so `ResetBusyCursors` still clears every page panel.

### Left navigation
- Five items in today's order, same keys (`lib`, `dup`, `proj`, `hist`, `work`). Each: icon or glyph, label, count badge when there is a count (Duplicates, Projections; same numbers as today's tab text, `Reload` 537-539).
- Active item: `Theme.Sel` background and a 3 px `Theme.Acc` bar on the left, like the mock.
- Clicking an item calls `ShowTab` with its key and gives immediate visual feedback. Keyboard: items reachable with Tab, activated with Enter/Space.
- If the full details page is open and a nav item is clicked, behave as today when switching tabs (details close only as today).

### Tools group
- Caption "TOOLS"; four buttons/rows: Guided cleanup…, Suggested families…, Family rules…, Push and watch window…. Same handlers as the Tools menu (304, 303, 305, 294). The Guided cleanup button keeps `AccessibleName = "Guided cleanup"`.
- The Tools menu keeps all its items.

### Folders section
- Caption "FOLDERS", Search folders box, folder tree, same behaviour (click filters and clears the script filter; re-click navigates; search filters the tree only).
- Remove the hint label "Click a folder to list it (clears the script filter)." (583). A tooltip on the caption may replace it.

### Scripts section
- Move the whole Scripts panel (602-744) into the left pane below Folders, unchanged: label, All of them / Any, Clear, list with check boxes and multi-select, All / Local / Workshop, Search scripts, Sort, hint (731, removed only in phase 04), Find blueprints using it…, Review recipe…, Find blueprints for all Workshop scripts…, Update titles from Workshop, Rescan Workshop folder, Add project…, Remove from list, right-click menu, double-click.
- The right-hand Scripts panel no longer exists; the middle gets that width.
- `LayoutScriptButtons` keeps the buttons full width inside the new pane.

### Collapsible sections
- Tools, Folders and Scripts each have a header that collapses/expands the section on click, with a ▸/▾ marker. Collapsed sections free height for the others. Nav stays always visible.
- Sections share the left pane height sensibly: Folders and Scripts scroll inside themselves.
- Remembering the collapsed state in `settings.json` is optional in this phase (D-R4).

### Library header into layout panels
- Replace the hand-placed header (`_libHead` fixed height 92 at 747; title 749, subtitle 750, script bar 751-757; Thumbnails 759-762 and .sbcB5 filter 764-768 placed with `Location` and right anchors; search row 770-784; `PlaceLibrarySearch` 137-147) with `TableLayoutPanel` / `FlowLayoutPanel` rows.
- Same controls, same order and same visibility rules: the script bar shows only with a local script filter (`RebuildGrid` 1120-1124); Rescan library sits at the right end of the search row; Thumbnails and the .sbcB5 filter at the right of the head.
- Keep the spacing rules: 8 px between controls, 12 px under the head (`HeadLayout.FitHead` or `HeadLayout.Head`), controls in a row share top and height.
- No `Location = new Point(...)` left in the library header.

### Other pages and details
- Duplicates, Projections, History, Publish and the full details page keep their content and layout. They appear in the middle with the left pane visible.
- The Find blueprints results page still opens and "← Back to library" still returns.

## Constraints

- Branch `feat/ui-redesign-b` off `master` `417b6d2`. Open a PR only; do not merge. Coding by a Grok Build cloud agent.
- No behaviour change outside layout and navigation. No Core logic change unless a pure layout helper is needed (then unit-test it).
- .NET Framework 4.8, C# 7.3. Standard WinForms plus existing owner-drawn controls. No third-party components. New `.cs` files need no csproj entry.
- Colours, fonts and buttons only from `Theme`. 8 px control gap, 12 px head gap.
- UI text says "select" / "selected", never "tick". Do not add the mock's "tick to filter".
- Every clickable control gives immediate visual feedback; loading keeps its banner and progress.
- Search boxes stay the shared `SearchBox`.
- Tests only in `%TEMP%\bpo-sandbox`; never the real `%APPDATA%\SpaceEngineers\Blueprints\local`; never `C:\Users\[UserName]\Tools\SETest`.
- GUI screenshot pass only because this phase is visual, off-screen, and never while the owner is using the PC unless he OKs it. Use `-NoDialogs` for the selftest while someone works at the PC.
- Do not publish. Publishing to `Tools\SEBlueprintOrganizer` happens only after the owner accepts the phase (running copy closed with `CloseMainWindow`, never killed).
- No personal names or usernames in files. Do not "fix" the existing username in `README.md` / `tools/publish.ps1` in this phase.
- Keep field names that tests read (`_tabButtons`, `_tabs`, `_grid`, `_scripts`, `_folders`, …) or update the tests on purpose and list each change.
- Small commits, one logical item each; no whole-file reformatting.

## Acceptance criteria

- [ ] The window shows the left pane (nav, Tools, Folders, Scripts), the middle, and a collapsed right pane; splitters drag; nothing overlaps at 1360 × 840, 1600 × 1000 and the minimum 1000 × 600.
- [ ] The top tab bar is gone; the five nav items switch pages; the active item has the accent bar and `Theme.Sel` background; Duplicates and Projections badges show the same counts as before.
- [ ] Guided cleanup is in the Tools group, not beside the nav items, and still opens Guided cleanup.
- [ ] Tools group opens Guided cleanup, Suggested families, Family rules and the Push and watch window.
- [ ] Tools, Folders and Scripts collapse and expand; collapsing gives the other sections more room.
- [ ] Library header: no absolute positioning; 8 px gaps and 12 px under the head hold on wide and narrow widths, with and without the script bar.
- [ ] **No feature lost:** every item in feature map sections A, B, C and D1-D8, D20, D22 is present and works from its new place; sections E, F and G still work as before. Walk the feature map and list each item with pass/fail in the dev report.
- [ ] Menus, banner, status strip, Abort, F5, Esc/Backspace from details all still work.
- [ ] Busy cursor clears after jobs on every page, including pages switched out during a job.
- [ ] Unit tests pass; `tools\bpo-selftest.ps1` passes; `bpo dialog-audit`, `layout-audit`, `cursor-audit` pass.
- [ ] GUI-shot pass runs and its shots are reviewed against mock B; changed checks are listed with the reason; new shots are numbered after the last existing one.
- [ ] No "tick"/"ticked" in new or changed UI text.
- [ ] `logic.md` section 2 (main window) is updated for the new layout, in the policy repo only if asked; otherwise list the needed change in the report.

### Known test checks that will need updating on purpose
- `tools/bpo-gui-shots.ps1` 1819-1826: "Guided cleanup is the first button on the left, before Library" → Guided cleanup is in the Tools group and not a nav item.
- 462-463: Projections tab order via `_tabButtons` → same order in the nav.
- 581-604: folder search placement and Scripts panel button order (Add project / Remove from list lowest) → same rules inside the left pane.
- 774: scripts hint above the find / Workshop buttons → still true until phase 04.
- `DialogAudit.HeadRowCheck` (line 29) for head rows: library head still meets the gap and alignment rules.

## Tests and selftest

1. Build Debug with msbuild (or `dotnet build` if it targets net48 on the build machine).
2. Unit tests: `tests\SEBlueprintOrganizer.Core.Tests\bin\Debug\SEBlueprintOrganizer.Core.Tests.exe`; report passed/failed counts.
3. `tools\bpo-selftest.ps1` (full; `-NoDialogs` only while someone is at the PC). Report pass/fail counts.
4. `tools\bpo-gui-shots.ps1 -Out <dir>`: shots of Library (no filter, folder selected, local script filter, Workshop filter), each other page from the nav, details page, collapsed sections, narrow window 1000 × 600. Add checks: nav active accent, badges, Guided cleanup in Tools, collapse toggles, header gaps.
5. Manual smoke on the sandbox: open every menu item, every Tools entry, collapse sections, resize.

## Report back

- Dev writes `docs/team/ui-redesign/phase-01-dev-report.md`: branch, commits, PR link, files changed, the feature-map walk (each item pass/fail), test commands and counts, GUI shots list, changed test checks with reasons, known gaps.
- The tester writes `docs/team/ui-redesign/phase-01-test-report.md`.
- The owner then checks the screenshots visually. Publish only after the owner accepts.

## Rules to follow

- SE-Policies: `universal/`, `roles/dev.md`, `teams.md`, `categories/coding/` (workflow, git, testing, definition-of-done, logic-docs, async-performance), `domains/frontend/ui-design.md`, `domains/desktop-cli/desktop-and-cli.md`, `domains/space-engineers/common-rules.md`, `domains/space-engineers/apps/README.md`, `projects/se-app-blueprint-organizer/` (README, app-build, app-runtime, app-ui, app-dialogs, app-families, testing).
