# AutoDimensionModule — AI Agent Guide

> Style: [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md). Algorithm, constraints, known issues: [`Docs/AutoDimension.md`](../Docs/AutoDimension.md).

Ribbon command that selects exterior perimeter walls on the active Floor Plan view.

**На этом этапе** расстановка размеров убрана — команда только выделяет наружные стены
(см. git-историю до этого коммита, чтобы восстановить `WallCollinearClusterer`/`DimensionService`/`WallExteriorGeometry`).

## Structure

```text
Core/PlanDimensionCoordinator.cs     — orchestration: collect → find perimeter → select
Services/PlanViewElementCollector.cs — view perimeter elements (incl. hidden)
Services/PerimeterElementFinder.cs   — grid + flood-fill «снаружи» perimeter filter
Services/GridFloodFill.cs            — occupancy grid + BFS flood-fill (module-local)
```

## Entry

- Ribbon: `AutoDimensionCommand` → `ActiveView` only
- **Not in Worker**
- Log: `Logs/DIMENSION/{DocumentName} DIMENSION.log`

## Add Parameter

Extend `PlanDimensionCoordinator.Execute` → pass through collector / finder.
