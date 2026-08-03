# Авторазмеры — алгоритм

Ribbon **Auto Dimension** → `AutoDimensiondHandler` → `PlanDimensionCoordinator.Execute`.  
Только **активный** `ViewPlan` + `GenLevel`. Оси Grid **не участвуют**.

**Результат:** выделение периметральных элементов + размерные цепочки периметра и помещений (или `DetailLine` в debug).

| | |
|---|---|
| Лог | `Logs/DIM/{DocumentName} DIM.log` |
| Пороги | [`PlanDimensionThresholds.cs`](../AutoDimensionModule/Core/PlanDimensionThresholds.cs) |
| Модули | [`AutoDimensionModule/AGENTS.md`](../AutoDimensionModule/AGENTS.md) |

---

## Простыми словами

Плагин работает только с активным планом этажа и делает две вещи по очереди.

**Периметр.** Чтобы понять, какие стены — наружные, плагин «заливает» план как клетчатое поле: краска
льётся снаружи здания внутрь и останавливается на первой стене или колонне. Стены, которых краска
коснулась достаточно (не меньше половины длины и не меньше 500 мм), считаются наружными. Соседние
наружные стены на одной прямой объединяются в цепочку, и по ней ставится размер снаружи здания.

**Помещения.** Для каждой комнаты берётся контур по чистовой отделке стен (через IFC-экспортёр Revit),
близкие отрезки этого контура склеиваются, а слишком короткие или дублирующие соседнюю комнату —
выбрасываются. Оставшиеся линии сдвигаются внутрь помещения (чем больше площадь — тем больше отступ),
слегка удлиняются и, если совпадают с линией соседней комнаты, склеиваются в одну сквозную линию через
границу между комнатами. По итоговым линиям ставятся размеры с привязкой к перпендикулярным стенам.

Перед расстановкой размеров помещений плагин также один раз донастраивает у стен параметр Revit
«Room Bounding» (учитывается ли стена при вычислении границ/площади помещения) — это единственный шаг,
который меняет саму модель, а не только добавляет размеры.

Глоссарий сокращений — в конце документа.

---

## Конвейер (как в `Execute`)

```mermaid
flowchart TB
  S0[0 CollectViewElements] --> S1[1 PerimeterElementFinder]
  S1 --> S1b[1b WallCollinearClusterer]
  S1b --> S1c[1c PerimeterDimensionService]
  S1 --> S15[1.5 RoomBoundingFilter]
  S15 --> S2a[2a GetRoomsOnLevel]
  S2a --> S2b[2b Collect + RoomLineMerger]
  S2b --> S2bf[2b' RoomBoundaryPostFilter]
  S2bf --> S2c[2c RoomOffsetLineBuilder]
  S2c --> S2cx[2c' Cross-room merge]
  S2cx --> S2d[2d RoomDimensionService]
  S1c --> TX[Transaction]
  S2d --> TX
  TX --> SEL[Selection.SetElementIds]
```

| Фаза | Шаги |
|------|------|
| Вне TX размеров | `ClearRoomPolygonCache` → **0** → **1** → если rooms: **1.5 → 2a → 2b → 2b'** |
| Одна TX | **1c** (или debug-контур) + **2c → 2c' → 2d** (или debug-линии) |
| После TX | `Selection.SetElementIds(perimeter)` |

Если периметр пуст после шага 1 → `Failure`, комнаты не считаются.

| Флаг (`PlanDimensionOptions`) | Default | Эффект |
|-------------------------------|---------|--------|
| `CreatePerimeterDimensions` | `true` | 1c / debug-контур |
| `CreateRoomDimensions` | `true` | 1.5 + 2* |
| `UseDebugLines` | `false` | `DetailLine` вместо `NewDimension` |

Handler: `Default with { UseDebugLines = true }`.

---

## 0 — сбор элементов

`PlanDimensionCoordinator.CollectViewElements`

1. Временная TX: `CropBoxActive = false`, снять шаблон вида, показать скрытые категории.
2. `CollectElements(view.Id)` по категориям:  
   `OST_Walls`, `OST_StructuralColumns`, `OST_StructuralFraming`, `OST_RoomSeparationLines`.
