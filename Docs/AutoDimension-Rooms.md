# Помещения — алгоритм (стадии 2–8)

Сбор, жадный merge finish-линий, offset и отладочная отрисовка границ внутренних помещений.
Периметр (стадия 1) — в [`AutoDimension-Perimeter.md`](AutoDimension-Perimeter.md).

Ribbon Auto Dimension → `AutoDimensionCommand` → `PlanDimensionCoordinator.Execute`.
Только активный `ViewPlan` (Floor Plan, `Discipline` Architectural, ориентация Project North) + `GenLevel`.
Оси Grid не участвуют, кроме шага 7.1 (удлинение победителя hole-пары).

Результат: отладочные `DetailLine`. Переключение стадий — ВГ → Категории аннотаций → Линии.
Номер шага = номер стиля (один счётчик, не два).

| Шаг | Стиль | Цвет |
|---|---|---|
| 1 | `01 DIM Perim` | чёрный (висящие — красный) — периметр, свой конвейер |
| 2 | `02 DIM Finish` | серый по весу (`RoomHole` тёмный → `Invisible` светлый) |
| 3 | `03 DIM Merge` | светло-голубой `(200, 228, 255)` |
| 4 | `04 DIM Offset` | голубой `(150, 198, 248)` |
| 5 | `05 DIM Invisible` | синий `(100, 160, 230)` |
| 6 | `06 DIM CrossMerge` | синий `(50, 115, 205)` |
| 7 | `07 DIM Cull` | тёмно-синий `(22, 68, 155)` |
| 8 | `08 DIM Final` | почти чёрно-синий `(8, 25, 80)` |

Стадии 03–08 — один синий тон, светлее → темнее. Каждая стадия рисует **оставшееся** после своей
операции (отсеянное на ней на следующие снимки не попадает).

Каждый стиль отвечает ровно за одну операцию конвейера — включив в ВГ только нужную подкатегорию,
видно состояние ровно до/после этой стадии, без скрытого отсева с других стадий.

Отсев во всём конвейере ровно в трёх местах (намеренно, для точной настройки алгоритма):

1. Шаг 2 — IFC-кривые короче `PreMergeMinSegmentLengthMm` (25 мм).
2. Шаг 5 — чисто `Invisible`: на 03/04 они остаются для диагностики; на `05 DIM Invisible` и далее не попадают.
3. Шаг 8 — длина/вес (`MinLengthMmForWeight`), одним проходом с дотягиванием до стены. Shared-дубли и вложенные встречные (шаг 7) — отдельные геометрические правила, идут до шага 8.

В коде и порогах историческая нумерация (`9.1`/`9.2` в именах и DBG-тегах) не отражает шаги ниже —
соответствие исходным местам дано в скобках при первом упоминании.

| | |
|---|---|
| Лог | `%USERPROFILE%\Documents\RevitBIMFusion\Logs\DIM\{DocumentName} DIM.log` (полный путь; файл создаётся только при запуске команды на активном плане этажа) |
| Пороги | [`DimensionThresholds.cs`](../AutoDimensionModule/Core/DimensionThresholds.cs) |
| Модули | [`AutoDimensionModule/AGENTS.md`](../AutoDimensionModule/AGENTS.md) |

---

## Карта шагов (помещения)

| Шаг | Цель | Исполнитель | Вход → выход | Стиль |
|---|---|---|---|---|
| 2 | finish-контур (IFC) + привязка ElementId + вес + дотяг коллинеарных разрывов | `TransactionGroup`: `Apply` + Commit → `GetRoomsOnLevel` → `CollectBoundaryLines` (`Build` + `RoomFinishGapCloser.Close`) → откат группы | `ViewPlan` → finish-`RoomLine[]` (мосты видны, углы ещё открыты) | `02` |
| 3 | Локальный greedy merge внутри комнаты + закрытие угла Г | `RoomLineMerger.MergeInsideRoom` | finish → локально смерженные, включая `Invisible`; угол Г после merge | `03` |
| 4 | Табличный inward-offset | `RoomOffsetLineBuilder.ApplyOffset` | смерженные → офсетнутые, включая `Invisible` | `04` |
| 5 | Отсев чисто `Invisible` | оркестратор, `Weight == Invisible` | офсетнутые → без Invisible | `05` |
| 6 | Общий greedy merge всех линий (комната не важна) | `RoomLineMerger.MergeLines` | без Invisible → смерженные по всему набору | `06` |
| 7 | Hole-пары → победитель → удлинение → drop loser; затем shared-дубли и вложенные встречные | `RoomHolePairResolver.Apply` → `RoomBoundaryFilter.Apply` | общие → отфильтрованные | `07` |
| 8 | Отсев по длине/весу + дотягивание концов до стены | `RoomLineWallExtender.Extend` | `RoomLine[]` + view → отсеянные + раздвинутые | `08` |

