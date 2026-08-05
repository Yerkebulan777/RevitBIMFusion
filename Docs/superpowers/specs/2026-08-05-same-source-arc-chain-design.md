# Same-SourceId arc chord chain merge

## Цель

На TEST_AR2_M3 убрать тесселяцию дуговой стены `5375771` (много хорд → красная «щётка» Hang) и дать conjugacy / hang↔hang bridge два торца дуги вместо внутренних tip’ов хорд. Критерий A: чёрный контур; Hang только при зазоре > `ContourRayMaxExtensionMm`.

## Контекст

После hang↔hang bridge (`2b9ffffa`) лог DIM 15:27 всё ещё:

- `контур не замкнулся`; сторон=14, висящихДиагностика=18/18;
- три висящих `start` стены `5375771` в разных точках (~152/−4249, ~219/−4462, ~297/−4670);
- `5375771` → `interior spur hang (стена 5375674)`;
- tip `5231296` end ↔ ось `5375771` DistanceToLine ~1078 мм, но tip↔tip до start-хорд дуги ~2300–2600 мм > ray.

Причины:

1. `MergeCollinearOverlapping` бакетит по `GetDirectionKey(WallDirection)` — соседние хорды дуги с малым поворотом попадают в разные bucket’ы и не сливаются.
2. Hang↔hang bridge требует tip↔tip ≤ ray; внутренние tip’ы хорд не являются торцами фасада.
3. `ToRevitHangLines` рисует все source-сегменты с `SourceId` из Hang → одна дуга даёт ~17 красных линий при 1–3 Hang tip.

Выбран подход **pre-pass same-`SourceId` chain** с геометрией **B**: ось самой длинной хорды, проекции всех концов, min/max param (как `EmitLayer` в collinear merge).

Отклонено: ослабить angular bucket для всех стен (риск слить разные фасады); polyline / skip internal tips внутри `Close` (ломает контракт `OrientedSegment`).

## Поведение

### Пайплайн

В `PerimeterContour.MergeContourSegments`:

```text
raw walls+columns
  → MergeCollinearOverlapping (без изменений)
  → MergeSameSourceArcChains   (новый шаг)
  → WallContourRayCloser.Close
```

Arc-chain **после** collinear: сначала сливаются прямые коллинеарные фасады/колонны, затем оставшиеся multi-chord одного `SourceId` (дуги).

### MergeSameSourceArcChains

Вход/выход: `IReadOnlyList<WallContourSourceSegment>`; пороги:

| Параметр | Источник | Роль |
|----------|----------|------|
| tip gap | `ContourCollinearGapMm` | max евклид tip↔tip для связности цепочки |
| max turn sin | `sin(ContourParallelStubMaxDeg)` | max `\|cross(dirA, dirB)\|` между соседними хордами |
| tolerance | как у merger | нулевая длина |

Алгоритм:

1. Сегменты с уникальным `SourceId` или единственным экземпляром — в результат как есть.
2. Для каждого `SourceId` с ≥ 2 сегментами: построить цепочки.
   - Связность: существует пара торцов с евклидом ≤ tip gap **и** `|dirA × dirB|` ≤ max turn sin (почти продолжение дуги, не L-угол).
   - Жадный BFS/union по такой связности → одна или несколько компонент.
3. Компонента из 1 сегмента — без изменений.
4. Компонента из ≥ 2:
   - `canonical` = `WallDirection` самой длинной хорды (нормализовать знак как в merger: первая ненулевая компонента ≥ 0 при необходимости; концы остальных ориентировать к canonical через dot);
   - origin = как в `EmitLayer` (от ориентированного Start длиннейшей);
   - `tMin`/`tMax` = min/max проекций **всех** концов сегментов компоненты на canonical;
   - эмит: один `WallContourSourceSegment(SourceId, origin+canonical*tMin, origin+canonical*tMax, canonical)`.
5. Несколько несвязных компонент одного id → каждая эмитится отдельно (не форсировать одну ось через разрыв).

Инварианты:

- не сливать разные `SourceId`;
- не сливать пару с `|sin|` > stub max (это угол фасада, не хорда дуги);
- пороги мм в `DimensionThresholds` не менять;
- публичная сигнатура `WallContourRayCloser.Close` не менять.

### Не меняется

- `DropInteriorSpurs`, conjugacy, `BridgeHangTips`, `ReclassifyInteriorHangSpurs`;
- flood, rooms, планарный граф;
- `ContourRayMaxExtensionMm` / `ContourCollinearPerpMm` / `ContourMinTurnSin`.

## Защищённые случаи

| Случай | Ожидание |
|--------|----------|
| 3–5 хорд одной дуги, поворот &lt; 10°, tip gap ≤ 1500 | один сегмент, два торца |
| Две стены разных id, почти коллинеарны | не сливаются этим шагом |
| Соседние хорды с `\|sin\|` > stub max | не в одной цепочке |
| Прямой фасад уже слит collinear merge | без изменений (1 сегмент на id) |
| Две несвязные группы одного id | два сегмента |
| Регрессии: rectangle, L~1000, bridge ~1118, spur+L, column past host | как сейчас |

## Компоненты

| Файл | Изменение |
|------|-----------|
| `GeometryUtils/WallContourSegmentMerger.cs` | публичный `MergeSameSourceArcChains` |
| `AutoDimensionModule/Services/PerimeterContour.cs` | вызов после collinear merge |
| `GeometryUtils.Tests/WallContourSegmentMergerTests.cs` | тесты цепочки / отказ; регрессии merger |
| `Docs/AutoDimension.md` | шаг 1c: same-SourceId arc chain после collinear |

## Тесты

1. Три хорды одного `SourceId`, малый поворот, tip-touch → один сегмент; длина ≈ span по оси longest.
2. Два `SourceId`, геометрически tip-touch и малый угол → два сегмента.
3. Два сегмента одного id с поворотом 90° → не сливаются.
4. Регрессии существующих `WallContourSegmentMergerTests` / `WallContourRayCloserTests`.

## Критерий успеха (TEST_AR2_M3)

- нет красной «щётки» хорд `5375771` (один source-сегмент на дугу или HangLines ≪ 18);
- нет `interior spur hang` у фасадной дуги из‑за внутренних tip’ов хорд;
- `FailureReason == null` и пустые Hang **или** Hang только при зазоре > ray;
- room debug без регрессий.

## Вне скоупа

- Поднятие порогов мм / ray.
- Tip↔axis bridge для `5231296` при tip↔tip > ray (отдельный follow-up, если после chain стык останется).
- Настоящая polyline-ось в `Close`.
- Планарный граф / Revit UI-тест.
