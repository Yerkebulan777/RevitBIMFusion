# Perimeter Contour Fallback Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Рисовать исходные наружные грани стен как best-effort fallback, когда замкнутый красный контур не построен, и логировать точную причину каждого разрыва и отказа Revit.

**Architecture:** Чистый `WallContourPlanBuilder` в `GeometryUtils` сначала вызывает существующий ray-closer, а при его отказе возвращает исходные стеновые грани с режимом `Fallback`. `AutoDimensionModule` преобразует план в Revit-линии с сохранением `ElementId`; замкнутый режим остаётся атомарным, fallback рисует каждую линию в отдельной `SubTransaction`.

**Tech Stack:** C# latest + PolySharp, `netstandard2.0` GeometryUtils, Revit API `net47/net48/net8.0-windows7.0`, xUnit 2.9.2, Microsoft.Extensions.Logging.

## Global Constraints

- Не откатывать существующие пользовательские изменения.
- Один синтаксис C# для `net47`, `net48`, `net8.0-windows7.0`; не заменять современный синтаксис из-за PolySharp.
- Перед изменением каждого существующего типа или метода выполнить `gitnexus impact(..., direction: "upstream")`; при HIGH/CRITICAL остановиться и предупредить пользователя.
- Перед каждым commit выполнить `gitnexus detect_changes(scope: "all")` и проверить ожидаемый scope.
- Замкнутый контур остаётся атомарным; fallback сохраняет успешно нарисованные линии и пропускает только ошибочные.
- Fallback использует только исходные `WallContourSourceSegment`, без соединителей и искусственного замыкания.
- Цвет `(255, 0, 0)` и толщина `10` не меняются.
- Обычная автоматическая проверка — `Debug.R23`; полный R19/R23/R26 matrix не запускать без отдельного запроса.

---

## File Structure

- Create `GeometryUtils/WallContourPlanBuilder.cs`: чистая политика `Closed`/`Fallback`.
- Modify `GeometryUtils/WallContourModels.cs`: режим плана и расширенная диагностика висящего конца.
- Modify `GeometryUtils/WallContourRayCloser.cs`: фиксировать ближайшего отклонённого кандидата и причину.
- Create `GeometryUtils.Tests/GeometryUtils.Tests.csproj`: xUnit-проект, не зависящий от Revit API.
- Create `GeometryUtils.Tests/WallContourPlanBuilderTests.cs`: seam fallback-поведения.
- Create `GeometryUtils.Tests/WallContourRayCloserTests.cs`: seam диагностических причин.
- Modify `RevitBIMFusion.sln`: включить тестовый проект.
- Modify `AutoDimensionModule/Services/PerimeterContourBuilder.cs`: Revit-линии с `ElementId`, лог диагностики и подготовительных отказов.
- Modify `AutoDimensionModule/Services/PerimeterDimensionService.cs`: атомарный `Closed`, best-effort `Fallback`, итоговая статистика.
- Modify `Docs/AutoDimension.md`: контракт fallback и новые поля лога.
- Modify `AutoDimensionModule/AGENTS.md`: структура модуля и роль fallback.

---

### Task 1: Pure fallback plan and xUnit seam

**Files:**
- Create: `GeometryUtils.Tests/GeometryUtils.Tests.csproj`
- Create: `GeometryUtils.Tests/WallContourPlanBuilderTests.cs`
- Create: `GeometryUtils/WallContourPlanBuilder.cs`
- Modify: `GeometryUtils/WallContourModels.cs`
- Modify: `RevitBIMFusion.sln`

**Interfaces:**
- Consumes: `WallContourRayCloser.Close(IReadOnlyList<WallContourSourceSegment>, double, double, double)`.
- Produces: `WallContourPlanBuilder.Build(...) -> WallContourPlanResult`, `WallContourPlanMode.Closed|Fallback`.

- [ ] **Step 1: Check impact before changing `WallContourModels.cs`**

Run GitNexus:

```text
impact({target: "WallContourBuildResult", file_path: "GeometryUtils/WallContourModels.cs", direction: "upstream", repo: "RevitBIMFusion"})
```

Expected: only `WallContourRayCloser` and `PerimeterContourBuilder` are direct consumers; report risk before continuing.

- [ ] **Step 2: Add the test project and failing fallback test**

