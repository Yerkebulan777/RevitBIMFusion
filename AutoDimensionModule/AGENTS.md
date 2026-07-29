# AutoDimensionModule — AI Agent Guide

> Style: [`STYLEGUIDE.md`](../STYLEGUIDE.md). Algorithm, constraints, known issues: [`Docs/AutoDimension.md`](../Docs/AutoDimension.md).

Ribbon command: selects exterior perimeter elements and creates room dimension chains on the active Floor Plan view.

## Structure

```text
Core/PlanDimensionCoordinator.cs     — orchestration: pipeline only
Core/PlanDimensionOptions.cs         — UseDebugLines (explicit, no static flag)
Core/PlanDimensionThresholds.cs    — пороги merge/offset (мм), редактировать вручную
Services/PlanViewElementCollector.cs — view perimeter elements (incl. hidden)
Services/PerimeterElementFinder.cs — grid + flood-fill «снаружи» perimeter filter
Services/GridFloodFill.cs            — occupancy grid + BFS flood-fill (module-local)
Services/RoomBoundaryCollector.cs    — rooms on level + finish boundaries (ExporterIFCUtils)
Services/RoomLineMerger.cs           — unified merge: finish 300 mm, offset 500 mm
Services/RoomOffsetLineBuilder.cs    — 500 mm offset lines per boundary segment
Services/RoomOffsetLineMerger.cs     — parallel merge offset lines via RoomLineMerger
Services/RoomDimensionService.cs     — EvaluateChain + NewDimension (production only)
Services/PlanDebugGeometryService.cs — debug offset lines: merge + draw
Services/PlanDebugLineHelper.cs      — DetailLine / offset segment mechanics
Models/RoomDimensionModels.cs        — boundary/candidate/merged line records
Models/PlanDebugGeometryResult.cs    — результат отладочной отрисовки
Models/RoomChainEvaluation.cs        — EvaluateChain result + skip reason
```

> Дефекты и backlog: [`Docs/AutoDimension.md` → Запланированные исправления](../Docs/AutoDimension.md#запланированные-исправления-размеры-в-помещениях).

## Dependencies

- `Nice3point.Revit.Api.RevitAPIIFC` — `ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray` (`RoomBoundaryCollector`)

## Entry

- Ribbon: `AutoDimensionCommand` → `ActiveView` only
- **Not in Worker**
- Log: `Logs/DIMENSION/{DocumentName} DIMENSION.log`

## Add Parameter

Extend `PlanDimensionCoordinator.Execute` or `PlanDimensionOptions` → pass through collector / finder / room services.
