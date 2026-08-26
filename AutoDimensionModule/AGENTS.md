# AutoDimensionModule — AI Agent Guide



> Style: [`STYLEGUIDE.md`](../STYLEGUIDE.md). Algorithm: [`Docs/AutoDimension.md`](../Docs/AutoDimension.md) (overview), [`AutoDimension-Perimeter.md`](../Docs/AutoDimension-Perimeter.md) (perimeter), [`AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md) (rooms).



Ribbon: размеры на активном Floor Plan; для дебага — тонкие `DetailLine` итога (offset-периметр `01 DIM Perim` и финал помещений `07 DIM Finish`, вес `PlanDebugLineHelper.ThinWeight` = 1), выделение элементов offset-сторон периметра. Промежуточные стадии не рисуются (прошлые debug-линии снимаются).



## Structure



| Path | Role |

|------|------|

| `Core/PlanDimensionCoordinator.cs` | Pipeline: диалог типов H/V → сбор вида (`ViewHelper.CollectVisibleElements`, шаг 1) → периметр (`BuildPerimeterOffsetLines`: `PerimeterContour` → Id вдоль → `PerimeterContourOffset`) → TX `Room Bounding` (`RoomBoundingFilter.Apply` + Commit, авто-regen; on остаётся) → сбор комнат в памяти (порядок 2–7: 02 CollectBoundaryLines (finish + local merge) → 03 offset + дотяг → merge 6 → hole-пары/фильтр 7 (shared/nested, затем длина/вес) + уникальные Id (финал = выход 7)) → TX: снятие прошлых debug-линий → тонкие `DetailLine` итога (`DrawFinalDebugLines`: 01 периметр + 07 комнаты, вес 1) → размеры (порядок — `DimensionPlacer.Plan`: периметр → горизонтальные → вертикальные, внутри группы по длине — длинные первыми; создание + сдвиг текста — `DimensionCreator` → `PlanLineDimensioner.TryCreate` по offset-сторонам и финальным `RoomLine` с типом из `PlanDimensionOptions.ForDirection`; переполненный текст — `DimensionTextShiftHelper`: концы только вдоль линии наружу, внутренние подписи от референсов; **критично:** `DIM_LEADER`+`HasLeader` до `TextPosition` вне линии, иначе Revit вернёт текст на кривую; R19 — только `DIM_LEADER`, свойство `HasLeader` в API отсутствует) → после Commit выделение `DimensionElementIds` offset-сторон периметра. Стадии 02/03/06 и hang не рисуются |

| `Core/DimensionThresholds.cs` | Пороги мм (flood, perimeter offset, ступенчатый Δperp merge 300/500/1000 по средней длине пары — шаги 2 и 6; `InvisibleMergePerpMm` 50 мм — пара с Invisible на шагах 2 и 6; room offset — шаг 3, `PreMergeMinSegmentLengthMm` / `BoundaryNoIdSkipMaxMm` / `IfcLoopGapMm` — шаг 2; `DimensionLineOverhangMm` 50 мм — вынос концов размерной линии в `TryCreate`; `NearbyParallelFaceMm` 25 мм — схлопывание близких параллельных граней стен с нормалью вдоль размерной линии (`DimensionFacePick`); нумерация — «Карта шагов (помещения)» в `Docs/AutoDimension-Rooms.md`). Отсев по длине/весу стадии 07 — `InsulationMinLengthMm`…`AuxiliaryMinLengthMm` здесь, `MinLengthMmForWeight` в `Models/DimensionModels.cs` |

| `Services/PerimeterElementFinder.cs` | Flood-only поиск периметра + пакет фасада до 5 слоёв (`PerimeterFacadePack`) + сырые оси стен и вытянутых колонн (без merge) |

| `Services/PerimeterFindResult.cs` | `ElementIds` flood-набора (для `SelectedCount`) + сырые оси стен (`RawWallSegments`) + оси колонн (до merge — merge в `PerimeterContour`) |
| `Services/PerimeterFacadePack.cs` | После flood: BFS до 5 слоёв по касанию **стен** (колонны не seed); `CoveredAlong` — ось пакета при пустом flood; net8-тесты |

| `Services/PerimeterContour.cs` | Контур периметра: boxing дуг → выравнивание обшивки на стену ≥ 100 мм → merge (SourceId/ось толстой) → сопряжение углов → Revit `ContourLine` (`DimensionElementIds` = BoundId ∪ оси вдоль). Пороги — приватные поля, мм→фут |

| `Services/PerimeterContourOffset.cs` | Простой offset каждой чёрной линии наружу на `PerimeterOffsetMm` (без удлинения концов); Id копируются; знак «наружу» — по flood-grid из шага 2, fallback — центроид |

| `Services/PerimeterLineDimensionIds.cs` | Шаг 3, после сопряжения: уникальные Id периметральной линии — BoundId ребра ∪ сырые оси стен/колонн вдоль (параллель `VectorHelper.IsParallel` / AlmostEqualTolerance, Δperp `ContourCollinearPerpMm`, overlap along включая концы). Чистая геометрия без Revit API — линкуется в net8-тесты |

| `Services/DimensionLineOverhang.cs` | Чистая геометрия выноса концов размерной линии на `DimensionLineOverhangMm` с двух сторон (без Revit API — линкуется в net8-тесты). Вызов — `PlanLineDimensioner.TryCreate` перед `NewDimension` |
| `Services/DimensionFacePick.cs` | Чистая геометрия: из параллельных граней стен с Δalong ≤ `NearbyParallelFaceMm` остаётся одна (тоньше; при равной толщине — длиннее). Один ElementId не исключение. Линкуется в net8-тесты |

| `Services/DimensionPlacer.cs` | Чистый порядок расстановки размеров (без Revit API — линкуется в net8-тесты): `Plan(perimeter, rooms)` → периметр → горизонтальные комнаты → вертикальные, внутри группы по длине (длинные первыми). `DimensionPlacementLine` — чистый вход (TopologyPoint Direction, Length, Sizing, SourceIndex) |

| `Services/DimensionCreator.cs` | Создание размера: `Place(line, ids, type, direction, sizing)` = `PlanLineDimensioner.TryCreate` + сдвиг переполненного текста (`DimensionTextShiftHelper`, замороженный `RevitUtils`) |

| `Services/PlanLineDimensioner.cs` | Revit-обёртка размера: `TryCreate(view, Line, DimensionElementIds, DimensionType)` — линия удлиняется на `DimensionLineOverhangMm` (50 мм) с каждого конца. До сбора граней из Id остаются только стены (`OST_Walls`) с `LevelId` = `view.GenLevel` (этаж активного Floor Plan); прочие категории и стены других этажей пропускаются. Грань → reference, только если её Z пересекает view range (`TopClipPlane`…`ViewDepthPlane`). Along/Crossing — `VectorHelper` 1e-9; стена вдоль или поперёк → только грани с нормалью вдоль размерной линии (`HostObjectUtils.GetSideFaces`, иначе solid). Свидетели — центр грани (не `PlanarFace.Origin`), проекция на ось до overhang. Cut-edge торцов не берутся. Близкие параллельные грани стен (≤ `NearbyParallelFaceMm`) — `DimensionFacePick`. Пропуск — DBG `dimensions skip: {Reason}, refs {Refs}, faces {Faces}, edges {Edges}, ids {Ids}, miss {Miss}` (`no-ids` / `refs` / `create`); не стены — DBG `dimensions category-skip: {Ids}`; стены не этажа плана — DBG `dimensions level-skip: {Ids}`. Без общего DTO линии. Тип не создаётся. |

| `Ui/PlanDimensionDialog.xaml(.cs)` | WPF-диалог: два комбобокса линейных типов документа (горизонтальные / вертикальные) |

| `Core/PlanDimensionOptions.cs` | Выбор пользователя: `HorizontalDimensionType` / `VerticalDimensionType`, `ForDirection` |

| `Models/PlanDimensionSettings.cs` / `Services/PlanDimensionSettingsStore.cs` | XML настроек в `~/Documents/RevitBIMFusion/AutoDimension/` (общий для всех версий Revit) |

| `Services/DebugWorksets.cs` | Имена подкатегорий линий стадий `01`/`02`/`03`/`06`/`07` и legacy `PreviousStyleNames` — снятие прошлых debug-линий при запуске. Новые `DetailLine` — только итог `01` и `07` (вес 1) |

| `Services/RoomBoundaryCollector.cs` | Rooms + IFC finish (закрытие разрывов IFC-петли до привязки ElementId; квадрат 150×150 мм на секущей плана в середине сегмента, поиск видимых `OST_Walls` / `OST_StructuralColumns` по `view.Id`) + **вес** грани, одним проходом (дыра = не max-площадь → `RoomHole`/`Invisible` по видимости; внешний → `BoundaryWeightResolver.Resolve`) + отсев IFC-кривых с `ApproximateLength` < `PreMergeMinSegmentLengthMm` (25 мм, до Build, полигон не трогается) и без ElementId длиной ≤ `BoundaryNoIdSkipMaxMm` (50 мм, без лога) + orchestration **по комнате**: finish-`RoomLine` (Build, стадия 02 — без отсева по видимости) → дотяг коллинеарных разрывов (`RoomFinishGapCloser.Close`, стадия 02) → локальный merge (`MergeInsideRoom`: `Invisible` участвует только в строгой коллинеарной склейке 50 мм / 1 %; в комнате < 10 м² остаётся на снимке 02, не участвуя в merge). Offset + дотяг (03), общий merge и hole-пары + фильтр (shared/nested, затем длина/вес) + уникальные Id — вне этого файла, в `PlanDimensionCoordinator.CollectRoomBoundaries` |

| `Services/RoomBoundaryElementProbe.cs` / `RoomBoundaryPlanProbe.cs` | Шаг 2.5: для IFC-сегмента ≥ 50 мм axis-aligned квадрат 150×150 мм в середине на Cut Plane. `Probe` один раз собирает видимые Walls/Columns и боксы; стены дополнительно кэшируют тесселированные конечные оси и ширину. Стена проходит при пересечении квадратом и строгой параллельности либо перпендикулярности сегменту; колонна — по Outline. Победитель — ближайший по XY, равенство → меньший ElementId. `RoomBoundaryPlanProbe` — чистая 2D-геометрия (net8-тесты) |

| `Services/RoomBoundaryFilter.cs` | `Apply` — стадия 07, **после** hole-пар (06→07 в оркестраторе): shared-дубли (sharedSmall) → вложенные встречные (параллель `VectorHelper.IsParallel` 1e-9, зазор <= 500 мм, along одной целиком внутри другой) → отсев по длине/весу (`MinLengthMmForWeight`). Из геометрической пары остаётся линия с большим `Rooms.Count`, при равенстве — длиннее, затем с большей суммой площадей `Rooms`; если и площади совпали — обе shared-линии остаются. Индекс shared-стен по **всем** граням, обязательны встречные нормали. Категориальных правил нет — категория свёрнута в вес при сборе. После `Apply` — `RoomLineDimensionIdCollector.Attach` (уникальные Id) |

| `Services/RoomLineDimensionIds.cs` | Стадия **07**, после cull: уникальные Id для последующего размера — BoundId ∪ стены, чья ось строго перпендикулярно пересекает финальную линию (включая концы, `VectorHelper.IsPerpendicular` 1e-9) ∪ BoundId исходных finish-сегментов, чей конец текущего лежит на соседе (Г / T, зазор ≤ 0.5 мм) и сосед перпендикулярен текущему сегменту. Чистая геометрия без Revit API — линкуется в net8-тесты |

| `Services/RoomLineDimensionIdCollector.cs` | Revit-обёртка стадии 07: один `CollectWallAxes` на вид + исходные finish-сегменты всех линий → `RoomLineDimensionIds.Collect` → `RoomLine.DimensionElementIds` |

| `Services/RoomBoundingFilter.cs` | Стадия 02: одно решение RB на стену (`ApplyTo`) — on утеплитель и видимые ≥ `RoomBoundingWallOnMinWidthMm` (100 мм); off не ставится; оркестратор коммитит TX (авто-regen), on остаётся в модели; витраж/группа — `BoundaryWeightResolver.IsCurtain` |

| `Services/BoundaryWeightResolver.cs` | Вес внешнего контура (`BoundaryWeight`, enum в `Models`): невидимый на виде → `Invisible`; иначе категория раньше группы — `OST_RoomSeparationLines` → `Invisible` (`RoomSeparationCategoryId`), не `OST_Walls` → `Auxiliary`; стена — типовой `ALL_MODEL_MODEL` («Группа модели» / Model, `Contains`, в т.ч. «Колонны монолитные» → `Auxiliary`); если группа не опознана — толщина (`FinishWallMaxWidthMm` 50 / `WallByWidthMaxMm` 150, 0 и витраж → `Auxiliary`; чужие значения — в лог). Дыры комнат (`RoomHole`) — в `RoomBoundaryCollector`, не здесь (разделитель на дыре → `Invisible`). Видимость — инлайн `view.IsElementVisibleInView` (Resolve и вес дыры в `RoomBoundaryCollector`). Переиспользуется в стадии 02 (`GetModelGroup` / `IsCurtain` / RB), шаге 3 (`CollectWallAxes`) и hole-парах |

| `Services/RoomLineCornerJoin.cs` | Осевые span-представители `RoomLine` для чистой геометрии без Revit (`AxisSpan` + `PointAt`, линкуется в net8-тесты): дотяг коллинеарных разрывов (`RoomFinishGapCloser`), Grid-дотяг `RoomHole` (`RoomHoleGridReach`, `RoomHolePairResolver`), дотяг до стен (`RoomLineWallExtender`), Id размеров (`RoomLineDimensionIds`, `PerimeterLineDimensionIds`). Перпендикулярные углы (Г) не закрываются |

| `Services/RoomFinishGapCloser.cs` | Стадия **02**, до локального merge: дотяг концов finish-линий — только коллинеарные разрывы по тем же допускам, что у merge (параллельность и сонаправленные нормали `VectorHelper` 1e-9, Δperp ≤ `FinishBoundaryMergeMm`, along-gap ≤ `CollinearGapMm`, ×3 с `RoomHole`). Линии не группируются и не снимаются: удлиняется только конец короткой до конца длинной (точной проекцией точки), поэтому merge на 02 даёт тот же along-интервал. `Invisible` не дотягивается (его правила — на 02). Возвращает `List<RoomLine>` |

| `Services/RoomLineMerger.cs` | Жадный merge внутри помещения, шаг **2** (`MergeInsideRoom`: только коллинеарная склейка) и общий merge всех линий, шаг **6** (`Merge`: `Room.Id` не смотрим; после дотяга шага 3). Перпендикулярные концы (угол Г) не дотягиваются. Пары сканируются по индексам до фикспоинта (проход без склеек), первая допустимая склеивается сразу — порядок склейки не важен. Along-gap = `CollinearGapMm`, либо × `RoomHoleMergeGapFactor` (**×3**), если вес **любой** стороны — `RoomHole`. Сонаправленность inward-нормалей и параллельность осей — `VectorHelper.IsParallel` / `AreCoDirectional` (**1e-9**, `Dot ≥ 1 − 1e-9` / `|sin| < 1e-9`; полуплоскости `Dot > 0` недостаточно). Δperp-порог — по средней длине двух линий пары (`ResolveMergePerpGapMm`: L ≤ 3 м → **300 мм**, 3 м < L ≤ 5 м → **500 мм**, L > 5 м → **1000 мм**). На шаге 2 `PerpOffset` остаётся взвешенным по длине. На шаге 6 взвешенная середина сдвигается inward, только если она ближе к какой-либо исходной границе, чем половина её штатного offset (размещение, площадь комнаты, длина границы). `Invisible` на шагах 2 и 6 склеивается с коллинеарной при Δperp ≤ `InvisibleMergePerpMm` (50 мм) и along-gap `InvisibleMergeAlongGapFactor` (1 %); в комнате < 10 м² на шаге 2 не участвует в merge. Одиночки остаются до стадии 07 (`Invisible always`, после геометрического фильтра) |

| `Services/RoomHolePairResolver.cs` | Шаг **7** (первая половина), в оркестраторе после общего merge (06): жадные пары только **pure** `RoomHole` (вес линии и каждый `Segments[i]` — `RoomHole`) со встречными нормалями, параллель `VectorHelper.IsParallel` 1e-9 и общим ElementId; пара — та же комната **или** `|Δperp| ≤ RoomHolePairMaxPerpMm` (**1500**); победитель (короче) → удлинение только победителя по правилам Grid-приоритета (`RoomHoleGridReach`) → немедленный drop loser. Grid участвует только в дотяге RoomHole (шаги 3 и 7) |

| `Services/RoomHoleGridReach.cs` | Чистая логика дотяга концов `RoomHole` (шаги 3 и 7, без Revit API — линкуется в net8-тесты): `ResolveEnds` — пересекающая Grid → без дотяга, иначе оба конца через `ResolveReach`. Grid в пределах `RoomHoleGridPriorityMm` (**3000**) → Grid даже при более близкой стене; дальше — ближайшая из Grid и стены (стена дальше оси → ось), потолка дальности нет |

| `Services/RoomHoleTargetCollector.cs` | Сбор целей дотяга `RoomHole` с активного вида (`CollectGridAxes` / `CollectThickWallAxes`): прямые оси Grid + прямые оси видимых стен ≥ `RoomBoundingWallOnMinWidthMm` (**100 мм**, не витражи) → чистые оси `RoomHoleGridReach` (единственное место конверсии); вызовы оркестратора собирают `HoleTargets` из двух коллекций на месте |

| `Services/RoomOffsetLineBuilder.cs` | `Build(segments, …)` — finish-`RoomLine` на каждый сырой сегмент **одной комнаты** (нормаль + оси, **без** табличного сдвига), без отсева: дыра здесь = разрыв контура на `02 DIM Finish`. `ApplyOffset` — шаг **3**, в `CollectRoomBoundaries` сразу **после** `CollectBoundaryLines` (шаг 2): один inward-offset по таблице (база 500/250 + поправки площади/длины); площадь = max среди `Rooms`, длина = локально смерженной группы. Builder нормализует `Direction`, `Perpendicular = rot90(Direction)` со знаком от hint |

| `Services/RoomLineWallExtender.cs` | Шаг 3 (до общего merge 6): только дотягивание, без отсева по длине/весу. `RoomHole` — по правилам Grid-приоритета шага 7 (`RoomHoleGridReach`, цели — `RoomHoleTargetCollector`); остальные — луч до **оси** стены ≥ `RoomBoundingWallOnMinWidthMm` (**100 мм**), строго перпендикулярной (`VectorHelper.IsPerpendicular`) с активного вида (`CollectWallAxes` тесселирует любую `LocationCurve` — прямая даёт одну ось, дуговая несколько, общая коллекция также для Id размеров шага 7; фильтр толщины — на стороне дотяга, не коллектора), дальность — порог `WallReachLengthFactor` (**L/2** длины линии); иначе без продления |

| `Services/DimLog.cs` | Лог-механика сбора границ без счётчиков и сводок: `RoomLabel` для ERR/WRN привязки, немедленные ERR/WRN (`boundary-element` с дедупом, `boundary-id`, `Unrecognized model group`) и пер-кривые DBG-накопления — `bound {Room}` / `invisible-bound {Room}` по одной строке на комнату (`BeginRoom` флешит предыдущую, `Flush()` — хвост). Пер-кривые накопления и hint-описания Invisible — только при `DebugEnabled` (`ILogger.IsEnabled(Debug)`). Сырой `ILogger` — свойство `Logger`. Формат строк — контракт `DocsLogConsistencyTests` |

| `Models/DimensionModels.cs` | `RoomBoundarySegment` — одна Revit-грань с весом (видимость свёрнута в `Invisible` в 2.5a). `RoomLine` — единственная модель линии: каноническая геометрия, плоский список исходных `Segments`, кэшированные `Weight`/`Rooms`/`Dominant`, на финале 07 — `DimensionElementIds` (BoundId ∪ поперечные стены ∪ перпендикулярные сегменты на концах). Вес группы — минимум по enum (`Insulation`…`Invisible`; `RoomHole` после `Finish` — сегмент дыры не побеждает реальную грань). Merge (шаги 2 и 6) смотрит на `Weight == Invisible`; отсев `Invisible always` — стадия 07. `CollectBoundaryLines` возвращает локально смерженные линии стадии 02 (список finish отдельно не формируется). Offset (03) — в `CollectRoomBoundaries`; финал 07 — список `RoomLine` с `DimensionElementIds` |

| `Services/TopologyXyz.cs` | Общий адаптер `XYZ ↔ TopologyPoint` (Z отбрасывается/обнуляется) — единственное место конверсии между Revit-геометрией и `GeometryUtils` |

| `GeometryUtils/*` | 2D topology, `TopologyPoint` и общие `SegmentMergePredicate` (`AreParallel` / `ArePerpendicular` / `AreCoDirectional`, default 1e-9; периметр передаёт sin(3°) явно — [`GeometryUtils/AGENTS.md`](../GeometryUtils/AGENTS.md)). Модуль с Revit зовёт `VectorHelper`; tes-linked файлы (без Revit API) — `SegmentMergePredicate` |



Дефекты и backlog: [`Docs/AutoDimension-Perimeter.md`](../Docs/AutoDimension-Perimeter.md), [`Docs/AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md).



## Dependencies



- `Nice3point.Revit.Api.RevitAPIIFC` — `ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray`



## Entry



- Ribbon `AutoDimensionCommand` → active view only; **not in Worker**. Перед конвейером — диалог типов размеров; отмена — без выполнения.

- Log: `%USERPROFILE%\Documents\RevitBIMFusion\Logs\DIM\{DocumentName} DIM.log` (полный путь; сокращённо — `Logs/DIM/...` относительно `%USERPROFILE%\Documents\RevitBIMFusion`)
- Trace ElementId: grep id in `bound {Room}` / `invisible-bound {Room}` and in `{reason} N: id, id,…` — `вид: не собрано`, `RB-skip`, `room-miss`, `room-drop short` / `room-drop final` (`shared` / `nested`; у `nested` хвост `cover {CoverLengthMm} mm, rooms {CoverRooms}, ids {CoverIds}`) / `hole` / `dimensions skip` (`no-ids` / `refs` / `create`; `ids` / `miss`) / `dimensions category-skip` / `dimensions level-skip`. Plan bind (2.5): DBG `bound {Room}: {Hits}` (`plan`); Weight Invisible at binding (2.5): DBG `invisible-bound {Room}: {Summary}` — одна строка на комнату (`no-id` / `missing` / `sep` / `hidden:hide` / `hidden:cat` / `hidden:workset` / `hidden:view` + мм и группа модели, уникальные id); valid id not resolving to an element — WRN `boundary-element {Room}: id {ElementId} missing`; curve left without id longer than `BoundaryNoIdSkipMaxMm` (50 mm) — ERR `boundary-id {Room}: {LengthMm} mm no element`. Perimeter (`PerimeterElementFinder` / `PerimeterContour` / `PerimeterContourOffset`) does not log — only the final `== Result: perimeter {Perimeter}, rooms {Room} ==`



## Add Parameter



Extend `PlanDimensionCoordinator.Execute` → pass through finder / room services.