Фазы транзакций: `TransactionGroup` — TX RB (**Commit**, авто-regen помещений) → шаги 2–8 в памяти →
**RollBack группы**. Отдельная TX отрисовки — периметр + стадии 2–8 (**Commit**). После неё —
итог `== Result: … ==` и DBG-сводка `RoomSide`.

---

## Шаг 2 — finish-контур, ElementId, вес, build

`RoomBoundaryCollector.Collect(rooms, view, logger)` — оркестратор шагов 2 → 3 → 4. После подшага 2.1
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
2. Закрытие разрывов петли (`RoomIfcLoopCloser` / `LoopGapCloser`), каждый стык конец→начало (включая последняя↔первая): угол Г (оба конца не доходят до пересечения) — дотяг **всегда**; иначе разрыв > `IfcLoopGapMm` (500 мм) → вставить прямое ребро; разрыв ≤ 500 мм и коллинеарные (|Δperp| ≤ `IfcLoopCollinearPerpMm` 50 мм, параллельность 3°) → оба конца на середину зазора. Лог `IFC gaps: inserted {Inserted}, corners {Corners}, collinear {Collinear}`.
3. Тесселляция кривых → только потом привязка ElementId (2.5).

### 2.4 — полигон комнаты

Каждая кривая контура тесселируется один раз → `GeometryHelper.RegisterRoomPolygon`: внешний контур
(наибольшая площадь) нормализуется в CCW, внутренние «дыры» (колонны, шахты) — в CW, так что
interior всегда остаётся слева от обхода (polygon-with-holes). Кэш по `Room.Id` (сброс в начале
команды, `ClearRoomPolygonCache`); используется при построении finish-линий для внутренней нормали.

### 2.5 — привязка кривой к элементу (ElementId)

`ResolveElementId(midpoint, candidates)`: midpoint кривой проецируется на кривую каждого кандидата
(исходные `BoundarySegment` из 2.2) — берётся ближайший в пределах `ElementMatchToleranceMm`
(300 мм) и его `ElementId`.

Промах и длина ≥ `BoundaryIdRayMinLengthMm` (100 мм) → ray-fallback по наружной нормали (winding
сопоставление подхорды с ребром полигона 2.4): луч до ближайшей стены активного вида; грань ближе
`BoundaryIdRayMaxMm` (300 мм) → её `ElementId`. Двойной fallback: промах прямого луча → зеркальный;
принимается только если прямое направление не нашло стены ближе `BoundaryIdRayMirrorMinRatio` (2×)
раз — иначе это соседняя стена по другую сторону, а не инверсия знака (WRN `[DEBUG-ray] winding inverted`).

Промах в обе стороны → предыдущий валидный `ElementId` той же IFC-петли (у первой кривой — последний
валидный: обход замкнут); короче 100 мм не наследуют. Кривая без ElementId → вес `Invisible`
(срез по длине на шаге 7). Счётчики в сводке `room-boundaries: …`: `ray`, `inverted`, `prev`, `no id`.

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

Порог отсева по длине — шаг 8 (`MinLengthMmForWeight`):

| Вес | `BoundaryWeight` | Что это | Отсев, если итоговая длина линии < |
|-----|------------------|---------|------------------------------------|
| 0 | `Insulation` | «Утеплители» | 100 мм |
| 1 | `Wall` | «Стены наружные/внутренние», «Перегородки»; иначе стена 51…150 мм | 100 мм |
| 2 | `Finish` | «Отделка»/«Фасады»; иначе стена 1…50 мм | 150 мм |
| 3 | `RoomHole` | видимая грань внутренней дыры (геометрия петли) | 100 мм |
| 4 | `Auxiliary` | не `OST_Walls` (кроме разделителя); «Витражи»/«Временные конструкции»/«Колонны монолитные»; стена 0 / витраж / > 150 мм | 1500 мм |
| 5 | `Invisible` | невидимое на активном виде; `OST_RoomSeparationLines`; на дыре — невидимое / без элемента / разделитель | 5000 мм |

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
вес `Invisible` разбирает шаг 3, уже по построенным `RoomLine`.

