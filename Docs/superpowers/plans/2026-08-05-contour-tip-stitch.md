# Contour Tip-Stitch Fallback Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Заменить arrangement fallback на жадную сшивку tip↔tip с midpoint ≤ `ContourRayMaxExtensionMm`.

**Architecture:** `WallContourTipStitcher.TryStitch` в GeometryUtils; wire в `PerimeterContour` при `FailureReason`; удалить ArrangementCloser.

**Tech Stack:** C# + PolySharp, GeometryUtils, xUnit, пороги как `WallContourRayCloserTests`.

**Spec:** [`Docs/superpowers/specs/2026-08-05-contour-tip-stitch-design.md`](../specs/2026-08-05-contour-tip-stitch-design.md)

## Global Constraints

- Не менять `WallContourRayCloser.Close`, merger, числа `DimensionThresholds`.
- Удалить arrangement closer (код + тесты + wire).
- Коммиты только по запросу пользователя.
- Verify: `dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj -c Debug.R23 --filter "FullyQualifiedName~WallContour"`
- GitNexus `impact` before editing `PerimeterContour.Build`; `detect_changes` before commit.

---

## File Structure

- Create: `GeometryUtils/WallContourTipStitcher.cs`
- Create: `GeometryUtils.Tests/WallContourTipStitcherTests.cs`
- Modify: `AutoDimensionModule/Services/PerimeterContour.cs`
- Delete: `GeometryUtils/WallContourArrangementCloser.cs`, `GeometryUtils.Tests/WallContourArrangementCloserTests.cs`
- Modify: `Docs/AutoDimension.md`, `GeometryUtils/AGENTS.md`
- Spec arrangement: delete or add superseded note at top of old spec/plan

---

### Task 1: TipStitcher + tests; delete ArrangementCloser

**Files:** create TipStitcher + tests; delete ArrangementCloser (+ tests); update AGENTS.md

**Interfaces:**

```csharp
public static class WallContourTipStitcher
{
    public static WallContourBuildResult? TryStitch(
        IReadOnlyList<WallContourSourceSegment> segments,
        double maxExtension,
        double tolerance);
}
```

- [ ] **Step 1:** Write `WallContourTipStitcherTests` (rectangle; tip gap ~1200 closes; tip gap ~2000 null; optional multi-gap).
- [ ] **Step 2:** RED — compile/tests fail without TipStitcher.
- [ ] **Step 3:** Implement `TryStitch` per spec (greedy tip, midpoint, ray break, ring close).
- [ ] **Step 4:** GREEN — TipStitcher tests PASS.
- [ ] **Step 5:** Delete ArrangementCloser + ArrangementCloserTests; fix AGENTS.md coverage row.
- [ ] **Step 6:** `dotnet test … --filter WallContour` PASS (no Arrangement refs).
- [ ] **Step 7:** Commit only if user asks.

---

### Task 2: Wire PerimeterContour + docs

**Files:** `PerimeterContour.cs`, `Docs/AutoDimension.md`; supersede old arrangement spec/plan

- [ ] **Step 1:** Replace arrangement block with:

```csharp
LogHangInfo(contour.Hangs, logger);
LogDroppedInfo(contour.Dropped, logger);

if (contour.FailureReason is not null)
{
    WallContourBuildResult? stitched = WallContourTipStitcher.TryStitch(
        sources, Thresholds.MaxExtension, GeometryTolerance);

    if (stitched is not null)
    {
        logger?.LogInformation(
            "Контур периметра: tip-stitch fallback замкнул контур (Close: {Reason})",
            contour.FailureReason);
        contour = new WallContourBuildResult(
            stitched.Edges, stitched.Stats, null, [], contour.Dropped);
    }
}
```

Remove SourceId coverage guard (arrangement-specific). Keep hang log **before** stitch.

- [ ] **Step 2:** Docs 1c: tip-stitch instead of arrangement; note arrangement superseded.
- [ ] **Step 3:** Build AutoDimensionModule Debug.R23 + WallContour tests.
- [ ] **Step 4:** Commit only if user asks.

---

### Task 3: HITL TEST_AR2_M3 (human)

- [ ] Rebuild, Auto Dimension, check log for tip-stitch / 5231296 hang.

---

## Self-review

| Spec | Task |
|------|------|
| Replace arrangement | 1–2 |
| Ray threshold, sources input | 1–2 |
| Midpoint greedy + ring | 1 |
| Docs | 2 |
| HITL | 3 |
