# ParallelLineMerger → GeometryUtils — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use `superpowers:subagent-driven-development` (recommended) or `superpowers:executing-plans` to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

> Spec: [`../specs/2026-08-11-parallel-line-merger-geometryutils-design.md`](../specs/2026-08-11-parallel-line-merger-geometryutils-design.md)

**Goal:** Перенести `ParallelLineMerger`/`MergedLine` в `GeometryUtils`, сделать `RoomLine` одним слоем геометрии (`MergedLine<RoomPayload>`-shape), убрать wrap и дубли имён — ради читаемости, без смены поведения merge.

**Architecture:** Чистый merge на `TopologyPoint` в `GeometryUtils`; AutoDimension держит `RoomPayload` + тонкие XYZ↔TopologyPoint хелперы; RevitUtils — только `[Obsolete]` shim (frozen zone).

**Tech Stack:** C# / GeometryUtils (netstandard2.0) / AutoDimensionModule / RevitUtils / xunit (опциональные тесты GeometryUtils через `AutoDimensionModule.Tests`)

## Global Constraints

- Поведение merge (fix-point, две формулы perp, пороги мм) — без изменений.
- `RevitUtils` файлы не удалять — только Obsolete + forward.
- Имена осей в AutoDimension: `Perpendicular`, `PerpOffset` (не `InwardNormal` / `MergedPerpOffset`).
- Пороги в `GeometryUtils.ParallelLineMerger.Merge` — в единицах координат (футы); мм→фут у caller.
- STYLEGUIDE: один `Merge` с полным набором порогов (без «удобной» перегрузки только из двух мм-порогов) в новом API; shim может сохранить старые mm-сигнатуры.
- Коммиты — только по явной просьбе пользователя (не коммитить в конце задачи без запроса).

## File map

| File | Role |
|------|------|
| Create `GeometryUtils/MergedLine.cs` | `MergedLine<T>` на `TopologyPoint` |
| Create `GeometryUtils/ParallelLineMerger.cs` | `CreateSegment` + `Merge` (логика из RevitUtils) |
| Modify `GeometryUtils/AGENTS.md` | структура + dependents |
| Modify `RevitUtils/Models/MergedLine.cs` | Obsolete + map to GeometryUtils |
| Modify `RevitUtils/Helpers/ParallelLineMerger.cs` | Obsolete + forward |
| Modify `RevitUtils/AGENTS.md` | Obsolete note |
| Modify `AutoDimensionModule/Models/DimensionModels.cs` | `RoomPayload`, `RoomLine`, один сегментный тип |
| Modify `AutoDimensionModule/Services/RoomOffsetLineBuilder.cs` | CreateSegment + явный табличный PerpOffset |
| Modify `AutoDimensionModule/Services/RoomLineMerger.cs` | Merge без wrap, футы |
| Modify `RoomBoundaryCollector/Filter/Extender/DimensionService` | новые имена полей / тип сегмента |
| Modify docs Rooms + module AGENTS | контракт |
| Optional: `AutoDimensionModule.Tests/ParallelLineMergerTests.cs` | чистый Merge |

---

### Task 1: GeometryUtils — `MergedLine` + `ParallelLineMerger`

**Files:**
- Create: `GeometryUtils/MergedLine.cs`
- Create: `GeometryUtils/ParallelLineMerger.cs`
- Modify: `GeometryUtils/AGENTS.md`
- Modify: `GeometryUtils/SegmentMergePredicate.cs` (комментарий: merger теперь в GeometryUtils)
- Test (optional): `AutoDimensionModule.Tests/ParallelLineMergerTests.cs` + ProjectReference на GeometryUtils

**Interfaces:**
- Produces:
  - `MergedLine<T>(TopologyPoint Direction, TopologyPoint Perpendicular, double AlongMin, double AlongMax, double PerpOffset, IReadOnlyList<T> Payloads)`
  - `ParallelLineMerger.CreateSegment<T>(TopologyPoint start, TopologyPoint end, TopologyPoint perpendicularHint, T payload) → MergedLine<T>`
  - `ParallelLineMerger.Merge<T>(IReadOnlyList<MergedLine<T>> segments, double parallelOffset, double overlapParallelOffset, double collinearGap) → List<MergedLine<T>>`  
    (пороги уже в единицах координат; без mm)

