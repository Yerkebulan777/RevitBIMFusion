# Contour Topology Module Implementation Plan

> **Для исполнителя:** план выполнен task-by-task; чекбоксы ниже показывают фактический статус.

**Goal:** Вынести чистую 2D-топологию debug-контура из Revit-зависимого кода, чтобы граф, мосты и обход циклов тестировались без запуска Revit.

**Architecture:** Новый `AutoDimensionTopology` module будет принимать наружные 2D-сегменты и callback проб Outside, а возвращать выбранный цикл и диагностические счётчики. `PerimeterContourBuilder` останется Revit adapter: он соберёт стены и grid-пробы, преобразует их в topology input, преобразует выбранный цикл обратно в фасадные Revit-линии. Production `CreateChains` не меняется.

**Tech Stack:** C#, `netstandard2.0`, Revit API adapter, xUnit on `net8.0`, existing Debug.R23/Debug.R26 configurations.

## Global Constraints

- Не менять `PerimeterDimensionService.CreateChains` и production dimension flow.
- Сохранить пороги: `ContourVertexMergeMm = 300.0`, `ContourGapBridgeMm = 1500.0`.
- Не передавать `Autodesk.Revit.DB` типы в `AutoDimensionTopology`.
- Callback Outside должен получать точку, направление пробы и половину ширины донора; adapter сам применяет `GridFloodFill.ProbeOffset`.
- Сохранить fallback независимых наружных линий при отказе замкнутого контура.
- Сохранять один синтаксис C# для net47/net48/net8.0; использовать PolySharp только в существующих Revit-проектах.

---

### Task 1: Создать чистый topology module и тестовый проект

**Files:**
- Create: `AutoDimensionTopology/AutoDimensionTopology.csproj`
- Create: `AutoDimensionTopology/TopologyPoint.cs`
- Create: `AutoDimensionTopology/TopologySegment.cs`
- Create: `AutoDimensionTopology/TopologyBuildOptions.cs`
- Create: `AutoDimensionTopology/TopologyOutsideProbe.cs`
- Create: `AutoDimensionTopology/TopologyOrientedEdge.cs`
- Create: `AutoDimensionTopology/TopologyCycle.cs`
- Create: `AutoDimensionTopology/TopologyStats.cs`
- Create: `AutoDimensionTopology/TopologyBuildResult.cs`
- Create: `AutoDimensionTopology/TopologyBuilder.cs`
- Create: `AutoDimensionTopology.Tests/AutoDimensionTopology.Tests.csproj`
- Create: `AutoDimensionTopology.Tests/TopologyBuilderTests.cs`
- Modify: `Directory.Packages.props`
- Modify: `RevitBIMFusion.sln`

**Interfaces:**
- Produces `TopologyBuilder.Build(IReadOnlyList<TopologySegment> segments, TopologyBuildOptions options, TopologyOutsideProbe outsideProbe)`.
- `TopologyOutsideProbe(TopologyPoint point, TopologyPoint normal, double halfWidth)` returns whether the adapter-side probe is Outside.
- `TopologyBuildResult` exposes `ExteriorCycle` and `Stats`; no Revit types.

- [x] **Step 1: Add the pure project**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>netstandard2.0</TargetFramework>
    <AssemblyName>AutoDimensionTopology</AssemblyName>
    <RootNamespace>AutoDimensionTopology</RootNamespace>
  </PropertyGroup>
</Project>
```

- [x] **Step 2: Add immutable 2D input/output models**

`TopologyPoint` contains `X`, `Y`, `Length`, `Normalize`, `Dot`, `Cross`, `DistanceTo`, `Negate`, `+`, `-`, and scalar multiplication. `TopologySegment` contains `SourceId`, `Start`, `End`, `Perpendicular`, and `HalfWidth`. `TopologyBuildOptions` contains `VertexMergeTolerance`, `MaxBridgeGap`, `CellSize`, and `GeometryEpsilon`. `TopologyBuildResult` contains the selected `TopologyCycle?` and graph counters.

- [x] **Step 3: Add xUnit project referencing only the pure module**

Add `Microsoft.NET.Test.Sdk`, `xunit`, and `xunit.runner.visualstudio` versions to `Directory.Packages.props`; use versionless package references because central package management is enabled.

```xml
<PackageVersion Include="Microsoft.NET.Test.Sdk" Version="17.12.0" />
<PackageVersion Include="xunit" Version="2.9.2" />
<PackageVersion Include="xunit.runner.visualstudio" Version="2.8.2" />
```

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net8.0</TargetFramework>
    <IsPackable>false</IsPackable>
    <IsTestProject>true</IsTestProject>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\AutoDimensionTopology\AutoDimensionTopology.csproj" />
    <PackageReference Include="Microsoft.NET.Test.Sdk" />
    <PackageReference Include="xunit" />
    <PackageReference Include="xunit.runner.visualstudio" />
  </ItemGroup>
</Project>
```

- [x] **Step 4: Add both projects to the solution**

Run `dotnet sln RevitBIMFusion.sln add AutoDimensionTopology\AutoDimensionTopology.csproj AutoDimensionTopology.Tests\AutoDimensionTopology.Tests.csproj` and verify both project paths are present.

- [x] **Step 5: Run the empty test project**

Run `dotnet test AutoDimensionTopology.Tests\AutoDimensionTopology.Tests.csproj -c Release --no-restore` after restore. Expected: the project compiles and reports zero tests.

### Task 2: Move graph construction, bridges, pruning, and face walking

