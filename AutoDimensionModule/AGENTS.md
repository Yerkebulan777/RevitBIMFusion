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

| `Services/RoomBoundaryCollector.cs` | Rooms + IFC finish (привязка ElementId с подстановкой последнего валидного) + orchestration: offset → **жадный merge** → категориальный отсев → геометрический отсев. **До merge не отсеивается ничего** |

| `Services/RoomBoundaryFilter.cs` | Оба прохода — **после** merge. `ApplyCategoryFilter`: утеплитель → категории (раздел/колонна/витраж/скрыт/тонк/врем) по граням линии; отсеянные грани уже отработали мостом в merge, along-пределы пересчитываются по выжившим. `ApplyGeometricFilter`: short → sharedSmall по итоговой длине; индекс shared-стен по **всем** граням, обязательны встречные нормали, из пары остаётся ровно одна линия |

| `Services/RoomBoundingFilter.cs` | Room Bounding on для толстых / утеплителя (шаг 4, Commit; без выключения; skip витражей и Model Group) |

| `Services/WallModelGroupHelper.cs` | Классификация стен по типовому параметру «Группа модели» (Утеплители / Временные конструкции / Витражи), переиспользуется в шагах 4, 6, 7 |

| `Services/RoomLineMerger.cs` | Единый **жадный двумерный** merge уже офсетнутых room-линий **сквозь комнаты**, после шага 8: Δperp/gap `FinishBoundaryMergeMm` (300) / `FinishBoundaryMergeGapMm` (1000, константа). Между проходами группа сворачивается в один сегмент с общими осями, пересчитанным по объединённой длине offset (`ResolveRoomOffsetMm`) и объединённым along-интервалом — зазор до соседа меряется по длине всей группы. Fix-point по числу групп. Отсева до merge нет: витраж/колонна/раздел/тонкая/врем/скрытая работают мостом |

| `Services/RoomOffsetLineBuilder.cs` | Inward offset (шаг 8), **до merge**: одна `RoomLine` на каждый сырой сегмент (отсева ещё не было), база 500/250 по стороне грани + одна else-if поправка (площадь/длина) по своей длине и своей комнате. Direction/InwardNormal/AlongMin/AlongMax — из `ParallelLineMerger.CreateSegment(finish, ResolveRoomSideNormal(...), boundary)`, не собираются вручную; `CreateSegment` строит `InwardNormal` как `rot90(Direction)` со знаком от hint — пара осей обязана быть ортонормированной (предусловие `ParallelLineMerger`, `CanonicalLineBuilder`) |

| `Services/RoomDimensionService.cs` | Room debug lines (шаг 10) — along-пределы финальные, приходят из жадного merge после offset (`RoomLineMerger.MergeOffsetLines`) |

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