### 2.7 — построение finish-`RoomLine`

`RoomOffsetLineBuilder.Build(segments, …)` — одна `RoomLine` на каждый сырой сегмент, без табличного
offset и без отсева: стадия `02 DIM Finish` = ровно результат Build. Нормаль + оси + along-интервал +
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

`RoomFinishGapCloser.Close` — сразу после Build, **до** `MergeInsideRoom` (03). Закрывает только
коллинеарные разрывы контура на самих finish-линиях, не группируя и не снимая их. Угол Г сюда
не входит — он закрывается один раз на шаге 3, после локального merge.

Коллинеарные разрывы — те же допуски, что у merge (шаг 3): параллельность (sin 3°),
сонаправленные нормали, Δperp ≤ `FinishBoundaryMergeMm` (300 мм), along-gap ≤ `CollinearGapMm`
(1000 мм, ×3 с `RoomHole`). Удлиняется только конец **короткой** линии до конца длинной
(точной проекцией точки `PointAt` → `Dot(item.Direction)`) — merge на 03 получает тот же
along-интервал, мост становится виден уже на `02 DIM Finish`. Повторный проход до пустого
изменения (рост интервалов закрывает соседние зазоры).

Линии веса `Invisible` в дотяге не участвуют — их правила (мост 50 мм / 1 % или снятие, малые
комнаты < 10 м² — снятие до merge) остаются в `MergeNearest` на 03. Лог: DBG
`finish-closure (02): {Bridges} gaps bridged`.

---

## Шаг 3 — локальный merge

`RoomLineMerger.MergeInsideRoom` — в цикле комнаты, сразу после дотяга коллинеарных разрывов (2.8).
Merge — **внутри помещения**; угол Г закрывается **после** `MergeNearest`, до offset (шаг 4).
Общий merge всех линий (комната не важна, без угла Г) — шаг 6. Коллинеарные мосты уже закрыты
на 02 — здесь они склеиваются в группы; угол Г на `03 DIM Merge` появляется впервые.

1. Комната < `SmallRoomAreaM2` (10 м²): чисто `Invisible` остаются на снимке 03, но не участвуют в merge.
2. `MergeNearest` (preferShort) до пустой очереди:
   - допустимость пары: параллельность (sin 3°), сонаправленные нормали (`Perpendicular · Perpendicular > 0`), Δperp ≤ `FinishBoundaryMergeMm` (300 мм), along-gap ≤ `CollinearGapMm` (1000 мм) — либо × `RoomHoleMergeGapFactor` (3), если вес любой стороны — `RoomHole`;
   - линия веса `Invisible`: склейка только с коллинеарной при Δperp ≤ `InvisibleMergePerpMm` (50 мм) и along-gap `InvisibleMergeAlongGapFactor` (1 %); одиночки остаются на снимке 03;
   - посев кандидатов — бакеты направления 3° (ось [0°, 180°), 60 бакетов, соседство `k±1` с wrap); ближайшая пара — min along-gap → Δperp → `LengthKey` → id;
   - сравнение относительное: короткая линия пересчитывается в базис длинной (`ProjectInto`) — иначе у модели вдали от origin набегает фиктивный зазор;
   - останов — пустая очередь кандидатов; верхняя оценка O(n² log n) на комнату.
3. `ClosePerpendicularCorners` — единственное закрытие угла Г в room-flow: перпендикулярные линии дотягиваются до пересечения, если hit у конца (или за концом ≤ `CornerJoinMaxMm` 1000 мм) хотя бы одной; Т-стык (hit строго внутри along-интервала обеих) не замыкается; короткий (≤ `FinishBoundaryMergeMm` 300 мм) торец у угла снимается.

Правила группы: базис — самая длинная грань (остальные перепроецируются); вес — минимальный (самый
приоритетный) из членов; `PerpOffset` — взвешенный по длине (`Σ perp·len / Σ len`).

Сводки: `Per-room pipeline` (блок `Room …`, затем `segments → finish lines (02) → after local merge`),
`room-boundaries: {Raw} segments → {Finish} finish (02) → {Local} local merge (03); …`, `room-corners: {Hits} ends extended, {Stubs} stubs
dropped` (шаг 3 — единственное закрытие угла Г).

---

## Шаг 4 — табличный offset

`RoomOffsetLineBuilder.ApplyOffset(localMerged)` — сразу после локального merge, внутри `Collect`.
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

---