3. **RollBack** — вид пользователя не меняется.
4. Фильтра «фасад/не фасад» нет — решает шаг 1.

---

## 1 — наружный периметр

`PerimeterElementFinder.FindPerimeterElements` → `PerimeterFindResult`  
(элементы + `GridFloodFill` + topology).

**Идея:** flood «снаружи» по сетке. Пространство за наружной гранью достижимо от края сетки; внутри здания — нет.  
Отбор **flood-primary** (не цикл `ExteriorCycle`). Topology — debug-контур + узкий fallback.

| # | Действие |
|---|----------|
| 1 | **Футпринты:** ось `LocationCurve` (тесселляция); `Wall` → ±Width/2; колонна → 4 стороны BBox + filled rect `BBox ± CellSize` |
| 2 | **Сетка:** шаг `PerimeterGridCellMm` (300), margin 1000 мм |
| 3 | **Штамп:** стены — капсула, `StampHalfWidth ≥ CellSize`; колонны — filled rect с pad |
| 4 | **Flood:** BFS от границы сетки → маска «снаружи» |
| 5 | **Пробы:** `MeasureOutsideLength` по обеим сторонам; `IsExposedEnough`: ось ≤500 мм → вся длина; иначе ≥500 мм **и** ≥50% (`PerimeterFacadeRatio`) |
| 6 | **Fallback:** стена в `ExteriorCycle` + `outside > 0`, но не прошла пороги → `topologyConfirmed` |
| 7 | **Topology:** все сегменты стен → `PlanarGraphBuilder` + `TopologyFaceFinder` (для debug-контура) |

Итог для размеров: только `Wall`. `WallType.Function` не используется.  
`OST_RoomSeparationLines` — в сетке, без dimension refs.

---

## 1b — кластеры коллинеарных стен

`WallCollinearClusterer.Cluster` (вызывается из 1c)

Только прямолинейные `Wall` (`LocationCurve` + `Line`).

1. Группировка по каноническому направлению.
2. Сторона здания: `GridFloodFill.VoteOutsideSide` (те же точки, что при отборе); fallback — центроид.
3. Наружная грань: `TryGetFacadeFaceByOutwardAxis`.
4. Сортировка вдоль оси; **обрыв** сегмента, если:
   - |Δperp| наружной грани > `PerimeterFacadeToleranceMm` (500);
   - gap вдоль оси > `PerimeterCollinearGapMm` (200).

Пропуски (элемент в периметре, но без цепочки): `notWall`, `notLinear`, `noFace`, `singleWallSeg`.

---

## 1c — размеры периметра

`PerimeterDimensionService.CreateChains` → `DimensionChainWriter`

| | |
|---|---|
| Направление наружу | grid vote → fallback центроид; иначе сегмент пропуск |
| Линия размера | вдоль оси сегмента, offset `PerimeterOffsetMm` (1000) от max наружной грани |
| Refs | торцевые грани стен (нормаль ∥ линии): `TryGetEndCapFaceByRay` → `TryGetClosestParallelFace` |
| Минимум | ≥2 стены, ≥2 refs; дедуп refs `EndpointGapMm` (200) между **разными** стенами |
| Запись | `NewDimension` |

**Debug** (`UseDebugLines`): красный замкнутый контур  
`PerimeterContourBuilder` (topology → фасадные хорды Width/2; fallback — осевой contour, затем production-линии).  
Production **не зависит** от контура.

Пропуски 1c: `singleWallCluster`, `refs<2`, `API` (exception `NewDimension`).

---

## 1.5 — Room Bounding (до границ помещений)

`RoomBoundingFilter.Apply(collected, doc)` — только при `CreateRoomDimensions`.  
Отдельная **Commit-TX** → меняет модель (`WALL_ATTR_ROOM_BOUNDING`).

Для каждой `Wall` из шага 0 — **первый подходящий** пункт:

| # | Условие | Room Bounding |
|---|---------|---------------|
| 1 | `WallType.Kind == Curtain` | не трогать |
| 2 | **Утеплитель** | **on** |
| 3 | `Width` ≈ 100 мм (±0.5 мм) | не трогать |
| 4 | `Width` < 100 мм | **off** |
| 5 | `Width` > 100 мм | **on** |

