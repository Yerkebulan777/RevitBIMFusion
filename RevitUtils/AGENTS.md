# RevitUtils — AI Agent Guide

> [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md)

Stateless Revit API helpers. **Do not delete files** in `Commands/`, `Helpers/`, `Failures/`, `Models/` — stable layer for R2019–R2026.

**Before new code:** check [Nice3point.RevitExtensions](https://github.com/Nice3point/RevitExtensions) (`FindParameter`, `CollectElements`, `ToMillimeters`, …). Modules call RevitUtils, not raw Revit patterns.

Wrapper methods: only per [`CODESTYLEGUIDE.md → Wrapper methods`](../CODESTYLEGUIDE.md#wrapper-methods), mark `// WHY:`.

## Commands

| File | Purpose |
|------|---------|
| `RevitApplicationCommand<THandler>` | Dispatched command base (no active doc required) |
| `IApplicationCommandHandler` | `Execute(ExternalCommandData, out message)` |

Legacy `RevitCommand`/`CommandContext` removed.

## Helpers (by area)

| Area | Classes |
|------|---------|
| Geometry | `GeometryHelper`, `SolidHelper`, `VectorHelper` |
| Params | `ParameterHelper` |
| Views/Sheets | `ViewHelper`, `SheetPrintHelper`, `SheetModelHelper`, `ScheduleHelper`, `TitleBlockHelper`, `SheetSortingService` |
| Families | `FamilyHelper`, `FamilyLoadOptions`, `ElementTypeHelper` |
| Other | `CategoryHelper`, `LevelHelper`, `GroupHelper`, `LinkHelper`, `RevitWorksetHelper`, `TransactionHelper`, `CommandExecutionHelper`, `RevitFileHelper`, `FilePathHelper`, `UnitManager` |
| Failures/Dialogs | `WarningSwallower`, `FailureService`, `RevitDialogMonitor`, `RevitDialogHandler` (legacy) |
| Hosting | `AssemblyResolver` — **before** `AppServices.Initialize()` |

### PDF print pipeline

`SheetPrintHelper.TryPrintSheetToFile` → refresh viewport views → regenerate → activate sheet → `TitleBlockHelper.PrepareSheetLayout` (hide outside title block, debug bounds; **no CropBox change**) → print.

`ViewHelper.LogSheetViewportDiagnostics` — debug empty PDF pages.

### Dialogs

`RevitDialogMonitor`: 5 s visible, then safe auto-click. Reference: [RevitBatchProcessor scripts](https://github.com/bvn-architecture/RevitBatchProcessor/tree/master/BatchRvtUtil/Scripts). Ambiguous → leave open.

`LinkHelper.CheckAndRemoveUnloadedLinks` — called by `TaskExecutor` after doc open.