## Шаг 5 — отсев Invisible

В `PlanDimensionCoordinator.CollectRoomBoundaries` после снимка `04 DIM Offset` снимаются линии
веса `Invisible` (скрытое на виде, разделители помещений, грани без элемента). Снимок `05 DIM Invisible`
рисует **оставшееся**. Поэтому `05` меньше `04`. Общего merge здесь нет.

Причина Invisible — одна DBG-строка на комнату (не на кривую), в конце сбора комнаты:
`invisible-bound {Room}: {Summary}`. Summary группирует уникальные ElementId по причине:
`no-id` (кривая не привязалась; счётчик — число кривых), `missing` (id нет в документе, дубль WRN
`boundary-element {Room}: id={ElementId} not found in document`), `sep` (разделитель помещений),
`hidden:hide` (Hide in View), `hidden:cat` (категория выключена в ВГ), `hidden:workset`,
`hidden:view` (фильтр / фаза / диапазон / обрезка). У стен добавляются толщина и «Группа модели»:
`hidden:view 34 20mm Отделка: 5219561, 5811318, …`.

---

## Шаг 6 — общий merge

`RoomLineMerger.MergeLines` — тот же жадный `MergeNearest` (preferShort), что на шаге 3, но по
**всем** линиям после шага 5 и **без** закрытия угла Г. `Room.Id` не участвует: пара из одной
комнаты и из разных равноправна. Пороги те же (Δperp ≤ 300 мм, along-gap ≤ 1000 мм, ×3 с
`RoomHole`). Чисто `Invisible` сюда уже не входят. Снимок `06 DIM CrossMerge` — оставшиеся
после склейки.

---

## Шаг 7 — hole-пары, дубли, вложенные встречные

`RoomHolePairResolver.Apply` → `RoomBoundaryFilter.Apply` — после общего merge (шаг 6), в
`PlanDimensionCoordinator.CollectRoomBoundaries`. Объединённая стадия — бывшие `05 DIM BeforeCull`
(hole-пары) и `06 DIM AfterCull` (отсев), стиль `07 DIM Cull`. Отсев по длине/весу
(бывший 6.1) сюда не входит — он на шаге 8, одним проходом с дотягиванием.

### 6.1 — hole-пары

Одиночный `RoomHole` без встречной пары здесь не трогается (только шанс смержиться на шагах 3 и 6).

Кандидат в пару — две линии после шага 6, обе **pure** `RoomHole` (вес линии и все её сегменты —
`RoomHole`), и все пункты истинны:

1. общий `BoundaryElementId` (не `InvalidElementId`);
2. встречные inward-нормали (`Perpendicular · Perpendicular < 0`);
3. параллельны — sin 3°;
4. общая комната (`Dominant.Room.Id` совпадает) **или** `|Δperp| ≤ RoomHolePairMaxPerpMm` (1500 мм) в базисе более длинной.

Жадность: пока есть непокрытые кандидаты — пара с мин. `|Δperp|`, затем мин. разницей длин, затем
стабильный tie-break по id; линия — не больше чем в одной паре.

Победитель (до удлинения): короче; длины равны → ближе к ближайшей цели Grid/стене; ничья → меньший
стабильный ключ. Loser сразу удаляется; удлиняется только победитель.

Удлинение победителя — только `AlongMin`/`AlongMax` (концы независимо). Цели: Grid (`OST_Grids`,
прямая ось) или стена (прямая `LocationCurve`, не витраж, видима, толщина ≥ `RoomBoundingWallOnMinWidthMm`
100 мм; ближняя грань = ось − halfWidth). Конец: (1) Grid в пределах `RoomHoleGridFlushMm` (500 мм) →
тянем только к Grid; (2) иначе среди Grid и стен с `dist ≤ RoomHoleExtendMaxMm` (3000 мм) — ближайшая.
Нет цели в пороге → конец не двигаем. Лог: `room-hole: пар {P}, удлинено концов {H}, отсеяно {Dropped}`.

### 6.2 — дубли shared-стены

`RoomBoundaryFilter.Apply` — только для стороны малого помещения (`Area < SmallRoomAreaM2`, 10 м²):
ищется линия той же стены с противоположной стороны (`HasLosingOppositeSide`). Условия дубля:

