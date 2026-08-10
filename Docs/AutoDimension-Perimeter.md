# Периметральные линии — алгоритм

Алгоритм поиска и отладочной отрисовки контура наружного периметра здания.
Вторая половина конвейера (внутренние помещения) — в [`AutoDimension-Rooms.md`](AutoDimension-Rooms.md).

Ribbon **Auto Dimension** → `AutoDimensionCommand` → `AutoDimensiondHandler` → `PlanDimensionCoordinator.Execute`.
Только **активный** `ViewPlan` (Floor Plan, `Discipline` Architectural, ориентация **Project North**) + `GenLevel`. Оси Grid **не участвуют**.

**Результат (периметр):** отладочные `DetailLine` контура периметра (чёрные — валидные стороны, красные — висящие оси; выделение периметральных элементов в Revit не выполняется).

| | |
|---|---|
| Лог | `%USERPROFILE%\Documents\RevitBIMFusion\Logs\DIM\{DocumentName} DIM.log` (полный путь; файл создаётся только при запуске команды на активном плане этажа) |
| Пороги | [`DimensionThresholds.cs`](../AutoDimensionModule/Core/DimensionThresholds.cs) |
| Модули | [`AutoDimensionModule/AGENTS.md`](../AutoDimensionModule/AGENTS.md) |

---

## Карта шагов (периметр)

| Шаг | Цель | Исполнитель | Вход → выход |
|-----|------|-------------|--------------|
| **1** | Собрать элементы с активного вида | `ViewHelper.CollectVisibleElements` | `ViewPlan` → `Element[]` |
| **2** | Найти периметр: flood-fill по сетке «снаружи» | `PerimeterElementFinder.FindPerimeterElements` | `Element[]` → `PerimeterFindResult` (элементы + сырые оси + `FloodGrid`) |
| **3** | Отладочный контур периметра (чёрные линии наружу) | `PerimeterDimensionService` → `PerimeterContour` → `PerimeterContourOffset` | `PerimeterFindResult` → offset-линии |
| **4** | Включить Room Bounding у толстых стен и утеплителя | `RoomBoundingFilter.Apply` | `Element[]` с шага 1 (без нового поиска) → модель изменена |

**Фазы транзакций** (`PlanDimensionCoordinator.Execute`):
- Вне основной TX: `ClearRoomPolygonCache` → **1 → 2** (сбор элементов + периметр) → **4** (Room Bounding — отдельная Commit-TX).
- Одна основная TX: снятие debug-линий прошлого запуска → отладочный контур **3** (offset-линии периметра) → отрисовка помещений **10**.
- После TX: итог `== Итог: периметр {N}, комнаты {M} ==` и сводка `RoomSide` — выделение в Revit не выполняется.
- Периметр пуст после шага 2 → `Failure`, комнаты не считаются.

---

## 1 — сбор элементов (шаг 1)

`ViewHelper.CollectVisibleElements`

Плагин временно отключает обрезку вида и показывает скрытые категории, чтобы ничего не пропустить,
забирает все стены, колонны и линии разделения помещений с активного вида — и сразу откатывает
эти временные изменения назад. Пользователь этого не видит: его вид остаётся точно таким, каким был.

1. Временная TX: `CropBoxActive = false`, снять шаблон вида, показать скрытые категории.
2. `CollectElements(view.Id)` по категориям: `OST_Walls`, `OST_StructuralColumns`, `OST_RoomSeparationLines`.
3. **RollBack** — вид пользователя не меняется.

---

## 2 — наружный периметр (шаг 2)

`PerimeterElementFinder.FindPerimeterElements` → `PerimeterFindResult`
(элементы + сырые осевые участки стен и оси колонн; merge — в `PerimeterContour`, шаг 3).

**Идея:** flood «снаружи» по сетке — пространство за наружной гранью достижимо от края сетки, внутри
здания недостижимо. Отбор периметра выполняется только по этому признаку. Сетка (`FloodGrid`)
сохраняется в `PerimeterFindResult` и переиспользуется на шаге 3 для выбора стороны offset.

