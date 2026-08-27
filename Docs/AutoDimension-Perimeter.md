# Периметр — алгоритм (стадия 1)

Поиск наружного периметра здания.
Помещения (стадии 2–7) — в [`AutoDimension-Rooms.md`](AutoDimension-Rooms.md).

Ribbon Auto Dimension → `AutoDimensionCommand` → `PlanDimensionCoordinator.Execute`.
Только активный `ViewPlan` (Floor Plan, `Discipline` Architectural, ориентация Project North) + `GenLevel`.
Оси Grid не участвуют.

Результат: offset-контур периметра в памяти и тонкие `DetailLine` стиля `01 DIM Perim` (вес `PlanDebugLineHelper.ThinWeight` = 1). После Commit на виде выделяются элементы offset-сторон
(`DimensionElementIds`: BoundId ∪ оси стен/колонн вдоль линии — старый сбор остаётся; Outline-полоса 150 мм во все стороны дополняет);
Прошлые debug-линии снимаются. Разделители помещений
в Id сторон не входят (отсев Invisible на стадии 07).

| | |
|---|---|
| Лог | `%USERPROFILE%\Documents\RevitBIMFusion\Logs\DIM\{DocumentName} DIM.log` (полный путь; файл создаётся только при запуске команды на активном плане этажа) |
| Пороги | [`DimensionThresholds.cs`](../AutoDimensionModule/Core/DimensionThresholds.cs) |
| Модули | [`AutoDimensionModule/AGENTS.md`](../AutoDimensionModule/AGENTS.md) |

---

## Карта шагов (периметр)

Стадия 1 конвейера; подшаги 1–3 ниже.

| Шаг | Цель | Исполнитель | Вход → выход |
|---|---|---|---|
| 1 | Собрать элементы с активного вида | `ViewHelper.CollectVisibleElements` | `ViewPlan` → `Element[]` |
| 2 | Найти периметр: flood-fill по сетке «снаружи» | `PerimeterElementFinder.FindPerimeterElements` | `Element[]` → `PerimeterFindResult` (элементы + сырые оси + `FloodGrid`) |
| 3 | Offset-контур + Id вдоль сторон и Outline-полоса 150 мм | `PlanDimensionCoordinator.BuildPerimeterOffsetLines` → `PerimeterContour` → `PerimeterLineDimensionIds` → `PerimeterContourOffset` | `PerimeterFindResult` + `PlanHostSnapshot` → offset-`ContourLine` с `DimensionElementIds` (тонкие `DetailLine` — в TX размеров) |

Фазы транзакций: шаги 1–3 вне TX размеров (шаг 1 — своя TX с откатом вида). Room Bounding — не шаг периметра: TX `Room Bounding` + Commit, on остаётся
(см. [`AutoDimension-Rooms.md`](AutoDimension-Rooms.md) шаг 2).
Периметр пуст после шага 2 → `Failure`, помещения не считаются.

---

## Шаг 1 — сбор элементов

`ViewHelper.CollectVisibleElements`

Плагин временно отключает обрезку вида и показывает скрытые категории, чтобы ничего не пропустить,
забирает нужные элементы и откатывает временные изменения — вид пользователя не меняется.

1. Временная TX: `CropBoxActive = false`, снять шаблон вида, показать скрытые категории.
2. `CollectElements(view.Id)` по категориям: `OST_Walls`, `OST_StructuralColumns`, `OST_RoomSeparationLines`.
3. RollBack — вид пользователя не меняется.

---

## Шаг 2 — наружный периметр (flood)

`PerimeterElementFinder.FindPerimeterElements` → `PerimeterFindResult`
(элементы + сырые оси стен + оси вытянутых колонн; merge — на шаге 3).

Идея: flood «снаружи» по сетке — пространство за наружной гранью достижимо от края сетки,
внутри здания — нет. Состав периметра определяет только этот признак. `FloodGrid` сохраняется
в результат и переиспользуется на шаге 3 для выбора стороны offset.