**Files:**
- Modify: `AutoDimensionTopology/TopologyBuilder.cs`
- Test: `AutoDimensionTopology.Tests/TopologyBuilderTests.cs`

**Interfaces:**
- Consumes: `TopologySegment`, `TopologyBuildOptions`, `TopologyOutsideProbe`.
- Produces: graph merge, duplicate suppression, degree-1 snap, safe bridge, prune, deterministic half-edge walk, weighted Outside cycle selection.

- [x] **Step 1: Add a failing rectangle test**

The test passes four axis-aligned segments and an Outside callback that returns `true` only for probes whose normal points away from the rectangle. Assert `ExteriorCycle` is non-null, has four edges, and has non-zero area.

- [x] **Step 2: Implement node merge and duplicate-edge selection**

Use a tolerance bucket index and merge points within `VertexMergeTolerance`. Deduplicate by unordered node pair, retaining the segment with the largest `HalfWidth` and preserving its source metadata.

- [x] **Step 3: Add a failing 1500 mm bridge test**

Pass two collinear dead-end pairs separated by 1200 mm and an Outside callback that marks exactly one side of the gap as Outside. Assert `Stats.BridgedGaps == 1` and a cycle is returned.

- [x] **Step 4: Implement safe bridges**

Reject a bridge when it is non-collinear, longer than `MaxBridgeGap`, intersects an active non-incident edge, or does not have all samples on one side Outside and zero samples on the opposite side. Use the longer adjacent segment as the donor for `HalfWidth` and source metadata.

- [x] **Step 5: Add balcony and failed-walk tests**

Add one test where the gap has Outside on both sides and assert no bridge is created. Add one graph with a failed half-edge route plus a reachable rectangle and assert the reachable cycle remains discoverable.

- [x] **Step 6: Implement pruning and deterministic face walking**

Only mark local half-edges globally visited after a closed walk. Reject zero-area cycles, use length-weighted Outside samples, remove equivalent cycles, and select the largest accepted absolute-area cycle.

- [x] **Step 7: Run pure tests**

Run `dotnet test AutoDimensionTopology.Tests\AutoDimensionTopology.Tests.csproj -c Release`. Expected: all topology tests pass without Revit assemblies.

### Task 3: Convert PerimeterContourBuilder into the Revit adapter

**Files:**
- Modify: `AutoDimensionModule/Services/PerimeterContourBuilder.cs`
- Modify: `AutoDimensionModule/AutoDimensionModule.csproj`
- Test: `AutoDimensionTopology.Tests/TopologyBuilderTests.cs`

**Interfaces:**
- Consumes: existing `WallAxis`/`AxisPiece` collection and `GridFloodFill`.
- Produces: `TopologySegment` list and `TopologyOutsideProbe` adapter; maps `TopologyCycle` back to facade sides.

- [x] **Step 1: Reference the pure module from AutoDimensionModule**

```xml
<ProjectReference Include="..\AutoDimensionTopology\AutoDimensionTopology.csproj" />
```

- [x] **Step 2: Preserve Revit-specific exterior-piece collection**

Keep `CollectAxes`, `BuildExteriorPieces`, split-point intersection handling, and grid probing in the adapter. Convert each `AxisPiece` to `TopologySegment` using the wall id, XY endpoints, perpendicular, and half-width.

- [x] **Step 3: Replace the local graph pipeline with `TopologyBuilder.Build`**

Pass `UnitManager.MmToFoot(ContourVertexMergeMm)`, `UnitManager.MmToFoot(ContourGapBridgeMm)`, `outsideGrid.CellSize`, and a callback that applies `outsideGrid.ProbeOffset(halfWidth)` before `IsOutside`.

- [x] **Step 4: Map the selected topology cycle back to facade geometry**

Use `SourceId` to recover the selected `Wall`, preserve each oriented edge's start/end, and feed a small adapter record into the existing facade-side/offset code. Remove the now-unused local graph classes and graph algorithms so there is one source of truth.

- [x] **Step 5: Preserve fallback and production flow**

Keep `DrawFallbackDimensionLines` unchanged. Verify `PerimeterDimensionService.CreateChains` has no diff and still calls `BuildEvaluations` directly.

- [x] **Step 6: Build Revit configurations**

Run `dotnet build RevitBIMFusion.sln -c Debug.R23` and `dotnet build RevitBIMFusion.sln -c Debug.R26`. Expected: zero errors and zero warnings.

### Task 4: Documentation and regression verification

**Files:**
- Modify: `AutoDimensionModule/AGENTS.md`
- Modify: `Docs/AutoDimension.md`
- Modify: `Docs/superpowers/specs/2026-07-30-perimeter-debug-contour-design.md`
- Modify: `Docs/superpowers/plans/2026-07-30-contour-topology-module.md`

- [x] **Step 1: Document the module seam**

Describe the Revit adapter → topology module → facade adapter flow, the pure test surface, and the unchanged production path.

- [x] **Step 2: Run formatting and diff checks**

Run `dotnet format whitespace RevitBIMFusion.sln --verify-no-changes --no-restore` for changed C# files and `git diff --check`.

- [x] **Step 3: Run GitNexus impact and detect changes**

Before editing each existing symbol, run upstream impact. Before completion, run `detect_changes({ scope: "unstaged" })` and verify only the topology adapter, pure module, tests, and docs are affected.

- [x] **Step 4: Run the available tests and Revit builds**

Run pure tests, Debug.R23, and Debug.R26. Debug.R19 remains blocked if the .NET Framework 4.7 targeting pack is unavailable. Re-run DIM on `TEST_AR1_M3` and record whether cycles or fallback lines are produced.
