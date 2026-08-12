# AutoDimensionModule — AI Agent Guide



> Style: [`STYLEGUIDE.md`](../STYLEGUIDE.md). Algorithm: [`Docs/AutoDimension.md`](../Docs/AutoDimension.md) (overview), [`AutoDimension-Perimeter.md`](../Docs/AutoDimension-Perimeter.md) (perimeter), [`AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md) (rooms).



Ribbon: debug lines for perimeter and rooms on active Floor Plan (периметр в Revit не выделяется).



## Structure



| Path | Role |

|------|------|

| `Core/PlanDimensionCoordinator.cs` | Pipeline: сбор вида (`ViewHelper.CollectVisibleElements`, шаг 1) → периметр → room-границы → отладочные линии |

| `Core/DimensionThresholds.cs` | Пороги мм (flood, perimeter offset, finish-merge — шаг 9, room offset — шаг 8) |

| `Services/PerimeterElementFinder.cs` | Flood-only поиск периметра + подготовка сырых осевых участков найденных стен и осей вытянутых колонн (без merge) |

| `Services/PerimeterFindResult.cs` | Elements + сырые оси стен (`RawWallSegments`) + оси колонн (до merge — merge в `PerimeterContour`) |

| `Services/PerimeterContour.cs` | Контур периметра, одна точка входа: boxing дуг → merge коллинеарных → сопряжение углов → Revit `Line` (шаг 3). Пороги контура — приватный record, единственное место перевода мм→фут |

| `Services/PerimeterContourOffset.cs` | Простой offset каждой чёрной линии наружу на `PerimeterOffsetMm` (без удлинения концов); знак «наружу» — по flood-grid из шага 2, fallback — центроид |

| `Services/PerimeterDimensionService.cs` | Поочерёдная отрисовка: офсетнутые валидные стороны (чёрный) + висящие оси (красный, шаг 3). Тонкая оболочка над `PerimeterContour` + `PerimeterContourOffset` |

| `Services/RoomBoundaryCollector.cs` | Rooms + IFC finish (привязка ElementId с подстановкой последнего валидного) + **вес** каждой грани (`BoundaryWeightResolver`, кэш на ElementId) + orchestration: offset → **жадный merge** → отсев. **Ни до, ни в merge не отсеивается ничего** |

| `Services/RoomBoundaryFilter.cs` | Единственный `Apply`, **после** merge, только по итоговой линии: длина < порога своего веса (`DimensionThresholds.MinLengthMmForWeight`) → sharedSmall. Индекс shared-стен по **всем** граням, обязательны встречные нормали, из пары остаётся ровно одна линия. Категориальных правил нет — категория свёрнута в вес при сборе |

| `Services/RoomBoundingFilter.cs` | Room Bounding on для толстых / утеплителя (шаг 4, Commit; без выключения; skip витражей и Model Group) |

| `Services/BoundaryWeightResolver.cs` | Вес (`BoundaryWeight`, enum в `Models`): видимость на активном виде + типовой параметр «Группа модели» (в т.ч. «Колонны монолитные» → `Column`); совпадение маркеров через `Contains`. Неопознанный / невидимый — `Invisible` (чужие значения — в лог). Переиспользуется в шагах 4 (`GetModelGroup` / `MatchesModelGroup`) и 6 |

| `Services/RoomLineMerger.cs` | Двухэтапный greedy merge офсетнутых room-линий: сначала `MergeNearest` внутри каждого `Dominant.Room.Id` до пустой очереди, затем `MergeNearest` по всем группам до пустой очереди, без отсева между этапами. Посев кандидатов — бакеты направления 3° (ось **[0°, 180°)**, 60 бакетов, соседство `k±1` с wrap). Из `SortedSet` — ближайшая допустимая пара (`along-gap → Δperp → LengthKey → id`); внутри комнат `preferShort` (короткие раньше), общий этап — `preferLong` (длинные раньше). Пара сразу заменяется группой с общими осями, along-интервалом и пересчитанным `MergePerpOffset`. `PerpOffset` — позиция отрисовки. Отсева до merge нет: витраж/колонна/раздел/тонкая/врем/скрытая работают мостом |

| `Services/RoomOffsetLineBuilder.cs` | Inward offset (шаг 8), **до merge**: одна `RoomLine` на каждый сырой сегмент (отсева ещё не было), база 500/250 по стороне грани + независимые if-поправки площади и длины. Builder сам нормализует `Direction`, строит `Perpendicular = rot90(Direction)` со знаком от hint и along-интервал; пара осей ортонормирована. `PerpOffset` линии — табличный (`ResolveOffsetPerpCoord`) |

| `Services/RoomLineWallExtender.cs` | Шаг 9.5, **после** отсева: конец линии дотягивается лучом (`PlanarMath.RayHitDistance`) до ближней грани первой перпендикулярной **прямой** стены, только если грань не дальше половины итоговой линии; иначе не меняется. Вызывается из `PlanDimensionCoordinator` (нужны оси стен с шага 1); пороги 9.3/9.4 обязаны судить длину **до** дотягивания |

| `Services/RoomDimensionService.cs` | Room debug lines (шаг 10) — along-пределы приходят из жадного merge (`RoomLineMerger.MergeOffsetLines`), раздвинутые на 9.5. `CanonicalLineBuilder.Build` берёт `Direction`/`Perpendicular` через `TopologyXyz.ToXyz`. Линии прошлого запуска снимает `PlanDebugLineHelper.RemovePreviousDebugLines` (метка — подкатегория `RevitBIMFusion Debug`) |

| `Models/DimensionModels.cs` | `RoomBoundarySegment` — одна Revit-грань с весом. `RoomLine` — единственная модель линии: каноническая геометрия, плоский список исходных `Segments`, кэшированные `Weight`/`Rooms`/`Dominant`; внутренний `MergePerpOffset` нужен только ближайшему merge |

| `Services/TopologyXyz.cs` | Общий адаптер `XYZ ↔ TopologyPoint` (Z отбрасывается/обнуляется) — единственное место конверсии между Revit-геометрией и `GeometryUtils` |

| `GeometryUtils/*` | 2D topology, `TopologyPoint` и общие `SegmentMergePredicate` (см. [`GeometryUtils/AGENTS.md`](../GeometryUtils/AGENTS.md)) |



Дефекты и backlog: [`Docs/AutoDimension-Perimeter.md`](../Docs/AutoDimension-Perimeter.md), [`Docs/AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md).



## Dependencies



- `Nice3point.Revit.Api.RevitAPIIFC` — `ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray`



## Entry



- Ribbon `AutoDimensionCommand` → active view only; **not in Worker**

- Log: `%USERPROFILE%\Documents\RevitBIMFusion\Logs\DIM\{DocumentName} DIM.log` (полный путь; сокращённо — `Logs/DIM/...` относительно `%USERPROFILE%\Documents\RevitBIMFusion`)



## Add Parameter



Extend `PlanDimensionCoordinator.Execute` → pass through finder / room services.

