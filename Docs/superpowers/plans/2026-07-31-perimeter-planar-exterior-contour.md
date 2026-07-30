# Planar Exterior Perimeter Contour Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Строить один устойчивый замкнутый красный контур сложного здания по наружным фасадным граням, исключая внутренние ветви и не требуя offset 1000 мм.

**Architecture:** `PerimeterContourBuilder` передаёт все прямолинейные стены в чистый `AutoDimensionTopology`. Чистый модуль выполняет planar noding, контактную стыковку, удаление тупиков и graph bridges, перечисляет half-edge грани и выбирает внешнюю boundary-компоненту основного здания. Revit-адаптер переносит найденный цикл на фасад; при отказе использует замкнутый осевой цикл.

**Tech Stack:** C#, `netstandard2.0`, `net47`, `net48`, `net8.0-windows`, Autodesk Revit API, xUnit.

## Global Constraints

- Не изменять `PerimeterDimensionService.CreateChains`, production-размеры периметра и room-размеры.
- Не добавлять polygon boolean и новые NuGet-зависимости.
- Сохранить поддержку Revit 2019–2026 и единый современный синтаксис C# через PolySharp.
- Красный фасадный контур строить без `PerimeterOffsetMm = 1000.0`.
- Криволинейные стены оставлять существующему fallback.
- Не рисовать частичный контур: ошибка одной стороны откатывает всю `SubTransaction`.
- Перед редактированием каждого существующего символа выполнить GitNexus `impact(..., direction: "upstream")`.
- HIGH-risk символы `TopologyBuilder.Build`, `BuildGraph`, `FindCycles`, `PerimeterContourBuilder.Build`, `BuildExteriorPieces` и `BuildFacadeContour` уже выявлены; перед правкой явно сверить прямых callers.
- Перед каждым commit выполнить GitNexus `detect_changes()`.
- Все комментарии в коде писать на русском и только для объяснения причин.

---

## File Map

- Create `AutoDimensionTopology/TopologyInputSegment.cs` — входной сегмент с признаком существующего периметра.
- Create `AutoDimensionTopology/PlanarGraph.cs` — внутренние node/edge структуры и provenance.
- Create `AutoDimensionTopology/PlanarGraphBuilder.cs` — X/T/L/collinear noding и контактные соединения.
- Create `AutoDimensionTopology/TopologyFaceFinder.cs` — degree-1 peeling, Tarjan bridges, half-edge обход и выбор основной внешней границы.
- Modify `AutoDimensionTopology/TopologyBuilder.cs` — короткая orchestration-точка нового pipeline.
- Modify `AutoDimensionTopology/TopologyStats.cs` — новая диагностика planar pipeline.
- Modify `AutoDimensionTopology.Tests/TopologyBuilderTests.cs` — сложные чистые regression-тесты.
- Modify `AutoDimensionModule/Services/PerimeterContourBuilder.cs` — передача всех стен, фасад без offset, осевой fallback.
- Modify `AutoDimensionModule/Services/PerimeterDimensionService.cs` — компактная сводка новых счётчиков и пустой результат без offset.
- Modify `AutoDimensionModule/AGENTS.md` — описание нового topology-first debug-пути.
- Modify `Docs/AutoDimension.md` — пользовательское поведение и fallback.
- Modify `Docs/superpowers/specs/2026-07-31-perimeter-planar-exterior-contour-design.md` — зафиксировать итоговые имена `TopologyInputSegment`, `ContourGeometry` и новых счётчиков.

---

### Task 1: Planar noding и контактно-безопасный граф

**Files:**
- Create: `AutoDimensionTopology/TopologyInputSegment.cs`
- Create: `AutoDimensionTopology/PlanarGraph.cs`
- Create: `AutoDimensionTopology/PlanarGraphBuilder.cs`
- Modify: `AutoDimensionTopology/TopologyBuilder.cs:8-67`
- Test: `AutoDimensionTopology.Tests/TopologyBuilderTests.cs`

