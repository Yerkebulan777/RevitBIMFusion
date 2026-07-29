# AutoDimensionModule — AI Agent Guide

> Style: [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md). Algorithm, constraints, known issues: [`Docs/AutoDimension.md`](../Docs/AutoDimension.md).

Ribbon command: selects exterior perimeter elements and creates room dimension chains on the active Floor Plan view.

## Structure

```text
Core/PlanDimensionCoordinator.cs     — orchestration: collect → perimeter → select → room dimensions
Services/PlanViewElementCollector.cs — view perimeter elements (incl. hidden)
Services/PerimeterElementFinder.cs   — grid + flood-fill «снаружи» perimeter filter
Services/GridFloodFill.cs            — occupancy grid + BFS flood-fill (module-local)
Services/RoomBoundaryCollector.cs    — room finish boundaries (ExporterIFCUtils)
Services/RoomOffsetLineBuilder.cs    — 750 mm offset lines per boundary segment
Services/RoomOffsetLineMerger.cs     — collinear / parallel merge across rooms
Services/RoomDimensionService.cs     — ReferenceArray + NewDimension (UseDebugLines → DetailLine)
Models/RoomDimensionModels.cs        — boundary/candidate/merged line records
```

> Дефекты и backlog: [`Docs/AutoDimension.md` → Запланированные исправления](../Docs/AutoDimension.md#запланированные-исправления-размеры-в-помещениях).

## Dependencies

- `Nice3point.Revit.Api.RevitAPIIFC` — `ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray` (`RoomBoundaryCollector`)

## Entry

- Ribbon: `AutoDimensionCommand` → `ActiveView` only
- **Not in Worker**
- Log: `Logs/DIMENSION/{DocumentName} DIMENSION.log`

## Add Parameter

Extend `PlanDimensionCoordinator.Execute` → pass through collector / finder / room services.
