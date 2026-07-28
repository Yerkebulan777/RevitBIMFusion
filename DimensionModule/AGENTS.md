# DimensionModule — AI Agent Guide

> [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md). Algorithm: [`Docs/AutoDimension-Walls.md`](../Docs/AutoDimension-Walls.md).

Auto-dimension chains on Floor Plan along exterior wall faces, grouped by collinearity.

**Pitfalls / rejected approaches:** [`Docs/AutoDimension-Walls.md` → некорректности](../Docs/AutoDimension-Walls.md#известные-некорректности-и-отвергнутые-подходы).

## Structure

```text
Core/PlanDimensionCoordinator.cs     — orchestration + transaction
Services/PlanViewElementCollector.cs — view perimeter elements (incl. hidden)
Services/PerimeterElementFinder.cs   — grid + flood-fill «снаружи» perimeter filter
Services/WallExteriorGeometry.cs     — GetSideFaces for DimensionService
Services/WallCollinearClusterer.cs   — direction + collinear runs (gap 200 mm)
Services/DimensionService.cs         — chain per cluster (OffsetMm = 1000 mm)
```

## Entry

- Ribbon: `AutoDimensionCommand` → `ActiveView` only
- **Not in Worker**
- Log: `Logs/DIMENSION/{DocumentName} DIMENSION.log`

## Constraints

- `ViewPlan`; walls by **view** (`CollectElements(view.Id)`), без фильтра `GenLevel`; crop box отключается в `PrepareCategoryVisibility`
- Room separation **игнорируется** полностью (не в grid, не в периметр)
- Perimeter = grid + flood-fill «снаружи» (`GridFloodFill`): стена периметрная iff probe-ячейка за её `Orientation`-гранью достижима flood-fill с границы сетки. Не зависит от формы здания (L/балкон/двор); внутренние перегородки отбрасываются автоматически (комната недостижима)
- Chain line side = building centroid + `GetSideFaces` (not first wall `Orientation`)
- Кривые стены не размечаются в `WallCollinearClusterer` (только `Line`); в grid их футпринт тесселлируется (`Curve.Tessellate()`) в seal-only отрезки — запечатывают grid, не участвуют в классификации
- `MarkRectOccupied` штампует истинную форму (дистанция-до-отрезка = капсула), не bbox; нет фильтра по толщине стены — тонкие/безтолщинные (curtain wall) тоже запечатывают grid (min halfWidth = cellSize/2)
- План устранения оставшихся дефектов классификации: [`Docs/ExteriorWallDetection.md`](../Docs/ExteriorWallDetection.md)

## Add Parameter

Extend `PlanDimensionCoordinator.Execute` → pass through collector / finder / `DimensionService`.
