# Plan: SE Blueprint Organizer UI redesign (mockup B, "library plus details")

Draft by the analyst. Not committed. Base: `master` at `417b6d2`. Feature map: `feature-map.md`.

## Vision

The owner picked mockup B. The main window becomes three panes:
- **Left:** navigation (Library, Duplicates, Projections, History, Publish) with count badges and an accent bar on the active item; a Tools group (Guided cleanup, Suggested families, Family rules, Push and watch); folders with search; a compact Scripts filter with its actions. Sections collapse so the folder list keeps room.
- **Middle:** the library list with thumbnails, family groups and multi-select. Folder and changed date go under the name, status becomes coloured chips, the active script filter is a removable chip, and a selection bar carries the bulk actions.
- **Right:** a details pane for the selected blueprint with tabs Overview / Notes / Scripts & recipe / Actions, a recipe check (ok / missing / optional) with one Apply recipe, and actions in a two-column grid (primary highlighted, destructive styled apart). "Open details" keeps the full page.

Nothing is dropped. Spacing stays 8 px between controls and 12 px under head rows; colours come from `Theme`; standard WinForms plus the existing owner-drawn controls; no third-party components. Fixes: Guided cleanup no longer looks like a tab, the hand-positioned library header moves to layout panels, the Scripts panel clutter goes, search boxes are clearly labelled, and hint texts that explain odd clicks are replaced by clearer controls. The owner checks each phase visually.

## Scope

- In: the main window shell, left pane, library list, details pane, Scripts filter, labels and hints; later the other four pages in the same style.
- Out: dialog internals, CLI, Core behaviour, recipe logic, the Push and watch window. Restyling Duplicates / Projections / History / Publish beyond navigation is a later phase.

## Working rules for every phase

- Branch `feat/ui-redesign-b` off `master` `417b6d2` (one branch, one PR per phase stacked on it, or one PR for the branch). Coding by Grok Build cloud agents. Open PRs only; no merges.
- Tests run only in the `%TEMP%\bpo-sandbox`; never the real `%APPDATA%\SpaceEngineers\Blueprints\local`; never `C:\Users\[UserName]\Tools\SETest`.
- UI wording "select" / "selected", never "tick". Buttons give immediate visual feedback; background work shows progress.
- Checks per phase: unit tests, `tools\bpo-selftest.ps1`, and for visual phases `tools\bpo-gui-shots.ps1 -Out <dir>` with new shots numbered after the last. The GUI pass runs off-screen, and never while the owner is using the PC unless he OKs it.
- After the owner accepts a phase, publish with `tools\publish.ps1` to `Tools\SEBlueprintOrganizer`; a running copy is closed with `CloseMainWindow`, never killed, then reopened.
- No personal names or usernames in repo files (`C:\Users\[UserName]`, `%APPDATA%`). Note: `README.md` line 40 and `tools/publish.ps1` line 9 already contain a real username; not part of this work, but worth a separate cleanup.
- Small fixes are batched into one round per phase.
- Each phase updates the feature map status and the logic file (`logic.md` section 2) for changed behaviour.
- One phase at a time; the next starts only after a clean test report and the owner's visual OK.

## Phases

| # | Goal | Done when |
|---|---|---|
| 01 | **Shell and left pane.** Three-pane layout with splitters; library header rebuilt with layout panels; top tab bar replaced by left nav with badges and accent bar; Tools group incl. Guided cleanup; Folders and Scripts sections moved into the left pane as they are; sections collapsible; folder hint removed. Other pages open from the nav with the left pane kept. Right pane present but collapsed (placeholder). | Nav switches all five pages; every left-pane control from the feature map is present and works; header uses no absolute positions; unit tests, selftest and GUI pass green (updated checks listed); owner OK on screenshots. |
| 02 | **Library list.** Folder and changed date under the name; status chips; removable script-filter chip; selection bar with the bulk actions (Update all selected, Static test selected, Select all, Select none, More ▾ = row menu); thumbnails and family groups kept; Tags column kept. | List matches mock B; both selection models still reach every bulk action; sorting still works; checks green; owner OK. |
| 03 | **Details pane.** Right pane opens for the selected row: header (thumbnail, name, meta, chips, Open details), tabs Overview / Notes / Scripts & recipe / Actions, recipe check with one Apply recipe, two-column action grid, destructive actions styled apart. Full details page stays via Open details / double-click / Enter. Unsaved-notes prompt on selection change. | Every details feature (feature map E1-E11) reachable; only one Apply recipe; checks green; owner OK. |
| 04 | **Scripts filter compaction and wording.** Compact Scripts section; actions in one or two rows with a "…" menu for the three Workshop list actions; labelled search boxes; remove the scripts hint and replace the odd click behaviour with a clearer control; caption says "select". | Scripts section matches mock B; every script action reachable; no "tick" in UI text; checks green; owner OK. |
| 05 | **Wrap-up and visual check.** Compare against mock B at 1600 × 1000 and at the minimum size; feature map fully checked; batched leftovers; docs and logic file; propose the redesign as the reference for an app consistency rule. | Full GUI pass reviewed; feature map has no open item; owner OK. |
| 06 (later) | **Other pages.** Restyle Duplicates, Projections, History, Publish in the same style (head rows, chips, selection bars). | Separate plan. |

