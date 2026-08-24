# Помещения — алгоритм (стадии 2 / 3 / 6 / 7)

Сбор, жадный merge finish-линий, offset и размеры границ внутренних помещений.
Периметр (стадия 1) — в [`AutoDimension-Perimeter.md`](AutoDimension-Perimeter.md).

Ribbon Auto Dimension → `AutoDimensionCommand` → `PlanDimensionCoordinator.Execute`.
Только активный `ViewPlan` (Floor Plan, `Discipline` Architectural, ориентация Project North) + `GenLevel`.
Оси Grid не участвуют, кроме шага 7.1 (удлинение победителя hole-пары) и дотяга `RoomHole` на шаге 3.

Результат: финальные `RoomLine` стадии 07 с `DimensionElementIds` и тонкие `DetailLine` стиля `07 DIM Finish` (вес `PlanDebugLineHelper.ThinWeight` = 1).
Имена стилей ниже — ярлыки стадий конвейера; промежуточные `02`/`03`/`06` на виде не рисуются; прошлые debug-линии снимаются при запуске.
Номер шага = исторический номер стиля (один счётчик, не два). 04 и 05 сняты.

| Шаг | Стиль | Цвет |
|---|---|---|
| 1 | `01 DIM Perim` | чёрный (висящие — красный) — периметр, свой конвейер |
| 2 | `02 DIM Finish` | серый по весу (`RoomHole` тёмный → `Invisible` светлый) — после локального merge |
| 3 | `03 DIM Offset` | голубой `(150, 198, 248)` — после offset + дотяга |
| 6 | `06 DIM CrossMerge` | синий `(50, 115, 205)` |
| 7 | `07 DIM Finish` | почти чёрно-синий `(8, 25, 80)` + красные `(255, 0, 0)` 50-мм штрихи нормалей от середины каждой финальной линии в сторону границы помещения — элемент-оверрайд того же стиля, отдельной подкатегории нет |

Стадии 03 / 06 / 07 — один синий тон, светлее → темнее (цвета стилей, если линии когда-то рисовались).
Каждая стадия оставляет **оставшееся** после своей операции (отсеянное на ней на следующие шаги не попадает).

02 = finish + локальный merge; 03 = offset + дотяг; 06 = общий merge; 07 = hole-пары + фильтр дублей + длина/вес + уникальные Id.

Отсев во всём конвейере ровно в двух местах (намеренно, для точной настройки алгоритма):

1. Шаг 2 — IFC-кривые короче `PreMergeMinSegmentLengthMm` (25 мм).
2. Шаг 7 — длина/вес (`MinLengthMmForWeight`), после геометрического фильтра дублей (shared/nested). `Invisible` отсекается здесь всегда (`room-drop short: {Reason}, ids {Ids}`). Shared-дубли и вложенные встречные — отдельные геометрические правила той же стадии, **до** отсева по весу.

В коде и порогах историческая нумерация (`9.1`/`9.2` в именах и DBG-тегах) не отражает шаги ниже —
соответствие исходным местам дано в скобках при первом упоминании.

| | |
|---|---|
| Лог | `%USERPROFILE%\Documents\RevitBIMFusion\Logs\DIM\{DocumentName} DIM.log` (полный путь; файл создаётся только при запуске команды на активном плане этажа) |
| Пороги | [`DimensionThresholds.cs`](../AutoDimensionModule/Core/DimensionThresholds.cs) (мм), [`VectorHelper`](../RevitUtils/Helpers/VectorHelper.cs) (`IsParallel` / `IsPerpendicular` / `AreCoDirectional`, 1e-9) |
| Модули | [`AutoDimensionModule/AGENTS.md`](../AutoDimensionModule/AGENTS.md) |

---

## Карта шагов (помещения)

