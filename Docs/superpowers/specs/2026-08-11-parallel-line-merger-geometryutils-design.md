# ParallelLineMerger → GeometryUtils + унификация RoomLine

## Цель

Упростить room-merge для читаемости:

1. Перенести алгоритм merge в `GeometryUtils` (чистая 2D-математика).
2. Убрать двойную упаковку `MergedLine<RoomLine>(geom…, [line])`.
3. Одно каноническое имя осей; меньше почти-дублирующих типов на входе builder.

Приоритет: **читаемость**, не лишние слои абстракции. Поведение merge (жадный fix-point, две формулы perp, пороги) **без изменений**.

## Решения brainstorming

| Вопрос | Выбор |
|--------|-------|
| Куда переносить | **A** — `GeometryUtils` на `TopologyPoint` |
| Унификация типов | **1** — `MergedLine<T>` + доменный `RoomPayload`; `RoomLine` = один слой геометрии |
| RevitUtils | frozen: `[Obsolete]` + forwarding shim, файлы не удалять |
| Имена осей | везде `Perpendicular` / `PerpOffset` (без `InwardNormal` / `MergedPerpOffset`) |
| Scope упрощений | перенос + унификация + п.1–3 ниже |

## Scope упрощений (входит)

1. **Одни имена** — `Perpendicular`, `PerpOffset` во всём AutoDimension room-pipeline.
2. **`RoomBoundarySegment` ≈ `BoundarySegmentRef`** — один тип сегмента (вес на сегменте или только на линии; без двух почти одинаковых records).
3. **`CreateSegment` не считает «мёртвый» PerpOffset** — builder сразу задаёт табличный offset в одном месте (сейчас CreateSegment считает mid·perp, затем значение перезаписывается).

## Вне scope

- П.4–5 из обсуждения (`Rooms` как derived, слияние `CollapseGroup`/`BuildRoomLine`) — можно отдельным PR.
- Изменение порогов / предиката CanMerge / инвариантов жадности.
- Удаление файлов из `RevitUtils`.
- Периметр / `WallContourSegmentMerger`.

## Типы

### GeometryUtils

```text
MergedLine<T>(
  TopologyPoint Direction,
  TopologyPoint Perpendicular,
  double AlongMin, AlongMax, PerpOffset,
  IReadOnlyList<T> Payloads)

ParallelLineMerger
  CreateSegment(start, end, perpHint, payload) → MergedLine<T>
    // оси + Along* + PerpOffset = mid·Perpendicular (канон для generic merge)
  Merge(segments, parallelOffset, overlapParallelOffset, collinearGap)
    // пороги в единицах координат (футы), как WallContourSegmentMerger
```

Room-builder (п.3): после `CreateSegment` **сразу** собирает `RoomLine` с табличным
`PerpOffset`/`OffsetMm` (одна явная подстановка). Не оставлять «посчитали mid·perp и выбросили»
без комментария у места подстановки.

### AutoDimensionModule

```text
RoomPayload(
  double OffsetMm,
  BoundaryWeight Weight,
  IReadOnlyList</* единый сегментный тип */> Segments,
  IReadOnlyList<Room> Rooms,   // оставляем в этом PR (п.4 — отдельный follow-up)
  /* Dominant сегмент */)

RoomLine = MergedLine<RoomPayload>
  // thin record с теми же геометрическими полями + Payloads допустим,
  // если так проще callers; второй слой Direction/Perpendicular — нет
```

Единый сегментный тип (п.2): один record вместо пары `RoomBoundarySegment` /
`BoundarySegmentRef`. Имя — на реализации; критерий: один тип, не два.

### RevitUtils (shim)

- `RevitUtils.Models.MergedLine<T>` / `RevitUtils.Helpers.ParallelLineMerger` —
  `[Obsolete("Use GeometryUtils…")]` + делегирование в GeometryUtils
  (XYZ↔TopologyPoint, мм→фут внутри старой mm-сигнатуры).
- AutoDimension **не** вызывает shim.

## Поток после рефакторинга

```text
RoomOffsetLineBuilder
  hint = ResolveRoomSideNormal(...)
  geom = ParallelLineMerger.CreateSegment(start, end, hint, payload)  // GeometryUtils
  табличный PerpOffset + OffsetMm → одна RoomLine (MergedLine<RoomPayload>)

RoomLineMerger
  groups = Merge(lines, MmToFoot(thresholds)...)   // без wrap
  fix-point: CollapseGroup (табличный PerpOffset между проходами)
  финал: агрегация payload + PerpOffset центроида из Merge (как сейчас)

Filter / Extender / Draw
  Perpendicular, PerpOffset
  XYZ только на границе CanonicalLineBuilder / лучи (ToXyz)
```

Две формулы perp **сохраняются** (поведение):

| Когда | Формула | Зачем |
|-------|---------|--------|
| Между проходами (`CollapseGroup`) | таблица `ResolveRoomOffsetMm` | каскад merge по длине/площади |
| Финальная отрисовка | взвешенный центроид из `Merge` | позиция линии |

В коде — явные имена/комментарий у двух вызовов, без переименования полей record (чтобы не плодить `DrawPerpOffset` vs `MergePerpOffset` в модели).

## Адаптер XYZ

Не отдельный god-class. Две локальные функции (или маленький static helper рядом с builder/draw):

- `ToTopologyPoint(XYZ)` / `ToXyz(TopologyPoint, z = 0)`

Пороги: `UnitManager.MmToFoot` в `RoomLineMerger` перед `Merge`.

## Docs (в том же изменении)

- `GeometryUtils/AGENTS.md` — `ParallelLineMerger`, `MergedLine`; убрать «лежит в RevitUtils».
- `RevitUtils/AGENTS.md` — Obsolete / forwarding.
- `AutoDimensionModule/AGENTS.md`, `Docs/AutoDimension-Rooms.md` (§8.1, §9.1) — `RoomLine`/`RoomPayload`, имена осей, пороги в футах на границе GeometryUtils.

## Проверка

- `dotnet build -c Debug.R23` (минимум).
- Ручная сверка лога `merge (после offset): {Raw} → {Groups} за {Passes}` на модели с длинным рядом граней (каскад offset) — при наличии Revit.

## Риск

LOW–MEDIUM: прямые callers только AutoDimension room-pipeline; поведение merge не меняется; RevitUtils shim снижает риск внешних ссылок.
