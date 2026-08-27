# CONTEXT.md — Domain vocabulary

Shared language for architecture reviews and seam naming in RevitBIMFusion.
Terms below are the concepts worth treating as first-class module boundaries.

## Auto-dimension pipeline (hottest subsystem)

| Term | Meaning | Where it lives today |
|------|---------|----------------------|
| **Perimeter** | Flood-fill exterior envelope → contour → offset-side lines. | `AutoDimensionModule/Services/Perimeter*`; `GeometryUtils/WallContour*` (pure) |
| **Room boundary** | Per-room IFC contour → finish lines → offset → merge → hole-pairs → cull → dimension ids. | `AutoDimensionModule/Services/RoomBoundaryCollector`, `RoomLine*`, `RoomHole*` |
| **Dimension placement** | Ordering + creation of dimension chains (perimeter → horizontal → vertical, length-first) and overhang extension. | `PlanDimensionCoordinator` (transaction lambda) → deep module **DimensionPlacer** |
| **DimensionPlacer** (agreed scope) | Pure (Revit-free) planner: `Plan(perimeter, rooms)` returns the placement order — perimeter by length desc, then horizontal rooms, then vertical rooms, each by length desc. The interface (`Plan`) is the test surface. The Revit binding (line build via `TryBuildDimensionLine`, type selection via `options.ForDirection`, creation + text shift) stays a thin step in `PlanDimensionCoordinator` behind `DimensionCreator`. Coordinator no longer hides the Dimensions category nor deletes previous dimensions. | `AutoDimensionModule/Services/DimensionPlacer.cs` |
| **DimensionCreator** (adapter) | `Dimension? Place(Line line, IReadOnlyList<long> ids, DimensionType type, DimensionTextLayoutContext context)` wraps `PlanLineDimensioner.TryCreate` + `DimensionTextLayoutSession.Place`. Placement order is asserted on the pure `DimensionPlacer.Plan` — a fake over Revit-typed `Place` cannot link into the net8 tests. | `AutoDimensionModule/Services/DimensionCreator.cs` |
| **Label overflow / text shift** | Detecting dimension labels wider than their segment and shifting them (along the line / away from references). | Measurement/policy in `AutoDimensionModule/Services/DimensionText*`; shift algorithm in `RevitUtils/Helpers/DimensionTextShift*` (frozen) |
| **LabelWidth** | Width estimation + overflow test for dimension labels (measured three-digit reference vs estimate). | `AutoDimensionModule/Services/DimensionTextWidthMeasurer`, `DimensionTextWidthPolicy` |

## Foundation

| Term | Meaning |
|------|---------|
| **Topology point** | Pure 2D point used by `GeometryUtils`; `TopologyXyz` is the single adapter converting Revit `XYZ` ↔ `TopologyPoint`. |
| **Adapter** | Thin Revit-coupled wrapper over pure logic (e.g. `PlanLineDimensioner`, `TopologyXyz`). The real decision lives behind it. |

## Design vocabulary (from /codebase-design)

module · interface · depth · seam · adapter · leverage · locality.
Rule of thumb used: **one adapter = hypothetical seam, two = real seam.**
