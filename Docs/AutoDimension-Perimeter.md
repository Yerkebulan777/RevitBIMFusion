# Периметр — алгоритм (стадия 1)

Поиск и отладочная отрисовка контура наружного периметра здания.
Помещения (стадии 2–7) — в [`AutoDimension-Rooms.md`](AutoDimension-Rooms.md).

Ribbon Auto Dimension → `AutoDimensionCommand` → `PlanDimensionCoordinator.Execute`.
Только активный `ViewPlan` (Floor Plan, `Discipline` Architectural, ориентация Project North) + `GenLevel`.
Оси Grid не участвуют.

Результат: отладочные `DetailLine` стилем `01 DIM Perim` — чёрные (валидные стороны контура)
и красные (висящие оси фасада); выделение периметральных элементов в Revit не выполняется.

| | |
|---|---|
| Лог | `%USERPROFILE%\Documents\RevitBIMFusion\Logs\DIM\{DocumentName} DIM.log` (полный путь; файл создаётся только при запуске команды на активном плане этажа) |
| Пороги | [`DimensionThresholds.cs`](../AutoDimensionModule/Core/DimensionThresholds.cs) |
| Модули | [`AutoDimensionModule/AGENTS.md`](../AutoDimensionModule/AGENTS.md) |

---

## Карта шагов (периметр)

Стадия 1 конвейера; подшаги 1–4 ниже.

| Шаг | Цель | Исполнитель | Вход → выход |
|---|---|---|---|
| 1 | Собрать элементы с активного вида | `ViewHelper.CollectVisibleElements` | `ViewPlan` → `Element[]` |
| 2 | Найти периметр: flood-fill по сетке «снаружи» | `PerimeterElementFinder.FindPerimeterElements` | `Element[]` → `PerimeterFindResult` (элементы + сырые оси + `FloodGrid`) |
| 3 | Отладочный контур (offset наружу) | `PerimeterDimensionService` → `PerimeterContour` → `PerimeterContourOffset` | `PerimeterFindResult` → `DetailLine` (`01 DIM Perim`) |
| 4 | Включить Room Bounding у толстых стен и утеплителя | `RoomBoundingFilter.Apply` | `Element[]` с шага 1 → модель изменена |

Фазы транзакций: шаги 1–2 вне основной TX; шаг 4 — отдельная Commit-TX; шаг 3 — в основной TX
(снятие debug-линий прошлого запуска → стили `01`…`07` → контур). Периметр пуст после шага 2 →
`Failure`, помещения не считаются.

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
(элементы + сырые осевые участки стен + оси вытянутых колонн; merge — на шаге 3).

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
| 2.6 | Входы в контур (сырые оси, **без** merge): прошедшие отбор `Wall` → центральная линия целиком, либо резаная по наружным интервалам (критерий `CollinearGapMm`, подсегменты короче `PerimeterMinFacadeLengthMm` отбрасываются); вытянутые колонны (`max(local) ≥ min(local) × ColumnAxisMinAspectRatio`, кэш на тип) → ось вдоль длинной стороны |

Квадратные колонны и линии разделения помещений в debug-контур не входят (остаются в
`PerimeterFindResult.Elements`). `WallType.Function` не используется. После отбора геометрия Revit
повторно не читается — оси и направления берутся один раз из `Footprint`.

---

## Шаг 3 — отладочный контур периметра

`PerimeterDimensionService.DrawDebugLines` → `PerimeterContour` → `PerimeterContourOffset`.

