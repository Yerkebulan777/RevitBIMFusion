> Superseded by [`2026-08-05-contour-tip-stitch.md`](2026-08-05-contour-tip-stitch.md).

# Contour Arrangement Closer Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** После неуспешного `WallContourRayCloser.Close` собрать внешний контур через arrangement удлинённых осей (пересечения → граф → left-walk), чтобы закрыть кейсы вроде 5231296 на TEST_AR2_M3.

**Architecture:** `PerimeterContour.Build` вызывает Close как сейчас; при `FailureReason != null` — `WallContourArrangementCloser.TryClose` по тем же merged `sources`. Успех подменяет `WallContourBuildResult` (Edges цикла, Hangs пустые). Провал — оставляем Close. Чистая 2D в GeometryUtils.

**Tech Stack:** C# + PolySharp, `GeometryUtils` (без Revit), xUnit `GeometryUtils.Tests`, пороги мм как в `WallContourRayCloserTests`.

**Spec:** [`Docs/superpowers/specs/2026-08-05-contour-arrangement-closer-design.md`](../specs/2026-08-05-contour-arrangement-closer-design.md)

## Global Constraints

- Не откатывать реализованное без подтверждения пользователя.
- Один синтаксис C# для всех TFM; CS0518/CS0656 → PolySharp в `Directory.Build.targets`, не упрощать синтаксис.
- Перед правкой символа: GitNexus `impact({target, direction: "upstream", repo: "RevitBIMFusion"})`; при HIGH/CRITICAL — стоп и предупреждение пользователю.
- Перед commit: `detect_changes({scope: "all", repo: "RevitBIMFusion"})`.
- **Не менять** `WallContourRayCloser.Close`, conjugacy, BridgeHangTips, DropInteriorSpurs, ReclassifyInteriorHangSpurs, `WallContourSegmentMerger`, числа в `DimensionThresholds`, flood/rooms.
- Не resurrect same-SourceId arc-chain.
- Автопроверка: `dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj -c Debug.R23 --filter "FullyQualifiedName~WallContour"`.
- Коммиты **только** по явному запросу пользователя (шаги Commit ниже — skip, пока не попросят).

---

## File Structure

| File | Role |
|------|------|
| Create: `GeometryUtils/WallContourArrangementCloser.cs` | `TryClose` — extend → intersections → graph → outer walk → `WallContourBuildResult?` |
| Create: `GeometryUtils.Tests/WallContourArrangementCloserTests.cs` | боевые мм; rectangle / far tips / beyond ray / T / chords |
| Modify: `AutoDimensionModule/Services/PerimeterContour.cs` | после Close, при `FailureReason`, вызвать TryClose |
| Modify: `Docs/AutoDimension.md` | шаг 1c: arrangement fallback |
| Modify: `GeometryUtils/AGENTS.md` | строка покрытия тестами |
| Spec (already written): `Docs/superpowers/specs/2026-08-05-contour-arrangement-closer-design.md` | не дублировать; при расхождении править spec только с согласия |

---

### Task 1: `WallContourArrangementCloser.TryClose` + unit tests (TDD)

**Files:**
- Create: `GeometryUtils/WallContourArrangementCloser.cs`
- Create: `GeometryUtils.Tests/WallContourArrangementCloserTests.cs`
- Modify: `GeometryUtils/AGENTS.md` (одна строка покрытия)

**Interfaces:**
- Consumes: `WallContourSourceSegment`, `TopologyPoint`, `PlanarMath.LineIntersection`, `WallContourEdge` / `WallContourEdgeKind.Wall`, `WallContourBuildResult`, `WallContourStats`.
- Produces:

```csharp
public static class WallContourArrangementCloser
{
    /// <summary>
    /// Внешний контур по пересечениям осей, удлинённых на <paramref name="maxExtension"/>.
    /// null — не удалось (caller оставляет Close).
    /// </summary>
    public static WallContourBuildResult? TryClose(
        IReadOnlyList<WallContourSourceSegment> segments,
        double maxExtension,
        double tolerance,
        double minTurnSin);
}
```

- [ ] **Step 1: Write failing tests file**

Создать `GeometryUtils.Tests/WallContourArrangementCloserTests.cs`:

