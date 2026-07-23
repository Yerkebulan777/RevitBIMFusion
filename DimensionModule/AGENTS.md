# DimensionModule — AI Agent Guide

> [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md). Algorithm: [`Docs/AutoDimension-Walls.md`](../Docs/AutoDimension-Walls.md).

Auto-dimension chains on Floor Plan along exterior wall faces, grouped by collinearity.

**Pitfalls / rejected approaches:** [`Docs/AutoDimension-Walls.md` → некорректности](../Docs/AutoDimension-Walls.md#известные-некорректности-и-отвергнутые-подходы).

## Structure

```text
Core/PlanDimensionCoordinator.cs    — orchestration + transaction
Services/PlanViewElementCollector.cs — view perimeter elements (incl. hidden) + room separation
Services/PerimeterElementFinder.cs   — concave hull perimeter filter
Services/WallExteriorGeometry.cs    — GetSideFaces for DimensionService
Services/WallCollinearClusterer.cs  — direction + collinear runs (gap 200 mm)
Services/DimensionService.cs        — chain per cluster (OffsetMm = 1000 mm)
```

## Entry

- Ribbon: `AutoDimensionCommand` → `ActiveView` only
- **Not in Worker**
- Log: `Logs/DIMENSION/{DocumentName} DIMENSION.log`

## Constraints

- `ViewPlan`; walls by **view** (`CollectElements(view.Id)`), без фильтра `GenLevel`; crop box отключается в `PrepareCategoryVisibility`
- Room separation → hull points only, not dimension references
- Perimeter = concave hull + `SegmentOnBoundary2D` / `DistanceToBoundary2D` по точкам `Location`
- Chain line side = building centroid + `GetSideFaces` (not first wall `Orientation`)
- Concave hull по `Location` (Line + `Tessellate` для дуг); кривые стены не размечаются в `WallCollinearClusterer` (только `Line`)

## Add Parameter

Extend `PlanDimensionCoordinator.Execute` → pass through collector / finder / `DimensionService`.
