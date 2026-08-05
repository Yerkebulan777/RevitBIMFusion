# Tip-stitch ray meeting Implementation Plan

> **For agentic workers:** execute task-by-task.

**Goal:** Tip-stitch принимает стык по пересечению осей в ±`ContourRayMaxExtensionMm`, когда tip↔tip > ray (кейс 5231296).

**Architecture:** Расширить `WallContourTipStitcher.FindBestCandidate` / `CloseRing`; проброс `MinTurnSin` из `PerimeterContour`.

**Tech Stack:** C# GeometryUtils + xUnit

---

### Task 1: TipStitcher ray meeting + tests

**Files:** `GeometryUtils/WallContourTipStitcher.cs`, `GeometryUtils.Tests/WallContourTipStitcherTests.cs`, wire `PerimeterContour`, docs

- [x] Ray candidate + CloseRing ray
- [x] Test tip>ray & intersection in ray → closes
- [x] Wire MinTurnSin
- [x] Docs AutoDimension / AGENTS / design spec