Create `GeometryUtils.Tests/GeometryUtils.Tests.csproj`:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <IsTestProject>true</IsTestProject>
    <IsPackable>false</IsPackable>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" />
    <PackageReference Include="xunit" />
    <PackageReference Include="xunit.runner.visualstudio" PrivateAssets="all" />
  </ItemGroup>
  <ItemGroup>
    <ProjectReference Include="..\GeometryUtils\GeometryUtils.csproj" />
  </ItemGroup>
</Project>
```

Create `GeometryUtils.Tests/WallContourPlanBuilderTests.cs`:

```csharp
using GeometryUtils;

namespace GeometryUtils.Tests;

public sealed class WallContourPlanBuilderTests
{
    [Fact]
    public void Build_ReturnsSourceWallEdges_WhenContourCannotClose()
    {
        WallContourSourceSegment[] segments =
        [
            Segment(10, 0, 0, 10, 0),
            Segment(20, 20, 0, 30, 0)
        ];

        WallContourPlanResult result = WallContourPlanBuilder.Build(segments, 5, 0.1, 1e-9);

        Assert.Equal(WallContourPlanMode.Fallback, result.Mode);
        Assert.Equal([10L, 20L], result.Edges.Select(edge => edge.SourceId));
        Assert.All(result.Edges, edge => Assert.Equal(WallContourEdgeKind.Wall, edge.Kind));
        Assert.NotNull(result.ClosureFailureReason);
    }

    private static WallContourSourceSegment Segment(long id, double x1, double y1, double x2, double y2)
    {
        var start = new TopologyPoint(x1, y1);
        var end = new TopologyPoint(x2, y2);
        return new WallContourSourceSegment(id, start, end, (end - start).Normalize());
    }
}
```

Add the project with:

```powershell
dotnet sln RevitBIMFusion.sln add GeometryUtils.Tests\GeometryUtils.Tests.csproj --solution-folder Utils
```

- [ ] **Step 3: Run the focused test and verify RED**

Run:

```powershell
dotnet test GeometryUtils.Tests\GeometryUtils.Tests.csproj -c Debug.R23 --filter WallContourPlanBuilderTests
```

Expected: compilation FAIL because `WallContourPlanBuilder`, `WallContourPlanResult`, and `WallContourPlanMode` do not exist.

- [ ] **Step 4: Add the minimal plan model and builder**

Append to `GeometryUtils/WallContourModels.cs`:

```csharp
/// <summary>Режим подготовленного стенового контура.</summary>
public enum WallContourPlanMode
{
    Closed,
    Fallback
}

/// <summary>Стороны для отрисовки и результат попытки замыкания.</summary>
public sealed record WallContourPlanResult(IReadOnlyList<WallContourEdge> Edges, WallContourStats Stats, IReadOnlyList<WallContourHangInfo> Hangs, string? ClosureFailureReason, WallContourPlanMode Mode);
```

Create `GeometryUtils/WallContourPlanBuilder.cs`:

```csharp
namespace GeometryUtils;

