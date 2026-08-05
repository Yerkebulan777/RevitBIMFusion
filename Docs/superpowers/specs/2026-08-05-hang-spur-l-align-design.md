# Hang→spur: L второго торца как у DropInteriorSpurs

## Цель

На TEST_AR2_M3 убрать ложные `interior spur hang` у фасадных участков, у которых второй торец уже у L в пределах ray; критерий успеха — A: чёрный контур, Hang только при зазоре > `ContourRayMaxExtensionMm`.

## Контекст

Фикс endpoint-band (`c7042ea2`) уже выровнял conjugacy и **предфильтр** `DropInteriorSpurs` (L free tip: евклид ≤ ray, вдоль ≤ 500). Лог DIM после фикса всё ещё:

- `контур не замкнулся`;
- Hang на `5375771` / `5231296` с `ValidButUnassigned`;
- затем `5375771` → `interior spur hang (стена 5375674)`.

Причина: `ReclassifyInteriorHangSpurs` проверяет «второй торец у L» через `IsNearOtherEndpoint(..., tipTolerance)` — только **500 мм**, без `maxExtension`. Фасад с L на 500–1500 мм проходит предфильтр, но после Hang переклассифицируется в Dropped.

Часть `ValidButUnassigned` — шум: `DiagnoseConjugacyReject` не привязан к висящему tip; валидный угол относится к другому концу той же оси.

Выбран подход 1 (не tip-scoped conjugacy, не итеративный prune).

## Поведение

### 1. L в ReclassifyInteriorHangSpurs

Сигнатура получает `maxExtension`. Условие «оставить Hang» (второй торец уже у фасадного L):

```text
IsNearOtherEndpoint(
  otherTip,
  …,
  tolerance: maxExtension,           // евклид
  alongEndpointTolerance: tipTolerance)  // ContourCollinearPerpMm / naturalGap
```

Как в `DropInteriorSpurs` для free tip. Если L есть → `keptHangs`, не Dropped.

Не меняется:

- критерий «висящий tip на host» (`IsNearSegmentBand` / `DistanceToLine` ≤ `tipTolerance`);
- column past host → Dropped;
- публичная `WallContourRayCloser.Close`;
- пороги в `DimensionThresholds`;
- conjugacy / `TryAssignEndpoint` / `DropInteriorSpurs`.

Порядок в `Close`: Orient → DropInteriorSpurs → ConjugateAllPairs → BuildEdges → ReclassifyInteriorHangSpurs(**с maxExtension**).

### 2. Tip-aware Hang-диагностика

`DiagnoseConjugacyReject(self, other, maxExtension, hangingIsStart)`:

- после прохождения band + endpoint на обеих осях — проверить, что param на self ближе к **висящему** tip (и в его полосе `IsNearEndpoint`), чем к противоположному;
- иначе не `ValidButUnassigned`, а `SelfNotEndpoint` (или эквивалент «угол у другого tip»);
- ближайший сосед по-прежнему `DistanceToLine` от висящего tip.

Лог: меньше ложных «валиден, но не назначен» на tip, для которого пара не кандидат.

## Защищённые случаи

| Случай | Ожидание |
|--------|----------|
| Hang + второй tip у L ~800 мм (perp, param≈0 у matched) | Hang, не `interior spur hang` |
| Чистый spur hang (второй tip в комнате, tip на host ≤500) | Dropped |
| Column spur past host | Dropped (регрессия) |
| Угол валиден у другого tip | не `ValidButUnassigned` на висящем tip |
| Прямоугольник / L~1000 / spur+L kept / T mid / short mid | как сейчас |
| Разрыв фасада > ray | Hang |

## Компоненты

| Файл | Изменение |
|------|-----------|
| `GeometryUtils/WallContourRayCloser.cs` | `maxExtension` в reclassify; анизотропный L; tip-aware diagnose |
| `GeometryUtils.Tests/WallContourRayCloserTests.cs` | новые кейсы + регрессии |
| `Docs/AutoDimension.md` | hang→spur L = ray + 500 вдоль; tip-aware Hang WRN |

Не меняются: `PerimeterContour`, flood, room pipeline, пороги мм, планарный граф.

## Тесты

1. Hang + L на втором tip ~800 мм → Hang, не Dropped spur hang (регрессия `5375771`).
2. Чистый spur hang → Dropped.
3. Tip-aware: валидный угол у другого tip → RejectKind ≠ ValidButUnassigned для висящего.
4. Регрессии: rectangle, L~1000, spur+L~800 kept, column past host, T mid, short mid.

## Критерий успеха (TEST_AR2_M3)

- нет `interior spur hang` у фасада с L второго торца в ray;
- `FailureReason == null` и пустые Hang **или** Hang только при зазоре > ray;
- room debug без регрессий.

## Вне скоупа

- Tip-scoped conjugacy / разрешение конфликтов tip↔tip (подход 2).
- Hang→hang bridge / второй проход conjugacy.
- Поднятие `ContourCollinearPerpMm` / `ContourRayMaxExtensionMm`.
- Планарный граф / outer cycle.
- Автоматизированный Revit UI-тест.