После отбора геометрия Revit повторно не читается — точки центральной линии и направление оси
берутся один раз из уже готового `Footprint`. Ось стены режется по наружным интервалам, если наружная
полоса (union plus∪minus) не покрывает её целиком с зазорами ≤ `ContourCollinearGapMm` (1500 мм);
подсегменты короче `PerimeterMinFacadeLengthMm` отбрасываются. Merge коллинеарных участков сюда не
входит — он выполняется отдельно, в `PerimeterContour` (шаг 3).

| # | Действие |
|---|----------|
| 2.1 | **Футпринты:** ось `LocationCurve` (тесселляция); `Wall` → ±Width/2; колонна → 4 стороны BBox + filled rect `BBox ± CellSize` |
| 2.2 | **Сетка:** шаг `PerimeterGridCellMm` (100), margin 1000 мм. Шаг задаёт разрешение отбора: проба стоит в `max(полутолщина, ячейка) + ячейка` от оси, выступ мельче удвоенной ячейки невидим |
| 2.3 | **Штамп:** стены — капсула, `StampHalfWidth ≥ CellSize`; колонны — filled rect с pad |
| 2.4 | **Flood:** BFS от границы сетки → маска «снаружи» |
| 2.5 | **Пробы:** `MeasureOutsideLength` по сторонам footprint; `IsExposedEnough`: наружу ≥ `min(PerimeterMinFacadeLengthMm, длина оси)` с одной стороны. Долевого порога нет |
| 2.6 | **Контурные входы** (сырые оси, без merge) — см. ниже |

**Почему нет долевого порога (2.5):** доля считалась по сумме на элемент, и Г-образная стена с
внутренним плечом (оно раздувает ось, не давая наружной длины) садилась под порог — на П-образном
плане так терялись 8 фасадных стен с долями 48–49 %.

**Контурные входы (2.6):**
- прошедшие отбор `Wall` → центральная линия целиком, либо резаная по наружным интервалам (см. «Идея»
  выше — критерий `ContourCollinearGapMm`, подсегменты короче `PerimeterMinFacadeLengthMm` отбрасываются);
- вытянутые колонны (`max(local) ≥ min(local) × ColumnAxisMinAspectRatio` по XY геометрии `FamilySymbol`,
  кэш на тип) → ось по центру вдоль длинной стороны;
- merge коллинеарных стен и колонн (Δperp `ContourCollinearPerpMm`, gap `ContourCollinearGapMm`)
  выполняется отдельно, в `PerimeterContour` (шаг 3) — не здесь.

**Итог шага 2:** состав периметра определяет только flood. Квадратные колонны и линии разделения
помещений в debug-контур не входят (остаются в составе `PerimeterFindResult.Elements`); debug-контур
(шаг 3) строится по осям стен и вытянутых колонн через merge + `WallContourRayCloser`.
`WallType.Function` не используется.

---

## 3 — отладочный контур периметра (шаг 3)

`PerimeterDimensionService.DrawDebugLines` строит debug-контур через
`PerimeterContour` в следующем порядке:

1. Берёт сырые осевые участки `PerimeterFindResult.RawWallSegments` + `ColumnAxisSegments` (merge — внутри `PerimeterContour`); `Wall.Location`,
   тесселляция и flood-пробы повторно не вызываются.
2. `WallContourCurveBoxer.BoxCurvedRuns` — дуга (связная цепочка ≥2 участков одного SourceId) →
   острый угол по касательным (поворот ≤ 90°), либо хорда (выступ ≤ `ContourCollinearPerpMm`),
   либо описанный полупрямоугольник (стойка−полка−стойка); до merge.
