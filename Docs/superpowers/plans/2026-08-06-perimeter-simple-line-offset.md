# Perimeter simple line offset — implementation plan

> Spec: [`../specs/2026-08-06-perimeter-simple-line-offset-design.md`](../specs/2026-08-06-perimeter-simple-line-offset-design.md)

**Goal:** Replace contour offset + corner trim with per-line outward `CreateOffset` + 150 mm end extension.

**Risk:** LOW — only `PerimeterDimensionService.DrawDebugLines` calls `Apply`; public API unchanged.

## Tasks

1. Add `PerimeterOffsetLineExtensionMm = 150` to `DimensionThresholds` (step 1c).
2. Rewrite `PerimeterContourOffset.Apply`: centroid sign → `CreateOffset` → extend both ends; no components/trim.
3. `dotnet build -c Debug.R23` (AutoDimensionModule / solution).

Docs already updated in brainstorming.