1. Сырые осевые участки `RawWallSegments` + `ColumnAxisSegments` (merge — внутри `PerimeterContour`; геометрия Revit повторно не читается).
2. Merge коллинеарных: Δperp ≤ `ContourCollinearPerpMm` (500 мм), зазор вдоль оси ≤ `CollinearGapMm` (1000 мм).
3. Дуги (`WallContourCurveBoxer.BoxCurvedRuns`): связная цепочка ≥2 участков одного SourceId → острый угол по касательным (поворот ≤ 90°), либо хорда (выступ ≤ `ContourCollinearPerpMm`), либо описанный полупрямоугольник.
4. `WallContourRayCloser.Close` — сопряжение осей (6 стадий):
   1. ориентация осей;
   2. отсев interior spur (торец у внутренности чужой оси без L-соседа) → `Dropped`;
   3. попарное сопряжение углов: все непараллельные пары, ближайшее пересечение к концу при повороте [30°, 150°] (`|sin| ≥ ContourMinTurnSin`) и ±`ContourRayMaxExtensionMm` (1500 мм);
   4. hang↔hang bridge: незакрытые торцы с евклидом ≤ `ContourRayMaxExtensionMm` и `|sin| ≥ ContourMinTurnSin` → угол в midpoint (жадно по зазору; при зазоре торцов ≤ `ContourCollinearPerpMm` — угол при любом повороте);
   5. рёбра (`BuildEdges`): T-стыки и короткие параллельные stub-хорды дуг → `Dropped`;
   6. переклассификация hang→spur.
   Результат: рёбра с обоими углами; висящие концы идут отдельно, только для диагностики (красные).
5. Fallback, если контур не замкнулся (`FailureReason != null`): (1) `TryStitch` по прямым чёрным осям (без Dropped / колонн / дуг, порог `ContourFacadeExtendMaxMm` 5000 мм); (2) иначе обычный tip-stitch с `ContourRayMaxExtensionMm`. Успех любого прохода подменяет рёбра.
6. Рёбра → Revit `Line` (параллельность стене, пределы координат, `ShortCurveTolerance`); оси висящих участков — отдельно, без колонн и дуг.
7. `PerimeterContourOffset.Apply`: каждая чёрная сторона — `CreateOffset` на `PerimeterOffsetMm` (1000 мм); знак «наружу» — по flood-grid из `FloodGrid` (пробы midpoint ± offset; fallback на центроид, если grid отсутствует или обе пробы одинаковы); линия без компонент, `CurveLoop` и стыковки; сбой `CreateOffset` → исходная линия + warning.
8. Отрисовка: каждый `DetailLine` в отдельной `SubTransaction` — офсетнутые валидные чёрные, висящие оси красные. Ошибка одной стороны не откатывает уже нарисованные.

Один и тот же набор осевых точек и направлений используется от finder до Revit-линий.

---

## Шаг 4 — Room Bounding

`RoomBoundingFilter.Apply(collected)` — перед сбором границ помещений. Отдельная Commit-TX → меняет
модель (`WALL_ATTR_ROOM_BOUNDING`): только включает; выключение и красные debug-оси RB-off не выполняются.

Стены отдельно не ищутся: `Apply` переиспользует тот же `collected` с шага 1. Для каждой `Wall` —
первый подходящий пункт:

| # | Условие | Room Bounding |
|---|---------|---------------|
| 1 | «Группа модели» = Витражи | не трогать |
| 2 | стена в Model Group (`GroupId` ≠ Invalid) | не трогать |
| 3 | «Группа модели» = Утеплители | on |
| 4 | `Width` (целые мм) ≥ `RoomBoundingWallOnMinWidthMm` (100 мм) | on |
| 5 | иначе | не трогать |

«Группа модели» — типовой `BuiltInParameter.ALL_MODEL_MODEL` (не поиск по отображаемому имени),
проверка `Contains` маркера (не точное равенство; слой `CompoundStructure` не проверяется). Тот же
параметр — единственный источник веса грани в стадии 2 помещений (подшаг 2.5a), так что
классификация элементов во всём модуле одна: `GetModelGroup` + `MatchesModelGroup`.

---

## Константы периметра (`DimensionThresholds`)

