# Room-Line Merge Direction Buckets Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Ускорить посев кандидатов merge бакетами по направлению и добавить этап-зависимый третий ключ длины, не ломая жадность по along-gap.

**Architecture:** Чистые хелперы индекса бакета / соседства / `LengthKey` выносятся в `RoomLineMergeOrdering` (без Revit) и линкуются в тесты как `RoomLineExtensionPolicy`. `MergeNearest` получает `preferShort`, сеет пары только по бакетам `k±1` (с wrap) и расширяет ключ `SortedSet` до `(AlongGap, PerpGap, LengthKey, LeftId, RightId)`.

**Tech Stack:** C#; Autodesk Revit API; SortedSet; xUnit; GeometryUtils.TopologyPoint; Debug.R19/R23/R26.

## Global Constraints

- Spec: `Docs/superpowers/specs/2026-08-12-room-line-merge-direction-buckets-design.md`.
- Публичный API `MergeOffsetLines` не менять; двухэтапная схема и пороги 3° / 300 / 500 / 1000 мм сохранить.
- Бакет только сужает перебор; допустимость пары — прежний `TryGetCandidateDistances`.
- `LengthKey` — третий ключ после `AlongGap` и `PerpGap`; критерий пары `min(L1, L2)`.
- Комментарии на русском; `STYLEGUIDE.md`; PolySharp-синтаксис на всех TFM.
- Перед правкой символов — GitNexus `impact`; перед коммитом — `detect_changes`.
- Verify: `dotnet test AutoDimensionModule.Tests -c Debug.R26` и `dotnet build -c Debug.R23` (минимум); полный matrix по запросу.

## File map

| File | Role |
|------|------|
| `AutoDimensionModule/Services/RoomLineMergeOrdering.cs` | Чистые: bucket index, neighbors с wrap, LengthKey |
| `AutoDimensionModule/Services/RoomLineMerger.cs` | Бакеты в `MergeNearest` + `preferShort` на этапах |
| `AutoDimensionModule.Tests/RoomLineMergeOrderingTests.cs` | Unit-тесты хелперов |
| `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj` | Link на `RoomLineMergeOrdering.cs` |
| `Docs/AutoDimension-Rooms.md` | Инвариант жадности + бакеты + LengthKey |
| `AutoDimensionModule/AGENTS.md` | Строка `RoomLineMerger` |

---

### Task 1: Pure ordering helpers + tests

**Files:**

- Create: `AutoDimensionModule/Services/RoomLineMergeOrdering.cs`
- Create: `AutoDimensionModule.Tests/RoomLineMergeOrderingTests.cs`
- Modify: `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj`

**Interfaces:**

- Consumes: `GeometryUtils.TopologyPoint`.
- Produces:
  - `internal static class RoomLineMergeOrdering`
  - `internal const double BucketDegrees = 3.0;`
  - `internal static int BucketCount { get; }` — `180 / BucketDegrees` как int (60)
  - `internal static int DirectionBucketIndex(TopologyPoint direction)`
  - `internal static void NeighborBuckets(int bucket, Span<int> destination)` — пишет ровно 3 индекса: `(bucket-1+n)%n`, `bucket`, `(bucket+1)%n` (для net47 без `Span` — `out int left, out int self, out int right` **или** возвращает `(int, int, int)`; выбрать tuple `(int Prev, int Self, int Next) NeighborBuckets(int bucket)` для всех TFM)
  - `internal static double LengthKey(double minLength, bool preferShort)` — `preferShort ? minLength : -minLength`

- [ ] **Step 1: Write the failing tests**

Create empty stub `AutoDimensionModule/Services/RoomLineMergeOrdering.cs` so the project link resolves:

```csharp
namespace AutoDimensionModule.Services;

internal static class RoomLineMergeOrdering
{
}
```

Add link in `AutoDimensionModule.Tests.csproj` (рядом с ExtensionPolicy):

```xml
<Compile Include="..\AutoDimensionModule\Services\RoomLineMergeOrdering.cs" Link="Services\RoomLineMergeOrdering.cs" />
```

Create `RoomLineMergeOrderingTests.cs`:

