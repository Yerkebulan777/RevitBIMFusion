# Помещения — алгоритм (стадии 2 / 3 / 6 / 7)

Сбор, жадный merge finish-линий, offset и отладочная отрисовка границ внутренних помещений.
Периметр (стадия 1) — в [`AutoDimension-Perimeter.md`](AutoDimension-Perimeter.md).

Ribbon Auto Dimension → `AutoDimensionCommand` → `PlanDimensionCoordinator.Execute`.
Только активный `ViewPlan` (Floor Plan, `Discipline` Architectural, ориентация Project North) + `GenLevel`.
Оси Grid не участвуют, кроме шага 7.1 (удлинение победителя hole-пары) и дотяга `RoomHole` на шаге 3.

Результат: отладочные `DetailLine`. Переключение стадий — ВГ → Категории аннотаций → Линии.
Номер шага = номер стиля (один счётчик, не два). 04 и 05 сняты.

| Шаг | Стиль | Цвет |
|---|---|---|
| 1 | `01 DIM Perim` | чёрный (висящие — красный) — периметр, свой конвейер |
| 2 | `02 DIM Finish` | серый по весу (`RoomHole` тёмный → `Invisible` светлый) — после локального merge |
| 3 | `03 DIM Offset` | голубой `(150, 198, 248)` — после offset + дотяга/отсева |
| 6 | `06 DIM CrossMerge` | синий `(50, 115, 205)` |
| 7 | `07 DIM Finish` | почти чёрно-синий `(8, 25, 80)` |
| — | `07 DIM Normal` | красный `(255, 0, 0)` — 50-мм штрих нормали от середины каждой финальной линии в сторону границы помещения; диагностический оверлей финала, не стадия конвейера |

Стадии 03 / 06 / 07 — один синий тон, светлее → темнее. Каждая стадия рисует **оставшееся** после своей
операции (отсеянное на ней на следующие снимки не попадает).

Каждый стиль — снимок после своей стадии: включив в ВГ только нужную подкатегорию,
видно состояние ровно после этой стадии, без скрытого отсева с других стадий.
02 = finish + локальный merge; 03 = offset + дотяг/отсев; 06 = общий merge; 07 = hole-пары + фильтр.

Отсев во всём конвейере ровно в двух местах (намеренно, для точной настройки алгоритма):

1. Шаг 2 — IFC-кривые короче `PreMergeMinSegmentLengthMm` (25 мм).
2. Шаг 3 — длина/вес (`MinLengthMmForWeight`), одним проходом с дотягиванием до стены, до общего merge. Shared-дубли и вложенные встречные (шаг 7) — отдельные геометрические правила финальной стадии. `Invisible` отсекается здесь всегда (`room-drop short: {Reason}, ids {Ids}`).

В коде и порогах историческая нумерация (`9.1`/`9.2` в именах и DBG-тегах) не отражает шаги ниже —
соответствие исходным местам дано в скобках при первом упоминании.

| | |
|---|---|
| Лог | `%USERPROFILE%\Documents\RevitBIMFusion\Logs\DIM\{DocumentName} DIM.log` (полный путь; файл создаётся только при запуске команды на активном плане этажа) |
| Пороги | [`DimensionThresholds.cs`](../AutoDimensionModule/Core/DimensionThresholds.cs) (мм), [`RoomLineAngleTolerance.cs`](../AutoDimensionModule/Services/RoomLineAngleTolerance.cs) (градусы merge-пары) |
| Модули | [`AutoDimensionModule/AGENTS.md`](../AutoDimensionModule/AGENTS.md) |

---

## Карта шагов (помещения)

| Шаг | Цель | Исполнитель | Вход → выход | Стиль |
|---|---|---|---|---|
| 2 | finish-контур (IFC) + привязка ElementId + вес + дотяг коллинеарных разрывов + локальный greedy merge | `TransactionGroup`: `Apply` + Commit → `GetRoomsOnLevel` → `CollectBoundaryLines` (`Build` + `RoomFinishGapCloser.Close` + `MergeInsideRoom`) → откат группы | `ViewPlan` → локально смерженные `RoomLine[]` (коллинеарные мосты склеены); угол пары 0.5°; Invisible Δperp 50 мм | `02` |
| 3 | Табличный inward-offset + отсев по длине/весу + дотягивание концов до стены/Grid — до общего merge | `RoomOffsetLineBuilder.ApplyOffset` → `RoomLineWallExtender.Extend` | смерженные → офсетнутые, отсеянные + раздвинутые | `03` |
| 6 | Общий greedy merge всех линий (комната не важна) | `RoomLineMerger.Merge` | после дотяга/отсева (шаг 3) → смерженные; угол пары 0.5°; середина не ближе половины штатного offset к каждой исходной границе; `Invisible` к merge не доходит | `06` |
| 7 | Hole-пары → победитель → удлинение → drop loser; затем shared-дубли и вложенные встречные — финал | `RoomHolePairResolver.Apply` → `RoomBoundaryFilter.Apply` | общие → отфильтрованные (финальные линии) | `07` |

Нумерация = порядок выполнения. Финальные линии — выход шага 7: снимок `07 DIM Finish`,
к нему `07 DIM Normal` — красные штрихи нормалей (не стадия).

Фазы транзакций: `TransactionGroup` — TX RB (**Commit**, авто-regen помещений) → шаги 2 / 3 / 6 / 7 в памяти →
**RollBack группы**. Отдельная TX отрисовки — периметр + стадии 2 / 3 / 6 / 7 (**Commit**). После неё —
итог `== Result: … ==` и DBG-сводка `RoomSide`.

---

## Допуски угла (0.5°)

Один порог `RoomLineAngleTolerance.MergePairDegrees` (**0.5°**) на всех room-проверках
параллельности / сонаправленности / «строго перпендикулярна»:

| Где | Критерий |
|-----|----------|
| Merge и дотяг разрывов (2.8 / 2 / 6) | оси: \|sin\| **<** sin 0.5°; нормали: `Dot ≥ cos 0.5°` |
| Hole-пары и nested (шаг 7) | те же оси: \|sin\| < sin 0.5° |
| IFC-петля (2.3), ray-fallback (2.5) | \|sin\| < sin 0.5° |
| Дотяг до стены/Grid (3 / 7) | «строго перпендикулярна»: \|cos\| < sin 0.5° |

Периметр (`ContourParallelToleranceDeg` 3°) и `VectorHelper` (3°) не входят — свой конвейер.
Ровно 0.5° для `AreParallel` — нет (строго `<`).

Δperp для пары, где хотя бы одна линия — `Invisible`:

| Шаг | Δperp |
|-----|-------|
| 2, комната ≥ 10 м² | `InvisibleMergePerpMm` **50 мм** |
| 2, комната < 10 м² | `Invisible` в локальный merge не входит |
| 6 | `Invisible` не доходит — отсев шага 3 выполняется до merge |