```csharp
using GeometryUtils;
using Xunit;

namespace GeometryUtils.Tests;

public sealed class WallContourArrangementCloserTests
{
    private const double MaxExtension = 1500.0;
    private const double Tolerance = 1e-9;
    private const double MinTurnSin = 0.5;

    private static WallContourSourceSegment Seg(
        long id, double x1, double y1, double x2, double y2, double dx, double dy) =>
        new(id, new TopologyPoint(x1, y1), new TopologyPoint(x2, y2), new TopologyPoint(dx, dy));

    /// <summary>Прямоугольник 4×3 м — arrangement сам даёт замкнутое кольцо из 4 рёбер.</summary>
    [Fact]
    public void TryClose_FourAxisRectangle_ReturnsClosedRing()
    {
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 4000, 0, 1, 0),
            Seg(2, 4000, 0, 4000, 3000, 0, 1),
            Seg(3, 4000, 3000, 0, 3000, -1, 0),
            Seg(4, 0, 3000, 0, 0, 0, -1)
        ];

        WallContourBuildResult? result = WallContourArrangementCloser.TryClose(
            segments, MaxExtension, Tolerance, MinTurnSin);

        Assert.NotNull(result);
        Assert.Null(result!.FailureReason);
        Assert.Empty(result.Hangs);
        Assert.Equal(4, result.Edges.Count);
        Assert.All(result.Edges, e => Assert.Equal(WallContourEdgeKind.Wall, e.Kind));
    }

    /// <summary>
    /// ЮЗ угол: tip↔tip ≈ 1697 &gt; ray, но пересечение (0,0) в пределах ray-удлинения (1200) обеих осей.
    /// Close часто тоже закроет conjugacy — здесь проверяем именно TryClose.
    /// </summary>
    [Fact]
    public void TryClose_CornerTipsFarEuclid_IntersectionInRayBands_Closes()
    {
        // tip bottom (1200,0) ↔ tip left (0,1200): sqrt(2)*1200≈1697 &gt; 1500; hit (0,0) along=1200.
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 1200, 0, 4000, 0, 1, 0),
            Seg(2, 4000, 0, 4000, 3000, 0, 1),
            Seg(3, 4000, 3000, 0, 3000, -1, 0),
            Seg(4, 0, 3000, 0, 1200, 0, -1)
        ];

        WallContourBuildResult? result = WallContourArrangementCloser.TryClose(
            segments, MaxExtension, Tolerance, MinTurnSin);

        Assert.NotNull(result);
        Assert.Null(result!.FailureReason);
        Assert.Empty(result.Hangs);
        Assert.True(result.Edges.Count >= 4);
    }

    /// <summary>Пересечение угла требует удлинение &gt; ray → null.</summary>
    [Fact]
    public void TryClose_IntersectionBeyondRay_ReturnsNull()
    {
        // tip (2000,0) и (0,2000): along=2000 &gt; 1500 до (0,0).
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 2000, 0, 4000, 0, 1, 0),
            Seg(2, 4000, 0, 4000, 3000, 0, 1),
            Seg(3, 4000, 3000, 0, 3000, -1, 0),
            Seg(4, 0, 3000, 0, 2000, 0, -1)
        ];

        WallContourBuildResult? result = WallContourArrangementCloser.TryClose(
            segments, MaxExtension, Tolerance, MinTurnSin);

        Assert.Null(result);
    }

    /// <summary>T-стык внутрь нижней оси не должен стать единственным «кольцом» из spur.</summary>
    [Fact]
    public void TryClose_TJunctionInterior_OuterIgnoresSpurAsRing()
    {
        List<WallContourSourceSegment> segments =
        [
            Seg(1, 0, 0, 6000, 0, 1, 0),
            Seg(2, 3000, 0, 3000, 2000, 0, 1),
            Seg(3, 0, 0, 0, 2000, 0, 1),
            Seg(4, 0, 2000, 6000, 2000, 1, 0),
            Seg(5, 6000, 2000, 6000, 0, 0, -1)
        ];

        WallContourBuildResult? result = WallContourArrangementCloser.TryClose(
            segments, MaxExtension, Tolerance, MinTurnSin);

        // Либо null, либо замкнутый outer без SourceId=2 как единственной стороны «дыры».
        if (result is null)
        {
            return;
        }

        Assert.Null(result.FailureReason);
        Assert.DoesNotContain(result.Edges, e => e.SourceId == 2 && result.Edges.Count == 1);
        // Spur 2 может появиться как короткое ребро внутрь — не должно быть единственным циклом.
        Assert.True(result.Edges.Count >= 4);
        Assert.Contains(result.Edges, e => e.SourceId == 1);
    }

    /// <summary>Три хорды «дуги» + две фасадные оси — один outer при пересечениях в ray.</summary>
    [Fact]
    public void TryClose_ThreeArcChordsPlusFacades_OneOuterCycle()
    {
        // Нижняя «дуга» тремя хордами approx; левая/правая вертикали до верхнего ригеля.
        List<WallContourSourceSegment> segments =
        [
            Seg(10, 0, 500, 1000, 0, 1, -0.5),
            Seg(10, 1000, 0, 2000, 0, 1, 0),
            Seg(10, 2000, 0, 3000, 500, 1, 0.5),
            Seg(2, 3000, 500, 3000, 3000, 0, 1),
            Seg(3, 3000, 3000, 0, 3000, -1, 0),
            Seg(4, 0, 3000, 0, 500, 0, -1)
        ];

        WallContourBuildResult? result = WallContourArrangementCloser.TryClose(
            segments, MaxExtension, Tolerance, MinTurnSin);

        Assert.NotNull(result);
        Assert.Null(result!.FailureReason);
        Assert.Empty(result.Hangs);
        Assert.True(result.Edges.Count >= 4);
    }
}
```

