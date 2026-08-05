# Замыкание контура: полоса торца + L-сосед spur

## Цель

Полный чёрный замкнутый контур периметра на моделях вроде TEST_AR2_M3: убрать ложные Hang при продлении угла 500–1500 мм и ложные Dropped interior spur, когда свободный торец уже у фасадного L в пределах ray.

## Контекст

Симптом (лог DIM): `контур не замкнулся`, Hang на id вроде `5231296` (~1078 мм), `5375771` (629–656 мм), `5214437` (Δperp ≈ 500 мм); часть фасадных участков уходит в `interior spur` к хостам `5375674/75/66/69/78`.

Причина: `ConjugateAllPairs` допускает пересечение в ±`ContourRayMaxExtensionMm` (1500), но `IsNearEndpoint` вызывается с фиксированным `naturalGap` (500) — угол с продлением &gt; 500 мм отвергается как T. Параллельно `DropInteriorSpurs` ищет L-соседа free tip только в 500 мм и выкидывает фасадные L с большим зазором.

Выбран подход 1 (не поднятие порогов мм, не hang→hang bridge).

## Поведение

### 1. Полоса торца в conjugacy

В `ConjugateAllPairs` для каждой оси полоса торца = `maxExtension` (`ContourRayMaxExtensionMm`).

Угол принимается, если:

```text
IsWithinSegmentBand(onLeft/onRight, …, maxExtension)
&& IsNearEndpoint(onLeft, left.Length, maxExtension)
&& IsNearEndpoint(onRight, right.Length, maxExtension)
&& |sin| ≥ minTurnSin
```

`naturalGap` / `ContourCollinearPerpMm` **не** используются как `endpointTolerance` в conjugacy. Они остаются для: merge Δperp, tip interior / T-stub, статистика natural vs extension, `ReclassifyInteriorHangSpurs` (Δperp ≤ 500).

Инварианты:

- середина длинной стены (L > 2×`maxExtension`) не угол;
- на стенах L ≤ 2×ray отдельной «середины» нет — `IsNearEndpoint` с `extension = ray` покрывает всю ось;
- пороги в `DimensionThresholds` не меняются.

### 2. L-сосед в DropInteriorSpurs

Условие spur без смены смысла:

- хотя бы один торец у **внутренности** чужой непараллельной оси (`IsNearSegmentInterior`, допуск = `naturalGap` = 500 мм);
- и (оба торца T **или** свободный торец без L-соседа).

Изменение: `IsNearOtherEndpoint` для проверки free tip использует **анизотропный** допуск:

- евклид до matched-торца ≤ **`maxExtension`** (1500 мм);
- проекция у matched-торца чужой оси вдоль оси ≤ **`naturalGap`** / `ContourCollinearPerpMm` (500 мм) (`|param|` у Start или `|param − length|` у End).

Так tip-to-tip L в пределах ray не путается с «мимо торца хоста» (колонна past host). В conjugacy `maxExtension` применяется **симметрично** — намеренное расхождение: spur-L ищет соседа широко по расстоянию, но узко вдоль хоста.

Не меняется:

- допуск interior T (`FindInteriorTStub`) — 500 мм;
- `ReclassifyInteriorHangSpurs`: tip у interior / DistanceToLine ≤ 500 → Dropped; если второй торец уже с L — остаётся Hang;
- публичная сигнатура `WallContourRayCloser.Close`.

Порядок в `Close`: Orient → DropInteriorSpurs (с новым L) → ConjugateAllPairs (полоса торца = ray) → BuildEdges → ReclassifyInteriorHangSpurs.

## Защищённые случаи

| Случай | Ожидание |
|--------|----------|
| Прямоугольник 4 оси | замкнутое кольцо, без Hang |
| L с продлением ~1000 мм (&lt; 1500, &gt; 500) | угол в Edges, не Hang |
| T в середину длинной оси | Dropped / не угол |
| Стена ≤ 2×ray + чужая ось в «геометрической середине» | mid = торец в conjugacy; Edge только при втором угле на оси |
| Spur, free tip у L на ~800 мм (perp, param≈0 у matched tip) | Kept, участвует в conjugacy |
| Чистый interior spur (free tip в комнате) | Dropped |
| Периметр: L + T на другом торце | Edges (существующая регрессия) |
| Column spur past host (5214437-тест) | Dropped, не Hang |
| Parallel stub дуги | как сейчас |
| Разрыв фасада &gt; MaxExtension | Hang |

## Компоненты

| Файл | Изменение |
|------|-----------|
| `GeometryUtils/WallContourRayCloser.cs` | полоса торца = ray в conjugacy; L-сосед spur на maxExtension (анизотропно) |
| `GeometryUtils.Tests/WallContourRayCloserTests.cs` | новые кейсы + регрессии |
| `Docs/AutoDimension.md` | критерий торца = `ContourRayMaxExtensionMm`; L-сосед spur = ray (евклид) + `ContourCollinearPerpMm` (вдоль) |

Не меняются: `DimensionThresholds`, `PerimeterContour`, `PerimeterDimensionService`, flood, room pipeline, планарный граф.

## Тесты

1. Прямоугольник 4 оси — замкнут.
2. L с продлением ~1000 мм — угол есть (регрессия разрыва вида `5231296`).
3. T в середину длинной оси — Dropped / не угол.
4. Короткая стена ≤ 2×ray — mid принимается как торец в conjugacy; без второго угла на оси → Hang.
5. Spur + free tip у L на ~800 мм — Kept, не Dropped.
6. Чистый interior spur — Dropped.
7. Существующие: perimeter+T, column spur past host, parallel stub, rectangle+spur.

## Критерий успеха (TEST_AR2_M3)

- `FailureReason == null` и `Hangs` пусты **или** Hang только при зазоре &gt; ray;
- чёрный контур покрывает фасад без красной диагностики разрывов 500–1500 мм;
- room debug без регрессий.

## Вне скоупа

- Hang→hang bridge / второй проход.
- Поднятие `ContourCollinearPerpMm` / `ContourRayMaxExtensionMm`.
- Планарный граф / outer cycle / `SortCurvesContiguous`.
- Автоматизированный Revit UI-тест.
- Итеративный prune + повторный conjugacy.
