# AutoDimensionModule — AI Agent Guide



> Style: [`STYLEGUIDE.md`](../STYLEGUIDE.md). Algorithm: [`Docs/AutoDimension.md`](../Docs/AutoDimension.md).



Ribbon: debug lines for perimeter and rooms on active Floor Plan (периметр в Revit не выделяется).



## Structure



| Path | Role |

|------|------|

| `Core/PlanDimensionCoordinator.cs` | Pipeline: сбор вида (`ViewHelper.CollectVisibleElements`, шаг 0) → периметр → room-границы → отладочные линии |

| `Core/DimensionThresholds.cs` | Пороги мм (flood, perimeter offset, finish-merge 2b, room offset 2c) |

| `Services/PerimeterElementFinder.cs` | Flood-only поиск периметра + подготовка сырых осевых участков найденных стен и осей вытянутых колонн (без merge) |

| `Services/PerimeterFindResult.cs` | Elements + сырые оси стен (`RawWallSegments`) + оси колонн (до merge — merge в `PerimeterContour`) |

| `Services/PerimeterContour.cs` | Контур периметра, одна точка входа: boxing дуг → merge коллинеарных → сопряжение углов → Revit `Line` (шаг 1c). Пороги контура — приватный record, единственное место перевода мм→фут |

| `Services/PerimeterContourOffset.cs` | Простой offset каждой чёрной линии наружу на `PerimeterOffsetMm` (без удлинения концов); знак «наружу» — по flood-grid из шага 1, fallback — центроид |

| `Services/PerimeterDimensionService.cs` | Поочерёдная отрисовка: офсетнутые валидные стороны (чёрный) + висящие оси (красный, 1c). Тонкая оболочка над `PerimeterContour` + `PerimeterContourOffset` |

| `Services/RoomBoundaryCollector.cs` | Rooms + IFC finish + pre-filter + merge (2a–2b orchestration) |

| `Services/RoomBoundaryPreFilter.cs` | Pre-merge отсев сегментов: room separation / curtain / hidden / thin / temp / column; утеплитель — исключение |

| `Services/RoomBoundaryPostFilter.cs` | Пост-фильтры после merge (short / sharedSmall) |

| `Services/RoomBoundingFilter.cs` | Room Bounding on для толстых / утеплителя (1.5, Commit; без выключения; skip витражей и Model Group) |

| `Services/WallModelGroupHelper.cs` | Классификация стен по типовому параметру «Группа модели» (Утеплители / Временные конструкции / Витражи), переиспользуется в 1.5, 2b.6, 2b' |

| `Services/RoomLineMerger.cs` | Finish merge per room (2b.7): Δperp/gap `FinishBoundaryMergeMm` (300 мм) |

| `Services/RoomOffsetLineBuilder.cs` | Inward offset (2c): база 500/250 по стороне грани + одна else-if поправка (площадь/длина); merge `RoomOffsetMergeMm` (Δperp 300) + `RoomOffsetMergeGapMm` (gap 1000); cross-room 2c' — ступенчатый gap 500/1000/1500 по длине, цикл до схождения |

| `Services/RoomDimensionService.cs` | Room debug lines (2d) — along-пределы финальные, приходят из 2c' |

| `Models/DimensionModels.cs` | Room records |

| `GeometryUtils/*` | 2D topology (см. [`GeometryUtils/AGENTS.md`](../GeometryUtils/AGENTS.md)) |



Дефекты и backlog: [`Docs/AutoDimension.md`](../Docs/AutoDimension.md).



## Dependencies



- `Nice3point.Revit.Api.RevitAPIIFC` — `ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray`



## Entry



- Ribbon `AutoDimensionCommand` → active view only; **not in Worker**

- Log: `%USERPROFILE%\Documents\RevitBIMFusion\Logs\DIM\{DocumentName} DIM.log` (полный путь; сокращённо — `Logs/DIM/...` относительно `%USERPROFILE%\Documents\RevitBIMFusion`)



## Add Parameter



Extend `PlanDimensionCoordinator.Execute` → pass through finder / room services.

