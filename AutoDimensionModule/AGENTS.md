# AutoDimensionModule — AI Agent Guide

> Style: [`STYLEGUIDE.md`](../STYLEGUIDE.md). Algorithm, constraints, known issues: [`Docs/AutoDimension.md`](../Docs/AutoDimension.md).
> Debug-контур периметра: [`Docs/superpowers/specs/2026-07-30-perimeter-debug-contour-design.md`](../Docs/superpowers/specs/2026-07-30-perimeter-debug-contour-design.md).

Ribbon command: selects exterior perimeter elements, creates perimeter dimension chains, and room dimensions (or debug lines) on the active Floor Plan view.

## Structure

```text
Core/PlanDimensionCoordinator.cs     — orchestration: pipeline only
Core/PlanDimensionOptions.cs         — CreatePerimeter/RoomDimensions, UseDebugLines
Core/PlanDimensionThresholds.cs      — пороги merge/offset (мм);
                                       PerimeterGridCellMm / PerimeterMinFacadeLengthMm /
                                       PerimeterFacadeRatio — отбор периметра по flood;
                                       ContourVertexMergeMm — допуск геометрического контакта осей
                                       (не глобальный distance snap и не EndpointGapMm);
                                       ContourGapBridgeMm — безопасный мост через проём в кольце
Services/PlanViewElementCollector.cs — view perimeter elements (incl. hidden)
Services/PerimeterElementFinder.cs — единый поиск: тесселляция → grid/flood-primary
                                       (IsExposedEnough: ось <500 мм целиком, иначе ≥500 мм И
                                       ≥PerimeterFacadeRatio); колонны — 4 стороны BBox + то же
                                       правило; штамп тела BBox+CellSize (без щелей к стенам);
                                       topology ExteriorCycle — fallback при outside>0 и debug-контур
Services/PerimeterFindResult.cs    — выбранные элементы + grid (RevitUtils.Helpers.GridFloodFill) + один переиспользуемый TopologyBuildResult
Services/WallCollinearClusterer.cs   — collinear clusters периметра (шаг 1b); сторона здания — grid, центроид = fallback
Services/PerimeterDimensionService.cs — NewDimension по наружным граням (шаг 1c) /
                                        DrawDebugLines: красный замкнутый контур;
                                        при отказе — fallback независимых наружных цепочек;
                                        сторона offset production — голосование по grid, центроид = fallback
Services/PerimeterContourBuilder.cs — debug-контур:
                                       переиспользует topology тесселированных прямых/кривых осей →
                                       фасадные хорды с локальным offset Width/2;
                                       при отказе — замкнутый осевой contour;
                                       grid Outside — диагностический сигнал, не hard rejection
GeometryUtils/PlanarGraphBuilder.cs — чистая 2D-разбивка пересечений и контактов без Revit API
GeometryUtils/TopologyFaceFinder.cs — безопасные gap bridges, prune и выбор внешней half-edge грани
GeometryUtils/TopologyBuilder.cs — orchestration графа и поиска внешнего контура
GeometryUtils/PlanarContourBuilder.cs — чистые merge, corners и validation фасадного/осевого контура
Services/DimensionChainWriter.cs     — shared NewDimension loop (perimeter + room)
Services/RoomBoundaryCollector.cs    — rooms on level + finish boundaries (ExporterIFCUtils)
Services/RoomBoundingFilter.cs       — WALL_ATTR_ROOM_BOUNDING по толщине стен до просчёта границ (шаг 1.5, Commit)
Services/RoomLineMerger.cs           — единственный merge finish-границ (300 mm), per room (шаг 2b)
Services/RoomOffsetLineBuilder.cs    — offset 300 mm после merge, без повторного merge (шаг 2c)
Services/RoomDimensionService.cs     — EvaluateChain + NewDimension (production, шаг 2d) / DrawDebugLines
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
