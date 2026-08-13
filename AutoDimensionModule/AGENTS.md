# AutoDimensionModule — AI Agent Guide



> Style: [`STYLEGUIDE.md`](../STYLEGUIDE.md). Algorithm: [`Docs/AutoDimension.md`](../Docs/AutoDimension.md) (overview), [`AutoDimension-Perimeter.md`](../Docs/AutoDimension-Perimeter.md) (perimeter), [`AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md) (rooms).



Ribbon: debug lines for perimeter and rooms on active Floor Plan (периметр в Revit не выделяется).



## Structure



| Path | Role |

|------|------|

| `Core/PlanDimensionCoordinator.cs` | Pipeline: сбор вида (`ViewHelper.CollectVisibleElements`, шаг 1) → периметр → room-границы → отладочные линии |

| `Core/DimensionThresholds.cs` | Пороги мм (flood, perimeter offset, finish-merge — шаг 8, room offset — шаг 9, `PreMergeMinSegmentLengthMm` — шаг 6, `PostMergeMinLengthMm` — шаг 9.3) |

| `Services/PerimeterElementFinder.cs` | Flood-only поиск периметра + подготовка сырых осевых участков найденных стен и осей вытянутых колонн (без merge) |

| `Services/PerimeterFindResult.cs` | Elements + сырые оси стен (`RawWallSegments`) + оси колонн (до merge — merge в `PerimeterContour`) |

| `Services/PerimeterContour.cs` | Контур периметра, одна точка входа: boxing дуг → merge коллинеарных → сопряжение углов → Revit `Line` (шаг 3). Пороги контура — приватный record, единственное место перевода мм→фут |

| `Services/PerimeterContourOffset.cs` | Простой offset каждой чёрной линии наружу на `PerimeterOffsetMm` (без удлинения концов); знак «наружу» — по flood-grid из шага 2, fallback — центроид |

| `Services/PerimeterDimensionService.cs` | Поочерёдная отрисовка: офсетнутые валидные стороны (чёрный) + висящие оси (красный, шаг 3) стилем `1 DIM Perim`. Тонкая оболочка над `PerimeterContour` + `PerimeterContourOffset` |
| `Services/DebugWorksets.cs` | Find-or-create подкатегорий линий стадий (`1 DIM Perim`, `2 DIM Finish` / `3 DIM Merge` / `4 DIM Offset` / `5 DIM BeforeCull` / `6 DIM AfterCull` / `7 DIM Final`) и их цвета |

| `Services/RoomBoundaryCollector.cs` | Rooms + IFC finish (привязка ElementId: прямое сопоставление середины кривой; промах длиннее `BoundaryIdRayMinLengthMm` — луч по наружной нормали из winding-механизма после `RegisterRoomPolygon`; подстановки prev id нет) + **вес** грани (дыра = не max-площадь → `RoomHole`/`Invisible` по видимости; внешний → `BoundaryWeightResolver`, кэш на ElementId) + отсев IFC-кривых с `ApproximateLength` < `PreMergeMinSegmentLengthMm` (полигон не трогается) + orchestration: finish-`RoomLine` (Build с `View`) → **жадный merge** → табличный offset → **hole-пары (9.2)** → отсев. Короткие реально скрытые отсекаются в Build; внутри merge отсева нет |

| `Services/RoomBoundaryFilter.cs` | Единственный `Apply`, **после** merge, offset и **9.2**, только по итоговой линии: длина < порога своего веса (`DimensionThresholds.MinLengthMmForWeight`; у `RoomHole`/`Insulation`/`Wall` минимум `PostMergeMinLengthMm` **100 мм**) → sharedSmall → вложенные встречные (параллель, зазор <= 1500 мм, короткая целиком внутри длинной). Hole-пары не знает — loser уже drop в 9.2. Индекс shared-стен по **всем** граням, обязательны встречные нормали, из пары остаётся ровно одна линия. Категориальных правил нет — категория свёрнута в вес при сборе |

| `Services/RoomBoundingFilter.cs` | Room Bounding on для толстых / утеплителя (шаг 4, Commit; без выключения; skip витражей и Model Group) |

| `Services/BoundaryWeightResolver.cs` | Групповой вес внешнего контура (`BoundaryWeight`, enum в `Models`): реальная видимость на активном виде (`IsElementVisibleInView`) + типовой параметр «Группа модели» (в т.ч. «Колонны монолитные» → `Auxiliary`); совпадение маркеров через `Contains`. Неопознанный / невидимый — `Invisible` (чужие значения — в лог). Дыры комнат (`RoomHole`) — в `RoomBoundaryCollector`, не здесь. Переиспользуется в шагах 4 (`GetModelGroup` / `MatchesModelGroup`) и 6 |

| `Services/RoomLineCornerJoin.cs` | Чистое закрытие перпендикулярного угла Г (без Revit): две оси дотягиваются до пересечения, если **оба** конца не доходят до hit и оба ≤ 300 мм; Т-стык (hit внутри along-интервала) отвергается; `IsNearCorner` — торец у этого угла |

| `Services/RoomLineMerger.cs` | Двухэтапный greedy merge **finish**-линий (до табличного offset): сначала `MergeNearest` внутри каждого `Dominant.Room.Id` до пустой очереди, затем закрытие угла Г (`ClosePerpendicularCorners`: дотяг перпендикулярных длинных до пересечения, оба конца не доходят и ≤ 300 мм; Т-стык не закрывается; снятие торца), затем `MergeNearest` по всем группам до пустой очереди, без отсева по весу между этапами. Посев кандидатов — бакеты направления 3° (ось **[0°, 180°)**, 60 бакетов, соседство `k±1` с wrap). Из `SortedSet` — ближайшая допустимая пара (`along-gap → Δperp → LengthKey → id`); внутри комнат `preferShort` (короткие раньше), общий этап — `preferLong` (длинные раньше). Along-gap = `CollinearGapMm`, либо × `RoomHoleMergeGapFactor` (**×3**), если вес **любой** стороны — `RoomHole`. Пара сразу заменяется группой с общими осями, along-интервалом и взвешенным finish-`PerpOffset`. Короткие реально скрытые уже отсеяны в Build; витраж/колонна/раздел/длинная скрытая работают мостом |

| `Services/RoomHolePairResolver.cs` | Шаг **9.2**, после `ApplyOffset`, до `RoomBoundaryFilter`: жадные пары только **pure** `RoomHole` (вес линии и каждый `Segments[i]` — `RoomHole`) со встречными нормалями и общим ElementId; пара — та же комната **или** `|Δperp| ≤ RoomHolePairMaxPerpMm` (**1500**); победитель (короче) → удлинение только победителя до Grid/стены → немедленный drop loser. Grid — единственное место room-flow, где оси участвуют |

| `Services/RoomOffsetLineBuilder.cs` | `Build(segments, view, …)` — finish-`RoomLine` на каждый сырой сегмент (нормаль + оси, **без** табличного сдвига); skip коротких реально скрытых (`!IsElementVisibleInView`, длина < `PreMergeHiddenMinLengthMm`). `ApplyOffset` — **после** merge: один inward-offset по таблице (база 500/250 + поправки площади/длины); площадь = max среди `Rooms`, длина = всей линии. Builder нормализует `Direction`, `Perpendicular = rot90(Direction)` со знаком от hint |

| `Services/RoomLineWallExtender.cs` | Шаг 9.5, после отсева: луч до ближней грани перпендикулярной прямой стены с активного вида; иначе без продления. Дальность луча — `min(длина самой линии, WallReachMaxMm)` (3000 мм), кроме `RoomHole` (шахты/колонны): там грань дыры коротка сама по себе, поэтому фикс-порог `RoomHoleWallReachMaxMm` (тоже 3000 мм) |

| `Services/RoomLineLog.cs` | Списки id в одну строку: `{причина} {N}: id,id,id`. Grep ElementId в `вид: не собрано` / `flood-*` / `RB-skip` / `room-miss` / `BoundaryId` / `коротких <` / `скрытых коротких` / `room-drop *` |

| `Services/RoomDimensionService.cs` | Room debug lines (шаг 10) — стили линий `2 DIM Finish` / `3 DIM Merge` / `4 DIM Offset` / `5 DIM BeforeCull` / `6 DIM AfterCull` / `7 DIM Final`, каждый своим цветом. Периметр — `1 DIM Perim`. Переключение: ВГ → Категории аннотаций → Линии. Снятие прошлого запуска — эти стили плюс подкатегория `RevitBIMFusion Debug` |

| `Models/DimensionModels.cs` | `RoomBoundarySegment` — одна Revit-грань с весом. `RoomLine` — единственная модель линии: каноническая геометрия, плоский список исходных `Segments`, кэшированные `Weight`/`Rooms`/`Dominant` |

| `Services/TopologyXyz.cs` | Общий адаптер `XYZ ↔ TopologyPoint` (Z отбрасывается/обнуляется) — единственное место конверсии между Revit-геометрией и `GeometryUtils` |

| `GeometryUtils/*` | 2D topology, `TopologyPoint` и общие `SegmentMergePredicate` (см. [`GeometryUtils/AGENTS.md`](../GeometryUtils/AGENTS.md)) |



Дефекты и backlog: [`Docs/AutoDimension-Perimeter.md`](../Docs/AutoDimension-Perimeter.md), [`Docs/AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md).



## Dependencies



- `Nice3point.Revit.Api.RevitAPIIFC` — `ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray`



## Entry



- Ribbon `AutoDimensionCommand` → active view only; **not in Worker**

- Log: `%USERPROFILE%\Documents\RevitBIMFusion\Logs\DIM\{DocumentName} DIM.log` (полный путь; сокращённо — `Logs/DIM/...` относительно `%USERPROFILE%\Documents\RevitBIMFusion`)
- Trace ElementId: grep id в строке `{причина} N: id,id,…` — `вид: не собрано`, `flood-skip` / `flood-drop`, `RB-skip`, `room-miss`, `коротких <`, `BoundaryId по лучу` (id и дистанция до грани в мм), `скрытых коротких`, `room-drop short` / `shared` / `nested` / `hole`. Сводки без id: `room-границы` (`без id`, `по лучу`), `room-угол`, `merge по помещениям`, `отсев линий`, `room-стадии`



## Add Parameter



Extend `PlanDimensionCoordinator.Execute` → pass through finder / room services.

