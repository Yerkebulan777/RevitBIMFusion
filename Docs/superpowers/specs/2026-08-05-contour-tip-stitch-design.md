# Contour tip-stitch fallback (replace arrangement)

## Цель

После HITL без эффекта от arrangement closer: замкнуть debug-контур жадной сшивкой ближайших торцов (tip↔tip ≤ `ContourRayMaxExtensionMm`) с midpoint в зазоре — модель **5231296** и аналоги. Arrangement fallback удаляется.

## Контекст

- Arrangement (`68228fce`) на TEST_AR2_M3 — «нет результата» (null / reject guard / не закрыл hang).
- Пользователь предложил `ConnectClosestLines`: жадный nearest tip, midpoint, порог разрыва, замыкание last↔first.
- Brainstorming: вместо arrangement; порог = ray 1500 (не 0.5×avg); вход = все merged `sources`; удалить ArrangementCloser; порт в GeometryUtils.

## Поведение

### Пайплайн

```text
raw walls+columns
  → MergeCollinearOverlapping
  → WallContourRayCloser.Close
  → если FailureReason != null
       → WallContourTipStitcher.TryStitch(sources, maxExtension, tolerance)
          успех → Edges, FailureReason null, Hangs []
          провал → оставить Close
  → ToRevitLines
```

Лог Close hangs/dropped **до** попытки stitch (как после фикса arrangement).  
`Dropped` из Close сохранять при успехе stitch (диагностика spur).

### TryStitch

1. Ненулевые отрезки; `remaining` = копия. **Старт только с «чёрной» оси** — `SourceId` из валидных `Edges` Close (не Hang/красные). Если подходящего нет → `null`.
2. Пока `remaining` не пуст: среди оставшихся найти tip (start или end) с мин. евклидом до `currentEnd`.
3. Если `minDist > maxExtension` — **стоп** (не начинать новую цепь с чужой/красной конструкции); остаток игнорируется; попытка `CloseRing` по уже собранной цепи от чёрного старта.
4. Иначе: `mid = (currentEnd + targetTip) / 2`; предыдущее ребро обрезать/переставить к `mid`; новое ребро `mid → otherTip` с `SourceId`/`WallDirection` кандидата (при развороте WallDirection сохранить исходный или согласовать с направлением ребра — как у Close: исходный `WallDirection` сегмента).
5. Если после обхода `sorted.Count > 2` и `lastEnd.DistanceTo(firstStart) ≤ maxExtension` — замкнуть оба конца на общий midpoint.
6. Успех только если образуется **одно** кольцо: после шага 5 `last↔first ≤ tolerance` (или совпадение midpoints) и рёбер ≥ 3. Иначе `null`.
7. Несколько разрывных цепей без единого кольца → `null`.

### Удалить

- `GeometryUtils/WallContourArrangementCloser.cs`
- `GeometryUtils.Tests/WallContourArrangementCloserTests.cs`
- вызов / SourceId-guard arrangement в `PerimeterContour`
- упоминания arrangement fallback в `Docs/AutoDimension.md`, `GeometryUtils/AGENTS.md`
- spec/plan arrangement: пометить superseded или удалить в том же коммите

### Не меняется

- `WallContourRayCloser.Close`, merger, `DimensionThresholds` числа
- flood / rooms

## Защищённые случаи

| Случай | Ожидание |
|--------|----------|
| Прямоугольник 4 оси, точные углы | TryStitch даёт кольцо; wire не нужен если Close уже closed |
| tip↔tip ~1078–1400 ≤ ray | сшивка midpoint, кольцо |
| tip↔tip > ray | null / остаётся Close |
| Close closed | TryStitch не вызывается |

## Компоненты

| Файл | Изменение |
|------|-----------|
| Create: `GeometryUtils/WallContourTipStitcher.cs` | `TryStitch` |
| Create: `GeometryUtils.Tests/WallContourTipStitcherTests.cs` | кейсы выше |
| Modify: `PerimeterContour.cs` | заменить arrangement на tip-stitch |
| Delete: ArrangementCloser + tests | |
| Docs / AGENTS | шаг 1c tip-stitch |

## Риски

- Жадный nearest может перепутать чужой фасад — порог ray ограничивает прыжок.
- Midpoint смещает торцы осей (только debug-линии).
- Старт с `sources[0]` зависит от порядка flood/merge — при нестабильности HITL зафиксировать старт (leftmost tip) отдельным follow-up.

## Вне scope

- Half-edge rewrite arrangement
- Изменение ray мм
- Комнаты
