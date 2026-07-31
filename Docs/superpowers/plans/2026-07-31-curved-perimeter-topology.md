# Curved Perimeter Topology Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Определять периметральные стены и единый замкнутый debug-контур на прямолинейных и криволинейных планах без захвата внутренних стен.

**Architecture:** `PerimeterElementFinder` один раз тесселирует все `Wall.LocationCurve`, строит flood-fill evidence и `TopologyBuildResult`, затем получает итоговые стены из `SourceId` выбранного внешнего цикла. `PerimeterContourBuilder` повторно использует тот же topology-результат; прямые стены сохраняют существующий Revit face-path, а chord-сегменты криволинейных стен получают локальный фасадный offset.

**Tech Stack:** C#, Autodesk Revit API 2019–2026, `AutoDimensionTopology` (`netstandard2.0`), xUnit, Microsoft.Extensions.Logging, GitNexus.

## Global Constraints

- Один синтаксис C# для `net47`, `net48`, `net8.0-windows`; современный синтаксис поддерживается PolySharp.
- Не добавлять Alpha Shapes, Alpha Wrapping, polygon-union или native-зависимости.
- Не изменять room-размеры и `RoomDimensionService`.
- Не перестраивать topology повторно в debug-контуре.
- Не ослаблять существующие topology-тесты.
- Перед изменением каждого существующего метода выполнить GitNexus `impact(direction: "upstream")`; HIGH/CRITICAL сообщить пользователю до правки.
- Перед каждым commit выполнить GitNexus `detect_changes(scope: "staged")`.
- Все explanatory comments и XML-doc в коде — на русском.
- Сигнатуры методов держать на одной строке; не создавать методы более чем с пятью параметрами.

---

## File Map

- Create: `AutoDimensionModule/Services/PerimeterFindResult.cs` — единый результат поиска: элементы, grid, topology и диагностические счётчики.
- Modify: `AutoDimensionModule/Services/PerimeterElementFinder.cs` — один raster/topology pass и выбор стен по внешнему циклу.
- Modify: `AutoDimensionTopology/TopologyFaceFinder.cs` — area-first выбор главной boundary-компоненты.
- Modify: `AutoDimensionTopology.Tests/TopologyBuilderTests.cs` — регрессии внутреннего длинного цикла и тесселированной окружности.
- Modify: `AutoDimensionModule/Services/PerimeterContourBuilder.cs` — reuse topology и локальный фасад chord-сегментов кривой.
- Modify: `AutoDimensionModule/Services/PerimeterDimensionService.cs` — передача единого результата в debug-контур и fallback.
- Modify: `AutoDimensionModule/Core/PlanDimensionCoordinator.cs` — использование `PerimeterFindResult` в selection/debug/production.
- Modify: `AutoDimensionModule/AGENTS.md` — актуальная схема pipeline.
- Modify: `Docs/AutoDimension.md` — алгоритм, fallback, тестовые инварианты.
- Modify: `Docs/superpowers/specs/2026-07-31-perimeter-planar-exterior-contour-design.md` — убрать устаревшее ограничение только прямыми стенами.

---

### Task 1: Make exterior-cycle selection area-first

**Files:**
- Modify: `AutoDimensionTopology.Tests/TopologyBuilderTests.cs:6`
- Modify: `AutoDimensionTopology/TopologyFaceFinder.cs:520`

**Interfaces:**
- Consumes: `TopologyBuilder.Build(IReadOnlyList<TopologyInputSegment>, TopologyBuildOptions, TopologyOutsideProbe)`.
- Produces: `SelectMainExterior(List<FaceCycle>)`, где абсолютная площадь имеет приоритет над `PerimeterCandidateLength`.

- [ ] **Step 1: Add the failing area-priority regression**

Add this test to `TopologyBuilderTests`:

```csharp
[Fact]
public void SelectsLargerAreaBeforeCandidatePerimeterLength()
{
    IReadOnlyList<TopologyInputSegment> segments =
    [
        Input(0, 0, 0, 10000, 0, false),
        Input(1, 10000, 0, 10000, 8000, false),
        Input(2, 10000, 8000, 0, 8000, false),
        Input(3, 0, 8000, 0, 0, false),
        .. InputStar(100, 5000, 4000, 3000, 800, 20),
    ];

    TopologyBuildResult result = TopologyBuilder.Build(segments, Options(), static (_, _, _) => true);

    Assert.NotNull(result.ExteriorCycle);
    Assert.All(result.ExteriorCycle!.Edges, edge => Assert.True(edge.Segment.SourceId < 100));
}
```

Add this helper next to `ConcaveUShape`:

```csharp
private static List<TopologyInputSegment> InputStar(long firstId, double centerX, double centerY, double outerRadius, double innerRadius, int pointCount)
{
    var points = new List<TopologyPoint>(pointCount);

    for (int index = 0; index < pointCount; index++)
    {
        double angle = (Math.PI * 2 * index) / pointCount;
        double radius = index % 2 == 0 ? outerRadius : innerRadius;
        points.Add(new TopologyPoint(
            centerX + (Math.Cos(angle) * radius),
            centerY + (Math.Sin(angle) * radius)));
    }

    var segments = new List<TopologyInputSegment>(pointCount);

    for (int index = 0; index < pointCount; index++)
    {
        TopologyPoint start = points[index];
        TopologyPoint end = points[(index + 1) % pointCount];
        segments.Add(Input(firstId + index, start.X, start.Y, end.X, end.Y));
    }

    return segments;
}
```

- [ ] **Step 2: Run the focused test and confirm the current defect**

Run:

```powershell
dotnet test AutoDimensionTopology.Tests\AutoDimensionTopology.Tests.csproj -c Release --filter SelectsLargerAreaBeforeCandidatePerimeterLength
```

Expected: FAIL because the selected cycle contains `SourceId >= 100`.

- [ ] **Step 3: Run upstream impact for the selection symbol**

Run GitNexus:

```text
impact({
  repo: "RevitBIMFusion",
  target: "SelectMainExterior",
  file_path: "AutoDimensionTopology/TopologyFaceFinder.cs",
  direction: "upstream"
})
```

Expected: HIGH risk limited to `TopologyBuilder`, topology tests and the AutoDimension debug-contour process. Report that blast radius before editing.

- [ ] **Step 4: Replace candidate-first comparison with area-first comparison**

Replace the comparison inside `SelectMainExterior` with:

```csharp
if (selected is null
    || Math.Abs(face.Area) > Math.Abs(selected.Area) + AngleEpsilon
    || (Math.Abs(Math.Abs(face.Area) - Math.Abs(selected.Area)) <= AngleEpsilon
        && (face.PerimeterCandidateLength > selected.PerimeterCandidateLength + AngleEpsilon
            || (Math.Abs(face.PerimeterCandidateLength - selected.PerimeterCandidateLength) <= AngleEpsilon
                && face.MinSourceId < selected.MinSourceId))))
{
    selected = face;
}
```

- [ ] **Step 5: Add a tessellated curved-shell regression**

Add this test:

```csharp
[Fact]
public void KeepsTessellatedCurvedShellAndRemovesInteriorBranches()
{
    List<TopologyInputSegment> segments = InputRegularPolygon(0, 5000, 5000, 4000, 32);
    segments.Add(Input(100, 9000, 5000, 5000, 5000, false));
    segments.Add(Input(101, 5000, 9000, 5000, 5000, false));

    TopologyBuildResult result = TopologyBuilder.Build(segments, Options(), static (_, _, _) => true);

    Assert.NotNull(result.ExteriorCycle);
    Assert.Equal(32, result.ExteriorCycle!.Edges.Count);
    Assert.All(result.ExteriorCycle.Edges, edge => Assert.True(edge.Segment.SourceId < 32));
}
```

Add this helper:

