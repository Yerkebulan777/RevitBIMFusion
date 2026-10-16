# AutoDIM measurement, snapshots and visibility implementation plan

> For agentic workers: execute the three independent tasks with the dispatching-parallel-agents workflow. Preserve all pre-existing working-tree changes; root owns integration and the test project.

**Goal:** Implement all three candidates from architecture-review-20261016-115109.html without changing dimensioning behavior.
**Architecture:** Keep existing entry points and static thresholds. Share production fact construction with tests, move snapshot-history transitions behind one stateful module, and share visibility transitions between XML settings and WPF.
**Tech stack:** C# 14 / SDK 10, Revit 2019 net47, Revit 2023 net48, Revit 2026 net8.0-windows; xUnit net8.0.
**Spec:** User's “исправь все” approves all three candidates in the HTML report. This plan is implementation detail, not an additional approval gate.

## Constraints and review focus
- Preserve AppServices, no DI/MVVM; thresholds remain static (ADR 0001).
- Do not edit the user's pending merger/formula work or rewrite its assertions.
- Preserve projection units/directions, Grid exclusion, face deduplication and collision score.
- Preserve debug-vs-visibility semantics, drift accumulation, merge ancestry, drop/same/prev and repeated Draw calls.
- Preserve XML compatibility and independent Dimensions category; enabling debug never enables shown.
- Do not commit, push, deploy or launch Revit.

## Task 1: production measurement facts
Ownership: DimensionReferenceCounter.cs, new Services/DimLineMeasurement.cs, WinnerHostStubs.cs measurement substitute, new DimLineMeasurementTests.cs.
- [x] Add failing tests for production projection, Grid/dedup, invalid geometry/collisions and measured shared faces.
- [x] Share the fact transformation used by production Scored and the controlled test counter; preserve Fresh ordering.
- [x] Run focused tests RED then GREEN; retain existing merger scenarios.

## Task 2: snapshot history
Ownership: DimLineJournal.cs, new Core/DimLineSnapshots.cs, new DimLineSnapshotsTests.cs.
- [x] Add failing sequence tests for debug filtering, drift, absorption, independent room/perimeter snapshots and repeat draws.
- [x] Move comparison history into DimLineSnapshots; keep rendering, category changes and ElementId substitution in the journal.
- [x] Run focused tests RED then GREEN; preserve externally visible journal output.

## Task 3: visibility transitions
Ownership: DimensionAlgorithmSettings.cs, new Core/DimensionVisibility.cs, DimensionSettingsRows.cs, DimensionSettingsWindow.xaml.cs, new DimensionVisibilityTests.cs.
- [x] Add failing tests for last-debug clearing, debug enable without showing, journal-only stage, ordering reset and load/save consistency.
- [x] Share visibility state/transition rules across settings and WPF with the smallest surface; no new framework.
- [x] Run focused and existing settings tests RED then GREEN.

## Integration (root)
- [x] Add new pure source files to AutoDimensionModule.Tests.csproj; integrate stub needs without overlapping workers.
- [x] Update CONTEXT.md and affected algorithm docs alongside the code.
- [x] Review diff against initial working tree; run full tests and Debug.R19/R23/R26 builds with warnings as errors.
- [x] Run GitNexus detect_changes(scope all), resolve incomplete/truncated results, and review impacted flows.
- [x] Report actual validation and any Revit-only limit.

## Validation record

- Baseline: 1348/1348 tests passed.
- New measurement tests: 10 assertion failures RED, then GREEN.
- New snapshot sequence tests: 8 assertion failures RED, then GREEN.
- New visibility transition tests: 7 assertion failures RED, then GREEN.
- Final integrated suite: 1373/1373 passed with -warnaserror.
- AutoDimensionModule builds Debug.R19, R23, R24, R25, R26: zero warnings/errors, DeployAddin=false.
- Independent scoped review: no actionable findings; pre-existing merger/formula work excluded.
- git diff --check passed.
- Existing synthetic merger fixtures retain their conditional density/packing input assumptions; acquired-face regressions exercise the shared full production transformation.
- No commit, push, deployment or live Revit/WPF run.
- GitNexus index refreshed: 5056 nodes / 17216 edges. detect_changes(all): 102 changed symbols, 44 affected flows, critical overall risk (includes pre-existing user changes), no partial/truncated result flags. New untracked module entry points separately confirmed with context: Scored has production and test callers, Drain has journal and sequence-test callers, Categories has XML/WPF and test callers. Analyzer process catalog is capped, so flow enumeration is not exhaustive.