1. общий `BoundaryElementId` (индекс по **всем** граням линии, не только доминанте — после merge линия покрывает несколько стен);
2. встречные нормали (`Perpendicular · Perpendicular < 0`) — обязательны;
3. другое помещение доминанты;
4. длины в пределах `SharedBoundaryLengthToleranceMm` (300 мм);
5. уступает: у соперника больше площадь помещения; равные площади → меньше `UniqueId` (иначе обе удалялись бы).

Из каждой пары остаётся ровно одна линия — помещение, целиком окружённое shared-стенами, без линий не остаётся.

### 6.3 — вложенные встречные

Тем же проходом, независимо от 6.2: короткая смещённая линия выбывает, если есть покрывающая, для
которой все условия истинны (комната пары не важна):

1. параллельны — sin 3°;
2. встречные нормали;
3. короткая проецируется в базис длинной (`ProjectInto`) — сырые along сравнивать нельзя;
4. зазор `|Δperp|` (целые мм) ≤ `NestedOppositeMaxGapMm` (1500 мм) — расстояние между **смещёнными** линиями на плане;
5. along-интервал короткой целиком внутри длинной;
6. кто выбывает: короче → она; равные длины → больший табличный inward-offset (`ResolveRoomOffsetMm`, те же входы, что в шаге 4); равны оба → обе остаются.

Один проход: цепочка «короткая ⊂ средняя ⊂ длинная» отсекает обе меньшие. Лог всей стадии:
`line cull: {HoleResolved}→{Final}; shared duplicates {SharedSmall}, nested opposite {Nested}`.

---

## Шаг 8 — отсев по длине/весу + дотягивание до стены

`RoomLineWallExtender.Extend(lines, view, log)` — после шага 7, вне TX; один проход по линиям
(третье и последнее место отсева, слитое с дотягиванием):

1. Длина/вес: `AlongMax − AlongMin` (целые мм) < порога своего веса (`MinLengthMmForWeight`, таблица в 2.5a) → отбросить сразу, без луча. Грани из линии не удаляются, интервал не пересчитывается — слабая грань законная часть ряда.
2. Оси: стены активного вида (кроме витражей) тесселлируются (`CollectWallAxes`) — прямая даёт одну ось, дуговая несколько.
3. Луч: из конца линии наружу по оси; только перпендикулярные стены; стоп — ближняя грань (ось − полутолщина).
4. Дальность: `RoomHole` — фикс `RoomHoleWallReachMaxMm` (3000 мм; грань дыры коротка сама по себе, длина линии не годится в порог); остальные — `min(длина линии, WallReachMaxMm)` (3000 мм). Нет попадания / дальше порога → конец не меняется.
5. Лог: `room-lines: {Short} too short by weight, {Hits} of {Total} ends extended to wall (rest unchanged)`.

---

## Отрисовка

Не шаг конвейера, а механика конца: после шага 8 TX отрисовки рисует периметр (шаг 1) и
стадии 2–8 — `RoomDimensionService.DrawStageLines(...)`. Сбор помещений к этому моменту уже откатил RB.

0. Снятие прошлого запуска: удаляются `CurveElement` активного вида со стилем `RevitBIMFusion Debug`,
   текущими `01 DIM …`…`08 DIM …`, прежними `1 DIM …`…`7 DIM …` (без ведущего нуля) и старыми
   `05 DIM BeforeCull` / `05 DIM CrossMerge` / `06 DIM AfterCull` / `06 DIM Cull` / `07 DIM Final`.
   Затем попытка удалить все пользовательские стили линий
   (занятые Revit не отдаёт — пропуск); `DebugWorksets.Ensure` создаёт `01`…`08` заново.
1. Построение `Line`: `CanonicalLineBuilder.Build` — along-пределы из merge (шаги 3 и 6) и дотягивания (шаг 8); вырожденный span ≈ 0 → пропуск.
2. Цвет и стиль: каждая стадия — своя подкатегория и цвет; у `02 DIM Finish` тон серого по `BoundaryWeight` (`RoomHole` тёмный → `Invisible` светлый); стадии 03–08 — синий градиент светлый → тёмный.
3. Отрисовка: каждая `DetailLine` — через `PlanDebugLineHelper.TryDraw` в TX отрисовки.
4. Лог: `debug-линии: удалено …`, `debug-стили: удалено …`, `room-stages: finish … invisible … cross-merge … culled … final {Final}`; `Final == 0` при ненулевом списке → WRN `room-lines: all rejected by DetailLine API`.

---

## Константы помещений (`DimensionThresholds`)

