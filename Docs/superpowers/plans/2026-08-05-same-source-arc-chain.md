# Same-SourceId Arc Chord Chain Merge Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Склеить тесселяцию дуговой стены (несколько хорд с одним `SourceId`) в один осевой сегмент до `WallContourRayCloser.Close`, чтобы на TEST_AR2_M3 убрать красную «щётку» `5375771` и дать conjugacy/bridge два торца дуги.

**Architecture:** После `MergeCollinearOverlapping` — новый `MergeSameSourceArcChains`: union-компоненты по tip↔tip ≤ gap и `|dir×dir|` ≤ sin(10°); эмит как `EmitLayer` (ось longest, min/max param). Вызов только из `PerimeterContour.MergeContourSegments`.

**Tech Stack:** C# + PolySharp, `GeometryUtils` (без Revit API), xUnit в `GeometryUtils.Tests`, пороги из `DimensionThresholds` на стороне AutoDimensionModule (мм→фут уже в `PerimeterContourThresholds`).

**Spec:** [`Docs/superpowers/specs/2026-08-05-same-source-arc-chain-design.md`](../specs/2026-08-05-same-source-arc-chain-design.md)

## Global Constraints

- Не откатывать существующие пользовательские изменения без подтверждения.
- Один синтаксис C# для всех TFM; не переписывать `arr[^1]` / ranges из‑за CS0518 — правь PolySharp в `Directory.Build.targets`.
- Перед правкой символа: `impact({target, direction: "upstream", repo: "RevitBIMFusion"})`; при HIGH/CRITICAL — стоп и предупреждение пользователю (уже: `MergeCollinearOverlapping` HIGH upstream — **не менять** его поведение; только добавить соседний метод + вызов из `PerimeterContour`).
- Перед commit: `detect_changes({scope: "all", repo: "RevitBIMFusion"})`.
- Не менять числа в `DimensionThresholds`; не менять `WallContourRayCloser.Close` / spur / bridge / conjugacy.
- Не поднимать пороги мм / ray.
- Автопроверка: `dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj -c Debug.R23 --filter "FullyQualifiedName~WallContourSegmentMergerTests"`.
- Коммиты только по явному запросу пользователя.

---

## File Structure

- Modify: `GeometryUtils/WallContourSegmentMerger.cs` — публичный `MergeSameSourceArcChains`; переиспользовать `CanonicalDirection` / логику origin из `EmitLayer`.
- Modify: `GeometryUtils.Tests/WallContourSegmentMergerTests.cs` — 3 новых Fact + регрессии существующих.
- Modify: `AutoDimensionModule/Services/PerimeterContour.cs` — вызвать arc-chain после collinear; передать gap / maxTurnSin / tolerance.
- Modify: `Docs/AutoDimension.md` — шаг 1c: same-SourceId arc chain после collinear.

---

### Task 1: Failing tests — same-SourceId chain merges; different id / sharp turn stay separate

**Files:**
- Modify: `GeometryUtils.Tests/WallContourSegmentMergerTests.cs`

**Interfaces:**
- Consumes: существующий `Seg`, константы теста; новый API (ещё не существует — тесты RED):
  `WallContourSegmentMerger.MergeSameSourceArcChains(IReadOnlyList<WallContourSourceSegment> segments, double maxTipGap, double maxTurnSin, double tolerance)`
- Produces: три RED-теста под Task 2.

- [ ] **Step 1: Add constants for arc-chain thresholds**

В класс тестов (рядом с `MaxAxialGap`):

```csharp
// ContourParallelStubMaxDeg = 10° → sin(10°); ContourCollinearGapMm = 1500.
private const double MaxArcTipGap = 1500.0;
private static readonly double MaxArcTurnSin = Math.Sin(10.0 * Math.PI / 180.0);
```

- [ ] **Step 2: Add failing test — three chords same id merge to one**

Геометрия: три почти коллинеарные хорды вдоль +X с малым поворотом (~5°) и tip-touch. Longest — средняя.

