# CONTEXT.md — Domain vocabulary

Shared language for architecture reviews and seam naming in RevitBIMFusion.
Terms below are the concepts worth treating as first-class module boundaries.
Full algorithms live in [`Docs/`](Docs) — here only the term, one-line meaning, and canonical doc.

## Auto-dimension pipeline (hottest subsystem)

| Term | Meaning | Canonical doc |
|---|---|---|
| **Perimeter** | Flood-fill exterior envelope detection → outer face offset → offset sides with `DimensionElementIds`. Coordinator entry point — `BuildPerimeter` (Finder → Contour → Offset; `floodGrid` kept internal). | [`Docs/AutoDimension-Perimeter.md`](Docs/AutoDimension-Perimeter.md) |
| **Room boundary** | Per-room IFC finish contour → boundary weighting → local merge → inward offset → global merge → hole pairs/duplicates culling → dimension element IDs. | [`Docs/AutoDimension-Rooms.md`](Docs/AutoDimension-Rooms.md) |
| **RoomBoundaryPipeline** (seam) | `Build(view, hosts) → RoomLine[]` with IDs (collection → refine → attach). Room Bounding transaction managed externally. Internal seam `Refine` handles offset → extend → merge → hole → cull without element IDs; targets collected once per run by `Build`. | `AutoDimensionModule/Services/RoomBoundaryPipeline.cs` |
| **RoomLine** | Canonical room boundary line model for Refine and dimensioning: axis span, weight, `RoomRef` (id, area, uniqueId); Revit `Room` is only accessed during initial segment collection. | `AutoDimensionModule/Models/DimensionModels.cs` |
| **DimensionLineIds** (seam) | Single contract for dimension line element IDs: Bound ∪ end-joins ∪ outline (`PlanHostSnapshot.CollectOutlineIds`). | `AutoDimensionModule/Services/DimensionLineIds.cs` |
| **Dimension placement** | Ordered placement of dimension chains on plan: perimeter → horizontal room lines → vertical room lines (within each group sorted by unique bound elements density); includes TryCreate and text layout. Policy application, session seeding, and debug drawing are managed by coordinator. | [`Docs/AutoDimension.md`](Docs/AutoDimension.md) |
| **DimensionPlacement** | Dimension placement module boundary. External entry point — `Place`: ordering + TryCreate + text layout. Transactions, policy application, session seeding, and debug rendering remain in coordinator. | `AutoDimensionModule/Services/DimensionPlacement.cs` |
| **DimensionPlacer** | Internal ordering seam inside dimension placement: `Plan` (test-linked, not exposed externally). | `AutoDimensionModule/Services/DimensionPlacer.cs` |
| **ExistingLinearDimensionPolicy** | Existing linear dimensions on view processed via `Apply`: locked dimensions or chains where Grid references strictly exceed other references are preserved (and their text Outlines registered as obstacles); all other linear dimensions are deleted. | `AutoDimensionModule/Services/ExistingLinearDimensionPolicy.cs` |
| **Text layout** | Snapshot of all chains → full candidate pools → dependency graph → baseline/optimization (`LabelGroupSolver`) → atomic Apply. Session is the Revit adapter; search does not write. | [`Docs/AutoDimension-TextLayout.md`](Docs/AutoDimension-TextLayout.md) |
| **Dimension creation (TryCreate)** | Unified contract for perimeter and room dimensions: end overhang, view range face filtering, outline-band element IDs, and parallel face collapsing. | [`Docs/AutoDimension.md` → «Создание размера»](Docs/AutoDimension.md#создание-размера-planlinedimensionertrycreate) |

_Avoid (removed / not a seam):_ `DimensionClassSpans`, `TextLayoutEngine` / `LayoutShortGroups` (old first-fit); `DimensionCreator` — pass-through place. Logic resides in TryCreate and text-layout Session (`LabelBatchLayout` / `LabelGroupSolver`).

## Foundation

| Term | Meaning |
|---|---|
| **Plan XYZ** | Coordinates on Cut Plane (`cutZ = LevelHelper.GetCutPlaneElevation`); directions in XY plane (`Z = 0`). 3D to plan projection: `new XYZ(p.X, p.Y, cutZ)`. |
| **Adapter** | Thin Revit-coupled wrapper over pure domain logic (e.g. `PlanLineDimensioner`). Core algorithmic decisions reside behind it. |
| **Frozen zone** | `RevitUtils`: completely unused classes must not be deleted; dead methods and duplicates within actively used classes may be removed. — [`RevitUtils/AGENTS.md`](RevitUtils/AGENTS.md) |

## Design vocabulary (from /codebase-design)

module · interface · depth · seam · adapter · leverage · locality.
Rule of thumb used: **one adapter = hypothetical seam, two = real seam.**

## Architecture decisions

- [`Docs/adr/0001-keep-face-pick-overhang-split.md`](Docs/adr/0001-keep-face-pick-overhang-split.md) — Keep FacePick/Overhang split from Dimensioner.