Along-gap для `Invisible` на шаге 2 — `InvisibleMergeAlongGapFactor` (1 % → 10 мм при `CollinearGapMm` 1000).
Линии веса `Invisible` не снимаются до шага 3 (`Invisible always`); шаг 3 идёт до merge, поэтому в merge их уже нет.

---

## Шаг 2 — finish-контур, ElementId, вес, build

`RoomBoundaryCollector.Collect(rooms, view, logger)` — оркестратор шага 02 (сбор → Build → локальный merge). После подшага 2.1
цикл по комнатам делает 2.2–3 целиком на одну комнату (сбор → Build → локальный merge). Кэши
веса+видимости и оси стен — общие на цикл (без повторных `GetElement` / `IsElementVisibleInView`).

### 2.1 — помещения на уровне

`GetRoomsOnLevel(view)` → `List<Room>`, сортировка по `Area` по убыванию (большие первыми — их
границы опорные для `sharedSmall` на шаге 6). Сбор помещений: `TransactionGroup` → TX
`RoomBoundingFilter.Apply` + **Commit** (авто-regen контура) → чтение комнат и IFC →
**RollBack группы**, Room Bounding как был. Контур и веса уже в `RoomLine`.

`Apply` — одно решение на стену (`collected` ∪ стены уровня по `GenLevel`):

| # | Условие | Room Bounding |
|---|---------|---------------|
| 1 | «Группа модели» = Витражи, или `WallKind.Curtain` | не трогать |
| 2 | стена в Model Group (`GroupId` ≠ Invalid) | не трогать |
| 3 | «Группа модели» = Утеплители | on |
| 4 | видима на виде, `Width` (целые мм) ≥ `RoomBoundingWallOnMinWidthMm` (100 мм) | on |
| 5 | невидима на виде, `Width` 1…100 мм, RB сейчас on | off |
| 6 | иначе | не трогать |

Витраж, видимость и группа — `BoundaryWeightResolver` (тот же, что вес грани в 2.5a).
Один порог on/off — без полосы 51–99 мм. Модель после команды не меняется.

1. Уровень — `view.GenLevel`; нет уровня → пустой список.
2. Кандидаты: `SpatialElement` + `RoomFilter` + `ElementLevelFilter(GenLevel)` — по всему документу на уровне, не только видимые на текущем виде.
3. Валидность: `Location is LocationPoint` и `Area > 0`. Not Placed / Not Enclosed / Redundant не идут; из модели ничего не удаляется.

### 2.2 — исходные границы (источник ElementId)

`GetBoundarySegments(Finish, StoreFreeBoundaryFaces = true)` → `BoundarySegment[]` — какой элемент
образует каждую грань (стена, линия разделения и т.д.). Геометрию комнатных линий не строит.

### 2.3 — IFC finish-контур

`ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray(room, options, cleanCurves: true)` → замкнутые
`CurveLoop[]` по чистовой отделке (внутренняя поверхность стен с учётом штукатурки/облицовки).
Нет петель (помещение не замкнуто) → комната пропускается.

1. `CurveLoop.IsOpen()` — **до** любого отсева (сырое состояние «как отдал Revit»): счётчики в логе `IFC: closed {Closed}, open {Open}, no contour {Empty}` по `Room.Number`.
2. Закрытие разрывов петли (`RoomIfcLoopCloser` / `LoopGapCloser`), каждый стык конец→начало (включая последняя↔первая): угол Г (оба конца не доходят до пересечения) — дотяг **всегда**; иначе разрыв > `IfcLoopGapMm` (500 мм) → вставить прямое ребро; разрыв ≤ 500 мм и коллинеарные (|Δperp| ≤ `IfcLoopCollinearPerpMm` 50 мм, параллельность 0.5°) → оба конца на середину зазора. Лог `IFC gaps: inserted {Inserted}, corners {Corners}, collinear {Collinear}`.
3. Тесселляция кривых → только потом привязка ElementId (2.5).

### 2.4 — полигон комнаты

Каждая кривая контура тесселируется один раз → `GeometryHelper.RegisterRoomPolygon`: внешний контур
(наибольшая площадь) нормализуется в CCW, внутренние «дыры» (колонны, шахты) — в CW, так что
interior всегда остаётся слева от обхода (polygon-with-holes). Кэш по `Room.Id` (сброс в начале
команды, `ClearRoomPolygonCache`); используется при построении finish-линий для внутренней нормали.

### 2.5 — привязка кривой к элементу (ElementId)

`ResolveElementId(midpoint, candidates)`: midpoint кривой проецируется на кривую каждого кандидата
(исходные `BoundarySegment` из 2.2, **все** петли комнаты) — в допуск идёт XY-расстояние
(`TopologyPoint`, Z отбрасывается); свободная грань с `InvalidElementId` не участвует.
Берётся ближайший в пределах `ElementMatchToleranceMm` (300 мм) и его `ElementId`.

Промах → ray-fallback по наружной нормали (winding-сопоставление подхорды с ребром полигона 2.4)
для кривой любой длины: луч до ближайшей стены активного вида; грань ближе
`BoundaryIdRayMaxMm` (300 мм) → её `ElementId`. Двойной fallback: промах прямого луча → зеркальный;
принимается только если прямое направление не нашло стены ближе `BoundaryIdRayMirrorMinRatio` (2×)
раз — иначе это соседняя стена по другую сторону, а не инверсия знака (WRN `[DEBUG-ray] winding inverted`).

Кривая без ElementId и длиной ≤ `BoundaryNoIdSkipMaxMm` (50 мм) не становится сегментом
и не пишется в лог. Длиннее → ERR
`boundary-id {Room}: curve {LengthMm} mm at ({Xm} mm; {Ym} mm) has no element id` (длина и середина
кривой — искать на плане) и вес `Invisible` (срез всегда на шаге 3). Поиск сработал → INF
`boundary-id {Room}: curve {LengthMm} mm at ({Xm} mm; {Ym} mm) via {Source} id={ElementId}`:
`xy` (только ≤ 50 мм), `ray`, `ray-inverted`. В `Per-room pipeline` — `bound:`. Счётчики в сводке
`room-boundaries: …`: `ray`, `inverted`, `no id`.

### 2.5a — вес грани

Каждая тесселированная грань получает `BoundaryWeight` — единственная характеристика элемента,
идущая дальше в конвейер (ни категория, ни толщина, ни отдельный флаг видимости: видимость свёрнута
в вес). Один проход на каждую IFC-кривую:

```
дыра (петля не max-площадь):
  линия разделения (OST_RoomSeparationLines)          → Invisible
  элемент видим на виде (IsElementVisibleInView)      → RoomHole
  иначе (нет id / невидим)                            → Invisible

внешний контур (BoundaryWeightResolver.Resolve):
  1. нет элемента / не видим на виде                  → Invisible
  2. OST_RoomSeparationLines                           → Invisible
  3. категория не OST_Walls                            → Auxiliary
  4. стена, типовой `ALL_MODEL_MODEL` («Группа модели» / Model, Contains):
       Утеплители                                      → Insulation
       Стены наружные / внутренние, Перегородки        → Wall
       Отделка, Фасады                                 → Finish
       Витражи, Временные конструкции,
       Колонны монолитные                              → Auxiliary
  5. группа не опознана → толщина стены (целые мм; витраж = 0):
       = 0 мм                                          → Auxiliary
       ≤ FinishWallMaxWidthMm (50 мм)                  → Finish
       ≤ WallByWidthMaxMm (150 мм)                     → Wall
       > 150 мм                                        → Auxiliary
```

Маркеры «Стены наружные» / «Стены внутренние» уже содержат «Стены»; `Contains` допускает хвост в
имени группы. Неопознанные значения (и отсутствие параметра) — один `LogWarning` после обхода комнат;
вес при этом всё равно по толщине.

Порог отсева по длине — шаг 3 (`MinLengthMmForWeight`):

| Вес | `BoundaryWeight` | Что это | Отсев, если итоговая длина линии < |
|-----|------------------|---------|------------------------------------|
| 0 | `Insulation` | «Утеплители» | 50 мм |
| 1 | `Wall` | «Стены наружные/внутренние», «Перегородки»; иначе стена 51…150 мм | 100 мм |
| 2 | `Finish` | «Отделка»/«Фасады»; иначе стена 1…50 мм | 150 мм |
| 3 | `RoomHole` | видимая грань внутренней дыры (геометрия петли) | 300 мм |
| 4 | `Auxiliary` | не `OST_Walls` (кроме разделителя); «Витражи»/«Временные конструкции»/«Колонны монолитные»; стена 0 / витраж / > 150 мм | 1000 мм |
| 5 | `Invisible` | невидимое на активном виде; `OST_RoomSeparationLines`; на дыре — невидимое / без элемента / разделитель | всегда |

Порядок enum — это приоритет при мерже: вес смерженной группы — **минимум** по сегментам
(`RoomLine.Weight`). `RoomHole` после `Finish`: один сегмент дыры не утаскивает группу реальных
стен/отделки в `RoomHole`; чистые дыры остаются дырами (hole-пары шага 7 проверяют чистоту по
каждому сегменту, а не по весу линии).

### 2.6 — тесселляция в сегменты

Каждая кривая контура `Tessellate()` (совпавшие точки схлопываются) → линейные
`RoomBoundarySegment(Room, ElementId, Weight, Line)`, по одному элементу на сегмент; дуги становятся
ломаной. IFC-кривая короче `PreMergeMinSegmentLengthMm` (25 мм) в сегменты не идёт (лог `short:`;
это мелкие ступени контура — порог по `ApproximateLength` кривой, не по хорде тесселляции, иначе дуга
развалилась бы). Точки кривой в полигон (2.4) всё равно попадают. Отсева по видимости здесь нет —
вес `Invisible` разбирает шаг 2, уже по построенным `RoomLine`.

### 2.7 — построение finish-`RoomLine`

`RoomOffsetLineBuilder.Build(segments, …)` — одна `RoomLine` на каждый сырой сегмент, без табличного
offset и без отсева. Нормаль + оси + along-интервал +
`PerpOffset = mid · perpendicular` (без табличного сдвига); `Segments` — одна исходная
`RoomBoundarySegment`; `Weight` / `Rooms` / `Dominant` кэшируются.

Внутренняя нормаль к грани — `GeometryHelper.ResolveRoomSideNormal` (счётчики в DBG `RoomSide`),
три уровня по убыванию приоритета:

1. Winding — ребро полигона (2.4), почти параллельное сегменту (`|cos| ≥ 0.985`) и в пределах 100 мм от midpoint; interior слева от обхода → нормаль `(−dir.Y, dir.X, 0)`; защитная проба ±150 мм (неоднозначный знак → уровень не срабатывает).
2. Polygon probe — лесенка проб `[0.25, 0.5, 0.75]` × 50…250 мм по кэшированному полигону (`IsPointInsidePolygon`).
3. GetRoomAtPoint — те же пробы через `GetRoomAtPoint` (`IsPointInRoom`).

Ни один уровень не сработал → знак по точке размещения помещения (`Room.Location`), WRN
`RoomSide fail`. Builder использует нормаль только как hint: сам нормализует `Direction` грани,
строит `Perpendicular = rot90(Direction)` и при необходимости разворачивает — пара ортонормирована.

### 2.8 — дотяг коллинеарных разрывов (стадия 02, до локального merge)

`RoomFinishGapCloser.Close` — сразу после Build, **до** `MergeInsideRoom`. Закрывает только
коллинеарные разрывы контура на самих finish-линиях, не группируя и не снимая их. Перпендикулярные
углы (Г) не дотягиваются нигде в room-flow.

Коллинеарные разрывы — допуски merge (шаг 2): параллельность и сонаправленные нормали
(≤ `MergePairDegrees` 0.5°, `|sin| < sin 0.5°`, `Dot ≥ cos 0.5°`),
along-gap ≤ `CollinearGapMm` (1000 мм, ×3 с `RoomHole`); Δperp — плоский `FinishBoundaryMergeMm`
(300 мм) без масштаба по длине (масштабированный порог — только у merge, шаги 2/6). Удлиняется
только конец **короткой** линии до конца длинной
(точной проекцией точки `PointAt` → `Dot(item.Direction)`) — merge на 02 получает тот же
along-интервал. Повторный проход до пустого
изменения (рост интервалов закрывает соседние зазоры).

Линии веса `Invisible` в дотяге не участвуют — их правила (мост 50 мм / 1 % или снятие, малые
комнаты < 10 м² — снятие до merge) остаются в `Merge` на 02. Лог: DBG
`finish-closure (02): {Bridges} gaps bridged`.

---

### 2.9 — локальный merge

`RoomLineMerger.MergeInsideRoom` — в цикле комнаты, сразу после дотяга коллинеарных разрывов (2.8).
Merge — **внутри помещения**, только коллинеарная склейка: перпендикулярные концы (угол Г)
не дотягиваются. Общий merge всех линий (комната не важна) — шаг 6. Коллинеарные мосты уже
закрыты на 02 — здесь они склеиваются в группы.