```csharp
/// <summary>
/// Три хорды одного SourceId, поворот &lt; 10°, tip-touch → один сегмент (ось longest).
/// </summary>
[Fact]
public void MergeSameSourceArc_ThreeChordsSmallTurn_MergedIntoOne()
{
    // Хорды id=7: (0,0)-(1000,0); (1000,0)-(2500,50); (2500,50)-(3200,80).
    // |sin| между соседями ≪ sin(10°); tip gap = 0.
    List<WallContourSourceSegment> segments =
    [
        Seg(7, 0, 0, 1000, 0, 1, 0),
        Seg(7, 1000, 0, 2500, 50, 1500, 50), // dir не нормализован — Normalize внутри
        Seg(7, 2500, 50, 3200, 80, 700, 30)
    ];

    // Нормализованные направления в Seg: передать уже единичные/достаточные.
    // Практичнее:
    segments =
    [
        Seg(7, 0, 0, 1000, 0, 1, 0),
        Seg(7, 1000, 0, 2500, 43.7, 0.9996, 0.0291), // ~1.67°
        Seg(7, 2500, 43.7, 3200, 80, 0.9987, 0.0517)  // ~3°
    ];

    IReadOnlyList<WallContourSourceSegment> result = WallContourSegmentMerger.MergeSameSourceArcChains(
        segments, MaxArcTipGap, MaxArcTurnSin, Tolerance);

    WallContourSourceSegment merged = Assert.Single(result);
    Assert.Equal(7, merged.SourceId);
    Assert.True((merged.End - merged.Start).Length > 3000, "span должен покрыть всю цепочку");
}
```

Уточнение для инженера: если `Seg` кладёт `WallDirection` как есть — передать **нормализованные** `dx,dy` (как в существующих тестах `1,0`). Для второй/третьей хорды вычислить unit direction от Start→End вручную в литералах (~как выше) или через локальный хелпер в тесте:

```csharp
private static WallContourSourceSegment Chord(long id, double x1, double y1, double x2, double y2)
{
    var start = new TopologyPoint(x1, y1);
    var end = new TopologyPoint(x2, y2);
    TopologyPoint delta = end - start;
    TopologyPoint dir = delta / delta.Length;
    return new WallContourSourceSegment(id, start, end, dir);
}
```

Предпочтительный вид теста с `Chord`:

```csharp
[Fact]
public void MergeSameSourceArc_ThreeChordsSmallTurn_MergedIntoOne()
{
    List<WallContourSourceSegment> segments =
    [
        Chord(7, 0, 0, 1000, 0),
        Chord(7, 1000, 0, 2500, 40),
        Chord(7, 2500, 40, 3200, 80)
    ];

    IReadOnlyList<WallContourSourceSegment> result = WallContourSegmentMerger.MergeSameSourceArcChains(
        segments, MaxArcTipGap, MaxArcTurnSin, Tolerance);

    WallContourSourceSegment merged = Assert.Single(result);
    Assert.Equal(7, merged.SourceId);
    double span = (merged.End - merged.Start).Length;
    Assert.True(span > 3100 && span < 3300, $"span={span}");
}
```

- [ ] **Step 3: Add failing test — different SourceId not merged**

```csharp
/// <summary>Tip-touch и малый угол, но разные SourceId — arc-chain не сливает.</summary>
[Fact]
public void MergeSameSourceArc_DifferentSourceIds_StaySeparate()
{
    List<WallContourSourceSegment> segments =
    [
        Chord(1, 0, 0, 1000, 0),
        Chord(2, 1000, 0, 2000, 40)
    ];

    IReadOnlyList<WallContourSourceSegment> result = WallContourSegmentMerger.MergeSameSourceArcChains(
        segments, MaxArcTipGap, MaxArcTurnSin, Tolerance);

    Assert.Equal(2, result.Count);
}
```

- [ ] **Step 4: Add failing test — 90° turn same id stays separate**

