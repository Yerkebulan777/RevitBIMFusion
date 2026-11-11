# AutoDimensionModule Simplification and Optimization Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Simplify and optimize the `AutoDimensionModule` codebase per `STYLEGUIDE.md` by eliminating wrapper methods, reducing LINQ allocations to single-pass loops, modernizing to primary constructors, and decomposing overlong methods, with zero regression across all 2474 tests and all supported target frameworks (net47, net48, net8.0-windows).

**Architecture:** Maintain strict stage separation (01–15) while refactoring internal service implementations: convert constructor field assignments to primary constructors, transform multi-pass LINQ queries into single-pass pre-allocated loops, and extract complex >80-line methods into concise helper functions using guard clauses and explaining variables.

**Tech Stack:** C# 14 (PolySharp 1.16.0), .NET 4.7 / .NET 4.8 / .NET 8.0-windows, Revit API 2019–2026, xUnit (`AutoDimensionModule.Tests`).

**Spec:** [2026-11-11-autodimension-simplification-and-optimization-design.md](file:///c:/Users/y.zhumabayev/Documents/GitHub/RevitBIMFusion/Docs/superpowers/specs/2026-11-11-autodimension-simplification-and-optimization-design.md)

## Global Constraints

- Target frameworks: Revit 2019 (`net47`), Revit 2023/2024 (`net48`), Revit 2025/2026 (`net8.0-windows`).
- All 2474 tests in `AutoDimensionModule.Tests` must continue to pass on `net8.0`.
- Zero build warnings with `-warnaserror` across `Debug.R19`, `Debug.R23`, and `Debug.R26`.
- Pipeline stages 01–15 (`DimStep`, `RoomBoundaryPipeline`, `DimLineJournal`, `DimensionSettingsCatalog`) must remain distinct and unmerged.
- Code style: clear -> simple -> stable -> efficient ([STYLEGUIDE.md](file:///c:/Users/y.zhumabayev/Documents/GitHub/RevitBIMFusion/STYLEGUIDE.md)).
- No `#nullable enable` in individual files (enabled globally).
- Signatures on a single line, max 5 parameters.

## Review Focus

1. **Target framework compatibility (net47/net48):** Primary constructors and PolySharp C# 14 syntax compile cleanly without invoking BCL methods missing in net47 (e.g. `MemoryExtensions` or .NET 8-only LINQ overloads).
2. **Behavioral invariance:** All 2474 existing tests pass with identical assertions, proving no regressions in room boundary discovery, corner stitching, axis scoring, or placement.
3. **Pipeline stage integrity:** No stages (04–14) are merged or skipped; journal entries and stage visual layers remain 100% matched to UI and documentation.
4. **Allocation reduction:** Single-pass `foreach` loops with pre-sized lists (`capacity`) replace intermediate LINQ `Where(...).Select(...).ToList()` chains on hot paths.
5. **Readability:** Methods longer than 80 lines in `LabelBatchLayout.cs`, `RoomLineMerger.cs`, `DimensionPlacement.cs`, and `PlanLineDimensioner.cs` are decomposed into self-explanatory private methods with guard clauses.

---

### Task 1: Primary Constructors, Forwarder Inlining, and Dead Code Cleanup in Core Services

**Files:**

- Modify: `AutoDimensionModule/Services/DimensionPlacement.cs`
- Modify: `AutoDimensionModule/Services/PlanLineDimensioner.cs`
- Modify: `AutoDimensionModule/Core/PlanDimensionCoordinator.cs`
- Modify: `AutoDimensionModule/Services/DimensionCopyCoordinator.cs`
- Modify: `AutoDimensionModule/Services/DimensionCopySourceReader.cs`

**Interfaces:**

- Preserves all public and internal service signatures and entry points.
- Refactors private/internal constructor signatures to primary constructors:
  - `public sealed class PlanDimensionCoordinator(...)`
  - `public sealed class DimensionPlacement(...)`
  - `public sealed class PlanLineDimensioner(...)`
  - `public sealed class DimensionCopyCoordinator(...)`
  - `public sealed class DimensionCopySourceReader(...)`

- [ ] **Step 1: Inspect baseline test run before edits**
      Run: `dotnet test ..\AutoDimensionModule.Tests`
      Expected: PASS (2474 passed).

- [ ] **Step 2: Convert constructors to primary constructors and inline forwarders** - In `PlanDimensionCoordinator.cs`, `DimensionPlacement.cs`, `PlanLineDimensioner.cs`, `DimensionCopyCoordinator.cs`, and `DimensionCopySourceReader.cs`, convert verbose dependency constructors to primary constructors using `_camelCase` parameters:
      `csharp
      public sealed class PlanDimensionCoordinator(
          ILogger<PlanDimensionCoordinator> _logger,
          ...)
      ` - Inline single-call wrapper methods and properties that only forward to an underlying member without logic (per STYLEGUIDE.md "Wrapper methods"). - Remove any unused private fields or methods flagged by Roslyn analyzers.

- [ ] **Step 3: Verify build on Debug.R23 and run tests**
      Run: `dotnet build AutoDimensionModule.csproj -c "Debug.R23"`
      Run: `dotnet test ..\AutoDimensionModule.Tests`
      Expected: Build succeeds with 0 warnings; all 2474 tests pass.

- [ ] **Step 4: Commit changes**
      `bash
    git add AutoDimensionModule/
    git commit -m "refactor(autodim): modernize primary constructors and remove trivial forwarders"
    `

---

### Task 2: Single-Pass Loop Optimization and Collection Pre-allocation in Scoring and Merge Services

**Files:**

- Modify: `AutoDimensionModule/Core/ReferenceLedger.cs`
- Modify: `AutoDimensionModule/Services/RoomLineMerger.cs`
- Modify: `AutoDimensionModule/Services/RoomMergePair.cs`
- Modify: `AutoDimensionModule/Core/PlanSearch.cs`

**Interfaces:**

- Preserves all existing methods and scoring contracts (`MergeAcrossRooms`, `EvaluatePlan`, `ReferenceLedger` methods).

- [ ] **Step 1: Identify multi-pass LINQ chains and unallocated lists**
      Inspect `ReferenceLedger.cs`, `RoomLineMerger.cs`, `RoomMergePair.cs`, and `PlanSearch.cs` for: - `.Where(...).Select(...).ToList()` or `.ToArray()` chains in candidate loops. - `.Count() > 0` calls (replace with `.Count > 0` or `.Any()`). - Repeated `.ToList()` on collections that can be iterated directly.

- [ ] **Step 2: Refactor to single-pass loops with pre-allocated capacity** - In `ReferenceLedger.cs`, replace multi-pass filtering with single-pass `foreach` loops that fill pre-allocated `List<T>(capacity)` based on known candidate count. - In `RoomLineMerger.cs`, streamline candidate pair loops in `MergeAcrossRooms` to evaluate conditions in one pass, pruning non-candidates early via guard clauses. - In `PlanSearch.cs`, replace duplicate `.Where(...).ToArray()` on `moved` candidates with single-pass min-score evaluation.

- [ ] **Step 3: Verify build on Debug.R23 and run tests**
      Run: `dotnet build AutoDimensionModule.csproj -c "Debug.R23"`
      Run: `dotnet test ..\AutoDimensionModule.Tests`
      Expected: 0 warnings, all 2474 tests pass.

- [ ] **Step 4: Commit changes**
      `bash
    git add AutoDimensionModule/
    git commit -m "perf(autodim): optimize candidate loops to single pass with pre-allocated capacity"
    `

---

### Task 3: Decompose Overlong Methods and Untangle Conditionals in `LabelBatchLayout` and `RoomLineMerger`

**Files:**

- Modify: `AutoDimensionModule/Services/TextLayout/LabelBatchLayout.cs`
- Modify: `AutoDimensionModule/Services/RoomLineMerger.cs`

**Interfaces:**

- Preserves `LabelBatchLayout.ArrangeLabels`, `EvaluateCandidates`, and `RoomLineMerger.MergeAcrossRooms`, `BuildFinalCollinearLine`.
- Decomposes methods longer than 80 lines into private helper methods (<50 lines each).

- [ ] **Step 1: Analyze methods exceeding 80 lines**
      In `LabelBatchLayout.cs`: identify `ArrangeLabels` and inner candidate placement loop.
      In `RoomLineMerger.cs`: identify `MergeAcrossRooms` and collinear line construction logic.

- [ ] **Step 2: Decompose `LabelBatchLayout.cs`** - Extract obstacle collision checking and row evaluation into dedicated private methods: - `IsCandidateClear(LabelCandidate candidate, ...)` with early exit guard clauses. - `ApplyCandidatePlacement(ref LabelBatchState state, ...)` - Untangle nested ternaries into explaining variables (`XYZ textPosition = ...;`).

- [ ] **Step 3: Decompose `RoomLineMerger.cs`** - Extract candidate pair scoring and collinear line joining steps into clear helper methods: - `TryBuildCollinearCandidate(MergePairCandidate candidate, out DimLine? merged)` - Replace compound geometric conditionals with explaining variables (`bool hasOpposingShift = ...;`).

- [ ] **Step 4: Verify build on Debug.R23 and run tests**
      Run: `dotnet build AutoDimensionModule.csproj -c "Debug.R23"`
      Run: `dotnet test ..\AutoDimensionModule.Tests`
      Expected: 0 warnings, all 2474 tests pass.

- [ ] **Step 5: Commit changes**
      `bash
    git add AutoDimensionModule/Services/TextLayout/LabelBatchLayout.cs AutoDimensionModule/Services/RoomLineMerger.cs
    git commit -m "refactor(autodim): decompose overlong methods and simplify conditionals in layout and merger"
    `

---

### Task 4: Decompose Overlong Methods and Simplify Logic in `DimensionPlacement`, `PlanLineDimensioner`, and `PlanHostSnapshot`

**Files:**

- Modify: `AutoDimensionModule/Services/DimensionPlacement.cs`
- Modify: `AutoDimensionModule/Services/PlanLineDimensioner.cs`
- Modify: `AutoDimensionModule/Services/PlanHostSnapshot.cs`

**Interfaces:**

- Preserves `DimensionPlacement.PlaceDimensions`, `PlanLineDimensioner.TryCreateDimension`, `PlanHostSnapshot.Capture`.
- Decomposes methods longer than 80 lines into clean, focused helpers (<50 lines each).

- [ ] **Step 1: Analyze methods exceeding 80 lines**
      In `DimensionPlacement.cs`: identify `PlaceDimensions` and chain placement orchestration.
      In `PlanLineDimensioner.cs`: identify `TryCreateDimension` and retry logic for grid / element references.
      In `PlanHostSnapshot.cs`: identify wall and host snapshot capture loops.

- [ ] **Step 2: Decompose `DimensionPlacement.cs`** - Extract chain grouping and coordinate translation into focused private helpers. - Apply guard clauses to eliminate deep nesting in dimension line placement.

- [ ] **Step 3: Decompose `PlanLineDimensioner.cs`** - Extract reference retry logic (`TryCreateDimensionWithElementReferences`) into a self-contained private method. - Extract reference resolution and line dimensioning validation into dedicated methods.

- [ ] **Step 4: Simplify `PlanHostSnapshot.cs`** - Streamline host element filtering and caching using single-pass loops with pre-sized collections.

- [ ] **Step 5: Verify build on Debug.R23 and run tests**
      Run: `dotnet build AutoDimensionModule.csproj -c "Debug.R23"`
      Run: `dotnet test ..\AutoDimensionModule.Tests`
      Expected: 0 warnings, all 2474 tests pass.

- [ ] **Step 6: Commit changes**
      `bash
    git add AutoDimensionModule/Services/DimensionPlacement.cs AutoDimensionModule/Services/PlanLineDimensioner.cs AutoDimensionModule/Services/PlanHostSnapshot.cs
    git commit -m "refactor(autodim): decompose placement, dimensioner, and snapshot methods into clean helpers"
    `

---

### Task 5: Cross-Target Verification, Full Test Suite, and GitNexus Impact Check

**Files:**

- Entire `AutoDimensionModule` project

- [ ] **Step 1: Verify compilation on all target frameworks**
      Run: `dotnet build AutoDimensionModule.csproj -c "Debug.R19"` (net47)
      Expected: 0 errors, 0 warnings.
      Run: `dotnet build AutoDimensionModule.csproj -c "Debug.R23"` (net48)
      Expected: 0 errors, 0 warnings.
      Run: `dotnet build AutoDimensionModule.csproj -c "Debug.R26"` (net8.0-windows)
      Expected: 0 errors, 0 warnings.

- [ ] **Step 2: Run full unit test suite**
      Run: `dotnet test ..\AutoDimensionModule.Tests`
      Expected: 2474 tests passed, 0 failed.

- [ ] **Step 3: Analyze graph changes via GitNexus**
      Run: `node ..\.gitnexus\run.cjs detect-changes --scope all --repo ..`
      Expected: Report of modified symbols and confirmation that no unexpected call graph breakages occurred.

- [ ] **Step 4: Final verification commit / push (if requested)**
      Verify `git status` is clean.
