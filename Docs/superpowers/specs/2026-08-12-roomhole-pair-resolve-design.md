# RoomHole: merge gap×3 + пары → удлинение → немедленный отсев

## Цель

Для граней шахт/колонн (`BoundaryWeight.RoomHole`) на плане не оставлять две
противоположные стороны одной дыры. Короткую (победитель до удлинения) при необходимости
дотянуть до Grid или толстой видимой стены; длинную/проигравшую сторону отсеять сразу после
выбора, до общего фильтра 9.3–9.4a. Дополнительно — дать hole-линиям шанс вмержиться в
ближайший коллинеарный ряд на шаге 8 с along-gap `CollinearGapMm × 3`.

## Область

Изменяются:

- `RoomLineMerger` — для пар с участием `RoomHole` along-gap = `CollinearGapMm × 3`;
- новый `RoomHolePairResolver` — шаг **9.2**: пары → победитель → удлинение → drop loser;
- `RoomBoundaryCollector.Collect` — вызов resolver после `ApplyOffset`, до `RoomBoundaryFilter`;
- `DimensionThresholds` — константы hole (factor, pair perp, extend max, grid flush);
- документация: `Docs/AutoDimension-Rooms.md`, `AutoDimensionModule/AGENTS.md`
  (исключение: Grid участвуют только в 9.2 для победителей hole-пар).

Не изменяются по смыслу:

- Build (8.0), таблица offset (9.1), `RoomBoundaryFilter` (9.3–9.4a), `RoomLineWallExtender` (9.5);
- вес `Auxiliary` / внешний контур — только `RoomHole`;
- модель `RoomLine` (без новых полей);
- правило min-веса группы после merge (hole в стене → группа `RoomHole`).

## Пайплайн

```text
8.0 Build finish
    ↓
8.1–8.2 MergeNearest  (hole: along-gap ×3; Δperp 300; сонаправленные перпендикуляры)
    ↓
9.1 ApplyOffset
    ↓
9.2 RoomHolePairResolver   ← NEW: пары → победитель → удлинить только его → drop loser сразу
    ↓
9.3 длина по весу → 9.4 sharedSmall → 9.4a вложенные встречные
    ↓
9.5 extender → 10 draw
```

Одиночный `RoomHole` без пары: только шанс смержиться в шаге 8; к Grid/стене в 9.2 не тянем.

## 8 — hole along-gap в merge

В допуске пары `MergeNearest` / enqueue:

| Условие | Along-gap max |
|---------|---------------|
| ни одна линия не `RoomHole` | `CollinearGapMm` (1000 мм) |
| `left.Weight == RoomHole` **или** `right.Weight == RoomHole` | `CollinearGapMm × RoomHoleMergeGapFactor` (1000×3 = **3000 мм**) |

Без изменений для hole-пар: Δperp ≤ `FinishBoundaryMergeMm` (300), параллель `sin 3°`,
**сонаправленность** перпендикуляров (`· > 0`). Встречные hole↔hole в merge не сливаются —
их разбирает 9.2.

## 9.2 — пары и победитель

**Кандидат в пару** — две линии после offset, обе `Weight == RoomHole`, и все пункты истинны:

1. есть общий `BoundaryElementId` в `Segments` (не `InvalidElementId`);
2. встречные inward-нормали: `Perpendicular · Perpendicular < 0`;
3. параллель осей — `SegmentMergePredicate.AreParallel`, допуск `sin 3°` (как merge);
4. **и** одно из:
   - `Dominant.Room.Id` совпадает, **или**
   - `|Δperp| ≤ RoomHolePairMaxPerpMm` (**1500 мм**) после `ProjectInto` в базис более длинной
     (целые мм через `FootToWholeMm`).

**Жадность пар:** пока есть непокрытые кандидаты — пара с мин. `|Δperp|`, затем мин. разницей
длин (целые мм), затем стабильный tie-break по id. Каждая линия входит **не больше чем в одну**
пару. При 3+ hole с одним ElementId остаток без пары не удлиняется и не отсекается в 9.2.

**Победитель (до удлинения):**

1. короче по `AlongMax − AlongMin` (целые мм);
2. длины равны → ближе к ближайшей цели Grid **или** стене (мин. досягаемость любого конца;
   **без** порога 3000 — только сравнение расстояний);