```csharp
/// <summary>Один SourceId, но поворот 90° (|sin|=1) &gt; stub — не одна цепочка.</summary>
[Fact]
public void MergeSameSourceArc_RightAngleSameId_StaySeparate()
{
    List<WallContourSourceSegment> segments =
    [
        Chord(5, 0, 0, 1000, 0),
        Chord(5, 1000, 0, 1000, 1000)
    ];

    IReadOnlyList<WallContourSourceSegment> result = WallContourSegmentMerger.MergeSameSourceArcChains(
        segments, MaxArcTipGap, MaxArcTurnSin, Tolerance);

    Assert.Equal(2, result.Count);
}
```

- [ ] **Step 5: Run tests — expect RED (method missing)**

Run:

```powershell
dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj -c Debug.R23 --filter "FullyQualifiedName~MergeSameSourceArc"
```

Expected: FAIL — `MergeSameSourceArcChains` / `Chord` не найдены (compile error) или Assert не выполняется.

- [ ] **Step 6: Commit** (только если пользователь явно просит)

```text
test: failing cases for same-SourceId arc chord chain merge
```

---

### Task 2: Implement `MergeSameSourceArcChains`

**Files:**
- Modify: `GeometryUtils/WallContourSegmentMerger.cs`

**Interfaces:**
- Consumes: `WallContourSourceSegment`, `TopologyPoint`, существующие `CanonicalDirection` (сделать доступным для нового метода — сейчас `private static`; оставить private, вызывать из того же класса).
- Produces:
  ```csharp
  public static IReadOnlyList<WallContourSourceSegment> MergeSameSourceArcChains(
      IReadOnlyList<WallContourSourceSegment> segments,
      double maxTipGap,
      double maxTurnSin,
      double tolerance)
  ```

**Impact:** новый символ; `MergeCollinearOverlapping` **не** менять. Перед правкой `PerimeterContour` (Task 3) — `impact` на `MergeContourSegments`.

- [ ] **Step 1: Add public method skeleton + group by SourceId**

```csharp
/// <summary>
/// Сливает цепочки хорд одного SourceId с малым поворотом (тесселяция дуги).
/// Связность: tip↔tip ≤ maxTipGap и |dir×dir| ≤ maxTurnSin. Ось = longest; span = min/max param.
/// </summary>
public static IReadOnlyList<WallContourSourceSegment> MergeSameSourceArcChains(
    IReadOnlyList<WallContourSourceSegment> segments,
    double maxTipGap,
    double maxTurnSin,
    double tolerance)
{
    if (segments is null)
    {
        throw new ArgumentNullException(nameof(segments));
    }

    if (segments.Count <= 1)
    {
        return segments;
    }

    var byId = new Dictionary<long, List<WallContourSourceSegment>>();
    foreach (WallContourSourceSegment segment in segments)
    {
        if (!byId.TryGetValue(segment.SourceId, out List<WallContourSourceSegment>? list))
        {
            list = [];
            byId[segment.SourceId] = list;
        }

        list.Add(segment);
    }

    var result = new List<WallContourSourceSegment>(segments.Count);

    foreach (KeyValuePair<long, List<WallContourSourceSegment>> pair in byId)
    {
        if (pair.Value.Count == 1)
        {
            result.Add(pair.Value[0]);
            continue;
        }

        foreach (List<WallContourSourceSegment> component in BuildArcComponents(pair.Value, maxTipGap, maxTurnSin, tolerance))
        {
            result.Add(EmitArcComponent(component, tolerance));
        }
    }

    return result;
}
```

- [ ] **Step 2: Implement connectivity + union-find / BFS components**

