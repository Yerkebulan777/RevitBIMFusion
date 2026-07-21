# DimensionModule — AI Agent Guide

> Code conventions and priorities: [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md).

Automatically places two dimension chains on a Floor Plan view: grids (outer) and exterior wall faces (inner). No ribbon-independent processors — one algorithm, one coordinator.

## Structure

```text
DimensionModule/
├── Core/
│   ├── DimensionRequest.cs           # UIDocument + target ViewPlan
│   ├── DimensionResult.cs            # Success()/Failure(message)
│   └── PlanDimensionCoordinator.cs   # preflight (Floor Plan, has Grids/Walls) + orchestration + transaction
└── Services/
    ├── GridDirectionGrouper.cs   # groups Grid elements into Horizontal/Vertical relative to the view
    ├── GridDimensionService.cs   # outer chain: grids
    └── WallDimensionService.cs   # inner chain: exterior wall faces
```

## Algorithm

Two orthogonal chains built relative to the **view's local axes** (`View.RightDirection`/`UpDirection`), not global project north, so the result is correct on a rotated plan. `GridDirectionGrouper` buckets grids by comparing their direction to `view.RightDirection` (`VectorHelper.IsParallel`, `RevitUtils.Helpers`). `WallDimensionService` buckets walls the same way and resolves each wall's exterior face via `HostObjectUtils.GetSideFaces(wall, ShellLayerType.Exterior)`.

v1 limitations: no view-selection parameter (ribbon uses `ActiveView`), no de-duplication of previously placed auto-dimensions, curved grids/walls are skipped, fixed offset constants (`GridDimensionService.OffsetMm`, `WallDimensionService.OffsetMm`) — no configurable parameters yet.

## Entry Points

- Ribbon only: `AutoDimensionCommand` (`RevitBIMFusion/Commands/Dispatched/`) — operates on `ActiveUIDocument.ActiveView`. Not reachable from the Worker/TaskFile pipeline — `WorkerCommandHandler` has no `DIMENSION` command, and `TaskExecutor` has no dependency on `PlanDimensionCoordinator`. Keep it that way: auto-dimensioning is an interactive-only operation.

## Add a Direction/Offset Parameter

1. Add the field to `DimensionRequest` (Core).
2. Thread it through `PlanDimensionCoordinator.Execute` to the relevant service.