```csharp
using AutoDimensionModule.Services;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class RoomLineMergeOrderingTests
{
    [Fact]
    public void DirectionBucketIndexWrapsAxisAcrossZeroAnd180()
    {
        int nearZero = RoomLineMergeOrdering.DirectionBucketIndex(AngleDirection(1.0));
        int near180 = RoomLineMergeOrdering.DirectionBucketIndex(AngleDirection(179.0));
        (int prev, int self, int next) = RoomLineMergeOrdering.NeighborBuckets(nearZero);

        Assert.Contains(near180, new[] { prev, self, next });
    }

    [Fact]
    public void NearVerticalAntiParallelDirectionsShareNeighborBuckets()
    {
        int positive = RoomLineMergeOrdering.DirectionBucketIndex(AngleDirection(89.0));
        int negative = RoomLineMergeOrdering.DirectionBucketIndex(AngleDirection(-89.0));
        (int prev, int self, int next) = RoomLineMergeOrdering.NeighborBuckets(positive);

        Assert.Contains(negative, new[] { prev, self, next });
    }

    [Theory]
    [InlineData(0.0, 2.9)]
    [InlineData(0.0, 3.0)]
    [InlineData(10.0, 12.9)]
    public void DirectionsWithinThreeDegreesShareNeighborBuckets(double degreesA, double degreesB)
    {
        int a = RoomLineMergeOrdering.DirectionBucketIndex(AngleDirection(degreesA));
        int b = RoomLineMergeOrdering.DirectionBucketIndex(AngleDirection(degreesB));
        (int prev, int self, int next) = RoomLineMergeOrdering.NeighborBuckets(a);

        Assert.Contains(b, new[] { prev, self, next });
    }

    [Fact]
    public void LengthKeyPrefersShortWhenRequested()
    {
        Assert.True(RoomLineMergeOrdering.LengthKey(1.0, preferShort: true)
            < RoomLineMergeOrdering.LengthKey(5.0, preferShort: true));
        Assert.True(RoomLineMergeOrdering.LengthKey(5.0, preferShort: false)
            < RoomLineMergeOrdering.LengthKey(1.0, preferShort: false));
    }

    private static TopologyPoint AngleDirection(double degrees)
    {
        double radians = degrees * Math.PI / 180.0;
        return new TopologyPoint(Math.Cos(radians), Math.Sin(radians));
    }
}
```

- [ ] **Step 2: Run tests — expect FAIL (type missing)**

```powershell
dotnet test AutoDimensionModule.Tests\AutoDimensionModule.Tests.csproj -c Debug.R26
```

Expected: compile error — отсутствуют `DirectionBucketIndex` / `NeighborBuckets` / `LengthKey`.

- [ ] **Step 3: Implement `RoomLineMergeOrdering`**

```csharp
using GeometryUtils;

namespace AutoDimensionModule.Services;

internal static class RoomLineMergeOrdering
{
    internal const double BucketDegrees = 3.0;

    internal static int BucketCount { get; } = (int)Math.Round(180.0 / BucketDegrees);

    internal static int DirectionBucketIndex(TopologyPoint direction)
    {
        double degrees = Math.Atan2(direction.Y, direction.X) * (180.0 / Math.PI);
        while (degrees < 0)
        {
            degrees += 180.0;
        }

        while (degrees >= 180.0)
        {
            degrees -= 180.0;
        }

        int index = (int)Math.Floor(degrees / BucketDegrees);
        if (index >= BucketCount)
        {
            index = 0;
        }

        return index;
    }

    internal static (int Prev, int Self, int Next) NeighborBuckets(int bucket)
    {
        int n = BucketCount;
        int self = ((bucket % n) + n) % n;
        return ((self - 1 + n) % n, self, (self + 1) % n);
    }

    internal static double LengthKey(double minLength, bool preferShort) =>
        preferShort ? minLength : -minLength;
}
```

- [ ] **Step 4: Run tests — expect PASS**

```powershell
dotnet test AutoDimensionModule.Tests\AutoDimensionModule.Tests.csproj -c Debug.R26 --filter FullyQualifiedName~RoomLineMergeOrderingTests
```

Expected: all `RoomLineMergeOrderingTests` pass.

- [ ] **Step 5: Commit**

```powershell
git add AutoDimensionModule/Services/RoomLineMergeOrdering.cs AutoDimensionModule.Tests/RoomLineMergeOrderingTests.cs AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj
git commit -m "Add room-line merge direction bucket and length-key helpers."
```

---

### Task 2: Wire buckets and LengthKey into `MergeNearest`

**Files:**

- Modify: `AutoDimensionModule/Services/RoomLineMerger.cs`

**Interfaces:**

- Consumes: `RoomLineMergeOrdering.DirectionBucketIndex`, `NeighborBuckets`, `LengthKey`.
- Produces:
  - `MergeInsideRooms` → `MergeNearest(roomLines, preferShort: true)`
  - общий этап → `MergeNearest(insideRooms, preferShort: false)`
  - `MergeNearest(IReadOnlyList<RoomLine> rawLines, bool preferShort)`
  - очередь: `SortedSet<(double AlongGap, double PerpGap, double LengthKey, int LeftId, int RightId)>`

- [ ] **Step 1: GitNexus impact**

```text
impact({ target: "MergeNearest", file_path: "AutoDimensionModule/Services/RoomLineMerger.cs", direction: "upstream" })
impact({ target: "AddCandidate", file_path: "AutoDimensionModule/Services/RoomLineMerger.cs", direction: "upstream" })
```

Report risk to the user. Proceed if LOW/MEDIUM; stop and warn if HIGH/CRITICAL.

- [ ] **Step 2: Change stage calls**

In `MergeOffsetLines`:

```csharp
List<RoomLine> insideRooms = MergeInsideRooms(rawLines);
List<RoomLine> groups = MergeNearest(insideRooms, preferShort: false);
```

In `MergeInsideRooms`:

```csharp
List<RoomLine> mergedLines = MergeNearest(roomLines, preferShort: true);
```