| # | Действие |
|---|----------|
| 2.1 | Футпринты: ось `LocationCurve` (тесселляция); `Wall` → ±Width/2; колонна → 4 стороны BBox + filled rect `BBox ± CellSize` |
| 2.2 | Сетка: шаг `PerimeterGridCellMm` (100 мм), margin `PerimeterGridMarginMm` (1000 мм) |
| 2.3 | Штамп: стены — капсула (`StampHalfWidth ≥ CellSize`); колонны — filled rect с pad |
| 2.4 | Flood: BFS от границы сетки → маска «снаружи» |
| 2.5 | Пробы: `MeasureOutsideLength` по сторонам футпринта; `IsExposedEnough`: наружу ≥ `min(PerimeterMinFacadeLengthMm, длина оси)` с одной стороны. Долевого порога нет — Г-образная стена с внутренним плечом (оно раздувает ось, не давая наружной длины) садилась под него |
| 2.5a | Пакет фасада до `PerimeterFacadeMaxWythes` (**5**) слоёв, включая кожу flood (`PerimeterFacadePack.CollectTouching`, BFS по **стенам**): параллель `AreParallel`, along-связь с зазором ≤ ячейки, Δperp ≤ hw₁+hw₂+ячейка. Колонны в flood-наборе остаются, но **не расширяют** пакет (иначе внутренняя стена, касающаяся грани колонны, уезжает в периметр). 6-й слой не берётся |
| 2.6 | Входы в контур (сырые оси, **без** merge): прошедшие отбор `Wall` → центральная линия целиком, либо резаная по наружным интервалам (критерий `CollinearGapMm`, подсегменты короче `PerimeterMinFacadeLengthMm` отбрасываются). Пустой flood-интервал ≠ полная ось: берётся перекрытие со стенами пакета (`CoveredAlong`). Вытянутые колонны (`max(local) ≥ min(local) × ColumnAxisMinAspectRatio`, кэш на тип) → ось вдоль длинной стороны |

Квадратные колонны и линии разделения помещений в debug-контур не входят (остаются в
`PerimeterFindResult.ElementIds`). `WallType.Function` не используется. После отбора геометрия Revit
повторно не читается — оси и направления берутся один раз из `Footprint`.

---

## Шаг 3 — отладочный контур периметра

`PlanDimensionCoordinator.BuildPerimeterOffsetLines` → `PerimeterContour` → `PerimeterContourOffset`.

1. Сырые осевые участки `RawWallSegments` + `ColumnAxisSegments` (merge — внутри `PerimeterContour`; геометрия Revit повторно не читается).
2. Дуги (`WallContourCurveBoxer.BoxCurvedRuns`): связная цепочка ≥2 участков одного SourceId → острый угол по касательным (поворот ≤ 90°), либо хорда (выступ ≤ `ContourCollinearPerpMm`), либо описанный полупрямоугольник.
3. Направление тонких стен (< `PerimeterContourGuideMinWidthMm` 100 мм) приводится к ближайшей стене ≥ 100 мм (`WallContourThickGuide.AlignThinToThick`, параллель ≤ `ContourParallelToleranceDeg`). Merge коллинеарных: Δperp ≤ `ContourCollinearPerpMm` (500 мм), зазор вдоль оси ≤ `CollinearGapMm` (1000 мм); канон слоя и `SourceId` — у самой толстой стены ≥ 100 мм (иначе у самой длинной).
4. `WallContourRayCloser.Close` — сопряжение осей (6 стадий):
   1. ориентация осей;
   2. отсев interior spur (торец у внутренности чужой оси без L-соседа) → `Dropped`;
   3. попарное сопряжение углов: все непараллельные пары, ближайшее пересечение к концу при повороте [30°, 150°] (`|sin| ≥ ContourMinTurnSin`) и ±`ContourRayMaxExtensionMm` (1500 мм);
   4. hang↔hang bridge: незакрытые торцы с евклидом ≤ `ContourRayMaxExtensionMm` и `|sin| ≥ ContourMinTurnSin` → угол в midpoint (жадно по зазору; при зазоре торцов ≤ `ContourCollinearPerpMm` — угол при любом повороте);
   5. рёбра (`BuildEdges`): T-стыки и короткие параллельные stub-хорды дуг → `Dropped`;
   6. переклассификация hang→spur.
   Результат: рёбра с обоими углами; висящие концы идут отдельно, только для диагностики (красные).
