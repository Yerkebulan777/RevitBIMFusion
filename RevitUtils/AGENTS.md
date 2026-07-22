# RevitUtils — AI Agent Guide

> [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md)

Stateless Revit API helpers — **стабилизационный слой для Revit 2019–2026**.

## Do Not Delete — Files or Methods

**RevitUtils — frozen zone.** Даже если grep не находит вызовов, код здесь остаётся на месте: он может понадобиться другим проектам, старым веткам или будущим фичам.

| Запрещено | Разрешено |
|-----------|-----------|
| Удалять файлы в `Commands/`, `Helpers/`, `Failures/`, `Models/`, `Hosting/` | Редактировать тела методов (fix, refactor, null-checks, logging) |
| Удалять методы (public, internal, private) — «мёртвые» тоже | Добавлять новые методы и `#if REVIT20xx`-ветки |
| Переименовывать классы/методы без `[Obsolete]` + forwarding shim | Помечать `[Obsolete]` + shim при необходимости обратной совместимости |

> Ponytail-audit / «bloat review»: находки в `RevitUtils/` **не применять** (не удалять файлы и методы). Чистить можно другие модули; здесь — только правки существующего кода.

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

`SheetPrintHelper.TryPrintSheetToFile` → … → `TitleBlockHelper.PrepareSheetLayout` (green print frame 1 mm inset) → `ViewHelper.ZoomSheetSize` (custom fit-to-frame) → `PrintRange.Visible` + `ZoomType.Zoom` 100% → `PrintManager.Apply()` → print.

`ViewHelper.ZoomSheetSize` — `ZoomAndCenterRectangle` по print frame; заменяет Revit `FitToPage` (без лишних отступов). Без title block — native `UIView.ZoomSheetSize`.

`TitleBlockHelper.PrepareSheetLayout` — одна транзакция на лист; возвращает `CropResult` (имя историческое, crop не выполняется). Без штампа или bbox — успех без изменений.

`TitleBlockHelper.TryGetPrintFrameBoundingBox` — bbox title block с отступом 1 mm; зелёная рамка в `PrepareSheetLayout`.

`ViewHelper.LogSheetViewportDiagnostics` — debug empty PDF pages.

### Dialogs

`RevitDialogMonitor`: 5 s visible, then safe auto-click. Reference: [RevitBatchProcessor scripts](https://github.com/bvn-architecture/RevitBatchProcessor/tree/master/BatchRvtUtil/Scripts). Ambiguous → leave open.

`LinkHelper.CheckAndRemoveUnloadedLinks` — called by `TaskExecutor` after doc open.
