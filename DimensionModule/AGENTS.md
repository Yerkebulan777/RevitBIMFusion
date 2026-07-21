# DimensionModule — AI Agent Guide

> Code conventions and priorities: [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md).

Automatically places dimension chains on a Floor Plan view along exterior wall faces selected by proximity to extreme grids. One algorithm, one coordinator.

## Structure

```text
DimensionModule/
├── Core/
│   ├── DimensionRequest.cs           # UIDocument + target ViewPlan
│   ├── DimensionResult.cs            # Success()/Failure(message)
│   └── PlanDimensionCoordinator.cs   # preflight (Floor Plan, has Grids/Walls) + orchestration + transaction
└── Services/
    ├── GridDirectionClusterer.cs     # groups Grid elements by direction (clustering, supports skewed grids)
    ├── ExtremeGridFinder.cs          # extreme grids = min/max projection onto perpendicular per cluster
    └── DimensionService.cs           # dimension chain along exterior wall faces
```

## Algorithm

Grids define the building extent, not their endpoints (grids may extend beyond the plan). For each cluster of near-parallel grids:

1. `GridDirectionClusterer.Cluster` — buckets grids by canonical direction in XY (`VectorHelper.CanonicalGridDirection` + `XYZ.AngleTo`, 5° tolerance). Curved grids are skipped. Supports rectangular, L/T/U, and skewed-axis layouts.
2. `ExtremeGridFinder.Find` — per cluster, picks min/max projection of grid point onto the perpendicular axis → 2 extreme grids per direction (4 for orthogonal building, 6+ for skewed).
3. `PlanDimensionCoordinator.WallsNearGrids` — filters walls from the view: `VectorHelper.IsParallel(wallDir, gridDir)` and `VectorHelper.DistanceToLine(wallMid, gridLine, gridDir) ≤ 1000 mm`. One chain per cluster via `DimensionService.TryCreateChain(doc, view, walls, wallAxis, logger)`.

`DimensionService.TryCreateChain` derives `chainDirection` as `XYZ.BasisZ.CrossProduct(wallAxis)` (in-plane 90° rotation), resolves each wall's exterior face via `HostObjectUtils.GetSideFaces(wall, ShellLayerType.Exterior)`, and projects midpoints onto `chainDirection`.

v1 limitations: no view-selection parameter (ribbon uses `ActiveView`), no de-duplication of previously placed auto-dimensions, curved grids/walls are skipped, fixed offset constant (`DimensionService.OffsetMm = 1000.0`) — no configurable parameters yet.

## Entry Points

- Ribbon only: `AutoDimensionCommand` (`RevitBIMFusion/Commands/Dispatched/`) — operates on `ActiveUIDocument.ActiveView`. Not reachable from the Worker/TaskFile pipeline — `WorkerCommandHandler` has no `DIMENSION` command, and `TaskExecutor` has no dependency on `PlanDimensionCoordinator`. Keep it that way: auto-dimensioning is an interactive-only operation.

## Add a Direction/Offset Parameter

1. Add the field to `DimensionRequest` (Core).
2. Thread it through `PlanDimensionCoordinator.Execute` to the relevant service.