- [ ] **Step 1: Добавить `MergedLine.cs`**

```csharp
namespace GeometryUtils;

/// <summary>Линия в канонической системе (Direction × Perpendicular) для ParallelLineMerger.</summary>
public sealed record MergedLine<T>(
    TopologyPoint Direction,
    TopologyPoint Perpendicular,
    double AlongMin,
    double AlongMax,
    double PerpOffset,
    IReadOnlyList<T> Payloads);
```

- [ ] **Step 2: Перенести логику `ParallelLineMerger` на TopologyPoint**

Скопировать алгоритм из `RevitUtils/Helpers/ParallelLineMerger.cs` с заменами:

- `XYZ` → `TopologyPoint`; `DotProduct` → `Dot`; `Negate()` уже есть.
- `CanonicalGridDirection`: локальный private static на `TopologyPoint` (та же формула, что `VectorHelper.CanonicalGridDirection` — нормализация XY, flip если X&lt;0 или X≈0 и Y&lt;0).
- `CreateSegment(start, end, hint, payload)` — без Revit `Line`; zero-length → `ArgumentException`.
- `Merge` — **одна** сигнатура с тремя порогами в единицах координат; **без** `UnitManager`.
- Убрать `ToTopologyPoint(XYZ)` — оси уже TopologyPoint.
- `SegmentAxes` / union-find / `CanMerge` / `BuildMergedLine` / `ProjectInto` — как сейчас, через `SegmentMergePredicate`.

- [ ] **Step 3: Обновить `GeometryUtils/AGENTS.md`**

В таблицу Structure добавить `MergedLine.cs`, `ParallelLineMerger.cs`. В Dependents / SegmentMergePredicate — убрать «ParallelLineMerger (RevitUtils)», указать GeometryUtils. RevitUtils shim упомянуть одной строкой.

- [ ] **Step 4 (optional): unit-тест Merge**

В `AutoDimensionModule.Tests.csproj` добавить `<ProjectReference Include="..\GeometryUtils\GeometryUtils.csproj" />`.

Тест: два коллинеарных сегмента с зазором меньше threshold → одна группа; противонаправленный Perpendicular → не сливаются.

```csharp
[Fact]
public void Merge_collinear_same_perp_joins()
{
    var dir = new TopologyPoint(1, 0);
    var perp = new TopologyPoint(0, 1);
    var a = new MergedLine<int>(dir, perp, 0, 1, 0, [1]);
    var b = new MergedLine<int>(dir, perp, 1.1, 2, 0, [2]); // gap 0.1
    var merged = ParallelLineMerger.Merge([a, b], parallelOffset: 0.5, overlapParallelOffset: 0.5, collinearGap: 0.2);
    Assert.Single(merged);
    Assert.Equal(new[] { 1, 2 }, merged[0].Payloads);
}
```

Run: `dotnet test AutoDimensionModule.Tests -c Debug.R23`  
Expected: PASS (если Step 4 включён).

- [ ] **Step 5: Сборка GeometryUtils**

Run: `dotnet build GeometryUtils -c Debug.R23`  
Expected: 0 errors.

---

### Task 2: RevitUtils Obsolete shim

**Files:**
- Modify: `RevitUtils/Models/MergedLine.cs`
- Modify: `RevitUtils/Helpers/ParallelLineMerger.cs`
- Modify: `RevitUtils/AGENTS.md`

**Interfaces:**
- Consumes: GeometryUtils `MergedLine<T>`, `ParallelLineMerger`
- Produces: прежние public API с `[Obsolete]`, мм-пороги как раньше

- [ ] **Step 1: Shim `MergedLine`**