| Константа | Значение | Назначение |
|-----------|----------|------------|
| `MinLengthMmForWeight(w)` | 100 / 100 / 150 / 100 / 1500 / 5000 мм | min итоговая длина линии по `BoundaryWeight` `Insulation`…`Invisible` — третье место отсева, шаг 8, одним проходом с дотягиванием. `RoomHole` / `Insulation` / `Wall` — `PostMergeMinLengthMm` (100 мм) |
| `FinishBoundaryMergeMm` | 300 мм | жадный merge finish-линий: Δperp (шаг 3); закрытие угла Г — длина короткого торца, снимаемого у закрытого угла |
| `CornerJoinMaxMm` | 1000 мм | закрытие угла Г (шаг 3, внутри комнаты): max дотяг конца до пересечения — бюджет как у `CollinearGapMm` |
| `CollinearGapMm` | 1000 мм | along-gap при merge коллинеарных — периметр и finish-линии комнат (шаг 3). Для пар с участием `RoomHole` — × `RoomHoleMergeGapFactor` (3000 мм) |
| `RoomHoleMergeGapFactor` | 3 | множитель `CollinearGapMm` для пар merge с `RoomHole` (шаг 3) |
| `RoomHolePairMaxPerpMm` | 1500 мм | max \|Δperp\| для hole-пары без общей комнаты (шаг 6.1) |
| `RoomHoleExtendMaxMm` | 3000 мм | max досягаемость конца победителя hole-пары до Grid/стены (шаг 6.1) |
| `RoomHoleGridFlushMm` | 500 мм | «вплотную к оси» → удлинение только к Grid на этот конец (шаг 6.1) |
| `RoomBoundingWallOnMinWidthMm` | 100 мм | стадия 02: временный RB on у видимых ≥ 100 мм, off у невидимых ≤ 100 мм (`TransactionGroup` с откатом); мин. толщина стены-цели hole-пары (шаг 6.1) |
| `FinishWallMaxWidthMm` | 50 мм | fallback веса стены без опознанной «Группы модели» (2.5a): толщина 1…50 мм → Finish |
| `WallByWidthMaxMm` | 150 мм | тот же fallback: 51…150 мм → Wall; 0 / витраж / > 150 мм → Auxiliary |
| `RoomHoleWallReachMaxMm` | 3000 мм | max дальность луча в шаге 7 для линий веса `RoomHole` (фикс, не зависит от длины линии) |
| `WallReachMaxMm` | 3000 мм | max дальность луча в шаге 7 для остальных весов (потолок сверху `min(длина линии, …)`) |
| `PreMergeMinSegmentLengthMm` | 25 мм | первое место отсева (шаг 2): IFC-кривая с `ApproximateLength` короче порога не становится сегментом; не хорды тесселляции; полигон комнаты не трогается |
| `InvisibleMergeAlongGapFactor` | 1 % | только комната ≥ 10 м²: доля обычного `CollinearGapMm` (и ×3 для `RoomHole`) для пары с линией веса `Invisible` → 10 мм при 1000 мм |
| `InvisibleMergePerpMm` | 50 мм | max Δperp для пары с линией веса `Invisible` (шаг 3, только комната ≥ 10 м²); обычный merge остаётся на 300 мм |
| `IfcLoopGapMm` | 500 мм | разрыв IFC-петли (2.3), если это не угол: больше — вставить ребро, меньше — середина коллинеарных; угол Г закрывается всегда; ElementId после этого |
| `IfcLoopCollinearPerpMm` | 50 мм | max \|Δperp\| для «коллинеарны» при разрыве < `IfcLoopGapMm` |
| `PostMergeMinLengthMm` | 100 мм | минимум длины итоговой линии на шаге 7 для `RoomHole` / `Insulation` / `Wall`; `Finish` / `Auxiliary` / `Invisible` выше |
| `ElementMatchToleranceMm` | 300 мм | IFC ↔ `BoundarySegment`; при промахе — ray-fallback по наружной нормали, затем prev-id той же петли при длине ≥ 100 мм (2.5) |
| `BoundaryIdRayMinLengthMm` | 100 мм | луч и prev-id только для кривых ≥ порога (2.5) |
| `BoundaryIdRayMaxMm` | 300 мм | max дистанция луча до грани стены (2.5) |
| `BoundaryIdRayMirrorMinRatio` | 2× | двойной fallback (2.5): зеркальное попадание принимается, только если прямое направление дальше зеркального минимум в это число раз |
| `SmallRoomAreaM2` | 10 м² | шаг 3: ниже порога все грани веса `Invisible` снимаются до merge; шаг 6.2 `sharedSmall`. Совпадает с `RoomOffsetMediumAreaM2` случайно |
| `SharedBoundaryLengthToleranceMm` | 300 мм | допуск длин shared-стены, отсев дублей (шаг 6.2) |
| `NestedOppositeMaxGapMm` | 1500 мм | max зазор смещённых параллельных линий со встречными нормалями: вложенная короткая отсеивается (шаг 6.3) |
| `RoomOffsetBaseRightOrBelowMm` / `BaseLeftOrAboveMm` | 500 / 250 мм | база offset по стороне грани: правее/ниже → 500, иначе → 250 (шаг 4) |
| `RoomOffsetSmallMm` / `LargeMm` | −50 / +50 мм | поправка по площади к базе (шаг 4, независимый if) |
| `RoomOffsetLongLineLengthMm` / `ShortLineLengthMm` | 3000 / 1000 мм | пороги длины линии для поправки (шаг 4) |
| `RoomOffsetLongLineDeltaMm` / `ShortLineDeltaMm` | +50 / −50 мм | поправка по длине линии (шаг 4, независимый if — складывается с поправкой площади) |
| `RoomOffsetSmallAreaM2` / `MediumAreaM2` | 5 / 10 м² | границы ступеней offset (шаг 4) — `MediumAreaM2` совпадает с `SmallRoomAreaM2` случайно |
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
- Отсев ровно в трёх местах: шаг 2 (мусорные IFC-кривые < 25 мм), шаг 5 (чисто `Invisible` после снимков 03/04), шаг 8 (длина/вес по `MinLengthMmForWeight`, слито с дотягиванием). Shared-дубли и вложенные встречные (7.2/7.3, исторически 6.2/6.3) — отдельные геометрические правила, идут до шага 8.
- Общий merge всех линий (комната не важна) — шаг 6 (`06 DIM CrossMerge`), после отсева Invisible. Угол Г на этом шаге не закрывается.

