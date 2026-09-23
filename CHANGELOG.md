# Changelog

All notable changes to this project will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added
- Ribbon **AUTODIM** runs the full plan (H/V dialog, dimensions, hidden snapshots `01`…`12` and `15 DIM Text`). Buttons **01**…**12** toggle those line styles and show the Lines category with them. **14 Dims** shows the Dimensions category and the text-frame rectangles (`15 DIM Text`) when either is hidden, and hides both when both are visible; AUTODIM shows the category before creating dimensions. **Only Dims** hides the Lines category on the view. The former **13 Cull** layer is removed on the next run.
- Comprehensive test coverage for pure planar geometry and vector predicates.
- WiX 4 per-user MSI (`Installer/`): one signed package per Revit year (`Release.Rxx` → `Output/ru-RU/RevitBIMFusion-*-Revit<year>.msi`), side by side.

### Changed
- **08 Nested** runs before **09 Extend**. Coverage is decided on the line before ends move; the half-length cap then uses that merged span. Layers are `08 DIM Nested` and `09 DIM Extend`; the previous `08 DIM Extend` and `09 DIM Nested` are removed on the next run. Ribbon buttons follow the same order.
- **09 Extend:** insulation, brickwork and auxiliary ends with no transverse wall reach the nearest grid axis within 3000 mm (`RoomHoleGridPriorityMm`); with no axis in that range the end grows by 150 mm. A wall beyond half the line length still leaves the end where it is. A room hole with neither a wall nor a grid grows by the same 150 mm; a grid that already crosses the line still holds the nearer end.
- Room ends extend at **09 Extend** after **08 Nested**. **07 Cross** still merges across rooms and drops short lines first. The half-length cap uses the line after Nested. Layers are `07 DIM CrossMerge`, `08 DIM Nested` and `09 DIM Extend`; the previous names are removed on the next run.
- `WallGapMm` is the minimum perpendicular gap at the joints of 1500 mm stations along the line, excluding the two ends. A line shorter than 3000 mm is measured at its midpoint. Extend recomputes the gap whenever either end moves.
- AutoDIM no longer enables wall Room Bounding; room contours are taken from the project as-is.
- AutoDIM logs each `DimLineScore` pair on one DIM.log line (`#12>#34 holes w … mean …`): weight, wall gap, element count, length and the largest room area, then the mean that picks the winner. A missing wall is `gap na` and does not vote.
- AutoDIM room filters: the winner of a pair in 6.2 Holes, 6.3 Shared and 6.4 Extra (two Extras) is picked by `DimLineScore`, which averages normalized differences of weight priority, `WallGapMm`, `BoundaryElementId` count, length and the single largest isoperimetric room area. Weight counts 0.25 per priority step; a missing wall (`WallGapMm = int.MaxValue`) does not vote. A tie (|mean| < 0.02) keeps both lines. 6.1 Nested runs once, before **09 Extend** and before 6.2 Holes; layers are `08 DIM Nested`, `10 DIM Holes`, `11 DIM Shared`. Holes and Nested share `FilterPairMaxPerpMm` (1500 mm); Shared and Nested share `FilterLengthToleranceMm` (300 mm).
- Each DimLine step is its own hidden line style (`03 DIM Finish`…`12 DIM Extra`), with a 50 mm tick along the facing normal. Short finish pieces stay through the local room merge; a line still ≤ 100 mm after that merge is dropped (`DropBelowPreMerge`). Longer segments without ElementId stay Invisible until **07 Cross**.
- Min lengths run at **07 Cross** immediately after the inter-room merge (`MinLengthMmForWeight`), so short collinear pieces from different rooms can join first. The threshold sees the merged line before **08 Nested** and **09 Extend**. Insulation kept always, RoomHole 300 mm, Brickwork 500 mm, Auxiliary 3500 mm; Invisible dropped always. A diagonal (direction not ±X or ±Y) shorter than 500 mm is dropped at any weight; a stricter weight threshold still applies. The Cross snapshot is taken after the cull, so short leftovers are absent from that layer and from Nested onward. `DimLine.Weight` is the highest priority among segments: 1 Insulation, 2 RoomHole, 3 Brickwork, 4 Auxiliary, 5 Invisible.
- AutoDIM folds former `Finish` weight into `Brickwork` (groups «Отделка»/«Фасады»). Unlabeled walls ≤ 50 mm thick resolve as `Insulation`.
- Export **DATA** writes FOP `{RevitFileName}.txt` into `08_DATA` before Markdown (Worker fresh-skip needs both). FOP lives in `DrawingExportModule`; the standalone `ProjectParametersExportModule` project is gone. `DataExportProcessor` owns FOP and Markdown construction.
- Streamlined project documentation across all modules with strict language separation (English root, Russian module guides).
- MSI is per-user and installs to `%APPDATA%\Autodesk\Revit\Addins\<year>\` — the same folder as F5 deploy and uninstall. A leftover `%ProgramData%` `.addin` is removed on install so Revit does not dual-load.

### Removed
- `VerticalReinforcementModule` scaffolding and the ribbon **Wall Reinforcement** button (module was not implemented beyond the shell).
- Ribbon button **Export Project Parameters** — FOP is part of Export DATA.

### Fixed
- Worker DWG fresh-skip now checks every `*.dwg` in `{Base}/02_DWG/{relative}/{RevitFileName}/` instead of a non-existent `{RevitFileName}.dwg`.

---

## [0.4.0-beta] - 2026-09-08

### Added
- **AutoDimensionModule:**
  - Automated exterior building perimeter dimensioning via flood-fill occupancy grid (`GridFloodFill`), 5-layer facade pack traversal, and outer face offset.
  - Automated interior room boundary dimensioning with IFC finish contours, weight resolution (`BoundaryWeight`), collinear gap closing, inward offset, and duplicate culling.
  - Analytical text layout engine (`TextLayoutEngine`, `TextLayoutShortGroups`) using font metrics and multi-tiered first-fit placement without `TextNote` overhead.
  - Native Revit API `Outline` collision detection and safe leader configuration (`DIM_LEADER = 1` + `HasLeader`).
  - Unit tests suite in `AutoDimensionModule.Tests` targeting `net8.0` with 190+ test cases.
- **ProjectParametersExportModule:**
  - Dedicated module for exporting project shared parameters to Revit standard Shared Parameters (FOP) text file.
- **VerticalReinforcementModule (Scaffolding):**
  - Structural foundation and domain models (`WallReinforcementPlan`, rebar schedules) for wall vertical reinforcement.

### Changed
- **DrawingExportModule:**
  - Enforced strict "no partial success" invariant across all formats (PDF, DWG, NWC, IFC, DATA).
  - Isolated temp directories using `%TEMP%/RBF-{GUID}` per export batch.
  - Sheet ordering synchronized with Revit Project Browser using natural alphanumeric sort (`SheetBrowserSorter`).
- **WorkerBridge:**
  - Refined clean log discarding policy (`LogManager.ShutdownAndDiscardIfClean`): per-task logs are pruned if no warnings or errors were logged.
  - Hardened kill semantics and fail-fast checks (`AbortOnIncompleteDeploy`) during startup.

---

## [0.3.0] - 2026-08-15

### Added
- **Parallel PDF Printing:**
  - Virtual printer pool management with system-wide mutexes (`Global\VirtualPrinter{Name}`).
  - Automated cloning and port binding scripts for `PDF24` in `Docs/PDF24-Scripts/`.
  - Multiple format grouping (A0–A4 GOST/ISO + extended formats) and paper size management.
- **Multi-Format Export:**
  - DWG export with sheet-batch file management.
  - NWC export with dedicated 3D view lifecycle management.
  - IFC2x3 export in background transaction.
  - DATA export generating structured Markdown summaries of sheets and model categories.

---

## [0.2.0] - 2026-07-20

### Added
- **WorkerBridge Subsystem:**
  - Headless execution engine invoked via `REVITBIMFUSION_TASK_FILE` environment variable.
  - One-shot `Idling` to `ExternalEvent` transition for UI-thread view activation during batch exports.
  - XML task contract (`TaskFile.schema.xsd` / `ResultFile.schema.xsd`) for orchestrator integration.
  - Automatic error formatting and structured error mapping (`ResultFileMapper`).

---

## [0.1.0] - 2026-06-01

### Added
- **Core Add-In Infrastructure:**
  - Initial solution scaffolding targeting Revit 2019 (`net47`), Revit 2023–2024 (`net48`), and Revit 2025–2026 (`net8.0-windows`).
  - PolySharp integration for unified C# 12+ syntax across all target frameworks.
  - Custom `AssemblyResolver` ensuring dependency loading prior to logging and UI startup.
  - Revit ribbon panel builder (`RibbonPanelBuilder`) with dynamic command resolution.
  - Synchronous structured file logger (`AppLogger`, `LogManager`).
