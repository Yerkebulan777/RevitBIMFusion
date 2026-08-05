# Hang↔hang Tip-to-Tip Bridge Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Закрыть висящие tip, у которых нет line-hit conjugacy у этого tip, но есть другой висящий tip в пределах ray (tip-to-tip), как `5231296`↔`5375771` на TEST_AR2_M3.

**Architecture:** После `ConjugateAllPairs`, до `BuildEdges` — `BridgeHangTips`: жадные пары незакрытых tip с `|sin| ≥ minTurnSin` и евклид ≤ `maxExtension`; угол в midpoint, param = проекция midpoint на ось.

**Tech Stack:** C# + PolySharp, `GeometryUtils` (netstandard2.0), xUnit в `GeometryUtils.Tests`, без Revit API в тестах.

**Spec:** [`Docs/superpowers/specs/2026-08-05-hang-hang-bridge-design.md`](../specs/2026-08-05-hang-hang-bridge-design.md)

## Global Constraints

- Не откатывать существующие пользовательские изменения без подтверждения.
- Один синтаксис C# для всех TFM; не переписывать `arr[^1]` / ranges из‑за CS0518 — правь PolySharp в `Directory.Build.targets`.
- Перед правкой символа: `impact({target, direction: "upstream", repo: "RevitBIMFusion"})`; при HIGH/CRITICAL — стоп и предупреждение.
- Перед commit: `detect_changes({scope: "all", repo: "RevitBIMFusion"})`.
- Не менять `DimensionThresholds`, `DropInteriorSpurs`, conjugacy pair filters, tip-aware diagnose, flood, rooms, планарный граф.
- Не поднимать пороги мм.
- Автопроверка: `dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj -c Debug.R23 --filter "FullyQualifiedName~WallContourRayCloserTests"`.
- Коммиты только по явному запросу пользователя.

---

## File Structure

- Modify: `GeometryUtils/WallContourRayCloser.cs` — `BridgeHangTips`; вызов в `Close` после conjugacy.
- Modify: `GeometryUtils.Tests/WallContourRayCloserTests.cs` — bridge ~1078–1400 мм; >ray; регрессии.
- Modify: `Docs/AutoDimension.md` — hang↔hang после conjugacy.

---

### Task 1: Failing tests — tip-to-tip bridge closes; gap > ray stays Hang

**Files:**
- Modify: `GeometryUtils.Tests/WallContourRayCloserTests.cs`

**Interfaces:**
- Consumes: `WallContourRayCloser.Close`, `Seg`, пороги теста.
- Produces: два RED-теста (bridge success / bridge too far).

- [ ] **Step 1: Add failing test — conjugacy assigns mid to wrong tip; bridge closes start**

Геометрия: line-hit A×C у mid A уходит на **end** (`toEnd < toStart`), start A и start C tip-to-tip ~1389 мм ≤ ray, `|sin|=1`. Без bridge start A висит.

```csharp
/// <summary>
/// Line-hit A×C у mid A назначается на end; start A и start C tip-to-tip ~1389 мм.
/// Bridge должен закрыть оба tip (регрессия 5231296↔5375771).
/// </summary>
[Fact]
public void Close_HangTipsWithinRay_BridgeClosesWithoutLineHitAtTips()
{
    // A id=1: (0,0)..(0,2500). C id=2: (600,1253)..(5000,1253) — hit (0,1253) → onA=1253 → end.
    // tip A start (0,0) ↔ C start (600,1253): sqrt(600²+1253²)≈1389 ≤ 1500.
    // D id=3 закрывает A end: (0,2500)..(4000,2500).
    List<WallContourSourceSegment> segments =
    [
        Seg(1, 0, 0, 0, 2500, 0, 1),
        Seg(2, 600, 1253, 5000, 1253, 1, 0),
        Seg(3, 0, 2500, 4000, 2500, 1, 0)
    ];

    WallContourBuildResult result = WallContourRayCloser.Close(
        segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

    Assert.DoesNotContain(result.Hangs, h => h.SourceId == 1 && h.IsStartEnd);
    Assert.DoesNotContain(result.Hangs, h => h.SourceId == 2 && h.IsStartEnd);
    Assert.Contains(result.Edges, e => e.SourceId == 1);
    Assert.Contains(result.Edges, e => e.SourceId == 2);
}
```

- [ ] **Step 2: Add failing test — tip-to-tip > ray remains Hang**