### Утеплитель — `WallInsulationHelper.IsInsulationWall`

Оба условия:

1. `Width` ∈ [`InsulationWallMinWidthMm`, `InsulationWallMaxWidthMm`] = **[50, 150]** мм;
2. в `GetCompoundStructure()` есть слой `MaterialFunctionAssignment.Insulation`  
   (UI Revit: *Теплоизоляция / Воздушный зазор*).

Критерий общий для **1.5** и **2b'**.

---

## 2a — помещения на уровне

`RoomBoundaryCollector.GetRoomsOnLevel(view)`

- `Room` на `view.GenLevel`;
- `Area > 0`;
- есть `LocationPoint`;
- сортировка по `Area` **по убыванию** — большие помещения обрабатываются первыми.

Комнаты — **doc-wide по уровню**, не ограничены видимостью на виде.

---

## 2b — finish-контур + merge

`RoomBoundaryCollector.Collect(rooms, view)`

1. `GetBoundarySegments(Finish)` + IFC:  
   `ExporterIFCUtils.GetRoomBoundaryAsCurveLoopArray(..., cleanCurves: true)`.
2. Сопоставление кривой → `BoundarySegment.ElementId` (допуск `ElementMatchToleranceMm` = 300).
3. Тесселляция в линейные `RoomBoundarySegment`.
4. Регистрация полигона комнаты (`GeometryHelper.RegisterRoomPolygon`) — для inward.
5. **Merge** внутри комнаты: `RoomLineMerger` → `ParallelLineMerger`,  
   порог Δperp и gap = `FinishBoundaryMergeMm` (**100** мм).  
   Берётся линия ближе к interior.

На этом шаге короткие сегменты **ещё не** отбрасываются.

---

## 2b' — пост-фильтры после merge

`RoomBoundaryPostFilter.Apply(merged, view)`

Для каждой merged-линии, **строго по порядку**:

```
если утеплитель                          → ОСТАВИТЬ   (keptInsulation)
иначе если длина < 100 мм                → отбросить  (short)
иначе если Wall + IsHidden(view)
         + Width < 100 мм                → отбросить  (hiddenThin)
иначе если Area < 10 м²
         и BoundaryElementId есть
         у другого Room на уровне
         и длины линий совпадают ±300 мм → отбросить  (sharedSmall)
иначе                                    → ОСТАВИТЬ
```

| Правило | Уточнение |
|---------|-----------|
| `short` | все короче `MinMergedBoundaryMm` (100), не только угловые скосы |
| `hiddenThin` | только `wall.IsHidden(view)` — не скрытие категории/фильтра |
| `sharedSmall` | см. ниже |
| утеплитель | исключение из `short` / `hiddenThin` / `sharedSmall` |

**`sharedSmall` — дубль-детект, не «есть сосед»:**

1. Только сторона **малого** помещения (`Area < SmallRoomAreaM2`); у соседа ≥ 10 м² линия остаётся всегда.
2. Найти merged-линию **той же стены** со стороны другого Room.
3. Длины совпадают в пределах `SharedBoundaryLengthToleranceMm` (**300** мм) → дубль соседа, **отбросить**.
4. Длины разошлись → граница несёт уникальную информацию (напр. стена короче со стороны ниши), **оставить**.

Помещение, полностью окружённое shared-стенами (как Room 104 без единой открытой границы), больше не остаётся без размеров — фильтр решает по паре, не по факту «есть сосед».

---

## 2c — offset внутрь

`RoomOffsetLineBuilder.Build` (уже внутри TX размеров)

1. Inward-нормаль (`GeometryHelper.ResolveRoomSideNormal`):  
   winding полигона (внешний CCW, дыры CW) → проба `RoomPolygonProbeMm` (150) →  
   лестница `GetRoomAtPoint` 50 / 100 / 150 (`RoomInteriorStepMm`).
