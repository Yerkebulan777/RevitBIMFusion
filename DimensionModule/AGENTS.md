# DimensionModule — AI Agent Guide

> [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md). Algorithm (RU): [`Docs/AutoDimension-Walls.md`](../Docs/AutoDimension-Walls.md).

Auto-dimension chains on Floor Plan along exterior wall faces, grouped by collinearity.

**Перед правкой периметра или линии размера** — прочитать [`Docs/AutoDimension-Walls.md` → «Известные некорректности и отвергнутые подходы`](../Docs/AutoDimension-Walls.md#известные-некорректности-и-отвергнутые-подходы).

## Structure

```text
Core/PlanDimensionCoordinator.cs    — preflight + orchestration + transaction
Services/ExteriorWallFinder.cs      — seed bands + iterative hull + band fill
Services/WallExteriorGeometry.cs    — GetSideFaces for DimensionService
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
- Perimeter: seed (min/max bands) → hull growth → collinear fill — см. docs
- Hull outer face: **centroid-based** (not `Wall.Orientation`)
- Chain line side: **building centroid** + `GetSideFaces` center (not first wall `Orientation`)
- **Do not** use: hull on all walls, `IsOutwardFacing2D` alone, cull «middle bands», `WallType.Function` (unless explicitly requested)

## Add Parameter

Extend `PlanDimensionCoordinator.Execute` (or add `DimensionRequest` record) → pass to `DimensionService` / `WallCollinearClusterer` / `ExteriorWallFinder`.
