# Remove Redundant Coefficients (TextMargin, Proximity) and Update Collinearity Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

## Overview

1. Remove line scoring coefficient `TextMargin` from `DimLineScore` and its configuration thresholds `PairWallBufferMinMm` / `PairWallBufferMaxMm` from `DimensionThresholds` and `DimensionSettingsCatalog`. Clean up dead obstacle buffer calculation in `PairTextPacking`.
2. Remove pair scoring coefficient `Proximity` from `DimPairScore` and `RoomLineMerger`.
3. Update pair scoring coefficient `Collinearity`:
   - Check strictly longitudinal distances (along-axis gap / overlap).
   - Longitudinal distance $\le 100\text{ mm} \to +1$ (including along overlap $\le 0$).
   - Longitudinal distance $\ge 1500\text{ mm} \to -1$.
   - Linear interpolation between $100\text{ mm}$ and $1500\text{ mm}$: $1 - 2\cdot\operatorname{NormalizeRange}(\text{alongGap}, 100, 1500)$.
4. Update unit tests in `AutoDimensionModule.Tests` and documentation in `Docs/`.

---

## File Structure

- **Modified:**
  - `AutoDimensionModule/Core/DimLineScore.cs`: remove `TextMargin` property, format factor, and gate total addition.
  - `AutoDimensionModule/Core/DimPairScore.cs`: remove `Proximity`, update `CollinearityShare` and `Total`.
  - `AutoDimensionModule/Core/DimensionThresholds.cs`: remove `PairWallBufferMinMm` and `PairWallBufferMaxMm`.
  - `AutoDimensionModule/Core/DimensionSettingsCatalog.cs`: remove buffer thresholds, update `MergePairMinScore` (max 9, factors list).
  - `AutoDimensionModule/Services/RoomLineMerger.cs`: call updated `CollinearityShare`, remove `gapMm` from pair scoring and `Proximity` from inputs/header.
  - `AutoDimensionModule/Services/DimLineContext.cs`: stop computing/assigning `TextMargin`.
  - `AutoDimensionModule/Services/PairTextPacking.cs`: remove `CalculateAbsoluteMargin` and dead boundary measurement routines.
  - `AutoDimensionModule/Services/DimensionReferenceCounter.cs`: simplify `EvaluateTextPacking`, remove `_roomBoundaries`.
  - `AutoDimensionModule/Services/PlanWallAxes.cs`: remove `BuildPackingBoundary`.
  - `AutoDimensionModule/Services/RoomBoundaryCollector.cs`: remove `RegisterRoomBoundary` call.
  - `AutoDimensionModule.Tests/...`: update tests matching modified symbols and formulas.
  - `Docs/AutoDimension-Model.md`: update coefficients tables, totals, formulas, and comparison table.
  - `Docs/AutoDimension-Rooms.md`: update descriptions of collinearity and line life cycle.
  - `Docs/AutoDimension-TextLayout.md`: update references to text evaluation.
- **Removed (if completely obsolete):**
  - `AutoDimensionModule.Tests/PairTextMeanDepthTests.cs` (only tested obstacle buffer depth).
  - `AutoDimensionModule.Tests/PairTextPackingBoundaryTests.cs` (only tested obstacle boundary collection).

---

## Tasks

### Task 1: Update `Collinearity` and Remove `Proximity` in `DimPairScore`

**Files:**

- Modify: `AutoDimensionModule/Core/DimPairScore.cs`
- Modify: `AutoDimensionModule/Services/RoomLineMerger.cs`
- Modify: `AutoDimensionModule.Tests/CollinearityScoreTests.cs`

- [ ] **Step 1: Write updated test for `CollinearityShare` in `CollinearityScoreTests.cs`**
      Add unit tests asserting:
  - alongGap <= 100 mm (including negative / overlap) -> +1
  - alongGap == 450 mm -> 0.5
  - alongGap == 800 mm -> 0
  - alongGap == 1150 mm -> -0.5
  - alongGap >= 1500 mm -> -1