---

## Известные дефекты помещений

| Дефект | Симптом |
|--------|---------|
| Короткие не смержились с длинными | Грани `5198132` и `5895439` остаются отдельными линиями вместо входа в соседнюю длинную группу (шаг 3). На плане — `03 DIM Merge` / `08 DIM Final` |
| Узкий коридор, паттерн ЛК | Короткая встречная на противоположной стороне отсеяна как вложенная (6.3, `NestedOppositeMaxGapMm` 1500 мм) — счётчик `nested opposite {Nested}` в `line cull:` |

---

## Backlog помещений

| Pri | Задача |
|-----|--------|
| P1 | Второе дотягивание линий (шаг 7) — жадно, пока есть допустимое продление конца; сейчас один независимый проход по стенам |
| P1 | Merge коротких с длинными: грани `5198132` и `5895439` не вошли в соседнюю длинную группу (шаг 3) |
| P1 | Не отсекать короткую встречную в узком коридоре (паттерн ЛК, ложный 6.3 nested) |

---

## Диагностика помещений

| Симптом | Где смотреть |
|---------|--------------|
| Проследить комнату по номеру | блок `Room …` в `Per-room pipeline`; инверсия winding-нормали — WRN `[DEBUG-ray] winding inverted {Room}` (id + дистанция). На плане — стили `01`…`07` (ВГ → Категории аннотаций → Линии) |
| Нет / мало помещений | `room-boundaries: {Raw} segments` — мало `Room` с `Area > 0` на уровне |
| Контур разомкнут на `02 DIM Finish` | `contour gaps {Gaps} (max {MaxGapMm} mm)` в `room-boundaries:`; до 25 мм — снятые ступени (`short <25`), закроет merge; крупнее — `IFC: … open …` / `IFC gaps:`. Разрыв ровно на весе `Invisible` — ожидаемое поведение шага 3, появляется только на `03`, не на `02` |
| Ряд стен разваливается на куски | зазор > `CollinearGapMm` (1000 мм) или Δperp > `FinishBoundaryMergeMm` (300 мм); `Per-room pipeline` `Room …` / `after local merge` |
| Угол контура разомкнут | `room-corners: {Hits} ends extended, {Stubs} stubs dropped` (шаг 3); 0 или мало при зазоре > `CornerJoinMaxMm` (1000 мм) |
| Пропала стена между двумя малыми помещениями | `sharedSmall` (6.2): счётчик `shared duplicates {SharedSmall}` в `line cull:`; из пары остаётся линия большего помещения |
| Пропала короткая линия у длинной параллельной | вложенные встречные (6.3): счётчик `nested opposite {Nested}` в `line cull:`; зазор смещённых линий ≤ 1500 мм, встречные нормали, along целиком внутри. В узком коридоре то же правило ложно режет (паттерн ЛК) |
| Две стороны шахты/колонны вместо одной | hole-пара (6.1): `room-hole: пар {P}, удлинено концов {H}, отсеяно {Dropped}`; одиночный `RoomHole` без пары — только merge на шаге 3 |
| Грань без элемента | кривая без ElementId после ray-fallback и без prev-id → вес 5 (`Invisible`), срез на шаге 7 (5000 мм); счётчик `no id {NoId}` в `room-boundaries: …`, строка `missing element id` в `Per-room pipeline` |
| Комната целиком ушла в Invisible (снимок `05 DIM Invisible` пуст) | grep `invisible-bound {Room}: …` — одна строка на комнату (шаг 2.5): `no-id` / `missing` / `sep` / `hidden:hide` / `hidden:cat` / `hidden:workset` / `hidden:view` + толщина и «Группа модели» у стен; валидный id без элемента — WRN `boundary-element {Room}: id={ElementId} not found in document`; всего снятых линий — `invisible {InvisibleCulled}` в `room-boundaries: …`. `hidden:view … Отделка 20mm` при видимых стенах на плане — отделка с RB on: шаг 4 должен снять её (`disabled {N} thin-hidden` в `RB enabled …`) |
| Стена привязалась не к той грани / офсет в другую сторону | подозрение на инверсию winding-нормали — grep `[DEBUG-ray] winding inverted` (WRN); принято через зеркальный луч (2.5), счётчик `inverted {N}` |
| Линия съехала со стены / нарисована под углом | базис и смещение группы — у самой длинной грани, взвешены по длине (шаг 3); если косая — проверить ортонормированность `Perpendicular` (2.7) и WRN `RoomSide fail` |
| Конец линии не дотянут до стены | шаг 7: стена невидима / дуга / витраж / не перпендикулярна / нет пересечения / дальше дальности (`RoomHole` — 3000 мм фикс, иначе min(длина линии, 3000 мм)); линия могла быть отсеяна раньше — `{Short} too short by weight` в `room-lines:` |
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
| `Perpendicular` | Внутренняя нормаль к грани помещения (`TopologyPoint`, `GeometryUtils`) — направлена внутрь комнаты, ортонормирована с `Direction` (шаги 3 / 4 / 5) |
| `along` / `alongMin` / `alongMax` | Координата точки вдоль оси линии (`DotProduct`/`Dot` с направлением) — пределы отрезка в канонической системе |
| `PerpOffset` | Перпендикулярное смещение линии от начала координат (фут): до offset — finish-позиция (взвешенный центроид при merge); после `ApplyOffset` — позиция отрисовки |
| `polygon-with-holes` | Полигон с «дырами»: внешний контур CCW, внутренние (колонны) CW — interior слева от обхода любого контура |
| `RoomBoundarySegment` | Единый сегментный тип: одна тесселированная грань помещения — `Room`, `ElementId`, `BoundaryWeight`, Revit `Line` |
| `RoomLine` | Единственная модель отладочной линии помещения: `Direction`, `Perpendicular` (`TopologyPoint`), `AlongMin`/`AlongMax`, `PerpOffset` и плоский список `Segments`; `Weight`/`Rooms`/`Dominant` вычисляются один раз при создании |
| `Weight` (вес) | `BoundaryWeight` — приоритет грани, `Insulation`(0) … `Invisible`(5), `RoomHole`(3) после `Finish`(2) — сегмент дыры не побеждает реальную грань при мерже: дыра IFC (не max-площадь) + видимость → `RoomHole`; иначе видимость, затем категория (`OST_RoomSeparationLines` → `Invisible`, не стена → `Auxiliary`), затем `ALL_MODEL_MODEL` («Группа модели», `Contains`), иначе толщина стены (≤ 50 Finish / ≤ 150 Wall / 0 и > 150 Auxiliary); отсев по длине — на шаге 7, минимум 100 мм (`RoomHole` / `Insulation` / `Wall`), `Finish` 150 / `Auxiliary` 1500 / `Invisible` 5000 |
| `Room Bounding` | Параметр стены Revit: учитывать ли её при вычислении границ и площади помещения |
