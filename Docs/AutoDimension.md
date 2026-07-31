# Авторазмеры

Ribbon **Auto Dimension** → `AutoDimensiondHandler` → `PlanDimensionCoordinator`. Только **активный план** (`ViewPlan` + `GenLevel`). Оси Grid **не участвуют**.

**Результат:** выделение периметральных элементов + размерные цепочки периметра и помещений (или отладочные линии).

Лог: `Logs/DIM/{DocumentName} DIM.log`. Пороги: [`PlanDimensionThresholds.cs`](../AutoDimensionModule/Core/PlanDimensionThresholds.cs). Карта модулей: [`AutoDimensionModule/AGENTS.md`](../AutoDimensionModule/AGENTS.md).

## Конвейер

```mermaid
flowchart TB
  S0[0 CollectViewElements] --> S1[1 PerimeterElementFinder]
  S1 --> S1b[1b WallCollinearClusterer]
  S1b --> S1c[1c PerimeterDimensionService]
  S1 --> S15[1.5 RoomBoundingFilter]
  S15 --> S2a[2a GetRoomsOnLevel]
  S2a --> S2b[2b Collect + RoomLineMerger]
  S2b --> S2c[2c RoomOffsetLineBuilder]
  S2c --> S2d[2d RoomDimensionService]
  S1c --> TX[Transaction]
  S2d --> TX
  TX --> SEL[Selection.SetElementIds]
```

`PerimeterElementFinder` один раз строит `GridFloodFill` и 2D-topology → `PerimeterFindResult` (элементы + grid + topology для debug-контура).

---

## Шаг 0 — сбор (`PlanDimensionCoordinator.CollectViewElements`)

| | |
|---|---|
| **Область** | `CollectElements(view.Id)`, категории на виде (в т.ч. скрытые) |
| **Категории** | `OST_Walls`, `OST_StructuralColumns`, `OST_StructuralFraming`, `OST_RoomSeparationLines` |
| **Подготовка вида** | Временная транзакция: `CropBoxActive = false`, снять шаблон, показать скрытые категории → сбор → **`RollBack`** (вид не меняется) |
| **Фильтр** | Нет — «фасад/не фасад» решает шаг 1 |

---

## Шаг 1 — периметр (`PerimeterElementFinder`)

**Идея:** flood-fill «снаружи» по сетке. Пространство за наружной гранью достижимо от края сетки; внутри здания — нет.

**Отбор flood-primary** (не `ExteriorCycle`). Topology — debug-контур + узкий fallback.

| # | Действие |
|---|----------|
| 1 | **Футпринты:** `LocationCurve` → тесселляция оси; `Wall` → `±Width/2`; колонна → 4 стороны BBox + заполненный rect `BBox ± CellSize` |
| 2 | **Сетка:** шаг `PerimeterGridCellMm` (300), margin 1000 мм |
| 3 | **Штамп:** стены — капсула, `StampHalfWidth ≥ CellSize`; колонны — filled rect с pad |
| 4 | **Flood:** BFS от границы сетки → маска «снаружи» |
| 5 | **Пробы:** `MeasureOutsideLength` по обеим сторонам; `IsExposedEnough`: ось ≤500 мм → вся длина; иначе ≥500 мм **и** ≥50% |
| 6 | **Fallback:** стена в `ExteriorCycle` + `outside > 0`, но не прошла пороги → `topologyConfirmed` |
| 7 | **Topology:** все сегменты стен → `PlanarGraphBuilder` + `TopologyFaceFinder` (debug-контур) |

**Итог:** `PerimeterFindResult` — список элементов, grid, topology. Dimension — только `Wall`. `WallType.Function` не используется.

Спека: [`2026-07-31-perimeter-flood-primary-design.md`](superpowers/specs/2026-07-31-perimeter-flood-primary-design.md).

---

## Шаг 1b — кластеры (`WallCollinearClusterer`)

Только прямолинейные `Wall` (`LocationCurve` + `Line`).

1. Группировка по каноническому направлению.
2. **Сторона здания** — `GridFloodFill.VoteOutsideSide` (те же точки, что при отборе); fallback — центроид.
3. Наружная грань — `TryGetFacadeFaceByOutwardAxis`.
4. Сортировка вдоль оси; обрыв сегмента:
   - &#124;Δperp&#124; наружной грани &gt; `PerimeterFacadeToleranceMm` (500);
   - gap вдоль оси &gt; `PerimeterCollinearGapMm` (200).