Оставить record с XYZ, пометить `[Obsolete("Use GeometryUtils.MergedLine<T>")`]`. Не удалять. Тело может остаться самостоятельным (типы XYZ ≠ TopologyPoint) — AutoDimension больше не использует этот тип. Альтернатива: оставить как есть + Obsolete без делегирования (нет safe implicit convert для generic payload). **Предпочтение:** Obsolete на типе, без breaking delete.

- [ ] **Step 2: Shim `ParallelLineMerger`**

`[Obsolete("Use GeometryUtils.ParallelLineMerger")]` на классе/методах.

Реализация `Merge` (mm-сигнатуры): конвертировать сегменты XYZ→TopologyPoint, вызвать `GeometryUtils.ParallelLineMerger.Merge` с `UnitManager.MmToFoot`, сконвертировать результат обратно.

`CreateSegment(Line, XYZ, T)`: start/end из Line → TopologyPoint, вызов GeometryUtils, обратно в RevitUtils.MergedLine с XYZ.

Хелперы конверсии в том же файле (private static).

- [ ] **Step 3: `RevitUtils/AGENTS.md`**

В таблице Geometry: `ParallelLineMerger` → Obsolete forward to GeometryUtils. Блок про ортонормированную пару обновить (ссылка на GeometryUtils).

- [ ] **Step 4: Сборка RevitUtils**

Run: `dotnet build RevitUtils -c Debug.R23`  
Expected: 0 errors (warnings CS0618 допустимы только если сам shim ещё кого-то внутри зовёт — лучше не вызывать Obsolete изнутри).

---

### Task 3: Модели AutoDimension — `RoomPayload` + единый сегмент + `RoomLine`

**Files:**
- Modify: `AutoDimensionModule/Models/DimensionModels.cs`
- Modify: все usages `BoundarySegmentRef` / `InwardNormal` / `MergedPerpOffset` (collector, filter, extender, dimension service, merger, builder)

**Interfaces:**
- Produces:

```csharp
internal sealed record RoomBoundarySegment(
    Room Room,
    ElementId BoundaryElementId,
    BoundaryWeight Weight,
    Line Segment);

internal sealed record RoomPayload(
    double OffsetMm,
    BoundaryWeight Weight,
    IReadOnlyList<RoomBoundarySegment> Segments,
    IReadOnlyList<Room> Rooms,
    RoomBoundarySegment Dominant);

/// <summary>Офсетнутая room-линия = MergedLine-shape; Payloads — грани/группы.</summary>
internal sealed record RoomLine(
    TopologyPoint Direction,
    TopologyPoint Perpendicular,
    double AlongMin,
    double AlongMax,
    double PerpOffset,
    IReadOnlyList<RoomPayload> Payloads)
{
    public BoundaryWeight Weight => Payloads.Min(static p => p.Weight);
    public double OffsetMm => DominantPayload.OffsetMm;
    public IReadOnlyList<RoomBoundarySegment> Segments =>
        Payloads.SelectMany(static p => p.Segments).ToList();
    public IReadOnlyList<Room> Rooms => DominantPayload.Rooms; // после Build — агрегированный список в payload
    public RoomBoundarySegment Dominant => DominantPayload.Dominant;

    private RoomPayload DominantPayload =>
        Payloads.Count == 1
            ? Payloads[0]
            : Payloads.OrderByDescending(static p => p.Dominant.Segment.Length).First();
}
```

Удалить `BoundarySegmentRef`. На этапе builder/merger финальный `BuildRoomLine` кладёт **один** агрегированный `RoomPayload` (тогда `Rooms`/`Weight`/`Dominant` читаются прямо из него; Min по Payloads — для промежуточных групп до агрегации).

Удобный конвертер (в том же файле или рядом):

```csharp
internal static MergedLine<RoomPayload> ToMerged(this RoomLine line) =>
    new(line.Direction, line.Perpendicular, line.AlongMin, line.AlongMax, line.PerpOffset, line.Payloads);

internal static RoomLine ToRoomLine(this MergedLine<RoomPayload> line) =>
    new(line.Direction, line.Perpendicular, line.AlongMin, line.AlongMax, line.PerpOffset, line.Payloads);