| Константа | Значение | Назначение |
|-----------|----------|------------|
| `PerimeterGridMarginMm` | 1000 мм | запас flood-сетки за габаритом плана |
| `PerimeterGridCellMm` | 100 мм | flood-сетка; задаёт минимальный различимый выступ (≈2 ячейки) |
| `PerimeterMinFacadeLengthMm` | 300 мм | min наружная длина оси (ось короче — целиком) |
| `PerimeterOffsetMm` | 1000 мм | простой offset каждой чёрной debug-линии наружу от оси (шаг 3) |
| `ContourCollinearPerpMm` | 500 мм | Δperp при слиянии коллинеарных осевых участков; natural-gap углов; tip interior / spur tip |
| `CollinearGapMm` | 1000 мм | max зазор вдоль оси при слиянии коллинеарных (along-gap; периметр и room merge) |
| `ContourRayMaxExtensionMm` | 1500 мм | max удлинение/обрезка сегмента до точки сопряжения с соседом |
| `ContourFacadeExtendMaxMm` | 5000 мм | продление прямых чёрных фасадов до пересечения (разрыв у дуги) |
| `ContourMinTurnSin` | 0.5 (sin 30°/150°) | \|sin\| угла между соседями ≥ порога → поворот в [30°, 150°] |
| `ContourParallelToleranceDeg` | 3° | max отклонение стороны контура от направления оси стены |
| `ContourParallelStubMaxDeg` | 10° | max угол для отсечения короткой хорды дуги, параллельной более длинному участку |
| `ColumnAxisMinAspectRatio` | 2 | min max/min XY FamilySymbol колонны для debug-оси (шаг 3); кэш на тип; не world-AABB |
| `RoomBoundingWallOnMinWidthMm` | 100 мм | Room Bounding on (шаг 4); сравнение по целым мм |

Runtime: pad колонн = `PerimeterGridCellMm`; вес линий периметра (чёрный контур и красная диагностика) = `PlanDebugLineHelper.DefaultWeight` (5), как у стадий помещений.

---

## Ограничения периметра

- Периметр — по виду; помещения — по уровню документа.
- Отладочный контур строится по осям найденных стен и вытянутых колонн периметра (merge + ray closer + tip-stitch fallback); квадратные колонны и линии разделения в контур не входят.
- Стена с обеими сторонами «внутри» — не периметр (flood-инвариант).
- Разрыв контура > ячейки сетки → протечка flood.
- Шаг 4 меняет модель (включает Room Bounding у толстых стен и утеплителя; выключение не выполняется).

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

Периметр (шаги 2–3: `PerimeterElementFinder`, `PerimeterContour`, `PerimeterDimensionService`) в лог
не пишет — единственный след — итоговая строка `== Result: perimeter {Perimeter}, rooms {Room} ==`.
Диагностика — по отладочным линиям на виде (`01 DIM Perim`: чёрные — валидные стороны, красные —
висящие оси фасада).

| Симптом | Где смотреть |
|---------|--------------|
| Пустой периметр | `perimeterFindResult.SelectedCount == 0` → `DimensionResult.Failure("Наружные элементы периметра не найдены.")` |
| Стена не попала в периметр | стена не собрана `CollectVisibleElements` (невидима на виде); далее — `PerimeterElementFinder` (flood-классификация, порог `PerimeterMinFacadeLengthMm`) |
| Стена без Room Bounding | счётчики `витражей` / `в группах` в DBG `RB enabled …` (витражи, стены в группах и без параметра пропускаются) |
| Красный контур не нарисован / частичный контур | на виде: 0 чёрных линий после `PerimeterContour.Build` → смотреть `WallContourRayCloser.Close` / `TryStitchFallback` |
| Разрыв контура 500–ray мм | conjugacy endpoint band / spur L (не только flood), шаг 3 |
| Tip-to-tip ≤ ray, line-hit не у tip | hang↔hang bridge закрывает пару (не красный Hang), шаг 3 |
| Пологий излом (< 30°) на стыке дуги и стены | bridge по совпавшим торцам (≤ `ContourCollinearPerpMm`), шаг 3 |