1. Комната < `SmallRoomAreaM2` (10 м²): чисто `Invisible` остаются на снимке 02, но не участвуют в merge.
2. `Merge` проходами до фикспоинта:
   - допустимость пары: параллельность и сонаправленные нормали (`RoomLineAngleTolerance.MergePairDegrees` 0.5°: `|sin| < sin 0.5°`, `Perpendicular · Perpendicular ≥ cos 0.5°`), Δperp ≤ порога по средней длине двух линий пары (`ResolveMergePerpGapMm`: L ≤ 3 м → 300 мм, 3 м < L ≤ 5 м → 500 мм, L > 5 м → 1000 мм), along-gap ≤ `CollinearGapMm` (1000 мм) — либо × `RoomHoleMergeGapFactor` (3), если вес любой стороны — `RoomHole`;
   - линия веса `Invisible`: склейка только с коллинеарной при Δperp ≤ `InvisibleMergePerpMm` (50 мм) и along-gap `InvisibleMergeAlongGapFactor` (1 %); одиночки остаются на снимке 02;
   - пары сканируются по индексам, первая допустимая склеивается сразу (порядок склейки не важен — важен только фикспоинт);
   - сравнение относительное: короткая линия пересчитывается в базис длинной (`ProjectInto`) — иначе у модели вдали от origin набегает фиктивный зазор;
   - останов — полный проход без склеек (фикспоинт); O(n²) на проход.

Правила группы: базис — самая длинная грань (остальные перепроецируются); вес — минимальный (самый
приоритетный) из членов; `PerpOffset` — взвешенный по длине (`Σ perp·len / Σ len`).

Сводки: `Per-room pipeline` (блок `Room …`, затем `segments → finish lines (02) → after local merge`),
`room-boundaries: {Raw} segments → {Finish} finish (02) → {Local} local merge (02); …`.

---

## Шаг 3 — Offset

`RoomOffsetLineBuilder.ApplyOffset(localMerged)` — сразу после локального merge, в `CollectRoomBoundaries`.
Длина линии для таблицы — длина **локально смерженной** группы.

Величина сдвига внутрь — `ResolveRoomOffsetMm(площадь, длина, нормаль)`:

| Вход | Значение |
|------|----------|
| площадь | `max(Room.Area)` среди `line.Rooms` (не `Dominant`) |
| длина | `AlongMax − AlongMin` (локально смерженной группы) |
| нормаль | `Perpendicular` линии |

- база 500 мм (нормаль с X > 0 — «правее» грани, или Y < 0 — «ниже»), иначе 250 мм;
- поправки (независимые if, не else-if):

| Условие | Поправка к базе |
|---------|-----------------|
| площадь < `RoomOffsetSmallAreaM2` (5 м²) | `RoomOffsetSmallMm` — −50 мм |
| площадь > `RoomOffsetMediumAreaM2` (10 м²) | `RoomOffsetLargeMm` — +50 мм |
| длина линии > `RoomOffsetLongLineLengthMm` (3000 мм) | `RoomOffsetLongLineDeltaMm` — +50 мм |
| длина линии < `RoomOffsetShortLineLengthMm` (1000 мм) | `RoomOffsetShortLineDeltaMm` — −50 мм |

Условия попарно взаимоисключающие → не более одной поправки площади и одной длины.
`ApplyOffset` делает `PerpOffset += MmToFoot(offsetMm)` — одна ровная линия на группу.

`RoomLineWallExtender.Extend(lines, view, log)` — сразу после offset, до общего merge
(шаг 6), вне TX; один проход по линиям (единственный отсев по длине/весу, слитый
с дотягиванием — `Invisible` и короткие уходят до склейки):

1. Длина/вес: `AlongMax − AlongMin` (целые мм) < порога своего веса (`MinLengthMmForWeight`, таблица в 2.5a) → отбросить сразу, без луча. Грани из линии не удаляются, интервал не пересчитывается — слабая грань законная часть ряда.
2. Оси: для обычных весов — стены активного вида (кроме витражей), тесселлируются (`CollectWallAxes`): прямая даёт одну ось, дуговая несколько; цель — только оси стен толщиной ≥ `RoomBoundingWallOnMinWidthMm` (100 мм, фильтр на стороне дотяга — коллектор общий с ray-fallback 2.5, которому нужны все стены). Для `RoomHole` — Grid и прямые оси видимых стен ≥ 100 мм (`RoomHoleTargetCollector.Collect`), дуговые стены целью не бывают.
3. Луч: из конца линии наружу по оси; только строго перпендикулярные цели; обычные веса — стоп по оси стены, `RoomHole` — по ближней грани (ось − полутолщина).
4. Дальность: `RoomHole` — правила Grid-приоритета шага 7 (`RoomHoleGridReach`): пересечение перпендикулярной Grid → не дотягиваем, Grid в пределах `RoomHoleGridPriorityMm` (3000 мм) → Grid, иначе ближайшая из Grid и стены; остальные — до оси стены, порог `WallReachLengthFactor` от длины самой линии (L/2). Нет цели → конец не меняется.
5. Лог: на каждую отсеянную — `room-drop short: {Reason}, ids {Ids}` (`{Weight} {LengthMm} mm < {MinMm} mm` или `Invisible always`).

Снимок `03 DIM Offset` — выжившие с раздвинутыми концами.

---

## Шаг 6 — общий merge

`RoomLineMerger.Merge` — тот же жадный merge, что на шаге 2, но по
**всем** линиям после дотяга/отсева шага 3. `Room.Id` не участвует: пара из одной
комнаты и из разных равноправна. Пороги те же (параллельность и сонаправленность ≤ 0.5°; Δperp — по средней длине двух линий пары: L ≤ 3 м → 300 мм,
3 м < L ≤ 5 м → 500 мм, L > 5 м → 1000 мм; along-gap ≤ 1000 мм, ×3 с `RoomHole`).
Линий веса `Invisible` здесь уже нет — шаг 3 отсеял их до merge, отдельных правил для `Invisible` не нужно.
Итоговая линия сначала строится по взвешенной середине. Если она оказывается ближе к любой исходной границе, чем половина её штатного inward-offset (по размещению, площади комнаты и длине границы), она сдвигается внутрь до наибольшего требуемого минимума.
Снимок `06 DIM CrossMerge` — оставшиеся после склейки (линии уже с дотягом шага 3).

---

## Шаг 7 — hole-пары, дубли, вложенные встречные

`RoomHolePairResolver.Apply` → `RoomBoundaryFilter.Apply` — финальная стадия, после общего merge (шаг 6), в
`PlanDimensionCoordinator.CollectRoomBoundaries`. Объединённая стадия — бывшие `05 DIM BeforeCull`
(hole-пары) и `06 DIM AfterCull` (отсев), стиль `07 DIM Finish`. Отсев по длине/весу
(бывший 6.1) сюда не входит — он на шаге 3 (до merge), одним проходом с дотягиванием.

### 6.1 — hole-пары