```csharp
private static List<TopologyInputSegment> InputRegularPolygon(long firstId, double centerX, double centerY, double radius, int pointCount)
{
    var points = new List<TopologyPoint>(pointCount);

    for (int index = 0; index < pointCount; index++)
    {
        double angle = (Math.PI * 2 * index) / pointCount;
        points.Add(new TopologyPoint(
            centerX + (Math.Cos(angle) * radius),
            centerY + (Math.Sin(angle) * radius)));
    }

    var segments = new List<TopologyInputSegment>(pointCount);

    for (int index = 0; index < pointCount; index++)
    {
        TopologyPoint start = points[index];
        TopologyPoint end = points[(index + 1) % pointCount];
        segments.Add(Input(firstId + index, start.X, start.Y, end.X, end.Y));
    }

    return segments;
}
```

- [ ] **Step 6: Run the complete pure-topology suite**

Run:

```powershell
dotnet test AutoDimensionTopology.Tests\AutoDimensionTopology.Tests.csproj -c Release
```

Expected: PASS, including both new tests and all existing tests.

- [ ] **Step 7: Stage, inspect with GitNexus, and commit**

Run:

```powershell
git add -- AutoDimensionTopology/TopologyFaceFinder.cs AutoDimensionTopology.Tests/TopologyBuilderTests.cs
```

Run GitNexus:

```text
detect_changes({ repo: "RevitBIMFusion", scope: "staged" })
```

Expected: only `SelectMainExterior`, `TopologyBuilderTests` and the known AutoDimension contour flow are affected.

Run:

```powershell
git commit -m "fix(AutoDimension): select exterior cycle by area"
```

---

### Task 2: Build and reuse one topology result for perimeter selection

**Files:**
- Create: `AutoDimensionModule/Services/PerimeterFindResult.cs`
- Modify: `AutoDimensionModule/Services/PerimeterElementFinder.cs:13-166`
- Modify: `AutoDimensionModule/Services/PerimeterContourBuilder.cs:15-145`
- Modify: `AutoDimensionModule/Services/PerimeterDimensionService.cs:36-64`
- Modify: `AutoDimensionModule/Core/PlanDimensionCoordinator.cs:27-85`

**Interfaces:**
- Produces: `PerimeterFindResult`.
- Produces: `PerimeterElementFinder.FindPerimeterElements(IList<Element> elements, ILogger? logger)`.
- Consumes: `PerimeterFindResult.Topology` in `PerimeterContourBuilder.Build`.
- Preserves: `PerimeterDimensionService.CreateChains` signature and production chain mechanics.

- [ ] **Step 1: Run impact analysis for every existing symbol changed in this task**

Run GitNexus upstream impact for:

```text
FindPerimeterElements — AutoDimensionModule/Services/PerimeterElementFinder.cs
Build — AutoDimensionModule/Services/PerimeterContourBuilder.cs
CollectAxes — AutoDimensionModule/Services/PerimeterContourBuilder.cs
DrawDebugLines — AutoDimensionModule/Services/PerimeterDimensionService.cs
Execute — AutoDimensionModule/Core/PlanDimensionCoordinator.cs
```

Expected: `CollectAxes` and contour `Build` are HIGH; finder, service entry and coordinator are LOW. Report the HIGH blast radius before editing.

- [ ] **Step 2: Add the operation result type**

Create `AutoDimensionModule/Services/PerimeterFindResult.cs`:

```csharp
using AutoDimensionTopology;
using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

/// <summary>Результат единого поиска периметра: элементы, outside-grid, topology и диагностические счётчики.</summary>
public sealed record PerimeterFindResult(
    List<Element> Elements,
    GridFloodFill? Grid,
    TopologyBuildResult? Topology,
    int FloodCandidateWalls,
    int SourceWalls,
    int SourceSegments);
```

- [ ] **Step 3: Replace the finder entry point with a result-returning method**

Add these namespaces to `PerimeterElementFinder.cs`:

```csharp
using AutoDimensionModule.Core;
using AutoDimensionTopology;
```

Replace `FindPerimeterElements` with:

