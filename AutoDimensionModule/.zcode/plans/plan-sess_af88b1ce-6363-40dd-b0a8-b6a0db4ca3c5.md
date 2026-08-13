## Цель
Залогировать, почему отдельные продольные (коллинеарные) линии не слились с соседями и почему короткие (< 300 мм) не дотягиваются в углах. Сейчас merge логирует только сводку `merge: N → M` без причин отказа — невозможно понять, почему конкретная линия осталась одиночкой.

## Изменения

### 1. `RoomLineMerger.cs` — диагностика одиночек после cross-room merge (3.2)

Добавить приватный метод `DiagnoseSingles(IReadOnlyList<RoomLine> allLines, IReadOnlyList<RoomLine> merged, ILogger?)`, вызываемый в `MergeLines` **после** `MergeNearest` (до `ClosePerpendicularCorners`). Логика:
- Найти линии из `allLines`, чьи `Segments` не вошли ни в одну смерженную группу (сравнение по доминирующему `BoundaryElementId` или по попаданию along-интервала). Простой способ: для каждой исходной линии проверить, есть ли в `merged` линия, чей along-интервал покрывает её середину и чьё направление в том же бакете — если нет, она «одиночка».
- Для каждой одиночки найти ближайшего коллинеарного соседа из `allLines` и определить причину:
  - **counter-parallel** — `Perpendicular · Perpendicular <= 0` (встречные нормали);
  - **perp-gap** — `Δperp > FinishBoundaryMergeMm` (300 мм);
  - **along-gap** — зазор вдоль оси `> CollinearGapMm` (1000 мм, с учётом RoomHole ×3);
  - **no-neighbor** — коллинеарного соседа в бакетах k±1 вообще нет.
- Вывод: DBG `merge-singles {Count}: along-gap {A} [{ids}], perp-gap {P} [{ids}], counter {C} [{ids}], no-neighbor {N} [{ids}]` (только непустые категории), через `RoomLineLog.AppendLineIds`. Формат — по образцу `отсев линий` / `room-miss` (сводка + списки id).

### 2. `RoomLineMerger.cs` — диагностика коротких, пропущенных в замыкании угла

В `ClosePerpendicularCorners` собирать id линий, пропущенных по `alongMax[i] - alongMin[i] <= ParallelOffsetFt` (300 мм) — это строки 80 и 87 (внешний и внутренний цикл). Передать `ILogger?` в `ClosePerpendicularCorners` и вывести один DBG на вызов:
`merge-corners-skip {Count} lines <{Mm} mm: [{ids}]`
- `ClosePerpendicularCorners` уже вызывается из `MergeInsideRoom` (3.1, per-room) и `MergeLines` (3.2, cross-room) — лог будет в обоих, но в 3.1 коротких мало. Чтобы не дублировать сигнатуры, добавить `ILogger? logger = null` параметром в конец `ClosePerpendicularCorners`; `MergeInsideRoom` уже имеет доступ к logger через вызывателя? — нет, проверю: `MergeInsideRoom` вызывается из `RoomBoundaryCollector.CollectOneRoom` без logger. Вариант: добавить `ILogger?` в `MergeInsideRoom` тоже, либо логировать skip только в `MergeLines` (3.2). Предпочту второй — меньше правок, глобальная картина та же.

### 3. Сигнатуры
- `ClosePerpendicularCorners(...)` — добавить `ILogger? logger = null` в конец.
- `MergeLines(...)` — уже имеет `ILogger?`, передаст его в `ClosePerpendicularCorners`.
- `MergeInsideRoom(...)` — без изменений (лог short-skip только в 3.2).

### 4. Документация — `Docs/AutoDimension-Rooms.md`
- В §3 (диагностика) добавить строки `merge-singles` и `merge-corners-skip` в таблицу диагностики и grep-руководство.
- В таблицу «Диагностика помещений» добавить строку: «Линия осталась одиночкой / короткая не дотянулась» → `merge-singles`, `merge-corners-skip`.
- Обновить §3.2 описание новым логом.

## Что НЕ меняется
- Логика merge и замыкания — без изменений, только наблюдение.
- Hot-path `MergeNearest` O(n²) — не трогается; диагностика одиночек отдельным проходом O(n·m) после merge.
- Per-room блок `Per-room pipeline` — без изменений.

## Порядок
1. `RoomLineMerger.cs`: добавить `DiagnoseSingles`, short-skip сбор в `ClosePerpendicularCorners`, `ILogger?` параметры.
2. Прогнать `dotnet build -c Debug.R26` + `dotnet test`.
3. `Docs/AutoDimension-Rooms.md`: диагностика + grep.

## Риски
- Диагностика одиночек добавляет один O(n·m) проход (n = одиночки, m = все линии). На модели ~400 сегментов это пренебрежимо; если линия не одиночка — пропускается сразу.
- Логи `merge-singles` / `merge-corners-skip` могут быть длинными (десятки id) — формат с подсчётом по категориям держит их читаемыми; при отсутствии одиночек строка не пишется.