3. всё ещё ничья → меньший стабильный ключ (`Dominant.BoundaryElementId` / `UniqueId` комнаты).

Loser **сразу** удаляется из списка. Удлиняется **только** победитель. Длину после удлинения с
loser’ом **не** пересравниваем: победитель всегда остаётся.

## 9.2 — удлинение победителя

Меняются только `AlongMin` / `AlongMax` (концы независимо). Нужен активный `View`.

**Цели:**

| Цель | Источник | Условия |
|------|----------|---------|
| Grid | `OST_Grids` на активном виде | прямая ось; дуга — skip; hit луча вдоль линии по оси |
| Стена | стены на активном виде | прямая `LocationCurve`; не витраж; **видима** (`IsElementVisibleInView`); толщина **≥** `RoomBoundingWallOnMinWidthMm` (**100 мм**); цель = ближняя грань (ось − halfWidth), как 9.5 |

**На конец:**

1. если до ближайшего Grid `dist ≤ RoomHoleGridFlushMm` (**500 мм**) → тянем **только к Grid**
   (стену для этого конца не рассматриваем);
2. иначе среди Grid и стен с `dist ≤ RoomHoleExtendMaxMm` (**3000 мм**) берём ближайшую;
   если ближайший Grid дальше ближайшей стены → стена (и наоборот).

Нет цели в пороге → конец не двигаем. Нет Grid/стены в 3000 для обоих концов → победитель без
удлинения, loser всё равно уже drop.

9.5 после фильтра может ещё дотянуть победителя своей политикой — допустимо.

## Константы (`DimensionThresholds`)

| Константа | Значение | Назначение |
|-----------|----------|------------|
| `RoomHoleMergeGapFactor` | 3 | множитель `CollinearGapMm` для пар с `RoomHole` в merge |
| `RoomHolePairMaxPerpMm` | 1500 | max `\|Δperp\|` для пары без общей комнаты |
| `RoomHoleExtendMaxMm` | 3000 | max досягаемость конца до Grid/стены |
| `RoomHoleGridFlushMm` | 500 | «вплотную к оси» → только Grid на этот конец |
| (reuse) `RoomBoundingWallOnMinWidthMm` | 100 | мин. толщина стены-цели |

## Структура кода

1. **`RoomLineMerger`** — при расчёте along-gap threshold: если вес любой стороны `RoomHole` →
   gap × factor; иначе как сейчас.
2. **`RoomHolePairResolver.Apply(lines, view, logger)`** — новый static-сервис в
   `AutoDimensionModule/Services/`; сбор целей Grid/стен один раз на вызов; пары → winner →
   extend → список без loser’ов.
3. **`RoomBoundaryCollector.Collect`** — `ApplyOffset` → `RoomHolePairResolver.Apply` →
   `RoomBoundaryFilter.Apply`.
4. Лог DBG: `room-hole: пар {P}, удлинено концов {H}, отсеяно {Dropped}`.

Переиспользовать: `SegmentMergePredicate.AreParallel` / `ProjectInto`, `PlanarMath.RayHitDistance`,
паттерн сбора стен из `RoomLineWallExtender` (+ видимость + толщина ≥ 100).

## Инварианты

- Отсев loser’а hole-пары — только в 9.2, сразу после выбора победителя; Filter hole-пары не знает.
- Победитель фиксируется **до** удлинения; удлинение не может «перевернуть» решение.
- Grid в комнатном конвейере — **только** 9.2 для победителей пар; периметр и остальной room-flow
  без Grid.
- Встречные hole в merge не сливаются (нужна сонаправленность перпендикуляров).

## Вне scope

- `Auxiliary` / «Колонны монолитные» на внешнем контуре;
- дуговые Grid и стены;
- смена политики min-веса группы после hole→wall merge;
- юнит-тесты без Revit (опционально позже — чистая геометрия пар).

## Документация (тот же коммит реализации)

- `Docs/AutoDimension-Rooms.md` — шаг 9.2, константы, исключение про Grid, карта шагов;
- `AutoDimensionModule/AGENTS.md` — строка про `RoomHolePairResolver`;
- история порогов — дата 2026-08-12.