```csharp
/// <summary>Строит outside-grid и topology, затем возвращает стены выбранного внешнего цикла.</summary>
public static PerimeterFindResult FindPerimeterElements(IList<Element> elements, ILogger? logger)
{
    if (!TryCollectGeometry(elements, out List<Footprint> footprints))
    {
        logger?.LogInformation("Perimeter collector: 0 (no geometry collected)");
        return new PerimeterFindResult([], null, null, 0, 0, 0);
    }

    GridFloodFill grid = BuildGrid(footprints, _gridCellSize);
    HashSet<ElementId> floodCandidates = CollectFloodCandidates(footprints, grid);
    List<TopologyInputSegment> topologyInputs = BuildTopologyInputs(footprints, floodCandidates);
    TopologyBuildResult? topology = BuildTopology(topologyInputs, grid);
    List<Element> perimeter = SelectPerimeterElements(elements, floodCandidates, topology);
    int floodCandidateWalls = CountCandidateWalls(elements, floodCandidates);
    int sourceWalls = topologyInputs
        .Select(static input => input.Segment.SourceId)
        .Distinct()
        .Count();

    logger?.LogInformation(
        "Perimeter collector: elements={MatchedCount}, floodWalls={FloodWalls}, topologyWalls={TopologyWalls}, segments={Segments}, grid={Cols}x{Rows}",
        perimeter.Count,
        floodCandidateWalls,
        sourceWalls,
        topologyInputs.Count,
        grid.Cols,
        grid.Rows);

    return new PerimeterFindResult(
        perimeter,
        grid,
        topology,
        floodCandidateWalls,
        sourceWalls,
        topologyInputs.Count);
}
```

- [ ] **Step 4: Add finder helpers that convert existing wall footprints to topology**

Add these methods below `BuildGrid`:

```csharp
private static HashSet<ElementId> CollectFloodCandidates(IReadOnlyList<Footprint> footprints, GridFloodFill grid)
{
    var candidates = new HashSet<ElementId>();

    foreach (Footprint footprint in footprints)
    {
        if (!candidates.Contains(footprint.Element.Id) && IsSegmentOutside(footprint, grid))
        {
            candidates.Add(footprint.Element.Id);
        }
    }

    return candidates;
}

private static List<TopologyInputSegment> BuildTopologyInputs(IReadOnlyList<Footprint> footprints, HashSet<ElementId> floodCandidates)
{
    var inputs = new List<TopologyInputSegment>();

    foreach (Footprint footprint in footprints)
    {
        if (footprint.Element is not Wall wall)
        {
            continue;
        }

        double dx = footprint.End.X - footprint.Start.X;
        double dy = footprint.End.Y - footprint.Start.Y;

        if ((dx * dx) + (dy * dy) < 1e-18)
        {
            continue;
        }

        var segment = new TopologySegment(
            GetRawElementId(wall.Id),
            new TopologyPoint(footprint.Start.X, footprint.Start.Y),
            new TopologyPoint(footprint.End.X, footprint.End.Y),
            new TopologyPoint(-dy, dx),
            footprint.HalfWidth);
        inputs.Add(new TopologyInputSegment(segment, floodCandidates.Contains(wall.Id)));
    }

    return inputs;
}

private static TopologyBuildResult? BuildTopology(IReadOnlyList<TopologyInputSegment> inputs, GridFloodFill grid)
{
    if (inputs.Count < 3)
    {
        return null;
    }

    var options = new TopologyBuildOptions(
        UnitManager.MmToFoot(PlanDimensionThresholds.ContourVertexMergeMm),
        UnitManager.MmToFoot(PlanDimensionThresholds.ContourGapBridgeMm),
        grid.CellSize);
    return TopologyBuilder.Build(
        inputs,
        options,
        (point, normal, halfWidth) =>
        {
            double offset = grid.ProbeOffset(halfWidth);
            double x = point.X + (normal.X * offset);
            double y = point.Y + (normal.Y * offset);
            return grid.IsOutside(x, y);
        });
}

private static List<Element> SelectPerimeterElements(IList<Element> elements, HashSet<ElementId> floodCandidates, TopologyBuildResult? topology)
{
    HashSet<long>? exteriorWallIds = topology?.ExteriorCycle is null
        ? null
        : [.. topology.ExteriorCycle.Edges.Select(static edge => edge.Segment.SourceId)];
    var perimeter = new List<Element>();

    foreach (Element element in elements)
    {
        bool selected = element is Wall wall && exteriorWallIds is not null
            ? exteriorWallIds.Contains(GetRawElementId(wall.Id))
            : floodCandidates.Contains(element.Id);

        if (selected)
        {
            perimeter.Add(element);
        }
    }

    return perimeter;
}

private static int CountCandidateWalls(IEnumerable<Element> elements, HashSet<ElementId> floodCandidates)
{
    int count = 0;

    foreach (Element element in elements)
    {
        if (element is Wall && floodCandidates.Contains(element.Id))
        {
            count++;
        }
    }

    return count;
}

private static long GetRawElementId(ElementId id) =>
#if NET5_0_OR_GREATER || REVIT2024
    id.Value;
#else
    id.IntegerValue;
#endif
```