**Interfaces:**
- Consumes: `TopologySegment`, `TopologyBuildOptions`.
- Produces: `TopologyInputSegment(TopologySegment Segment, bool IsPerimeterCandidate)`.
- Produces: `PlanarGraphBuilder.Build(IReadOnlyList<TopologyInputSegment> input, TopologyBuildOptions options)`.
- Produces: внутренний `PlanarGraph` с canonical nodes, atomic edges и provenance.

- [x] **Step 1: Выполнить impact перед изменением Build**

Run GitNexus:

```text
impact({
  target: "Build",
  file_path: "AutoDimensionTopology/TopologyBuilder.cs",
  kind: "Method",
  direction: "upstream",
  includeTests: true
})
```

Expected: прямые callers — `PerimeterContourBuilder.Build` и тесты; risk `HIGH`. Не менять production `CreateChains`.

- [x] **Step 2: Добавить входной DTO**

Create `AutoDimensionTopology/TopologyInputSegment.cs`:

```csharp
namespace AutoDimensionTopology;

/// <summary>Геометрический сегмент и доказательство его принадлежности существующему периметру.</summary>
public sealed class TopologyInputSegment
{
    public TopologyInputSegment(TopologySegment segment, bool isPerimeterCandidate)
    {
        Segment = segment;
        IsPerimeterCandidate = isPerimeterCandidate;
    }

    public TopologySegment Segment { get; }

    public bool IsPerimeterCandidate { get; }
}
```

- [x] **Step 3: Написать failing tests для noding и ложного snap**

Добавить helpers:

```csharp
private static TopologyInputSegment Input(long id, double startX, double startY, double endX, double endY, bool isPerimeter = true) =>
    new(Segment(id, startX, startY, endX, endY), isPerimeter);

private static IReadOnlyList<TopologyInputSegment> InputRectangle() =>
[
    Input(0, 0, 0, 4000, 0),
    Input(1, 4000, 0, 4000, 3000),
    Input(2, 4000, 3000, 0, 3000),
    Input(3, 0, 3000, 0, 0),
];
```

Добавить тесты:

```csharp
[Fact]
public void BuildsCycleAcrossSmallLContactGap()
{
    IReadOnlyList<TopologyInputSegment> segments =
    [
        Input(0, 0, 0, 3975, 0),
        Input(1, 4000, 25, 4000, 3000),
        Input(2, 4000, 3000, 0, 3000),
        Input(3, 0, 3000, 0, 0),
    ];

    TopologyBuildResult result = TopologyBuilder.Build(segments, Options(), OutsideRectangle);

    Assert.NotNull(result.ExteriorCycle);
    Assert.Equal(4, result.ExteriorCycle!.Edges.Count);
}

[Fact]
public void DoesNotJoinCloseParallelWalls()
{
    IReadOnlyList<TopologyInputSegment> segments =
    [
        .. InputRectangle(),
        Input(10, 200, 100, 3800, 100, false),
    ];

    TopologyBuildResult result = TopologyBuilder.Build(segments, Options(), OutsideRectangle);

    Assert.NotNull(result.ExteriorCycle);
    Assert.DoesNotContain(result.ExteriorCycle!.Edges, edge => edge.Segment.SourceId == 10);
}

[Fact]
public void SplitsCrossingAndTJunctionsDeterministically()
{
    IReadOnlyList<TopologyInputSegment> segments =
    [
        .. InputRectangle(),
        Input(10, 2000, 0, 2000, 2000, false),
        Input(11, 1000, 1500, 3000, 1500, false),
    ];

    TopologyBuildResult result = TopologyBuilder.Build(segments, Options(), OutsideRectangle);

    Assert.NotNull(result.ExteriorCycle);
    Assert.Equal(4, result.ExteriorCycle!.Edges.Count);
}
```

- [x] **Step 4: Запустить tests и подтвердить ожидаемый compile failure**

Run:

```powershell
dotnet test AutoDimensionTopology.Tests\AutoDimensionTopology.Tests.csproj -c Release
```

Expected: FAIL, потому что `TopologyBuilder.Build` ещё принимает `IReadOnlyList<TopologySegment>`.

- [x] **Step 5: Реализовать внутреннюю модель planar graph**

Create `AutoDimensionTopology/PlanarGraph.cs` с точными ответственностями:

```csharp
namespace AutoDimensionTopology;

internal enum PlanarEdgeProvenance
{
    Source,
    Contact,
    GapBridge
}

internal sealed class PlanarNode(TopologyPoint point, int index)
{
    public TopologyPoint Point { get; } = point;
    public int Index { get; } = index;
    public List<PlanarEdge> Edges { get; } = new();
}

internal sealed class PlanarEdge(TopologyInputSegment input, PlanarNode start, PlanarNode end, PlanarEdgeProvenance provenance)
{
    public TopologyInputSegment Input { get; } = input;
    public PlanarNode Start { get; } = start;
    public PlanarNode End { get; } = end;
    public PlanarEdgeProvenance Provenance { get; } = provenance;
    public bool Active { get; set; } = true;
    public PlanarNode Other(PlanarNode node) => ReferenceEquals(node, Start) ? End : Start;
}

internal sealed record PlanarGraphStats(int Intersections, int AcceptedContacts, int RejectedContacts, int DuplicateEdges);

internal sealed record AtomicInputEdge(TopologyInputSegment Input, TopologyPoint Start, TopologyPoint End, PlanarEdgeProvenance Provenance);

internal sealed class PlanarGraph(List<PlanarNode> nodes, List<PlanarEdge> edges, PlanarGraphStats stats)
{
    public List<PlanarNode> Nodes { get; } = nodes;
    public List<PlanarEdge> Edges { get; } = edges;
    public PlanarGraphStats Stats { get; } = stats;
}
```

Не добавлять public API к внутренним graph-типам.

- [x] **Step 6: Реализовать PlanarGraphBuilder**

Create `AutoDimensionTopology/PlanarGraphBuilder.cs`.

Алгоритм обязан:

```csharp
internal static PlanarGraph Build(IReadOnlyList<TopologyInputSegment> input, TopologyBuildOptions options)
{
    var splitParameters = input.Select(static _ => new List<double> { 0, 1 }).ToArray();

    for (int left = 0; left < input.Count; left++)
    {
        for (int right = left + 1; right < input.Count; right++)
        {
            AddPairEvents(input[left].Segment, input[right].Segment, splitParameters[left], splitParameters[right], options);
        }
    }

    List<AtomicInputEdge> atomicEdges = CreateAtomicEdges(input, splitParameters, options.GeometryEpsilon);
    return CreateGraph(atomicEdges, options);
}
```

`AddPairEvents` должен:

- для непараллельных прямых вычислить параметры пересечения;
- принять X/T-пересечение внутри конечных сегментов;
- принять L-контакт вне сегмента только когда расстояние от пересечения до обоих ближайших концов не больше `VertexMergeTolerance`;
- не принимать пересечение двух удалённых продолжений;
- для коллинеарных отрезков добавить проекции концов, лежащие в пределах другого отрезка;
- не создавать событие для параллельных линий с ненулевым поперечным расстоянием.

`CreateGraph` должен deduplicate по unordered node pair. При дубле выбирать `IsPerimeterCandidate`, затем большую `HalfWidth`, затем меньший `SourceId`.

- [x] **Step 7: Перевести Build на новый вход и временно сохранить существующий поиск циклов**

Изменить сигнатуру:

```csharp
public static TopologyBuildResult Build(IReadOnlyList<TopologyInputSegment> segments, TopologyBuildOptions options, TopologyOutsideProbe outsideProbe)
```

На этом шаге `TopologyBuilder` получает `PlanarGraphBuilder.Build(...)`, а существующие prune/face методы временно адаптируются к `PlanarNode`/`PlanarEdge`. Не сохранять старые `GraphNode`, `GraphEdge`, `NodeIndex` и distance-only `SnapNearbyDegree1Nodes`.

- [x] **Step 8: Запустить topology tests**

Run:

```powershell
dotnet test AutoDimensionTopology.Tests\AutoDimensionTopology.Tests.csproj -c Release
```

Expected: существующие rectangle/bridge tests и три новых теста PASS.

- [x] **Step 9: Проверить diff и commit Task 1**

Run GitNexus `detect_changes({ scope: "unstaged" })`; expected affected surface: `TopologyBuilder.Build` и topology tests, без production dimension flow.

