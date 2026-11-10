# Dimension Line Text Collision Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Ensure dimension text outline does not collide with neighbor dimension lines or existing dimension lines, with special exclusion for own line on row 0, across Stage 14 (placement) and Stage 15 (creation/layout).

**Architecture:** Two-tier obstacle model in `LabelBatchLayout` with static obstacles (walls, columns, existing dimension lines) and dynamic active chain lines (`ChainDimensionLine`) with per-label `ChainId` filtering.

**Tech Stack:** C# 14, .NET 8 / .NET Framework 4.8, xUnit, Revit API 2019–2026.

**Spec:** [2026-11-10-dimension-line-text-collision-design.md](file:///c:/Users/y.zhumabayev/Documents/GitHub/RevitBIMFusion/docs/superpowers/specs/2026-11-10-dimension-line-text-collision-design.md)

## Global Constraints

- Target Revit 2023 (`Debug.R23`) and xUnit test suite (`net8.0`).
- No DI container, no MVVM.
- Code style: clear -> simple -> efficient (STYLEGUIDE.md).
- Stale docs are bugs: keep `Docs/AutoDimension-TextLayout.md` updated in the same commit.
- In `AutoDimensionModule.Tests`, compile pure logic without Revit API dependencies.

## Review Focus

1. **Row 0 on own chain:** Candidate at `Row == 0 && Side > 0` must NOT be blocked by its own dimension line.
2. **Row 0 with crossing neighbor line:** Candidate at `Row == 0 && Side > 0` MUST be blocked if a neighbor's dimension line intersects its text frame.
3. **Row > 0 intersecting own line:** Candidate at `Row > 0` or `Side < 0` MUST be blocked if its frame intersects its own dimension line.
4. **Stage 14 optimization:** If chain A's candidate axis places its text on chain B's dimension line, `PlanKey.C` increases and optimizer chooses an axis free of collision.
5. **Existing dimension lines in view:** Preserved foreign dimensions in the view have their lines treated as static obstacles for all new text.

---

### Task 1: Add Model `ChainDimensionLine` and Core Collision Logic in `LabelBatchLayout`

**Files:**

- Modify: `AutoDimensionModule/Services/TextLayout/LabelLayoutModels.cs`
- Modify: `AutoDimensionModule/Services/TextLayout/LabelBatchLayout.cs`
- Test: `AutoDimensionModule.Tests/LabelBatchLayoutDimensionLineCollisionTests.cs`

**Interfaces:**

- Produces: `internal readonly record struct ChainDimensionLine(int ChainId, LabelQuad Frame)`
- Updates: `LabelBatchLayout.ArrangeLabels(..., IReadOnlyList<ChainDimensionLine>? chainLines = null)`

- [ ] **Step 1: Write the failing tests**
      Create `AutoDimensionModule.Tests/LabelBatchLayoutDimensionLineCollisionTests.cs` testing:

1. `OwnDimensionLineDoesNotBlockRow0Candidate`: Text on row 0 of chain 0 is free when only chain 0's line is present.
2. `NeighborDimensionLineBlocksRow0Candidate`: Text on row 0 of chain 0 is blocked when chain 1's line intersects its frame.
3. `OwnDimensionLineBlocksRowCandidateWhenIntersects`: Text on reverse side or row > 0 of chain 0 is blocked if it intersects chain 0's line.

- [ ] **Step 2: Run tests to verify they fail**
      Run: `dotnet test ..\AutoDimensionModule.Tests --filter FullyQualifiedName~LabelBatchLayoutDimensionLineCollisionTests`
      Expected: FAIL (compilation error: `ChainDimensionLine` does not exist or parameter not supported).

- [ ] **Step 3: Implement `ChainDimensionLine` and collision check in `LabelBatchLayout`**

1. In `LabelLayoutModels.cs`:
   ```csharp
   internal readonly record struct ChainDimensionLine(int ChainId, LabelQuad Frame);
   ```
2. In `LabelBatchLayout.cs`:
   - Add `IReadOnlyList<ChainDimensionLine>? chainLines = null` to `ArrangeLabels`.
   - Store `ChainLines` in `Batch`.
   - In `IsCandidateFree` and `IsObstacleClear` (or helper `IsDimensionLineClear(Batch batch, int labelIndex, LabelCandidate candidate)`):
     ```csharp
     private static bool IsDimensionLineClear(Batch batch, int labelIndex, LabelCandidate candidate)
     {
         if (batch.ChainLines is null || batch.ChainLines.Count == 0) return true;
         int ownChainId = batch.Labels[labelIndex].ChainId;
         for (int i = 0; i < batch.ChainLines.Count; i++)
         {
             ChainDimensionLine line = batch.ChainLines[i];
             if (line.ChainId == ownChainId && candidate.Row == 0 && candidate.Side > 0)
                 continue;
             if (candidate.Frame.Intersects(line.Frame))
                 return false;
         }
         return true;
     }
     ```
   - Wire `IsDimensionLineClear` into candidate validation in `LabelBatchLayout`.

- [ ] **Step 4: Run tests to verify they pass**
      Run: `dotnet test ..\AutoDimensionModule.Tests --filter FullyQualifiedName~LabelBatchLayoutDimensionLineCollisionTests`
      Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add AutoDimensionModule/Services/TextLayout/LabelLayoutModels.cs AutoDimensionModule/Services/TextLayout/LabelBatchLayout.cs AutoDimensionModule.Tests/LabelBatchLayoutDimensionLineCollisionTests.cs
git commit -m "feat(autodim): add chain dimension lines collision check to LabelBatchLayout"
```

---

### Task 2: Dimension Line Helper & Conflict Report Support in `LabelGeometry`

**Files:**

- Modify: `AutoDimensionModule/Services/TextLayout/LabelGeometry.cs`
- Test: `AutoDimensionModule.Tests/LabelGeometryTests.cs`

**Interfaces:**

- Produces: `LabelGeometry.CreateDimensionLineQuad(double alongMinMm, double alongMaxMm, double perpMm, double dx, double dy, double overhangMm = 0)`
- Updates: `LabelGeometry.BuildConflictReport` and `CountObstacleHits` to accept dimension line hit testing.

- [ ] **Step 1: Write the failing tests**
      In `AutoDimensionModule.Tests/LabelGeometryTests.cs`, add tests:

1. `CreateDimensionLineQuad_ComputesExpectedCenterAndDimensions`
2. `CountObstacleHits_IncludesNeighborDimensionLines`

- [ ] **Step 2: Run tests to verify they fail**
      Run: `dotnet test ..\AutoDimensionModule.Tests --filter FullyQualifiedName~LabelGeometryTests`
      Expected: FAIL.

- [ ] **Step 3: Implement `CreateDimensionLineQuad` and update conflict reporting**

1. In `LabelGeometry.cs`:
   Implement:
   ```csharp
   internal static LabelQuad CreateDimensionLineQuad(double alongMinMm, double alongMaxMm, double perpMm, double dx, double dy, double overhangMm = 0)
   {
       double totalHalfLengthMm = ((alongMaxMm - alongMinMm) / 2.0) + overhangMm;
       double midAlongMm = (alongMinMm + alongMaxMm) / 2.0;
       LabelPoint center = (new LabelPoint(dx, dy) * UnitManager.MmToFoot(midAlongMm)) + (new LabelPoint(-dy, dx) * UnitManager.MmToFoot(perpMm));
       return new LabelQuad(center, new LabelPoint(dx, dy), UnitManager.MmToFoot(totalHalfLengthMm), UnitManager.MmToFoot(1.0));
   }
   ```
2. Update conflict reporting to include `ChainDimensionLine` obstacles where appropriate.

- [ ] **Step 4: Run tests to verify they pass**
      Run: `dotnet test ..\AutoDimensionModule.Tests --filter FullyQualifiedName~LabelGeometryTests`
      Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add AutoDimensionModule/Services/TextLayout/LabelGeometry.cs AutoDimensionModule.Tests/LabelGeometryTests.cs
git commit -m "feat(autodim): add CreateDimensionLineQuad and conflict reporting support"
```

---

### Task 3: Stage 14 Dynamic Axis Line Collisions in `PlanEvaluation`

**Files:**

- Modify: `AutoDimensionModule/Services/PlanEvaluation.cs`
- Test: `AutoDimensionModule.Tests/PlanEvaluationDimensionLineCollisionTests.cs`

**Interfaces:**

- Consumes: `ChainDimensionLine`, `LabelGeometry.CreateDimensionLineQuad`
- Updates: `PlanEvaluation.EvaluatePlan` to build `ChainDimensionLine` for each chain at current `axes[m]` and pass to `LabelBatchLayout.ArrangeLabels`.

- [ ] **Step 1: Write the failing test**
      Create `AutoDimensionModule.Tests/PlanEvaluationDimensionLineCollisionTests.cs`:
- Set up two parallel chains where Chain 0 has a text label. At Axis 0, Chain 0's text is placed in Row 1 which collides with Chain 1's dimension line at Axis 0.
- Verify that `EvaluatePlan` detects the collision (higher `PlanKey.C` or pushes label) when Chain 1's line is present.

- [ ] **Step 2: Run test to verify it fails**
      Run: `dotnet test ..\AutoDimensionModule.Tests --filter FullyQualifiedName~PlanEvaluationDimensionLineCollisionTests`
      Expected: FAIL.

- [ ] **Step 3: Implement dynamic chain line generation in `PlanEvaluation.EvaluatePlan`**

1. In `PlanEvaluation.cs`, in `EvaluatePlan`:
   Build active chain dimension lines:
   ```csharp
   var chainLines = new ChainDimensionLine[chains.Count];
   for (int m = 0; m < chains.Count; m++)
   {
       ChainFact fact = chains[m].Fact;
       double perpMm = chains[m].AxesMm[axes[m]];
       double overhangMm = DimensionThresholds.DimensionLineOverhangMm;
       LabelQuad lineQuad = LabelGeometry.CreateDimensionLineQuad(fact.AlongMinMm, fact.AlongMaxMm, perpMm, fact.Dx, fact.Dy, overhangMm);
       chainLines[m] = new ChainDimensionLine(m, lineQuad);
   }
   ```
2. Pass `chainLines` to `LabelBatchLayout.ArrangeLabels(labels, obstacles, _indexes, abortUnresolved: abortUnresolved, cache: _candidateCache, chainLines: chainLines)`.
3. Update `CountObstacleHits` in `EvaluatePlan` to also check `chainLines` (with the same own chain row 0 exclusion).

- [ ] **Step 4: Run test to verify it passes**
      Run: `dotnet test ..\AutoDimensionModule.Tests --filter FullyQualifiedName~PlanEvaluationDimensionLineCollisionTests`
      Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add AutoDimensionModule/Services/PlanEvaluation.cs AutoDimensionModule.Tests/PlanEvaluationDimensionLineCollisionTests.cs
git commit -m "feat(autodim): include dynamic chain dimension lines in Stage 14 PlanEvaluation"
```

---

### Task 4: Stage 15 Final Layout and Existing Dimension Lines in `DimensionTextLayoutSession`

**Files:**

- Modify: `AutoDimensionModule/Services/DimensionTextLayoutSession.cs`
- Test: `AutoDimensionModule.Tests/DimensionTextLayoutSessionLineCollisionTests.cs`

**Interfaces:**

- Consumes: `ExistingLinearDimensionPolicy.CollectDimensionAxes`, `ChainDimensionLine`
- Updates: `DimensionTextLayoutSession.CollectObstacles` and `CalculateTextLayout`

- [ ] **Step 1: Write the failing test**
      Create `AutoDimensionModule.Tests/DimensionTextLayoutSessionLineCollisionTests.cs` (or pure unit tests for line obstacle collection):
- Verify that existing dimension lines are included in `CollectObstacles`.
- Verify that in `CalculateTextLayout`, created dimension lines are passed as `ChainDimensionLine`.

- [ ] **Step 2: Run test to verify it fails**
      Run: `dotnet test ..\AutoDimensionModule.Tests --filter FullyQualifiedName~DimensionTextLayoutSessionLineCollisionTests`
      Expected: FAIL.

- [ ] **Step 3: Implement existing and created dimension line obstacles in `DimensionTextLayoutSession`**

1. In `DimensionTextLayoutSession`:
   - Accept existing dimension axes (`IReadOnlyList<PlanWallAxes.Axis>? existingDimensionAxes = null`) or read them.
   - In `CollectObstacles(XYZ along)`: convert existing dimension axes into `LabelObstacle` quads and add to `entries`.
   - In `CalculateTextLayout()`:
     Build `ChainDimensionLine[]` from created dimensions / landed facts.
     Pass `chainLines` to `LabelBatchLayout.ArrangeLabels(labels, obstacles, chainLines: chainLines)`.

- [ ] **Step 4: Run test to verify it passes**
      Run: `dotnet test ..\AutoDimensionModule.Tests --filter FullyQualifiedName~DimensionTextLayoutSessionLineCollisionTests`
      Expected: PASS.

- [ ] **Step 5: Commit**

```bash
git add AutoDimensionModule/Services/DimensionTextLayoutSession.cs AutoDimensionModule.Tests/DimensionTextLayoutSessionLineCollisionTests.cs
git commit -m "feat(autodim): include existing and created dimension lines in text layout session"
```

---

### Task 5: Documentation & Full Test Suite Verification

**Files:**

- Modify: `Docs/AutoDimension-TextLayout.md`

- [ ] **Step 1: Update documentation**
      In `Docs/AutoDimension-TextLayout.md` under section `## Занято`:
- Document that dimension lines of neighbors and existing dimensions are obstacles for the text outline (`LabelQuad`).
- Document the rule: on row 0 (`Row == 0 && Side > 0`), text sits above its own dimension line and does not collide with it, but collision with neighbor/existing lines is forbidden. In rows 1+ or `Side < 0`, collision with any line is forbidden.

- [ ] **Step 2: Run full unit test suite**
      Run: `dotnet test ..\AutoDimensionModule.Tests`
      Expected: All 2511+ tests PASS.

- [ ] **Step 3: Build Debug.R23 configuration**
      Run: `dotnet build -c "Debug.R23"`
      Expected: Build succeeds with 0 errors.

- [ ] **Step 4: Commit**

```bash
git add Docs/AutoDimension-TextLayout.md
git commit -m "docs(autodim): document dimension line obstacle rules for text layout"
```