/// <summary>Выбирает замкнутый контур или исходные наружные грани стен.</summary>
public static class WallContourPlanBuilder
{
    public static WallContourPlanResult Build(IReadOnlyList<WallContourSourceSegment> segments, double maxExtension, double naturalGap, double tolerance)
    {
        WallContourBuildResult closed = WallContourRayCloser.Close(segments, maxExtension, naturalGap, tolerance);

        if (closed.FailureReason is null)
        {
            return new WallContourPlanResult(closed.Edges, closed.Stats, closed.Hangs, null, WallContourPlanMode.Closed);
        }

        List<WallContourEdge> fallback = segments
            .Where(segment => segment.Start.DistanceTo(segment.End) > tolerance)
            .Select(segment => new WallContourEdge(segment.Start, segment.End, WallContourEdgeKind.Wall, segment.SourceId, segment.WallDirection))
            .ToList();

        return new WallContourPlanResult(fallback, closed.Stats, closed.Hangs, closed.FailureReason, WallContourPlanMode.Fallback);
    }
}
```

- [ ] **Step 5: Run the focused test and verify GREEN**

Run the same `dotnet test` command.

Expected: `1` test passed, `0` failed.

- [ ] **Step 6: Add and prove the closed-mode slice**

Add to `WallContourPlanBuilderTests`:

```csharp
[Fact]
public void Build_ReturnsClosedMode_WhenFourWallsClose()
{
    WallContourSourceSegment[] segments =
    [
        Segment(1, 0, 0, 10, 0),
        Segment(2, 10, 0, 10, 10),
        Segment(3, 10, 10, 0, 10),
        Segment(4, 0, 10, 0, 0)
    ];

    WallContourPlanResult result = WallContourPlanBuilder.Build(segments, 1, 0.1, 1e-9);

    Assert.Equal(WallContourPlanMode.Closed, result.Mode);
    Assert.Equal(4, result.Edges.Count);
    Assert.Null(result.ClosureFailureReason);
}
```

Run the focused tests. Expected: `2` passed, `0` failed.

- [ ] **Step 7: Detect scope and commit Task 1**

Run `detect_changes({scope: "all", repo: "RevitBIMFusion"})`; expected affected flow is `DrawDebugLines → WallContourRayCloser` plus the new tests.

```powershell
git add GeometryUtils GeometryUtils.Tests RevitBIMFusion.sln
git commit -m "feat: add perimeter contour fallback plan"
```

---

### Task 2: Exact hanging-end diagnostics

**Files:**
- Modify: `GeometryUtils/WallContourModels.cs`
- Modify: `GeometryUtils/WallContourRayCloser.cs`
- Create: `GeometryUtils.Tests/WallContourRayCloserTests.cs`

**Interfaces:**
- Consumes: `PlanarMath.LineIntersection`, source segment directions and `maxExtension`.
- Produces: `WallContourHangInfo.CandidateSourceId`, `CurrentExtension`, `OtherExtension`, `Reason`.

- [ ] **Step 1: Check impact before editing existing symbols**

Run and report both results:

```text
impact({target: "WallContourHangInfo", file_path: "GeometryUtils/WallContourModels.cs", direction: "upstream", repo: "RevitBIMFusion"})
impact({target: "Close", file_path: "GeometryUtils/WallContourRayCloser.cs", kind: "Method", direction: "upstream", repo: "RevitBIMFusion"})
```

- [ ] **Step 2: Write the failing diagnostic test**

Create `GeometryUtils.Tests/WallContourRayCloserTests.cs`:

```csharp
using GeometryUtils;

namespace GeometryUtils.Tests;

public sealed class WallContourRayCloserTests
{
    [Fact]
    public void Close_ReportsCandidateAndExtensionLimit_ForHangingEnd()
    {
        WallContourSourceSegment[] segments =
        [
            Segment(10, 0, 0, 10, 0),
            Segment(20, 20, -10, 20, 10),
            Segment(30, 40, 0, 50, 0)
        ];

        WallContourBuildResult result = WallContourRayCloser.Close(segments, 5, 0.1, 1e-9);
        WallContourHangInfo hang = Assert.Single(result.Hangs, item => item.SourceId == 10 && !item.IsStartEnd);

        Assert.Equal(20, hang.CandidateSourceId);
        Assert.Equal(WallContourHangReason.CurrentExtensionExceeded, hang.Reason);
        Assert.Equal(10, hang.CurrentExtension, 6);
        Assert.Equal(0, hang.OtherExtension, 6);
    }

    private static WallContourSourceSegment Segment(long id, double x1, double y1, double x2, double y2)
    {
        var start = new TopologyPoint(x1, y1);
        var end = new TopologyPoint(x2, y2);
        return new WallContourSourceSegment(id, start, end, (end - start).Normalize());
    }
}
```

- [ ] **Step 3: Run the diagnostic test and verify RED**

```powershell
dotnet test GeometryUtils.Tests\GeometryUtils.Tests.csproj -c Debug.R23 --filter WallContourRayCloserTests
```

Expected: compilation FAIL because the diagnostic properties and enum do not exist.

- [ ] **Step 4: Expand the public diagnostic model**

Replace `WallContourHangInfo` in `WallContourModels.cs` with:

```csharp
/// <summary>Причина, по которой конец стенового участка не получил угол.</summary>
public enum WallContourHangReason
{
    NoNonParallelWall,
    IntersectionNotOnEndRay,
    CurrentExtensionExceeded,
    OtherIntersectionInsideSegment,
    OtherExtensionExceeded
}