2. Смещение finish-линии внутрь — ступень по площади `Room.Area` (`ResolveRoomOffsetMm`):

   | Площадь | Отступ |
   |---------|--------|
   | < `RoomOffsetSmallAreaM2` (5 м²) | `RoomOffsetSmallMm` — 300 мм |
   | < `RoomOffsetMediumAreaM2` (10 м²) | `RoomOffsetMediumMm` — 500 мм |
   | ≥ `RoomOffsetMediumAreaM2` | `RoomOffsetLargeMm` — 750 мм |

3. Группировка (per-room): комната × направление × полоса Δperp `FinishBoundaryMergeMm` (100) × gap
   `FinishBoundaryMergeMm` (100) → одна цепочка на сторону.
4. **Удлинение перед 2c':** каждая per-room-линия растёт на `RoomOffsetLineExtensionMm` (**250** мм)
   с обоих концов вдоль своей оси — запас, чтобы концы соседних цепочек уверенно перекрывались/касались
   через разрыв (колонна, простенок), не полагаясь только на gap-порог cross-room merge.
5. **2c' — cross-room merge:** та же группировка (направление × полоса) поверх удлинённых линий, но без
   ограничения на комнату. Δperp остаётся тесным — `FinishBoundaryMergeMm` (**100** мм), иначе усреднение
   `MergedPerpOffset` между ступенями `ResolveRoomOffsetMm` (разброс до 450 мм) увело бы линию от реальных
   граней стен. Gap вдоль оси — `RoomCrossMergeGapMm` (**500** мм) — добирает остаток разрыва сверх
   удлинения. Параллельные offset-цепочки соседних помещений сливаются в одну сквозную линию размера;
   `Rooms` результата — объединение (без дублей) помещений всех вошедших цепочек.

---

## 2d — размеры помещений

`RoomDimensionService.CreateChains` → `DimensionChainWriter`

