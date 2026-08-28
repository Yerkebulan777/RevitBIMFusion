# AutoDimensionModule — AI Agent Guide



> Style: [`STYLEGUIDE.md`](../STYLEGUIDE.md). Algorithm: [`Docs/AutoDimension.md`](../Docs/AutoDimension.md) (overview), [`AutoDimension-Perimeter.md`](../Docs/AutoDimension-Perimeter.md) (perimeter), [`AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md) (rooms), [`AutoDimension-TextLayout.md`](../Docs/AutoDimension-TextLayout.md) (раскладка текста, проект точного движка).



Ribbon: размеры на активном Floor Plan; для дебага — тонкие `DetailLine` (группы коротких `09 DIM Short` красный и длинные `10 DIM Long` синий вдоль `dimension.Curve`, контур глифа locked `08 DIM Text` синий, Outline новых текстов `11 DIM Place` зелёный, вес `PlanDebugLineHelper.ThinWeight` = 1), выделение элементов offset-сторон периметра. Промежуточные стадии и offset-линии 01/07 не рисуются (прошлые debug-линии снимаются).



## Structure



| Path | Role |

|------|------|

| `Core/PlanDimensionCoordinator.cs` | Pipeline: диалог типов H/V → сбор вида (`ViewHelper.CollectVisibleElements`, шаг 1) → снимок хостов (`PlanHostSnapshot.Collect`) → периметр (`BuildPerimeterOffsetLines`: `PerimeterContour` → Id вдоль ∪ Outline 150 мм во все стороны → `PerimeterContourOffset`) → TX `Room Bounding` (`RoomBoundingFilter.Apply` + Commit, авто-regen; on остаётся) → сбор комнат в памяти (порядок 2–7: 02 CollectBoundaryLines (finish + local merge) → 03 offset + дотяг → merge 6 → hole-пары/фильтр 7 (shared/nested, затем длина/вес) + уникальные Id (BoundId ∪ перпендикулярные finish-стыки на концах ∪ Outline 150 мм любых стен и колонн) (финал = выход 7)) → TX: снятие прошлых debug-линий → `ExistingLinearDimensionCleaner` (линейные: Grid≥прочих или `IsLocked` не трогать, иначе удалить; у цепочки `IsLocked` бросает — как unlocked; Outline глифа locked → сеанс + синий контур `08 DIM Text`) → размеры (порядок — `DimensionPlacer.Plan`: периметр → горизонтальные → вертикальные, внутри группы по длине — длинные первыми; создание — `DimensionCreator` → `PlanLineDimensioner.TryCreate` по offset-сторонам и финальным `RoomLine` с типом из `PlanDimensionOptions.ForDirection`; сразу после `TryCreate` — `DimensionLayoutDebug.DrawClasses`: группы коротких `09 DIM Short` красный и длинные `10 DIM Long` синий вдоль `dimension.Curve`; раскладка текста — `DimensionTextLayoutSession` с движком по `TextLayout.Engine` (дефолт `Exact`): стадийный точный конвейер `DimensionTextLayoutExactEngine` (классификация FIT/SHORT по ширине сегмента, FIT-слоты в сегменте, концевые SHORT без выносок, ряды ёлочки пролётов — 2-раскраска при двух рядах / ветвления-и-границы, колонка лидеров монотонной DP); `FirstFit` — легаси `DimensionTextLayoutPlanner` (origin + 3 вдоль + ёлочка `[1,-2,3,-4,5]`, концы без поперечных, отступ `(группа − ранг) × модуль`, модуль `AlongShiftModule` = `min((ширина эталона + средняя длина сегментов) / 4, ширина эталона)`); препятствия — видимые колонны, стены со строгой параллелью/перпендикуляром оси, Outline заблокированных линейных и успешно установленные новые Outline; грубый отбор 1500 мм вдоль / 3000 мм поперёк, точная коллизия по Outline; тексты — длинные сегменты по длине убыванию, затем короткие группы по сумме длин возрастанию, внутри группы от краёв к центру; периметр наружу / комнаты внутрь; `no-space` → `ResetTextPosition()`, WRN, Outline не резервируется; **критично (Revit API):** глиф locked — `TextPosition` (bbox кривой ≠ глиф); `DIM_LEADER`+`HasLeader` на каждый off-line сегмент до `TextPosition`, иначе Revit вернёт текст на кривую; R19 — только `DIM_LEADER`; не кешировать выноску по типу; после раскладки — зелёный прямоугольник Outline новых текстов `11 DIM Place`) → после Commit выделение `DimensionElementIds` offset-сторон периметра. Стадии 01/02/03/06/07 и hang не рисуются |

| `Core/DimensionThresholds.cs` | Пороги мм (flood, perimeter offset, ступенчатый Δperp merge 300/500/1000 по средней длине пары — шаги 2 и 6; `InvisibleMergePerpMm` 50 мм — пара с Invisible на шагах 2 и 6; room offset — шаг 3, `PreMergeMinSegmentLengthMm` / `BoundaryNoIdSkipMaxMm` / `IfcLoopGapMm` — шаг 2; `DimensionLineOverhangMm` 50 мм — вынос концов размерной линии в `TryCreate`; `DimensionIdOutlineMm` 150 мм — прямоугольник Id периметра и помещений во все стороны; `NearbyParallelFaceMm` 25 мм — схлопывание близких параллельных граней стен с нормалью вдоль размерной линии (`DimensionFacePick`); нумерация — «Карта шагов (помещения)» в `Docs/AutoDimension-Rooms.md`). Отсев по длине/весу стадии 07 — `InsulationMinLengthMm`…`AuxiliaryMinLengthMm` здесь, `MinLengthMmForWeight` в `Models/DimensionModels.cs` |

| `Services/PerimeterElementFinder.cs` | Flood-only поиск периметра + пакет фасада до 5 слоёв (`PerimeterFacadePack`) + сырые оси стен и вытянутых колонн (без merge) |

| `Services/PerimeterFindResult.cs` | `ElementIds` flood-набора (для `SelectedCount`) + сырые оси стен (`RawWallSegments`) + оси колонн (до merge — merge в `PerimeterContour`) |
| `Services/PerimeterFacadePack.cs` | После flood: BFS до 5 слоёв по касанию **стен** (колонны не seed); `CoveredAlong` — ось пакета при пустом flood; net8-тесты |

| `Services/PerimeterContour.cs` | Контур периметра: boxing дуг → выравнивание обшивки на стену ≥ 100 мм → merge (SourceId/ось толстой) → сопряжение углов → Revit `ContourLine` (`DimensionElementIds` = BoundId ∪ оси вдоль ∪ Outline-полоса 150 мм на Cut Plane). Пороги — приватные поля, мм→фут |

| `Services/PerimeterContourOffset.cs` | Простой offset каждой чёрной линии наружу на `PerimeterOffsetMm` (без удлинения концов); Id копируются; знак «наружу» — по flood-grid из шага 2, fallback — центроид; тот же знак пишется в `ContourLine.OutwardNormal` |

| `Services/PerimeterLineDimensionIds.cs` | Шаг 3, после сопряжения: уникальные Id периметральной линии — старый сбор BoundId ∪ сырые оси стен/колонн вдоль (параллель `VectorHelper.IsParallel` / AlmostEqualTolerance, Δperp `ContourCollinearPerpMm`, overlap along включая концы) остаётся; Outline-полоса `DimensionIdOutlineMm` (150 мм во все стороны: любое пересечение bbox стен любой ориентации и колонн, `SortedSet`) дополняет, не заменяет вдоль. Tes-linked — `DimensionIdSearchHost.CollectOutlineIds` |
| `Services/DimensionIdSearchHost.cs` | Кандидат Id (tes-linked): bbox. `Hits` — AABB. `CollectOutlineIds` — полоса pad во все стороны, любое пересечение, `SortedSet`. На виде — `PlanHostSnapshot.CollectOutlineIds` (`Outline.Intersects`, без фильтра ориентации) |

| `Services/DimensionLineOverhang.cs` | Чистая геометрия выноса концов размерной линии на `DimensionLineOverhangMm` с двух сторон (без Revit API — линкуется в net8-тесты). Вызов — `PlanLineDimensioner.TryCreate` перед `NewDimension` |
| `Services/DimensionFacePick.cs` | Чистая геометрия: из параллельных граней стен с Δalong ≤ `NearbyParallelFaceMm` остаётся одна (тоньше; при равной толщине — длиннее). Один ElementId не исключение. Линкуется в net8-тесты |

| `Services/DimensionPlacer.cs` | Чистый порядок расстановки размеров (без Revit API — линкуется в net8-тесты): `Plan(perimeter, rooms)` → периметр → горизонтальные комнаты → вертикальные, внутри группы по длине (длинные первыми). `DimensionPlacementLine` — чистый вход (TopologyPoint Direction, Length, SourceIndex) |

| `Services/DimensionPlacementRequest.cs` / `DimensionTextLayoutContext.cs` | Revit-вход размещения: линия, Id, тип и контекст раскладки (`Along` / `Perpendicular` / `Perimeter`\|`Room`) |

| `Services/DimensionTextOutline.cs` | Чистый `TextOutline` / `PlanElementOutline` / `DimensionTextSearchArea` / `TextOutlineSizing` / `DimensionTextGlyphMetrics.CreateOutline` (эталон в рамке якоря `TextPosition`, копирование along/up на подтверждённую точку; сдвиг от кривой только если drag на линии); коллизия — AABB как у `Outline.Intersects` (XY), касание = коллизия; линкуется в net8-тесты |

| `Services/DimensionTextLayoutPlanner.cs` | Легаси-движок first-fit (режим `TextLayout.Engine=FirstFit`, A/B и откат): длинные сегменты по длине убыванию, затем короткие группы по сумме длин возрастанию, внутри группы краёв→центр; `Candidates` — таблица origin + 3 вдоль + ёлочка `[1,-2,3,-4,5]` (терминал без поперечных); боковой модуль один на цепочку — `AlongShiftModule` (`min((Width + средняя L всех сегментов) / 4, Width)`), отступ `(группа − ранг) × модуль` без потолка; `TryPlace` / `TryPlaceAt` first-fit AABB без мутации препятствий; ось цепочки — один `ChainFrame`; линкуется в net8-тесты |

| `Services/DimensionTextLayoutExactEngine.cs` | Движок `Exact` по умолчанию (`TextLayout.Engine=Exact`): стадийный точный конвейер (чистая геометрия, линкуется в net8-тесты). Стадия 0 — классификация FIT/SHORT по индивидуальной ширине текста (`TextWidths`, fallback — эталон); стадия 1 — FIT-фиксация: слоты `c + k·модуль` из `FitSlots`, фильтр по `[a+w/2+ε, b−w/2−ε]`, порядок по близости к центру, занято → `FitObstaclePolicy` (`Leader` — колонка, `Reset` — no-space); концевые SHORT при `TerminalAllowPerp=false` — один inline-слот `v=0` на EdgeRanks-позиции (без выносок), занят → пул; стадия 2 — ряды ёлочки пролётов: `|R|=2` — точная 2-раскраска интервального графа (недвудольность → вытеснение дорогого в пул; компонента — два переворота, дешевле по Σ cost; оба ряда доступны либо ровно один на текст — фиксированные ряды с вытеснением), `|R|≥3` — точный поиск ветвлений-и-границ по порядку u (ряд = подпоследовательность, совместимость с последним текстом ряда; ограничение узлов 5·10⁶ — хвост в пул лидеров); стадия 3 — колонка лидеров: монотонная DP с минимумом-префиксом (`LeaderMaxCells`, `LeaderColumnGap`, `CellGap`; ячейки от внешнего края фактически занятого ряда цепочки), drop текста = строка DP, no-space при нехватке ячеек. Позиции — в мире через `ChainFrame`-аналог; поперечный шаг — уровни из `PerpLevels` (полосы `[k·h−h/2, k·h+h/2]`, I1: первый ряд не ближе 2·h) |

| `Core/DimensionTextLayoutOptions.cs` / `Models/PlanDimensionSettings.cs` (`TextLayout`) | Конфиг раскладки: XML-секция `PlanDimensionSettings.TextLayout` (мм, дефолты §7 `Docs/AutoDimension-TextLayout.md`), `DimensionTextLayoutOptions.Create` — мм→фт + валидация I1–I3, нарушение → LogError + дефолты (код конфига линкуется в net8-тесты, опции передаются в сессию координатором; round-trip: координатор мутирует загруженную секцию именами типов из диалога) |

| `Services/DimensionClassSpans.cs` | Чистые пролёты short/long на оси размерной линии (порог — ширина эталона `000`): длинные по одному, подряд идущие короткие — одна группа; центр сегмента проецируется на линию; линкуется в net8-тесты |

| `Services/PlanSectionOutline.cs` | Обёртка `Autodesk.Revit.DB.Outline`: XY из `get_BoundingBox(view)` без правки bbox; Z Min/Max = cut ± 5 фут. Параллель/перпендикуляр стен — отдельно |

| `Services/PlanHostSnapshot.cs` / `PlanHostObstaclePolicy.cs` | Один снимок видимых `OST_Walls` / `OST_StructuralColumns` (до RB): bbox — `get_BoundingBox(view)` активного плана, из него `PlanSectionOutline` на секущей. Id — `CollectOutlineIds` (`Outline.Intersects`, без фильтра ориентации); текст — `CollectObstacles` (`Intersects` + параллель или перпендикуляр). Колонна-препятствие текста — всегда |

| `Services/ExistingLinearDimensionPolicy.cs` | Домен расстановки: `Decide` — Ignore / Keep / CollectOutlines / Delete (`IsLocked` → Outline; Grid≥прочих → Keep; член группы → Keep; иначе Delete). Без Revit API, net8-тесты |

| `Services/ExistingLinearDimensionCleaner.cs` | Механика вида: коллектор линейных `Dimension`, счёт Grid-референсов, `Delete`, глиф locked через `DimensionTextPositions.TryRead`. У цепочки `IsLocked` бросает `InvalidOperationException` — как unlocked (иначе повторный запуск не удалит прошлые цепочки). Политику не дублирует |

| `Services/DimensionTextPositions.cs` | Чтение `TextPosition` / сегмента (`InvalidOperationException`) и сбор layout-сегментов цепочки (`TryReadLayoutSegments`). Вызывают cleaner, сеанс раскладки и debug short/long |

| `Services/DimensionTextLayoutSession.cs` | Сеанс раскладки в TX Auto Dimension: выбор движка по `TextLayout.Engine` (Exact — `DimensionTextLayoutExactEngine` с замерами `TryMeasureTextWidth` на сегмент, fallback — эталон; FirstFit — `CreateTargets` + `TryPlaceAt`), seed Outline locked, готовые сегменты от `TryReadLayoutSegments`, запись решений — `DimensionTextShiftHelper.TrySetTextPosition` / `TryResetTextPosition`, новые Outline дописываются в коллизии. **Критично (Revit API):** глиф locked — `TextPosition` (bbox кривой ≠ глиф); `DIM_LEADER`+`HasLeader` на каждый off-line сегмент до `TextPosition` (R19 — только `DIM_LEADER`), не кешировать по типу. Тексты текущей цепочки всегда в коллизиях (даже вне 1500/3000 мм); чужие (locked) тексты и стены/колонны — через область поиска. `no-space` и неудачная запись `TextPosition` — `ResetTextPosition()`, WRN, Outline не добавляется. Зелёный `11 DIM Place` — визуальный контур глифа: эталон `TextNote` (якорь Center/Middle = `TextPosition`) кешируется по типу и строке, ширина с заметки, высота — `TEXT_SIZE` вида, `CenterFromAnchor` копируется в рамку размерной линии; если `TextPosition` на кривой — якорь = drag + perp × (высота/2 + `TEXT_DIST_TO_LINE`), иначе якорь = `TextPosition`. |

| `Services/DimensionCreator.cs` | Создание размера: `Place` = `PlanLineDimensioner.TryCreate` → один `TryReadLayoutSegments` → `DimensionLayoutDebug.DrawClasses` (до сдвига текста) → `DimensionTextLayoutSession.Place`. Неудачная раскладка размер не удаляет |

| `Services/DimensionLayoutDebug.cs` | Сеанс debug на TX: стили `08`–`11` и `OverrideGraphicSettings` один раз; short/long вдоль `dimension.Curve` (`09` красный / `10` синий) и прямоугольный контур Outline (locked `08` синий, новые `11 DIM Place` зелёный) |

| `Services/PlanLineDimensioner.cs` | Revit-обёртка размера: `TryCreate(view, Line, DimensionElementIds, DimensionType)` — линия удлиняется на `DimensionLineOverhangMm` (50 мм) с каждого конца. До сбора граней из Id остаются стены (`OST_Walls`) и колонны (`OST_StructuralColumns`) с `LevelId` = `view.GenLevel` (этаж активного Floor Plan); прочие категории и элементы других этажей пропускаются. Грань → reference, только если её Z пересекает view range (`TopClipPlane`…`ViewDepthPlane`). Along/Crossing — `VectorHelper` 1e-9; стена вдоль или поперёк → только грани с нормалью вдоль размерной линии (`HostObjectUtils.GetSideFaces`, иначе solid). Свидетели — центр грани (не `PlanarFace.Origin`), проекция на ось до overhang. Cut-edge торцов не берутся. Близкие параллельные грани стен (≤ `NearbyParallelFaceMm`) — `DimensionFacePick`. Пропуск — DBG `dimensions skip: {Reason}, refs {Refs}, faces {Faces}, edges {Edges}, ids {Ids}, miss {Miss}` (`no-ids` / `refs` / `create`); не стены/колонны — DBG `dimensions category-skip: {Ids}`; не этажа не этажа плана — DBG `dimensions level-skip: {Ids}`. Без общего DTO линии. Тип не создаётся. |

| `Ui/PlanDimensionDialog.xaml(.cs)` | WPF-диалог: два комбобокса линейных типов документа (горизонтальные / вертикальные) |

| `Core/PlanDimensionOptions.cs` | Выбор пользователя: `HorizontalDimensionType` / `VerticalDimensionType`, `ForDirection` |

| `Models/PlanDimensionSettings.cs` / `Services/PlanDimensionSettingsStore.cs` | XML настроек в `~/Documents/RevitBIMFusion/AutoDimension/` (общий для всех версий Revit) |

| `Services/DebugWorksets.cs` | Имена подкатегорий линий стадий `01`/`02`/`03`/`06`/`07`/`08`/`09`/`10`/`11` и legacy `PreviousStyleNames` — снятие прошлых debug-линий при запуске. Новые `DetailLine` — `09 DIM Short` красный, `10 DIM Long` синий, контур глифа locked `08 DIM Text` синий, Outline новых текстов `11 DIM Place` зелёный |

| `Services/RoomBoundaryCollector.cs` | Rooms + IFC finish (закрытие разрывов IFC-петли до привязки ElementId; квадрат 150×150 мм на секущей плана в середине сегмента, поиск видимых `OST_Walls` / `OST_StructuralColumns` по `view.Id`) + **вес** грани, одним проходом (дыра = не max-площадь → `RoomHole`/`Invisible` по видимости; внешний → `BoundaryWeightResolver.Resolve`) + отсев IFC-кривых с `ApproximateLength` < `PreMergeMinSegmentLengthMm` (25 мм, до Build, полигон не трогается) и без ElementId длиной ≤ `BoundaryNoIdSkipMaxMm` (50 мм, без лога) + orchestration **по комнате**: finish-`RoomLine` (Build, стадия 02 — без отсева по видимости) → дотяг коллинеарных разрывов (`RoomFinishGapCloser.Close`, стадия 02) → локальный merge (`MergeInsideRoom`: `Invisible` участвует только в строгой коллинеарной склейке 50 мм / 1 %; в комнате < 10 м² остаётся на снимке 02, не участвуя в merge). Offset + дотяг (03), общий merge и hole-пары + фильтр (shared/nested, затем длина/вес) + уникальные Id — вне этого файла, в `PlanDimensionCoordinator.CollectRoomBoundaries` |

| `Services/RoomBoundaryElementProbe.cs` / `RoomBoundaryPlanProbe.cs` | Шаг 2.5: для IFC-сегмента ≥ 50 мм axis-aligned квадрат 150×150 мм в середине на Cut Plane. `Probe(PlanHostSnapshot)` — пересечение `PlanSectionOutline`; стена ещё параллельна либо перпендикулярна сегменту; колонна — по Outline. Победитель — ближайший по XY, равенство → меньший ElementId. `RoomBoundaryPlanProbe` — чистая 2D-геометрия (net8-тесты) |

| `Services/RoomBoundaryFilter.cs` | `Apply` — стадия 07, **после** hole-пар (06→07 в оркестраторе): shared-дубли (sharedSmall) → вложенные встречные (параллель `VectorHelper.IsParallel` 1e-9, зазор <= 500 мм, along одной целиком внутри другой) → отсев по длине/весу (`MinLengthMmForWeight`). Из геометрической пары остаётся линия с большим `Rooms.Count`, при равенстве — длиннее, затем с большей суммой площадей `Rooms`; если и площади совпали — обе shared-линии остаются. Индекс shared-стен по **всем** граням, обязательны встречные нормали. Категориальных правил нет — категория свёрнута в вес при сборе. После `Apply` — `RoomLineDimensionIdCollector.Attach` (уникальные Id) |

| `Services/RoomLineDimensionIds.cs` | Стадия **07**, после cull: уникальные Id — BoundId ∪ перпендикулярные finish-стыки на концах (Г / T, зазор ≤ 0.5 мм) ∪ любое пересечение bbox с временным Outline (`DimensionIdOutlineMm` 150 мм во все стороны, `DimensionIdSearchHost.CollectOutlineIds`, `SortedSet`). Чистая геометрия без Revit API — линкуется в net8-тесты |

| `Services/RoomLineDimensionIdCollector.cs` | Revit-обёртка стадии 07: BoundId ∪ стыки (`RoomLineDimensionIds.Collect`) ∪ `PlanHostSnapshot.CollectOutlineIds` (нативный Outline на Cut Plane, любое пересечение, `SortedSet`) |

| `Services/RoomBoundingFilter.cs` | Стадия 02: одно решение RB на стену (`ApplyTo`) — on утеплитель и видимые ≥ `RoomBoundingWallOnMinWidthMm` (100 мм); off не ставится; оркестратор коммитит TX (авто-regen), on остаётся в модели; витраж/группа — `BoundaryWeightResolver.IsCurtain` |

| `Services/BoundaryWeightResolver.cs` | Вес внешнего контура (`BoundaryWeight`, enum в `Models`): невидимый на виде → `Invisible`; иначе категория раньше группы — `OST_RoomSeparationLines` → `Invisible` (`RoomSeparationCategoryId`), не `OST_Walls` → `Auxiliary`; стена — типовой `ALL_MODEL_MODEL` («Группа модели» / Model, `Contains`, в т.ч. «Колонны монолитные» → `Auxiliary`); если группа не опознана — толщина (`FinishWallMaxWidthMm` 50 / `WallByWidthMaxMm` 150, 0 и витраж → `Auxiliary`; чужие значения — в лог). Дыры комнат (`RoomHole`) — в `RoomBoundaryCollector`, не здесь (разделитель на дыре → `Invisible`). Видимость — инлайн `view.IsElementVisibleInView` (Resolve и вес дыры в `RoomBoundaryCollector`). Переиспользуется в стадии 02 (`GetModelGroup` / `IsCurtain` / RB), шаге 3 (`CollectWallAxes`) и hole-парах |

| `Services/RoomLineCornerJoin.cs` | Осевые span-представители `RoomLine` для чистой геометрии без Revit (`AxisSpan` + `PointAt`, линкуется в net8-тесты): дотяг коллинеарных разрывов (`RoomFinishGapCloser`), Grid-дотяг `RoomHole` (`RoomHoleGridReach`, `RoomHolePairResolver`), дотяг до стен (`RoomLineWallExtender`), Id размеров (`RoomLineDimensionIds`, `PerimeterLineDimensionIds`). Перпендикулярные углы (Г) не закрываются |

| `Services/RoomFinishGapCloser.cs` | Стадия **02**, до локального merge: дотяг концов finish-линий — только коллинеарные разрывы по тем же допускам, что у merge (параллельность и сонаправленные нормали `VectorHelper` 1e-9, Δperp ≤ `FinishBoundaryMergeMm`, along-gap ≤ `CollinearGapMm`, ×3 с `RoomHole`). Линии не группируются и не снимаются: удлиняется только конец короткой до конца длинной (точной проекцией точки), поэтому merge на 02 даёт тот же along-интервал. `Invisible` не дотягивается (его правила — на 02). Возвращает `List<RoomLine>` |

| `Services/RoomLineMerger.cs` | Жадный merge внутри помещения, шаг **2** (`MergeInsideRoom`: только коллинеарная склейка) и общий merge всех линий, шаг **6** (`Merge`: `Room.Id` не смотрим; после дотяга шага 3). Перпендикулярные концы (угол Г) не дотягиваются. Пары сканируются по индексам до фикспоинта (проход без склеек), первая допустимая склеивается сразу — порядок склейки не важен. Along-gap = `CollinearGapMm`, либо × `RoomHoleMergeGapFactor` (**×3**), если вес **любой** стороны — `RoomHole`. Сонаправленность inward-нормалей и параллельность осей — `VectorHelper.IsParallel` / `AreCoDirectional` (**1e-9**, `Dot ≥ 1 − 1e-9` / `|sin| < 1e-9`; полуплоскости `Dot > 0` недостаточно). Δperp-порог — по средней длине двух линий пары (`ResolveMergePerpGapMm`: L ≤ 3 м → **300 мм**, 3 м < L ≤ 5 м → **500 мм**, L > 5 м → **1000 мм**). На шаге 2 `PerpOffset` остаётся взвешенным по длине. На шаге 6 взвешенная середина сдвигается inward, только если она ближе к какой-либо исходной границе, чем половина её штатного offset (размещение, площадь комнаты, длина границы). `Invisible` на шагах 2 и 6 склеивается с коллинеарной при Δperp ≤ `InvisibleMergePerpMm` (50 мм) и along-gap `InvisibleMergeAlongGapFactor` (1 %); в комнате < 10 м² на шаге 2 не участвует в merge. Одиночки остаются до стадии 07 (`Invisible always`, после геометрического фильтра) |

| `Services/RoomHolePairResolver.cs` | Шаг **7** (первая половина), в оркестраторе после общего merge (06): жадные пары только **pure** `RoomHole` (вес линии и каждый `Segments[i]` — `RoomHole`) со встречными нормалями, параллель `VectorHelper.IsParallel` 1e-9 и общим ElementId; пара — та же комната **или** `|Δperp| ≤ RoomHolePairMaxPerpMm` (**1500**); победитель (короче) → удлинение только победителя по правилам Grid-приоритета (`RoomHoleGridReach`) → немедленный drop loser. Grid участвует только в дотяге RoomHole (шаги 3 и 7) |

| `Services/RoomHoleGridReach.cs` | Чистая логика дотяга концов `RoomHole` (шаги 3 и 7, без Revit API — линкуется в net8-тесты): `ResolveEnds` — пересекающая Grid → без дотяга, иначе оба конца через `ResolveReach`. Grid в пределах `RoomHoleGridPriorityMm` (**3000**) → Grid даже при более близкой стене; дальше — ближайшая из Grid и стены (стена дальше оси → ось), потолка дальности нет |

| `Services/RoomHoleTargetCollector.cs` | Сбор целей дотяга `RoomHole` с активного вида (`CollectGridAxes` / `CollectThickWallAxes`): прямые оси Grid + прямые оси видимых стен ≥ `RoomBoundingWallOnMinWidthMm` (**100 мм**, не витражи) → чистые оси `RoomHoleGridReach` (единственное место конверсии); вызовы оркестратора собирают `HoleTargets` из двух коллекций на месте |

| `Services/RoomOffsetLineBuilder.cs` | `Build(segments, …)` — finish-`RoomLine` на каждый сырой сегмент **одной комнаты** (нормаль + оси, **без** табличного сдвига), без отсева: дыра здесь = разрыв контура на `02 DIM Finish`. `ApplyOffset` — шаг **3**, в `CollectRoomBoundaries` сразу **после** `CollectBoundaryLines` (шаг 2): один inward-offset по таблице (база 500/250 + поправки площади/длины); площадь = max среди `Rooms`, длина = локально смерженной группы. Builder нормализует `Direction`, `Perpendicular = rot90(Direction)` со знаком от hint |

| `Services/RoomLineWallExtender.cs` | Шаг 3 (до общего merge 6): только дотягивание, без отсева по длине/весу. `RoomHole` — по правилам Grid-приоритета шага 7 (`RoomHoleGridReach`, цели — `RoomHoleTargetCollector`); остальные — луч до **оси** стены ≥ `RoomBoundingWallOnMinWidthMm` (**100 мм**), строго перпендикулярной (`VectorHelper.IsPerpendicular`) с активного вида (`CollectWallAxes` тесселирует любую `LocationCurve` — прямая даёт одну ось, дуговая несколько; Id размеров шага 7 больше не используют эту коллекцию; фильтр толщины — на стороне дотяга, не коллектора), дальность — порог `WallReachLengthFactor` (**L/2** длины линии); иначе без продления |

| `Services/DimLog.cs` | Лог-механика сбора границ без счётчиков и сводок: `RoomLabel` для ERR/WRN привязки, немедленные ERR/WRN (`boundary-element` с дедупом, `boundary-id`, `Unrecognized model group`) и пер-кривые DBG-накопления — `bound {Room}` / `invisible-bound {Room}` по одной строке на комнату (`BeginRoom` флешит предыдущую, `Flush()` — хвост). Пер-кривые накопления и hint-описания Invisible — только при `DebugEnabled` (`ILogger.IsEnabled(Debug)`). Сырой `ILogger` — свойство `Logger`. Формат строк — контракт `DocsLogConsistencyTests` |

| `Models/DimensionModels.cs` | `RoomBoundarySegment` — одна Revit-грань с весом (видимость свёрнута в `Invisible` в 2.5a). `RoomLine` — единственная модель линии: каноническая геометрия, плоский список исходных `Segments`, кэшированные `Weight`/`Rooms`/`Dominant`, на финале 07 — `DimensionElementIds` (BoundId ∪ перпендикулярные finish-стыки на концах ∪ любое пересечение Outline 150 мм, без дублей). Вес группы — минимум по enum (`Insulation`…`Invisible`; `RoomHole` после `Finish` — сегмент дыры не побеждает реальную грань). Merge (шаги 2 и 6) смотрит на `Weight == Invisible`; отсев `Invisible always` — стадия 07. `CollectBoundaryLines` возвращает локально смерженные линии стадии 02 (список finish отдельно не формируется). Offset (03) — в `CollectRoomBoundaries`; финал 07 — список `RoomLine` с `DimensionElementIds` |

| `Services/TopologyXyz.cs` | Общий адаптер `XYZ ↔ TopologyPoint` (Z отбрасывается/обнуляется) — единственное место конверсии между Revit-геометрией и `GeometryUtils` |

| `GeometryUtils/*` | 2D topology, `TopologyPoint` и общие `SegmentMergePredicate` (`AreParallel` / `ArePerpendicular` / `AreCoDirectional`, default 1e-9; периметр передаёт sin(3°) явно — [`GeometryUtils/AGENTS.md`](../GeometryUtils/AGENTS.md)). Модуль с Revit зовёт `VectorHelper`; tes-linked файлы (без Revit API) — `SegmentMergePredicate` |



Дефекты и backlog: [`Docs/AutoDimension-Perimeter.md`](../Docs/AutoDimension-Perimeter.md), [`Docs/AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md).



## Dependencies



- `Nice3point.Revit.Api.RevitAPIIFC` — `ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray`



## Entry



- Ribbon `AutoDimensionCommand` → active view only; **not in Worker**. Перед конвейером — диалог типов размеров; отмена — без выполнения.

- Log: `%USERPROFILE%\Documents\RevitBIMFusion\Logs\DIM\{DocumentName} DIM.log` (полный путь; сокращённо — `Logs/DIM/...` относительно `%USERPROFILE%\Documents\RevitBIMFusion`)
- Trace ElementId: grep id in `bound {Room}` / `invisible-bound {Room}` and in `{reason} N: id, id,…` — `вид: не собрано`, `RB-skip`, `room-miss`, `room-drop short` / `room-drop final` (`shared` / `nested`; у `nested` хвост `cover {CoverLengthMm} mm, rooms {CoverRooms}, ids {CoverIds}`) / `hole` / `dimensions skip` (`no-ids` / `refs` / `create`; `ids` / `miss`) / `dimensions category-skip` / `dimensions level-skip` / `dimensions text no-space` / `dimensions text outline`. Plan bind (2.5): DBG `bound {Room}: {Hits}` (`plan`); Weight Invisible at binding (2.5): DBG `invisible-bound {Room}: {Summary}` — одна строка на комнату (`no-id` / `missing` / `sep` / `hidden:hide` / `hidden:cat` / `hidden:workset` / `hidden:view` + мм и группа модели, уникальные id); valid id not resolving to an element — WRN `boundary-element {Room}: id {ElementId} missing`; curve left without id longer than `BoundaryNoIdSkipMaxMm` (50 mm) — ERR `boundary-id {Room}: {LengthMm} mm no element`. Perimeter (`PerimeterElementFinder` / `PerimeterContour` / `PerimeterContourOffset`) does not log — only the final `== Result: perimeter {Perimeter}, rooms {Room} ==`



## Add Parameter



Extend `PlanDimensionCoordinator.Execute` → pass through finder / room services.