| Шаг | Цель | Исполнитель | Вход → выход | Стиль |
|---|---|---|---|---|
| 2 | finish-контур (IFC) + привязка ElementId + вес + дотяг коллинеарных разрывов + локальный greedy merge | `TransactionGroup`: `Apply` + Commit → `GetRoomsOnLevel` → `CollectBoundaryLines` (`Build` + `RoomFinishGapCloser.Close` + `MergeInsideRoom`) → откат группы | `ViewPlan` → локально смерженные `RoomLine[]` (коллинеарные мосты склеены); угол пары — `VectorHelper` 1e-9; Invisible Δperp 50 мм | `02` |
| 3 | Табличный inward-offset + дотягивание концов до стены/Grid — до общего merge | `RoomOffsetLineBuilder.ApplyOffset` → `RoomLineWallExtender.Extend` | смерженные → офсетнутые + раздвинутые | `03` |
| 6 | Общий greedy merge всех линий (комната не важна) | `RoomLineMerger.Merge` | после дотяга (шаг 3) → смерженные; угол пары — `VectorHelper` 1e-9; середина не ближе половины штатного offset к каждой исходной границе; пара с `Invisible` — Δperp 50 мм | `06` |
| 7 | Hole-пары → победитель → удлинение → drop loser; затем shared-дубли и вложенные встречные; затем длина/вес; затем уникальные Id (BoundId ∪ поперечные стены ∪ перпендикулярные сегменты на концах) — финал | `RoomHolePairResolver.Apply` → `RoomBoundaryFilter.Apply` → `RoomLineDimensionIdCollector.Attach` | общие → отфильтрованные (финальные линии с `DimensionElementIds`) | `07` |

Нумерация = порядок выполнения. Финальные линии — выход шага 7: снимок `07 DIM Finish`;
красные штрихи нормалей — элемент-оверрайд того же стиля (не стадия).

Фазы транзакций: `TransactionGroup` — TX RB (**Commit**, авто-regen помещений) → шаги 2 / 3 / 6 / 7 в памяти →
**RollBack группы**. Отдельная TX отрисовки — периметр + стадии 2 / 3 / 6 / 7 (**Commit**). После неё —
итог `== Result: … ==` и DBG-сводка `RoomSide`.

---

## Допуски угла (IsAlmostEqualTo)

Один API [`VectorHelper`](../RevitUtils/Helpers/VectorHelper.cs) (`IsParallel` / `IsPerpendicular` / `AreCoDirectional`, допуск **1e-9** как `XYZ.IsAlmostEqualTo`) на всех room-проверках
параллельности / сонаправленности / «строго перпендикулярна». На `XYZ` — `CrossProduct.IsAlmostEqualTo(XYZ.Zero)` /
`|dot| < 1e-9` / `IsAlmostEqualTo`; на `TopologyPoint` (без Revit API) — `|sin| < 1e-9`, `|dot| < 1e-9`, `Dot ≥ 1 − 1e-9`
(`SegmentMergePredicate` — tes-linked файлы без Revit).

| Где | Критерий |
|-----|----------|
| Merge и дотяг разрывов (2.8 / 2 / 6) | оси: \|sin\| **<** 1e-9; нормали: `Dot ≥ 1 − 1e-9` |
| Hole-пары и nested (шаг 7) | те же оси: \|sin\| < 1e-9 |
| IFC-петля (2.3), ray-fallback (2.5) | \|sin\| < 1e-9 |
| Дотяг до стены/Grid (3 / 7); Id размеров (7) | «строго перпендикулярна»: \|dot\| < 1e-9 (`VectorHelper.IsPerpendicular` на XYZ) |

Периметр (`ContourParallelToleranceDeg` 3°) не входит — свой конвейер.
`VectorHelper.IsParallel` — `CrossProduct.IsAlmostEqualTo(XYZ.Zero)` (допуск Revit 1e-9), не градус; вызывающий передаёт ось элемента.
Ровно на границе 1e-9 для `AreParallel` — нет (строго `<`).

Δperp для пары, где хотя бы одна линия — `Invisible`:

| Шаг | Δperp |
|-----|-------|
| 2, комната ≥ 10 м² | `InvisibleMergePerpMm` **50 мм** |
| 2, комната < 10 м² | `Invisible` в локальный merge не входит |
| 6 | те же `InvisibleMergePerpMm` **50 мм** (линия доживает до 07) |

Along-gap для `Invisible` на шагах 2 и 6 — `InvisibleMergeAlongGapFactor` (1 % → 10 мм при `CollinearGapMm` 1000).
Линии веса `Invisible` не снимаются до стадии 07 (`Invisible always`), после геометрического фильтра дублей.

