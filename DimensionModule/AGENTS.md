# DimensionModule — AI Agent Guide

> Code conventions and priorities: [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md).

Automatically places dimension chains on a Floor Plan view along exterior wall faces selected by proximity to extreme grids. One algorithm, one coordinator.

## Structure

```text
DimensionModule/
├── Core/
│   ├── DimensionResult.cs            # Success(chainsCreated)/Failure(message) — returned by Execute
│   └── PlanDimensionCoordinator.cs   # preflight (Floor Plan, has Grids/Walls) + orchestration + transaction
└── Services/
    ├── GridDirectionClusterer.cs     # groups Grid elements by direction (clustering, supports skewed grids)
    ├── ExtremeGridFinder.cs          # extreme grids = min/max projection onto perpendicular per cluster
    ├── WallGridMatcher.cs            # walls parallel to and within tolerance of a single grid axis
    └── DimensionService.cs           # dimension chain along exterior wall faces
```

## Algorithm

Grids define the building extent, not their endpoints (grids may extend beyond the plan). One dimension chain is built **per individual extreme grid** (per exterior axis), never merged across grids:

1. `GridDirectionClusterer.Cluster` — buckets grids by canonical direction in XY (`VectorHelper.CanonicalGridDirection` + `XYZ.AngleTo`, 5° tolerance). Curved grids are skipped. Supports rectangular, L/T/U, and skewed-axis layouts.
2. `ExtremeGridFinder.Find` — per cluster, picks min/max projection of grid point onto the perpendicular axis → 2 extreme grids per direction (4 for orthogonal building, 6+ for skewed). Returns a flat list of extreme grids.
3. `PlanDimensionCoordinator.Execute` iterates that flat list one grid at a time. For each grid: `WallGridMatcher.Find` filters walls from the view against just that grid (`VectorHelper.IsParallel(wallDir, gridDir)` and `VectorHelper.DistanceToLine(wallMid, gridLine, gridDir) ≤ 1000 mm`), then one chain is built via `DimensionService.TryCreateChain(doc, view, walls, gridLine, logger)`.

`Execute` returns a `DimensionResult` (`IsSuccess`, `Message`, `ChainsCreated`) instead of swallowing outcome internally: `Failure(message)` on the grid-count precondition or a caught exception, `Success(chainsCreated)` otherwise (`chainsCreated` may be 0 — that's still success, just nothing matched). `AutoDimensiondHandler` maps this straight onto its `Result`/`out string message` contract.

`DimensionService.TryCreateChain` derives `wallAxis` itself from `gridLine` (`VectorHelper.CanonicalGridDirection(gridLine.Direction)` — single source of truth, not passed in by the caller) and runs the dimension line **parallel to the grid axis** (`wallAxis`), not perpendicular to it:
- Resolves each wall's exterior face via `HostObjectUtils.GetSideFaces(wall, ShellLayerType.Exterior)` and projects its midpoint onto `wallAxis` to order entries and compute the chain's span along the axis.
- `outwardAxis = XYZ.BasisZ.CrossProduct(wallAxis)` (in-plane 90° rotation) is used only to push the dimension line outward from the grid — the sign (which side is "outside") comes from `Wall.Orientation` (Revit's flip-aware exterior normal) dotted with `outwardAxis`.
- The dimension line's base point is reconstructed on the grid axis itself (`wallAxis`/`outwardAxis` form an orthonormal XY basis), then offset outward by `DimensionService.OffsetMm` (1200 mm) — anchored to the grid, not to `view.Origin`.

v1 limitations: no view-selection parameter (ribbon uses `ActiveView`), no de-duplication of previously placed auto-dimensions, curved grids/walls are skipped, fixed offset constant (`DimensionService.OffsetMm = 1200.0`) — no configurable parameters yet.

## Entry Points

- Ribbon only: `AutoDimensionCommand` (`RevitBIMFusion/Commands/Dispatched/`) — operates on `ActiveUIDocument.ActiveView`. Not reachable from the Worker/TaskFile pipeline — `WorkerCommandHandler` has no `DIMENSION` command, and `TaskExecutor` has no dependency on `PlanDimensionCoordinator`. Keep it that way: auto-dimensioning is an interactive-only operation.

## Add a Direction/Offset Parameter

There is no request type yet — `PlanDimensionCoordinator.Execute(ViewPlan view)` takes only the view. To add a configurable parameter (e.g. a non-default offset):

1. Add it as a parameter on `PlanDimensionCoordinator.Execute` (or introduce a `DimensionRequest` record in `Core/` once there's more than one optional field to thread through).
2. Pass it down to `DimensionService.TryCreateChain` (replacing the `OffsetMm` constant) or `WallGridMatcher.Find` (replacing the proximity constant), whichever it affects.