5. Fallback, если контур не замкнулся (`FailureReason != null`): (1) `TryStitch` по прямым чёрным осям (без Dropped / колонн / дуг, порог `ContourFacadeExtendMaxMm` 5000 мм); (2) иначе обычный tip-stitch с `ContourRayMaxExtensionMm`. Успех любого прохода подменяет рёбра.
6. Рёбра → Revit `ContourLine` (параллельность стене, пределы координат, `ShortCurveTolerance`); оси висящих участков — отдельно, без колонн и дуг. На каждую сторону — `DimensionElementIds`: старый сбор BoundId ребра ∪ сырые оси стен/колонн **вдоль** линии (`PerimeterLineDimensionIds.Collect`, до offset; параллель `VectorHelper` / AlmostEqualTolerance, Δperp ≤ `ContourCollinearPerpMm` 500 мм, overlap along включая концы) **остаётся**; Outline-полоса вокруг всей линии (`PlanHostSnapshot.CollectOutlineIds`, tes-linked зеркало — `DimensionIdSearchHost.CollectOutlineIds`) **дополняет**, не заменяет вдоль: прямоугольник с отступом `DimensionIdOutlineMm` (**150 мм**) во все стороны (линию не удлиняют); пересечение — нативный `Outline.Intersects` на Cut Plane, любой хост (стена любой ориентации, колонна), Id уникальны (`SortedSet`). Источник осей вдоль — boxed-стены после выравнивания обшивки на толстую + оси колонн **до** merge (merge оставляет `SourceId` самой толстой ≥ 100 мм). Разделители помещений в Id сторон не входят.
7. `PerimeterContourOffset.Apply`: каждая чёрная сторона — `CreateOffset` на `PerimeterOffsetMm` (1000 мм); Id копируются; знак «наружу» — по flood-grid из `FloodGrid` (пробы midpoint ± offset; fallback на центроид, если grid отсутствует или обе пробы одинаковы); линия без компонент, `CurveLoop` и стыковки; сбой `CreateOffset` → исходная линия + warning.
8. Размеры: TX вместе со стадиями помещений; в той же TX рисуются тонкие `DetailLine` offset-сторон (`01 DIM Perim`, вес 1). На каждую offset-сторону (не hang) — одна размерная цепочка по `ContourLine.DimensionElementIds` (`PlanLineDimensioner.TryCreate`; линия удлиняется на `DimensionLineOverhangMm` 50 мм с каждого конца). Порядок цепочек — чистый `DimensionPlacer.Plan` (периметр → горизонтальные комнаты → вертикальные, внутри группы по длине — длинные первыми). До сбора граней из Id остаются стены (`OST_Walls`) и колонны (`OST_StructuralColumns`) с `LevelId` = `view.GenLevel`. Грань → reference, только если её Z пересекает view range (`TopClipPlane`…`ViewDepthPlane`). Along/Crossing — `LineDimensionWitness` (`VectorHelper` / AlmostEqualTolerance); стена вдоль или поперёк → только грани с нормалью вдоль размерной линии (`HostObjectUtils.GetSideFaces`, иначе solid). Свидетели за пределами заданной линии отсекаются (центр грани, проекция на ось, до overhang). Параллельные грани стен с Δalong ≤ `NearbyParallelFaceMm` (25 мм) — одна ссылка (`DimensionFacePick`: тоньше; при равной толщине — длиннее). Параллельность грани — `VectorHelper.IsParallel` (`CrossProduct.IsAlmostEqualTo(XYZ.Zero)`). Cut-edge торцов не берутся. Висящие оси не образмериваются. Пропуск — DBG `dimensions skip: {Reason}, refs {Refs}, faces {Faces}, edges {Edges}, ids {Ids}, miss {Miss}`; не стены — DBG `dimensions category-skip: {Ids}`; стены не этажа плана — DBG `dimensions level-skip: {Ids}`. После Commit — выделение Id offset-сторон (`uidoc.Selection.SetElementIds`).

Один и тот же набор осевых точек и направлений используется от finder до Revit-линий.

---

## Константы периметра (`DimensionThresholds`)