Если геометрия теста 5 не стабильна на MinTurnSin — подправить координаты хорд так, чтобы `|sin|` с вертикалями ≥ 0.5 и пересечения попадали в ray; не ослаблять пороги.

- [ ] **Step 2: Run tests — expect FAIL (type missing)**

```powershell
dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj -c Debug.R23 --filter "FullyQualifiedName~WallContourArrangementCloserTests"
```

Expected: compile error `WallContourArrangementCloser` not found, или все FAIL.

- [ ] **Step 3: Implement `TryClose`**

Создать `GeometryUtils/WallContourArrangementCloser.cs`:

```csharp
namespace GeometryUtils;

/// <summary>
/// Fallback-замыкание контура: пересечения удлинённых осей → планарный граф → outer left-walk.
/// </summary>
public static class WallContourArrangementCloser
{
    public static WallContourBuildResult? TryClose(
        IReadOnlyList<WallContourSourceSegment> segments,
        double maxExtension,
        double tolerance,
        double minTurnSin)
    {
        if (segments.Count < 3)
        {
            return null;
        }

        // 1) Oriented: unit dir, length, extended param range [-ray, length+ray]
        // 2) Collect vertices: natural tips + pairwise LineIntersection if |sin|>=minTurnSin
        //    and both params in extended ranges; merge points within tolerance
        // 3) Per-segment: sort vertex params, emit undirected edge pieces (skip zero-length)
        // 4) Adjacency: vertexId → list of (neighborId, SourceId, WallDirection, edge endpoints)
        // 5) Start = leftmost (min X, then min Y) vertex that has degree ≥ 1
        // 6) Outer walk: from start, choose first outgoing with maximum polar angle from +X
        //    (or from previous dir: maximize left turn = max Cross(prevDir, nextDir) among
        //    unused half-edges). Mark used undirected edges. Stop on return to start.
        // 7) If cycle length < 3 or walk stuck → null
        // 8) Map cycle half-edges → WallContourEdge(Wall, SourceId, WallDirection)
        // 9) return new WallContourBuildResult(edges, new WallContourStats(0,0,0), null, [], [])

        throw new NotImplementedException();
    }
}
```

Алгоритм left-walk (зафиксировать в коде комментарием):

1. Неориентированные рёбра; при обходе помечать использованное `{minId,maxId}` ребро.
2. Старт: leftmost vertex.
3. Первый шаг: среди соседей выбрать ребро с максимальным `Atan2(dy,dx)` (от −π…π). Это намеренно начинает внешний обход из leftmost-вершины; минимум выбирает малый внутренний цикл на искусственных пересечениях.
4. Далее: среди неиспользованных рёбер из текущей вершины выбрать то, у которого угол поворота от `prevDir` максимален влево: `Cross(prevDir.Normalize(), nextDir.Normalize())` наибольший; при равенстве — меньший `|Dot|` наружу (детерминизм).
5. Лимит шагов: `edges.Count + 2`; иначе null.

Использовать `PlanarMath.LineIntersection(start, dir, otherStart, otherDir, parallelEpsilon: minTurnSin)` — **проверить** семантику `parallelEpsilon` в `PlanarMath.cs`: если это порог на `|cross|` абсолютный, передавать согласованно с Close (`minTurnSin` на unit dirs). На unit directions `|cross| = |sin|`.

Слияние вершин: round/grid по `tolerance` или union-find по `DistanceTo ≤ tolerance`.

- [ ] **Step 4: Run tests — expect PASS (подправить геометрию тестов при необходимости, не пороги)**

```powershell
dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj -c Debug.R23 --filter "FullyQualifiedName~WallContourArrangementCloserTests"
```

Expected: все тесты PASS.

- [ ] **Step 5: Update `GeometryUtils/AGENTS.md`**

В таблице покрытия добавить `WallContourArrangementCloser` рядом с merger/closer.

- [ ] **Step 6: Commit** — только если пользователь явно попросил.

---