Keep `AddWallFootprints` and `AddTessellated` unchanged: they already tessellate every `Curve`.

- [ ] **Step 5: Make the contour builder consume the existing topology result**

Change `GraphStats` to include the segment count:

```csharp
internal sealed record GraphStats(int CandidateWalls, int SourceWalls, int SourceSegments, TopologyStats Topology, int FacadeAxisFallbacks);
```

Replace the beginning and topology-construction portion of `Build` with:

```csharp
internal static BuildResult Build(PerimeterFindResult perimeter, IReadOnlyList<Wall> allWalls, View view, ILogger? logger = null)
{
    TopologyBuildResult? topology = perimeter.Topology;

    if (topology?.ExteriorCycle is null)
    {
        TopologyStats stats = topology?.Stats ?? TopologyStats.Empty;
        LogMissingExteriorCycle(stats, perimeter.SourceSegments, logger);
        return new BuildResult(
            [],
            new GraphStats(
                perimeter.FloodCandidateWalls,
                perimeter.SourceWalls,
                perimeter.SourceSegments,
                stats,
                0),
            0,
            ContourGeometry.None);
    }

    double vertexTolerance = UnitManager.MmToFoot(PlanDimensionThresholds.ContourVertexMergeMm);
    Dictionary<long, Wall> wallsById = allWalls.ToDictionary(wall => GetRawElementId(wall.Id));
    (List<Line> facadeContour, int axisFallbacks) = BuildFacadeContour(
        topology.ExteriorCycle,
        wallsById,
        view,
        vertexTolerance,
        logger);
    var graphStats = new GraphStats(
        perimeter.FloodCandidateWalls,
        perimeter.SourceWalls,
        perimeter.SourceSegments,
        topology.Stats,
        axisFallbacks);

    if (IsValidContour(facadeContour, vertexTolerance))
    {
        return new BuildResult(facadeContour, graphStats, facadeContour.Count, ContourGeometry.Facade);
    }

    List<Line> axisContour = BuildAxisContour(topology.ExteriorCycle, view, vertexTolerance, logger);

    if (IsValidContour(axisContour, vertexTolerance))
    {
        logger?.LogWarning("Контур периметра: фасад не собран, рисуется замкнутый осевой цикл");
        return new BuildResult(axisContour, graphStats, axisContour.Count, ContourGeometry.Axis);
    }

    return new BuildResult([], graphStats, 0, ContourGeometry.None);
}
```

Delete the now-unused `WallAxis`, `CollectAxes`, `ToTopologySegment` and old `EmptyResult`. Do not remove any facade, validity or fallback methods.

Change `LogMissingExteriorCycle` to accept `sourceSegments`, log `сегментов={Segments}` and pass that value instead of the old straight-wall count:

```csharp
private static void LogMissingExteriorCycle(TopologyStats stats, int sourceSegments, ILogger? logger)
{
    logger?.LogWarning(
        "Контур периметра: внешний замкнутый цикл не найден — сегментов={Segments}, пересечений={Intersections}, контактов={Contacts}, контактовОтклонено={RejectedContacts}, дублей={Duplicates}, мостов={Bridged}, deg1доPrune={Degree1}, ветвей={Pruned}, graphBridges={GraphBridges}, граней={Faces}, компонент={Components}, gridРасхождений={GridDisagreements}",
        sourceSegments,
        stats.PlanarIntersections,
        stats.AcceptedContacts,
        stats.RejectedContacts,
        stats.DuplicateEdges,
        stats.BridgedGaps,
        stats.Degree1BeforePrune,
        stats.PrunedEdges,
        stats.RemovedGraphBridges,
        stats.Faces,
        stats.CyclicComponents,
        stats.GridDisagreements);
}
```

- [ ] **Step 6: Pass `PerimeterFindResult` through the service and coordinator**

Change `PerimeterDimensionService.DrawDebugLines` to:

```csharp
/// <summary>Рисует замкнутый внешний контур или независимые наружные линии при отказе контура.</summary>
public static int DrawDebugLines(View view, PerimeterFindResult perimeter, IList<Element> collected, ILogger? logger = null)
{
    if (perimeter.Grid is null)
    {
        logger?.LogWarning("Контур периметра: flood-fill сетка недоступна");
        var empty = new PerimeterContourBuilder.BuildResult(
            [],
            new PerimeterContourBuilder.GraphStats(0, 0, 0, AutoDimensionTopology.TopologyStats.Empty, 0),
            0,
            PerimeterContourBuilder.ContourGeometry.None);
        LogDebugContourSummary(empty, 0, logger);
        return DrawFallbackDimensionLines(view, perimeter.Elements, collected, null, logger);
    }

    List<Wall> allWalls = [.. collected.OfType<Wall>()];
    PerimeterContourBuilder.BuildResult result =
        PerimeterContourBuilder.Build(perimeter, allWalls, view, logger);

    if (result.Lines.Count == 0)
    {
        LogDebugContourSummary(result, 0, logger);
        return DrawFallbackDimensionLines(view, perimeter.Elements, collected, perimeter.Grid, logger);
    }

    int drawn = DrawContour(view, result.Lines, logger);
    LogDebugContourSummary(result, drawn, logger);
    return drawn;
}
```

Update the debug summary template by inserting `сегментов={Segments}` after `стен={Walls}` and pass `result.Graph.SourceSegments` in the matching argument position.

In `PlanDimensionCoordinator.Execute`, replace the finder call with:

```csharp
PerimeterFindResult perimeterResult = PerimeterElementFinder.FindPerimeterElements(collected, logger);
List<Element> perimeter = perimeterResult.Elements;
GridFloodFill? grid = perimeterResult.Grid;
```

Replace the debug call with:

```csharp
_ = PerimeterDimensionService.DrawDebugLines(view, perimeterResult, collected, logger);
```

Keep the production `CreateChains` call unchanged; it continues to receive `perimeter` and `grid`.

- [ ] **Step 7: Format and build the three compatibility configurations**

Run:

```powershell
dotnet format whitespace RevitBIMFusion.sln --no-restore
dotnet build RevitBIMFusion.sln -c Debug.R19
dotnet build RevitBIMFusion.sln -c Debug.R23
dotnet build RevitBIMFusion.sln -c Debug.R26
```

Expected: all three builds succeed with no compile errors. If a build reports PolySharp `Index`/`Range` errors, fix `Directory.Build.targets`; do not rewrite modern syntax.

- [ ] **Step 8: Run topology tests**

Run:

```powershell
dotnet test AutoDimensionTopology.Tests\AutoDimensionTopology.Tests.csproj -c Release
```

Expected: PASS.

- [ ] **Step 9: Stage, inspect with GitNexus, and commit**

Run:

```powershell
git add -- AutoDimensionModule/Services/PerimeterFindResult.cs AutoDimensionModule/Services/PerimeterElementFinder.cs AutoDimensionModule/Services/PerimeterContourBuilder.cs AutoDimensionModule/Services/PerimeterDimensionService.cs AutoDimensionModule/Core/PlanDimensionCoordinator.cs
```

Run GitNexus:

```text
detect_changes({ repo: "RevitBIMFusion", scope: "staged" })
```