| Константа | Значение | Назначение |
|-----------|----------|------------|
| `PerimeterGridMarginMm` | 1000 мм | запас flood-сетки за габаритом плана |
| `PerimeterGridCellMm` | 100 мм | flood-сетка; задаёт минимальный различимый выступ (≈2 ячейки) |
| `PerimeterMinFacadeLengthMm` | 300 мм | min наружная длина оси (ось короче — целиком) |
| `PerimeterFacadeMaxWythes` | 5 | слоёв пакета фасада (обшивка/утеплитель + конструкция), включая кожу flood |
| `PerimeterOffsetMm` | 1000 мм | простой offset каждой чёрной debug-линии наружу от оси (шаг 3) |
| `PerimeterContourGuideMinWidthMm` | 100 мм | направление стороны контура — по стене ≥ порога; обшивка тоньше не задаёт ось |
| `DimensionLineOverhangMm` | 50 мм | вынос каждого конца размерной линии за свидетели в `TryCreate` (периметр и комнаты; merge/cull/Id не меняются; отсев ссылок — по линии до выноса) |
| `DimensionIdOutlineMm` | 150 мм | AABB вокруг размерной линии периметра во все стороны на Cut Plane: Id любых стен и колонн по `Outline.Intersects` (та же полоса, что у помещений; без дублей) |
| `NearbyParallelFaceMm` | 25 мм | схлопывание параллельных граней стен с нормалью вдоль размерной линии в `TryCreate` (`DimensionFacePick`) |
| `ContourCollinearPerpMm` | 500 мм | Δperp при слиянии коллинеарных осевых участков; natural-gap углов; tip interior / spur tip |
| `CollinearGapMm` | 1000 мм | max зазор вдоль оси при слиянии коллинеарных (along-gap; периметр и room merge) |
| `ContourRayMaxExtensionMm` | 1500 мм | max удлинение/обрезка сегмента до точки сопряжения с соседом |
| `ContourFacadeExtendMaxMm` | 5000 мм | продление прямых чёрных фасадов до пересечения (разрыв у дуги) |
| `ContourMinTurnSin` | 0.5 (sin 30°/150°) | \|sin\| угла между соседями ≥ порога → поворот в [30°, 150°] |
| `ContourParallelToleranceDeg` | 3° | max отклонение стороны контура от направления оси стены |
| `ContourParallelStubMaxDeg` | 10° | max угол для отсечения короткой хорды дуги, параллельной более длинному участку |
| `ColumnAxisMinAspectRatio` | 2 | min max/min XY FamilySymbol колонны для debug-оси (шаг 3); кэш на тип; не world-AABB |
| `RoomBoundingWallOnMinWidthMm` | 100 мм | стадия 02 помещений: RB on у утеплителя и видимых ≥ 100 мм, остаётся в модели, off не ставится; мин. толщина стены-цели hole-пары (шаг 7) |
| `FinishWallMaxWidthMm` | 50 мм | fallback веса Finish в 2.5a (1…50 мм); Room Bounding не использует |

Runtime: pad колонн = `PerimeterGridCellMm`; вес итоговых линий периметра = `PlanDebugLineHelper.ThinWeight` (1).

---

## Ограничения периметра

- Периметр — по виду; помещения — по уровню документа.
- Отладочный контур строится по осям найденных стен и вытянутых колонн периметра (merge + ray closer + tip-stitch fallback); квадратные колонны и линии разделения в контур не входят.
- Стена с обеими сторонами «внутри» — не периметр (flood-инвариант).
- Разрыв контура > ячейки сетки → протечка flood.

---

## Известные дефекты периметра

| Дефект | Симптом |
|--------|---------|
| Проёмы не штампуются | flood утекает через двери/окна |

---

## Backlog периметра

| Pri | Задача |
|-----|--------|
| — | — |

---

## Диагностика периметра

Периметр (шаги 2–3: `PerimeterElementFinder`, `PerimeterContour`, `PerimeterContourOffset`) в лог
не пишет — единственный след — итоговая строка `== Result: perimeter {Perimeter}, rooms {Room} ==`.
Диагностика — по выделенным на виде элементам offset-сторон.

| Симптом | Где смотреть |
|---------|--------------|
| Пустой периметр | `perimeterFindResult.ElementIds` пуст (`SelectedCount == 0`) → `DimensionResult.Failure("Наружные элементы периметра не найдены.")` |
| Стена не попала в периметр | стена не собрана `CollectVisibleElements` (невидима на виде); далее — `PerimeterElementFinder` (flood-классификация, порог `PerimeterMinFacadeLengthMm`, пакет фасада до 5 слоёв `PerimeterFacadePack`) |
| Стена без Room Bounding | витраж и член группы не трогаются (`IsCurtain` / `GroupId`); RB off не ставится |
| Красный контур / частичный контур | `HangLines` после `PerimeterContour.Build` (на виде не рисуются) → смотреть `WallContourRayCloser.Close` / `TryStitchFallback` |
| Разрыв контура 500–ray мм | conjugacy endpoint band / spur L (не только flood), шаг 3 |
| Tip-to-tip ≤ ray, line-hit не у tip | hang↔hang bridge закрывает пару (не красный Hang), шаг 3 |
| Пологий излом (< 30°) на стыке дуги и стены | bridge по совпавшим торцам (≤ `ContourCollinearPerpMm`), шаг 3 |