```csharp
/// <summary>
/// Те же оси, но tip-to-tip &gt; MaxExtension — bridge не срабатывает, Hang остаётся.
/// </summary>
[Fact]
public void Close_HangTipsBeyondRay_NoBridgeRemainsHang()
{
    // C start x=1200: sqrt(1200²+1253²)≈1735 &gt; 1500.
    List<WallContourSourceSegment> segments =
    [
        Seg(1, 0, 0, 0, 2500, 0, 1),
        Seg(2, 1200, 1253, 5000, 1253, 1, 0),
        Seg(3, 0, 2500, 4000, 2500, 1, 0)
    ];

    WallContourBuildResult result = WallContourRayCloser.Close(
        segments, MaxExtension, NaturalGap, Tolerance, MinTurnSin, MaxParallelStubSin, MaxParallelStubPerp);

    Assert.Contains(result.Hangs, h => h.SourceId == 1 && h.IsStartEnd);
}
```

- [ ] **Step 3: Run — expect both FAIL (or Step1 FAIL on Hangs/Edges)**

```powershell
dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj -c Debug.R23 --filter "FullyQualifiedName~Close_HangTipsWithinRay_BridgeClosesWithoutLineHitAtTips|FullyQualifiedName~Close_HangTipsBeyondRay_NoBridgeRemainsHang"
```

Expected: Step 1 FAIL (start hang / no edge). Step 2 may PASS as characterization (Hang already).

- [ ] **Step 4: Commit message ready (do not commit unless asked)**

```
test(contour): fail hang-hang tip-to-tip bridge cases
```

---

### Task 2: Implement BridgeHangTips

**Files:**
- Modify: `GeometryUtils/WallContourRayCloser.cs` (`Close` ~57–66; new method near `ConjugateAllPairs`)
- Test: tests from Task 1

**Interfaces:**
- Consumes: `CornerParams` / `startParam`/`endParam` после conjugacy; `OrientedSegment`.
- Produces: `BridgeHangTips(segments, startParam, endParam, maxExtension, minTurnSin)` → обновлённые params; `CloseRing` пересчитать через `AllEndpointsClosed`.

- [ ] **Step 1: impact**

```
impact({target: "Close", file_path: "GeometryUtils/WallContourRayCloser.cs", direction: "upstream", repo: "RevitBIMFusion"})
```

HIGH на `Close` ожидаем (PerimeterContour). Не менять публичную сигнатуру.

- [ ] **Step 2: Wire Close**

После `ConjugateAllPairs`:

```csharp
CornerParams corners = ConjugateAllPairs(withoutSpurs, maxExtension, minTurnSin);
corners = BridgeHangTips(withoutSpurs, corners, maxExtension, minTurnSin);
EdgeBuildResult built = BuildEdges(...);
```

- [ ] **Step 3: Implement BridgeHangTips**

```csharp
/// <summary>
/// Второй проход: незакрытые tip с евклидом ≤ maxExtension и |sin| ≥ minTurnSin —
/// угол в midpoint (param = проекция midpoint на ось). Не перезаписывает conjugacy.
/// </summary>
private static CornerParams BridgeHangTips(
    IReadOnlyList<OrientedSegment> segments,
    CornerParams corners,
    double maxExtension,
    double minTurnSin)
{
    int count = segments.Count;
    double?[] startParam = corners.StartParam.ToArray();
    double?[] endParam = corners.EndParam.ToArray();

    // Собрать открытые tip: (segIndex, isStart, point)
    var open = new List<(int Index, bool IsStart, TopologyPoint Tip)>();
    for (int i = 0; i < count; i++)
    {
        if (startParam[i] is null)
        {
            open.Add((i, true, segments[i].Start));
        }

        if (endParam[i] is null)
        {
            open.Add((i, false, segments[i].End));
        }
    }

    // Кандидаты пар (dist, a, b), a < b по индексу в open; разные сегменты; |sin| ок; dist ≤ maxExtension
    var candidates = new List<(double Dist, int Ai, int Bi)>();
    for (int a = 0; a < open.Count; a++)
    {
        for (int b = a + 1; b < open.Count; b++)
        {
            if (open[a].Index == open[b].Index)
            {
                continue;
            }

            OrientedSegment sa = segments[open[a].Index];
            OrientedSegment sb = segments[open[b].Index];
            if (Math.Abs(sa.Direction.Cross(sb.Direction)) < minTurnSin)
            {
                continue;
            }

            double dist = (open[a].Tip - open[b].Tip).Length;
            if (dist <= maxExtension)
            {
                candidates.Add((dist, a, b));
            }
        }
    }

    candidates.Sort((x, y) => x.Dist.CompareTo(y.Dist));
    var usedOpen = new HashSet<int>();

    foreach ((double _, int ai, int bi) in candidates)
    {
        if (usedOpen.Contains(ai) || usedOpen.Contains(bi))
        {
            continue;
        }

        AssignBridgeTip(segments, open[ai], startParam, endParam);
        AssignBridgeTip(segments, open[bi], startParam, endParam);
        usedOpen.Add(ai);
        usedOpen.Add(bi);
    }

    bool closeRing = count >= 3 && AllEndpointsClosed(segments, startParam, endParam);
    return new CornerParams(startParam, endParam, closeRing);
}

private static void AssignBridgeTip(
    IReadOnlyList<OrientedSegment> segments,
    (int Index, bool IsStart, TopologyPoint Tip) openTip,
    double?[] startParam,
    double?[] endParam)
{
    // Midpoint назначается снаружи — эта версия: param = 0 или length (tip exact).
    // Предпочтительная реализация per spec: caller передаёт midpoint; здесь упрощённый контракт:
}
```