- [ ] **Step 2: Update `DimPairScore.cs`**
  - Remove `Proximity` property from record struct.
  - Remove `BestPairGapMm`, `MaxPairGapMm`, `PenaltyPairGapMm`, and `ProximityShare`.
  - Define `CollinearityBestAlongGapMm = 100` and `CollinearityMaxAlongGapMm = 1500`.
  - Update `CollinearityShare(double alongGapMm) => 1 - 2 * DimLineScore.NormalizeRange(alongGapMm, CollinearityBestAlongGapMm, CollinearityMaxAlongGapMm)`.
  - Update `Total => Rooms + Shift + Overlap + Collinearity + Common + WallBetween + Unique + Duplicates + Center`.
  - Update `FormatFactors` (remove Proximity).
  - Update `Calculate(double rooms, double shift) => new(rooms, shift)`.
- [ ] **Step 3: Update `RoomLineMerger.cs`**
  - Update `CalculateBasePairScore`:
    - Remove `gapMm` calculation.
    - Call `DimPairScore.Calculate(rooms, shift)`.
    - Call `Collinearity = DimPairScore.CollinearityShare(UnitManager.FootToWholeMm(-pair.AlongOverlap))`.
    - Update `Inputs`: remove `Proximity(...)`, format `Collinearity(along gap {mm} mm)`.
  - Update header description in line 66 (remove Proximity).
- [ ] **Step 4: Update `CollinearityScoreTests.cs` and run them**
      Run `dotnet test ../AutoDimensionModule.Tests --filter FullyQualifiedName~CollinearityScoreTests`.

### Task 2: Remove `TextMargin` from `DimLineScore` and Settings

**Files:**

- Modify: `AutoDimensionModule/Core/DimLineScore.cs`
- Modify: `AutoDimensionModule/Core/DimensionThresholds.cs`
- Modify: `AutoDimensionModule/Core/DimensionSettingsCatalog.cs`
- Modify: `AutoDimensionModule/Services/DimLineContext.cs`

- [ ] **Step 1: Update `DimLineScore.cs`**
  - Remove `internal double TextMargin { get; init; }`.
  - In `GateTotal`: remove `+ TextMargin`.
  - In `FormatFactors()`: remove `+ " + margin=" + FormatValue(TextMargin)`.
  - Update comments lines 32 & 47.
- [ ] **Step 2: Update `DimensionThresholds.cs` and `DimensionSettingsCatalog.cs`**
  - Remove `PairWallBufferMinMm` and `PairWallBufferMaxMm` from `DimensionThresholds.cs`.
  - Remove their definitions from `DimensionSettingsCatalog.Items`.
  - Update `MergePairMinScore` in `DimensionSettingsCatalog.Items`: `Max = 9`, update description (remove Proximity, до 9).
- [ ] **Step 3: Update `DimLineContext.cs`**
  - In `AddTextAndGapScores`: remove assignment to `TextMargin`.
  - Update comment at line 147.

### Task 3: Clean Up Dead Buffer Packing Code

**Files:**

- Modify: `AutoDimensionModule/Services/PairTextPacking.cs`
- Modify: `AutoDimensionModule/Services/DimensionReferenceCounter.cs`
- Modify: `AutoDimensionModule/Services/PlanWallAxes.cs`
- Modify: `AutoDimensionModule/Services/RoomBoundaryCollector.cs`
- Delete: `AutoDimensionModule.Tests/PairTextMeanDepthTests.cs`
- Delete: `AutoDimensionModule.Tests/PairTextPackingBoundaryTests.cs`

- [ ] **Step 1: Simplify `PairTextPacking.cs`**
  - Remove `CalculateAbsoluteMargin`.
  - Remove `BufferSpace` struct and `Space` property from `Result`.
  - Remove `MeasureBufferSpace` and boundary projection/clipping routines (`_packingBoundary`, `_depthBoundary`, `_projectedBoundary`, `ProjectBoundary`, `TraceObstacleIntervals`, `CalculateMeanDepth`).
  - Keep `PackTextRows` for calculating `DensityRows`.
  - Simplify `EvaluateAvailableSpace` (only calls `PackTextRows`).
- [ ] **Step 2: Simplify `DimensionReferenceCounter.cs`, `PlanWallAxes.cs`, `RoomBoundaryCollector.cs`**
  - Remove `_roomBoundaries` and `RegisterRoomBoundary` from `DimensionReferenceCounter.cs`.
  - Remove `BuildPackingBoundary` from `PlanWallAxes.cs`.
  - Remove `RegisterRoomBoundary` call from `RoomBoundaryCollector.cs`.
- [ ] **Step 3: Remove obsolete test files**
  - Delete `AutoDimensionModule.Tests/PairTextMeanDepthTests.cs` and `AutoDimensionModule.Tests/PairTextPackingBoundaryTests.cs`.

