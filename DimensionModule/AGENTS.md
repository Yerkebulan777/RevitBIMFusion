# DimensionModule — AI Agent Guide

> [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md). Algorithm (RU): [`Docs/AutoDimension-Walls.md`](../Docs/AutoDimension-Walls.md).

Auto-dimension chains on Floor Plan along exterior wall faces, grouped by collinearity.

## Structure

```text
Core/PlanDimensionCoordinator.cs    — preflight + orchestration + transaction
Services/ExteriorWallFinder.cs      — concave hull perimeter filter
Services/WallCollinearClusterer.cs  — direction + collinear runs (gap 200 mm)
Services/DimensionService.cs        — chain per cluster (OffsetMm = 1000 mm)
```

## Entry

- Ribbon: `AutoDimensionCommand` → `ActiveView` only
- **Not in Worker** — no `DIMENSION` in `TaskExecutor`
- Log: `Logs/DIMENSION/{DocumentName} DIMENSION.log` (`AutoDimensiondHandler` calls `LogManager.Initialize`)

## Constraints

- Floor Plan with ≥2 perimeter walls; curved walls skipped
- Fixed offset/gap constants; no de-duplication of existing dimensions
- Perimeter = concave hull + связность наружных углов (3 м, no `WallType.Function`)

## Add Parameter

Extend `PlanDimensionCoordinator.Execute` (or add `DimensionRequest` record) → pass to `DimensionService` / `WallCollinearClusterer` / `ExteriorWallFinder`.
