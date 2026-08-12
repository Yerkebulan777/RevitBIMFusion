# Room Offset After Merge Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans (inline). Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Merge room boundary lines on finish geometry, then apply one inward table offset per merged line using max room area.

**Architecture:** `RoomOffsetLineBuilder.Build` creates finish `RoomLine` (no table offset). `RoomLineMerger.MergeLines` merges on finish `PerpOffset` without `MergePerpOffset`. `RoomOffsetLineBuilder.ApplyOffset` shifts each line once. Filter unchanged.

**Tech Stack:** C# / Revit API / AutoDimensionModule / GeometryUtils

## Global Constraints

- Follow STYLEGUIDE.md; build all TFM; verify with Debug.R23.
- Spec: `Docs/superpowers/specs/2026-08-12-room-offset-after-merge-design.md`
- Area for offset = max `Room.Area` among `line.Rooms`; length = `AlongMax - AlongMin`.
- Do not change merge thresholds or two-stage greedy algorithm.

## Files

| File | Change |
|------|--------|
| `AutoDimensionModule/Models/DimensionModels.cs` | Remove `MergePerpOffset` |
| `AutoDimensionModule/Services/RoomOffsetLineBuilder.cs` | Finish Build + `ApplyOffset` |
| `AutoDimensionModule/Services/RoomLineMerger.cs` | Use `PerpOffset` only; rename to `MergeLines` |
| `AutoDimensionModule/Services/RoomBoundaryCollector.cs` | Build → Merge → Offset → Filter |
| `Docs/AutoDimension-Rooms.md`, `AutoDimension.md`, `AGENTS.md` | Pipeline order |

### Task 1: Model + builder + merger + collector + docs

- [x] Remove `MergePerpOffset` from `RoomLine`
- [x] Finish `Build` + `ApplyOffset` (max room area)
- [x] Merger compares `PerpOffset`; drop `ResolveMergePerpOffset`
- [x] Wire collector; update docs
- [x] `dotnet build AutoDimensionModule -c Debug.R23` (0 errors; host publish blocked by running Revit)