```

Если покажется шумнее, чем польза — `RoomLine` **есть** `MergedLine<RoomPayload>` на уровне полей и merger принимает `List<RoomLine>` через `.Select(ToMerged)` **только внутри** MergeOffsetLines одним локальным хелпером; цель — не wrap геометрии второй раз. Идеал: merger работает с `List<MergedLine<RoomPayload>>`, публичный API сервисов остаётся `List<RoomLine>` где `RoomLine` ≡ тот же shape (ToMerged/ToRoomLine без копирования смысловых полей — просто ctor).

- [ ] **Step 1: Переписать `DimensionModels.cs`**
- [ ] **Step 2: Заменить `BoundarySegmentRef` → `RoomBoundarySegment` по модулю**
- [ ] **Step 3: Заменить `InwardNormal`→`Perpendicular`, `MergedPerpOffset`→`PerpOffset`; XYZ-операции на Direction/Perpendicular → через `ToXyz` где нужен Revit API**

`RoomLineWallExtender`: origin через TopologyPoint; `CanonicalLineBuilder` — `ToXyz(line.Direction)`, `ToXyz(line.Perpendicular)`.

Общий хелпер (один маленький static class, не god-object):

```csharp
// AutoDimensionModule/Services/TopologyXyz.cs (или private в builders)
internal static class TopologyXyz
{
    public static TopologyPoint ToTopologyPoint(XYZ v) => new(v.X, v.Y);
    public static XYZ ToXyz(TopologyPoint p, double z = 0) => new(p.X, p.Y, z);
}
```

`RoomLineWallExtender.ToTopologyPoint` — удалить, использовать общий.

- [ ] **Step 4: Сборка модуля (ожидаемы ошибки в builder/merger — чинятся в Task 4–5)**

Частично: довести до compile-ready вместе с Task 4–5.

---

### Task 4: `RoomOffsetLineBuilder` — явный табличный offset

**Files:**
- Modify: `AutoDimensionModule/Services/RoomOffsetLineBuilder.cs`

**Interfaces:**
- Consumes: `GeometryUtils.ParallelLineMerger.CreateSegment`, `TopologyXyz`
- Produces: `List<RoomLine>` без мёртвого mid·perp

- [ ] **Step 1: Переписать `TryBuildOffsetLine`**

```csharp
TopologyPoint start = TopologyXyz.ToTopologyPoint(finish.GetEndPoint(0));
TopologyPoint end = TopologyXyz.ToTopologyPoint(finish.GetEndPoint(1));
TopologyPoint hint = TopologyXyz.ToTopologyPoint(roomSideNormal);

var payload = new RoomPayload(
    OffsetMm: 0, // временно; сразу ниже
    Weight: boundary.Weight,
    Segments: [boundary],
    Rooms: [boundary.Room],
    Dominant: boundary);

MergedLine<RoomPayload> canonical = ParallelLineMerger.CreateSegment(start, end, hint, payload);

(double perpOffset, double offsetMm) = ResolveOffsetPerpCoord(
    finish.Evaluate(0.5, true),
    TopologyXyz.ToXyz(canonical.Perpendicular),
    roomAreaM2,
    faceLengthMm);

// Явная подстановка табличного offset (CreateSegment.PerpOffset = mid·perp не используем).
line = new RoomLine(
    canonical.Direction,
    canonical.Perpendicular,
    canonical.AlongMin,
    canonical.AlongMax,
    perpOffset,
    [payload with { OffsetMm = offsetMm }]);