- [ ] **Step 3: Rewrite `MergeNearest` with buckets**

Keep empty-input early return. Seed:

1. `Dictionary<int, RoomLine> active` — как сейчас.
2. `Dictionary<int, int> bucketById` — id → bucket.
3. `Dictionary<int, HashSet<int>> idsByBucket` — bucket → active ids.
4. Для каждого входного id: `bucket = DirectionBucketIndex(line.Direction)`; положить в оба словаря.
5. Для каждой неупорядоченной пары id, чьи бакеты соседние (включая self): `AddCandidate(...)`.
   Практичный посев без двойного O(n²): для каждого `leftId` взять `NeighborBuckets(bucketById[leftId])` и для каждого id в этих бакетах с `rightId > leftId` вызвать `AddCandidate`.

После успешного merge:

1. Удалить `leftId`/`rightId` из `active`, `bucketById`, `idsByBucket`.
2. Посчитать bucket merged; добавить `mergedId`.
3. Кандидаты только против id из `NeighborBuckets(mergedBucket)`.

Сигнатура `AddCandidate` — добавить `bool preferShort` и писать:

```csharp
double minLen = Math.Min(Length(left), Length(right));
double lengthKey = RoomLineMergeOrdering.LengthKey(minLen, preferShort);
_ = candidates.Add((alongGap, perpGap, lengthKey, Math.Min(leftId, rightId), Math.Max(leftId, rightId)));
```

Тип `SortedSet` и `candidates.Min` обновить под 5-кортеж. Логика `TryGetCandidateDistances` / `MergePair` / `ResolveMergePerpOffset` без изменений.

Вспомогательные методы работы с бакетами держать приватными в `RoomLineMerger` (AddToBucket / RemoveFromBucket), без новых публичных типов.

- [ ] **Step 4: Build Debug.R23**

```powershell
dotnet build AutoDimensionModule\AutoDimensionModule.csproj -c Debug.R23
```

Expected: 0 errors.

- [ ] **Step 5: Commit**

```powershell
git add AutoDimensionModule/Services/RoomLineMerger.cs
git commit -m "Prefer short then long merges via direction-bucketed candidates."
```

---

### Task 3: Docs + verification

**Files:**

- Modify: `Docs/AutoDimension-Rooms.md` (блок «Правило жадности» / §9.1 про `SortedSet`)
- Modify: `AutoDimensionModule/AGENTS.md` (строка `RoomLineMerger`)

**Interfaces:**

- Consumes: поведение Task 2.
- Produces: документация, синхронная с кодом (DocsLogConsistency не ломается — формат-строка лога не меняется).

- [ ] **Step 1: Update `Docs/AutoDimension-Rooms.md`**

В инварианте жадности заменить порядок ключей на:

```text
along-gap → Δperp → LengthKey → id
```

Явно: этап 9.1 `preferShort` (`LengthKey = +min(L)`), этап 9.2 `preferLong` (`LengthKey = -min(L)`). Добавить абзац: посев кандидатов только по бакетам направления шага 3° с соседством `k±1` и круговым wrap; допустимость пары по-прежнему через `SegmentMergePredicate`.

В описании `SortedSet` заменить 4-кортеж на 5-кортеж.

- [ ] **Step 2: Update `AutoDimensionModule/AGENTS.md`**

В роли `RoomLineMerger` дописать: бакеты 3°; очередь `along-gap → Δperp → LengthKey → id`; внутри комнат `preferShort`, общий этап — длинные раньше.

- [ ] **Step 3: Run tests + DocsLogConsistency**

```powershell
dotnet test AutoDimensionModule.Tests\AutoDimensionModule.Tests.csproj -c Debug.R26
```

Expected: all pass, including `DocsLogConsistencyTests`.

- [ ] **Step 4: GitNexus detect_changes + commit**

```text
detect_changes({ scope: "compare", base_ref: "master" })
```

Убедиться, что затронуты только merge/docs/tests ожидания. Затем:

```powershell
git add Docs/AutoDimension-Rooms.md AutoDimensionModule/AGENTS.md
git commit -m "Document direction-bucketed room-line merge ordering."
```

- [ ] **Step 5: Manual Revit smoke (исполнитель)**

На Floor Plan с несколькими комнатами: Auto Dimension → сравнить room debug lines с предыдущим прогоном; в `Logs/DIM/...` строка `merge по помещениям и общий:` без изменения формата; нет массовых «осиротевших» коротких фрагментов внутри комнаты.

---

## Spec coverage checklist

| Spec requirement | Task |
|------------------|------|
| Бакеты atan2 / 3° / k±1 / wrap | 1 + 2 |
| SortedSet + LengthKey ±min(L) | 2 |
| preferShort в 9.1, preferLong в 9.2 | 2 |
| Предикаты/пороги/MergePair без изменений | 2 (не трогать) |
| Публичный API без изменений | 2 |
| Доки Rooms + AGENTS | 3 |
| Тесты хелперов (не полный RoomLine merge) | 1 |
| Ручной smoke | 3 Step 5 |
