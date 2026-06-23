# ExportModule — AI Agent Guide

> Code conventions and priorities: [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md).

Exports the active Revit document to **PDF** through a virtual printer and iTextSharp merge with bookmarks, **DWG** as per-sheet files, and **NWC** through Navisworks export from a 3D view.

> **When using the Revit API inside this Tier 3 module:** do not hand-write `new FilteredElementCollector(...)`, `new Transaction(...)`, `LookupParameter`, or `UnitUtils.*` patterns. Use helpers from `RevitUtils.Helpers.*` (Tier 2). If the helper does not exist, add it to `RevitUtils` instead of duplicating the pattern. Full layering rule: [CONTRIBUTING.md -> Dependency Layers](../CONTRIBUTING.md#2-solid-and-architecture).

## Open Recommendations (Not Implemented)

| Doc | Topic |
|-----|-------|
| [`Docs/ExportDirectoryDuplication.md`](../Docs/ExportDirectoryDuplication.md) | `GetExportDirectory` duplicated/inconsistent across the three processors |
| [`Docs/RetryPattern.md`](../Docs/RetryPattern.md) | `FileValidator.VerifyFileWithRetry` uses fixed-delay `Thread.Sleep`; proposal is exponential backoff |

## Structure

```
ExportModule/
├── Services/                              # Shared operational logic
│   ├── ErrorCollector.cs                  # Error accumulation
│   ├── SheetExportService.cs              # Sheet iteration with error handling
│   ├── FileValidator.cs                   # File-created verification with bounded retry
│   ├── PdfMerger.cs                       # PDF merge through iTextSharp + bookmarks
│   └── ExportResultBuilder.cs             # ExportResult factory from batch/single-file results
├── Core/
│   ├── IExportProcessor.cs                # Processor contract + ExportType enum
│   ├── ExportRequest.cs                   # Input DTO, immutable
│   ├── ExportResult.cs                    # Output DTO, immutable factories
│   ├── ExportCoordinator.cs               # Processor dictionary + OpenFolder behavior
│   └── SheetLoader.cs                     # Central sheet loading for PDF/DWG
├── Infrastructure/
│   ├── SheetFormatGroup.cs                # Group of sheets with the same physical format
│   ├── SheetFormatGrouper.cs              # Sheet grouping by physical format/orientation (ISO or Custom WxH)
│   ├── PrintSettingsManager.cs            # Per-group InSession PrintSetting setup (quality/format/color) + driver selection
│   ├── PaperSizeManager.cs                # Custom paper size find/create through WinSpool
│   ├── VirtualPrinterQueue.cs             # Interprocess virtual-printer queue
│   ├── Printers/
│   │   ├── VirtualPrinterBase.cs
│   │   ├── Pdf24VirtualPrinter.cs
│   │   └── PdfCreatorVirtualPrinter.cs
│   └── Native/
│       └── PrinterApiWrapper.cs           # P/Invoke winspool.drv
└── Processors/
    ├── SheetProcessorBase.cs              # Template Method base for PDF/DWG
    ├── PrinterPdfProcessor.cs             # Virtual-printer PDF + iTextSharp merge
    ├── DwgExportProcessor.cs              # DWG per sheet
    └── NwcExportProcessor.cs              # NavisworksExportOptions on a 3D view
```

## Service Layer

Shared operational logic used by several processors. Orchestration stays in processors; mechanics live in services.

| Service | Purpose | Consumers |
|---------|---------|-----------|
| `ErrorCollector` | Replaces ad-hoc `StringBuilder` error accumulation. Provides `HasErrors` and `ToStringWithSummary()`. | `SheetExportService` |
| `SheetExportService` | `ExportSheets(sheets, exportSheet, stopOnFirstError)` centralizes per-sheet loop, try/catch, error accumulation, and `stopOnFirstError`. | `DwgExportProcessor`, `PrinterPdfProcessor` |
| `FileValidator` | `VerifyFileWithRetry(filePath, logger, retries, delayMs)` waits for printer-created files. | `PrinterPdfProcessor` |
| `PdfMerger` | `Combine(items, outputPath, addBookmarks)` merges PDFs through iTextSharp and creates bookmarks. | `PrinterPdfProcessor` |
| `ExportResultBuilder` | Factory for `ExportResult` from single-file or batch results. | `PrinterPdfProcessor`, `DwgExportProcessor`, `NwcExportProcessor` |

> Directory creation lives in `CommonUtils.FileSystem.PathHelper.EnsureCreated` — no module-local `DirectoryService`; processors call the static utility directly.

## Infrastructure Layer

Per-group print setup and custom-paper support. Kept separate from Services so shared operational logic does not mix with Revit/printer-specific implementation.

| Class | Purpose | Consumers |
|-------|---------|-----------|
| `SheetFormatGroup` | DTO: format name, min/max side in mm, orientation, sheets | `SheetFormatGrouper`, `PaperSizeManager`, `PrinterPdfProcessor` |
| `SheetFormatGrouper` | Groups sheets by physical format (ISO A0-A4 or `Custom W x H`) and orientation. Domain logic — no Win32/registry. | `PrinterPdfProcessor` |
| `PrintSettingsManager` | Sets `PrintSetup.InSession` for paper size, orientation, color depth, hidden line options; `EnsureSelected(printManager, printerName)` selects the active `PrintManager` driver. | `PrinterPdfProcessor` |
| `VirtualPrinterQueue` | `TryAcquire(timeout)` waits for an installed free printer and locks a named mutex; `Dispose()` releases it | `PrinterPdfProcessor` |
| `VirtualPrinterBase` | Base printer abstraction: `PrinterName`, `IsInstalled()`, `Initialize(outputDir)`, `Restore()`; protected `OpenKeyOrThrow`/`TryOpenKeyForRestore` registry helpers shared by subclasses | `VirtualPrinterQueue` |
| `Pdf24VirtualPrinter` | Headless PDF24 registry initialization | `VirtualPrinterQueue` |
| `PdfCreatorVirtualPrinter` | Headless PDFCreator registry initialization | `VirtualPrinterQueue` |
| `PaperSizeManager` | Finds/creates custom paper sizes through WinSpool for an already-grouped `SheetFormatGroup`. Pure Win32 mechanic — no grouping logic. | `PrinterPdfProcessor` |
| `PrinterApiWrapper` | P/Invoke wrapper for `OpenPrinter`, `ClosePrinter`, `AddForm`, `DeleteForm` (winspool.drv). Error codes read via `Marshal.GetLastWin32Error()` after each call. | `PaperSizeManager` |

## Worker Flow

The legacy `ExportSingleHandler` and per-format `*Handler` classes were removed when the
PDF/DWG/NWC ribbon buttons were deleted. The processors are still reachable, but only
through the WorkerBridge:

```
Ribbon: WorkerCommand
  └─ RevitCommand<WorkerCommandHandler>          # ToolkitResolveScope + HandlerRegistry.Resolve<T>(), no DI container
       └─ WorkerCommandHandler.Execute(context, out message)
            ├─ TaskFilePathResolver.Resolve()  → CLI args, or OpenFileDialog
            ├─ TaskFileParser.Parse()         → TaskFile
            ├─ IBimTaskExecutor.Execute(app)  → BimTaskExecutor (only implementation)
            │    └─ ExportCoordinator.Export(uidoc, ExportType.Xxx, request)
            │         ├─ IExportProcessor.CanExport()
            │         ├─ IExportProcessor.Execute(uidoc, request) -> ExportResult
            │         └─ ExplorerService.OpenFolder() on success when enabled
            ├─ ResultMapper.ToRevitResult()   → (Result, message)
            └─ ResultFileWriter.WriteSafe()   → atomic result file
```

Full step-by-step trace including error handling and ResultFile edge cases: [`Docs/CommandExecutionAlgorithm.md`](../Docs/CommandExecutionAlgorithm.md).

The processors themselves are unchanged. Each format (PDF/DWG/NWC) is reachable when the
Worker drives it with the matching `CommandText` in the task file.

## PrinterPdfProcessor Flow

```
PrinterPdfProcessor.ExportCore(doc, sheets, exportDir, request)
  ├─ CanExport(uidoc): at least one supported virtual printer is installed
  ├─ VirtualPrinterQueue.TryAcquire(5 min)
  ├─ SetupPrintManager(doc, printer, tempDir)
  │    ├─ PrintSettingsManager.EnsureSelected(printManager, printerName)  ← must be first;
  │    │    SelectNewPrintDriver resets InSession — any settings applied before this call are lost
  │    └─ printManager.PrintToFile = true, printer.Initialize(tempDir)
  ├─ PrintSettingsManager.SetColorMode(doc, isColorEnabled) — once for the whole export
  │    (after EnsureSelected so InSession is not reset afterwards)
  ├─ SheetFormatGrouper.Group(sheets, logger)
  ├─ for each SheetFormatGroup:
  │    ├─ PaperSizeManager.GetOrCreatePaperSize(...)
  │    ├─ PrintSettingsManager.SetupPrintSetting(...)  ← writes QualityDefaults + PaperSize + Orientation; does NOT touch ColorDepth
  │    └─ SheetExportService.ExportSheets(group.Sheets, TryPrintSheet, request.StopOnFirstError)
  ├─ finally: printer.ResetToDefaults(), release printer mutex
  └─ FinalizeExport:
       ├─ sort printed sheets by browser order
       ├─ PdfMerger.Combine(...)
       ├─ cleanup temp files
       └─ return ExportResult
```

## PDF Printer Support

PDF export uses a virtual printer through native Revit `doc.PrintManager.SubmitPrint(viewSheet)`. The printer is selected dynamically from installed supported printers.

| Option | Status | Reason |
|--------|--------|--------|
| PDF24 | Supported | Headless through `SOFTWARE\PDF24\Services\PDF`; native Revit API |
| PDFCreator | Supported | Headless through `SOFTWARE\pdfforge\PDFCreator\...`; SkipPrintDialog |
| Microsoft Print to PDF | Not used | No app-level autosave profile; Revit `PrintToFileName` alone is not enough for reliable unattended export |
| BullZip | Not used | COM/.NET and licensing constraints |
| Revit internal PDF export | Not used | R22+ only and unsafe with parallel Revit processes |

`VirtualPrinterQueue.TryAcquire(timeout)` waits for a free printer using `WaitHandle.WaitAny(mutexes, timeout)`. Named mutexes (`Global\VirtualPrinter_{PrinterName}`) ensure two Revit processes do not use the same printer at the same time. `AbandonedMutexException` from a crashed process is handled gracefully.

### OS / Driver Notes (verified 2026-06-17)

- Windows 10/11 still expose custom paper forms through the Win32 Print Spooler form API (`AddForm`, `DeleteForm`, `EnumForms`) and `FORM_INFO_1`. `FORM_INFO_1.Size` / `ImageableArea` use 0.001 mm units, matching the module's internal micrometer conversion.
- Creating printer forms can require printer administration rights depending on driver policy. Failure is logged and returned as an export error for the affected format group.
- PDF24 Creator v10+ stores user settings under `HKCU\SOFTWARE\PDF24`; current code writes the PDF service profile under `HKCU\SOFTWARE\PDF24\Services\PDF` for autosave.
- PDFCreator supports automatic mode only when filename and target directory are predefined and the printer/profile is configured for autosave. Current code writes those settings to the default conversion profile before export.

## Per-Group Printing and Custom Sizes

`PrinterPdfProcessor` groups sheets by physical size and orientation, then applies the correct `PrintSetting` per group. This prevents A0/A4 or portrait/landscape sheets from being printed with one shared format. Color mode is **not** a grouping key: `SheetModelHelper` resolves section color per sheet through `CommonUtils.Helpers.SectionColorResolver`; `SheetProcessorBase` then sets one export-level `ExportRequest.IsColorEnabled` value. If any exported sheet belongs to a color section (AR/AS/APT or MEP), the whole PDF export prints in color; pure KJ/KR/KG exports print black-line. Revit printer color mode is still applied once via `PrintSettingsManager.SetColorMode` before the group loop, not re-applied per group.

1. `SetupPrintManager` selects the virtual printer driver via `PrintSettingsManager.EnsureSelected`. **Must run before any InSession writes** — `SelectNewPrintDriver` resets the InSession `PrintSetting` in Revit; any `ColorDepth` or other setting applied before driver selection is silently discarded.
2. `PrintSettingsManager.SetColorMode(doc, isColorEnabled)` sets `ColorDepth` on the InSession `PrintSetting` once for the whole export (after driver selection).
3. `SheetFormatGrouper.Group(sheets, logger)` normalizes min/max sides to whole millimeters, maps sheets to ISO A0-A4 or `Custom W x H`, and splits groups by orientation. Pure domain logic, no Win32/registry.
4. `PaperSizeManager.GetOrCreatePaperSize` finds a matching driver paper size or creates one through WinSpool `AddForm` under a named mutex.
5. `PrintSettingsManager.SetupPrintSetting` modifies `printManager.PrintSetup.InSession` for `PaperSize`, `PageOrientation`, and quality defaults. No transaction is required because InSession is transient. Does **not** touch `ColorDepth` — the value from step 2 is preserved across all groups.
6. `SheetExportService.ExportSheets` prints every sheet in the group. The next group overwrites `PaperSize`/`PageOrientation` on InSession but leaves `ColorDepth` untouched.

The printer name is not configured. It is selected dynamically through `VirtualPrinterQueue` and applied through `PrintSettingsManager.EnsureSelected`. The `5 mm` sheet size tolerance exists as a separate constant in both `SheetFormatGrouper` (ISO matching) and `PaperSizeManager` (driver paper-size lookup) — same value, kept independent so the two classes don't need to share state.

## Print Settings Rationale

`PrintSettingsManager.QualityDefaults` defines a fixed set of Revit `PrintParameters` values applied to every export group. The table below explains **why** each value is set to what it is, so reviewers can verify correctness against the Revit API and change values intentionally.

### `PrintParameters` fields

| Field | Value | Why |
|-------|-------|-----|
| `ZoomType` | `ZoomType.Zoom` | Required when `Zoom` is set explicitly. Using `FitToPage` would scale sheets unpredictably on custom paper sizes. |
| `Zoom` | `100` | Full scale (1:1). Revit API: `Zoom` is only read when `ZoomType == Zoom`. |
| `PaperPlacement` | `PaperPlacementType.Margins` | Places the sheet origin at the printer margin boundary. Combined with `MarginType.PrinterLimit`, the sheet is printed flush to the printable area — correct for BIM sheets where the sheet size matches the paper size. `Center` would attempt to split remaining whitespace, which is zero for exact-fit sheets. |
| `MarginType` | `MarginType.PrinterLimit` | Use the printer driver's physical margin (non-printable border). For virtual PDF printers this is typically 0, so the sheet fills the page. `UserDefined` is not needed since we don't add custom offsets. |
| `RasterQuality` | `RasterQualityType.High` | Raster images and view-render inserts in sheets are downsampled at this setting. `High` preserves detail in scanned drawings and rendered views embedded in sheets. `Medium` was the previous value but caused visible artefacts on raster-heavy sheets. |
| `HiddenLineViews` | `HiddenLineViewsType.VectorProcessing` | Produces crisp vector lines in the PDF for views using hidden-line display. `RasterProcessing` converts everything to a raster bitmap and produces larger file sizes with blurry lines at zoom. |
| `ColorDepth` | _not set here_ | Set separately by `SetColorMode` once per export based on `ExportRequest.IsColorEnabled`. `QualityDefaults` intentionally omits it to avoid overwriting the per-export color choice during per-group setup. |
| `HideScopeBoxes` | `true` | Scope boxes are construction aids, not part of the deliverable. Hiding them matches the default Revit print dialog setting. |
| `HideCropBoundaries` | `true` | Crop boundaries are view construction artefacts. Printed sheets should not show them. |
| `HideReforWorkPlanes` | `true` | Reference planes and work planes are construction aids; never printed in production. |
| `HideUnreferencedViewTags` | `true` | View tags that reference a view not on any printed sheet would appear dangling. Hiding them avoids annotation noise. |
| `ViewLinksinBlue` | `false` | Blue highlighting of Revit links is a model-navigation aid, not a drawing presentation convention. |
| `MaskCoincidentLines` | `false` | Masking coincident lines merges overlapping edges; for BIM detail drawings this can erase intentional double-line patterns (wall sections, door thresholds). Disabled intentionally. |
| `ReplaceHalftoneWithThinLines` | `false` | Halftone (grey) elements should print as designed. Replacing them with thin black lines distorts the drawing's tone hierarchy (e.g., underlying utilities vs. new construction). |

### `PrintSetup.InSession` (transient print setting)

Revit's `PrintSetup` has two modes:
- **Named settings** — persisted in the Revit document; visible in the Print dialog.
- **InSession** — transient; exists only for the current session; never saved to the document.

`PrintSettingsManager` always writes to `InSession` via `EnsureInSessionPrintSetting`. This is deliberate: named print settings stored in the document would accumulate with every export run and pollute the model. InSession is reset when a new printer driver is selected (`SelectNewPrintDriver`) — this is the Revit API contract that forces `SetupPrintManager` (driver selection) to run before any InSession writes.

### `PrintManager.Apply()`

`Apply()` commits the current `CurrentPrintSetting` to the `PrintManager`. It must be called after every modification to take effect. `SetColorMode` and `SetupPrintSetting` both call `Apply()`. Because all writes target the same `InSession` object, later `Apply()` calls accumulate (not overwrite) fields that were not changed by the later call — `ColorDepth` set by `SetColorMode` survives subsequent `SetupPrintSetting` + `Apply()` calls because `ApplyQualityParameters` does not touch `ColorDepth`.

### `Marshal.GetLastWin32Error()` vs P/Invoke `GetLastError`

All `PrinterApiWrapper` P/Invoke declarations use `SetLastError = true`. This causes the P/Invoke marshaller to capture `GetLastError()` **immediately** after the native call returns and store it in a thread-local slot accessible via `Marshal.GetLastWin32Error()`. Calling `GetLastError` through a second P/Invoke (as was done previously) risks reading a stale value overwritten by CLR internals between the original call and the `GetLastError` call. Always use `Marshal.GetLastWin32Error()` after `SetLastError = true` P/Invoke declarations.

## Folder Conventions

All processors write to `{BaseExportDirectory}\{FolderName}\`. By default, `ExportRequest.FromDocument` sets the base directory to `{RevitFolder}\Export`.

| Type | Folder | Output |
|------|--------|--------|
| PDF | `03_PDF` | `{RevitFileName}.pdf` |
| DWG | `02_DWG/{RevitFileName}` | one `.dwg` file per sheet |
| NWC | `05_NWC` | `{RevitFileName}.nwc` |

## Conditional Compilation

| Condition | Purpose |
|-----------|---------|
| `REVIT2019` | `SheetModelHelper.GetViewSheetByNumber`: `FilterStringRule` constructor requires `caseSensitive` in R19 |
| none for PDF | PDF no longer uses `#if !REVIT2019`; `PrinterPdfProcessor` uses `doc.PrintManager`, available on all targets |

## Key Rules

- All dispatched export commands use `TransactionMode.ReadOnly`; PDF/DWG/NWC export does not require a command-level transaction.
- No `async/await` in `Execute`; Revit commands run on the UI thread.
- All PDF/DWG processors load sheets through `SheetLoader.LoadForExport(doc)`.
- Missing, empty, or whitespace-only `SheetName` is an export error, not a warning and not a fallback to `SheetNumber`.
- Operation errors are accumulated through `ErrorCollector` and returned as one `ExportResult.Failure(...)`.
- `SheetName` error messages must include at least `SheetNumber`.
- Do not duplicate `foreach + try/catch + StringBuilder`; use `SheetExportService.ExportSheets()`.
- After printing each PDF sheet, verify temp file existence with bounded retry.
- Each temp PDF has a GUID in its name to isolate parallel Revit processes.
- PDF merge and bookmarks use `iTextSharp 5.5.13.5` (LGPL/MPL). Keep dynamic linking and license preservation.
- PDF printer selection is dynamic; do not reintroduce a configured printer name unless queueing and parallel-process isolation are preserved.

## Add a New Format

1. Create `Processors/{Fmt}ExportProcessor.cs` implementing `IExportProcessor`.
2. Add a value to `ExportType` in `Core/IExportProcessor.cs`.
3. Add the command name to `_commandMap` in `RevitBIMFusion/Infrastructure/Worker/BimTaskExecutor.cs`.
4. Construct the processor in `AppServices.Initialize()`.
5. Update `AGENTS.md` and relevant `Docs/*.md` files when behavior or public contracts change.

The legacy steps 3–6 (handler, dispatched command, ribbon button) are no longer applicable —
formats are reachable only through the WorkerBridge.

## Static Analysis Snapshot (2026-06-16)

All critical and high M0 risks found in the full project pass were fixed. Remaining items:

### Medium

- `TaskFile.options` is a closed contract whitelist. `BimTaskExecutor` reads only `continueOnError`; `openFolder`, `addBookmarks`, `paperFormat`, `orientation`, and `dpi` are not part of the TaskFile contract.
- `Thread.Sleep(1000)` remains in `PathHelper.cs` and `RevitFileHelper.cs` for file-operation waits. Review in M2/M6.

### Low

- `BimTaskExecutor` currently returns one output file even though `ResultFile.OutputFiles` supports many.
- `SheetModelHelper.SortSheetModels` passes `Count()` as `StringBuilder` capacity and does unnecessary work.
- `CA1860: Prefer Count over Any()` exists in several ExportModule/RevitUtils locations where collection `Count > 0` would be cheaper.

### Verified Clean

| Check | Result |
|-------|--------|
| Empty `catch { }` in ExportModule | Clean |
| `Thread.Sleep()` in ExportModule | Clean |
| `get_Geometry()` in ExportModule | Clean |
| Mutable `ExportResult` / `ExportRequest` | Clean; immutable |
| Duplicate-key crash in `ExportCoordinator` | Guarded |
| CAD imports deleted without confirmation | Not present |
| Temporary 3D views left after NWC failure | Cleaned |
| Magic sheet-number filter | Removed |
| Revit internal PDF export | Replaced by virtual printer |
| Service-layer duplication | Moved to `SheetExportService` |
| Build | 0 errors on `Debug.R19`, `Debug.R23`, `Debug.R26` |

## Completed Work

### PDF Migration to Virtual Printer (2026-06-16)

- Removed old `PdfExportProcessor` based on the internal Revit PDF API.
- Added `PrinterPdfProcessor` using `doc.PrintManager.SubmitPrint`.
- Added PDF merge and bookmarks through iTextSharp.
- Made PDF available on all Revit versions, including 2019.
- Removed `UseColorForPdf` from `ExportRequest`.
- Kept `StopOnFirstError` for `DwgExportProcessor`.
- Added bounded `File.Exists` retry through `FileValidator`.
- Added GUID isolation for parallel Revit processes.

### Per-Group PDF Printing and Custom Formats (2026-06-16)

- Added `PrintSettingsManager`.
- Added `CustomPaperSizeManager` for ISO/custom size grouping and WinSpool `AddForm`.
- Added `PrinterApiWrapper` for winspool P/Invoke.
- Added a `5 mm` sheet-size tolerance in `CustomPaperSizeManager`.
- Changed `PrinterPdfProcessor.CanExport` to check installed PDF24/PDFCreator printers.
- Added conditional `System.Drawing.Common` for `net8.0-windows7.0`.

### Critical Fix in `CustomPaperSizeManager` (2026-06-17)

- Fixed `FindPaper` by assigning `matchedPaper = size`.
- Removed unconditional trailing `throw InvalidOperationException` from `GetOrCreatePaperSize`.
- Clarified class comments: internal sizes are in micrometers; tolerance `5000 um = 5 mm`.
- Reduced `PostCloseDelayMs` from 1000 ms to 100 ms.
- Added `LogDebug` with Win32 error for failed `DeleteForm`.

### Interprocess Virtual Printer Queue (2026-06-17)

- Added `VirtualPrinterQueue` with `WaitHandle.WaitAny` over named mutexes.
- Added `VirtualPrinterBase`, `Pdf24VirtualPrinter`, and `PdfCreatorVirtualPrinter`.
- Removed configured PDF printer name; printer selection is dynamic.
- Replaced `CustomPaperSizeManager.IsPrinterInstalled()` with `VirtualPrinterBase.IsInstalled()`.
- Added `printerName` parameter to `CustomPaperSizeManager.Group`.

### PDF Correctness Cleanup (2026-06-17)

- `PrinterPdfProcessor` now respects `ExportRequest.StopOnFirstError` for PDF sheet printing.
- Missing/uncreatable paper sizes now produce an explicit export error instead of silently skipping a format group.
- `CustomPaperSizeManager.Group` groups by format, orientation, and color so portrait/landscape sheets with the same physical size receive separate print settings.
- Removed stale PDF config DTO references from docs; that class no longer exists.

### Removed Color from Grouping Key (2026-06-19)

- Printer color mode is one value per export, so grouping by `IsColorEnabled` was pointless — `CustomPaperSizeManager.Group` now groups by format and orientation only.
- Removed `SheetFormatGroup.IsColorEnabled`.
- Added `PrintSettingsManager.SetColorMode(doc, printerName, isColorEnabled)`; `PrinterPdfProcessor` calls it once before the format-group loop instead of re-applying `ColorDepth` per group.

### Printer Stack Simplification (2026-06-22)

- `CustomPaperSizeManager` renamed to `PaperSizeManager` in an earlier, separate change (this doc had not caught up — fixed now).
- Extracted `EnsureSelected(printManager, printerName)` from inline code in `PrinterPdfProcessor.SetupPrintManager` and from the old `PrintSettingsManager.EnsurePrinterSelected`. Driver selection and print-parameter setup are different concerns; the method lives on `PrintSettingsManager` (no separate `PrintDriverSelector` class).
- Added `VirtualPrinterBase.OpenKeyOrThrow`/`TryOpenKeyForRestore` registry helpers; removed 4 duplicated try/catch blocks from `Pdf24VirtualPrinter`/`PdfCreatorVirtualPrinter`.
- Simplified `VirtualPrinterQueue`: merged parallel `_installed`/`_mutexes` arrays into one `(Printer, Mutex)[]`; removed a no-op mutex-disposal branch in the `AbandonedMutexException` handler (disposing a never-acquired local `Mutex` handle has no effect on other processes — the original "prevent deadlock" comment was incorrect).
- Split `PaperSizeManager.Group` out into `SheetFormatGrouper` — sheet-format grouping is domain logic (no Win32/registry), `PaperSizeManager` now only does WinSpool paper-size lookup/creation. `SheetFormatGrouper` is static and called directly by `PrinterPdfProcessor`.