/// <summary>Диагностика конца стенового участка без найденного угла пересечения лучей.</summary>
public sealed record WallContourHangInfo(long SourceId, TopologyPoint EndPoint, bool IsStartEnd, long? CandidateSourceId, double NearestNonParallelDistance, double? CurrentExtension, double? OtherExtension, WallContourHangReason Reason);
```

- [ ] **Step 5: Track one best rejected candidate per endpoint**

In `WallContourRayCloser`, add a private immutable candidate and use it for left/right diagnostics:

```csharp
private sealed record RejectedCandidate(long SourceId, double LineDistance, double? CurrentExtension, double? OtherExtension, WallContourHangReason Reason);

private static RejectedCandidate SelectRejectedCandidate(RejectedCandidate? current, RejectedCandidate candidate) =>
    current is null || candidate.LineDistance < current.LineDistance ? candidate : current;

private static double DistanceOutsideSegment(double parameter, double length) =>
    parameter < 0 ? -parameter : parameter > length ? parameter - length : 0;
```

For every nonparallel `other`, calculate the intersection once. For each start/end independently, register the nearest rejected candidate in this priority order:

```csharp
double lineDistance = PlanarMath.DistanceToLine(endPoint, other.Start, other.Direction);
double currentExtension = isStartEnd ? -t : t - current.Length;
double otherExtension = DistanceOutsideSegment(otherT, other.Length);
WallContourHangReason reason = currentExtension < 0
    ? WallContourHangReason.IntersectionNotOnEndRay
    : currentExtension > maxExtension
        ? WallContourHangReason.CurrentExtensionExceeded
        : otherT > 0 && otherT < other.Length
            ? WallContourHangReason.OtherIntersectionInsideSegment
            : otherExtension > maxExtension
                ? WallContourHangReason.OtherExtensionExceeded
                : throw new InvalidOperationException("Допустимый кандидат не должен попадать в диагностику отказа");
```

When no accepted corner exists, create `WallContourHangInfo` from the best candidate. If no nonparallel candidate exists, use `CandidateSourceId = null`, nullable extensions, positive infinity distance, and `NoNonParallelWall`.

- [ ] **Step 6: Run diagnostic and all GeometryUtils tests**

Run:

```powershell
dotnet test GeometryUtils.Tests\GeometryUtils.Tests.csproj -c Debug.R23
```

Expected: `3` tests passed, `0` failed.

- [ ] **Step 7: Detect scope and commit Task 2**

Run `detect_changes({scope: "all", repo: "RevitBIMFusion"})`; expected direct consumers are the contour adapter and tests.

```powershell
git add GeometryUtils GeometryUtils.Tests
git commit -m "feat: diagnose perimeter contour hangs"
```

---

### Task 3: Revit adapter and best-effort drawing

**Files:**
- Modify: `AutoDimensionModule/Services/PerimeterContourBuilder.cs`
- Modify: `AutoDimensionModule/Services/PerimeterDimensionService.cs`

**Interfaces:**
- Consumes: `WallContourPlanBuilder.Build(...)`, `WallContourPlanResult`, `PlanDebugLineHelper.TryDraw(...)`.
- Produces: `BuildResult` with source-aware lines and `WallContourPlanMode`; `DrawDebugLines` returns successfully drawn count.

- [ ] **Step 1: Check blast radius before every existing symbol edit**

Run and report:

```text
impact({target: "Build", file_path: "AutoDimensionModule/Services/PerimeterContourBuilder.cs", kind: "Method", direction: "upstream", repo: "RevitBIMFusion"})
impact({target: "DrawDebugLines", file_path: "AutoDimensionModule/Services/PerimeterDimensionService.cs", kind: "Method", direction: "upstream", repo: "RevitBIMFusion"})
impact({target: "DrawContour", file_path: "AutoDimensionModule/Services/PerimeterDimensionService.cs", kind: "Method", direction: "upstream", repo: "RevitBIMFusion"})
impact({target: "LogDebugContourSummary", file_path: "AutoDimensionModule/Services/PerimeterDimensionService.cs", kind: "Method", direction: "upstream", repo: "RevitBIMFusion"})
```

- [ ] **Step 2: Preserve source IDs while preparing Revit lines**

Change `PerimeterContourBuilder.BuildResult` and add the line DTO:

```csharp
internal sealed record DrawableWallLine(Line Line, long SourceId);

