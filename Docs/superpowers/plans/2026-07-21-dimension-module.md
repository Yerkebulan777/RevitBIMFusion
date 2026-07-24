# DimensionModule Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Add `DimensionModule` — a new feature module that automatically places two dimension chains (grids, exterior walls) on a Floor Plan view, reachable both from a ribbon button (interactive, active view) and from the Worker/TaskFile pipeline (headless, `commandText = "DIMENSION"`, saves the RVT back).

**Architecture:** Mirrors `ExportModule`'s `Core`/`Services` split. `Core` holds the request/result records and the `PlanDimensionCoordinator` orchestrator (the preflight + transaction owner, playing the role `ExportCoordinator` plays for exports). `Services` holds three focused, stateless pieces: grouping grids by direction relative to the view, building the grid dimension chain, building the wall dimension chain. No strategy interface (unlike `IExportProcessor`) — there is exactly one algorithm.

**Tech Stack:** C# / .NET (net47, net48, net8.0-windows7.0 via `Directory.Build.props`), Revit API (`Autodesk.Revit.DB`, `Autodesk.Revit.UI`), `Nice3point.Revit.Extensions`, `Microsoft.Extensions.Logging.Abstractions`.

## Global Constraints

- Cross-platform: every file must compile under `Debug.R19` (net47), `Debug.R23` (net48), `Debug.R26` (net8.0-windows7.0) — no `#if NET5_0_OR_GREATER` needed here (no framework-API divergence in this feature), but every task's build-verification step runs all three.
- No new NuGet dependency: `RevitUtils` (for `VectorHelper`, `UnitManager`, `TransactionHelper`) and `Nice3point.Revit.Extensions` (for `CollectElements`/`OfClass`) already cover everything this module needs.
- `RevitUtils/` files are never deleted or renamed without an `Obsolete` shim — not touched by this plan except by addition.
- This repo has **no automated test project** (Revit API types cannot run outside a live Revit process, and no test harness like RevitTestFramework is wired up). The project's real "test cycle" is: build clean on the three key configurations, then a manual/smoke check inside Revit. Every task below ends with a build-verification step instead of a unit test run — this replaces, not skips, the TDD step.
- Any task touching `WorkerBridge/` must pass the WorkerBridge Self-Check Protocol (`WorkerBridge/AGENTS.md`) before that task is considered done.
- Stale documentation is a bug: `AGENTS.md`/`Docs/*.md` updates ship in the **same task** as the code change they describe, not a follow-up.

---

### Task 1: Scaffold the `DimensionModule` project

