# Glossary — domain terms

One term has one meaning. Algorithms are described in [`Docs/`](Docs), the solution in [`Architecture.md`](Docs/Architecture.md).

## AutoDIM

Stages and documents: [AutoDimension](Docs/AutoDimension.md).

### Lines

- **`DimLine`** — a plan line before dimensions are created: axis, shift side, rooms, element ids and `IsPerimeter` (set at creation, kept across merges). [Model](Docs/AutoDimension-Model.md)
- **Perimeter** — the outer shell of the building and the line offset from it. [Perimeter](Docs/AutoDimension-Perimeter.md)
- **Room boundary** — the finish contour of a room and the lines built from it. [Rooms](Docs/AutoDimension-Rooms.md)
- **`ShiftNormal`** — unit normal of the shift: into the room, or outward for the perimeter. **`PerpOffset`** — position of the axis along it; larger is farther from the face.
- **Face weight** — support priority: `Insulation` → `RoomHole` → `Brickwork` → `Auxiliary` → `Invisible`. **Line weight** — majority vote of the line's elements. [Weight](Docs/AutoDimension-Model.md#вес-грани)
- **`TraceId`** — line number in creation order, for the log and the last tie-breaker.
- **Run lines** — `RunLines(Rooms, Perimeter)`: all lines of a run as one value, so the two lists cannot be swapped.

### Dimensions

- **Chain** — the faces of one `DimLine` that become one Revit dimension.
- **Dimension** — the Revit `Dimension` object. Do not call a chain or a segment a "dimension".
- **Segment** — a link of a chain between two adjacent faces. A span `a–c` over face `b` is a different segment from `a–b` and `b–c`.
- **Face duplicate** — two faces of adjacent chains that mark the same place: a **host duplicate** (same wall) or a **geometric duplicate** (same position). Two faces of one chain are not a duplicate. [ADR 0004](Docs/adr/0004-two-ways-of-face-duplicate.md)
- **Segment duplicate** — the same segment measured in two chains. A shared end face of `a–b` and `b–c` is not one.
- **Duplicate representative** — the stored segment of an adjacent chain that replaces a removed one. Do not say "replacement" without naming it.
- **Needed dimension** — a measurement without a duplicate representative. Losing it rolls the view back.
- **Face table** — per-run lookup from a face's stable key to its Revit reference. A `DimLine` carries only the keys.

### Scoring

- **`DimLineScore`** / **`DimPairScore`** — the sum of coefficients of one line / of a source pair. [Score](Docs/AutoDimension-Model.md#счёт-dimlinescore)
- **`DimLineContext`** — per-run measurement of lines: walls, weight, gaps and score.
- **Known-face score** — a line scored against its stored faces instead of faces it collects itself.
- **Wall sets.** **Wall axes** — targets for extended lines. **Gap walls** — visible thick and curtain walls. **Gap obstacles** — gap walls plus column edges, for the score. **Shift obstacles** — gap walls plus existing dimensions; line shifts stop at them. **Clearance walls** — what the stage 09 movement clearance is checked against.
- **Tie rule** — results within `DimLineScoreTieShare` of the best are equal; the shift toward the plan or room centre decides first on stage 05. [Merge](Docs/AutoDimension-Merging.md#жадная-склейка)
- **U, C, X, D, R, M** — quality metrics of a whole view. [Placement](Docs/AutoDimension-Planning.md#оценка-всего-вида)

### Merging and placement

- **Merge** — joining two parallel lines: `nest`, `merge` or `join`. [Merging](Docs/AutoDimension-Merging.md)
- **Plan merge (07)** — joins lines of all rooms and the perimeter before faces are selected.
- **Shared-face merge (08)** — joins chains that share a face or touch at the ends.
- **Final collinear merge (09)** — the last merge, inside line placement.
- **Retained merge** — any merge after faces are selected (08 and 09), scored by known faces.
- **Stay reason** — why a pair stayed apart: `StayReason`, built where the refusal is decided, never parsed from the text.
- **Line placement (09)** — the search for line shifts after stage 08. Do not say "axis plan".
- **Verdict** — the decision after creation, `PlanVerification.Judge`: roll back or keep.
- **Text layout** — choosing label places and writing them to Revit. [Text layout](Docs/AutoDimension-TextLayout.md)

## ClashWorks

- **Refusal** — why a clash gets no opening or task: `ClashOpeningRefusal`. `Forbidden` sends the clash to «Активн.», `NoIntersection` counts it solved.
- **Opening rules** — the refusals of [«Правила коротко»](Docs/ClashWorks.md#правила-коротко) in one fixed order (`ClashOpeningRules`).
- **Review activity** — what the review window waits for and whether a new request may start (`ClashReviewActivity`).
- **Status writer** — writes statuses into a report away from the window thread (`ClashReportStatusWriter`).

## Foundation

- **Plan XYZ** — coordinates on the cut plane (`LevelHelper.GetCutPlaneElevation`). Directions are in XY (`Z = 0`).
- **Adapter** — a thin Revit wrapper around pure logic. One adapter is a hypothetical seam. Two make it a real seam.
- **Frozen zone** — see [`RevitUtils/AGENTS.md`](RevitUtils/AGENTS.md).