3. `WallContourRayCloser.Close` — пайплайн из 6 стадий:
   1. ориентация осей;
   2. отсев interior spur;
   3. попарное сопряжение углов — все непараллельные пары, ближайшее пересечение к каждому концу;
      поворот [30°, 150°] при `|sin| ≥ ContourMinTurnSin`, точка в ±`ContourRayMaxExtensionMm`;
   4. hang↔hang bridge — незакрытые tip с евклидом ≤ `ContourRayMaxExtensionMm` и
      `|sin| ≥ ContourMinTurnSin` соединяются углом в midpoint (жадно по зазору); если торцы совпали
      (зазор ≤ `ContourCollinearPerpMm`) — угол ставится при любом повороте;
   5. рёбра (`BuildEdges`): T-стыки и короткие параллельные stub-хорды дуг → `Dropped`;
   6. переклассификация hang→spur (детали — в разделе «Сопряжение осей» ниже).

   Результат: рёбра с обоими углами; висящие концы идут отдельно, только для диагностики.
4. Если `FailureReason != null` — контур пытаются замкнуть двумя fallback-проходами по очереди:
   1. `TryStitch` по **прямым чёрным** осям (без Dropped / колонн / SourceId с ≥2 сегментами = дуга),
      порог `ContourFacadeExtendMaxMm`;
   2. если не помогло — обычный tip-stitch с `ContourRayMaxExtensionMm` (старт с чёрных id, tip
      midpoint или пересечение осей в ±ray).

   Успех любого прохода подменяет рёбра (Hang пустые).
5. `PerimeterContour` переводит рёбра в Revit `Line` (параллельность стене, пределы
   координат, `ShortCurveTolerance`); оси висящих участков — отдельно, **без** колонн и дуг.
6. `PerimeterContourOffset.Apply` — каждая чёрная сторона независимо: `CreateOffset` на
   `PerimeterOffsetMm`; знак «наружу» — по **flood-grid** из `PerimeterFindResult.FloodGrid`
   (пробы midpoint ± offset через `GridFloodFill.IsOutside`; fallback на центроид только если grid
   отсутствует или обе пробы дали одинаковый результат); линия без компонент, `CurveLoop` и стыковки
   углов; сбой `CreateOffset` → исходная линия + warning.
7. Рисует каждую `DetailLine` в **отдельной** `SubTransaction`: офсетнутые валидные — чёрные,
   висящие оси — красные. Ошибка одной стороны не откатывает уже нарисованные.

Слияние коллинеарных (Δperp ≤ `ContourCollinearPerpMm`, зазор оси ≤ `ContourCollinearGapMm`)
выполняется в `PerimeterContour.MergeContourSegments` (`WallContourSegmentMerger`) для стен и осей колонн — finder отдаёт сырые оси.

Один и тот же набор осевых точек и направлений используется от finder до Revit-линий.

### Сопряжение осей (детали `WallContourRayCloser`)

Расширение пайплайна из §3.3:

1. **До conjugacy:** interior spur (торец у внутренности чужой оси без L-соседа на другом торце) →
   `Dropped`; hang с tip у interior тоже переклассифицируется в `Dropped`.
2. **Сопряжение углов:** все непараллельные пары + ближайшее пересечение к каждому концу при
   повороте [30°, 150°] (`|sin| ≥ ContourMinTurnSin`) и ±`ContourRayMaxExtensionMm`. Пересечение
   принимается только если обе оси попадают у своих торцов в полосе `ContourRayMaxExtensionMm` — T
   в середине длинной оси (L > 2×ray) отбрасывается, на стенах ≤ 2×ray отдельной «середины» нет.
   `ContourCollinearPerpMm` здесь используется отдельно — для merge Δperp, natural-gap статистики,
   tip interior / spur tip.
3. **L-сосед free tip** при отсеве interior spur проверяется **анизотропно**: евклид ≤
   `ContourRayMaxExtensionMm`, а вдоль оси у matched торца ≤ `ContourCollinearPerpMm` (симметричный
   ray здесь намеренно не подходит — spur-L должен быть широким по расстоянию, но узким вдоль
   хоста, иначе column past host не остался бы `Dropped`).