**Предпочтительная реализация Assign (per spec midpoint):** при выборе пары `(ai, bi)`:

```csharp
TopologyPoint mid = new(
    (open[ai].Tip.X + open[bi].Tip.X) * 0.5,
    (open[ai].Tip.Y + open[bi].Tip.Y) * 0.5);

void AssignOne((int Index, bool IsStart, TopologyPoint Tip) o)
{
    OrientedSegment seg = segments[o.Index];
    double param = (mid - seg.Start).Dot(seg.Direction);
    if (o.IsStart)
    {
        startParam[o.Index] = param;
    }
    else
    {
        endParam[o.Index] = param;
    }
}

AssignOne(open[ai]);
AssignOne(open[bi]);
```

Не затирать non-null. `CornerParams` — проверить, record ли с `IReadOnlyList`/`double?[]`; если readonly arrays в record — копировать как выше.

Если `CornerParams` хранит массивы по ссылке mutable — можно мутировать in-place и вернуть `corners with { CloseRing = ... }` / новый record. Прочитать определение `CornerParams` в том же файле и следовать существующему стилю.

- [ ] **Step 4: Run Task 1 tests + regressions**

```powershell
dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj -c Debug.R23 --filter "FullyQualifiedName~Close_HangTipsWithinRay_BridgeClosesWithoutLineHitAtTips|FullyQualifiedName~Close_HangTipsBeyondRay_NoBridgeRemainsHang|FullyQualifiedName~Close_FourAxisRectangle_ReturnsClosedRing|FullyQualifiedName~Close_ColumnSpurPastHostEnd_DroppedNotHang|FullyQualifiedName~Close_HangWithOtherTipNearLWithinRay_KeptAsHangNotSpurDropped"
```

Expected: PASS. Если Step 1 геометрия даёт Dropped spur / нет Hang — подправить координаты (Δperp C→A > NaturalGap=500; tip-to-tip ≤ 1500; hit mid→end).

- [ ] **Step 5: Commit message ready**

```
fix(contour): bridge hang tips within ray tip-to-tip
```

---

### Task 3: Docs + full suite

**Files:**
- Modify: `Docs/AutoDimension.md`
- Test: full `WallContourRayCloserTests`

- [ ] **Step 1: Docs**

В абзац сопряжения осей после conjugacy добавить:

```text
После conjugacy — hang↔hang bridge: незакрытые tip с евклидом ≤ ContourRayMaxExtensionMm
и |sin| ≥ ContourMinTurnSin получают угол в midpoint (жадно по возрастанию зазора).
```

В диагностике: разрыв tip-to-tip ≤ ray закрывается bridge (не красный Hang).

- [ ] **Step 2: Full tests**

```powershell
dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj -c Debug.R23 --filter "FullyQualifiedName~WallContourRayCloserTests"
```

Expected: все PASS.

- [ ] **Step 3: detect_changes**

```
detect_changes({scope: "all", repo: "RevitBIMFusion"})
```

Ожидаемо: `WallContourRayCloser.Close`, docs. Flows DrawDebugLines.

- [ ] **Step 4: Manual TEST_AR2_M3 (human)** — отметить pending в отчёте.

- [ ] **Step 5: Commit message ready**

```
docs(contour): hang-hang tip-to-tip bridge
```

---

## Spec coverage

| Spec | Task |
|------|------|
| Bridge после conjugacy до BuildEdges | Task 2 |
| tip-to-tip ≤ ray, \|sin\|, greedy | Task 2 |
| midpoint param | Task 2 |
| Тест ~1078/1389 мм | Task 1 Step 1 |
| Тест > ray | Task 1 Step 2 |
| Регрессии | Task 2 Step 4 / Task 3 |
| Docs | Task 3 |
| Не менять пороги / DropInteriorSpurs / conjugacy filters | Global |

## Вне скоупа

- Tip-scoped conjugacy.
- Merge дуг `5375771`.
- Поднятие порогов.
- Bridge через третью ось.