---

## 2 — finish-контур, ElementId, вес, build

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

1. `CurveLoop.IsOpen()` — **до** любого отсева (сырое состояние «как отдал Revit»): счётчики в логе `IFC: closed {Closed}, open {Open}, empty {Empty}; gaps {Inserted}/{Corners}/{Collinear}` по `Room.Number`.
2. Закрытие разрывов петли (`RoomIfcLoopCloser` / `LoopGapCloser`), каждый стык конец→начало (включая последняя↔первая): угол Г (оба конца не доходят до пересечения) — дотяг **всегда**; иначе разрыв > `IfcLoopGapMm` (500 мм) → вставить прямое ребро; разрыв ≤ 500 мм и коллинеарные (|Δperp| ≤ `IfcLoopCollinearPerpMm` 50 мм, параллельность 1e-9 (`VectorHelper`)) → оба конца на середину зазора. Счётчики вставок — `gaps`-часть той же строки `IFC: …`.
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
раз — иначе это соседняя стена по другую сторону, а не инверсия знака (WRN `ray-inverted {Room} …`).

Кривая без ElementId и длиной ≤ `BoundaryNoIdSkipMaxMm` (50 мм) не становится сегментом
и не пишется в лог. Длиннее → ERR
`boundary-id {Room}: {LengthMm} mm no element` (длина кривой — искать на плане) и вес `Invisible`
(срез всегда на стадии 07, после геометрического фильтра). Per-curve INFO о сработавшей привязке не пишется (это самый объёмный лог
модуля) — привязка видна одной строкой на комнату: `bound:` в `Per-room pipeline` (id, длина, источник
`xy` (только ≤ 50 мм), `ray`, `ray-inverted`). Счётчики в сводке `room-boundaries: …`:
`no-id`, `ray`, `inverted`, `short`, `gaps`.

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

Порог отсева по длине — стадия 07 после геометрического фильтра (`MinLengthMmForWeight`):

| Вес | `BoundaryWeight` | Что это | Отсев, если итоговая длина линии < |
|-----|------------------|---------|------------------------------------|
| 0 | `Insulation` | «Утеплители» | 50 мм |
| 1 | `Wall` | «Стены наружные/внутренние», «Перегородки»; иначе стена 51…150 мм | 150 мм |
| 2 | `Finish` | «Отделка»/«Фасады»; иначе стена 1…50 мм | 300 мм |
| 3 | `RoomHole` | видимая грань внутренней дыры (геометрия петли) | 500 мм |
| 4 | `Auxiliary` | не `OST_Walls` (кроме разделителя); «Витражи»/«Временные конструкции»/«Колонны монолитные»; стена 0 / витраж / > 150 мм | 5000 мм |
| 5 | `Invisible` | невидимое на активном виде; `OST_RoomSeparationLines`; на дыре — невидимое / без элемента / разделитель | всегда |

Порядок enum — это приоритет при мерже: вес смерженной группы — **минимум** по сегментам
(`RoomLine.Weight`). `RoomHole` после `Finish`: один сегмент дыры не утаскивает группу реальных
стен/отделки в `RoomHole`; чистые дыры остаются дырами (hole-пары шага 7 проверяют чистоту по
каждому сегменту, а не по весу линии).

### 2.6 — тесселляция в сегменты