4. **hang↔hang bridge** (после conjugacy): незакрытые tip (оба без угла) с евклидом ≤
   `ContourRayMaxExtensionMm` и `|sin| ≥ ContourMinTurnSin` получают угол в midpoint — жадно по
   возрастанию зазора, каждый tip не более одного bridge, уже закрытый conjugacy tip не
   перезаписывается. Требование `|sin|` снимается, если зазор tip↔tip ≤ `ContourCollinearPerpMm` —
   сошедшиеся торцы это вершина пологого излома (касательная сторона дуги ↔ примыкающая стена,
   поворот < 30°), которую не берёт ни merge (оси не коллинеарны), ни conjugacy.
5. **hang→spur** (`ReclassifyInteriorHangSpurs`): тот же анизотропный критерий, если на втором
   торце есть L-сосед (евклид ≤ `ContourRayMaxExtensionMm`, вдоль ≤ `ContourCollinearPerpMm`);
   иначе — tip на host или `DistanceToLine ≤ 500` → `Dropped`.
6. **Диагностика hang:** `ValidButUnassigned` ставится, только если hit ближе к висящему tip.
   Участок с торцом на внутренности другой оси отбрасывается только как внутренняя перегородка — T
   с обоих торцов, либо без валидного угла на втором торце; периметральная стена с нормальным
   углом на другом конце остаётся, её T-конец обрезается по собственному торцу. Короткие почти
   параллельные хорды дуговых стен (≤10°, Δperp ≤ `ContourCollinearPerpMm`) вдоль более длинного
   участка не рисуются. Красный hang отмечает только разрывы фасада — замкнутый контур он не
   подменяет.

---

## 4 — Room Bounding (шаг 4)

`RoomBoundingFilter.Apply(collected, doc)` — перед сбором границ помещений.
Отдельная **Commit-TX** → меняет модель (`WALL_ATTR_ROOM_BOUNDING`): только **включает**.
Выключение Room Bounding и красные debug-оси RB-off **не выполняются**.

Стены отдельно не ищутся: `Apply` переиспользует тот же `collected` с шага 1 (все стены, колонны
и линии разделения помещений активного вида) и сам отфильтровывает не-`Wall`. Для каждой `Wall` —
**первый подходящий** пункт:

| # | Условие | Room Bounding |
|---|---------|---------------|
| 1 | группа модели «Витражи» | не трогать |
| 2 | стена в Model Group (`GroupId` ≠ Invalid) | не трогать (иначе Ungroup) |
| 3 | **Утеплитель** | **on** |
| 4 | `Width` (по целым мм) ≥ 100 мм | **on** |
| 5 | иначе | не трогать |

### Утеплитель и витраж — `BoundaryWeightResolver.GetModelGroup`

Условие одно — типовой параметр `WallType` «Группа модели» (точное совпадение строки, слой
`CompoundStructure` не проверяется): `Утеплители` → Room Bounding **on**, `Витражи` → не трогать.

Тот же параметр — единственный источник веса грани на шаге 6.4а (см. [`AutoDimension-Rooms.md`](AutoDimension-Rooms.md)),
так что классификация стен во всём модуле одна и читается одним вызовом `BoundaryWeightResolver.GetModelGroup(wall)`.

---

## Константы периметра (`DimensionThresholds`)

