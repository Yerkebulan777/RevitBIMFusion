# RevitBIMFusion Documentation Update and Optimization Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Update and optimize all technical documentation in `Docs/`, all module `AGENTS.md` files, and root guides to 100% reflect the current C# 14 codebase, eliminating factual errors, stale thresholds, stage numbering typos, and redundant text per `STYLEGUIDE.md` (_clear → simple → efficient_).

**Architecture:** Systematic in-place documentation refactoring across three logical layers (AutoDIM algorithm suite, system architecture/contracts/glossary, and agent guides), preserving all markdown file paths and cross-links while enforcing a single source of truth based on C# code (`DimensionThresholds.cs`, `DimensionSettingsCatalog.cs`, pipeline stages, and scoring services).

**Tech Stack:** Markdown (GitHub Flavored Markdown), Git, PowerShell, GitNexus CLI (`run.cjs`).

**Spec:** [`2026-11-11-docs-update-and-optimization-design.md`](file:///c:/Users/y.zhumabayev/Documents/GitHub/RevitBIMFusion/Docs/superpowers/specs/2026-11-11-docs-update-and-optimization-design.md)

## Global Constraints

- No C# source code or unit test changes (documentation only).
- Keep all existing `.md` filenames unchanged (zero broken relative hyperlinks across the repository).
- Do not modify immutable architectural decision records (`Docs/adr/*`).
- Tone and style: dense, clear, technical Russian following `STYLEGUIDE.md` (_clear → simple → efficient_).
- Default threshold values and stage numbers must match C# code verbatim (`MergeLineMinScore = 0`, `MergePairMinScore = 0`, stages 01–15).

## Review Focus

1. **Threshold value consistency:** `MergeLineMinScore` and `MergePairMinScore` must be documented as `0` (default) across all documents (`AutoDimension-Model.md`, `AutoDimension-Merging.md`, `AutoDimension-Proposals.md`), eliminating remnants of 1,5 or 3.
2. **Stage numbering accuracy:** Insulation cleaning and chords merging are strictly stage 09 (`SmallRoom`), not stage 10 (`DuplicateLineFilter`).
3. **Stage 10 wall distance check:** Document `CanAdoptTransferredFaces` condition (transferred unique face wall distance $\le 1500$ mm to winner axis) accurately in `AutoDimension-Rooms.md`.
4. **Scoring depth direction:** Document that `ScoreGapMm`, `Proportion`, and `Crowding` are measured along `ShiftNormal` (and averaged with 10 000 mm penalty for open sides only when `NoShift`), with columns included in score gap probes.
5. **Hyperlink and cross-reference integrity:** All relative links (`[Rooms](AutoDimension-Rooms.md#...)`, `[Architecture](Docs/Architecture.md)`, etc.) remain valid.

---

### Task 1: AutoDIM Model and Merging Synchronization

**Files:**

- Modify: `Docs/AutoDimension-Model.md`
- Modify: `Docs/AutoDimension-Merging.md`

**Interfaces:**

- Source of truth: `AutoDimensionModule/Core/DimensionThresholds.cs`, `AutoDimensionModule/Core/DimensionSettingsCatalog.cs`, `AutoDimensionModule/Services/DimLineContext.cs`, `AutoDimensionModule/Services/DimLineCrowding.cs`, `AutoDimensionModule/Services/PlanWallAxes.cs`.

- [ ] **Step 1: Update threshold defaults in `AutoDimension-Model.md` and `AutoDimension-Merging.md`**
      In `Docs/AutoDimension-Model.md`: - Change `MergePairMinScore` default from `1,5` to `0`. - Change `MergeLineMinScore` default from `1,5` to `0`.
      In `Docs/AutoDimension-Merging.md`: - Change `MergePairMinScore (3)` to `MergePairMinScore (0)` and `MergeLineMinScore (3)` to `MergeLineMinScore (0)`.

- [ ] **Step 2: Update `ScoreGapMm`, `Proportion`, and `Crowding` formulas in `AutoDimension-Model.md`**
      Document: - `ScoreGapMm` and `Proportion` share depth measurement (`PlanWallAxes.MeasureScoreGapMm`), measured along `ShiftNormal`. For `NoShift`, mean of both sides with open side counting as 10 000 mm. Columns included in probes. - `Crowding` samples mean-depth probes on the shift side (or averages both for `NoShift`), averaging $2\cdot\text{open} - 1$ across probes. - Remove any stale mention of separate worst label centre calculation in crowding.

- [ ] **Step 3: Fix stage numbering typos in `AutoDimension-Model.md` and `AutoDimension-Merging.md`**
      In `AutoDimension-Model.md`: - Replace "Очистка Insulation на 10" with "Очистка Insulation на 09" (lines 87, 94). - Replace "склейки 08 и торцов 10" with "склейки 08 и торцов 09" (line 92).
      In `AutoDimension-Merging.md`: - Replace "в торцах 10 сдвиг разрешён" with "в торцах 09 сдвиг разрешён" (line 48).

- [ ] **Step 4: Update merge axis candidate set in `AutoDimension-Merging.md`**
      Document that candidate axes on stage 12 are strictly the parents' axes and the midpoint between them; `Proportion` ($\varphi:1$) acts purely as a score coefficient, not as a 4th generated axis position.

- [ ] **Step 5: Verify changes with git diff**
      Run: `git diff -- ..\Docs\AutoDimension-Model.md ..\Docs\AutoDimension-Merging.md`
      Expected: Exact edits reflected, no unintended modifications.

- [ ] **Step 6: Commit changes**
      `bash
    git add Docs/AutoDimension-Model.md Docs/AutoDimension-Merging.md
    git commit -m "docs(autodim): synchronize scoring, thresholds, and stage 09/12 merge rules"
    `

---

### Task 2: AutoDIM Rooms and Planning Synchronization

**Files:**

- Modify: `Docs/AutoDimension-Rooms.md`
- Modify: `Docs/AutoDimension-Planning.md`

**Interfaces:**

- Source of truth: `AutoDimensionModule/Core/DuplicateLineFilter.cs`, `AutoDimensionModule/Services/RoomMergePair.cs`, `AutoDimensionModule/Services/DimensionPlan.cs`.

- [ ] **Step 1: Document stage 10 duplicate line filter wall distance check in `AutoDimension-Rooms.md`**
      Under Section `10. Отбор дублей линий`: - Document `CanAdoptTransferredFaces`: when adopting unique faces from loser to winner, verify that the transverse distance from the winner's axis to the wall center of each transferred face does not exceed `DimensionThresholds.OwnWallMaxMm` (1500 мм). If exceeded, line removal is rejected and both lines survive. - Document that lines sharing all faces without transferring unique faces continue to be deduplicated regardless of distance.

- [ ] **Step 2: Fix stage 09 / 10 references and stage 12 axis candidates in `AutoDimension-Rooms.md`** - Ensure stage 09 explicitly owns small room pairs, chords merge (`FinishCollinearMergeMm`), and insulation cleanup. - Ensure stage 12 axis candidates are listed as parent axes and midpoint. - Compress duplicate lifecycle narrative where it repeats `AutoDimension-Model.md`.

- [ ] **Step 3: Update and optimize `AutoDimension-Planning.md` (Stage 14)** - Document candidate shift increments (250 mm up to 1000 mm). - Document heuristic probe prunings and trial removal of interfering references (Grid, Auxiliary, Invisible). - Tighten and compress verbose paragraphs into concise bullet lists.

- [ ] **Step 4: Verify changes with git diff**
      Run: `git diff -- ..\Docs\AutoDimension-Rooms.md ..\Docs\AutoDimension-Planning.md`
      Expected: Clear, compact text with correct stage 10 and stage 14 rules.

- [ ] **Step 5: Commit changes**
      `bash
    git add Docs/AutoDimension-Rooms.md Docs/AutoDimension-Planning.md
    git commit -m "docs(autodim): document duplicate line wall distance and streamline room pipeline"
    `

---

### Task 3: AutoDIM Overview, Proposals, Improvement, Perimeter, TextLayout

**Files:**

- Modify: `Docs/AutoDimension.md`
- Modify: `Docs/AutoDimension-Proposals.md`
- Modify: `Docs/AutoDimension-Improvement.md`
- Modify: `Docs/AutoDimension-Perimeter.md`
- Modify: `Docs/AutoDimension-TextLayout.md`

**Interfaces:**

- Source of truth: `AutoDimensionModule/Core/DimensionSettingsCatalog.cs`, `AutoDimensionModule/Services/TextLayout/LabelBatchLayout.cs`, `AutoDimensionModule/Services/DimensionPlacement.cs`.

- [ ] **Step 1: Update `Docs/AutoDimension.md`** - Verify table of stages 01–15 and layers. - Ensure Settings documentation accurately reflects default thresholds (`MergeLineMinScore = 0`, `MergePairMinScore = 0`). - Verify description of execution groups (Perimeter 01–03, Rooms 04–09, Plan 10–14, Dimensions 15).

- [ ] **Step 2: Update `Docs/AutoDimension-Proposals.md` and `Docs/AutoDimension-Improvement.md`** - In `AutoDimension-Proposals.md`: update status of completed items; correct stale threshold text ("умолчания 3 / 3" -> "умолчания 0 / 0"). - In `AutoDimension-Improvement.md`: mark completed items, compress historical hypotheses, update status table.

- [ ] **Step 3: Synchronize `AutoDimension-Perimeter.md` and `AutoDimension-TextLayout.md`** - In `AutoDimension-TextLayout.md`: verify references to decomposed helpers in `LabelBatchLayout` and `DimensionTextLayoutSession`. - In `AutoDimension-Perimeter.md`: confirm facade packing and contour offset entry points.

- [ ] **Step 4: Verify changes with git diff**
      Run: `git diff -- ..\Docs\AutoDimension.md ..\Docs\AutoDimension-Proposals.md ..\Docs\AutoDimension-Improvement.md ..\Docs\AutoDimension-Perimeter.md ..\Docs\AutoDimension-TextLayout.md`
      Expected: Accurate and streamlined documentation.

- [ ] **Step 5: Commit changes**
      `bash
    git add Docs/AutoDimension.md Docs/AutoDimension-Proposals.md Docs/AutoDimension-Improvement.md Docs/AutoDimension-Perimeter.md Docs/AutoDimension-TextLayout.md
    git commit -m "docs(autodim): update overview, proposals, improvement, and text layout docs"
    `

---

### Task 4: Architecture, Contracts, Export, ElementInfo, and Glossary

**Files:**

- Modify: `Docs/Architecture.md`
- Modify: `Docs/BimPluginContract.md`
- Modify: `Docs/Export.md`
- Modify: `Docs/ElementInfo.md`
- Modify: `GLOSSARY.md`

**Interfaces:**

- Source of truth: `RevitBIMFusion/AppServices.cs`, `WorkerBridge/Services/WorkerCommandHandler.cs`, `DrawingExportModule`, `ElementInfoModule`.

- [ ] **Step 1: Update `Docs/Architecture.md`** - Reflect primary constructors, single-pass loop patterns, and method decomposition (>80 lines) in internal AutoDIM modules. - Verify composition root description (`AppServices.Initialize()`, commands, resolve scope). - Ensure accurate helper class descriptions (`LabelBatchLayout`, `DimensionPlacement`, `PlanLineDimensioner`, `ReferenceLedger`).

- [ ] **Step 2: Verify and optimize `Docs/BimPluginContract.md`, `Docs/Export.md`, `Docs/ElementInfo.md`** - Verify command line args, TaskFile/ResultFile schema, exit codes. - Ensure concise descriptions without stale references.

- [ ] **Step 3: Update `GLOSSARY.md`** - Ensure terms like `ShiftNormal`, `CanAdoptTransferredFaces`, `LedgerPiece`, `TraceId`, `ScoreGapMm` match current usage.

- [ ] **Step 4: Verify changes with git diff**
      Run: `git diff -- ..\Docs\Architecture.md ..\Docs\BimPluginContract.md ..\Docs\Export.md ..\Docs\ElementInfo.md ..\GLOSSARY.md`
      Expected: Clear, coherent architecture, contract, and glossary entries.

- [ ] **Step 5: Commit changes**
      `bash
    git add Docs/Architecture.md Docs/BimPluginContract.md Docs/Export.md Docs/ElementInfo.md GLOSSARY.md
    git commit -m "docs(infra): synchronize architecture, contracts, export, and glossary"
    `

---

### Task 5: Root and Module `AGENTS.md` Guides

**Files:**

- Modify: `AGENTS.md` (root)
- Modify: `AutoDimensionModule/AGENTS.md`
- Modify: `CommonUtils/AGENTS.md`
- Modify: `GeometryUtils/AGENTS.md`
- Modify: `RevitUtils/AGENTS.md`
- Modify: `DrawingExportModule/AGENTS.md`
- Modify: `WorkerBridge/AGENTS.md`
- Modify: `ElementInfoModule/AGENTS.md`
- Modify: `Installer/AGENTS.md`
- Modify: `RevitBIMFusion/AGENTS.md`

**Interfaces:**

- Project structure, build targets (`Debug.R19`, `Debug.R23`, `Debug.R26`), entry points.

- [ ] **Step 1: Update root `AGENTS.md`** - Verify build matrix table, target frameworks, SDK 10 requirements, GitNexus instructions, and log paths.

- [ ] **Step 2: Update `AutoDimensionModule/AGENTS.md`** - Update entry points table to include primary constructors and extracted helpers (`RoomLineMerger.SelectCrossChainWinners`, `DimensionPlacementGridStats`, `BatchArrangementContext`). - Confirm log locations, grid reference retry, and stage rules.

- [ ] **Step 3: Audit and synchronize all other module `AGENTS.md` files** - Review `CommonUtils/AGENTS.md`, `GeometryUtils/AGENTS.md`, `RevitUtils/AGENTS.md`, `DrawingExportModule/AGENTS.md`, `WorkerBridge/AGENTS.md`, `ElementInfoModule/AGENTS.md`, `Installer/AGENTS.md`, `RevitBIMFusion/AGENTS.md`. - Fix any outdated class references or broken document links.

- [ ] **Step 4: Verify changes with git diff**
      Run: `git diff -- ..\AGENTS.md ..\AutoDimensionModule\AGENTS.md ..\CommonUtils\AGENTS.md ..\GeometryUtils\AGENTS.md ..\RevitUtils\AGENTS.md ..\DrawingExportModule\AGENTS.md ..\WorkerBridge\AGENTS.md ..\ElementInfoModule\AGENTS.md ..\Installer\AGENTS.md ..\RevitBIMFusion\AGENTS.md`
      Expected: All AGENTS.md files crisp, accurate, and aligned.

- [ ] **Step 5: Commit changes**
      `bash
    git add AGENTS.md */AGENTS.md
    git commit -m "docs(agents): synchronize root and modular agent guidelines"
    `

---

### Task 6: Global Consistency, Link Integrity, and GitNexus Verification

**Files:**

- Entire repository documentation

- [ ] **Step 1: Verify markdown link targets and headers**
      Run a PowerShell script to scan all `.md` files in `Docs/` and `AGENTS.md` for broken relative links.
      Expected: 0 broken relative markdown links.

- [ ] **Step 2: Verify tests still pass**
      Run: `dotnet test ..\AutoDimensionModule.Tests`
      Expected: All 2474 tests pass.

- [ ] **Step 3: Run GitNexus graph change detection**
      Run: `node ..\.gitnexus\run.cjs detect-changes --scope all --repo ..`
      Expected: Clean graph report confirming no code regressions.

- [ ] **Step 4: Check git status**
      Run: `git status`
      Expected: Working directory clean.