Одиночный `RoomHole` без встречной пары здесь не трогается (только шанс смержиться на шагах 2 и 6).

Кандидат в пару — две линии после шага 6, обе **pure** `RoomHole` (вес линии и все её сегменты —
`RoomHole`), и все пункты истинны:

1. общий `BoundaryElementId` (не `InvalidElementId`);
2. встречные inward-нормали (`Perpendicular · Perpendicular < 0`);
3. параллельны — sin 0.5° (`MergePairDegrees`);
4. общая комната (`Dominant.Room.Id` совпадает) **или** `|Δperp| ≤ RoomHolePairMaxPerpMm` (1500 мм) в базисе более длинной.

Жадность: пока есть непокрытые кандидаты — пара с мин. `|Δperp|`, затем мин. разницей длин, затем
стабильный tie-break по id; линия — не больше чем в одной паре.

Победитель (до удлинения): короче; длины равны → ближе к ближайшей цели Grid/стене; ничья → меньший
стабильный ключ. Loser сразу удаляется; удлиняется только победитель.

Удлинение победителя — только `AlongMin`/`AlongMax` (концы независимо). Цели: Grid (`OST_Grids`,
прямая ось) или стена (прямая `LocationCurve`, не витраж, видима, толщина ≥ `RoomBoundingWallOnMinWidthMm`
100 мм; ближняя грань = ось − halfWidth). Правила — `RoomHoleGridReach` (чистая логика, те же на шаге 3):
(1) строго перпендикулярная Grid пересекает вдоль-интервал линии → концы не двигаем — линия уже
привязана к оси; (2) Grid в пределах `RoomHoleGridPriorityMm` (3000 мм) → тянем к Grid, даже если стена
ближе; (3) Grid нет или дальше порога → ближайшая из Grid и стены: стена ближе Grid → стена, иначе Grid.
Порога дальности нет — дыра привязывается к ближайшей перпендикулярной цели. Лог:
`room-hole: пар {P}, удлинено концов {H} (осей {G}, стен {W}), отсеяно {Dropped}`.

### 6.2 — дубли shared-стены

`RoomBoundaryFilter.Apply` — только для стороны малого помещения (`Area < SmallRoomAreaM2`, 10 м²):
ищется линия той же стены с противоположной стороны (`HasLosingOppositeSide`). Условия дубля:

1. общий `BoundaryElementId` (индекс по **всем** граням линии, не только доминанте — после merge линия покрывает несколько стен);
2. встречные нормали (`Perpendicular · Perpendicular < 0`) — обязательны;
3. другое помещение доминанты;
4. длины в пределах `SharedBoundaryLengthToleranceMm` (300 мм) и текущая линия не длиннее 5000 мм;
5. уступает: у соперника больше помещений (`Rooms.Count`); равное число → соперник длиннее; равные длина и число → большая сумма площадей `Rooms`; равны все три → обе остаются.

Если ранжирование разошлось — слабая линия выбывает. Если число помещений, длина и сумма площадей совпали — обе линии остаются.

### 6.3 — вложенные встречные

Тем же проходом, независимо от 6.2: линия выбывает, если есть соперник, для
которого все условия истинны (комната пары не важна):

1. параллельны — sin 0.5° (`MergePairDegrees`);
2. встречные нормали;
3. кандидат проецируется в базис соперника (`ProjectInto`) — сырые along сравнивать нельзя;
4. зазор `|Δperp|` (целые мм) ≤ `NestedOppositeMaxGapMm` (500 мм) — расстояние между **смещёнными** линиями на плане;
5. along-интервал одной целиком внутри другой;
6. кто выбывает: меньше `Rooms.Count` → она; равное число помещений → короче; равные длина и число помещений → меньшая сумма площадей `Rooms`; равны все три → больший табличный inward-offset (`ResolveRoomOffsetMm`, те же входы, что в шаге 3); равны все → обе остаются.

Один проход: цепочка вложенности отсекает проигравших (меньше помещений, затем короче). Лог всей стадии:
`line cull: {HoleResolved}→{Final}; shared duplicates {SharedSmall}, nested opposite {Nested}`.
Каждая удалённая линия дополнительно пишет DBG `room-drop final: {Reason}, {LengthMm} mm, rooms {Rooms}, ids {Ids}` (`shared` / `nested`). У `nested` хвост `; cover {CoverLengthMm} mm, rooms {CoverRooms}, ids {CoverIds}` — первая покрывающая в порядке списка (длина, комнаты, id границ).

---

## Отрисовка

Не шаг конвейера, а механика конца: после финальной стадии 7 TX отрисовки рисует периметр (шаг 1) и
стадии 2 / 3 / 6 / 7 — `PlanDimensionCoordinator.DrawRoomLines(...)`. Сбор помещений к этому моменту уже откатил RB.

0. Снятие прошлого запуска: удаляются `CurveElement` активного вида со стилем `RevitBIMFusion Debug`,
   текущими `01 DIM …`…`07 DIM …`, прежними `1 DIM …`…`7 DIM …` (без ведущего нуля) и старыми
   `03 DIM Merge` / `04 DIM Offset` / `05 DIM Extend` / `05 DIM Invisible` / `05 DIM BeforeCull` / `05 DIM CrossMerge` / `06 DIM AfterCull` / `06 DIM Cull` / `07 DIM Cull` / `07 DIM Final` / `08 DIM Final` / `08 DIM Normal`.
   Затем попытка удалить все пользовательские стили линий
   (занятые Revit не отдаёт — пропуск); `DebugWorksets.Ensure` создаёт актуальные стили заново.
1. Построение `Line`: `CanonicalLineBuilder.Build` — along-пределы из merge (шаги 2 и 6) и дотягивания (шаг 3); вырожденный span ≈ 0 → пропуск.
2. Цвет и стиль: каждая стадия — своя подкатегория и цвет; у `02 DIM Finish` тон серого по `BoundaryWeight` (`RoomHole` тёмный → `Invisible` светлый); стадии 03 / 06 / 07 — синий градиент светлый → тёмный.
3. Отрисовка: каждая `DetailLine` — через `PlanDebugLineHelper.TryDraw` в TX отрисовки.
4. Индикаторы нормали (`07 DIM Normal`): после финала каждая линия получает красный штрих 50 мм от
   середины **против** `Perpendicular` (нормаль — внутрь комнаты) — в сторону границы помещения.
   Правильный знак — штрих от offset-линии к finish-границе; если штрих ушёл вглубь комнаты, знак
   нормали инвертирован (WRN `RoomSide fail`) — такая линия выпадает из merge (оси/нормали ≤ 0.5°,
   шаг 6) и из nested-фильтра (встречность, шаг 7). Лог: `room-normals: {Drawn}`.
