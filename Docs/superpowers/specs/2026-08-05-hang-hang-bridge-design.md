# Hang↔hang tip-to-tip bridge

## Цель

На TEST_AR2_M3 замкнуть разрывы вроде `5231296`↔`5375771`, где евклид tip↔tip ≤ `ContourRayMaxExtensionMm`, но line-intersection conjugacy не попадает у висящего tip. Критерий A: чёрный контур; Hang только при зазоре > ray.

## Контекст

После endpoint-band и hang→spur L align (лог 14:48):

- tip-aware diagnose работает (`не торец своей оси` вместо ложного `ValidButUnassigned`);
- `5375771` всё ещё `interior spur hang` → `5375674`;
- `контур не замкнулся`; сторон=14, hang=18;
- у висящего start `5375771` нет line-hit у этого tip (param≈1253 у другого конца); end `5231296` ↔ ось `5375771` на ~1078 мм.

Чистый tip-scoped conjugacy не создаёт угол, которого нет у tip. Выбран **hang↔hang bridge** (подход B).

## Поведение

### BridgeHangTips

Вставка в `Close` после `ConjugateAllPairs`, до `BuildEdges`:

```text
Orient → DropInteriorSpurs → ConjugateAllPairs → BridgeHangTips → BuildEdges → ReclassifyInteriorHangSpurs
```

Вход: сегменты + `startParam`/`endParam` после conjugacy.  
Выход: те же массивы с доп. назначениями для ранее пустых tip.

Пара tip A × tip B (разные индексы сегментов), оба ещё без угла:

1. `|cross(dirA, dirB)| ≥ ContourMinTurnSin`;
2. евклид tipA↔tipB ≤ `maxExtension` (`ContourRayMaxExtensionMm`);
3. среди всех таких пар — жадно ближайшие (по евклиду), каждый tip не более одного bridge.

Назначение:

- точка угла = midpoint(tipA, tipB);
- `param` на каждой оси = проекция midpoint на ось (dot от Start);
- записать в `startParam` или `endParam` соответствующего tip, если `|param − tipParam|` укладывается в смысл tip (для Start: ближе к 0, чем к length; для End — наоборот) **или** просто param = 0 / length при tip-exact (допустимо: param = проекция midpoint; BuildEdges уже удлиняет/обрезает в пределах статистики).

Инвариант: bridge не перезаписывает tip, уже закрытый conjugacy.

После bridge `BuildEdges` / `ReclassifyInteriorHangSpurs` без смены контракта: если оба tip сегмента закрыты — Edge; spur hang только если висящий tip на host и второй tip без L (как сейчас).

### Не меняется

- пороги в `DimensionThresholds`;
- публичная сигнатура `Close`;
- `DropInteriorSpurs`, conjugacy pair logic, tip-aware diagnose;
- flood, room pipeline, планарный граф;
- column past host без tip-to-tip в ray → Dropped.

## Защищённые случаи

| Случай | Ожидание |
|--------|----------|
| Tip-to-tip ~1078 мм, line-hit не у висящих tip | оба tip закрыты bridge, Edge(s), не Hang |
| Tip-to-tip > ray | Hang |
| Прямоугольник 4 оси | без bridge, замкнуто |
| L~1000 conjugacy | без регрессии |
| Hang + L второго tip ~800 | Hang kept (не spur Dropped) |
| Column past host | Dropped |
| Tip-aware diagnose | без регрессии |
| Три хорды одной дуги без tip-to-tip партнёра | Hang / follow-up merge дуг (вне скоупа) |

## Компоненты

| Файл | Изменение |
|------|-----------|
| `GeometryUtils/WallContourRayCloser.cs` | `BridgeHangTips`; вызов из `Close` |
| `GeometryUtils.Tests/WallContourRayCloserTests.cs` | bridge ~1078 мм; >ray; регрессии |
| `Docs/AutoDimension.md` | hang↔hang tip-to-tip ≤ ray после conjugacy |

## Тесты

1. Два незакрытых tip на ~1078 мм, `|sin|` ок, line-intersection не у этих tip → Edges, пустые Hang для этих id.
2. Те же оси, зазор tip-to-tip > ray → Hang.
3. Регрессии: rectangle, L~1000, hang+L~800, column past host, tip-aware diagnose, spur+L kept.

## Критерий успеха (TEST_AR2_M3)

- стык `5231296`↔`5375771` (или эквивалент tip-to-tip ≤ ray) закрыт чёрной стороной / без ложного spur hang из‑за этого разрыва;
- `FailureReason == null` и пустые Hang **или** Hang только при зазоре > ray;
- room debug без регрессий.

## Вне скоупа

- Tip-scoped conjugacy / разрешение конфликтов назначения.
- Поднятие порогов мм.
- Усиление merge дуговых хорд `5375771` (отдельный follow-up, если после bridge останутся лишние hang).
- Планарный граф / Revit UI-тест.
- Hang→hang bridge через третью ось (только прямое tip↔tip).