Каждая кривая контура `Tessellate()` (совпавшие точки схлопываются) → линейные
`RoomBoundarySegment(Room, ElementId, Weight, Line)`, по одному элементу на сегмент; дуги становятся
ломаной. IFC-кривая короче `PreMergeMinSegmentLengthMm` (25 мм) в сегменты не идёт (лог `short {ShortCulled}` в `room-boundaries:`;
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
(`VectorHelper` 1e-9, `|sin| < 1e-9`, `Dot ≥ 1 − 1e-9`),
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
   - допустимость пары: параллельность и сонаправленные нормали (`VectorHelper.IsParallel` / `AreCoDirectional` 1e-9: `|sin| < 1e-9`, `Perpendicular · Perpendicular ≥ 1 − 1e-9`), Δperp ≤ порога по средней длине двух линий пары (`ResolveMergePerpGapMm`: L ≤ 3 м → 300 мм, 3 м < L ≤ 5 м → 500 мм, L > 5 м → 1000 мм), along-gap ≤ `CollinearGapMm` (1000 мм) — либо × `RoomHoleMergeGapFactor` (3), если вес любой стороны — `RoomHole`;
   - линия веса `Invisible`: склейка только с коллинеарной при Δperp ≤ `InvisibleMergePerpMm` (50 мм) и along-gap `InvisibleMergeAlongGapFactor` (1 %); одиночки остаются на снимке 02;
   - пары сканируются по индексам, первая допустимая склеивается сразу (порядок склейки не важен — важен только фикспоинт);
   - сравнение относительное: короткая линия пересчитывается в базис длинной (`ProjectInto`) — иначе у модели вдали от origin набегает фиктивный зазор;
   - останов — полный проход без склеек (фикспоинт); O(n²) на проход.

Правила группы: базис — самая длинная грань (остальные перепроецируются); вес — минимальный (самый
приоритетный) из членов; `PerpOffset` — взвешенный по длине (`Σ perp·len / Σ len`).

Сводки: `Per-room pipeline` (блок `Room …`, затем `N → M finish → K merged (02)`),
`room-boundaries: {Raw}→{Finish}→{Local}; …`.

---

## 3 — Offset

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

`RoomLineWallExtender.Extend(lines, view)` — сразу после offset, до общего merge
(шаг 6), вне TX; один проход: только дотягивание (отсев по длине/весу — стадия 07,
после геометрического фильтра; судят уже итоговую длину после merge и дублей):

1. Оси: для обычных весов — стены активного вида (кроме витражей), тесселлируются (`CollectWallAxes`): прямая даёт одну ось, дуговая несколько; цель — только оси стен толщиной ≥ `RoomBoundingWallOnMinWidthMm` (100 мм, фильтр на стороне дотяга — коллектор общий с ray-fallback 2.5, которому нужны все стены). Для `RoomHole` — Grid и прямые оси видимых стен ≥ 100 мм (`RoomHoleTargetCollector.Collect`), дуговые стены целью не бывают.
2. Луч: из конца линии наружу по оси; только строго перпендикулярные цели; обычные веса — стоп по оси стены, `RoomHole` — по ближней грани (ось − полутолщина).
3. Дальность: `RoomHole` — правила Grid-приоритета шага 7 (`RoomHoleGridReach`): пересечение перпендикулярной Grid → не дотягиваем, Grid в пределах `RoomHoleGridPriorityMm` (3000 мм) → Grid, иначе ближайшая из Grid и стены; остальные — до оси стены, порог `WallReachLengthFactor` от длины самой линии (L/2). Нет цели → конец не меняется.

Снимок `03 DIM Offset` — все линии с раздвинутыми концами (короткие и `Invisible` ещё на плане).

---

## 6 — общий merge

`RoomLineMerger.Merge` — тот же жадный merge, что на шаге 2, но по
**всем** линиям после дотяга шага 3. `Room.Id` не участвует: пара из одной
комнаты и из разных равноправна. Пороги те же (параллельность и сонаправленность — `VectorHelper` 1e-9; Δperp — по средней длине двух линий пары: L ≤ 3 м → 300 мм,
3 м < L ≤ 5 м → 500 мм, L > 5 м → 1000 мм; along-gap ≤ 1000 мм, ×3 с `RoomHole`).
Пара с `Invisible` — Δperp ≤ `InvisibleMergePerpMm` (50 мм) и along-gap 1 %, как на шаге 2.
Итоговая линия сначала строится по взвешенной середине. Если она оказывается ближе к любой исходной границе, чем половина её штатного inward-offset (по размещению, площади комнаты и длине границы), она сдвигается внутрь до наибольшего требуемого минимума.
Снимок `06 DIM CrossMerge` — оставшиеся после склейки (линии уже с дотягом шага 3).

---

## 7 — hole-пары, дубли, вложенные встречные, длина/вес, уникальные Id

`RoomHolePairResolver.Apply` → `RoomBoundaryFilter.Apply` → `RoomLineDimensionIdCollector.Attach` — финальная стадия, после общего merge (шаг 6), в
`PlanDimensionCoordinator.CollectRoomBoundaries`. Объединённая стадия — бывшие `05 DIM BeforeCull`
(hole-пары) и `06 DIM AfterCull` (отсев), стиль `07 DIM Finish`. В `Apply`: геометрический
фильтр дублей, затем отсев по длине/весу (длина уже после merge, hole-пар и дублей).
Геометрия после фильтра не меняется; `Attach` только заполняет `DimensionElementIds`.

### 6.1 — hole-пары

Одиночный `RoomHole` без встречной пары здесь не трогается (только шанс смержиться на шагах 2 и 6).

Кандидат в пару — две линии после шага 6, обе **pure** `RoomHole` (вес линии и все её сегменты —
`RoomHole`), и все пункты истинны:

1. общий `BoundaryElementId` (не `InvalidElementId`);
2. встречные inward-нормали (`Perpendicular · Perpendicular < 0`);
3. параллельны — `|sin| < 1e-9` (`VectorHelper`);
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
`room-hole: pairs {Pairs}, ends {Hits} ({GridEnds} grid), dropped {Dropped}`.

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

1. параллельны — `|sin| < 1e-9` (`VectorHelper`);
2. встречные нормали;
3. кандидат проецируется в базис соперника (`ProjectInto`) — сырые along сравнивать нельзя;
4. зазор `|Δperp|` (целые мм) ≤ `NestedOppositeMaxGapMm` (500 мм) — расстояние между **смещёнными** линиями на плане;
5. along-интервал одной целиком внутри другой;
6. кто выбывает: меньше `Rooms.Count` → она; равное число помещений → короче; равные длина и число помещений → меньшая сумма площадей `Rooms`; равны все три → больший табличный inward-offset (`ResolveRoomOffsetMm`, те же входы, что в шаге 3); равны все → обе остаются.

Один проход: цепочка вложенности отсекает проигравших (меньше помещений, затем короче). Затем —
отсев по длине/весу на выживших. Лог всей стадии:
`line cull: {HoleResolved}→{Final}; shared {SharedSmall}, nested {Nested}, weight {Weight}`.
Каждая удалённая дублем линия пишет DBG `room-drop final: {Reason}, {LengthMm} mm, rooms {Rooms}, ids {Ids}` (`shared` / `nested`). У `nested` хвост `; cover {CoverLengthMm} mm, rooms {CoverRooms}, ids {CoverIds}` — первая покрывающая в порядке списка (длина, комнаты, id границ).

### 6.4 — длина/вес

После shared/nested: `AlongMax − AlongMin` (целые мм) < порога своего веса (`MinLengthMmForWeight`, таблица в 2.5a) → отбросить. Грани из линии не удаляются, интервал не пересчитывается — слабая грань законная часть ряда. `Invisible` — всегда. Лог: `room-drop short: {Reason}, ids {Ids}` (`{Weight} {LengthMm} mm < {MinMm} mm` или `Invisible always`).

### 6.5 — уникальные Id для размера

`RoomLineDimensionIdCollector.Attach` — после cull, геометрия линии не меняется. На каждую
финальную `RoomLine` пишется `DimensionElementIds`: уникальные (sorted) raw-Id

1. все валидные `BoundaryElementId` из `Segments` (BoundId — стены **вдоль** линии);
2. плюс стены вида, чья **ось** строго перпендикулярна линии (`|Direction · axis| < 1e-9`) и
   пересекает её отрезок, **включая концы** (концевые стены тоже в набор);
3. плюс валидные BoundId **исходных** finish-сегментов (до offset) других линий: конец текущего
   сегмента лежит на соседе (общая вершина Г, T в тело сквозной стены, зазор ≤ 0.5 мм — тот же
   connected, что у IFC-петли) и сосед строго перпендикулярен **текущему сегменту**
   (`ArePerpendicular`). Нужно, когда ось поперечной стены после inward-offset лежит за
   `AlongMin`/`AlongMax` и не проходит пункт 2 — угловой BoundId всё равно в наборе.
   Внутренний стык исходных сегментов смерженной линии (T) тоже даёт Id.

Оси — один `CollectWallAxes` на вид (тесселяция дуг, не витраж; толщина и видимость не фильтруются).
Попадание — отрезок оси, не бесконечная прямая; дуговая стена с несколькими кусками даёт один Id.
Параллельная Bound-стена в пересечения не попадает — она уже есть как BoundId.
Чистая геометрия — `RoomLineDimensionIds.Collect` (net8-тесты). После cull TX размеров вызывает `PlanLineDimensioner.TryCreate` по `RoomLine.DimensionElementIds`: перед `NewDimension` линия удлиняется на `DimensionLineOverhangMm` (50 мм) с каждого конца; несущие колонны из Id пропускаются; стена вдоль или поперёк → только грани с нормалью вдоль размерной линии (`HostObjectUtils.GetSideFaces`, иначе solid). Грани за пределами заданной линии отсекаются (центр грани, проекция на ось, до overhang). Параллельные грани стен с Δalong ≤ `NearbyParallelFaceMm` (25 мм) — одна ссылка (`DimensionFacePick`: тоньше; при равной толщине — длиннее). Along/Crossing — `LineDimensionWitness` (`VectorHelper` 1e-9); параллельность грани — `VectorHelper.IsParallel` (`CrossProduct.IsAlmostEqualTo(XYZ.Zero)`). Cut-edge торцов не берутся. < 2 ссылок → пропуск. Тип размера — выбранный в диалоге горизонтальный или вертикальный (`PlanDimensionOptions.ForDirection`). Лог: `dimensions: created {Created}, skip {Skip}`; на каждый пропуск DBG `dimensions skip: {Reason}, refs {Refs}, faces {Faces}, edges {Edges}, ids {Ids}, miss {Miss}` (`no-ids` / `refs` / `create`); колонны — DBG `dimensions column-skip: {Ids}`.

---

## Отрисовка

Не шаг конвейера: после стадии 7 TX размеров рисует тонкие `DetailLine` итога — offset-периметр (`01 DIM Perim`) и финал помещений (`07 DIM Finish`), вес `PlanDebugLineHelper.ThinWeight` (1). Стадии 02/03/06 и hang не рисуются.
Сбор помещений к этому моменту уже откатил RB. Категория «Размеры» скрыта. После Commit выделяются элементы offset-сторон периметра.

0. Снятие прошлого запуска: удаляются `CurveElement` активного вида со стилем `RevitBIMFusion Debug`,
   текущими `01 DIM …`…`07 DIM …`, прежними `1 DIM …`…`7 DIM …` (без ведущего нуля) и старыми
   `03 DIM Merge` / `04 DIM Offset` / `05 DIM Extend` / `05 DIM Invisible` / `05 DIM BeforeCull` / `05 DIM CrossMerge` / `06 DIM AfterCull` / `06 DIM Cull` / `07 DIM Cull` / `07 DIM Final` / `07 DIM Normal` / `08 DIM Final` / `08 DIM Normal`.
   Затем попытка удалить все пользовательские стили линий
   (занятые Revit не отдаёт — пропуск). Создаются стили `01 DIM Perim` и `07 DIM Finish`.
   Лог: `debug-линии: удалено …`, `debug-стили: удалено …`, `debug-линии: perimeter {Perimeter}, rooms {Room}`.
1. Построение `Line` для размера: `CanonicalLineBuilder.Build` — along-пределы из merge (шаги 2 и 6) и дотягивания (шаг 3); вырожденный span ≈ 0 → пропуск. В `TryCreate` концы удлиняются на `DimensionLineOverhangMm` (50 мм).

---

## Константы помещений

Пороги мм — [`DimensionThresholds.cs`](../AutoDimensionModule/Core/DimensionThresholds.cs).
Углы merge-пары — [`VectorHelper`](../RevitUtils/Helpers/VectorHelper.cs).

| Константа | Значение | Назначение |
|-----------|----------|------------|
| `MinLengthMmForWeight(w)` | 50 / 150 / 300 / 500 / 5000 / всегда | min итоговая длина линии по `BoundaryWeight` `Insulation`…`Invisible` — второе место отсева, стадия 07 после геометрического фильтра. `Invisible` отсекается всегда |
| `DimensionLineOverhangMm` | 50 мм | вынос каждого конца финальной линии в `TryCreate` перед `NewDimension`; Id не меняются; отсев ссылок — по линии до выноса |
| `NearbyParallelFaceMm` | 25 мм | схлопывание параллельных граней стен с нормалью вдоль размерной линии в `TryCreate` (`DimensionFacePick`) |
| `FinishBoundaryMergeMm` | 300 мм | ступень Δperp merge при средней L пары ≤ 3 м (шаги 2 и 6); плоский Δperp дотяга коллинеарных разрывов (02) |
| `MergePerpGapShortLengthMm` | 3000 мм | верх короткой ступени Δperp merge: средняя L ≤ 3 м → `FinishBoundaryMergeMm` |
| `MergePerpGapLongLengthMm` | 5000 мм | верх средней ступени Δperp merge: 3 м < средняя L ≤ 5 м → `MergePerpGapMediumMm`; выше — потолок |
| `MergePerpGapMediumMm` | 500 мм | Δperp merge при 3 м < средняя L ≤ 5 м (шаги 2 и 6) |
| `MergePerpGapCeilingMm` | 1000 мм | Δperp merge при средней L > 5 м |
| `CollinearGapMm` | 1000 мм | along-gap при merge коллинеарных — периметр и finish-линии комнат (шаг 2). Для пар с участием `RoomHole` — × `RoomHoleMergeGapFactor` (3000 мм) |
| `VectorHelper.IsParallel` / `IsPerpendicular` / `AreCoDirectional` | 1e-9 | параллельность / сонаправленность / «строго перпендикулярна» во всём room-конвейере (2.3, 2.5, 2.8, 2, 3, 6, 7): `|sin| < 1e-9`, нормали merge `Dot ≥ 1 − 1e-9` (как `XYZ.IsAlmostEqualTo`). Периметр — отдельно `ContourParallelToleranceDeg` 3°. Tes-linked без Revit — `SegmentMergePredicate` |
| `RoomHoleMergeGapFactor` | 3 | множитель `CollinearGapMm` для пар merge с `RoomHole` (шаг 2) |
| `RoomHolePairMaxPerpMm` | 1500 мм | max \|Δperp\| для hole-пары без общей комнаты (шаг 6.1) |
| `RoomHoleGridPriorityMm` | 3000 мм | Grid в пределах порога — цель конца `RoomHole` независимо от стен; дальше — ближайшая из Grid и стены ≥ 100 мм, стена дальше Grid → Grid (шаги 6.1 и 3) |
| `RoomBoundingWallOnMinWidthMm` | 100 мм | стадия 02: временный RB on у видимых ≥ 100 мм, off у невидимых ≤ 100 мм (`TransactionGroup` с откатом); мин. толщина стены-цели дотяга — RoomHole (шаги 6.1 и 3) и обычные веса (шаг 3) |
| `FinishWallMaxWidthMm` | 50 мм | fallback веса стены без опознанной «Группы модели» (2.5a): толщина 1…50 мм → Finish |
| `WallByWidthMaxMm` | 150 мм | тот же fallback: 51…150 мм → Wall; 0 / витраж / > 150 мм → Auxiliary |
| `WallReachLengthFactor` | 0.5 | порог дотяга конца (шаг 3, веса кроме `RoomHole`) до оси стены — доля длины самой линии (L/2); `RoomHole` — без порога, цель по правилам Grid-приоритета |
| `PreMergeMinSegmentLengthMm` | 25 мм | первое место отсева (шаг 2): IFC-кривая с `ApproximateLength` короче порога не становится сегментом; не хорды тесселляции; полигон комнаты не трогается |
| `BoundaryNoIdSkipMaxMm` | 50 мм | шаг 2.5: кривая без ElementId и длиной ≤ порога не становится сегментом и не логируется |
| `InvisibleMergeAlongGapFactor` | 1 % | шаги 2 и 6: доля обычного `CollinearGapMm` (и ×3 для `RoomHole`) для пары с линией веса `Invisible` → 10 мм при 1000 мм, вместе с `InvisibleMergePerpMm` |
| `InvisibleMergePerpMm` | 50 мм | max Δperp для пары с линией веса `Invisible` (шаги 2 и 6; на шаге 2 комната ≥ 10 м²). Срез `Invisible always` — стадия 07 |
| `IfcLoopGapMm` | 500 мм | разрыв IFC-петли (2.3), если это не угол: больше — вставить ребро, меньше — середина коллинеарных; угол Г закрывается всегда; ElementId после этого |
| `IfcLoopCollinearPerpMm` | 50 мм | max \|Δperp\| для «коллинеарны» при разрыве < `IfcLoopGapMm` |
| `PostMergeMinLengthMm` | — | историческое имя порога 100 мм; актуальная таблица — `MinLengthMmForWeight` (стадия 07) |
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
- Отсев ровно в двух местах: шаг 2 (мусорные IFC-кривые < 25 мм), шаг 7 (длина/вес по `MinLengthMmForWeight` после геометрического фильтра; `Invisible` — всегда). Shared-дубли и вложенные встречные (7.2/7.3, исторически 6.2/6.3) — отдельные геометрические правила той же стадии, до отсева по весу.
- Общий merge всех линий (комната не важна) — шаг 6 (`06 DIM CrossMerge`), после дотяга шага 3; финал — стадия 7 (`07 DIM Finish`).
- Угол room-линий — `VectorHelper` 1e-9 (`XYZ.IsAlmostEqualTo`) на шагах 2.3 / 2.5 / 2.8 / 3 / 5 / 6 / 7. Периметр — 3°. Грани/рёбра размера — `VectorHelper.IsParallel` (`CrossProduct.IsAlmostEqualTo(XYZ.Zero)`), по оси элемента.
- `InvisibleMergePerpMm` (50 мм) — пара с `Invisible` на шагах 2 (комната ≥ 10 м²) и 6; срез `Invisible always` — стадия 07, после геометрического фильтра.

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
| `VectorHelper` | Общий API угла (`IsParallel` / `IsPerpendicular` / `AreCoDirectional`, допуск `XYZ.IsAlmostEqualTo` 1e-9) для параллельности / сонаправленности / «строго перпендикулярна» во всём room-конвейере. Периметр — `ContourParallelToleranceDeg` 3°. Tes-linked без Revit — `SegmentMergePredicate` |
| `along` / `alongMin` / `alongMax` | Координата точки вдоль оси линии (`DotProduct`/`Dot` с направлением) — пределы отрезка в канонической системе |
| `PerpOffset` | Перпендикулярное смещение линии от начала координат (фут): до offset — finish-позиция (взвешенный центроид при merge); после `ApplyOffset` — позиция отрисовки |
| `polygon-with-holes` | Полигон с «дырами»: внешний контур CCW, внутренние (колонны) CW — interior слева от обхода любого контура |
| `RoomBoundarySegment` | Единый сегментный тип: одна тесселированная грань помещения — `Room`, `ElementId`, `BoundaryWeight`, Revit `Line` |
| `RoomLine` | Единственная модель отладочной линии помещения: `Direction`, `Perpendicular` (`TopologyPoint`), `AlongMin`/`AlongMax`, `PerpOffset` и плоский список `Segments`; `Weight`/`Rooms`/`Dominant` вычисляются один раз при создании; на финале 07 — `DimensionElementIds` (BoundId ∪ поперечные стены ∪ перпендикулярные сегменты на концах) |
| `Weight` (вес) | `BoundaryWeight` — приоритет грани, `Insulation`(0) … `Invisible`(5), `RoomHole`(3) после `Finish`(2) — сегмент дыры не побеждает реальную грань при мерже: дыра IFC (не max-площадь) + видимость → `RoomHole`; иначе видимость, затем категория (`OST_RoomSeparationLines` → `Invisible`, не стена → `Auxiliary`), затем `ALL_MODEL_MODEL` («Группа модели», `Contains`), иначе толщина стены (≤ 50 Finish / ≤ 150 Wall / 0 и > 150 Auxiliary); отсев по длине — стадия 07, `Insulation` 50 / `Wall` 150 / `Finish` 300 / `RoomHole` 500 / `Auxiliary` 5000 / `Invisible` всегда |
| `Room Bounding` | Параметр стены Revit: учитывать ли её при вычислении границ и площади помещения |