```powershell
git diff --check
git add AutoDimensionTopology AutoDimensionTopology.Tests\TopologyBuilderTests.cs
git commit -m "Build contact-aware planar perimeter graph"
```

---

### Task 2: 2-core, graph bridges и внешняя half-edge грань

**Files:**
- Create: `AutoDimensionTopology/TopologyFaceFinder.cs`
- Modify: `AutoDimensionTopology/TopologyBuilder.cs`
- Modify: `AutoDimensionTopology/TopologyStats.cs`
- Test: `AutoDimensionTopology.Tests/TopologyBuilderTests.cs`

**Interfaces:**
- Consumes: `PlanarGraph`, `TopologyBuildOptions`, `TopologyOutsideProbe`.
- Produces: `TopologyFaceFinder.FindExterior(PlanarGraph graph, TopologyBuildOptions options, TopologyOutsideProbe outsideProbe)`.
- Produces: `TopologyCycle?` основной внешней boundary-компоненты и диагностику.

- [x] **Step 1: Выполнить impact для FindCycles и TopologyStats**

Run GitNexus upstream impact на:

```text
FindCycles @ AutoDimensionTopology/TopologyBuilder.cs
TopologyStats @ AutoDimensionTopology/TopologyStats.cs
```

Expected: HIGH для `FindCycles`; callers ограничены topology Build и debug contour pipeline.

- [x] **Step 2: Добавить failing tests сложной формы и внутренних ветвей**

Добавить:

```csharp
[Fact]
public void KeepsConcaveUShape()
{
    TopologyBuildResult result = TopologyBuilder.Build(ConcaveUShape(), Options(), static (_, _, _) => true);

    Assert.NotNull(result.ExteriorCycle);
    Assert.Equal(8, result.ExteriorCycle!.Edges.Count);
}

[Fact]
public void RemovesMultipleInteriorBranches()
{
    IReadOnlyList<TopologyInputSegment> segments =
    [
        .. InputRectangle(),
        Input(10, 1000, 0, 1000, 2000, false),
        Input(11, 2500, 3000, 2500, 1000, false),
        Input(12, 4000, 1200, 2500, 1200, false),
    ];

    TopologyBuildResult result = TopologyBuilder.Build(segments, Options(), OutsideRectangle);

    Assert.NotNull(result.ExteriorCycle);
    Assert.Equal(4, result.ExteriorCycle!.Edges.Count);
    Assert.All(result.ExteriorCycle.Edges, edge => Assert.True(edge.Segment.SourceId < 10));
}

[Fact]
public void RemovesBridgeToInnerClosedCycle()
{
    IReadOnlyList<TopologyInputSegment> segments =
    [
        .. InputRectangle(),
        Input(10, 4000, 1500, 3200, 1500, false),
        Input(11, 3200, 1000, 2400, 1000, false),
        Input(12, 2400, 1000, 2400, 2000, false),
        Input(13, 2400, 2000, 3200, 2000, false),
        Input(14, 3200, 2000, 3200, 1000, false),
    ];

    TopologyBuildResult result = TopologyBuilder.Build(segments, Options(), OutsideRectangle);

    Assert.NotNull(result.ExteriorCycle);
    Assert.Equal(4, result.ExteriorCycle!.Edges.Count);
    Assert.True(result.Stats.RemovedGraphBridges > 0);
}
```

Добавить shuffle regression:

```csharp
[Fact]
public void ResultDoesNotDependOnInputOrder()
{
    List<TopologyInputSegment> source = [.. ConcaveUShape()];
    string expected = CycleSignature(TopologyBuilder.Build(source, Options(), static (_, _, _) => true).ExteriorCycle!);

    for (int seed = 0; seed < 20; seed++)
    {
        var random = new Random(seed);
        List<TopologyInputSegment> shuffled = [.. source.OrderBy(_ => random.Next())];
        Assert.Equal(expected, CycleSignature(TopologyBuilder.Build(shuffled, Options(), static (_, _, _) => true).ExteriorCycle!));
    }
}

private static IReadOnlyList<TopologyInputSegment> ConcaveUShape() =>
[
    Input(0, 0, 0, 6000, 0),
    Input(1, 6000, 0, 6000, 5000),
    Input(2, 6000, 5000, 4000, 5000),
    Input(3, 4000, 5000, 4000, 2000),
    Input(4, 4000, 2000, 2000, 2000),
    Input(5, 2000, 2000, 2000, 5000),
    Input(6, 2000, 5000, 0, 5000),
    Input(7, 0, 5000, 0, 0),
];

private static string CycleSignature(TopologyCycle cycle) =>
    string.Join(",", cycle.Edges.Select(static edge => edge.Segment.SourceId));
```

