# DimensionModule — AI Agent Guide

> Code conventions and priorities: [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md).

Automatically places dimension chains on a Floor Plan view along exterior wall faces, grouped by collinearity (one chain per straight run of perimeter walls, independent of grids). One algorithm, one coordinator.

Human-readable algorithm (RU): [`Docs/AutoDimension-Walls.md`](../Docs/AutoDimension-Walls.md).

## Structure

```text
DimensionModule/
├── Core/
│   └── PlanDimensionCoordinator.cs     # preflight (Floor Plan, has walls) + orchestration + transaction
└── Services/
    ├── ExteriorWallFinder.cs           # ray-escape test: finds walls on the building's outer perimeter
    ├── WallCollinearClusterer.cs       # groups perimeter walls by direction, then by perpendicular offset (collinear runs)
    └── DimensionService.cs             # dimension chain along exterior wall faces of one collinear group;
                                        # temporarily: TryDrawDebugChainLine draws DetailCurve instead of Dimension
```

## Algorithm

Walls define the building extent, not grids. One dimension chain is built **per collinear group of perimeter walls** — every straight run of the facade gets its own chain, so L/T/U-shaped and stepped perimeters are fully covered (a known limitation of the earlier grid-anchored approach, which silently dropped walls not near an extreme grid).

1. `ExteriorWallFinder.FindPerimeterWalls` — for each linear wall, shoots a ray from the wall midpoint along `Wall.Orientation` (Revit's flip-aware exterior normal) and keeps the wall iff the ray reaches the building's bounding box without being blocked by another wall (`VectorHelper.SegmentsIntersect2D`). Ray length = diagonal of the walls' bounding box (falls back to a fixed 10 m if deggenerate). A hit only counts as blocking if the hit wall's own `Orientation` points the same way as the ray (`dot > 0`, e.g. a true interior wall screened by the real facade further out); a hit where the other wall's normal points back at the ray (`dot <= 0`) means the ray is crossing open space to another exterior wall facing it (courtyard, notch, L/U wing) and does **not** disqualify the wall — otherwise facing exterior walls across a courtyard mutually exclude each other. Interior walls are filtered out geometrically — no `WallType.Function` dependency. `// ponytail:` ceiling: a wall whose outward normal points into a large opening could pass falsely; correct for typical orthogonal plans.
2. `WallCollinearClusterer.Cluster` — two-level grouping: (a) by canonical direction (`VectorHelper.CanonicalGridDirection` + `IsParallel`, 5° tolerance), (b) within a direction, sorted by midpoint·perpendicular and cut into runs where the gap exceeds `CollinearGapMm` (200 mm). Each resulting run is a set of walls on the same straight line.
3. `PlanDimensionCoordinator.Execute` iterates the clusters; for each run of ≥2 walls it calls `DimensionService.TryDrawDebugChainLine` (temporary debug replacement for `TryCreateChain`) inside a single transaction — draws a `DetailCurve` at the computed dimension-line position.

`Execute` returns `bool` and surfaces outcome via `TaskDialog`: failure if no perimeter walls (≥2 required) or on caught exception; otherwise reports the number of chains created.

`DimensionService.TryCreateChain(doc, view, elements, wallAxis, logger)` receives `wallAxis` (canonical direction of the cluster) from the caller — single source of truth, no internal re-derivation — and runs the dimension line **parallel to the walls**:
- Resolves each wall's exterior face via `HostObjectUtils.GetSideFaces(wall, ShellLayerType.Exterior)` and orders entries by the wall axis **start** projection (not midpoint). Chain span and dimension-line center use **endpoint** projections along `wallAxis` so the line covers the full facade run.
- `outwardAxis = XYZ.BasisZ.CrossProduct(wallAxis)` (in-plane 90° rotation) is used only to push the dimension line outward. The offset coordinate across the axis comes from each wall's **exterior axis** (`LocationCurve` midpoint + `Wall.Orientation × Width/2`); among the cluster, the **outermost** exterior axis is used (walls may shift slightly perpendicular to the facade). The sign (which side is "outside") comes from `Wall.Orientation` dotted with `outwardAxis`.
- The dimension line's base point is reconstructed from `wallAxis`/`outwardAxis` (orthonormal XY basis) at the view's height, then offset outward from that exterior axis by `DimensionService.OffsetMm` (1000 mm).

v2 limitations: no view-selection parameter (ribbon uses `ActiveView`), no de-duplication of previously placed auto-dimensions, curved walls are skipped, perimeter detection is ray-escape (heuristic, see above), fixed offset constant (`DimensionService.OffsetMm = 1000.0`) — no configurable parameters yet.

## Entry Points

- Ribbon only: `AutoDimensionCommand` (`RevitBIMFusion/Commands/Dispatched/`) — operates on `ActiveUIDocument.ActiveView`. Not reachable from the Worker/TaskFile pipeline — `WorkerCommandHandler` has no `DIMENSION` command, and `TaskExecutor` has no dependency on `PlanDimensionCoordinator`. Keep it that way: auto-dimensioning is an interactive-only operation.
- Logging: since this bypasses `WorkerCommandHandler`, `AutoDimensiondHandler` calls `LogManager.Initialize(doc.PathName, "DIMENSION")` itself before running the coordinator, so output lands in `Logs/DIMENSION/{DocumentName} DIMENSION.log` like any other task — not the shared startup `RevitBIMFusion.log`.

## Add a Direction/Offset Parameter

There is no request type yet — `PlanDimensionCoordinator.Execute(ViewPlan view)` takes only the view. To add a configurable parameter (e.g. a non-default offset):

1. Add it as a parameter on `PlanDimensionCoordinator.Execute` (or introduce a `DimensionRequest` record in `Core/` once there's more than one optional field to thread through).
2. Pass it down to `DimensionService.TryCreateChain` (replacing the `OffsetMm` constant), or `WallCollinearClusterer.Cluster` (replacing `CollinearGapMm`), or `ExteriorWallFinder.FindPerimeterWalls` (if a sensitivity knob is ever needed), whichever it affects.