internal sealed record BuildResult(List<DrawableWallLine> Lines, int WallCount, int SourceSegmentCount, int PreparationSkipped, WallContourStats Stats, WallContourPlanMode Mode);
```

Replace the direct ray-closer call with:

```csharp
WallContourPlanResult plan = WallContourPlanBuilder.Build(sources, _maxExtension, _naturalGap, GeometryTolerance);

if (plan.Mode == WallContourPlanMode.Fallback)
{
    LogHangInfo(plan.Hangs, logger);
    logger?.LogWarning(
        "Контур периметра: замыкание не удалось — {Reason}; fallback использует {Count} наружных граней",
        plan.ClosureFailureReason,
        plan.Edges.Count);
}
```

Convert each valid edge to `DrawableWallLine`. Instead of returning an empty result on an invalid fallback edge, increment `PreparationSkipped`, log `ElementId`, index, coordinates, length and reason, then continue. Preserve the existing all-or-nothing return for invalid `Closed` edges.

Update `LogHangInfo` to emit structured fields:

```csharp
logger.LogWarning(
    "Контур периметра: висящий {End} стены {ElementId} ({X:F0},{Y:F0}) мм; кандидат={CandidateId}, расстояниеДоПрямой={Distance:F0} мм, продлениеТекущей={CurrentExtension:F0} мм, продлениеКандидата={OtherExtension:F0} мм, причина={Reason}",
    info.IsStartEnd ? "start" : "end",
    info.SourceId,
    UnitManager.FootToMm(info.EndPoint.X),
    UnitManager.FootToMm(info.EndPoint.Y),
    info.CandidateSourceId,
    ToMillimeters(info.NearestNonParallelDistance),
    ToMillimeters(info.CurrentExtension),
    ToMillimeters(info.OtherExtension),
    info.Reason);
```

Add nullable conversion helpers that return `double.NaN` for missing/infinite values so logging never throws.

- [ ] **Step 3: Split drawing policy by mode**

In `DrawDebugLines` select:

```csharp
int drawn = result.Mode == WallContourPlanMode.Closed
    ? DrawClosedContour(view, result.Lines, logger)
    : DrawFallback(view, result.Lines, logger);
```

Rename the current `DrawContour` to `DrawClosedContour`, consuming `DrawableWallLine.Line` and retaining one atomic `SubTransaction`.

Add best-effort fallback:

```csharp
private static int DrawFallback(View view, IReadOnlyList<PerimeterContourBuilder.DrawableWallLine> lines, ILogger? logger)
{
    int drawn = 0;

    for (int index = 0; index < lines.Count; index++)
    {
        PerimeterContourBuilder.DrawableWallLine item = lines[index];
        using var subTransaction = new SubTransaction(view.Document);

        if (subTransaction.Start() != TransactionStatus.Started)
        {
            LogRejectedFallback(item, index, "SubTransaction не запущена", logger);
            continue;
        }

        if (!PlanDebugLineHelper.TryDraw(view.Document, view, item.Line, _perimeterColor, PerimeterWeight, logger, "Fallback контура периметра"))
        {
            RollBackOrThrow(subTransaction);
            LogRejectedFallback(item, index, "Revit API отклонил DetailLine", logger);
            continue;
        }

        if (subTransaction.Commit() == TransactionStatus.Committed)
        {
            drawn++;
            continue;
        }

        if (subTransaction.GetStatus() == TransactionStatus.Started)
        {
            RollBackOrThrow(subTransaction);
        }

        LogRejectedFallback(item, index, "SubTransaction не зафиксирована", logger);
    }

    return drawn;
}
```

Add the structured rejection helper:

```csharp
private static void LogRejectedFallback(PerimeterContourBuilder.DrawableWallLine item, int index, string reason, ILogger? logger)
{
    XYZ start = item.Line.GetEndPoint(0);
    XYZ end = item.Line.GetEndPoint(1);
    logger?.LogWarning(
        "Fallback контура периметра: линия {Index} стены {ElementId} отклонена — {Reason}; start=({StartX:F0},{StartY:F0}) мм, end=({EndX:F0},{EndY:F0}) мм, длина={Length:F0} мм",
        index,
        item.SourceId,
        reason,
        UnitManager.FootToMm(start.X),
        UnitManager.FootToMm(start.Y),
        UnitManager.FootToMm(end.X),
        UnitManager.FootToMm(end.Y),
        UnitManager.FootToMm(item.Line.Length));
}
```

- [ ] **Step 4: Update the summary log**

Use one summary record:

```csharp
logger?.LogInformation(
    "Шаг 1c debug: режим={Mode}, стен={Walls}, исходныхУчастков={SourceSegments}, natural={Natural}, продлений={Extension}, maxПродление={MaxExtensionMm} мм, подготовлено={Prepared}, нарисовано={Drawn}, пропущено={Skipped}",
    result.Mode,
    result.WallCount,
    result.SourceSegmentCount,
    result.Stats.NaturalConnections,
    result.Stats.ExtensionConnections,
    UnitManager.FootToMm(result.Stats.MaxExtensionLength),
    result.Lines.Count,
    drawn,
    result.PreparationSkipped + result.Lines.Count - drawn);
