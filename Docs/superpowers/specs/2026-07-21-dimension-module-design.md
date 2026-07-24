# DimensionModule — design spec

Date: 2026-07-21

## Purpose

A new feature module, `DimensionModule`, that automatically places dimension chains on a Revit floor plan view: one chain over the building's grids, one over the exterior wall faces. Modeled on `ExportModule`'s structure (Core / Services split), wired into the host through both entry points the app already supports.

## Scope (v1)

- Works on **one active/target Floor Plan view** only. No batch-over-all-views mode.
- Dimensions **walls + grids** as two separate chains (not merged into one).
- No dimensioning parameters exposed yet (offsets, dimension type) — fixed defaults, no `TaskFile.Options` usage.
- No de-duplication: running the command twice on the same view creates two sets of dimensions. This is an accepted v1 limitation, not a bug to fix later automatically — a future version may add detection/cleanup of prior auto-placed dimensions.
- No support for curtain walls or non-orthogonal buildings in v1 — grouping only handles two dominant directions relative to the view.

## Algorithm

Two orthogonal dimension chains, built relative to the **view's local coordinate frame** (`View.RightDirection` / `View.UpDirection`), not global project north — so the command produces correct chains even on a rotated plan.

1. **Direction grouping**: bucket all `Grid` elements into two groups by comparing each grid's direction vector's dominant component against the view's local axes (near-parallel to `RightDirection` → one group, near-parallel to `UpDirection` → the other).
2. **Grid chain** (outer, further from the building): for each direction group, build a `ReferenceArray` from the grid curve references ordered along the perpendicular axis, offset a fixed distance outward from the model's bounding box, and create the dimension via `Document.Create.NewDimension`.
3. **Wall chain** (inner, closer to the building): for the same two directions, collect exterior wall faces perpendicular to that direction, build a `ReferenceArray` ordered along the perpendicular axis, offset a smaller fixed distance from the building outline, and create the dimension.
4. Existing dimensions on the view are left untouched (no cleanup pass in v1).

Rejected alternatives:
- Dimensioning directly from `Wall.Location` curve intersections — more brittle, doesn't produce clean chains.
- Multi-Reference Annotation API — behaves differently across Revit 2019 vs 2025/2026, adds cross-version risk for no benefit here.

## Module structure

```
DimensionModule/
├── Core/
│   ├── DimensionRequest.cs           # record: UIDocument + target ViewPlan
│   ├── DimensionResult.cs            # record(bool IsSuccess, string Message); Success()/Failure() factories
│   └── PlanDimensionCoordinator.cs   # preflight (valid Floor Plan, has Grids/Walls) + orchestration
└── Services/
    ├── GridDirectionGrouper.cs   # groups Grid elements into two direction buckets relative to the view
    ├── GridDimensionService.cs   # builds the ReferenceArray for grids, creates the outer chain
    └── WallDimensionService.cs   # finds exterior wall faces per direction, creates the inner chain
```

No `IDimensionProcessor`-style interface with an enum discriminator (unlike `IExportProcessor`/`ExportType`): there is exactly one algorithm, so a strategy interface would be an abstraction with a single implementation. `PlanDimensionCoordinator` plays the same preflight role `ExportCoordinator.CanExport` plays for exports, returning the exact rejection reason (not a Floor Plan, no grids found, no walls found).

## Entry points

### Ribbon command (interactive)

`AutoDimensionCommand` in `RevitBIMFusion/Commands/`, following the existing `RevitApplicationCommand<THandler>` + `IApplicationCommandHandler` pattern (no new "document-dependent" command base needed — `ActiveUIDocument` is reachable from `ExternalCommandData` already). Operates on `ActiveUIDocument.ActiveView`; fails with a clear message if it isn't a `ViewPlan`.

### Worker / TaskFile (headless)

`CommandText = "DIMENSION"`. This **extends the WorkerBridge contract**: today `TaskFileParser`/`WorkerCommandHandler` only parse `CommandText` as `ExportType` (`Enum.TryParse<ExportType>`). Adding a non-export command requires a second parse path in `WorkerCommandHandler` (try `ExportType` first, else recognize `"DIMENSION"` directly) before falling through to the existing export flow, and a matching branch in `TaskExecutor` that:

1. Opens `task.FilePath` with the existing safe `OpenOptions` (unchanged).
2. Activates the first `ViewPlan` found (via `ViewHelper`) — the contract has no way to name a specific view yet.
3. Runs `PlanDimensionCoordinator`.
4. On success, calls `Document.Save()` and returns `ResultFile.Done(task.FilePath)` — `OutputFiles` points at the (now modified) source RVT itself, since this command mutates the model rather than producing a separate export artifact.
5. On failure, returns `ResultFile.Failed(message)` without saving.

This is the first Worker command that mutates and saves the source document — every prior command (PDF/DWG/NWC/IFC/DATA) only reads the model. `Docs/BimPluginContract.md`'s "Supported commands" table must gain a `DIMENSION` row (with a note that, unlike the export commands, it overwrites the source file) in the same commit, and the WorkerBridge Self-Check Protocol (3-TFM build, XSD parity check, smoke test) applies since `Commands/WorkerCommandHandler.cs` is touched.

## Error handling

`PlanDimensionCoordinator` returns `DimensionResult.Failure(reason)` — never throws — for: active/target view isn't a `ViewPlan`, no `Grid` elements found, no exterior `Wall` elements found. Both entry points convert failures into their respective error surfaces (`message` out-param for the ribbon command, `ResultFile.Failed(...)` for Worker) the same way existing code does for export failures.

## Build / doc gate

Same as every module in this repo: build and verify on `Debug.R19`, `Debug.R23`, `Debug.R26` before commit. Because this touches `WorkerBridge/`, the WorkerBridge Self-Check Protocol in `WorkerBridge/AGENTS.md` applies in full (formatting, 3-TFM build, XSD/DTO parity, contract doc update, smoke test). New `DimensionModule/AGENTS.md` must be created following the structure of `ExportModule/AGENTS.md`. `RevitBIMFusion/AGENTS.md` "Add a New Module" steps and "Add a New Command" must be applied for the ribbon wiring; `WorkerBridge/AGENTS.md` "Add a New Command" section gains a note that non-export commands are now possible.

## Out of scope / deferred

- Configurable offsets, dimension type selection, target view selection by name in the TaskFile contract.
- Detecting/replacing previously auto-placed dimensions.
- Batch mode across all Floor Plan views in the document.
- Non-orthogonal / curved-grid buildings.
