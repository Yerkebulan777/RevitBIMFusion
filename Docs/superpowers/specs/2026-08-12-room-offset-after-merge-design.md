# Offset room-линий после merge

## Цель

Сдвигать итоговые линии границ помещений внутрь **после** жадного merge, а не до него.
Одна смерженная линия получает один отступ по той же таблице `ResolveRoomOffsetMm`, с площадью
наибольшей комнаты среди членов линии.

## Область

Изменяются:

- порядок в `RoomBoundaryCollector.Collect`: build finish → merge → offset → filter;
- `RoomOffsetLineBuilder` — построение finish-линий и отдельный шаг offset после merge;
- `RoomLineMerger` — сравнение по finish-`PerpOffset`, удаление `MergePerpOffset`;
- `RoomLine` — поле `MergePerpOffset` убирается;
- документация: `Docs/AutoDimension-Rooms.md`, `AutoDimensionModule/AGENTS.md`.

Не изменяются:

- геометрические пороги merge (`FinishBoundaryMerge*`);
- двухэтапный greedy merge (внутри комнаты → общий);
- правила веса / `Dominant` / filter 9.3–9.4 / extender 9.5 / отрисовка;
- сама таблица `ResolveRoomOffsetMm` (база 250/500 + поправки площади и длины).

## Пайплайн

```text
6 сбор RoomBoundarySegment
    ↓
build RoomLine на finish (нормаль + оси, PerpOffset без таблицы)
    ↓
9 merge (локальный → общий) по finish-позициям
    ↓
8 offset: PerpOffset += табличный отступ
    ↓
9.3–9.4 RoomBoundaryFilter.Apply
    ↓
9.5 extender → 10 draw
```

В доке шаги 8 и 9 меняются местами по смыслу (merge раньше offset). Filter остаётся после offset:
длина along и sharedSmall от величины сдвига не зависят, контракт downstream не меняется.

## Offset после merge

Для каждой итоговой `RoomLine`:

| Вход таблицы | Значение |
|--------------|----------|
| площадь | `max(Room.Area)` среди `line.Rooms` (не `Dominant`) |
| длина | `AlongMax − AlongMin` (длина группы) |
| нормаль | `Perpendicular` линии (inward, уже зафиксирован при build) |

`PerpOffset_draw = PerpOffset_finish + MmToFoot(ResolveRoomOffsetMm(...))`.

Одна комната на линии → max = она же. Несколько комнат → отступ как у самой большой.

## Структура кода

1. **`RoomOffsetLineBuilder.Build`** — finish-`RoomLine`: `ResolveRoomSideNormal`, канон
   `Direction`/`Perpendicular`, `PerpOffset = mid · perp` без добавления табличного отступа.
2. **`RoomOffsetLineBuilder.ApplyOffset`** (или эквивалент) — после merge проходит список линий и
   сдвигает `PerpOffset` по таблице выше. `ResolveOffsetPerpCoord` упрощается под этот шаг
   (отступ от уже известной finish-позиции, без пересчёта mid доминантного сегмента).
3. **`RoomLineMerger`** — предикаты и двухэтапный алгоритм без изменений по смыслу; сравнивается
   finish-`PerpOffset`. `MergePerpOffset` / `ResolveMergePerpOffset` удаляются. При pair-merge
   `PerpOffset` группы — взвешенный по длине материал finish-позиций (как сейчас для draw).
   Публичный метод можно переименовать в `MergeLines` или оставить `MergeOffsetLines` с правкой
   комментариев/доков.
4. **`RoomBoundaryCollector.Collect`** — `Build` → `Merge*` → `ApplyOffset` → `Filter.Apply`.
5. **`RoomLine`** — убрать `MergePerpOffset`; конструктор больше не дублирует его из `perpOffset`.

## Инварианты

- До и внутри merge ничего не отсеивается (мосты сохраняются).
- Встречные стороны shared-стен не сливаются (`Perpendicular · Perpendicular > 0`).
- После merge у линии один `PerpOffset` (ровная линия), без «пилы» из разных отступов сегментов.
- `Dominant` по-прежнему самый длинный сегмент (вес/sharedSmall); для площади offset он не используется.
- 9.5 / HSV / filter — тот же контракт `RoomLine`.

## Риски

- Merge на finish может склеить больше пар, чем раньше (разные табличные отступы больше не разводят
  Δperp). Обычно желательно; лишние склейки лечить порогами, не откатом порядка.
- Визуально линии у малых комнат в составе большой группы сдвинутся как у большой — осознанное
  решение (площадь = max).

## Проверка

- Сборка `Debug.R23`.
- Floor Plan: после merge линии ровные; малая+большая вдоль одной стены — отступ как у большой;
  shared-стены без двойников после filter.