### Task 4: Fix and Align Existing Tests in `AutoDimensionModule.Tests`

**Files:**

- Modify: `AutoDimensionModule.Tests/CoefficientContractTests.cs`
- Modify: `AutoDimensionModule.Tests/DimLineScoreTests.cs`
- Modify: `AutoDimensionModule.Tests/CombinedMergeTests.cs`
- Modify: `AutoDimensionModule.Tests/ResultScoreTests.cs`
- Modify: `AutoDimensionModule.Tests/LazyMergeQueueTests.cs`
- Modify: `AutoDimensionModule.Tests/WallBetweenScoreTests.cs`
- Modify: `AutoDimensionModule.Tests/PairPackingMergeTests.cs`
- Modify: `AutoDimensionModule.Tests/PairTextPackingTests.cs`
- Modify: `AutoDimensionModule.Tests/DimensionAnalysisTests.cs`
- Modify: `AutoDimensionModule.Tests/DuplicateLineFilterTests.cs`
- Modify: `AutoDimensionModule.Tests/ReferenceLedgerRulesTests.cs`
- Modify: `AutoDimensionModule.Tests/RetainedLineScoreTests.cs`
- Modify: `AutoDimensionModule.Tests/SharedSupportsScoreTests.cs`

- [ ] **Step 1: Update `CoefficientContractTests.cs`**
  - Remove `"Proximity"` from `EachPairCoefficientContributesExactlyOnce`.
  - Remove obsolete buffer tests (`TextAtBufferCapEqualsOpenSpaceWithNonDefaultSettings`, `ActualPackingAtCapMatchesUnobstructedPacking`).
  - Update `PairDistancesAreSymmetricAndLineFactorsAreBounded`.
  - Remove `TextMargin` check in `PrepareAndScoreLine`.
- [ ] **Step 2: Update `DimLineScoreTests.cs`**
  - Remove `ProximityIsOneUpTo150AndZeroAt1500`.
  - Update `PairTotalSumsOnlyPairShares` and `ScoreBelowMinimumIsRefused`.
  - Update `Pair(...)` helper constructor.
- [ ] **Step 3: Update `CombinedMergeTests.cs` & `ResultScoreTests.cs`**
  - Update `DimPairScore` constructors (`new DimPairScore(rooms, shift)`).
  - Remove `TextMargin` assertions.
- [ ] **Step 4: Update `PairPackingMergeTests.cs` & `PairTextPackingTests.cs`**
  - Update upper bound in `PairUpperBoundEqualToMinimumStillMeasuresEveryAllowedAxis` (5 instead of 6).
  - Remove obsolete tests asserting on `PairWallBuffer` and `CalculateAbsoluteMargin`.
- [ ] **Step 5: Update remaining tests (`DuplicateLineFilterTests`, `RetainedLineScoreTests`, `SharedSupportsScoreTests`, etc.)**
  - Remove `.TextMargin` properties and adjust `new DimPairScore` call sites.
- [ ] **Step 6: Run full test suite**
      Run `dotnet test ../AutoDimensionModule.Tests` and ensure all tests pass.

### Task 5: Update Documentation

**Files:**

- Modify: `Docs/AutoDimension-Model.md`
- Modify: `Docs/AutoDimension-Rooms.md`
- Modify: `Docs/AutoDimension-TextLayout.md`

- [ ] **Step 1: Update `Docs/AutoDimension-Model.md`**
  - Update `DimLineScore` table: remove `TextMargin`, update sum $\le 9$.
  - Update `DimPairScore` table: remove `Proximity`, update sum $\le 9$, update `Collinearity` row (best $\le 100\text{ mm} \to +1$, worst $\ge 1500\text{ mm} \to -1$, linear between, checked strictly longitudinally).
  - Update `Collinearity` section.
  - Remove `TextMargin` section (keep `DensityRows`).
  - Update comparison tables (remove `Proximity` and `TextMargin` rows).
- [ ] **Step 2: Update `Docs/AutoDimension-Rooms.md` and `Docs/AutoDimension-TextLayout.md`**
  - Remove mentions of `TextMargin` and `Proximity`.
  - Update descriptions of collinearity and available space.
- [ ] **Step 3: Run GitNexus graph change detection**
      Run `node .gitnexus/run.cjs detect-changes --scope all --repo .`.