### Task 2: Wire `PerimeterContour` + docs

**Files:**
- Modify: `AutoDimensionModule/Services/PerimeterContour.cs` (блок после `Close`, ~строки 50–65)
- Modify: `Docs/AutoDimension.md` (секция «1c — отладочный контур периметра»)

**Interfaces:**
- Consumes: `WallContourArrangementCloser.TryClose`, `WallContourBuildResult` из Task 1.
- Produces: при успехе fallback — чёрный контур без Hang; лог при подмене.

Перед правкой: `impact({target: "PerimeterContour.Build", direction: "upstream", repo: "RevitBIMFusion"})` (или символ `Build` / класс `PerimeterContour`).

- [ ] **Step 1: Wire fallback after Close**

В `PerimeterContour.Build` сразу после вызова `Close` и **до** `LogHangInfo` (или после лога Close, но до ToRevit — предпочтительно: сначала лог Close hangs для диагностики, затем попытка fallback):

```csharp
WallContourBuildResult contour = WallContourRayCloser.Close(
    sources,
    Thresholds.MaxExtension,
    Thresholds.NaturalGap,
    GeometryTolerance,
    Thresholds.MinTurnSin,
    Thresholds.MaxParallelStubSin,
    Thresholds.NaturalGap);

if (contour.FailureReason is not null)
{
    WallContourBuildResult? arranged = WallContourArrangementCloser.TryClose(
        sources,
        Thresholds.MaxExtension,
        GeometryTolerance,
        Thresholds.MinTurnSin);

    if (arranged is not null)
    {
        logger?.LogInformation(
            "Контур периметра: arrangement fallback замкнул контур (Close: {Reason})",
            contour.FailureReason);

        // Сохранить Dropped из Close для диагностики spur; hangs сбросить.
        contour = arranged with { Dropped = contour.Dropped };
    }
}
```

Если `with` по `Dropped` неудобен (порядок ctor) — собрать вручную:

```csharp
contour = new WallContourBuildResult(
    arranged.Edges,
    arranged.Stats,
    FailureReason: null,
    Hangs: [],
    Dropped: contour.Dropped);
```

Затем существующие `LogHangInfo` / `LogDroppedInfo` / ToRevit без изменений.

- [ ] **Step 2: Docs — шаг 1c**

В `Docs/AutoDimension.md` в списке шага 1c после пункта про `WallContourRayCloser.Close` добавить:

```markdown
   Если `FailureReason != null` — `WallContourArrangementCloser.TryClose` по тем же merged-осям:
   удлинение ±`ContourRayMaxExtensionMm`, попарные пересечения при `|sin| ≥ ContourMinTurnSin`,
   граф рёбер, outer left-walk; успех подменяет рёбра (Hang пустые), провал — результат Close.
```

Исправить устаревшие имена `PerimeterContourBuilder` → `PerimeterContour`, если ещё встречаются в этом абзаце.

- [ ] **Step 3: Run WallContour tests + build AutoDimension**

```powershell
dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj -c Debug.R23 --filter "FullyQualifiedName~WallContour"
dotnet build AutoDimensionModule/AutoDimensionModule.csproj -c Debug.R23 --no-restore
```

(если restore нужен — без `--no-restore`). Expected: tests PASS; build 0 errors.

- [ ] **Step 4: Commit** — только по запросу пользователя (спек + plan + код вместе или раздельно — как попросит).

---

### Task 3: HITL checklist (человек)

**Files:** none (runtime)

- [ ] **Step 1:** Rebuild add-in, перезапуск Revit.
- [ ] **Step 2:** Auto Dimension на **TEST_AR2_M3**, вид `02 Этаж_+3,300_(*Кладочный)`.
- [ ] **Step 3:** Лог `…/Logs/DIM/TEST_AR2_M3 DIM.log`:
  - есть ли `arrangement fallback замкнул`;
  - Hang по **5231296** исчез или нет;
  - не «стало хуже» vs baseline после `2b9ffffa` (до arc-chain).
- [ ] **Step 4:** Сообщить агенту результат (PASS/FAIL + цитаты WRN).

---

## Self-review (plan vs spec)

| Spec requirement | Task |
|------------------|------|
| Close остаётся; fallback при FailureReason | Task 2 |
| Finite + ray extension | Task 1 |
| Rebuild from all merged sources | Task 2 (`sources`) |
| Left-walk outer | Task 1 |
| No new DimensionThresholds | Global + Task 1–2 |
| Tests rectangle / far tips / beyond ray / T / chords | Task 1 |
| Docs 1c | Task 2 |
| No arc-chain / no Close rewrite | Global |

Placeholders: none. Signature `TryClose` consistent across tasks.