---

## Шаг 1c — размеры периметра (`PerimeterDimensionService`)

| | |
|---|---|
| **Направление наружу** | Grid vote → fallback центроид; при неудаче — сегмент пропуск |
| **Линия размера** | Вдоль оси сегмента, offset `PerimeterOffsetMm` (1000) от max наружной грани |
| **Refs** | Торцевые грани стен (нормаль ∥ линии): `TryGetEndCapFaceByRay` → fallback `TryGetClosestParallelFace` |
| **Минимум** | ≥2 стены, ≥2 refs; дедуп refs `EndpointGapMm` между **разными** стенами |
| **Запись** | `DimensionChainWriter.CreateAll` → `NewDimension` |

**Debug** (`UseDebugLines`): красный замкнутый контур (`PerimeterContourBuilder` → topology → фасадные хорды `Width/2`; fallback — осевой contour, затем production-линии). Production **не зависит** от контура.

Спека контура: [`2026-07-31-perimeter-planar-exterior-contour-design.md`](superpowers/specs/2026-07-31-perimeter-planar-exterior-contour-design.md).

### Пропуски периметра (выделен, но без цепочки)

| Этап | Условие | Счётчик |
|------|---------|---------|
| 1b | Не `Wall` | `notWall` |
| 1b | Не `Line` | `notLinear` |
| 1b | Нет фасадной грани | `noFace` |
| 1b | Сегмент из 1 стены | `singleWallSeg` |
| 1c | &lt;2 стен / &lt;2 refs / нет outward | `singleWallCluster`, `refs<2` |
| Writer | `NewDimension` exception | `API` |

---

## Шаг 1.5 — Room Bounding (`RoomBoundingFilter`)

Только при `CreateRoomDimensions`. Commit-транзакция **до** сбора границ:

- стена &lt; `RoomBoundingWallMinWidthMm` (50) → Room Bounding **off**;
- ≥ порога → **on**;
- витражи не трогаются.

**Меняет модель** — значение сохраняется в документе.

---

## Шаг 2 — помещения

| Шаг | Класс | Действие |
|-----|-------|----------|
| **2a** | `RoomBoundaryCollector.GetRoomsOnLevel` | Помещения на `view.GenLevel` (`Area > 0`) |
| **2b** | `RoomBoundaryCollector.Collect` | IFC finish-контур → merge `FinishBoundaryMergeMm` (300) per room, линия ближе к interior → отсечение &lt; `MinMergedBoundaryMm` |
| **2c** | `RoomOffsetLineBuilder` | Inward-нормаль → offset `RoomOffsetMm` внутрь → группировка (комната × направление × полоса 300) → одна цепочка на сторону |
| **2d** | `RoomDimensionService` | Refs: стены ⟂ цепочке (`TryGetInteriorFacadeFace`, допуск 5°) → `NewDimension` или `DetailLine` |

**Inward-нормаль** (`GeometryHelper.ResolveRoomSideNormal`): winding по полигону (внешний CCW + дыры CW) → проба `RoomPolygonProbeMm` → лестница `GetRoomAtPoint` (50/100/150).

**Debug комнат:** HSV-цвет по помещению (`PlanDebugLineHelper.GetRoomColor`); рисуются все цепочки с геометрией, включая `refs<2`.

---

## Транзакция и выделение

1. Шаги 0–1 и 2a–2b — **вне** транзакции размеров.
2. Одна транзакция: периметр (1c/debug) + помещения (2d/debug).
3. В конце — `Selection.SetElementIds(perimeter)`.

---

## Режимы (`PlanDimensionOptions`)

| Флаг | Default | Эффект |
|------|---------|--------|
| `CreatePerimeterDimensions` | `true` | Шаги 1c / debug-контур |
| `CreateRoomDimensions` | `true` | Шаги 1.5 + 2 |
| `UseDebugLines` | `false` | `DetailLine` вместо `NewDimension`; handler явно включает для placement-дебага |

Handler: `PlanDimensionOptions.Default with { UseDebugLines = true }`.

---

## Ограничения

