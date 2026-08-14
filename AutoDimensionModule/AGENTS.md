# AutoDimensionModule — AI Agent Guide



> Style: [`STYLEGUIDE.md`](../STYLEGUIDE.md). Algorithm: [`Docs/AutoDimension.md`](../Docs/AutoDimension.md) (overview), [`AutoDimension-Perimeter.md`](../Docs/AutoDimension-Perimeter.md) (perimeter), [`AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md) (rooms).



Ribbon: debug lines for perimeter and rooms on active Floor Plan (периметр в Revit не выделяется).



## Structure



| Path | Role |

|------|------|

| `Core/PlanDimensionCoordinator.cs` | Pipeline: сбор вида (`ViewHelper.CollectVisibleElements`, шаг 1) → периметр → room-границы → отладочные линии |

| `Core/DimensionThresholds.cs` | Пороги мм (flood, perimeter offset, finish-merge — шаг 3, room offset — шаг 4, `PreMergeMinSegmentLengthMm` / `IfcLoopGapMm` — шаг 2, `PostMergeMinLengthMm` — шаг 6.1; нумерация — «Карта шагов (помещения)» в `Docs/AutoDimension-Rooms.md`) |

| `Services/PerimeterElementFinder.cs` | Flood-only поиск периметра + подготовка сырых осевых участков найденных стен и осей вытянутых колонн (без merge) |

| `Services/PerimeterFindResult.cs` | Elements + сырые оси стен (`RawWallSegments`) + оси колонн (до merge — merge в `PerimeterContour`) |

| `Services/PerimeterContour.cs` | Контур периметра, одна точка входа: boxing дуг → merge коллинеарных → сопряжение углов → Revit `Line` (шаг 3). Пороги контура — приватный record, единственное место перевода мм→фут |

| `Services/PerimeterContourOffset.cs` | Простой offset каждой чёрной линии наружу на `PerimeterOffsetMm` (без удлинения концов); знак «наружу» — по flood-grid из шага 2, fallback — центроид |

| `Services/PerimeterDimensionService.cs` | Поочерёдная отрисовка: офсетнутые валидные стороны (чёрный) + висящие оси (красный, шаг 3) стилем `01 DIM Perim`. Тонкая оболочка над `PerimeterContour` + `PerimeterContourOffset` |
| `Services/DebugWorksets.cs` | Find-or-create подкатегорий линий стадий (`01 DIM Perim`, `02 DIM Finish` / `03 DIM Merge` / `04 DIM Offset` / `05 DIM BeforeCull` / `06 DIM AfterCull` / `07 DIM Final`) и их цвета; `02 DIM Finish` — серый тон по `BoundaryWeight` (`RoomHole` тёмный → `Invisible` светлый). Снятие прошлого запуска — ещё `PreviousStyleNames` (`1 DIM …` без нуля) |

| `Services/RoomBoundaryCollector.cs` | Rooms + IFC finish (закрытие разрывов IFC-петли до привязки ElementId; прямое сопоставление середины кривой; промах длиннее `BoundaryIdRayMinLengthMm` — луч по наружной нормали из winding-механизма после `RegisterRoomPolygon`; подстановки prev id нет) + **вес** грани (дыра = не max-площадь → `RoomHole`/`Invisible` по видимости; внешний → `BoundaryWeightResolver`, кэш на ElementId) + отсев IFC-кривых с `ApproximateLength` < `PreMergeMinSegmentLengthMm`, **и** невидимых стен/разделителей (`OST_Walls`/`OST_RoomSeparationLines`) длиннее `LongInvisibleFaceMinMm` (1000 мм) — оба до Build, полигон не трогается + orchestration **по комнате**: finish-`RoomLine` (Build, стадия 02 берёт то, что осталось после этих двух отсевов) → **отсев коротких реально скрытых (2.8, `CullShortHidden`)** → локальный merge + угол Г → затем общий merge → табличный offset → **hole-пары (шаг 5)** → отсев. Разрывы цепочки оставленных IFC-кривых меряются на месте (`contour gaps`) |

| `Services/RoomBoundaryFilter.cs` | Единственный `Apply`, **после** merge, offset и **шага 5**, только по итоговой линии: длина < порога своего веса (`DimensionThresholds.MinLengthMmForWeight`; у `RoomHole`/`Insulation`/`Wall` минимум `PostMergeMinLengthMm` **100 мм**) → sharedSmall → вложенные встречные (параллель, зазор <= 1500 мм, короткая целиком внутри длинной). Hole-пары не знает — loser уже drop на шаге 5. Индекс shared-стен по **всем** граням, обязательны встречные нормали, из пары остаётся ровно одна линия. Категориальных правил нет — категория свёрнута в вес при сборе |

| `Services/RoomBoundingFilter.cs` | Room Bounding on для толстых / утеплителя (шаг 4 периметра, Commit; без выключения; skip витражей и Model Group) |

| `Services/BoundaryWeightResolver.cs` | Групповой вес внешнего контура (`BoundaryWeight`, enum в `Models`): реальная видимость на активном виде (`IsElementVisibleInView`) + типовой параметр «Группа модели» (в т.ч. «Колонны монолитные» → `Auxiliary`); совпадение маркеров через `Contains`. Неопознанный / невидимый — `Invisible` (чужие значения — в лог). Дыры комнат (`RoomHole`) — в `RoomBoundaryCollector`, не здесь. Переиспользуется в шаге 4 периметра (`GetModelGroup` / `MatchesModelGroup`) и шаге 2 помещений |

| `Services/RoomLineCornerJoin.cs` | Чистое закрытие перпендикулярного угла Г (без Revit): две оси дотягиваются до пересечения, если hit у конца или за концом (≤ `CornerJoinMaxMm`, 1000 мм) хотя бы одной из них; Т-стык (hit строго внутри along-интервала обеих) отвергается; `IsNearCorner` — торец у этого угла (допуск `FinishBoundaryMergeMm`, 300 мм) |

| `Services/RoomLineMerger.cs` | Двухэтапный greedy merge **finish**-линий (до табличного offset): в цикле помещения `MergeInsideRoom` (`MergeNearest` внутри комнаты до пустой очереди + закрытие угла Г: дотяг перпендикулярных до пересечения, hit у конца/за концом ≤ `CornerJoinMaxMm` (1000 мм) хотя бы одной; Т-стык не закрывается; снятие короткого (≤ 300 мм) торца), затем `MergeLines` — `MergeNearest` по всем группам до пустой очереди + **повторное закрытие угла Г по всем линиям** (межкомнатные углы, тот же `ClosePerpendicularCorners`), без отсева по весу между этапами. Посев кандидатов — бакеты направления 3° (ось **[0°, 180°)**, 60 бакетов, соседство `k±1` с wrap). Из `SortedSet` — ближайшая допустимая пара (`along-gap → Δperp → LengthKey → id`); внутри комнат `preferShort` (короткие раньше), общий этап — `preferLong` (длинные раньше). Along-gap = `CollinearGapMm`, либо × `RoomHoleMergeGapFactor` (**×3**), если вес **любой** стороны — `RoomHole`. Пара сразу заменяется группой с общими осями, along-интервалом и взвешенным finish-`PerpOffset`. Счётчики `CornerHits`/`CornerStubs` накапливаются из обоих этапов — один лог `room-corners:`. Короткие реально скрытые отсеяны в 2.8 (после стадии 02); витраж/колонна/раздел/длинная скрытая работают мостом |

| `Services/RoomHolePairResolver.cs` | Шаг **5**, после `ApplyOffset`, до `RoomBoundaryFilter`: жадные пары только **pure** `RoomHole` (вес линии и каждый `Segments[i]` — `RoomHole`) со встречными нормалями и общим ElementId; пара — та же комната **или** `|Δperp| ≤ RoomHolePairMaxPerpMm` (**1500**); победитель (короче) → удлинение только победителя до Grid/стены → немедленный drop loser. Grid — единственное место room-flow, где оси участвуют |

| `Services/RoomOffsetLineBuilder.cs` | `Build(segments, …)` — finish-`RoomLine` на каждый сырой сегмент **одной комнаты** (нормаль + оси, **без** табличного сдвига), без отсева: дыра здесь = разрыв контура на `02 DIM Finish`. `CullShortHidden` — отсев **после** стадии 02, до merge (`!IsElementVisibleInView`, длина < `PreMergeHiddenMinLengthMm`; кэш видимости общий на цикл; в лог id + длина снятой грани). `ApplyOffset` — **после** merge: один inward-offset по таблице (база 500/250 + поправки площади/длины); площадь = max среди `Rooms`, длина = всей линии. Builder нормализует `Direction`, `Perpendicular = rot90(Direction)` со знаком от hint |

| `Services/RoomLineWallExtender.cs` | Шаг 7, после отсева: луч до ближней грани перпендикулярной стены с активного вида (`CollectWallAxes` тесселирует любую `LocationCurve` — прямая даёт одну ось, дуговая несколько, общая коллекция также для ray-fallback 2.5); иначе без продления. Дальность луча — `min(длина самой линии, WallReachMaxMm)` (3000 мм), кроме `RoomHole` (шахты/колонны): там грань дыры коротка сама по себе, поэтому фикс-порог `RoomHoleWallReachMaxMm` (тоже 3000 мм) |

| `Services/RoomLineLog.cs` | Id lists; `Per-room pipeline` — indented block per room (`Room …`, then `segments → finish lines (02) → after cull → after local merge` + tails). Grep `Room ` + number in `Per-room pipeline` / `[DEBUG-ray]`; ElementId — there and in `вид: не собрано` / `flood-*` / `RB-skip` / `room-miss` / `room-drop *` |

| `Services/RoomDimensionService.cs` | Room debug lines (раздел «Отрисовка») — стили линий `02 DIM Finish` / `03 DIM Merge` / `04 DIM Offset` / `05 DIM BeforeCull` / `06 DIM AfterCull` / `07 DIM Final`, каждый своим цветом (`02 DIM Finish` — серый по весу). Периметр — `01 DIM Perim`. Переключение: ВГ → Категории аннотаций → Линии. Снятие прошлого запуска — эти стили, прежние `1 DIM …` без нуля, плюс подкатегория `RevitBIMFusion Debug`; затем попытка удалить все пользовательские стили линий (занятые остаются), `Ensure` создаёт `01`…`07` заново |

| `Models/DimensionModels.cs` | `RoomBoundarySegment` — одна Revit-грань с весом. `RoomLine` — единственная модель линии: каноническая геометрия, плоский список исходных `Segments`, кэшированные `Weight`/`Rooms`/`Dominant` |

| `Services/TopologyXyz.cs` | Общий адаптер `XYZ ↔ TopologyPoint` (Z отбрасывается/обнуляется) — единственное место конверсии между Revit-геометрией и `GeometryUtils` |

| `GeometryUtils/*` | 2D topology, `TopologyPoint` и общие `SegmentMergePredicate` (см. [`GeometryUtils/AGENTS.md`](../GeometryUtils/AGENTS.md)) |



Дефекты и backlog: [`Docs/AutoDimension-Perimeter.md`](../Docs/AutoDimension-Perimeter.md), [`Docs/AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md).



## Dependencies



- `Nice3point.Revit.Api.RevitAPIIFC` — `ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray`



## Entry



- Ribbon `AutoDimensionCommand` → active view only; **not in Worker**

- Log: `%USERPROFILE%\Documents\RevitBIMFusion\Logs\DIM\{DocumentName} DIM.log` (полный путь; сокращённо — `Logs/DIM/...` относительно `%USERPROFILE%\Documents\RevitBIMFusion`)
- Trace ElementId: grep id in `Per-room pipeline` (block `Room …`: `short` / `contour gaps` / `ray [{id} ({mm} mm)]`) and in `{reason} N: id, id,…` — `вид: не собрано`, `RB-skip`, `room-miss`, `room-drop short` / `shared` / `nested` / `hole`. Summaries: `room-boundaries` (`no id`, `ray`, `inverted`, `local merge`), `room-corners`, `merge:`, `merge-singles` (линии без коллинеарного партнёра: `along-gap` / `perp-gap` / `counter` / `no-neighbor`), `отсев линий`, `room-стадии`, `debug-стили`, `IFC closed` / `open` / `no contour` / `gaps`. Ray-fallback (2.5, one curve per line): DBG `[DEBUG-ray] miss {Room}` / `no-normal {Room}`, WRN `[DEBUG-ray] winding inverted {Room}` (id + distance — mirror fallback accepted). Perimeter (`PerimeterElementFinder` / `PerimeterContour` / `PerimeterDimensionService`) does not log — only the final `== Итог: периметр N, комнаты N ==`



## Add Parameter



Extend `PlanDimensionCoordinator.Execute` → pass through finder / room services.