Phase 04 can swap with 03 if the owner prefers the left pane finished first; they do not depend on each other.

## Risks

- **Large partial class.** `OrganizerForm` is split over `OrganizerForm.cs` (1640 lines), `OrganizerViews.cs`, `OrganizerScripts.cs`, `OrganizerListFixes.cs` and others, with fields shared across files. Mitigation: move controls, don't rewrite logic; keep field names so existing handlers and reflection in tests still find them.
- **Tests read private fields and positions.** `tools/bpo-gui-shots.ps1` reads `_tabButtons`, `_tabs` and checks "Guided cleanup is the first button on the left, before Library" (line 1826), tab order (462), scripts panel button order (597), hint position (774), search row placement (581). `DialogAudit` builds `OrganizerForm` for head-row checks. Each phase lists the checks it changes and updates them on purpose, never deletes them silently.
- **Code-only layout, no designer.** All layout is in code; dock order depends on add order. Use `TableLayoutPanel` / `FlowLayoutPanel` / `SplitContainer` and `HeadLayout`.
- **DPI scaling.** The app declares no DPI awareness (no manifest, no dpi setting found), so Windows bitmap-scales it; owner-drawn rows use fixed pixel heights. Keep fixed sizes in the same units as today; check at the owner's scaling in the visual check.
- **Narrow windows.** Mock is 1600 × 1000; the app opens at 1360 × 840, minimum 1000 × 600. Left 264 + right 392 leaves little for the list at 1000 px. Rule: right pane collapses below a width threshold or by a toggle; left pane has a minimum.
- **Performance with big libraries.** Owner-drawn chips and two-line rows repaint more; thumbnails are lazy today. Keep painting simple, avoid rebuilding rows on selection change, measure rebuild time on the sandbox.
- **Owner-drawn control reuse.** Scripts list (`DrawSideItem`), check boxes (`Checks`), `CdTabStrip`, `SearchBox`, `ComboFrame`, `FilterBar`. Reuse them; new nav items and chips should be owner-drawn in the same style, with colours from `Theme`.
- **Two selection models in the library.** The check box column (only with a local script filter) feeds "Update all selected" / "Static test selected"; the highlighted rows feed the row menu. Mock shows check boxes always and "2 selected". Phase 02 must not break either path.
- **Busy cursor and tab switching.** `ShowTab` and `ResetBusyCursors` assume tab panels are swapped in `_content`; keep that contract.
- **Details page state.** The full details page replaces the library in `_content`; the pane must share the same load/save code without two editors fighting over unsaved notes.

## Decisions (technical, for decisions.md)

- D-R1: Phase 01 moves the Scripts panel into the left pane unchanged; compaction waits for phase 04. Left pane default width about 300 px until then.
- D-R2: Phase 01 creates the right pane collapsed, with a placeholder; phase 03 fills it.
- D-R3: Keep `_tabButtons` and `ShowTab` as the navigation mechanism; nav items replace the tab buttons visually.
- D-R4: Collapsed-section state is a UI preference in `settings.json` (like `DialogPlaces`), optional for phase 01.
- D-R5: Mock text "tick to filter" becomes "select to filter".

## Open questions

1. **Tags column:** mock B drops it. Recommend keeping the Tags column in phase 02, because nothing should be dropped.
2. **Script row sub-line** (recipe / review / drift / build): mock shows one line. Recommend keeping the sub-line, or moving it to the tooltip only if the owner prefers the compact look.
3. **Library check boxes:** always visible (mock) or only with a local script filter (today)? Recommend always visible in phase 02, with Select all / Select none acting on them, and keeping the highlighted-row selection for the row menu.
4. **Details pane on click:** should a single click fill the pane while double-click opens the full page? Recommend yes.
5. **Narrow window:** collapse the details pane automatically below about 1200 px? Recommend yes, with a toggle to reopen it.
6. **Default window size:** raise the default from 1360 × 840 toward 1600 × 1000 (the mock size) when the screen allows? Recommend yes in phase 03, when the third pane gets content.