```csharp
private static List<List<WallContourSourceSegment>> BuildArcComponents(
    IReadOnlyList<WallContourSourceSegment> sameId,
    double maxTipGap,
    double maxTurnSin,
    double tolerance)
{
    int count = sameId.Count;
    var parent = new int[count];
    for (int i = 0; i < count; i++)
    {
        parent[i] = i;
    }

    int Find(int i)
    {
        while (parent[i] != i)
        {
            parent[i] = parent[parent[i]];
            i = parent[i];
        }

        return i;
    }

    void Union(int a, int b)
    {
        int ra = Find(a);
        int rb = Find(b);
        if (ra != rb)
        {
            parent[rb] = ra;
        }
    }

    for (int i = 0; i < count; i++)
    {
        for (int j = i + 1; j < count; j++)
        {
            if (!AreArcLinked(sameId[i], sameId[j], maxTipGap, maxTurnSin))
            {
                continue;
            }

            Union(i, j);
        }
    }

    var groups = new Dictionary<int, List<WallContourSourceSegment>>();
    for (int i = 0; i < count; i++)
    {
        int root = Find(i);
        if (!groups.TryGetValue(root, out List<WallContourSourceSegment>? list))
        {
            list = [];
            groups[root] = list;
        }

        list.Add(sameId[i]);
    }

    return [.. groups.Values];
}

private static bool AreArcLinked(
    WallContourSourceSegment left,
    WallContourSourceSegment right,
    double maxTipGap,
    double maxTurnSin)
{
    if (Math.Abs(left.WallDirection.Cross(right.WallDirection)) > maxTurnSin)
    {
        return false;
    }

    TopologyPoint[] leftTips = [left.Start, left.End];
    TopologyPoint[] rightTips = [right.Start, right.End];

    for (int i = 0; i < 2; i++)
    {
        for (int j = 0; j < 2; j++)
        {
            if ((leftTips[i] - rightTips[j]).Length <= maxTipGap)
            {
                return true;
            }
        }
    }

    return false;
}
```

- [ ] **Step 3: Implement `EmitArcComponent` (geometry B = EmitLayer)**

```csharp
private static WallContourSourceSegment EmitArcComponent(
    IReadOnlyList<WallContourSourceSegment> component,
    double tolerance)
{
    if (component.Count == 1)
    {
        return component[0];
    }

    WallContourSourceSegment longest = component[0];
    double maxLength = 0;
    for (int index = 0; index < component.Count; index++)
    {
        double length = (component[index].End - component[index].Start).Length;
        if (length > maxLength)
        {
            maxLength = length;
            longest = component[index];
        }
    }

    TopologyPoint canonical = CanonicalDirection(longest.WallDirection);
    TopologyPoint longestStart = longest.Start;
    TopologyPoint longestEnd = longest.End;
    if (longest.WallDirection.Dot(canonical) < 0)
    {
        (longestStart, longestEnd) = (longestEnd, longestStart);
    }

    double longestTStart = longestStart.Dot(canonical);
    TopologyPoint origin = longestStart - (canonical * longestTStart);

    double tMin = double.MaxValue;
    double tMax = double.MinValue;

    for (int index = 0; index < component.Count; index++)
    {
        WallContourSourceSegment segment = component[index];
        TopologyPoint start = segment.Start;
        TopologyPoint end = segment.End;
        if (segment.WallDirection.Dot(canonical) < 0)
        {
            (start, end) = (end, start);
        }

        double t0 = start.Dot(canonical);
        double t1 = end.Dot(canonical);
        tMin = Math.Min(tMin, Math.Min(t0, t1));
        tMax = Math.Max(tMax, Math.Max(t0, t1));
    }

    if (tMax - tMin <= tolerance)
    {
        return longest;
    }

    TopologyPoint mergedStart = origin + (canonical * tMin);
    TopologyPoint mergedEnd = origin + (canonical * tMax);
    return new WallContourSourceSegment(longest.SourceId, mergedStart, mergedEnd, canonical);
}
```

- [ ] **Step 4: Run Task 1 filters — expect GREEN**

Run:

```powershell
dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj -c Debug.R23 --filter "FullyQualifiedName~MergeSameSourceArc|FullyQualifiedName~WallContourSegmentMergerTests"
```

Expected: все `MergeSameSourceArc_*` PASS; существующие merger-тесты PASS.

- [ ] **Step 5: Commit** (по запросу пользователя)

```text
fix(contour): merge same-SourceId arc chord chains before Close
```

---

### Task 3: Wire into `PerimeterContour` + docs

**Files:**
- Modify: `AutoDimensionModule/Services/PerimeterContour.cs` — `MergeContourSegments`
- Modify: `Docs/AutoDimension.md` — §1c merge pipeline

**Interfaces:**
- Consumes: `MergeSameSourceArcChains`, `Thresholds.CollinearGap`, `Thresholds.MaxParallelStubSin` (уже есть `MaxParallelStubSin` в `PerimeterContourThresholds`), `GeometryTolerance`.
- Produces: pipeline collinear → arc-chain → Close.