**Files:**
- Create: `DimensionModule/DimensionModule.csproj`
- Create: `DimensionModule/Core/.gitkeep` (placeholder, removed once Task 2 adds real files — or skip creating the folder and let Task 2's `Write` create it directly)
- Modify: `RevitBIMFusion.sln` (add project via `dotnet sln`)
- Modify: `RevitBIMFusion/RevitBIMFusion.csproj` (add `ProjectReference`)

**Interfaces:**
- Produces: a buildable `DimensionModule` class library referenced by `RevitBIMFusion`, ready for `Core`/`Services` folders.

- [ ] **Step 1: Create the project file**

```xml
<Project Sdk="Microsoft.NET.Sdk">

    <ItemGroup>
        <PackageReference Include="Nice3point.Revit.Api.RevitAPI" PrivateAssets="All"/>
        <PackageReference Include="Nice3point.Revit.Api.RevitAPIUI" PrivateAssets="All"/>
        <PackageReference Include="Nice3point.Revit.Extensions"/>
        <!-- ILogger<T> surface only; no DI container. -->
        <PackageReference Include="Microsoft.Extensions.Logging.Abstractions"/>
    </ItemGroup>

    <ItemGroup>
        <ProjectReference Include="..\RevitUtils\RevitUtils.csproj"/>
    </ItemGroup>

</Project>
```

Save as `C:\Users\y.zhumabayev\Repository\RevitBIMFusion\DimensionModule\DimensionModule.csproj`. This mirrors `ExportModule/ExportModule.csproj` minus the PDF-only packages (iTextSharp, System.Drawing.Common) that this module doesn't need. `TargetFramework`/`RevitVersion`/`DefineConstants` come from `Directory.Build.props` automatically, same as every other project — no per-project TFM logic needed.

- [ ] **Step 2: Add the project to the solution**

Run: `dotnet sln "RevitBIMFusion.sln" add "DimensionModule/DimensionModule.csproj"`
Expected: `Project(s) added to the solution.` — this also generates the `Debug.R19`/`Debug.R23`/.../`Release.R26` config mappings for the new project GUID automatically (do not hand-edit the `.sln` GUID/config blocks).

In Visual Studio, optionally drag the new project node into the existing "Modules" solution folder (cosmetic only, not required for `dotnet build`).

- [ ] **Step 3: Reference it from the host project**

In `RevitBIMFusion/RevitBIMFusion.csproj`, add to the existing `<ItemGroup>` with `ProjectReference`s:

```xml
<ProjectReference Include="..\DimensionModule\DimensionModule.csproj"/>
```

- [ ] **Step 4: Build-verify**

Run: `dotnet build "RevitBIMFusion.sln" -c "Debug.R26"`
Expected: 0 errors (the new project has no source files yet, so it builds trivially; this step only proves the solution/project wiring is correct).

- [ ] **Step 5: Commit**

```bash
git add DimensionModule/DimensionModule.csproj RevitBIMFusion.sln RevitBIMFusion/RevitBIMFusion.csproj
git commit -m "Scaffold DimensionModule project"
```

---

### Task 2: Core records — `DimensionRequest`, `DimensionResult`

**Files:**
- Create: `DimensionModule/Core/DimensionRequest.cs`
- Create: `DimensionModule/Core/DimensionResult.cs`

**Interfaces:**
- Produces: `DimensionRequest { UIDocument UiDocument; ViewPlan TargetView; }`, `DimensionResult(bool IsSuccess, string Message)` with `Success()`/`Failure(string)` factories — used by `PlanDimensionCoordinator` (Task 5) and both entry points (Tasks 7–8).

- [ ] **Step 1: Write `DimensionRequest`**

```csharp
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace DimensionModule.Core;

/// <summary>Запрос на автоматическую простановку размеров на плане.</summary>
public sealed record DimensionRequest
{
    public required UIDocument UiDocument { get; init; }
    public required ViewPlan TargetView { get; init; }
}
```

- [ ] **Step 2: Write `DimensionResult`**

```csharp
namespace DimensionModule.Core;

/// <summary>Результат простановки размеров: успех означает, что обе цепочки (оси, стены) созданы.</summary>
public sealed record DimensionResult(bool IsSuccess, string Message)
{
    public static DimensionResult Success() => new(true, string.Empty);

    public static DimensionResult Failure(string message) => new(false, message);
}
```

- [ ] **Step 3: Build-verify**

Run: `dotnet build "RevitBIMFusion.sln" -c "Debug.R26"`
Expected: 0 errors.

- [ ] **Step 4: Commit**

```bash
git add DimensionModule/Core/DimensionRequest.cs DimensionModule/Core/DimensionResult.cs
git commit -m "Add DimensionModule Core records"
```

---

### Task 3: `GridDirectionGrouper`

**Files:**
- Create: `DimensionModule/Services/GridDirectionGrouper.cs`

**Interfaces:**
- Consumes: `VectorHelper.IsParallel(XYZ, XYZ)` from `RevitUtils.Helpers` (already exists — cross-product-based parallel check).
- Produces: `GridDirectionGrouper.Group(IList<Grid> grids, View view) -> (IList<Grid> HorizontalGrids, IList<Grid> VerticalGrids)`, consumed by `PlanDimensionCoordinator` (Task 5).
  - `HorizontalGrids`: grids whose line is parallel to `view.RightDirection` (they run left-to-right in the view — typically the lettered grids). Their dimension chain must run **vertically** (along `view.UpDirection`).
  - `VerticalGrids`: grids whose line is parallel to `view.UpDirection` (they run top-to-bottom — typically the numbered grids). Their dimension chain must run **horizontally** (along `view.RightDirection`).
  - Curved grids (`grid.Curve` is not a `Line`) are skipped — v1 only supports straight grids.

- [ ] **Step 1: Write the grouper**

```csharp
using Autodesk.Revit.DB;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Группирует прямые оси по направлению относительно локальных осей вида.</summary>
public static class GridDirectionGrouper
{
    public static (IList<Grid> HorizontalGrids, IList<Grid> VerticalGrids) Group(IList<Grid> grids, View view)
    {
        XYZ right = view.RightDirection.Normalize();

        List<Grid> horizontalGrids = [];
        List<Grid> verticalGrids = [];

        foreach (Grid grid in grids)
        {
            if (grid.Curve is not Line line)
            {
                continue; // ponytail: изогнутые оси не поддерживаются в v1.
            }

            XYZ direction = (line.GetEndPoint(1) - line.GetEndPoint(0)).Normalize();

            if (VectorHelper.IsParallel(direction, right))
            {
                horizontalGrids.Add(grid);
            }
            else
            {
                verticalGrids.Add(grid);
            }
        }

        return (horizontalGrids, verticalGrids);
    }
}
```

- [ ] **Step 2: Build-verify**

Run: `dotnet build "RevitBIMFusion.sln" -c "Debug.R26"`
Expected: 0 errors.

- [ ] **Step 3: Commit**

```bash
git add DimensionModule/Services/GridDirectionGrouper.cs
git commit -m "Add GridDirectionGrouper"
```

---

### Task 4: `GridDimensionService`

**Files:**
- Create: `DimensionModule/Services/GridDimensionService.cs`

**Interfaces:**
- Consumes: `UnitManager.MmToFoot(double)` from `RevitUtils.Helpers`.
- Produces: `GridDimensionService.TryCreateChain(Document doc, IList<Grid> grids, XYZ chainDirection, XYZ offsetDirection, ILogger? logger = null) -> bool` — called by `PlanDimensionCoordinator` (Task 5) once per grid group, **inside an already-open transaction** (this method does not open its own transaction).
  - `chainDirection`: unit vector the dimension line runs along (e.g. `view.RightDirection` for the `VerticalGrids` group).
  - `offsetDirection`: unit vector pointing away from the building, used to push the dimension line outward from the grids' own position (e.g. `view.UpDirection.Negate()` to place the chain below the plan).
  - Returns `false` (no-op, no exception) when fewer than 2 grids are supplied — a single grid has nothing to dimension against.

- [ ] **Step 1: Write the service**

```csharp
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Строит внешнюю цепочку размеров по осям вдоль одного направления.</summary>
public static class GridDimensionService
{
    // ponytail: фиксированный отступ вместо TaskFile.Options — контракт пока не передаёт параметры команд.
    private const double OffsetMm = 3000.0;

    public static bool TryCreateChain(Document doc, IList<Grid> grids, XYZ chainDirection, XYZ offsetDirection, ILogger? logger = null)
    {
        if (grids.Count < 2)
        {
            logger?.LogDebug("Skipping grid chain: fewer than 2 grids in this direction group.");
            return false;
        }

        double offset = UnitManager.MmToFoot(OffsetMm);

        List<(Grid Grid, double Projection)> ordered = [.. grids
            .Select(grid => (Grid: grid, Point: ((Line)grid.Curve).GetEndPoint(0)))
            .Select(entry => (entry.Grid, Projection: entry.Point.DotProduct(chainDirection)))
            .OrderBy(entry => entry.Projection)];

        XYZ anyGridPoint = ((Line)ordered[0].Grid.Curve).GetEndPoint(0);
        XYZ basePoint = anyGridPoint + (offsetDirection * offset);

        double span = ordered[^1].Projection - ordered[0].Projection;
        XYZ startPoint = basePoint - (chainDirection * (span / 2.0 + 1.0));
        XYZ endPoint = basePoint + (chainDirection * (span / 2.0 + 1.0));

        Line dimLine = Line.CreateBound(startPoint, endPoint);

        ReferenceArray references = new();
        foreach ((Grid grid, _) in ordered)
        {
            references.Append(new Reference(grid));
        }

        doc.Create.NewDimension(doc.ActiveView, dimLine, references);
        logger?.LogInformation("Created grid dimension chain with {Count} references", ordered.Count);
        return true;
    }
}
```

> Note for the implementer: `basePoint` above is anchored to one grid's own point offset outward — this places the dimension line at a constant offset from that grid rather than from the true model bounding box edge, which is an intentional v1 simplification (see spec §Scope). If manual testing in Revit shows the chain lands too close to the building (e.g. a grid line's start point isn't near the building edge), replace `anyGridPoint` with a point derived from the model's `BoundingBoxXYZ` projected onto `offsetDirection` — flag this as a follow-up rather than guessing at geometry that needs a real model to verify.

- [ ] **Step 2: Build-verify**

Run: `dotnet build "RevitBIMFusion.sln" -c "Debug.R26"`
Expected: 0 errors.

- [ ] **Step 3: Commit**

```bash
git add DimensionModule/Services/GridDimensionService.cs
git commit -m "Add GridDimensionService"
```

---

### Task 5: `WallDimensionService`

**Files:**
- Create: `DimensionModule/Services/WallDimensionService.cs`

**Interfaces:**
- Consumes: `VectorHelper.IsParallel`, `UnitManager.MmToFoot` from `RevitUtils.Helpers`; `HostObjectUtils.GetSideFaces(HostObject, ShellLayerType)` (native Revit API, stable across 2019–2026).
- Produces: `WallDimensionService.TryCreateChain(Document doc, IList<Wall> walls, XYZ wallAxis, XYZ chainDirection, XYZ offsetDirection, ILogger? logger = null) -> bool` — called by `PlanDimensionCoordinator` (Task 5... wait, this is Task 5 itself, called by Task 6) once per direction, inside the coordinator's transaction.
  - `wallAxis`: unit vector a wall's own length direction must be parallel to for it to belong to this group (e.g. `view.UpDirection` selects walls running top-to-bottom, whose exterior faces point along `view.RightDirection`).
  - `chainDirection`: same meaning as in `GridDimensionService` — the direction the dimension line runs along.
  - `offsetDirection`: same meaning as in `GridDimensionService`, but the fixed offset constant is smaller (chain sits closer to the building than the grid chain).

- [ ] **Step 1: Write the service**

```csharp
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Строит внутреннюю цепочку размеров по наружным граням стен вдоль одного направления.</summary>
public static class WallDimensionService
{
    // ponytail: фиксированный отступ, меньше OffsetMm в GridDimensionService — цепочка стен ближе к зданию.
    private const double OffsetMm = 1000.0;

    public static bool TryCreateChain(Document doc, IList<Wall> walls, XYZ wallAxis, XYZ chainDirection, XYZ offsetDirection, ILogger? logger = null)
    {
        List<(Reference Reference, double Projection)> entries = [];

        foreach (Wall wall in walls)
        {
            if (wall.Location is not LocationCurve locationCurve || locationCurve.Curve is not Line line)
            {
                continue; // ponytail: изогнутые/непрямые стены не поддерживаются в v1.
            }

            XYZ direction = (line.GetEndPoint(1) - line.GetEndPoint(0)).Normalize();

            if (!VectorHelper.IsParallel(direction, wallAxis))
            {
                continue;
            }

            IList<Reference> faces = HostObjectUtils.GetSideFaces(wall, ShellLayerType.Exterior);

            if (faces.Count == 0)
            {
                continue;
            }

            Reference face = faces[0];
            XYZ facePoint = line.Evaluate(0.5, true);
            entries.Add((face, facePoint.DotProduct(chainDirection)));
        }

        if (entries.Count < 2)
        {
            logger?.LogDebug("Skipping wall chain: fewer than 2 exterior wall faces in this direction group.");
            return false;
        }

        entries.Sort((a, b) => a.Projection.CompareTo(b.Projection));

        double offset = UnitManager.MmToFoot(OffsetMm);
        double span = entries[^1].Projection - entries[0].Projection;

        XYZ basePoint = doc.ActiveView.Origin + (offsetDirection * offset);
        XYZ startPoint = basePoint - (chainDirection * (span / 2.0 + 1.0));
        XYZ endPoint = basePoint + (chainDirection * (span / 2.0 + 1.0));

        Line dimLine = Line.CreateBound(startPoint, endPoint);

        ReferenceArray references = new();
        foreach ((Reference reference, _) in entries)
        {
            references.Append(reference);
        }

        doc.Create.NewDimension(doc.ActiveView, dimLine, references);
        logger?.LogInformation("Created wall dimension chain with {Count} references", entries.Count);
        return true;
    }
}
```

> Same note as Task 4: `basePoint` here anchors to `doc.ActiveView.Origin` as a stand-in offset origin — verify against a real model during manual testing (Task 9) and adjust to a bounding-box-derived point if the chain doesn't land sensibly relative to the building.

- [ ] **Step 2: Build-verify**

Run: `dotnet build "RevitBIMFusion.sln" -c "Debug.R26"`
Expected: 0 errors.

- [ ] **Step 3: Commit**

```bash
git add DimensionModule/Services/WallDimensionService.cs
git commit -m "Add WallDimensionService"
```

---

### Task 6: `PlanDimensionCoordinator`

**Files:**
- Create: `DimensionModule/Core/PlanDimensionCoordinator.cs`

**Interfaces:**
- Consumes: `DimensionRequest`, `DimensionResult` (Task 2), `GridDirectionGrouper.Group` (Task 3), `GridDimensionService.TryCreateChain` (Task 4), `WallDimensionService.TryCreateChain` (Task 5), `TransactionHelper.CreateTransaction` from `RevitUtils.Helpers`.
- Produces: `PlanDimensionCoordinator(ILogger<PlanDimensionCoordinator> logger)` with `Execute(DimensionRequest request) -> DimensionResult` — consumed by the ribbon command (Task 7) and `TaskExecutor` (Task 8).

- [ ] **Step 1: Write the coordinator**

```csharp
using Autodesk.Revit.DB;
using DimensionModule.Services;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace DimensionModule.Core;

public sealed class PlanDimensionCoordinator(ILogger<PlanDimensionCoordinator> logger)
{
    public DimensionResult Execute(DimensionRequest request)
    {
        ViewPlan view = request.TargetView;
        Document doc = view.Document;

        if (!CanDimension(doc, view, out string failureReason))
        {
            logger.LogWarning("Auto-dimension skipped: {Reason}", failureReason);
            return DimensionResult.Failure(failureReason);
        }

        IList<Grid> grids = [.. doc.CollectElements().OfClass<Grid>().Cast<Grid>()];
        IList<Wall> walls = [.. doc.CollectElements().OfClass<Wall>().Cast<Wall>()];

        (IList<Grid> horizontalGrids, IList<Grid> verticalGrids) = GridDirectionGrouper.Group(grids, view);

        XYZ right = view.RightDirection.Normalize();
        XYZ up = view.UpDirection.Normalize();

        try
        {
            TransactionHelper.CreateTransaction(doc, "Auto-dimension plan", () =>
            {
                GridDimensionService.TryCreateChain(doc, verticalGrids, chainDirection: right, offsetDirection: up.Negate(), logger);
                GridDimensionService.TryCreateChain(doc, horizontalGrids, chainDirection: up, offsetDirection: right.Negate(), logger);

                WallDimensionService.TryCreateChain(doc, walls, wallAxis: up, chainDirection: right, offsetDirection: up.Negate(), logger);
                WallDimensionService.TryCreateChain(doc, walls, wallAxis: right, chainDirection: up, offsetDirection: right.Negate(), logger);
            }, logger);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogError(ex, "Auto-dimension failed for view {ViewName}", view.Name);
            return DimensionResult.Failure($"Auto-dimension failed: {ex.Message}");
        }

        return DimensionResult.Success();
    }

    private static bool CanDimension(Document? doc, ViewPlan? view, out string failureReason)
    {
        if (doc is null || !doc.IsValidObject)
        {
            failureReason = "no active document";
            return false;
        }

        if (view is null || view.ViewType != ViewType.FloorPlan)
        {
            failureReason = "target view is not a Floor Plan";
            return false;
        }

        if (!doc.CollectElements().OfClass<Grid>().Any())
        {
            failureReason = "document contains no grids";
            return false;
        }

        if (!doc.CollectElements().OfClass<Wall>().Any())
        {
            failureReason = "document contains no walls";
            return false;
        }

        failureReason = string.Empty;
        return true;
    }
}
```

Note the `doc.Create.NewDimension(doc.ActiveView, ...)` calls inside `GridDimensionService`/`WallDimensionService` (Tasks 4–5) use `doc.ActiveView` — for the headless Worker path (Task 8) `TaskExecutor` must set `uidoc.ActiveView = view` (or equivalent) before calling `Execute`, since the target view might not automatically be `doc.ActiveView` when a document is opened programmatically. Handle this in Task 8's `TaskExecutor` branch, not here — the coordinator only receives an already-resolved `ViewPlan` and assumes it is (or will be) the active view.

- [ ] **Step 2: Build-verify**

Run: `dotnet build "RevitBIMFusion.sln" -c "Debug.R26"`
Expected: 0 errors.

- [ ] **Step 3: Commit**

```bash
git add DimensionModule/Core/PlanDimensionCoordinator.cs
git commit -m "Add PlanDimensionCoordinator"
```

---

### Task 7: `DimensionModule/AGENTS.md`

**Files:**
- Create: `DimensionModule/AGENTS.md`

**Interfaces:**
- None — documentation only.

- [ ] **Step 1: Write the module guide**

```markdown
# DimensionModule — AI Agent Guide

> Code conventions and priorities: [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md).

Automatically places two dimension chains on a Floor Plan view: grids (outer) and exterior wall faces (inner). No ribbon-independent processors — one algorithm, one coordinator.

## Structure

\`\`\`text
DimensionModule/
├── Core/
│   ├── DimensionRequest.cs           # UIDocument + target ViewPlan
│   ├── DimensionResult.cs            # Success()/Failure(message)
│   └── PlanDimensionCoordinator.cs   # preflight (Floor Plan, has Grids/Walls) + orchestration + transaction
└── Services/
    ├── GridDirectionGrouper.cs   # groups Grid elements into Horizontal/Vertical relative to the view
    ├── GridDimensionService.cs   # outer chain: grids
    └── WallDimensionService.cs   # inner chain: exterior wall faces
\`\`\`

## Algorithm

Two orthogonal chains built relative to the **view's local axes** (`View.RightDirection`/`UpDirection`), not global project north, so the result is correct on a rotated plan. `GridDirectionGrouper` buckets grids by comparing their direction to `view.RightDirection` (`VectorHelper.IsParallel`, `RevitUtils.Helpers`). `WallDimensionService` buckets walls the same way and resolves each wall's exterior face via `HostObjectUtils.GetSideFaces(wall, ShellLayerType.Exterior)`.

v1 limitations: no view-selection parameter (ribbon uses `ActiveView`, Worker picks the first `ViewType.FloorPlan`), no de-duplication of previously placed auto-dimensions, curved grids/walls are skipped, fixed offset constants (`GridDimensionService.OffsetMm`, `WallDimensionService.OffsetMm`) — no `TaskFile.Options` parameters yet.

## Entry Points

- Ribbon: `AutoDimensionCommand` (`RevitBIMFusion/Commands/Dispatched/`) — operates on `ActiveUIDocument.ActiveView`.
- Worker: `commandText = "DIMENSION"` — see [`WorkerBridge/AGENTS.md`](../WorkerBridge/AGENTS.md) and [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md). Unlike every export command, this one **saves the document** after placing dimensions.

## Add a Direction/Offset Parameter

1. Add the field to `DimensionRequest` (Core).
2. Thread it through `PlanDimensionCoordinator.Execute` to the relevant service.
3. If it must be settable from the Worker contract, add it under `TaskFile.Options` — update `Docs/TaskFile.schema.xsd` and `Docs/BimPluginContract.md` in the same commit (see `WorkerBridge/AGENTS.md` Self-Check Protocol).
```

- [ ] **Step 2: Commit**

```bash
git add DimensionModule/AGENTS.md
git commit -m "Add DimensionModule/AGENTS.md"
```

---

### Task 8: Ribbon entry point — `AutoDimensionCommand`

**Files:**
- Create: `RevitBIMFusion/Commands/Dispatched/AutoDimensionCommand.cs`
- Create: `RevitBIMFusion/Commands/AutoDimensionCommandHandler.cs`
- Modify: `RevitBIMFusion/Infrastructure/AppServices.cs`
- Modify: `RevitBIMFusion/Infrastructure/Ui/RibbonPanelBuilder.cs`
- Modify: `RevitBIMFusion/AGENTS.md`

**Interfaces:**
- Consumes: `PlanDimensionCoordinator.Execute(DimensionRequest)` (Task 6), `IApplicationCommandHandler` (`RevitUtils.Commands`), `RevitApplicationCommand<THandler>` (`RevitUtils.Commands`), `HandlerRegistry` (`CommonUtils.Commands`).
- Produces: a ribbon button "Auto Dimension" that dimensions the active Floor Plan view.

- [ ] **Step 1: Write the handler**

```csharp
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DimensionModule.Core;
using Microsoft.Extensions.Logging;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands;

/// <summary>Расставляет размеры (оси + стены) на активном виде плана.</summary>
public sealed class AutoDimensionCommandHandler(PlanDimensionCoordinator coordinator, ILogger<AutoDimensionCommandHandler> logger) : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        UIDocument? uidoc = commandData.Application.ActiveUIDocument;

        if (uidoc is null || uidoc.Document is not { IsValidObject: true })
        {
            message = "No active document.";
            logger.LogWarning(message);
            return Result.Failed;
        }

        if (uidoc.ActiveView is not ViewPlan viewPlan)
        {
            message = "Active view is not a Floor Plan.";
            logger.LogWarning(message);
            return Result.Failed;
        }

        var request = new DimensionRequest { UiDocument = uidoc, TargetView = viewPlan };
        DimensionResult result = coordinator.Execute(request);

        message = result.IsSuccess ? "Auto-dimension complete." : result.Message;
        return result.IsSuccess ? Result.Succeeded : Result.Failed;
    }
}
```

- [ ] **Step 2: Write the command entry point**

```csharp
using Autodesk.Revit.Attributes;
using RevitBIMFusion.Commands;
using RevitUtils.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

/// <summary>Точка входа ribbon-кнопки: расставляет размеры на активном виде плана.</summary>
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class AutoDimensionCommand : RevitApplicationCommand<AutoDimensionCommandHandler>;
```

- [ ] **Step 3: Wire it into `AppServices`**

In `RevitBIMFusion/Infrastructure/AppServices.cs`, add a field and construct the coordinator in `Initialize()`:

```csharp
// alongside the existing "private static IBimTaskExecutor? _executor;"
private static PlanDimensionCoordinator? _dimensionCoordinator;
```

```csharp
// inside Initialize(), after "── 3. Координатор ─────────────────────────────────────" block:
_dimensionCoordinator = new PlanDimensionCoordinator(LoggerFactory.CreateLogger<PlanDimensionCoordinator>());
```

Add the import `using DimensionModule.Core;` at the top of the file.

In `ResolveHandlerType`, add a branch before the `return ResolveTestHandler(type);` fallback:

```csharp
if (type == typeof(AutoDimensionCommandHandler))
{
    return new AutoDimensionCommandHandler(_dimensionCoordinator!, LoggerFactory.CreateLogger<AutoDimensionCommandHandler>());
}
```

Add `using RevitBIMFusion.Commands;` at the top of the file.

- [ ] **Step 4: Add the ribbon button**

In `RevitBIMFusion/Infrastructure/Ui/RibbonPanelBuilder.cs`, after the `Worker` button's `panel.AddItem(buttonData);` line:

```csharp
var dimensionButtonData = new PushButtonData("AutoDimension", " Auto Dimension ", assemblyLocation, typeof(AutoDimensionCommand).FullName)
{
    ToolTip = "Automatically dimension grids and exterior walls on the active Floor Plan view."
};

_ = panel.AddItem(dimensionButtonData);
```

No `AvailabilityClassName` override — this button requires an active document with an open view, so it should use Revit's default availability (enabled only when a document is open), unlike `Worker`'s always-enabled `WorkerAvailability`.

- [ ] **Step 5: Update `RevitBIMFusion/AGENTS.md`**

In the "Structure" section's file tree, add under `Commands/`:

```text
│   ├── AutoDimensionCommandHandler.cs           # Auto-dimension: active-document handler (grids + walls)
│   └── Dispatched/
│       ├── WorkerCommand.cs                    # Worker Bridge — single ribbon button
│       └── AutoDimensionCommand.cs             # Auto Dimension — active-view ribbon button
```

Add a short new subsection after "## Availability":

```markdown
## Auto Dimension

`AutoDimensionCommandHandler` is the first handler in this host that requires an active document/view — unlike `WorkerCommandHandler`, it does not open its own document. It reads `commandData.Application.ActiveUIDocument` directly inside `Execute`; `RevitApplicationCommand<THandler>` does not forbid this, its doc comment ("no active UI document required") describes what it *doesn't need*, not a restriction on what a handler may use. See `DimensionModule/AGENTS.md` for the dimensioning algorithm.
```

- [ ] **Step 6: Build-verify**

Run:
```bash
dotnet build "RevitBIMFusion.sln" -c "Debug.R19"
dotnet build "RevitBIMFusion.sln" -c "Debug.R23"
dotnet build "RevitBIMFusion.sln" -c "Debug.R26"
```
Expected: 0 errors, 0 new warnings on all three.

- [ ] **Step 7: Manual smoke test**

Deploy `Debug.R26`, open a Revit project with grids and walls, activate a Floor Plan view, click "Auto Dimension". Confirm two grid-chain dimensions and two wall-chain dimensions appear, and Revit's undo stack shows a single "Auto-dimension plan" transaction (one Ctrl+Z removes everything). If dimensions land in an obviously wrong place (e.g. across the wrong axis, or overlapping the building), that confirms the anchor-point simplification flagged in Tasks 4–5 needs the bounding-box-based offset — fix it here before moving on, since this is the only step in the plan that can verify real geometry.

- [ ] **Step 8: Commit**

```bash
git add RevitBIMFusion/Commands/AutoDimensionCommandHandler.cs RevitBIMFusion/Commands/Dispatched/AutoDimensionCommand.cs RevitBIMFusion/Infrastructure/AppServices.cs RevitBIMFusion/Infrastructure/Ui/RibbonPanelBuilder.cs RevitBIMFusion/AGENTS.md
git commit -m "Add Auto Dimension ribbon command"
```

---

### Task 9: Worker entry point — `commandText = "DIMENSION"`

**Files:**
- Modify: `WorkerBridge/Commands/WorkerCommandHandler.cs`
- Modify: `RevitBIMFusion/Infrastructure/Worker/TaskExecutor.cs`
- Modify: `RevitBIMFusion/Infrastructure/AppServices.cs`
- Modify: `Docs/BimPluginContract.md`
- Modify: `WorkerBridge/AGENTS.md`

**Interfaces:**
- Consumes: `PlanDimensionCoordinator.Execute(DimensionRequest)` (Task 6).
- Produces: a new supported `commandText` value, `"DIMENSION"`, that mutates and saves `task.FilePath`.

> This is the riskiest task in the plan: it's the first Worker command that mutates and saves the source document (every export command only reads). Per `WorkerBridge/AGENTS.md`, any Revit-API business logic must live in the host (`RevitBIMFusion/Infrastructure/Worker/`), never in `WorkerBridge` itself — `WorkerCommandHandler` only needs to stop treating `"DIMENSION"` as an "unsupported command" and let it flow to `executor.Execute(...)`.

- [ ] **Step 1: Recognize `DIMENSION` in `CheckFreshResult`**

In `WorkerBridge/Commands/WorkerCommandHandler.cs`, replace `CheckFreshResult`:

```csharp
private (ResultFile? Result, ExportRequest? Request) CheckFreshResult(TaskFile task)
{
    if (Enum.TryParse(task.CommandText, ignoreCase: true, out ExportType exportType))
    {
        var request = ExportRequest.FromRevitPath(task.FilePath, exportType);

        if (request.IsFreshOutputAvailable(task.FilePath, out string outputPath))
        {
            logger.LogInformation("Output already up-to-date: {Path}", outputPath);
            return (ResultFile.Done(outputPath), request);
        }

        return (null, request);
    }

    if (string.Equals(task.CommandText, "DIMENSION", StringComparison.OrdinalIgnoreCase))
    {
        // Не экспорт: нет выходного файла для проверки свежести, всегда выполняется заново.
        return (null, null);
    }

    return (ResultFile.Failed("Unsupported command."), null);
}
```

`executor.Execute(application, task, request!)` in the calling `Execute` method already tolerates `request` being `null` for non-export commands — `TaskExecutor` (next step) only dereferences `request` on the export branch.

- [ ] **Step 2: Branch in `TaskExecutor`**

Replace `RevitBIMFusion/Infrastructure/Worker/TaskExecutor.cs` in full:

```csharp
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using CommonUtils.FileSystem;
using DimensionModule.Core;
using ExportModule.Core;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Failures;
using RevitUtils.Helpers;
using WorkerBridge.Core;

namespace RevitBIMFusion.Infrastructure.Worker;

public sealed class TaskExecutor(ExportCoordinator exportCoordinator, PlanDimensionCoordinator dimensionCoordinator, ILogger<TaskExecutor> logger) : IBimTaskExecutor
{
    public ResultFile Execute(UIApplication application, TaskFile task, ExportRequest request)
    {
        OpenOptions openOptions = CreateWorkerOpenOptions();

        ModelPath modelPath = ModelPathUtils.ConvertUserVisiblePathToModelPath(task.FilePath);
        using var dialogMonitor = new RevitDialogMonitor(application, logger);

        UIDocument? uidoc = application.OpenAndActivateDocument(modelPath, openOptions, detachAndPrompt: true);

        if (uidoc is not null)
        {
            logger.LogInformation("Revit file opened: {Path}", task.FilePath);
            LinkHelper.CheckAndRemoveUnloadedLinks(uidoc.Document, logger);

            if (string.Equals(task.CommandText, "DIMENSION", StringComparison.OrdinalIgnoreCase))
            {
                return ExecuteDimension(uidoc, task.FilePath);
            }

            return ExecuteExport(uidoc, task.FilePath, request);
        }

        logger.LogError("Failed to open document: {Path}", task.FilePath);
        return ResultFile.Failed($"Failed to open document: {task.FilePath}");
    }


    private ResultFile ExecuteExport(UIDocument uidoc, string revitFilePath, ExportRequest request)
    {
        logger.LogInformation("Export base: {BaseDirectory} (source: {RevitPath})",
            PathNormalizer.SanitizeForLog(request.BaseDirectory),
            PathNormalizer.SanitizeForLog(revitFilePath));

        ExportResult result = exportCoordinator.Export(uidoc, request);

        if (result.IsSuccess)
        {
            logger.LogInformation("Export successful: {OutputPath}", result.OutputPath);
            return ResultFile.Done(result.OutputPath);
        }

        logger.LogError("Export failed: {Message}", result.Message);
        return ResultFile.Failed(result.Message);
    }


    private ResultFile ExecuteDimension(UIDocument uidoc, string revitFilePath)
    {
        ViewPlan? floorPlan = uidoc.Document.CollectElements()
            .OfClass<ViewPlan>()
            .Cast<ViewPlan>()
            .FirstOrDefault(v => !v.IsTemplate && v.ViewType == ViewType.FloorPlan);

        if (floorPlan is null)
        {
            logger.LogError("No Floor Plan view found: {Path}", revitFilePath);
            return ResultFile.Failed("Document contains no Floor Plan view.");
        }

        uidoc.ActiveView = floorPlan;

        var request = new DimensionRequest { UiDocument = uidoc, TargetView = floorPlan };
        DimensionResult result = dimensionCoordinator.Execute(request);

        if (!result.IsSuccess)
        {
            logger.LogError("Auto-dimension failed: {Message}", result.Message);
            return ResultFile.Failed(result.Message);
        }

        uidoc.Document.Save();
        logger.LogInformation("Auto-dimension successful, saved: {Path}", revitFilePath);
        return ResultFile.Done(revitFilePath);
    }


    private static OpenOptions CreateWorkerOpenOptions()
    {
        var options = new OpenOptions
        {
            Audit = true,
            DetachFromCentralOption = DetachFromCentralOption.DetachAndPreserveWorksets,
        };

        options.SetOpenWorksetsConfiguration(new WorksetConfiguration(WorksetConfigurationOption.OpenAllWorksets));

        return options;
    }
}
```

- [ ] **Step 3: Wire the new constructor parameter in `AppServices`**

In `RevitBIMFusion/Infrastructure/AppServices.cs`, update the executor construction line:

```csharp
_executor = new TaskExecutor(exportCoordinator, _dimensionCoordinator!, LoggerFactory.CreateLogger<TaskExecutor>());
```

`_dimensionCoordinator` must already be assigned above this line — if Task 8 was done first, move the `_dimensionCoordinator = new PlanDimensionCoordinator(...)` line (from Task 8, Step 3) so it runs before this line if it doesn't already.

- [ ] **Step 4: Update `Docs/BimPluginContract.md`**

In the `commandText` field description (the row in the TaskFile fields table), change:

```text
| `commandText` | `string` | да | `PDF`, `DWG`, `NWC`, `DATA`, `IFC`, `BIMDOC`, `CLASHREP`, `AUTORES` |
```
to:
```text
| `commandText` | `string` | да | `PDF`, `DWG`, `NWC`, `DATA`, `IFC`, `DIMENSION`, `BIMDOC`, `CLASHREP`, `AUTORES` |
```

In the "Поддерживаемые команды" table, add a row after `IFC`:

```text
| `DIMENSION` | Auto-dimension grids and exterior walls on a Floor Plan view, then save the document | supported |
```

Directly below that table, add a note (this command is the one exception to the read-only export contract):

```markdown
> **`DIMENSION` mutates and saves the source file** — every other supported command only reads the model and writes a separate export artifact. `resultFile/outputFiles` for `DIMENSION` is the (now-modified) source `.rvt` path itself, not a new file.
```

- [ ] **Step 5: Update `WorkerBridge/AGENTS.md`**

Change the bullet:
```text
- **`TaskExecutor._commandMap` currently supports `PDF`, `DWG`, `NWC`, `DATA`, and `IFC`** — see `BimPluginContract.md`'s "Supported commands" table for the authoritative list. Any addition/removal here must be mirrored in that table in the same commit.
```
to:
```text
- **`WorkerCommandHandler.CheckFreshResult` recognizes `PDF`, `DWG`, `NWC`, `DATA`, `IFC` (parsed as `ExportType`) and `DIMENSION` (a direct string match, not an `ExportType`)** — see `BimPluginContract.md`'s "Supported commands" table for the authoritative list. Any addition/removal here must be mirrored in that table in the same commit. `DIMENSION` is the only command that mutates and saves the source document instead of reading it into a separate export artifact.
```

- [ ] **Step 6: Build-verify (all three configurations)**

Run:
```bash
dotnet format --verify-no-changes
dotnet build "RevitBIMFusion.sln" -c "Debug.R19"
dotnet build "RevitBIMFusion.sln" -c "Debug.R23"
dotnet build "RevitBIMFusion.sln" -c "Debug.R26"
```
Expected: 0 formatting diffs, 0 errors and 0 new warnings in `WorkerBridge/` and `RevitBIMFusion/` on all three.

- [ ] **Step 7: XSD/DTO parity check**

`Core/Contracts.cs` and `Core/XmlIo.cs` are **not modified** by this task (`commandText` stays `xs:string` in `Docs/TaskFile.schema.xsd`, no new fields), so no schema change is required — confirm this by diffing `git diff WorkerBridge/Core/Contracts.cs WorkerBridge/Core/XmlIo.cs` and expecting empty output.

- [ ] **Step 8: Smoke test**

Per `WorkerBridge/AGENTS.md` Self-Check Protocol: from a Windows shell with `Debug.R26` deployed, hand-write a `task.xml` with `<commandText>DIMENSION</commandText>` pointing at a real `.rvt` with grids and walls, set `REVITBIMFUSION_TASK_FILE` to its path, launch `Revit.exe` with no arguments, and confirm `result.xml` is written with `<status>done</status>` and `<outputFiles>` equal to the source `.rvt` path, and that reopening that `.rvt` shows the new dimension chains. If this isn't feasible in the current environment, say so explicitly when reporting this task's completion — do not claim it passed without running it.

- [ ] **Step 9: Commit**

```bash
git add WorkerBridge/Commands/WorkerCommandHandler.cs RevitBIMFusion/Infrastructure/Worker/TaskExecutor.cs RevitBIMFusion/Infrastructure/AppServices.cs Docs/BimPluginContract.md WorkerBridge/AGENTS.md
git commit -m "Support DIMENSION command in Worker/TaskFile pipeline"
```

---

## Self-Review Notes (for whoever executes this plan)

- **Spec coverage:** every §Scope/§Algorithm/§Entry points/§Error handling item in `Docs/superpowers/specs/2026-07-21-dimension-module-design.md` maps to a task above (Core records → Task 2, algorithm → Tasks 3–6, ribbon entry → Task 8, Worker entry + save → Task 9, docs → Tasks 7/8/9).
- **Known soft spot, called out inline rather than hidden:** the exact anchor point used to offset each dimension chain from the building (Tasks 4 and 5) is a best-effort placeholder that can only be verified against a real Revit model — Task 8 Step 7 and Task 9 Step 8 are where that gets caught and fixed, not guessed at during planning.
- **Out of scope**, unchanged from the spec: configurable offsets/view selection via `TaskFile.Options`, de-duplication of prior auto-placed dimensions, batch mode across all Floor Plan views, non-orthogonal buildings.