Expected: AutoDimension perimeter selection/debug processes are affected; room processes are absent.

Run:

```powershell
git commit -m "fix(AutoDimension): reuse curved wall topology"
```

---

### Task 3: Build facade lines locally for curved-wall chords

**Files:**
- Modify: `AutoDimensionModule/Services/PerimeterContourBuilder.cs:277`

**Interfaces:**
- Consumes: `TopologyCycle` containing multiple edges with one curved wall `SourceId`.
- Produces: one `FacadeSide` per chord, each with its own local origin and direction.
- Preserves: real Revit side-face lookup and cache for straight walls.

- [ ] **Step 1: Run upstream impact for `BuildFacadeSides`**

Run GitNexus:

```text
impact({
  repo: "RevitBIMFusion",
  target: "BuildFacadeSides",
  file_path: "AutoDimensionModule/Services/PerimeterContourBuilder.cs",
  direction: "upstream"
})
```

Expected: HIGH risk limited to facade contour construction, debug drawing and coordinator execution. Report it before editing.

- [ ] **Step 2: Separate linear-wall face lookup from curved chord fallback**

Inside `BuildFacadeSides`, replace the face-center selection block with:

```csharp
XYZ graphStart = ToXyz(oriented.Start);
XYZ graphEnd = ToXyz(oriented.End);
XYZ faceCenter;

if (wall.Location is not LocationCurve { Curve: Line axis })
{
    XYZ midpoint = graphStart + ((graphEnd - graphStart) * 0.5);
    faceCenter = midpoint + (outward * (wall.Width * 0.5));
    axisFallbacks++;
}
else if (faceCenters.TryGetValue(key, out XYZ? cachedFaceCenter))
{
    faceCenter = cachedFaceCenter;
}
else if (!WallFaceReferenceHelper.TryGetFacadeFaceByOutwardAxis(
             wall,
             outward,
             out _,
             out faceCenter))
{
    faceCenter = axis.Evaluate(0.5, true) + (outward * (wall.Width * 0.5));
    axisFallbacks++;
    faceCenters.Add(key, faceCenter);
}
else
{
    faceCenters.Add(key, faceCenter);
}

var facadeOrigin = new XYZ(faceCenter.X, faceCenter.Y, view.Origin.Z);
sides.Add(new FacadeSide(wall, facadeOrigin, direction, graphStart, graphEnd));
```

This deliberately bypasses the per-wall `faceCenters` cache for non-linear walls. Every chord must have its own local midpoint and tangent-parallel facade line.

- [ ] **Step 3: Verify formatting, tests, and all target frameworks**

Run:

```powershell
dotnet format whitespace RevitBIMFusion.sln --no-restore
dotnet test AutoDimensionTopology.Tests\AutoDimensionTopology.Tests.csproj -c Release
dotnet build RevitBIMFusion.sln -c Debug.R19
dotnet build RevitBIMFusion.sln -c Debug.R23
dotnet build RevitBIMFusion.sln -c Debug.R26
git diff --check
```

Expected: every command succeeds.

- [ ] **Step 4: Stage, inspect with GitNexus, and commit**

Run:

```powershell
git add -- AutoDimensionModule/Services/PerimeterContourBuilder.cs
```

Run GitNexus:

```text
detect_changes({ repo: "RevitBIMFusion", scope: "staged" })
```

Expected: only the facade/debug-contour path is newly affected.

Run:

```powershell
git commit -m "fix(AutoDimension): offset curved facade chords locally"
```

---

### Task 4: Update the perimeter contract and run final verification

**Files:**
- Modify: `AutoDimensionModule/AGENTS.md:17-28`
- Modify: `Docs/AutoDimension.md:51-70`
- Modify: `Docs/AutoDimension.md:224-240`
- Modify: `Docs/superpowers/specs/2026-07-31-perimeter-planar-exterior-contour-design.md:51-70`

**Interfaces:**
- Documents: `PerimeterFindResult`, single topology pass, curve tessellation, area-first selection and fallback order.
- Removes: statements that the topology contour accepts only straight walls.

