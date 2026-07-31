# Perimeter Flood-Primary Implementation Plan

> **Status:** Complete (PR #30).

> **For agentic workers:** Implement task-by-task. Steps use checkbox syntax.

**Goal:** Walls selected by flood exposure thresholds; topology only confirms under-exposed facade walls and feeds debug contour.

**Architecture:** `MeasureOutsideLength` + `IsExposedEnough(500/0.5)` → primary candidates; `ExteriorCycle ∩ outside>0` → topologyConfirmed; `StampHalfWidth ≥ CellSize`.

**Tech Stack:** C# / Revit API, `GridFloodFill`, `TopologyBuilder`, `PlanDimensionThresholds`.

## Global Constraints

- net47 / net48 / net8.0-windows
- No corner chains, no region labeling
- Keep `VoteOutsideSide` sampling compatible with length measurement
- Spec: `Docs/superpowers/specs/2026-07-31-perimeter-flood-primary-design.md`

---

### Task 1: Thresholds + GridFloodFill

**Files:**
- Modify: `AutoDimensionModule/Core/PlanDimensionThresholds.cs`
- Modify: `RevitUtils/Helpers/GridFloodFill.cs`

- [x] Add `PerimeterGridCellMm=300`, `PerimeterMinFacadeLengthMm=500`, `PerimeterFacadeRatio=0.5`
- [x] `StampHalfWidth = max(halfWidth, CellSize)`
- [x] Add `MeasureOutsideLength`; return sample counts from `CountOutsideSamples` for length scaling
- [x] Keep `IsSegmentOutside` / `VoteOutsideSide` working

### Task 2: PerimeterElementFinder flood-primary

**Files:**
- Modify: `AutoDimensionModule/Services/PerimeterElementFinder.cs`

- [x] Aggregate plus/minus/axis per element; `IsExposedEnough`
- [x] Point footprints stay on `IsSegmentOutside`
- [x] Wall selection = flood candidates ∪ topologyConfirmed (`ExteriorCycle` ∩ `anyOutside>0`)
- [x] Logging: selected / rejects / topologyConfirmed

### Task 3: Docs + build

**Files:**
- Modify: `AutoDimensionModule/AGENTS.md`, `Docs/AutoDimension.md`

- [x] Document flood-primary + thresholds + fallback
- [x] `dotnet build -c Debug.R19`, `Debug.R23`, `Debug.R26`