- Refs: стены ⟂ цепочке (`TryGetInteriorFacadeFace`, допуск 5°).
- ≥2 refs → `NewDimension`; иначе пропуск (`refs<2`).
- **Debug:** HSV-цвет по комнате (`PlanDebugLineHelper.GetRoomColor`); цепочки, слитые cross-room merge
  (2c', `Rooms.Count > 1`) — единым серым `PlanDebugLineHelper.MergedRoomColor` (128,128,128), чтобы
  результат merge был виден на плане. Рисуются все цепочки с геометрией, включая `refs<2`.

---

## Константы (`PlanDimensionThresholds`)

Единственное место всех порогов — `PlanDimensionThresholds` (сгруппированы по шагам конвейера).

| Константа | Значение | Назначение |
|-----------|----------|------------|
| `PerimeterGridMarginMm` | 1000 мм | запас flood-сетки за габаритом плана |
| `PerimeterGridCellMm` | 300 мм | flood-сетка |
| `PerimeterMinFacadeLengthMm` | 500 мм | min наружная длина оси |
| `PerimeterFacadeRatio` | 0.5 | min доля для длинных осей |
| `PerimeterFacadeToleranceMm` | 500 мм | max \|Δperp\| в сегменте периметра |
| `PerimeterCollinearGapMm` | 200 мм | gap вдоль оси кластера |
| `PerimeterOffsetMm` | 1000 мм | offset размера периметра наружу |
| `EndpointGapMm` | 200 мм | дедуп refs |
| `EndCapRayMarginMm` / `EndCapProbeInsetMm` | 50 / 10 мм | поиск торцевой грани |
| `ContourVertexMergeMm` | 300 мм | вершины debug-контура |
| `ContourGapBridgeMm` | 1500 мм | мост через проём в debug-кольце |
| `RoomBoundingWallMinWidthMm` | 100 мм | Room Bounding / `hiddenThin` |
| `WallWidthEqualityToleranceMm` | 0.5 мм | допуск ветки «≈ — не трогать» (1.5) |
| `InsulationWallMinWidthMm` / `Max` | 50 / 150 мм | окно толщины утеплителя |
| `FinishBoundaryMergeMm` | 100 мм | merge finish-границ + Δperp/gap offset (per-room 2c и cross-room 2c') |
| `ElementMatchToleranceMm` | 300 мм | IFC ↔ BoundarySegment |
| `MinMergedBoundaryMm` | 100 мм | отсев коротких после merge |
| `SmallRoomAreaM2` | 10 м² | `sharedSmall` (2b') — совпадает с `RoomOffsetMediumAreaM2` случайно, шаги независимы |
| `SharedBoundaryLengthToleranceMm` | 300 мм | допуск длин shared-стены (2b') |
| `RoomOffsetSmallMm` / `MediumMm` / `LargeMm` | 300 / 500 / 750 мм | ступени offset внутрь по площади (2c) |
| `RoomOffsetSmallAreaM2` / `MediumAreaM2` | 5 / 10 м² | границы ступеней offset (2c) — `MediumAreaM2` совпадает с `SmallRoomAreaM2` случайно |
| `RoomOffsetLineExtensionMm` | 250 мм | удлинение per-room-линии с каждого конца перед cross-room merge (2c') |
| `RoomCrossMergeGapMm` | 500 мм | only gap вдоль оси для cross-room merge (2c'), сверх удлинения; Δperp — `FinishBoundaryMergeMm` |
| `RoomInteriorStepMm` / `RoomPolygonProbeMm` | 50 / 150 мм | inward-нормаль |

Runtime: pad колонн = `PerimeterGridCellMm`; debug weight = 5.

---

## Ограничения

- Периметр — по виду; помещения — по уровню документа.
- Refs только с `Wall`; линии разделения помещений — в grid, без `Reference`.
- Production — только прямые стены; дуги — topology/debug, пропуск в 1b/2d.
- Стена с обеими сторонами «внутри» — не периметр (flood-инвариант).
- Разрыв контура > ячейки сетки → протечка flood.
- Повторный запуск → дубликаты размеров.
- Шаг 1.5 **меняет модель** (Room Bounding сохраняется в документе).

---

## Известные дефекты

| Дефект | Симптом |
|--------|---------|
| Проёмы не штампуются | flood утекает через двери/окна |
| Locality room | `MergedPerpOffset` усреднён → `disjoint` у части refs |
| Кривые / линии разделения | нет refs → `refs<2` |

---

## Backlog

| Pri | Задача |
|-----|--------|
| P1 | Криволинейные стены в production (периметр) |
| P1 | Locality линия↔грань; дуги; линии разделения (комнаты) |
| P1 | Привязка к осям: несущие стены/перегородки — размер от разбивочной оси до внутренней/внешней грани стены |
| P2 | Колонны на периметре |
| P2 | Дедуп размеров при повторном запуске |

---

## Диагностика

| Симптом | Где смотреть |
|---------|--------------|
| Пустой периметр | шаг 0: 0 элементов; шаг 1: flood |
| Лишние interior | протечка flood — разрыв, проёмы |
| `topologyConfirmed=[…]` | добор стен мимо порогов |
| `Шаг 2a: помещений=0` | нет Room на `GenLevel` / `Area == 0` |
| Мало room-линий | лог 2b: `short` / `hiddenThin` / `sharedSmall` / `keptInsulation` |
| `refs<2` | карта пропусков; в debug — `Диагноз #N` |

---

## Глоссарий

| Термин | Значение |
|--------|----------|
| `TX` (Transaction) | Транзакция Revit — блок изменений модели, который можно целиком откатить |
| `BFS` (Breadth-First Search) | Обход в ширину — здесь: «заливка» сетки слой за слоем от края к центру |
| `BBox` (Bounding Box) | Прямоугольный габаритный контейнер элемента |
| `IFC` | Открытый формат обмена данными о здании; здесь — только его API для контура помещения по отделке |
| `Δperp` | Отклонение линии от общей прямой в поперечном (перпендикулярном) направлении |
| `gap` | Разрыв вдоль оси между соседними отрезками одной цепочки |
| `CCW` / `CW` | Против / по часовой стрелке — направление обхода контура полигона помещения |
| `HSV` | Цветовая модель (оттенок/насыщенность/яркость) — генерация разных цветов комнат в debug-режиме |
| `refs` (references) | Привязки размерной линии к конкретным граням элементов Revit |
| `Room Bounding` | Параметр стены Revit: учитывать ли её при вычислении границ и площади помещения |