- [x] **Step 3: Запустить tests и увидеть failures**

Run:

```powershell
dotnet test AutoDimensionTopology.Tests\AutoDimensionTopology.Tests.csproj -c Release
```

Expected: минимум тест внутреннего замкнутого цикла FAIL, потому что degree-1 pruning не удаляет bridge между двумя циклами.

- [x] **Step 4: Реализовать TopologyFaceFinder**

Create `AutoDimensionTopology/TopologyFaceFinder.cs` со следующими фазами:

```csharp
internal sealed record OrientedPlanarEdge(PlanarEdge Edge, PlanarNode Start, PlanarNode End);

internal sealed class FaceCycle(IReadOnlyList<OrientedPlanarEdge> edges, double area, double perimeterCandidateLength)
{
    public IReadOnlyList<OrientedPlanarEdge> Edges { get; } = edges;
    public double Area { get; } = area;
    public double PerimeterCandidateLength { get; } = perimeterCandidateLength;
    public long MinSourceId { get; } = edges.Min(static edge => edge.Edge.Input.Segment.SourceId);
}

internal sealed record FaceSearchStats(int PrunedEdges, int RemovedGraphBridges, int AddedGapBridges, int FaceCount, int GridDisagreements);

internal sealed class FaceSearchResult(FaceCycle? exterior, FaceSearchStats stats)
{
    public FaceCycle? Exterior { get; } = exterior;
    public FaceSearchStats Stats { get; } = stats;

    public TopologyCycle? ToTopologyCycle()
    {
        if (Exterior is null)
        {
            return null;
        }

        List<TopologyOrientedEdge> edges =
        [
            .. Exterior.Edges.Select(static edge => new TopologyOrientedEdge(
                edge.Edge.Input.Segment,
                edge.Start.Point,
                edge.End.Point))
        ];
        return new TopologyCycle(edges, Exterior.Area);
    }
}

internal static FaceSearchResult FindExterior(PlanarGraph graph, TopologyBuildOptions options, TopologyOutsideProbe outsideProbe)
{
    int addedGapBridges = AddSafeCollinearGapBridges(graph, options, outsideProbe);
    int pruned = PruneDegreeOneEdges(graph);
    int removedBridges = RemoveGraphBridges(graph);
    List<FaceCycle> faces = EnumerateFaces(graph, options.GeometryEpsilon);
    FaceCycle? exterior = SelectMainExterior(faces, outsideProbe, options);
    int gridDisagreements = CountGridDisagreements(exterior, outsideProbe, options);
    return new FaceSearchResult(
        exterior,
        new FaceSearchStats(pruned, removedBridges, addedGapBridges, faces.Count, gridDisagreements));
}
```

`AddSafeCollinearGapBridges` переносит существующие проверки длины, пересечений и одной Outside-стороны без ослабления.

`RemoveGraphBridges` реализовать Tarjan DFS с `discovery[]`, `low[]`, `parentEdge`; ребро является bridge, когда `low[child] > discovery[parent]`.

`EnumerateFaces`:

- создаёт два half-edge ключа для каждого активного ребра;
- сортирует исходящие рёбра по `atan2`;
- successor выбирает ближайшее clockwise ребро относительно reverse incoming;
- помечает посещённым только закрытый локальный обход;
- сохраняет signed area и длину `IsPerimeterCandidate` рёбер.

`SelectMainExterior`:

- рассматривает clockwise/negative-area boundary-компоненты;
- сортирует по убыванию candidate length;
- затем по убыванию абсолютной площади;
- затем по минимальному `SourceId`;
- Outside-пробы записывает в диагностику, но не использует как hard rejection.
- выбранный цикл вращается к ребру с минимальными `(Start.X, Start.Y, SourceId)`, чтобы shuffle входа не менял порядок результата.

- [x] **Step 5: Упростить TopologyBuilder до orchestration**

`TopologyBuilder.Build` должен выполнять только:

```csharp
PlanarGraph graph = PlanarGraphBuilder.Build(segments, options);
FaceSearchResult search = TopologyFaceFinder.FindExterior(graph, options, outsideProbe);
TopologyStats stats = TopologyStats.From(graph, search);
return new TopologyBuildResult(search.ToTopologyCycle(), stats);
```

Удалить старые nested graph classes, distance snap, старый `FindCycles`, equivalent-cycle suppression и Outside-majority selection.

- [x] **Step 6: Обновить TopologyStats**

Сохранить используемые совместимые свойства и добавить:

```csharp
public int PlanarIntersections { get; }
public int AcceptedContacts { get; }
public int RejectedContacts { get; }
public int RemovedGraphBridges { get; }
public int CyclicComponents { get; }
public int GridDisagreements { get; }
```

Добавить factory:

```csharp
internal static TopologyStats From(PlanarGraph graph, FaceSearchResult search) =>
    new(
        graph.Stats,
        search.Stats,
        search.Exterior is null ? 0 : 1);
```

Конструктор `TopologyStats` принимает три параметра: `PlanarGraphStats`, `FaceSearchStats`, `int exteriorCycles`; свойства разворачивают значения этих DTO без constructor signature больше пяти параметров.

Удалить свойства старых фаз, если после адаптера и логов у них нет читателей. Не оставлять мёртвую диагностику.

- [x] **Step 7: Запустить topology suite**

Run:

```powershell
dotnet test AutoDimensionTopology.Tests\AutoDimensionTopology.Tests.csproj -c Release
```

Expected: все старые и новые tests PASS; результат shuffle одинаков для всех 20 seed.

- [x] **Step 8: Detect changes и commit Task 2**

Run GitNexus `detect_changes({ scope: "unstaged" })`; проверить только topology flow и tests.

```powershell
git diff --check
git add AutoDimensionTopology AutoDimensionTopology.Tests\TopologyBuilderTests.cs
git commit -m "Select unbounded perimeter face deterministically"
```

---

### Task 3: Revit-адаптер по всем стенам, фасад без offset и осевой fallback

**Files:**
- Modify: `AutoDimensionModule/Services/PerimeterContourBuilder.cs`
- Modify: `AutoDimensionModule/Services/PerimeterDimensionService.cs`
- Test: `AutoDimensionTopology.Tests/TopologyBuilderTests.cs`

**Interfaces:**
- Consumes: `TopologyBuilder.Build(IReadOnlyList<TopologyInputSegment>, TopologyBuildOptions, TopologyOutsideProbe)`.
- Produces: фасадный `BuildResult` с `OffsetMm == 0`.
- Produces: замкнутый осевой contour при отказе фасадной геометрии.

- [x] **Step 1: Выполнить impact для всех изменяемых adapter symbols**

Run GitNexus upstream impact на:

```text
PerimeterContourBuilder.Build
BuildExteriorPieces
BuildFacadeContour
BuildFacadeSides
OffsetClosedContour
HasOutsideMajority
PerimeterDimensionService.DrawDebugLines
LogDebugContourSummary
```

Если любой новый symbol имеет CRITICAL risk, остановиться и предупредить пользователя. Ожидаемый risk для debug pipeline — HIGH.

- [x] **Step 2: Передавать все прямолинейные стены**

В `PerimeterContourBuilder.Build` заменить `BuildExteriorPieces` на один input на ось:

```csharp
var candidateIds = new HashSet<ElementId>(candidateWalls.Select(static wall => wall.Id));
List<WallAxis> axes = CollectAxes(allWalls);
List<TopologyInputSegment> topologySegments =
[
    .. axes.Select(axis => new TopologyInputSegment(
        new TopologySegment(
            GetRawElementId(axis.Wall.Id),
            new TopologyPoint(axis.Line.GetEndPoint(0).X, axis.Line.GetEndPoint(0).Y),
            new TopologyPoint(axis.Line.GetEndPoint(1).X, axis.Line.GetEndPoint(1).Y),
            new TopologyPoint(axis.Perpendicular.X, axis.Perpendicular.Y),
            axis.Wall.Width * 0.5),
        candidateIds.Contains(axis.Wall.Id)))
];
```

Удалить `AxisPiece`, `SplitPoint`, `BuildExteriorPieces`, `IsMicroPieceExterior`, `CreateAxisPiece`, `BuildSplitPoints`, `AddIntersectionParameters` и `AddProjectedParameter`. Planar noding имеет один источник истины в чистом модуле.

- [x] **Step 3: Строить фасад без offset**

После получения `ExteriorCycle`:

```csharp
Dictionary<long, Wall> wallsById = allWalls.ToDictionary(wall => GetRawElementId(wall.Id));
List<Line> facadeContour = BuildFacadeContour(topology.ExteriorCycle, wallsById, view, vertexTolerance, logger);

if (IsValidContour(facadeContour, vertexTolerance))
{
    LogGridDisagreement(facadeContour, outsideGrid, logger);
    return new BuildResult(facadeContour, graphStats, facadeContour.Count, ContourGeometry.Facade);
}
```

Не вызывать `OffsetClosedContour`. Удалить ставшие неиспользуемыми offset-only методы.

- [x] **Step 4: Добавить fallback наружной грани стены**

В `BuildFacadeSides`, если `WallFaceReferenceHelper.TryGetFacadeFaceByOutwardAxis` вернул `false`, вычислять:

```csharp
XYZ axisMidpoint = ((LocationCurve)wall.Location).Curve.Evaluate(0.5, true);
XYZ facadeOrigin = axisMidpoint + (outward * (wall.Width * 0.5));
```

Считать такой участок `FacadeAxisFallbacks++`; не завершать весь contour пустым результатом.

- [x] **Step 5: Добавить замкнутый осевой fallback**

Реализовать:

```csharp
private static List<Line> BuildAxisContour(TopologyCycle cycle, View view, double tolerance, ILogger? logger)
```

Метод преобразует oriented topology edges в `FacadeSide` с origin на оси, объединяет последовательные коллинеарные стороны и вызывает общий `BuildContourFromFacadeSides`.

Если фасадный contour невалиден:

```csharp
List<Line> axisContour = BuildAxisContour(topology.ExteriorCycle, view, vertexTolerance, logger);
bool isAxisClosed = IsValidContour(axisContour, vertexTolerance);
return isAxisClosed
    ? new BuildResult(axisContour, graphStats, axisContour.Count, ContourGeometry.Axis)
    : new BuildResult([], graphStats, 0, ContourGeometry.None);
```

`BuildResult` не получает дополнительные bool-параметры. Использовать следующий точный контракт:

```csharp
internal sealed record GraphStats(int CandidateWalls, int SourceWalls, TopologyStats Topology, int FacadeAxisFallbacks);

internal enum ContourGeometry
{
    None,
    Facade,
    Axis
}

internal sealed record BuildResult(List<Line> Lines, GraphStats Graph, int SelectedSides, ContourGeometry Geometry);
```

`OffsetMm` удаляется из debug result; `IsClosed` вычисляется как `Geometry != ContourGeometry.None`.

- [x] **Step 6: Обновить логирование**

`LogDebugContourSummary` должен логировать:

```text
стен, planar-узлов, контактов, удалённых ветвей, graph bridges,
граней, циклических компонент, grid disagreements, сторон,
geometry=Facade|Axis|None, нарисовано/всего
```

Не логировать `offset`.

- [x] **Step 7: Собрать adapter projects**

Run:

```powershell
dotnet build AutoDimensionModule\AutoDimensionModule.csproj -c Debug.R23
dotnet build AutoDimensionModule\AutoDimensionModule.csproj -c Debug.R26
```

Expected: обе сборки PASS без warnings.

- [x] **Step 8: Detect changes и commit Task 3**

