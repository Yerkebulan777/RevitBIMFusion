> Superseded by [`2026-08-05-contour-tip-stitch-design.md`](2026-08-05-contour-tip-stitch-design.md).

# Contour arrangement closer (fallback after Close)

## Цель

На TEST_AR2_M3 (и аналогах) замкнуть периметр, когда tip↔tip conjugacy / hang↔hang bridge не хватает — в частности **5231296**↔соседи по дуге: tip↔tip > `ContourRayMaxExtensionMm`, но пересечение supporting lines лежит в пределах ray-удлинения отрезков. Критерий: чёрный замкнутый (или заметно более полный) контур; без регрессии «стало хуже», как после same-SourceId arc-chain.

## Контекст

- Hang↔hang bridge (`2b9ffffa`) не закрывает 5231296: tip↔tip к хордам дуги ~2300–2600 мм при ray=1500; ~1078 мм в логе — DistanceToLine.
- Same-SourceId arc-chain (`338c828e`) откатан (`246054d4`) — ухудшил HITL.
- Пользователь: метод на пересечениях осей → сортировка вершин → замкнутый контур.
- Решения brainstorming: Close остаётся; новый closer — **fallback**; отрезки + ray; rebuild **заново** по всем merged; outer = left-walk.

Не путать с draw-fallback `2026-08-04-perimeter-contour-fallback-design.md` (красные валидные стороны без искусственного замыкания).

## Поведение

### Пайплайн

```text
raw walls+columns
  → MergeCollinearOverlapping
  → WallContourRayCloser.Close
  → если FailureReason != null
       → WallContourArrangementCloser.TryClose(sources, maxExtension, tolerance, minTurnSin)
          успех → WallContourBuildResult с Edges цикла, FailureReason null, Hangs []
          провал → оставить результат Close
  → ToRevitLines
```

Вызов только из `PerimeterContour.Build`. Пороги — существующие (`ContourRayMaxExtensionMm`, `ContourMinTurnSin`, geometry tolerance). **Новых мм в `DimensionThresholds` нет.**

### TryClose

1. **Удлинение:** каждый `WallContourSourceSegment` → интервал `[Start − ray·û, End + ray·û]` (`û` = unit WallDirection; `ray` = maxExtension).
2. **Пересечения:** попарно; отсев `|sin(turn)| < ContourMinTurnSin`; точка должна лежать на **обоих** удлинённых отрезках (параметры в диапазонах).
3. **Вершины:** уникализированные (tolerance) торцы + точки пересечений.
4. **Рёбра:** на каждой оси вершины сортируются по параметру вдоль оси → цепочка ориентированных рёбер с `SourceId` / `WallDirection`.
5. **Outer walk:** старт — самая левая вершина (при ничьей — нижняя); первый шаг — ребро с максимальным полярным углом `Atan2` (намеренно для внешнего обхода из leftmost), далее — исходящее ребро с наибольшим левым поворотом; до возврата в старт.
6. **Успех:** простой цикл ≥ 3 рёбер → список `WallContourEdge` (Kind как у валидных сторон Close). `Dropped` — копия из Close (диагностика spur), `Hangs` пустые. `Stats` — нулевые или счётчики arrangement (не обязаны совпадать с Close).
7. **Провал:** цикл не замкнулся / < 3 рёбер / явный сбой обхода → `null`; caller не меняет Close.

### Не меняется

- `WallContourRayCloser.Close` (conjugacy, BridgeHangTips, DropInteriorSpurs, ReclassifyInteriorHangSpurs);
- `WallContourSegmentMerger` / resurrect arc-chain;
- числа в `DimensionThresholds`;
- flood, room pipeline, SortCurvesContiguous.

## Защищённые случаи

| Случай | Ожидание |
|--------|----------|
| Прямоугольник 4 оси | Close сам замыкает; arrangement не нужен |
| L / прямоугольник: tip↔tip > ray у угла, пересечение supporting lines в ray-удлинении | arrangement замыкает (модель 5231296) |
| Пересечение за пределами ray-удлинения | arrangement не замыкает; остаётся Close |
| T-стык в середину длинной оси | outer не включает spur как сторону кольца |
| Несколько хорд одной дуги | outer — один фасадный цикл, если пересечения с соседями в ray |
| HITL «хуже arc-chain» | не трогать merge дуг; только arrangement fallback |

## Компоненты

| Файл | Изменение |
|------|-----------|
| `GeometryUtils/WallContourArrangementCloser.cs` | новый `TryClose` |
| `GeometryUtils.Tests/WallContourArrangementCloserTests.cs` | кейсы ниже |
| `AutoDimensionModule/Services/PerimeterContour.cs` | вызов после Close при `FailureReason` |
| `Docs/AutoDimension.md` | шаг 1c: Close → arrangement fallback |

## Тесты

1. Rectangle без зазоров — Close closed; wire не вызывает TryClose / не подменяет.
2. Четыре оси прямоугольника: у одного угла tip↔tip > ray, но пересечение supporting lines в пределах обоих ray-удлинений (остальные углы сходятся) → TryClose даёт замкнутый цикл ≥ 4 рёбер (модель 5231296).
3. Тот же угол, пересечение за пределами ray-удлинения → `null`.
4. T-стык внутрь длинной стороны — outer walk не включает spur как сторону внешнего кольца.
5. Три не сливаемых collinear-merge хорды «дуги» + две фасадные оси с пересечениями в ray → один outer цикл.

Пороги в тестах — боевые мм через те же футы, что `WallContourRayCloserTests`.

## Риски

- Ложные пересечения почти-параллелей → жёсткий `MinTurnSin`.
- Внутренние циклы / дворы → только outer left-walk; внутренние грани не эмитим.
- Degenerate вершины на tolerance → слияние точек до графа.
- Производительность O(n²) пересечений — ок для n контура периметра (~десятки сегментов).

## Вне scope

- Комнаты / offset / RoomBounding.
- Изменение ray / collinear порогов.
- Same-SourceId arc-chain merge.
- Замена Close целиком.
- Планарный arrangement библиотекой / flood-aware outer.
