# Status: SE Blueprint Organizer: recipe automation

## Current state

Waiting

Six-phase recipe automation plan, approved 2026-12-30. The version is the git commit hash only, and each script's own build stamps it. Phase 1 (the version stamp) is in Grid Systems PR #2. Phases 2–3 (scanner, required/optional inference, the Review recipe screen, drift warning, CLI) are done in PRs #2 and #3. They were published locally as 05e2209 on 2026-12-30 with 1,541 tests passing. Phases 4–6 have not started: version-aware checks that read `GS:` stamps, learning required/optional from blueprints, and reading Workshop script versions.

Known gaps:
- AMSM misses TxTicks, BeaconIntervalTicks, MotherClearanceMargin and HoverDistance.
- AMSW misses ChannelTag and DockSettleTicks.
- The generated Railgun GAU recipe has no Custom Data.
- The scan summary count differs from the review count.

Open PRs (stacked, so merge #2 first):
- #2 Recipe scanner, `cursor/recipe-scanner-7fe8` into `master` (67444ec).
- #3 Required/optional and review screen, `cursor/recipe-review-dc9f` into `cursor/recipe-scanner-7fe8` (05e2209).

Local clone (not committed; never touch): it is on `guided-cleanup`, which is already in `master`. It has an uncommitted `tools/bpo-selftest.ps1`, untracked `src/SEBlueprintOrganizer.7z` and `src/SEBlueprintOrganizer/README- publish.txt`, and `stash@{0}`. The local branches `bp-organizer` and `legacy-test-runner` are merged into `master`.

Policy docs: SE-Policies `policy/recipe-automation` (b0754e9, 3 commits, local only, not pushed).

Related idea: test-ready blueprint export (`ideas/space-engineers.md` in SE-Policies).

## Next step

The user opens the published build, runs Review recipe on two scripts (for example Combat Systems and Railgun GAU), and notes anything wrong. This takes about 20 minutes.

## Open decisions

- Whether to fix the known gaps before merging or in the first slice of phase 4. Technical call for the analyst; the lean is to fix them before merging.

## Waiting on

- The user: trying build 05e2209.
- The user: merging PR #2, then PR #3.

## How to resume

After the user's feedback, fix the known gaps, merge #2 and then #3, push `policy/recipe-automation`, and start phase 4.

## Last updated

2027-01-01