Run GitNexus `detect_changes({ scope: "unstaged" })`. Подтвердить, что `CreateChains`, room services и production dimension flow отсутствуют в changed symbols.

```powershell
git diff --check
git add AutoDimensionModule\Services\PerimeterContourBuilder.cs AutoDimensionModule\Services\PerimeterDimensionService.cs
git commit -m "Draw stable facade contour without debug offset"
```

---

### Task 4: Документация и полная регрессия

**Files:**
- Modify: `AutoDimensionModule/AGENTS.md`
- Modify: `Docs/AutoDimension.md`
- Modify: `Docs/superpowers/specs/2026-07-31-perimeter-planar-exterior-contour-design.md`
- Modify: `Docs/superpowers/plans/2026-07-31-perimeter-planar-exterior-contour.md`

**Interfaces:**
- Consumes: итоговые типы и счётчики Tasks 1–3.
- Produces: актуальные документы и проверенный multi-target build.

- [x] **Step 1: Обновить документацию**

Зафиксировать:

- topology получает все прямолинейные стены;
- planar noding и contact-aware joins заменили grid prefilter и distance-only snap;
- degree-1 и graph-bridge removal исключают внутренние ветви;
- выбирается внешняя half-edge грань;
- debug contour проходит по фасаду без 1000-мм offset;
- axis fallback остаётся замкнутым;
- production dimensions не изменены.

- [x] **Step 2: Self-review кода по STYLEGUIDE**

Проверить:

```powershell
rg -n "TODO|FIXME|catch \\(Exception\\)|#nullable|async void" AutoDimensionTopology AutoDimensionModule
dotnet format whitespace RevitBIMFusion.sln --verify-no-changes --no-restore
git diff --check
```

Expected: нет новых TODO/FIXME, голого `catch (Exception)`, локального nullable и async void; format/diff checks PASS.

Result: изменённые C#-файлы проходят scoped whitespace check и `git diff --check`; full-solution whitespace
остаётся красным на ранее существующих `PlanDebugLineHelper.cs`, `GridFloodFill.cs` и
`RoomBoundaryCollector.cs`, которые не относятся к этой задаче и не форматировались.

- [x] **Step 3: Выполнить чистые tests**

```powershell
dotnet test AutoDimensionTopology.Tests\AutoDimensionTopology.Tests.csproj -c Release
```

Expected: все topology tests PASS.

Result: 11/11 tests PASS, включая red→green regression детерминированного выбора gap-bridge donor.

- [x] **Step 4: Выполнить cross-Revit builds**

```powershell
dotnet build RevitBIMFusion.sln -c Debug.R19
dotnet build RevitBIMFusion.sln -c Debug.R23
dotnet build RevitBIMFusion.sln -c Debug.R26
```

Expected: все доступные targeting packs собираются без errors. Если отсутствует локальный .NET Framework targeting pack, записать точную внешнюю причину и сохранить успешные R23/R26 результаты.

Result: `Debug.R23` и `Debug.R26` — 0 warnings / 0 errors. `Debug.R19`: topology-проект собран,
полная solution заблокирована внешней `MSB3644` — на машине отсутствует .NET Framework 4.7
Targeting Pack.

- [x] **Step 5: Финальный GitNexus regression review**

Run:

```text
detect_changes({
  scope: "compare",
  base_ref: "master",
  repo: "RevitBIMFusion"
})
```

Expected: изменены только topology module/tests, debug contour adapter и документы. Production `CreateChains` и room execution flows не затронуты.

Result: свежий индекс подтверждает LOW risk для финальной правки и отсутствие затронутых процессов;
compare с `master` включает более раннюю историю ветки, но фактический diff реализации
`c15136f..HEAD` не меняет `CreateChains` и `BuildEvaluations`.

- [x] **Step 6: Финальный commit**

```powershell
git add AutoDimensionModule\AGENTS.md Docs\AutoDimension.md Docs\superpowers\specs\2026-07-31-perimeter-planar-exterior-contour-design.md Docs\superpowers\plans\2026-07-31-perimeter-planar-exterior-contour.md
git commit -m "Document planar perimeter contour pipeline"
```

После commit повторить `git status --short`; expected: empty.