5. Лог: `debug-линии: удалено …`, `debug-стили: удалено …`, `room-stages: finish … offset … cross-merge … final {Final}`; `Final == 0` при ненулевом списке → WRN `room-lines: all rejected by DetailLine API`.

---

## Константы помещений

Пороги мм — [`DimensionThresholds.cs`](../AutoDimensionModule/Core/DimensionThresholds.cs).
Углы merge-пары — [`RoomLineAngleTolerance.cs`](../AutoDimensionModule/Services/RoomLineAngleTolerance.cs).

| Константа | Значение | Назначение |
|-----------|----------|------------|
| `MinLengthMmForWeight(w)` | 50 / 100 / 150 / 300 / 1000 / всегда | min итоговая длина линии по `BoundaryWeight` `Insulation`…`Invisible` — второе место отсева, шаг 3, одним проходом с дотягиванием. `Invisible` отсекается всегда |
| `FinishBoundaryMergeMm` | 300 мм | ступень Δperp merge при средней L пары ≤ 3 м (шаги 2 и 6); плоский Δperp дотяга коллинеарных разрывов (02) |
| `MergePerpGapShortLengthMm` | 3000 мм | верх короткой ступени Δperp merge: средняя L ≤ 3 м → `FinishBoundaryMergeMm` |
| `MergePerpGapLongLengthMm` | 5000 мм | верх средней ступени Δperp merge: 3 м < средняя L ≤ 5 м → `MergePerpGapMediumMm`; выше — потолок |
| `MergePerpGapMediumMm` | 500 мм | Δperp merge при 3 м < средняя L ≤ 5 м (шаги 2 и 6) |
| `MergePerpGapCeilingMm` | 1000 мм | Δperp merge при средней L > 5 м |
| `CollinearGapMm` | 1000 мм | along-gap при merge коллинеарных — периметр и finish-линии комнат (шаг 2). Для пар с участием `RoomHole` — × `RoomHoleMergeGapFactor` (3000 мм) |
| `RoomLineAngleTolerance.MergePairDegrees` | 0.5° | параллельность / сонаправленность / «строго перпендикулярна» во всём room-конвейере (2.3, 2.5, 2.8, 2, 3, 6, 7): `|sin| < sin 0.5°`, нормали merge `Dot ≥ cos 0.5°`. Периметр — отдельно `ContourParallelToleranceDeg` 3° |
| `RoomHoleMergeGapFactor` | 3 | множитель `CollinearGapMm` для пар merge с `RoomHole` (шаг 2) |
| `RoomHolePairMaxPerpMm` | 1500 мм | max \|Δperp\| для hole-пары без общей комнаты (шаг 6.1) |
| `RoomHoleGridPriorityMm` | 3000 мм | Grid в пределах порога — цель конца `RoomHole` независимо от стен; дальше — ближайшая из Grid и стены ≥ 100 мм, стена дальше Grid → Grid (шаги 6.1 и 3) |
| `RoomBoundingWallOnMinWidthMm` | 100 мм | стадия 02: временный RB on у видимых ≥ 100 мм, off у невидимых ≤ 100 мм (`TransactionGroup` с откатом); мин. толщина стены-цели дотяга — RoomHole (шаги 6.1 и 3) и обычные веса (шаг 3) |
| `FinishWallMaxWidthMm` | 50 мм | fallback веса стены без опознанной «Группы модели» (2.5a): толщина 1…50 мм → Finish |
| `WallByWidthMaxMm` | 150 мм | тот же fallback: 51…150 мм → Wall; 0 / витраж / > 150 мм → Auxiliary |
| `WallReachLengthFactor` | 0.5 | порог дотяга конца (шаг 3, веса кроме `RoomHole`) до оси стены — доля длины самой линии (L/2); `RoomHole` — без порога, цель по правилам Grid-приоритета |
| `PreMergeMinSegmentLengthMm` | 25 мм | первое место отсева (шаг 2): IFC-кривая с `ApproximateLength` короче порога не становится сегментом; не хорды тесселляции; полигон комнаты не трогается |
| `BoundaryNoIdSkipMaxMm` | 50 мм | шаг 2.5: кривая без ElementId и длиной ≤ порога не становится сегментом и не логируется |
| `InvisibleMergeAlongGapFactor` | 1 % | шаг 2: доля обычного `CollinearGapMm` (и ×3 для `RoomHole`) для пары с линией веса `Invisible` → 10 мм при 1000 мм, вместе с `InvisibleMergePerpMm` |
| `InvisibleMergePerpMm` | 50 мм | max Δperp для пары с линией веса `Invisible` **только шаг 2** (комната ≥ 10 м²); на шаг 6 `Invisible` не доходит — отсев шага 3 до merge |
| `IfcLoopGapMm` | 500 мм | разрыв IFC-петли (2.3), если это не угол: больше — вставить ребро, меньше — середина коллинеарных; угол Г закрывается всегда; ElementId после этого |
| `IfcLoopCollinearPerpMm` | 50 мм | max \|Δperp\| для «коллинеарны» при разрыве < `IfcLoopGapMm` |
| `PostMergeMinLengthMm` | — | историческое имя порога 100 мм; актуальная таблица — `MinLengthMmForWeight` (шаг 3) |
| `ElementMatchToleranceMm` | 300 мм | IFC ↔ `BoundarySegment` в XY; при промахе — ray-fallback по наружной нормали среди всех стен вида (2.5) |
| `BoundaryIdRayMaxMm` | 300 мм | max дистанция луча до грани стены (2.5) |
| `BoundaryIdRayMirrorMinRatio` | 2× | двойной fallback (2.5): зеркальное попадание принимается, только если прямое направление дальше зеркального минимум в это число раз |
| `SmallRoomAreaM2` | 10 м² | шаг 2: ниже порога `Invisible` не участвует в локальном merge; шаг 6.2 `sharedSmall`. Совпадает с `RoomOffsetMediumAreaM2` случайно |
| `SharedBoundaryKeepLengthMm` | 5000 мм | shared-дубликат длиннее порога сохраняется |
| `SharedBoundaryLengthToleranceMm` | 300 мм | допуск длин shared-стены, отсев дублей (шаг 6.2) |
| `NestedOppositeMaxGapMm` | 500 мм | max зазор смещённых параллельных линий со встречными нормалями: вложенная короткая отсеивается (шаг 6.3) |
| `RoomOffsetBaseRightOrBelowMm` / `BaseLeftOrAboveMm` | 500 / 250 мм | база offset по стороне грани: правее/ниже → 500, иначе → 250 (шаг 3) |
| `RoomOffsetSmallMm` / `LargeMm` | −50 / +50 мм | поправка по площади к базе (шаг 3, независимый if) |
| `RoomOffsetLongLineLengthMm` / `ShortLineLengthMm` | 3000 / 1000 мм | пороги длины линии для поправки (шаг 3) |
| `RoomOffsetLongLineDeltaMm` / `ShortLineDeltaMm` | +50 / −50 мм | поправка по длине линии (шаг 3, независимый if — складывается с поправкой площади) |
| `RoomOffsetSmallAreaM2` / `MediumAreaM2` | 5 / 10 м² | границы ступеней offset (шаг 3) — `MediumAreaM2` совпадает с `SmallRoomAreaM2` случайно |
| `RoomInteriorStepMm` / `RoomPolygonProbeMm` | 50 / 150 мм | inward-нормаль; `RoomPolygonProbeMm` — также допуск сопоставления ребра полигона в ray-fallback (2.5). У finish-нормали свой, более узкий допуск — `GeometryHelper._finishEdgeMatchToleranceMm` (100 мм, не вынесен в `DimensionThresholds` — `RevitUtils` не ссылается на `AutoDimensionModule`) |