| Константа | Значение | Назначение |
|-----------|----------|------------|
| `PerimeterGridMarginMm` | 1000 мм | запас flood-сетки за габаритом плана |
| `PerimeterGridCellMm` | 100 мм | flood-сетка; задаёт минимальный различимый выступ (≈2 ячейки) |
| `PerimeterMinFacadeLengthMm` | 300 мм | min наружная длина оси (ось короче — целиком) |
| `PerimeterOffsetMm` | 1000 мм | простой offset каждой чёрной debug-линии наружу от оси (шаг 3) |
| `ContourCollinearPerpMm` | 500 мм | Δperp при слиянии коллинеарных осевых участков; natural-gap углов; tip interior / spur tip (не полоса торца conjugacy) |
| `ContourCollinearGapMm` | 1500 мм | max зазор вдоль оси при слиянии коллинеарных (разрыв у колонны) |
| `ContourRayMaxExtensionMm` | 1500 мм | max удлинение/обрезка сегмента до точки сопряжения с соседом |
| `ContourFacadeExtendMaxMm` | 5000 мм | продление прямых чёрных фасадов до пересечения (разрыв у дуги) |
| `ContourMinTurnSin` | 0.5 (sin 30°/150°) | |sin| угла между соседями ≥ порога → поворот в [30°, 150°] |
| `ContourParallelToleranceDeg` | 3° | max отклонение стороны контура от направления оси стены |
| `ContourParallelStubMaxDeg` | 10° | max угол для отсечения короткой хорды дуги, параллельной более длинному участку |
| `ColumnAxisMinAspectRatio` | 2 | min max/min XY FamilySymbol колонны для debug-оси (шаг 3); кэш на тип; не world-AABB |
| `RoomBoundingWallOnMinWidthMm` | 100 мм | Room Bounding on (шаг 4); сравнение по целым мм |

Runtime: pad колонн = `PerimeterGridCellMm`; вес линий периметра (чёрный контур и красная диагностика) = 10.

---

## Ограничения периметра

- Периметр — по виду; помещения — по уровню документа.
- Отладочный контур строится по осям найденных стен и вытянутых колонн периметра
  (merge + ray closer + tip-stitch fallback);
  квадратные колонны и линии разделения в контур не входят.
- Стена с обеими сторонами «внутри» — не периметр (flood-инвариант).
- Разрыв контура > ячейки сетки → протечка flood.
- Шаг 4 **меняет модель** (включает Room Bounding у толстых стен и утеплителя; выключение не выполняется).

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

| Симптом | Где смотреть |
|---------|--------------|
| Пустой периметр | шаг 2: INF `периметр: геометрия не собрана` (нет геометрии) либо `периметр: элементов {Elements}, выбрано {Selected}, …` (всё отсеял flood) |
| Стена не попала в периметр | нет per-элементного лога — только агрегаты: DBG `flood: до классификации пропущено стен: {Count}` (нет footprint/оси) и INF `периметр: …, отсеяно {Rejected}, колонн-отсеяно {ColumnRejected}` (не прошла flood-порог) |
| Лишние interior / протечка flood | WRN `flood-подозрение: стена {ElementId}: обе стороны наружу (…)`; INF `flood: снаружи {Outside}/{Open} ({OutsidePercent}%), занято {Occupied}` (шаг 2) |
| Красный контур не нарисован | шаг 3: 0 валидных сторон после лучей / все стороны отклонены Revit; WRN `контур: {Reason}` |
| Частичный / красный контур | чёрные = валидные стороны; красные = висящие оси фасада (WRN `контур: висящий {End} стены {ElementId} …` — отказ `mid`/`band`/`sin`/`ValidButUnassigned`, угол для этого tip не назначен, не «валиден у другого tip»); interior spur → `Dropped`, не красным (шаг 3) |
| Разрыв контура 500–ray мм | conjugacy endpoint band / spur L (не только flood), шаг 3 |
| Tip-to-tip ≤ ray, line-hit не у tip | hang↔hang bridge закрывает пару (не красный Hang), шаг 3 |
| Сторона дуги не построена, WRN hang у обоих торцов в одной точке | пологий излом (< 30°) на стыке дуги и стены: bridge по совпавшим торцам (≤ `ContourCollinearPerpMm`), шаг 3 |
| Стена не получила Room Bounding | нет per-стенного лога — только агрегат INF `RB включено {Changed}: толстых {Thick}, утеплитель {Insulation}, витражей {Curtain}, в группах {Grouped}` (шаг 4); причину по конкретной стене нужно проверять по правилам из раздела «4 — Room Bounding», а не по логу |
