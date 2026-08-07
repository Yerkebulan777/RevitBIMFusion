# AutoDimensionModule — AI Agent Guide



> Style: [`STYLEGUIDE.md`](../STYLEGUIDE.md). Algorithm: [`Docs/AutoDimension.md`](../Docs/AutoDimension.md).



Ribbon: debug lines for perimeter and rooms on active Floor Plan (периметр в Revit не выделяется).



## Structure



| Path | Role |

|------|------|

| `Core/PlanDimensionCoordinator.cs` | Pipeline: сбор вида (`ViewHelper.CollectVisibleElements`, шаг 1) → периметр → room-границы → отладочные линии |

| `Core/DimensionThresholds.cs` | Пороги мм (flood, perimeter offset, finish-merge — шаг 6, room offset — шаг 8) |

| `Services/PerimeterElementFinder.cs` | Flood-only поиск периметра + подготовка сырых осевых участков найденных стен и осей вытянутых колонн (без merge) |

| `Services/PerimeterFindResult.cs` | Elements + сырые оси стен (`RawWallSegments`) + оси колонн (до merge — merge в `PerimeterContour`) |

| `Services/PerimeterContour.cs` | Контур периметра, одна точка входа: boxing дуг → merge коллинеарных → сопряжение углов → Revit `Line` (шаг 3). Пороги контура — приватный record, единственное место перевода мм→фут |

| `Services/PerimeterContourOffset.cs` | Простой offset каждой чёрной линии наружу на `PerimeterOffsetMm` (без удлинения концов); знак «наружу» — по flood-grid из шага 2, fallback — центроид |

| `Services/PerimeterDimensionService.cs` | Поочерёдная отрисовка: офсетнутые валидные стороны (чёрный) + висящие оси (красный, шаг 3). Тонкая оболочка над `PerimeterContour` + `PerimeterContourOffset` |

| `Services/RoomBoundaryCollector.cs` | Rooms + IFC finish + **единый merge коллинеарных сквозь комнаты** + `RoomBoundaryFilter` (шаги 5–6 orchestration) |

| `Services/RoomBoundaryFilter.cs` | Единый отсев finish-границ, применяется **строго после** merge коллинеарных: утеплитель → категории по `BoundaryElementIds` группы («все или ничего», представитель — самый валидный элемент) → short → sharedSmall |

| `Services/RoomBoundingFilter.cs` | Room Bounding on для толстых / утеплителя (шаг 4, Commit; без выключения; skip витражей и Model Group) |

| `Services/WallModelGroupHelper.cs` | Классификация стен по типовому параметру «Группа модели» (Утеплители / Временные конструкции / Витражи), переиспользуется в шагах 4, 6.6, 7 |

| `Services/RoomLineMerger.cs` | Единый merge finish-границ **сквозь комнаты** (шаг 6.6): Δperp/gap `FinishBoundaryMergeMm` (300) / `FinishBoundaryMergeGapMm` (1000), до единого фильтра; сегменты скрытых на виде элементов не мержатся |

| `Services/RoomOffsetLineBuilder.cs` | Inward offset (шаг 8): база 500/250 по стороне грани + одна else-if поправка (площадь/длина); merge **не выполняется** — единый merge уже сделан до фильтра (шаг 6.6) |

| `Services/RoomDimensionService.cs` | Room debug lines (шаг 10) — along-пределы финальные, приходят из шага 6.6 (единый merge) |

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