- [ ] **Step 1: Update module documentation with the implemented pipeline**

In `AutoDimensionModule/AGENTS.md`, describe:

```text
PerimeterElementFinder — grid evidence + one topology build from all tessellated wall curves;
                         returns PerimeterFindResult for selection, production and debug reuse
PerimeterContourBuilder — consumes the existing TopologyBuildResult;
                          straight walls use Revit facade faces;
                          curved walls use local chord facade offsets
```

In `Docs/AutoDimension.md`, state these exact invariants:

```text
- Flood-fill classification is evidence and fallback, not the final wall filter when topology succeeds.
- Every Wall.LocationCurve is tessellated once by PerimeterElementFinder.
- The main exterior cycle is selected by absolute area, candidate length, then SourceId.
- Wall.Id values from the selected cycle define the wall portion of the perimeter result.
- PerimeterContourBuilder reuses the finder topology and does not rebuild it.
```

Update the older planar-contour design so its input and non-goals no longer claim that curved walls remain outside topology.

- [ ] **Step 2: Verify documentation and workspace cleanliness**

Run:

```powershell
rg -n \"all straight walls|только прямолиней|Криволинейные стены остаются вне|support.*curv\" AutoDimensionModule/AGENTS.md Docs/AutoDimension.md Docs/superpowers/specs/2026-07-31-perimeter-planar-exterior-contour-design.md
git diff --check
```

Expected: no active statement contradicts curved-wall topology support; `git diff --check` succeeds.

- [ ] **Step 3: Run the final verification suite**

Run:

```powershell
dotnet test AutoDimensionTopology.Tests\AutoDimensionTopology.Tests.csproj -c Release
dotnet format whitespace RevitBIMFusion.sln --verify-no-changes --no-restore
dotnet build RevitBIMFusion.sln -c Debug.R19
dotnet build RevitBIMFusion.sln -c Debug.R23
dotnet build RevitBIMFusion.sln -c Debug.R26
git diff --check
```

Expected: all tests, formatting checks and builds succeed.

- [ ] **Step 4: Stage documentation and run final change detection**

Run:

```powershell
git add -- AutoDimensionModule/AGENTS.md Docs/AutoDimension.md Docs/superpowers/specs/2026-07-31-perimeter-planar-exterior-contour-design.md
```

Run GitNexus:

```text
detect_changes({ repo: "RevitBIMFusion", scope: "staged" })
detect_changes({ repo: "RevitBIMFusion", scope: "compare", base_ref: "master" })
```

Expected:

```text
- changed symbols are confined to perimeter selection, topology face choice and debug facade construction;
- affected processes are AutoDimension perimeter flows;
- RoomDimensionService and export/worker flows are absent;
- no unexpected HIGH/CRITICAL symbol appears beyond the pre-approved contour blast radius.
```

- [ ] **Step 5: Commit documentation**

Run:

```powershell
git commit -m "docs(AutoDimension): document curved perimeter topology"
```

- [ ] **Step 6: Record the Revit acceptance check**

On a representative active floor plan, run the command in debug mode and verify:

```text
1. The selected elements contain the curved exterior walls and exclude internal partitions.
2. The red contour follows curved walls as a closed polyline.
3. Deep concavities and T-junctions remain on the correct boundary.
4. The log reports geometry=Facade or the documented Axis fallback.
5. floodWalls may exceed topology walls, but selected perimeter walls match the winning cycle.
```

Repeat with `PlanDimensionOptions.Production` and verify perimeter dimensions use the same wall set. Room dimensions must remain unchanged.

---

## Plan Self-Review

- Spec coverage: curve tessellation, area-first selection, one topology result, facade fallback, production reuse, room isolation, documentation and three-target verification are all assigned to tasks.
- Type consistency: `PerimeterFindResult` is created in Task 2 and the same six properties are consumed by finder, contour builder, service and coordinator.
- Scope: no Alpha Shapes, native dependency, polygon union, custom tessellator or room change is included.
- Testability: the graph behavior is covered in the pure topology project; Revit adapter behavior is verified by three builds and the explicit Revit acceptance check.