```

Комментарий WHY у подстановки `perpOffset` — обязателен (spec п.3).

`ResolveOffsetPerpCoord` может остаться на XYZ (уже есть).

- [ ] **Step 2: usings** — `GeometryUtils`; убрать `RevitUtils.Models` если не нужен.

---

### Task 5: `RoomLineMerger` — без wrap, пороги в футах

**Files:**
- Modify: `AutoDimensionModule/Services/RoomLineMerger.cs`

**Interfaces:**
- Consumes: `GeometryUtils.ParallelLineMerger.Merge`, `RoomLine`/`RoomPayload`
- Produces: `List<RoomLine>` (финальная агрегация в один `RoomPayload` на группу)

- [ ] **Step 1: Убрать wrap `MergedLine<RoomLine>`**

```csharp
List<MergedLine<RoomPayload>> groups = ParallelLineMerger.Merge(
    rawLines.Select(static l => l.ToMerged()).ToList(),
    UnitManager.MmToFoot(DimensionThresholds.FinishBoundaryMergeMm),
    UnitManager.MmToFoot(DimensionThresholds.FinishBoundaryMergeOverlapPerpMm),
    UnitManager.MmToFoot(DimensionThresholds.FinishBoundaryMergeGapMm));
```

Пороги футов вынести в локальные переменные один раз до цикла.

- [ ] **Step 2: `CollapseGroup`**

Вход/выход `MergedLine<RoomPayload>`:

- оси/along из group;
- `PerpOffset` = табличный (`ResolveGroupPerpOffset`);
- `Payloads` = `group.Payloads` (уже плоский список граней) — **не** оборачивать группу в payload снова.

- [ ] **Step 3: `BuildRoomLine`**

Агрегировать `Payloads` → один `RoomPayload` (min Weight, flat Segments, dedup Rooms с dominant first, Dominant = longest face по `Dominant.Segment.Length` или along из исходных).

`PerpOffset` финальной линии = `group.PerpOffset` (центроид из Merge).  
`OffsetMm` в payload = табличный (как сейчас).

WHY-комментарий про две формулы — сохранить.

- [ ] **Step 4: `Dominant` / `ResolveGroupPerpOffset`**

Переписать на `RoomPayload` / mid из `dominant.Dominant.Segment`; perpendicular через `TopologyXyz.ToXyz(group.Perpendicular)`.

---

### Task 6: Callers + docs + verify

**Files:**
- Modify: `RoomBoundaryFilter.cs`, `RoomLineWallExtender.cs`, `RoomDimensionService.cs`, `RoomBoundaryCollector.cs` (если типы сегментов)
- Modify: `AutoDimensionModule/AGENTS.md`
- Modify: `Docs/AutoDimension-Rooms.md` (§8.1, §8.3, §9.1, словарь)
- Modify: `Docs/AutoDimension.md` только если упоминает старые имена/пути

- [ ] **Step 1: Filter** — `line.Perpendicular.Dot(...)`; `line.Weight` / `line.Dominant` / `line.Segments` через свойства `RoomLine`.
- [ ] **Step 2: Extender / DimensionService** — `PerpOffset`, `ToXyz` для `CanonicalLineBuilder`.
- [ ] **Step 3: Docs** — GeometryUtils, `RoomPayload`, имена осей, пороги футов на границе Merge, Obsolete RevitUtils.
- [ ] **Step 4: Build**

```powershell
dotnet build -c Debug.R23
```

Expected: 0 errors. CS0618 в AutoDimension на RevitUtils.ParallelLineMerger — **не должно быть** (модуль зовёт GeometryUtils).

- [ ] **Step 5 (если есть Revit):** прогон AutoDimension на модели с длинным рядом; лог `merge (после offset): {Raw} → {Groups} за {Passes}` сопоставить с прежним порядком величин.

---

## Spec coverage checklist

| Spec item | Task |
|-----------|------|
| MergedLine + ParallelLineMerger в GeometryUtils | 1 |
| Пороги Merge в единицах координат | 1, 5 |
| Obsolete shim RevitUtils | 2 |
| RoomLine = один слой / RoomPayload | 3, 5 |
| Имена Perpendicular / PerpOffset | 3, 6 |
| Один сегментный тип | 3 |
| Явная подстановка табличного offset | 4 |
| Docs | 1, 2, 6 |
| Без смены поведения двух формул perp | 5 |
| Rooms остаются | 3, 5 |
| Не удалять RevitUtils файлы | 2 |

## Out of scope (не делать)

- Derived-only `Rooms`, слияние Collapse/Build в один метод
- Удаление RevitUtils файлов
- Периметр / WallContour*
- Изменение порогов/CanMerge
