# Perimeter Outward Offset Implementation Plan

> **Superseded** by design [`2026-08-06-perimeter-simple-line-offset-design.md`](../specs/2026-08-06-perimeter-simple-line-offset-design.md):
> per-line `CreateOffset`, без `OrderContiguousComponents` / trim углов на шаге 1c.
> Код `PerimeterContourOffset` ещё реализует старый контурный офсет — нужна отдельная реализация.

**Goal:** Replace black 1c debug contour with outward offset by `PerimeterOffsetMm` (1000 mm) from axis `ContourLines`.

**Architecture:** `PlanarMath.OrderContiguousComponents` splits sides into chains; `PerimeterContourOffset` applies Revit `CreateOffset` + corner intersect; `PerimeterDimensionService` draws the result.

**Tech Stack:** C#, Revit API (`Line.CreateOffset`, `CurveLoop`), GeometryUtils `PlanarMath` / `TopologyPoint`.

## Global Constraints

- Build configs: `Debug.R19` / `Debug.R23` / `Debug.R26` (verify at least `Debug.R23`).
- PolySharp modern C# on all TFM.
- No DI; static services as today.
- Style: `STYLEGUIDE.md`.

---

### Task 1: OrderContiguousComponents

**Files:**
- Modify: `GeometryUtils/PlanarMath.cs`
- Modify: `GeometryUtils.Tests/PlanarMathTests.cs`
- Modify: `GeometryUtils/AGENTS.md` (one line)

**Interfaces:**
- Produces: `List<List<ContiguousSegmentPlacement>> OrderContiguousComponents(IReadOnlyList<PlanarSegment> segments)`
- `OrderContiguousSegments` flattens components (same public behavior)

- [ ] Add `OrderContiguousComponents`; refactor `OrderContiguousSegments` to flatten
- [ ] Tests: closed square → 1 component of 4; two disjoint segments → 2 components
- [ ] `dotnet test GeometryUtils.Tests`

### Task 2: PerimeterContourOffset

**Files:**
- Create: `AutoDimensionModule/Services/PerimeterContourOffset.cs`

**Interfaces:**
- Consumes: `OrderContiguousComponents`, `DimensionThresholds.PerimeterOffsetMm` / `EndpointGapMm`, `UnitManager`
- Produces: `static List<Line> Apply(IReadOnlyList<Line> contourLines, ILogger? logger = null)`

- [ ] Implement Apply per design (closed CurveLoop sign / open centroid sign / trim corners)
- [ ] Wire in `PerimeterDimensionService.DrawDebugLines`
- [ ] Update `Docs/AutoDimension.md` step 1c + `AutoDimensionModule/AGENTS.md`
- [ ] `dotnet build -c Debug.R23` (AutoDimensionModule / solution)

---