- Периметр — по виду; помещения — doc-wide по уровню вида.
- Refs только с `Wall`; `OST_RoomSeparationLines` — в grid, без `Reference`.
- Production dimension — только прямые стены; дуги — в topology/debug, пропуск в 1b/2d.
- Стена с обеими сторонами «внутри» — не периметр (flood-инвариант).
- Разрыв контура &gt; ячейки сетки → протечка flood, массовые ложные interior.
- Повторный запуск → дубликаты размеров.

---

## Известные дефекты

| Дефект | Симптом |
|--------|---------|
| Проёмы не штампуются | Flood может утечь через двери/окна |
| Cross-room merge | Коридорные цепочки не объединяются (`CanMerge` + противоположные нормали) |
| Locality room | `MergedPerpOffset` усреднён → `disjoint` у части refs в cross-room цепочках |
| Кривые / линии разделения | Нет refs → `refs<2` |

---

## Backlog

### Периметр

| Pri | Задача |
|-----|--------|
| ✅ | Flood-primary, debug-контур, сегментация фасада, refs торцами |
| P1 | Криволинейные стены в production |
| P2 | Колонны на периметре |

### Помещения

| Pri | Задача |
|-----|--------|
| ✅ | Perp refs, одна цепочка на сторону, padding `EndpointGapMm` |
| P1 | Locality линия↔грань; cross-room merge (~1000); дуги; линии разделения |
| P2 | Дедуп при повторном запуске |

---

## Константы (`PlanDimensionThresholds`)

| Константа | мм | Назначение |
|-----------|-----|------------|
| `PerimeterGridCellMm` | 300 | шаг flood-сетки |
| `PerimeterMinFacadeLengthMm` | 500 | min наружная длина оси |
| `PerimeterFacadeRatio` | 0.5 | min доля для длинных осей |
| `PerimeterFacadeToleranceMm` | 500 | max &#124;Δperp&#124; в сегменте периметра |
| `PerimeterCollinearGapMm` | 200 | gap вдоль оси |
| `PerimeterOffsetMm` | 1000 | offset production-линии наружу |
| `FinishBoundaryMergeMm` | 300 | merge finish + группировка offset |
| `RoomOffsetMm` | 300 | offset внутрь от finish |
| `MinMergedBoundaryMm` | 50 | min сегмент после merge |
| `EndpointGapMm` | 200 | дедуп refs |
| `RoomBoundingWallMinWidthMm` | 50 | порог Room Bounding |
| `ContourVertexMergeMm` | 300 | контакт осей в debug-графе |
| `ContourGapBridgeMm` | 1500 | мост через проём в debug-кольце |
| `EndCapRayMarginMm` / `EndCapProbeInsetMm` | 50 / 10 | поиск торцевой грани |
| `RoomInteriorStepMm` / `RoomPolygonProbeMm` | 50 / 150 | inward-нормаль |
| `ElementMatchToleranceMm` | 300 | IFC ↔ BoundarySegment |

Runtime: margin сетки 1000 мм; pad колонн = `PerimeterGridCellMm`; debug weight = `PlanDebugLineHelper.DefaultWeight` (5).

---

## Диагностика

| Симптом | Где смотреть |
|---------|--------------|
| Пустой периметр | Шаг 0: 0 элементов; шаг 1: flood/classification |
| Лишние interior | Протечка flood — разрыв контура, проёмы |
| `topologyConfirmed=[…]` | Добор стен мимо порогов |
| `floodWalls` vs `exteriorWalls` | Качество topology-цикла (≠ состав периметра) |
| `Шаг 2a: помещений=0` | Нет комнат на `GenLevel` / `Area == 0` |
| `refs<2` | Карта пропусков; room — `Диагноз #N` в debug |

---

## Спеки

| Тема | Файл |
|------|------|
| Flood-primary | [`2026-07-31-perimeter-flood-primary-design.md`](superpowers/specs/2026-07-31-perimeter-flood-primary-design.md) |
| Debug-контур | [`2026-07-30-perimeter-debug-contour-design.md`](superpowers/specs/2026-07-30-perimeter-debug-contour-design.md) |
| Planar exterior | [`2026-07-31-perimeter-planar-exterior-contour-design.md`](superpowers/specs/2026-07-31-perimeter-planar-exterior-contour-design.md) |
