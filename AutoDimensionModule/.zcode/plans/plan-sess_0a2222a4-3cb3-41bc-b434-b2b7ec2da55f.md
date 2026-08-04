# Candidate №2 — Consolidate the perimeter contour into one module

## Decision
- **Shape**: New `PerimeterContour` module, full consolidation (your pick). Owns merger + closer + threshold translation + Revit Line construction.
- **Finder**: Emits raw (un-merged) wall + column axis segments; the contour module merges them (your pick). `PerimeterFindResult.WallContourSegments` field removed.

## Current friction (being removed)
- Merger called in `PerimeterElementFinder.MergeContourSegments` (step 1); closer in `PerimeterContourBuilder.Build` (step 1c) — two Services files, two pipeline stages.
- mm→foot translated twice: `PerimeterContourBuilder` static ctor (5 thresholds) + `PerimeterElementFinder.MergeContourSegments` (2 thresholds).
- 7 positional doubles into `WallContourRayCloser.Close`.
- `PerimeterFindResult` carries merged segments as cargo between stages.

## Files

### New — `AutoDimensionModule/Services/PerimeterContour.cs`
The deep module. Single entry:
```csharp
internal static BuildResult Build(
    IReadOnlyList<WallContourSourceSegment> rawWallSegments,
    IReadOnlyList<WallContourSourceSegment> rawColumnAxisSegments,
    View view, ILogger? logger)
```
Pipeline inside (reads top-to-bottom):
1. Merge: `WallContourSegmentMerger.MergeCollinearOverlapping(rawWall + rawColumn, perp, gap)` — moved here from `PerimeterElementFinder`.
2. Close: `WallContourRayCloser.Close(merged, ...)` — moved here from `PerimeterContourBuilder`.
3. Build Revit `Line`s (contour + hang) — moved here from `PerimeterContourBuilder`.

Carries a private `PerimeterContourThresholds` record (mm source values from `DimensionThresholds`, mm→foot done **once** in a static ctor). Replaces 7 positional doubles + 2 duplicate translation sites.

Keeps the existing nested `BuildResult` record (same shape + add `ColumnAxisInputCount` so the log line in `PerimeterDimensionService` still works). Reuses all current private helpers verbatim, moved from `PerimeterContourBuilder`: `ToRevitContourLines`, `ToRevitHangLines`, `IsParallelToWall`, `TryCreateLine`, `LogHangInfo`.

### Edit — `AutoDimensionModule/Services/PerimeterElementFinder.cs`
- `FindPerimeterElements`: stop calling `MergeContourSegments`. Pass the two raw lists (`CollectWallContourSegments`, `CollectColumnAxisSegments`) straight into `PerimeterFindResult`.
- Delete `MergeContourSegments` (L405-424) — its logic moves to `PerimeterContour.Build`.
- `PerimeterFindResult` construction (L55, L79): new shape (see below).

### Edit — `AutoDimensionModule/Services/PerimeterFindResult.cs`
```csharp
public sealed record PerimeterFindResult(
    List<Element> Elements,
    IReadOnlyList<WallContourSourceSegment> RawWallSegments,        // was: WallContourSegments (merged)
    IReadOnlyList<WallContourSourceSegment> ColumnAxisSegments);     // kept: raw, for the count + merge input
```
`WallContourSegments` (merged) field removed; the merge now happens in `PerimeterContour`. `ColumnAxisSegments` stays raw (input to merge + its `.Count` was used in the log line).

### Delete — `AutoDimensionModule/Services/PerimeterContourBuilder.cs`
All logic folds into `PerimeterContour`. File removed.

### Edit — `AutoDimensionModule/Services/PerimeterDimensionService.cs`
- `DrawDebugLines`: calls `PerimeterContour.Build(perimeter.RawWallSegments, perimeter.ColumnAxisSegments, view, logger)`.
- `LogDebugContourSummary`: `perimeter.ColumnAxisSegments.Count` → `result.ColumnAxisInputCount` (carried in `BuildResult` so the service doesn't reach into the finder's result).
- Otherwise unchanged — stays a pure draw shell (per-line SubTransaction isolation).

### No change
- `PlanDimensionCoordinator` — calls the same `PerimeterDimensionService.DrawDebugLines`, same `PerimeterFindResult`. Unaffected.
- `WallContourRayCloser`, `WallContourSegmentMerger`, `SegmentMergePredicate` — unchanged.
- GeometryUtils tests — unchanged (60 stay green).

## Verification
1. `dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj` — 60 tests, still green (regression net for the geometry the contour module calls).
2. `dotnet build AutoDimensionModule/AutoDimensionModule.csproj -c Debug.R25` — 0 warnings, 0 errors.
3. `dotnet build AutoDimensionModule/AutoDimensionModule.csproj -c Debug.R23` — net48 also clean.
4. `WallContourRayCloserTests` + `WallContourSegmentMergerTests` (16 tests) lock the two algorithms the new module calls — if the consolidation rewired anything wrong, they catch it.

## Why this is the right level of risk
- **No algorithm changes**: merger, closer, and Line-construction logic move verbatim. The `BuildResult` shape is preserved (one field added).
- **One contract change**: `PerimeterFindResult.WallContourSegments` → `RawWallSegments` (un-merged). Only reader was `PerimeterContourBuilder` (being deleted); the new module reads `RawWallSegments` and merges itself.
- **Log line preserved**: `ColumnAxisSegments.Count` was the only cross-field read; it moves into `BuildResult.ColumnAxisInputCount`.
- **7 positional doubles and duplicated mm→foot are gone** — one threshold record, translated once.

## What this does NOT do
- Does not touch the room-boundary pipeline (candidate №6, deferred).
- Does not change `PlanDimensionCoordinator`'s orchestration.
- Does not add new tests — the contour module is internal and Revit-bound; its behavior is locked by the existing GeometryUtils tests on the algorithms it calls. A future `AutoDimensionModule.Tests` with Revit fixtures would cover the integration; out of scope here.

Estimated change: +1 file (PerimeterContour, ~200 LOC, mostly moved), -1 file (PerimeterContourBuilder), ~20 LOC deleted from PerimeterElementFinder. Net: ~same LOC, but one cohesive module instead of two half-wired Services + a cargo DTO.