```

- [ ] **Step 5: Build the Revit adapter**

Run:

```powershell
dotnet build AutoDimensionModule\AutoDimensionModule.csproj -c Debug.R23
```

Expected: exit code `0`, no compile errors.

- [ ] **Step 6: Detect scope and commit Task 3**

Run `detect_changes({scope: "all", repo: "RevitBIMFusion"})`; expected affected process starts at `PlanDimensionCoordinator.Execute`/`PerimeterDimensionService.DrawDebugLines` and ends in debug-line creation.

```powershell
git add AutoDimensionModule\Services\PerimeterContourBuilder.cs AutoDimensionModule\Services\PerimeterDimensionService.cs
git commit -m "feat: draw perimeter fallback lines"
```

---

### Task 4: Documentation and final verification

**Files:**
- Modify: `Docs/AutoDimension.md`
- Modify: `AutoDimensionModule/AGENTS.md`

**Interfaces:**
- Consumes: final log fields and drawing behavior from Tasks 1–3.
- Produces: operator-facing troubleshooting contract and module map.

- [ ] **Step 1: Update algorithm and diagnostics docs**

In `Docs/AutoDimension.md`, change step 1c to state:

```markdown
Если замкнуть все найденные стеновые участки не удалось, включается fallback: исходные наружные грани
рисуются независимо без соединителей. Ошибка одной fallback-линии логируется с ElementId и геометрией,
но не отменяет остальные линии. Для каждого висящего конца лог содержит ближайшую стену-кандидат,
требуемые продления и причину отклонения.
```

Replace the old guarantee that a partial red contour is impossible: it remains true only for `closed`; `fallback` may intentionally be partial.

In `AutoDimensionModule/AGENTS.md`, add `GeometryUtils/WallContourPlanBuilder.cs` to the structure/dependency description and state the `closed`/`fallback` drawing policy.

- [ ] **Step 2: Run formatting check and tests**

```powershell
dotnet format RevitBIMFusion.sln --verify-no-changes --no-restore
dotnet test GeometryUtils.Tests\GeometryUtils.Tests.csproj -c Debug.R23 --no-restore
```

Expected: both commands exit `0`; `3` tests pass.

- [ ] **Step 3: Run the required Debug.R23 build**

```powershell
dotnet build RevitBIMFusion.sln -c Debug.R23 --no-restore
```

Expected: exit code `0`, no build errors.

- [ ] **Step 4: Verify diff and affected flows**

```powershell
git diff --check
git status --short
```

Run:

```text
detect_changes({scope: "compare", base_ref: "master", repo: "RevitBIMFusion"})
```

Expected: only GeometryUtils contour planning/diagnostics, AutoDimension perimeter drawing, the new tests, solution membership and AutoDimension docs are in scope. Preserve unrelated pre-existing changes.

- [ ] **Step 5: Commit documentation**

Run `detect_changes({scope: "all", repo: "RevitBIMFusion"})` immediately before commit.

```powershell
git add Docs\AutoDimension.md AutoDimensionModule\AGENTS.md Docs\superpowers\plans\2026-08-04-perimeter-contour-fallback.md
git commit -m "docs: describe perimeter contour fallback"
```

- [ ] **Step 6: Final evidence**

Re-run after the final commit:

```powershell
dotnet test GeometryUtils.Tests\GeometryUtils.Tests.csproj -c Debug.R23 --no-restore
dotnet build RevitBIMFusion.sln -c Debug.R23 --no-restore
git status --short
```

Report exact test counts, build exit code, commits created, and the unrelated dirty files that remain untouched.
