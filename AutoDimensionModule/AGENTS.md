# AutoDimensionModule — AI Agent Guide



> Style: [`STYLEGUIDE.md`](../STYLEGUIDE.md). Algorithm: [`Docs/AutoDimension.md`](../Docs/AutoDimension.md) (overview), [`AutoDimension-Perimeter.md`](../Docs/AutoDimension-Perimeter.md) (perimeter), [`AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md) (rooms).



Ribbon: debug lines for perimeter and rooms on active Floor Plan (периметр в Revit не выделяется).



## Structure



| Path | Role |

|------|------|

| `Core/PlanDimensionCoordinator.cs` | Pipeline: сбор вида (`ViewHelper.CollectVisibleElements`, шаг 1) → периметр → room-границы → отладочные линии |

| `Core/DimensionThresholds.cs` | Пороги мм (flood, perimeter offset, finish-merge — шаг 3, room offset — шаг 4, `PreMergeMinSegmentLengthMm` / `IfcLoopGapMm` — шаг 2, `PostMergeMinLengthMm` — шаг 7; нумерация — «Карта шагов (помещения)» в `Docs/AutoDimension-Rooms.md`) |

| `Services/PerimeterElementFinder.cs` | Flood-only поиск периметра + подготовка сырых осевых участков найденных стен и осей вытянутых колонн (без merge) |

| `Services/PerimeterFindResult.cs` | Elements + сырые оси стен (`RawWallSegments`) + оси колонн (до merge — merge в `PerimeterContour`) |

| `Services/PerimeterContour.cs` | Контур периметра, одна точка входа: boxing дуг → merge коллинеарных → сопряжение углов → Revit `Line` (шаг 3). Пороги контура — приватный record, единственное место перевода мм→фут |

| `Services/PerimeterContourOffset.cs` | Простой offset каждой чёрной линии наружу на `PerimeterOffsetMm` (без удлинения концов); знак «наружу» — по flood-grid из шага 2, fallback — центроид |

| `Services/PerimeterDimensionService.cs` | Поочерёдная отрисовка: офсетнутые валидные стороны (чёрный) + висящие оси (красный, шаг 3) стилем `01 DIM Perim`. Тонкая оболочка над `PerimeterContour` + `PerimeterContourOffset` |
| `Services/DebugWorksets.cs` | Find-or-create подкатегорий линий стадий (`01 DIM Perim`, `02 DIM Finish` / `03 DIM Merge` / `04 DIM Offset` / `05 DIM CrossMerge` / `06 DIM Cull` / `07 DIM Final`) и их цвета; `02 DIM Finish` — серый тон по `BoundaryWeight` (`RoomHole` тёмный → `Invisible` светлый). Снятие прошлого запуска — ещё `PreviousStyleNames` (`1 DIM …` без нуля, и старые имена `05 DIM BeforeCull`/`06 DIM AfterCull` до объединения в `Cull`) |

| `Services/RoomBoundaryCollector.cs` | Rooms + IFC finish (закрытие разрывов IFC-петли до привязки ElementId; прямое сопоставление середины кривой; промах длиннее `BoundaryIdRayMinLengthMm` — луч по наружной нормали из winding-механизма после `RegisterRoomPolygon`; иначе при длине ≥ `BoundaryIdRayMinLengthMm` — предыдущий валидный ElementId той же петли) + **вес** грани, одним проходом (дыра = не max-площадь → `RoomHole`/`Invisible` по видимости; внешний → `BoundaryWeightResolver.Resolve`) + отсев IFC-кривых с `ApproximateLength` < `PreMergeMinSegmentLengthMm` (25 мм, единственное место отсева до Build, полигон не трогается) + orchestration **по комнате**: finish-`RoomLine` (Build, стадия 02 — без отсева по видимости) → дотяг разрывов и углов Г (`RoomFinishGapCloser.Close`, тоже стадия 02) → локальный merge + угол Г (`MergeInsideRoom`: площадь `< SmallRoomAreaM2` — все грани веса `Invisible` до merge; иначе `MergeNearest`: вес `Invisible` любой длины склеивается с коллинеарной при along-gap 1 % от обычного, иначе снимается; точки углов, закрытых на 02, участвуют в stub drop). Снимок offset (05) и hole-пары + фильтр (06) — вне этого файла, в `PlanDimensionCoordinator.CollectRoomBoundaries`. Разрывы цепочки оставленных IFC-кривых меряются на месте (`contour gaps`) |

| `Services/RoomBoundaryFilter.cs` | `Apply` — стадия 06, **после** hole-пар (05→06 в оркестраторе), только shared-дубли (sharedSmall) → вложенные встречные (параллель, зазор <= 1500 мм, короткая целиком внутри длинной). Отсев по длине/весу (бывший 6.1) здесь больше нет — переехал в `RoomLineWallExtender.Extend` (шаг 7), слитно с дотягиванием до стены. Индекс shared-стен по **всем** граням, обязательны встречные нормали, из пары остаётся ровно одна линия. Категориальных правил нет — категория свёрнута в вес при сборе |

| `Services/RoomBoundingFilter.cs` | Room Bounding on для толстых / утеплителя (шаг 4 периметра, Commit; без выключения; skip витражей и Model Group) |

| `Services/BoundaryWeightResolver.cs` | Вес внешнего контура (`BoundaryWeight`, enum в `Models`): невидимый на виде → `Invisible`; иначе категория раньше группы — `OST_RoomSeparationLines` → `Invisible`, не `OST_Walls` → `Auxiliary`; стена — типовой `ALL_MODEL_MODEL` («Группа модели» / Model, `Contains`, в т.ч. «Колонны монолитные» → `Auxiliary`); если группа не опознана — толщина (`FinishWallMaxWidthMm` 50 / `WallByWidthMaxMm` 150, 0 и витраж → `Auxiliary`; чужие значения — в лог). Дыры комнат (`RoomHole`) — в `RoomBoundaryCollector`, не здесь (разделитель на дыре → `Invisible`). Переиспользуется в шаге 4 периметра (`GetModelGroup` / `MatchesModelGroup`) и шаге 2 помещений |

| `Services/RoomLineCornerJoin.cs` | Чистое закрытие перпендикулярного угла Г (без Revit): две оси дотягиваются до пересечения, если hit у конца или за концом (≤ `CornerJoinMaxMm`, 1000 мм) хотя бы одной из них; Т-стык (hit строго внутри along-интервала обеих) отвергается; `IsNearCorner` — торец у этого угла (допуск `FinishBoundaryMergeMm`, 300 мм) |
| `Services/RoomFinishGapCloser.cs` | Стадия **02**, до локального merge: дотяг концов finish-линий — коллинеарные разрывы по тем же допускам, что у merge (Δperp ≤ `FinishBoundaryMergeMm`, along-gap ≤ `CollinearGapMm`, ×3 с `RoomHole`) и углы Г (`RoomLineCornerJoin`, `CornerJoinMaxMm` 1000 мм, Т-стык не замыкается). Линии не группируются и не снимаются: удлиняется только конец короткой до конца длинной (точной проекцией точки), поэтому merge на 03 даёт тот же along-интервал. `Invisible` не дотягивается (его правила — на 03). Точки закрытых углов (`RoomFinishClosure.Corners`) передаются в `MergeInsideRoom` — stub drop на 03 видит эти углы. Лог: DBG `finish-closure (02): {Bridges} gaps bridged, {Ends} ends extended` |

| `Services/RoomLineMerger.cs` | Жадный merge **только внутри помещения**, шаг **3** (`MergeInsideRoom(roomLines, priorCorners, log)`: `MergeNearest` preferShort до пустой очереди + закрытие угла Г). Дотяг перпендикулярных до пересечения, hit у конца/за концом ≤ `CornerJoinMaxMm` (1000 мм) хотя бы одной; Т-стык не закрывается; снятие короткого (≤ 300 мм) торца. `priorCorners` — углы, закрытые на стадии 02 (`RoomFinishGapCloser`): снятие торцов видит и их, иначе пара со сведёнными концами даёт `gap == 0` и не детектируется как угол. Между помещениями merge и угол Г не делаются. Посев кандидатов — бакеты направления 3° (ось **[0°, 180°)**, 60 бакетов, соседство `k±1` с wrap). Из `SortedSet` — ближайшая допустимая пара (`along-gap → Δperp → LengthKey → id`). Along-gap = `CollinearGapMm`, либо × `RoomHoleMergeGapFactor` (**×3**), если вес **любой** стороны — `RoomHole`. Пара сразу заменяется группой с общими осями, along-интервалом и взвешенным finish-`PerpOffset`. Лог `room-corners:` — только шаг 3. Линия веса `Invisible` любой длины в помещении ≥ `SmallRoomAreaM2` (10 м²) склеивается с коллинеарной при Δperp ≤ `InvisibleMergePerpMm` (50 мм) и along-gap `InvisibleMergeAlongGapFactor` (1 % от обычного); иначе снимается в том же `MergeNearest`. Площадь `< 10` м² — все грани веса `Invisible` снимаются до merge. Счётчики — инкременты `DimLog` |

| `Services/RoomHolePairResolver.cs` | Шаг **6** (первая половина), в оркестраторе после снимка offset (05): жадные пары только **pure** `RoomHole` (вес линии и каждый `Segments[i]` — `RoomHole`) со встречными нормалями и общим ElementId; пара — та же комната **или** `|Δperp| ≤ RoomHolePairMaxPerpMm` (**1500**); победитель (короче) → удлинение только победителя до Grid/стены → немедленный drop loser. Grid — единственное место room-flow, где оси участвуют |

| `Services/RoomOffsetLineBuilder.cs` | `Build(segments, …)` — finish-`RoomLine` на каждый сырой сегмент **одной комнаты** (нормаль + оси, **без** табличного сдвига), без отсева: дыра здесь = разрыв контура на `02 DIM Finish`. `ApplyOffset` — шаг **4**, сразу **после локального** merge (шаг 3): один inward-offset по таблице (база 500/250 + поправки площади/длины); площадь = max среди `Rooms`, длина = локально смерженной группы. Builder нормализует `Direction`, `Perpendicular = rot90(Direction)` со знаком от hint |

| `Services/RoomLineWallExtender.cs` | Шаг 7: отсев по длине/весу (`MinLengthMmForWeight`, бывший 6.1) одним проходом с дотягиванием: короткая линия отбрасывается сразу, без луча. Для уцелевших — луч до ближней грани перпендикулярной стены с активного вида (`CollectWallAxes` тесселирует любую `LocationCurve` — прямая даёт одну ось, дуговая несколько, общая коллекция также для ray-fallback 2.5); иначе без продления. Дальность луча — `min(длина самой линии, WallReachMaxMm)` (3000 мм), кроме `RoomHole` (шахты/колонны): там грань дыры коротка сама по себе, поэтому фикс-порог `RoomHoleWallReachMaxMm` (тоже 3000 мм) |

| `Services/DimLog.cs` | Единственный владелец лог-механики: сырой `ILogger` (свойство `Logger` — для внешних helper'ов RevitUtils), проходки `Info`/`Dbg`/`Warn`, счётчики сводок (однострочные инкременты из алгоритма) и блок `Per-room pipeline` (`Room …`, `segments → finish lines (02) → after local merge`, `corners`, `missing element id`). `Flush` пишет сводки стадий 02-03 разом в конце `CollectBoundaryLines`. Формат строк — контракт `DocsLogConsistencyTests` |

| `Services/RoomDimensionService.cs` | Room debug lines (раздел «Отрисовка») — стили линий `02 DIM Finish` / `03 DIM Merge` / `04 DIM Offset` / `05 DIM CrossMerge` / `06 DIM Cull` / `07 DIM Final`, каждый своим цветом (`02 DIM Finish` — серый по весу). Периметр — `01 DIM Perim`. Переключение: ВГ → Категории аннотаций → Линии. Снятие прошлого запуска — эти стили, прежние `1 DIM …` без нуля и старые `05 DIM BeforeCull`/`06 DIM AfterCull`, плюс подкатегория `RevitBIMFusion Debug`; затем попытка удалить все пользовательские стили линий (занятые остаются), `Ensure` создаёт `01`…`07` заново |

| `Models/DimensionModels.cs` | `RoomBoundarySegment` — одна Revit-грань с весом (видимость свёрнута в `Invisible` в 2.5a). `RoomLine` — единственная модель линии: каноническая геометрия, плоский список исходных `Segments`, кэшированные `Weight`/`Rooms`/`Dominant`. MergeNearest (шаг 3) смотрит на `Weight == Invisible`. `RoomEarlyStages` — стадии 2-4 (`Finish`/`LocalMerged`/`Offset`), возвращает `RoomBoundaryCollector.CollectBoundaryLines` (сводки — `DimLog.Flush`). `RoomCollectResult` — полный результат (`Finish`/`LocalMerged`/`Offset`/`CrossMerged`/`Culled`), собирает `PlanDimensionCoordinator.CollectRoomBoundaries` |

| `Services/TopologyXyz.cs` | Общий адаптер `XYZ ↔ TopologyPoint` (Z отбрасывается/обнуляется) — единственное место конверсии между Revit-геометрией и `GeometryUtils` |

| `GeometryUtils/*` | 2D topology, `TopologyPoint` и общие `SegmentMergePredicate` (см. [`GeometryUtils/AGENTS.md`](../GeometryUtils/AGENTS.md)) |



Дефекты и backlog: [`Docs/AutoDimension-Perimeter.md`](../Docs/AutoDimension-Perimeter.md), [`Docs/AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md).



## Dependencies



- `Nice3point.Revit.Api.RevitAPIIFC` — `ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray`



## Entry



- Ribbon `AutoDimensionCommand` → active view only; **not in Worker**

- Log: `%USERPROFILE%\Documents\RevitBIMFusion\Logs\DIM\{DocumentName} DIM.log` (полный путь; сокращённо — `Logs/DIM/...` относительно `%USERPROFILE%\Documents\RevitBIMFusion`)
- Trace ElementId: grep id in `Per-room pipeline` (block `Room …`: `short` / `invisible` / `contour gaps` / `ray [{id} ({mm} mm)]` / `prev [{id} ({mm} mm)]`) and in `{reason} N: id, id,…` — `вид: не собрано`, `RB-skip`, `room-miss`, `room-drop short` / `shared` / `nested` / `hole`. Summaries: `room-boundaries` (`no id`, `ray`, `inverted`, `prev`, `local merge`), `room-corners`, `отсев линий`, `room-стадии`, `debug-стили`, `IFC closed` / `open` / `no contour` / `gaps`. Ray-fallback (2.5, one curve per line): DBG `[DEBUG-ray] miss {Room}` / `no-normal {Room}`, WRN `[DEBUG-ray] winding inverted {Room}` (id + distance — mirror fallback accepted). Prev-id (2.5, after ray miss, length ≥ `BoundaryIdRayMinLengthMm`): хвост `prev:` в `Per-room pipeline`. Perimeter (`PerimeterElementFinder` / `PerimeterContour` / `PerimeterDimensionService`) does not log — only the final `== Итог: периметр N, комнаты N ==`



## Add Parameter



Extend `PlanDimensionCoordinator.Execute` → pass through finder / room services.

