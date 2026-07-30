# AutoDimensionModule — AI Agent Guide

> Style: [`STYLEGUIDE.md`](../STYLEGUIDE.md). Algorithm, constraints, known issues: [`Docs/AutoDimension.md`](../Docs/AutoDimension.md).

Ribbon command: selects exterior perimeter elements, creates perimeter dimension chains, and room dimensions (or debug lines) on the active Floor Plan view.

## Structure

```text
Core/PlanDimensionCoordinator.cs     — orchestration: pipeline only
Core/PlanDimensionOptions.cs         — CreatePerimeter/RoomDimensions, UseDebugLines
Core/PlanDimensionThresholds.cs    — пороги merge/offset (мм), редактировать вручную
Services/PlanViewElementCollector.cs — view perimeter elements (incl. hidden)
Services/PerimeterElementFinder.cs — grid + flood-fill «снаружи» perimeter filter; отдаёт grid наружу (out)
Services/GridFloodFill.cs            — occupancy grid + BFS flood-fill (module-local)
Services/WallCollinearClusterer.cs   — collinear clusters периметра (шаг 1b); сторона здания — grid, центроид = fallback
Services/PerimeterDimensionService.cs — NewDimension по наружным граням (шаг 1c) / DrawDebugLines;
                                        сторона offset-а — голосование по grid, центроид = fallback (красный)
Services/PerimeterContourBuilder.cs — внешний debug-контур: grid-классификация, merge наружных runs,
                                       pruning тупиков, facade intersections; при отказе цикла — Warning с разбивкой
Services/DimensionChainWriter.cs     — shared NewDimension loop (perimeter + room)
Services/RoomBoundaryCollector.cs    — rooms on level + finish boundaries (ExporterIFCUtils)
Services/RoomBoundingFilter.cs       — WALL_ATTR_ROOM_BOUNDING по толщине стен до просчёта границ (шаг 1.5, Commit)
Services/RoomLineMerger.cs           — единственный merge finish-границ (300 mm), per room (шаг 2b)
Services/RoomOffsetLineBuilder.cs    — offset 300 mm после merge, без повторного merge (шаг 2c)
Services/RoomDimensionService.cs     — EvaluateChain + NewDimension (production, шаг 2d) / DrawDebugLines
Services/PlanDebugLineHelper.cs      — DetailLine mechanics: TryDraw, GetRoomColor (HSV-палитра без красного)
Models/RoomDimensionModels.cs        — boundary/candidate/merged line records
Models/DimensionChainModels.cs       — shared chain evaluation + write result
Models/PerimeterDimensionModels.cs   — skip stats периметра (cluster + dimension) + PerimeterChainContext
```

> Дефекты и backlog: [`Docs/AutoDimension.md` → Запланированные исправления (размеры периметра)](../Docs/AutoDimension.md#запланированные-исправления-размеры-периметра), [размеры в помещениях](../Docs/AutoDimension.md#запланированные-исправления-размеры-в-помещениях).

## Dependencies

- `Nice3point.Revit.Api.RevitAPIIFC` — `ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray` (`RoomBoundaryCollector`)

## Entry

- Ribbon: `AutoDimensionCommand` → `ActiveView` only
- **Not in Worker**
- Log: `Logs/DIM/{DocumentName} DIM.log`

## Add Parameter

Extend `PlanDimensionCoordinator.Execute` or `PlanDimensionOptions` → pass through collector / finder / room services.