Единицы сравнений: длины с порогами (шаги 2, 4, 8) сравниваются в целых мм через
`UnitManager.FootToWholeMm` — Revit хранит размеры в футах, и «3000 мм» в футах равно 2999.99… мм,
поэтому строгое сравнение без округления дало бы неверный порог. `FootToMm` (3 знака) — только для
лога. Длина Revit-кривой — через `ApproximateLength`; длины векторов и канонических интервалов —
свои геометрические операции. Runtime: вес линий помещений = 5.

---

## Ограничения помещений

- Помещения берутся по всему уровню документа, а не только видимые на текущем виде.
- Отладочные линии строятся по finish-границам (IFC-контур по чистовой отделке), а не по осям стен.
- Отсев ровно в двух местах: шаг 2 (мусорные IFC-кривые < 25 мм), шаг 3 (длина/вес по `MinLengthMmForWeight`, слито с дотягиванием; `Invisible` — всегда). Shared-дубли и вложенные встречные (7.2/7.3, исторически 6.2/6.3) — отдельные геометрические правила финальной стадии 7 (после merge).
- Общий merge всех линий (комната не важна) — шаг 6 (`06 DIM CrossMerge`), после дотяга/отсева шага 3; финал — стадия 7 (`07 DIM Finish`).
- Угол room-линий — 0.5° (`MergePairDegrees`) на шагах 2.3 / 2.5 / 2.8 / 3 / 5 / 6 / 7. Периметр — 3°.
- `InvisibleMergePerpMm` (50 мм) — только локальный merge (шаг 2, комната ≥ 10 м²); на общий merge `Invisible` не доходит — отсев шага 3 раньше merge.

---

## Известные дефекты помещений

| Дефект | Симптом |
|--------|---------|
| Короткие не смержились с длинными | Грани `5198132` и `5895439` остаются отдельными линиями вместо входа в соседнюю длинную группу (шаг 2). На плане — `02 DIM Finish` / `07 DIM Finish` |
| Узкий коридор, паттерн ЛК | Короткая встречная на противоположной стороне отсеяна как вложенная (6.3, `NestedOppositeMaxGapMm` 500 мм) — счётчик `nested opposite {Nested}` в `line cull:` |

---

## Backlog помещений

| Pri | Задача |
|-----|--------|
| P1 | Второе дотягивание линий (шаг 7) — жадно, пока есть допустимое продление конца; сейчас один независимый проход по стенам |
| P1 | Merge коротких с длинными: грани `5198132` и `5895439` не вошли в соседнюю длинную группу (шаг 2) |
| P1 | Не отсекать короткую встречную в узком коридоре (паттерн ЛК, ложный 6.3 nested) |

---

## Диагностика помещений