**Impact:** перед правкой — `impact({target: "MergeContourSegments", direction: "upstream", repo: "RevitBIMFusion"})`. Ожидаемо путь 1c debug; риск от нового вызова, не от смены collinear.

- [ ] **Step 1: Update `MergeContourSegments`**

Было:

```csharp
return WallContourSegmentMerger.MergeCollinearOverlapping(
    combined,
    Thresholds.CollinearPerp,
    Thresholds.CollinearGap,
    GeometryTolerance);
```

Стало:

```csharp
IReadOnlyList<WallContourSourceSegment> collinear = WallContourSegmentMerger.MergeCollinearOverlapping(
    combined,
    Thresholds.CollinearPerp,
    Thresholds.CollinearGap,
    GeometryTolerance);

return WallContourSegmentMerger.MergeSameSourceArcChains(
    collinear,
    Thresholds.CollinearGap,
    Thresholds.MaxParallelStubSin,
    GeometryTolerance);
```

- [ ] **Step 2: Docs — `Docs/AutoDimension.md`**

Заменить устаревшую фразу (~182–183), что merge «в `PerimeterElementFinder`», на актуальный pipeline в `PerimeterContour`:

```markdown
Слияние коллинеарных (Δperp ≤ `ContourCollinearPerpMm`, зазор оси ≤ `ContourCollinearGapMm`)
выполняется в `PerimeterContour` до `WallContourRayCloser`. Затем same-SourceId arc-chain:
хорды одной стены с `|sin| ≤ sin(ContourParallelStubMaxDeg)` и tip↔tip ≤ `ContourCollinearGapMm`
сливаются в одну ось (longest + min/max param), чтобы тесселяция дуги не оставляла
внутренние tip в conjugacy.
```

В таблице шага 6 / ограничениях контура — одна фраза: collinear → same-SourceId arc chain → `WallContourRayCloser`.

- [ ] **Step 3: Build AutoDimensionModule (R23)**

Run:

```powershell
dotnet build AutoDimensionModule/AutoDimensionModule.csproj -c Debug.R23
dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj -c Debug.R23 --filter "FullyQualifiedName~WallContour"
```

Expected: build OK; WallContour* tests PASS.

- [ ] **Step 4: Commit** (по запросу)

```text
feat(contour): wire same-SourceId arc chain merge into perimeter contour
```

---

### Task 4: Manual check on TEST_AR2_M3 (HITL)

**Files:** none (Revit)

- [ ] **Step 1:** Rebuild add-in, перезапустить Revit, Auto Dimension на `02 Этаж_+3,300_(*Кладочный)`.
- [ ] **Step 2:** Проверить лог `Logs/DIM/TEST_AR2_M3 DIM.log`:
  - нет «щётки» / `висящихДиагностика` ≪ 18 для дуги `5375771`;
  - нет `interior spur hang` у `5375771` из‑за внутренних tip;
  - ideally `FailureReason` отсутствует или Hang только > ray.
- [ ] **Step 3:** Если стык `5231296` tip↔tip всё ещё > ray после одной оси дуги — зафиксировать в follow-up (вне скоупа спеки); не поднимать ray в этом плане.

---

## Spec coverage (self-review)

| Spec requirement | Task |
|------------------|------|
| Pipeline after collinear | Task 3 |
| tip gap = CollinearGapMm | Task 2+3 |
| max turn = ParallelStubMaxDeg | Task 2+3 |
| Geometry B (longest + min/max) | Task 2 EmitArcComponent |
| Different SourceId not merged | Task 1 test |
| Sharp turn not merged | Task 1 test |
| Docs AutoDimension.md | Task 3 |
| Не менять Close / thresholds | Global + Tasks |
| TEST_AR2_M3 success | Task 4 |
| Tip↔axis bridge > ray | вне скоупа — Task 4 Step 3 |

Placeholder scan: нет TBD. Типы: `MergeSameSourceArcChains` сигнатура согласована Task 1↔2↔3.
