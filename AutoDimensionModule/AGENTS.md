# AutoDimensionModule — AI Agent Guide

> [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md). Algorithm: [`Docs/AutoDimension.md`](../Docs/AutoDimension.md).

Auto-dimension chains on Floor Plan along exterior wall faces, grouped by collinearity.

**На этом этапе:** расстановка размеров убрана, команда только выделяет наружные стены на активном виде (см. git-историю до этого коммита, чтобы восстановить `WallCollinearClusterer`/`DimensionService`/`WallExteriorGeometry`).

**Pitfalls / rejected approaches:** [`Docs/AutoDimension.md` → некорректности](../Docs/AutoDimension.md#известные-некорректности-и-отвергнутые-подходы).

## Structure

```text
Core/PlanDimensionCoordinator.cs     — orchestration: collect → find perimeter → select
Services/PlanViewElementCollector.cs — view perimeter elements (incl. hidden)
Services/PerimeterElementFinder.cs   — grid + flood-fill «снаружи» perimeter filter
```

## Entry

- Ribbon: `AutoDimensionCommand` → `ActiveView` only
- **Not in Worker**
- Log: `Logs/DIMENSION/{DocumentName} DIMENSION.log`

## Constraints

- `ViewPlan`; walls by **view** (`CollectElements(view.Id)`), без фильтра `GenLevel`; crop box отключается в `PrepareCategoryVisibility`
- Room separation **игнорируется** полностью (не в grid, не в периметр)
- Perimeter = grid + flood-fill «снаружи» (`GridFloodFill`): стена периметрная iff probe-ячейка за её `Orientation`-гранью достижима flood-fill с границы сетки. Не зависит от формы здания (L/балкон/двор); внутренние перегородки отбрасываются автоматически (комната недостижима)
- Кривые стены не участвуют в классификации периметра (только `Line`-стены пробуются); в grid их футпринт тесселлируется (`Curve.Tessellate()`) в seal-only отрезки — запечатывают grid, не участвуют в классификации
- `MarkRectOccupied` штампует истинную форму (дистанция-до-отрезка = капсула), не bbox; нет фильтра по толщине стены — тонкие/безтолщинные (curtain wall) тоже запечатывают grid (min halfWidth = cellSize/2)
- План устранения оставшихся дефектов классификации: [`Docs/ExteriorWallDetection.md`](../Docs/ExteriorWallDetection.md)

## Add Parameter

Extend `PlanDimensionCoordinator.Execute` → pass through collector / finder.