| Симптом | Где смотреть |
|---------|--------------|
| Проследить комнату по номеру | блок `Room …` в `Per-room pipeline`; инверсия winding-нормали — WRN `[DEBUG-ray] winding inverted {Room}` (id + дистанция). На плане — стили `01`…`07` (ВГ → Категории аннотаций → Линии) |
| Нет / мало помещений | `room-boundaries: {Raw} segments` — мало `Room` с `Area > 0` на уровне |
| Контур разомкнут на `02 DIM Finish` | `contour gaps {Gaps} (max {MaxGapMm} mm)` в `room-boundaries:`; до 25 мм — снятые ступени (`short <25`), закроет merge; крупнее — `IFC: … open …` / `IFC gaps:`. Разрыв ровно на весе `Invisible` — ожидаемое поведение шага 2 (строгая склейка 50 мм / 1 % или снятие на шаге 3) |
| Ряд стен разваливается на куски | зазор > `CollinearGapMm` (1000 мм) или Δperp > порога по средней длине пары (`ResolveMergePerpGapMm`: L ≤ 3 м → 300 мм, 3 м < L ≤ 5 м → 500 мм, L > 5 м → 1000 мм); `Per-room pipeline` `Room …` / `after local merge` |
| Две параллельные рядом не объединились | проверить пороги пары: Δperp > ступени средней длины (`ResolveMergePerpGapMm`: L ≤ 3 м → 300 мм, 3 м < L ≤ 5 м → 500 мм, L > 5 м → 1000 мм), зазор вдоль > 1000 мм, угол осей или нормалей > 0.5° (`AreParallel` / `AreCoDirectional` false), или встречные нормали (типично после inward-offset). Параллельные дубли разбирает 07 (встречные нормали, along одной внутри другой, или sharedSmall; из пары остаётся больший `Rooms.Count`, при равенстве — длиннее, затем большая сумма площадей `Rooms`). Инверсию знака — штрихи `07 DIM Normal` и WRN `RoomSide fail` |
| `Invisible` исчезла между `02` и `06` | так задумано: шаг 3 (дотяг + отсев) идёт до merge и снимает `Invisible` всегда (`room-drop short: {Reason}, ids {Ids}` с `{Reason}` = `Invisible always`). Склейка `Invisible` — только шаг 2 (`InvisibleMergePerpMm` 50 мм / 1 %, комната ≥ 10 м²) |
| Угол контура разомкнут | ожидаемо: дотяг перпендикулярных углов (Г) удалён из шага 2, угол на `02 DIM Finish` / `07 DIM Finish` остаётся как есть; закрываются только коллинеарные разрывы (02) |
| Пропала стена между двумя малыми помещениями | `sharedSmall` (6.2): счётчик `shared duplicates {SharedSmall}` в `line cull:`; линия длиннее 5000 мм сохраняется, иначе из пары остаётся линия с большим `Rooms.Count`, при равенстве — длиннее, затем с большей суммой площадей `Rooms`; если и площади совпали — обе остаются |
| Пропала короткая линия у длинной параллельной | вложенные встречные (6.3): `room-drop final: {Reason}, {LengthMm} mm, rooms {Rooms}, ids {Ids}; cover {CoverLengthMm} mm, rooms {CoverRooms}, ids {CoverIds}` — покрывающая в хвосте `cover`; счётчик `nested opposite {Nested}` в `line cull:`; зазор смещённых линий ≤ 500 мм, встречные нормали, along одной целиком внутри другой, меньше помещений (или при равенстве короче, затем меньшая сумма площадей). В очень узком коридоре (offset-зазор ≤ 500 мм) то же правило ложно режет (паттерн ЛК) |
| Две стороны шахты/колонны вместо одной | hole-пара (6.1): `room-hole: пар {P}, удлинено концов {H}, отсеяно {Dropped}`; одиночный `RoomHole` без пары — только merge на шагах 2 и 6 |
| Грань без элемента | кривая длиннее 50 мм без ElementId после XY-сопоставления и ray-fallback → ERR `boundary-id {Room}: …`, вес 5 (`Invisible`), срез на шаге 3; ≤ 50 мм без id — тихо не сегмент. Поиск сработал → INF `boundary-id {Room}: … via {Source} id={ElementId}` и `bound:` в `Per-room pipeline`. Счётчик `no id {NoId}` в `room-boundaries: …` (только > 50 мм), строка `missing element id` в `Per-room pipeline` |
| Комната целиком ушла в Invisible | grep `invisible-bound {Room}: …` — одна строка на комнату (шаг 2.5): `no-id` / `missing` / `sep` / `hidden:hide` / `hidden:cat` / `hidden:workset` / `hidden:view` + толщина и «Группа модели» у стен; валидный id без элемента — WRN `boundary-element {Room}: id={ElementId} not found in document`. На шаге 3 — `room-drop short: {Reason}, ids {Ids}`. `hidden:view … Отделка 20mm` при видимых стенах на плане — отделка с RB on: стадия 02 должна снять её (`disabled {N} thin-hidden` в `RB enabled …`) |
| Стена привязалась не к той грани / офсет в другую сторону | подозрение на инверсию winding-нормали — grep `[DEBUG-ray] winding inverted` (WRN); принято через зеркальный луч (2.5), счётчик `inverted {N}` |
| Линия съехала со стены / нарисована под углом | базис и смещение группы — у самой длинной грани, взвешены по длине (шаг 2); если косая — проверить ортонормированность `Perpendicular` (2.7) и WRN `RoomSide fail` |
| Конец линии не дотянут до стены | шаг 3 / 7: стена невидима / дуга / витраж / не перпендикулярна / нет пересечения / дальше дальности (`RoomHole` — 3000 мм фикс, иначе min(длина линии, 3000 мм)); линия могла быть отсеяна раньше — `room-drop short: {Reason}, ids {Ids}` |
| IFC-контур помещения | `IFC: closed {Closed}, open {Open}, no contour {Empty}` (2.3, до любого отсева); закрытие разрывов — `IFC gaps: inserted {Inserted}, corners {Corners}, collinear {Collinear}`; в `Per-room pipeline` — `no IFC contour` / `open IFC loop` |
| Линии помещений не нарисованы | `room-stages: … final {Final}`; `{Final} == 0` при ненулевом списке → WRN `room-lines: all rejected by DetailLine API` |
| Линии прошлого запуска остались на виде | `debug-линии: удалено с прошлого запуска {Count}`; `Count = 0` при видимых старых линиях → они до появления подкатегории `RevitBIMFusion Debug` / до переименования `BeforeCull`/`AfterCull`, снимаются только вручную |
| ВГ полон чужих стилей линий | `debug-стили: удалено {Deleted}, занято {Busy}` — свободные пользовательские сняты, занятые Revit не отдаёт |

---

## Глоссарий

| Термин | Значение |
|--------|----------|
| `TX` (Transaction) | Транзакция Revit — блок изменений модели, который можно целиком откатить |
| `BFS` (Breadth-First Search) | Обход в ширину — здесь: «заливка» сетки слой за слоем от края к центру |
| `BBox` (Bounding Box) | Прямоугольный габаритный контейнер элемента |
| `IFC` | Открытый формат обмена данными о здании; здесь — только его API для контура помещения по отделке |
| `Δperp` | Отклонение линии от общей прямой в поперечном (перпендикулярном) направлении |
| `gap` | Разрыв вдоль оси между соседними отрезками одной линии |
| `CCW` / `CW` | Против / по часовой стрелке — направление обхода контура полигона помещения |
| `HSV` | Цветовая модель (оттенок/насыщенность/яркость) — генерация разных цветов комнат в debug-режиме |
| `Perpendicular` | Внутренняя нормаль к грани помещения (`TopologyPoint`, `GeometryUtils`) — направлена внутрь комнаты, ортонормирована с `Direction` (шаги 3 / 4 / 6) |
| `MergePairDegrees` | Угол 0.5° (`RoomLineAngleTolerance`) для параллельности / сонаправленности / «строго перпендикулярна» во всём room-конвейере. Периметр — `ContourParallelToleranceDeg` 3° |
| `along` / `alongMin` / `alongMax` | Координата точки вдоль оси линии (`DotProduct`/`Dot` с направлением) — пределы отрезка в канонической системе |
| `PerpOffset` | Перпендикулярное смещение линии от начала координат (фут): до offset — finish-позиция (взвешенный центроид при merge); после `ApplyOffset` — позиция отрисовки |
| `polygon-with-holes` | Полигон с «дырами»: внешний контур CCW, внутренние (колонны) CW — interior слева от обхода любого контура |
| `RoomBoundarySegment` | Единый сегментный тип: одна тесселированная грань помещения — `Room`, `ElementId`, `BoundaryWeight`, Revit `Line` |
| `RoomLine` | Единственная модель отладочной линии помещения: `Direction`, `Perpendicular` (`TopologyPoint`), `AlongMin`/`AlongMax`, `PerpOffset` и плоский список `Segments`; `Weight`/`Rooms`/`Dominant` вычисляются один раз при создании |
| `Weight` (вес) | `BoundaryWeight` — приоритет грани, `Insulation`(0) … `Invisible`(5), `RoomHole`(3) после `Finish`(2) — сегмент дыры не побеждает реальную грань при мерже: дыра IFC (не max-площадь) + видимость → `RoomHole`; иначе видимость, затем категория (`OST_RoomSeparationLines` → `Invisible`, не стена → `Auxiliary`), затем `ALL_MODEL_MODEL` («Группа модели», `Contains`), иначе толщина стены (≤ 50 Finish / ≤ 150 Wall / 0 и > 150 Auxiliary); отсев по длине — шаг 3, `Insulation` 50 / `Wall` 100 / `Finish` 150 / `RoomHole` 300 / `Auxiliary` 1000 / `Invisible` всегда |
| `Room Bounding` | Параметр стены Revit: учитывать ли её при вычислении границ и площади помещения |
