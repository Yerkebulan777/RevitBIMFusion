# ExportModule вЂ” AI Agent Guide

> Code conventions and priorities: [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md).

Exports the active Revit document to **PDF** through a virtual printer and iTextSharp merge with bookmarks, **DWG** as per-sheet files, and **NWC** through Navisworks export from a 3D view.

> **When using the Revit API inside this Tier 3 module:** do not hand-write `new FilteredElementCollector(...)`, `new Transaction(...)`, `LookupParameter`, or `UnitUtils.*` patterns. Use helpers from `RevitUtils.Helpers.*` (Tier 2). If the helper does not exist, add it to `RevitUtils` instead of duplicating the pattern. Full layering rule: [CONTRIBUTING.md -> Dependency Layers](../CONTRIBUTING.md#2-solid-and-architecture).

## Closed Recommendations

| Topic | Resolution |
|-------|-----------|
| `GetExportDirectory` duplicated/inconsistent across the three processors | Resolved 2026-07-02 — `ExportRequest.ExportDirectory` derives the complete format-specific path from `ExportType`; processors consume it directly |
| `FileValidator.VerifyFileWithRetry` uses fixed-delay `Thread.Sleep`; proposal is exponential backoff | Declined — kept synchronous fixed delay; out of `ExportModule` scope, lives in `CommonUtils` |
| `PrintSettingsManager.ApplyQualityParameters` set `RasterQuality = Medium`, contradicting the documented rationale (`High` is correct; `Medium` caused visible artefacts, see [Print Settings Rationale](#print-settings-rationale)) | Fixed 2026-07-03 — reverted to `RasterQualityType.High` |
| `commandText → export folder name` mapping duplicated in `ExportRequest.ExportFolderName` and `WorkerBridge.WorkerCommandHandler.CheckFreshResult` | Resolved 2026-07-03 — single table moved to `CommonUtils.FileSystem.DirectoryLocator.TryGetExportFolderName`; both sides consume it (WorkerBridge still does not reference ExportModule) |

## Structure

```
ExportModule/
в”њв”Ђв”Ђ Services/                              # Shared operational logic
в”‚   в”њв”Ђв”Ђ SheetExportService.cs              # Sheet iteration with error handling
в”‚   в”њв”Ђв”Ђ PdfMerger.cs                       # PDF merge through iTextSharp + bookmarks
в”њв”Ђв”Ђ Core/
в”‚   в”њв”Ђв”Ђ IExportProcessor.cs                # Processor contract + ExportType enum
в”‚   в”њв”Ђв”Ђ ExportRequest.cs                   # Input DTO, immutable
в”‚   в”њв”Ђв”Ђ ExportResult.cs                    # Output DTO, immutable factories
в”‚   в”њв”Ђв”Ђ ExportCoordinator.cs               # Processor dictionary + OpenFolder behavior
в”њв”Ђв”Ђ Infrastructure/
в”‚   в”њв”Ђв”Ђ SheetFormatGroup.cs                # Group of sheets with the same physical format
в”‚   в”њв”Ђв”Ђ SheetFormatGrouper.cs              # Sheet grouping by physical format/orientation (ISO or Custom WxH)
в”‚   в”њв”Ђв”Ђ PrintSettingsManager.cs            # Per-group named PrintSetting setup (quality/format/color) + driver selection
в”‚   в”њв”Ђв”Ђ PaperSizeManager.cs                # Custom paper size find/create through WinSpool
в”‚   в”њв”Ђв”Ђ VirtualPrinterQueue.cs             # Interprocess virtual-printer queue
в”‚   в”њв”Ђв”Ђ Printers/
в”‚   в”‚   в”њв”Ђв”Ђ VirtualPrinterBase.cs
в”‚   в”‚   в”њв”Ђв”Ђ Pdf24VirtualPrinter.cs
в”‚   в”‚   в””в”Ђв”Ђ PdfCreatorVirtualPrinter.cs
в”‚   в””в”Ђв”Ђ Native/
в”‚       в””в”Ђв”Ђ PrinterApiWrapper.cs           # P/Invoke winspool.drv
в””в”Ђв”Ђ Processors/
    в”њв”Ђв”Ђ SheetProcessorBase.cs              # Template Method base for PDF/DWG
    в”њв”Ђв”Ђ PrinterPdfProcessor.cs             # Virtual-printer PDF + iTextSharp merge
    в”њв”Ђв”Ђ DwgExportProcessor.cs              # DWG per sheet
    в””в”Ђв”Ђ NwcExportProcessor.cs              # NavisworksExportOptions on a 3D view
```

## Service Layer

Shared operational logic used by several processors. Orchestration stays in processors; mechanics live in services.

| Service | Purpose | Consumers |
|---------|---------|-----------|
| `SheetExportService` | `ExportSheets(sheets, exportSheet, stopOnFirstError)` centralizes per-sheet loop, try/catch, error accumulation, and `stopOnFirstError`. | `DwgExportProcessor`, `PrinterPdfProcessor` |
| `PdfMerger` | `Combine(items, outputPath, addBookmarks)` merges PDFs through iTextSharp and creates bookmarks. | `PrinterPdfProcessor` |

> Directory creation lives in `CommonUtils.FileSystem.DirectoryLocator.EnsureCreated` вЂ” no module-local `DirectoryService`; processors call the static utility directly.
> Error accumulation lives in `CommonUtils.Diagnostics.ErrorCollector` вЂ” moved out of `ExportModule.Services` because it has no Revit/export-specific dependencies.
> File-created verification lives in `CommonUtils.FileSystem.FileValidator.VerifyFileWithRetry` вЂ” moved out of `ExportModule.Services` for the same reason.

## Infrastructure Layer

Per-group print setup and custom-paper support. Kept separate from Services so shared operational logic does not mix with Revit/printer-specific implementation.

| Class | Purpose | Consumers |
|-------|---------|-----------|
| `SheetFormatGroup` | DTO: format name, min/max side in mm, orientation, sheets | `SheetFormatGrouper`, `PaperSizeManager`, `PrinterPdfProcessor` |
| `SheetFormatGrouper` | Groups sheets by physical format (ISO A0-A4 or `Custom W x H`) and orientation. Domain logic вЂ” no Win32/registry. | `PrinterPdfProcessor` |
| `PrintSettingsManager` | Sets a named `PrintSetting` per format/orientation group for paper size, orientation, color depth, hidden line options; `EnsureSelected(printManager, printerName)` selects the active `PrintManager` driver. | `PrinterPdfProcessor` |
| `VirtualPrinterQueue` | Discovers `PDF24`, positive-numbered `PDF24-N` clones, and `PDFCreator`; `TryAcquire(out failureReason, timeout)` locks a free queue with a named mutex (5 min default); `Dispose()` releases it | `PrinterPdfProcessor` |
| `VirtualPrinterBase` | Base printer abstraction: `VirtualPrinterName`, `Initialize(outputDir)`, `ResetToDefaults()`; protected `OpenKeyOrThrow`/`TryOpenKeyForRestore` registry helpers shared by subclasses | `VirtualPrinterQueue` |
| `Pdf24VirtualPrinter` | Headless PDF24 registry initialization for `Services\PDF` or a clone's `Services\PDF24-N` profile | `VirtualPrinterQueue` |
| `PdfCreatorVirtualPrinter` | Headless PDFCreator registry initialization | `VirtualPrinterQueue` |
| `PaperSizeManager` | Finds/creates custom paper sizes through WinSpool for an already-grouped `SheetFormatGroup`. Pure Win32 mechanic вЂ” no grouping logic. | `PrinterPdfProcessor` |
| `PrinterApiWrapper` | P/Invoke wrapper for `OpenPrinter`, `ClosePrinter`, `AddForm`, `DeleteForm` (winspool.drv). Error codes read via `Marshal.GetLastWin32Error()` after each call. | `PaperSizeManager` |

## Worker Flow

The legacy `ExportSingleHandler` and per-format `*Handler` classes were removed when the
PDF/DWG/NWC ribbon buttons were deleted. The processors are still reachable, but only
through the WorkerBridge:

```
Ribbon: WorkerCommand
  в””в”Ђ RevitCommand<WorkerCommandHandler>          # ToolkitResolveScope + HandlerRegistry.Resolve<T>(), no DI container
       в””в”Ђ WorkerCommandHandler.Execute(context, out message)
            в”њв”Ђ TaskFilePathResolver.TryResolve()  в†’ CLI args, or OpenFileDialog
            в”њв”Ђ TaskFileParser.Parse()         в†’ TaskFile
            в”њв”Ђ IBimTaskExecutor.Execute(app)  в†’ TaskExecutor (only implementation)
            в”‚    в””в”Ђ ExportCoordinator.Export(uidoc, request)
            в”‚         в”њв”Ђ IExportProcessor.CanExport()
            в”‚         в”њв”Ђ IExportProcessor.Execute(uidoc, request) -> ExportResult
            в”‚         в””в”Ђ ExplorerService.OpenFolder() on success when enabled
            в”њв”Ђ inline ResultStatus switch     в†’ (Result, message)
            в””в”Ђ ResultFileWriter.WriteSafe()   в†’ atomic result file
```

The processors themselves are unchanged. Each format (PDF/DWG/NWC) is reachable when the
Worker drives it with the matching `CommandText` in the task file.

`ExportResult` has binary success semantics: `Success` means the requested export completed
in full; every incomplete export is `Failure`. There is no partial-success property or factory.

## PrinterPdfProcessor Flow

```
PrinterPdfProcessor.ExportCore(doc, sheets, request)
  в”њв”Ђ CanExport(uidoc): at least one supported virtual printer is installed
  в”њв”Ђ create unique run temp dir: %TEMP%\RevitBIMFusion\{RevitFileName}_{Guid(N)} (per-run GUID, isolates parallel Revit processes)
  в”њв”Ђ VirtualPrinterQueue.TryAcquire(out failureReason, 5 min) в†ђ failureReason flows into ExportResult.Failure on null
  в”њв”Ђ SetupPrintManager(doc, printer, tempDir)              в†ђ void; PrintManager consumed internally
  в”‚    в”њв”Ђ PrintSettingsManager.EnsureSelected(printManager, printerName)  в†ђ must be first;
  в”‚    в”‚    SelectNewPrintDriver resets InSession вЂ” any settings applied before this call are lost
  в”‚    в””в”Ђ printManager.PrintToFile = true, printer.Initialize(tempDir)
  в”њв”Ђ PrintSettingsManager.SetColorMode(doc, isColorEnabled) вЂ” once for the whole export
  в”‚    (after EnsureSelected so InSession is not reset afterwards)
  в”њв”Ђ SheetFormatGrouper.Group(sheets, logger)
  в”њв”Ђ try
  в”‚    в”њв”Ђ for each SheetFormatGroup:
  в”‚    в”‚    в”њв”Ђ PaperSizeManager.GetOrCreatePaperSize(...)
  в”‚    в”‚    в”њв”Ђ PrintSettingsManager.SetupPrintSetting(...)  в†ђ writes quality defaults + PaperSize + Orientation; does NOT touch ColorDepth
  в”‚    в”‚    в””в”Ђ SheetExportService.ExportSheets(group.Sheets, TryPrintSheet, request.StopOnFirstError)
  в”‚    в””в”Ђ MergeAndReturn: sort printed sheets by browser order, PdfMerger.Combine(...), return ExportResult
  в””в”Ђ finally: printer.ResetToDefaults(), Directory.Delete(tempDir, recursive) with IOException guard, release printer mutex on queue.Dispose()
```

**Temp-dir isolation invariant:** each export run writes to a GUID-named subdirectory of `%TEMP%\RevitBIMFusion`. The whole directory is deleted recursively in `finally`, replacing the old per-sheet `_tempFileCounter` + `DeleteExistsFile` + `CleanupFiles` scheme. Because the folder is unique per run, the sheet temp-file name is just `{SafeNumber}_{SafeName}.pdf` with no counter; `printer.Initialize(tempDir)` scopes `AutoSaveDir` (PDF24) / `TargetDirectory` (PDFCreator) to this run, so two parallel Revit processes never share a PDF24/PDFCreator output path even with `AutoSaveOverwriteFile=1`.

## PDF Printer Support

PDF export uses a virtual printer through native Revit `doc.PrintManager.SubmitPrint(viewSheet)`. The printer is selected dynamically from installed supported printers.

| Option | Status | Reason |
|--------|--------|--------|
| PDF24 | Supported | Headless through `SOFTWARE\PDF24\Services\PDF`; native Revit API |
| PDF24-N clones | Supported | Discovered dynamically, sorted by numeric suffix, and configured through their matching `SOFTWARE\PDF24\Services\PDF24-N` profiles |
| PDFCreator | Optional fallback | Headless through `SOFTWARE\pdfforge\PDFCreator\...`; ignored when not installed |
| Microsoft Print to PDF | Not used | No app-level autosave profile; Revit `PrintToFileName` alone is not enough for reliable unattended export |
| BullZip | Not used | COM/.NET and licensing constraints |
| Revit internal PDF export | Not used | R22+ only and unsafe with parallel Revit processes |

`VirtualPrinterQueue` uses `System.Drawing.Printing.PrinterSettings.InstalledPrinters` as the installation source of truth; registry keys are not installation evidence because they can be stale. `TryAcquire(timeout)` reads that list again, then waits for a free supported queue using `WaitHandle.WaitAny(mutexes, timeout)`. Named mutexes (`Global\VirtualPrinter{PrinterName}`) ensure two Revit processes do not use the same printer at the same time while allowing different PDF24 clones to print in parallel. `AbandonedMutexException` from a crashed process is handled gracefully. A Win32 failure while reading the Spooler list is logged and treated as no available printer.

Every successful acquisition writes one unambiguous INF record: `Selected virtual PDF printer: <name>; Revit PID=<pid>`. The PID identifies the owning Revit process when several workers append to the same log.

### OS / Driver Notes (verified 2026-06-17)

- Windows 10/11 still expose custom paper forms through the Win32 Print Spooler form API (`AddForm`, `DeleteForm`, `EnumForms`) and `FORM_INFO_1`. `FORM_INFO_1.Size` / `ImageableArea` use 0.001 mm units, matching the module's internal micrometer conversion.
- Creating printer forms can require printer administration rights depending on driver policy. Failure is logged and returned as an export error for the affected format group.
- PDF24 Creator v10+ stores user settings under `HKCU\SOFTWARE\PDF24`; current code writes autosave settings to `Services\PDF` for the standard queue or `Services\PDF24-N` for a selected clone.
- PDFCreator supports automatic mode only when filename and target directory are predefined and the printer/profile is configured for autosave. Current code writes those settings to the default conversion profile before export.

## Per-Group Printing and Custom Sizes

`PrinterPdfProcessor` groups sheets by physical size and orientation, then applies the correct `PrintSetting` per group. This prevents A0/A4 or portrait/landscape sheets from being printed with one shared format. Color mode is **not** a grouping key: `ExportRequest.FromRevitPath` resolves it once via `CommonUtils.FileSystem.DirectoryLocator.IsColorEnabled(path)`, which checks the section suffix against the color-section list (AR/AS/APT and MEP: OV, VK, EOM, EM, PS, SS, OViK). Color sections print in color; other sections print black-line. Revit printer color mode is then applied once via `PrintSettingsManager.SetColorMode` before the group loop, not re-applied per group.

1. `SetupPrintManager` selects the virtual printer driver via `PrintSettingsManager.EnsureSelected`. **Must run before any InSession writes** вЂ” `SelectNewPrintDriver` resets the InSession `PrintSetting` in Revit; any `ColorDepth` or other setting applied before driver selection is silently discarded.
2. `PrintSettingsManager.SetColorMode(doc, isColorEnabled)` sets `ColorDepth` on the InSession `PrintSetting` once for the whole export (after driver selection).
3. `SheetFormatGrouper.Group(sheets, logger)` normalizes min/max sides to whole millimeters, maps sheets to ISO A0-A4 or `Custom W x H`, and splits groups by orientation. Pure domain logic, no Win32/registry.
4. `PaperSizeManager.GetOrCreatePaperSize` finds a matching driver paper size or creates one through WinSpool `AddForm` under a named mutex.
5. `PrintSettingsManager.SetupPrintSetting` modifies `printManager.PrintSetup.InSession` for `PaperSize`, `PageOrientation`, and quality defaults, then snapshots it into a named `PrintSetting` (`RBF_{Format}_{Orientation}`) via `SaveAs` (transacted, overwrites a same-name setting from a prior run). `ColorDepth` from step 2 is carried into the snapshot because `SaveAs` captures the InSession object as-is.
6. `SheetExportService.ExportSheets` prints every sheet in the group against the named setting. The next group's `EnsureInSessionPrintSetting` switches `CurrentPrintSetting` back to InSession (untouched `ColorDepth`, stale `PaperSize`/`PageOrientation` from before this loop) before overwriting `PaperSize`/`PageOrientation` again.

The printer name is not configured. It is selected dynamically through `VirtualPrinterQueue` and applied through `PrintSettingsManager.EnsureSelected`. The `5 mm` sheet size tolerance exists as a separate constant in both `SheetFormatGrouper` (ISO matching) and `PaperSizeManager` (driver paper-size lookup) вЂ” same value, kept independent so the two classes don't need to share state.

## Print Settings Rationale

`PrintSettingsManager.ApplyQualityParameters` applies a fixed set of Revit `PrintParameters` values to every export group. The table below explains **why** each value is set to what it is, so reviewers can verify correctness against the Revit API and change values intentionally.

### `PrintParameters` fields

| Field | Value | Why |
|-------|-------|-----|
| `ZoomType` | `ZoomType.Zoom` | Required when `Zoom` is set explicitly. Using `FitToPage` would scale sheets unpredictably on custom paper sizes. |
| `Zoom` | `100` | Full scale (1:1). Revit API: `Zoom` is only read when `ZoomType == Zoom`. |
| `PaperPlacement` | `PaperPlacementType.Margins` | Places the sheet origin at the printer margin boundary. Combined with `MarginType.PrinterLimit`, the sheet is printed flush to the printable area вЂ” correct for BIM sheets where the sheet size matches the paper size. `Center` would attempt to split remaining whitespace, which is zero for exact-fit sheets. |
| `MarginType` | `MarginType.PrinterLimit` | Use the printer driver's physical margin (non-printable border). For virtual PDF printers this is typically 0, so the sheet fills the page. `UserDefined` is not needed since we don't add custom offsets. |
| `RasterQuality` | `RasterQualityType.High` | Raster images and view-render inserts in sheets are downsampled at this setting. `High` preserves detail in scanned drawings and rendered views embedded in sheets. `Medium` was the previous value but caused visible artefacts on raster-heavy sheets. |
| `HiddenLineViews` | `HiddenLineViewsType.VectorProcessing` | Produces crisp vector lines in the PDF for views using hidden-line display. `RasterProcessing` converts everything to a raster bitmap and produces larger file sizes with blurry lines at zoom. |
| `ColorDepth` | _not set here_ | Set separately by `SetColorMode` once per export based on `ExportRequest.IsColorEnabled`. `ApplyQualityParameters` intentionally omits it to avoid overwriting the per-export color choice during per-group setup. |
| `HideScopeBoxes` | `true` | Scope boxes are construction aids, not part of the deliverable. Hiding them matches the default Revit print dialog setting. |
| `HideCropBoundaries` | `true` | Crop boundaries are view construction artefacts. Printed sheets should not show them. |
| `HideReforWorkPlanes` | `true` | Reference planes and work planes are construction aids; never printed in production. |
| `HideUnreferencedViewTags` | `true` | View tags that reference a view not on any printed sheet would appear dangling. Hiding them avoids annotation noise. |
| `ViewLinksinBlue` | `false` | Blue highlighting of Revit links is a model-navigation aid, not a drawing presentation convention. |
| `MaskCoincidentLines` | `false` | Masking coincident lines merges overlapping edges; for BIM detail drawings this can erase intentional double-line patterns (wall sections, door thresholds). Disabled intentionally. |
| `ReplaceHalftoneWithThinLines` | `false` | Halftone (grey) elements should print as designed. Replacing them with thin black lines distorts the drawing's tone hierarchy (e.g., underlying utilities vs. new construction). |

### `PrintSetup.InSession` vs. named `PrintSetting`

Revit's `PrintSetup` has two modes:
- **Named settings** вЂ” persisted in the Revit document; visible in the Print dialog.
- **InSession** вЂ” transient; exists only for the current session; never saved to the document.

`SetColorMode` writes `ColorDepth` to `InSession` once per export (`EnsureInSessionPrintSetting`). `SetupPrintSetting` also stages `PaperSize`/`PageOrientation`/quality on `InSession`, but then calls `SaveAsNamedPrintSetting`, which snapshots that InSession state into a named `PrintSetting` per format/orientation group and applies it as `CurrentPrintSetting` before printing.

**This was a deliberate change away from InSession-only, made after a confirmed bug (2026-06-30): PDF24 ignored `PaperSize` set on `InSession` for non-standard custom paper sizes and silently fell back to the print queue's default format (e.g. Letter) instead of the requested sheet size.** Named `PrintSetting` does not have this problem. The previous design (InSession-only, to avoid polluting the document with print settings) is documented in git history for context but is **not** safe to revert to without re-verifying the PDF24 paper-size bug is actually fixed upstream.

вљ пёЏ **Potential problem to watch for:** `SaveAsNamedPrintSetting` overwrites a setting with the same name (`RBF_{Format}_{Orientation}`) on every run, so repeat exports of the same document do not accumulate settings indefinitely. But every _distinct_ format/orientation combination seen by a document creates one new named `PrintSetting` that is never deleted. Models exported in many different sheet formats over time will accumulate `RBF_*` print settings. If this becomes visible/annoying in the Print dialog, the fix is a cleanup pass (delete all `RBF_*` `PrintSetting`s) at the start or end of export вЂ” not a revert to InSession, since that reintroduces the paper-size bug.

### `PrintManager.Apply()`

`Apply()` commits the current `CurrentPrintSetting` to the `PrintManager`. It must be called after every modification to take effect. `SetColorMode` calls `Apply()` directly; `SetupPrintSetting` calls it indirectly through `SaveAsNamedPrintSetting`. Because the named setting is snapshotted from the same `InSession` object `SetColorMode` wrote to, `ColorDepth` is captured in every group's named setting without `ApplyQualityParameters` touching it.

### `Marshal.GetLastWin32Error()` vs P/Invoke `GetLastError`

All `PrinterApiWrapper` P/Invoke declarations use `SetLastError = true`. This causes the P/Invoke marshaller to capture `GetLastError()` **immediately** after the native call returns and store it in a thread-local slot accessible via `Marshal.GetLastWin32Error()`. Calling `GetLastError` through a second P/Invoke (as was done previously) risks reading a stale value overwritten by CLR internals between the original call and the `GetLastError` call. Always use `Marshal.GetLastWin32Error()` after `SetLastError = true` P/Invoke declarations.

## Folder Conventions

All processors use `ExportRequest.ExportDirectory`, derived from `ExportType`, `BaseDirectory`, and `RevitFileName`. `ExportRequest.FromRevitPath` sets the base directory through `DirectoryLocator.GetBaseDirectory(revitFilePath)`: for `...\01_PROJECT\{Section}\01_RVT\model.rvt` it returns `...\01_PROJECT\{Section}`. If the project convention is absent, it falls back to `{RevitFolder}\Export`.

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
- All PDF/DWG processors load sheets through `SheetModelHelper.GetSheetModels(doc)`.
- `SheetProcessorBase` materializes sheets once; downstream services reuse the resulting `IReadOnlyCollection` without copying.
- Missing, empty, or whitespace-only `SheetName` is an export error, not a warning and not a fallback to `SheetNumber`.
- Operation errors are accumulated through `ErrorCollector` and returned as one `ExportResult.Failure(...)`.
- `SheetName` error messages must include at least `SheetNumber`.
- Do not duplicate `foreach + try/catch + StringBuilder`; use `SheetExportService.ExportSheets()`.
- After printing each PDF sheet, verify temp file existence with bounded retry.
- Each export run writes temp PDFs into its own `%TEMP%\RevitBIMFusion\{RevitFileName}_{Guid(N)}` directory, deleted recursively in `finally` — parallel Revit processes never share temp paths even for the same `.rvt`.
- **The printer registry key is touched only under that printer's named mutex** (`Global\VirtualPrinter{PrinterName}`), held from `TryAcquire` until `queue.Dispose()`. No code path may read/write `HKCU\SOFTWARE\PDF24\Services\*` or `HKCU\SOFTWARE\pdfforge\PDFCreator\*` outside the acquired queue's lifetime, or two processes can clobber each other's autosave profile.
- PDF merge and bookmarks use `iTextSharp 5.5.13.5` (LGPL/MPL). Keep dynamic linking and license preservation.
- PDF printer selection is dynamic; do not reintroduce a configured printer name unless queueing and parallel-process isolation are preserved.

## Add a New Format

1. Create `Processors/{Fmt}ExportProcessor.cs` implementing `IExportProcessor`.
2. Add a value to `ExportType` in `Core/IExportProcessor.cs`.
3. Add the command name to `_commandMap` in `RevitBIMFusion/Infrastructure/Worker/TaskExecutor.cs`.
4. Construct the processor in `AppServices.Initialize()`.
5. Update `AGENTS.md` and relevant `Docs/*.md` files when behavior or public contracts change.

The legacy steps 3вЂ“6 (handler, dispatched command, ribbon button) are no longer applicable вЂ”
formats are reachable only through the WorkerBridge.

## Static Analysis Snapshot (2026-06-16)

All critical and high M0 risks found in the full project pass were fixed. Remaining items:

### Medium

- `TaskFile.options` is reserved for future command parameters and must currently be empty.
- `Thread.Sleep` remains in `FileValidator.cs` and `RevitFileHelper.cs` for file-operation waits. Review in M2/M6.

### Low

- `TaskExecutor` currently returns one output file even though `ResultFile.OutputFiles` supports many.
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
- Added `PaperSizeManager` for ISO/custom size grouping and WinSpool `AddForm`.
- Added `PrinterApiWrapper` for winspool P/Invoke.
- Added a `5 mm` sheet-size tolerance in `PaperSizeManager`.
- Changed `PrinterPdfProcessor.CanExport` to check installed PDF24/PDFCreator printers.
- Added conditional `System.Drawing.Common` for `net8.0-windows7.0`.

### Critical Fix in `PaperSizeManager` (2026-06-17)

- Fixed `FindPaper` by assigning `matchedPaper = size`.
- Removed unconditional trailing `throw InvalidOperationException` from `GetOrCreatePaperSize`.
- Clarified class comments: internal sizes are in micrometers; tolerance `5000 um = 5 mm`.
- Reduced `PostCloseDelayMs` from 1000 ms to 100 ms.
- Added `LogDebug` with Win32 error for failed `DeleteForm`.

### Interprocess Virtual Printer Queue (2026-06-17)

- Added `VirtualPrinterQueue` with `WaitHandle.WaitAny` over named mutexes.
- Added `VirtualPrinterBase`, `Pdf24VirtualPrinter`, and `PdfCreatorVirtualPrinter`.
- Removed configured PDF printer name; printer selection is dynamic.
- Added `printerName` parameter to `PaperSizeManager.Group`.

### PDF Correctness Cleanup (2026-06-17)

- `PrinterPdfProcessor` now respects `ExportRequest.StopOnFirstError` for PDF sheet printing.
- Missing/uncreatable paper sizes now produce an explicit export error instead of silently skipping a format group.
- `SheetFormatGrouper.Group` groups by format, orientation, and color so portrait/landscape sheets with the same physical size receive separate print settings.
- Removed stale PDF config DTO references from docs; that class no longer exists.

### Removed Color from Grouping Key (2026-06-19)

- Printer color mode is one value per export, so grouping by `IsColorEnabled` was pointless вЂ” `SheetFormatGrouper.Group` now groups by format and orientation only.
- Removed `SheetFormatGroup.IsColorEnabled`.
- Added `PrintSettingsManager.SetColorMode(doc, printerName, isColorEnabled)`; `PrinterPdfProcessor` calls it once before the format-group loop instead of re-applying `ColorDepth` per group.

### Named PrintSetting for Custom Paper Sizes (2026-06-30)

- Confirmed root cause of wrong-sheet-format PDFs: PDF24 ignored `PaperSize` set on `InSession` for non-standard custom paper sizes and printed the driver's default queue format (e.g. Letter) instead.
- `PrintSettingsManager.SetupPrintSetting` now always snapshots the staged `InSession` state into a named `PrintSetting` per format/orientation group via `SaveAs`, instead of printing directly against `InSession`.
- Removed the temporary diagnostic toggle (`UseNamedPrintSettingDiagnostic`) and the driver-default-paper diagnostic logging used to confirm the hypothesis вЂ” named `PrintSetting` is now the permanent behavior, not a test path.
- See [Print Settings Rationale](#print-settings-rationale) for the named-vs-InSession tradeoff and the `RBF_*` setting accumulation caveat.

### Printer Stack Simplification (2026-06-22)

- ~~`CustomPaperSizeManager` renamed to `PaperSizeManager` in an earlier, separate change (this doc had not caught up вЂ” fixed now).~~
- Extracted `EnsureSelected(printManager, printerName)` from inline code in `PrinterPdfProcessor.SetupPrintManager` and from the old `PrintSettingsManager.EnsurePrinterSelected`. Driver selection and print-parameter setup are different concerns; the method lives on `PrintSettingsManager` (no separate `PrintDriverSelector` class).
- Added `VirtualPrinterBase.OpenKeyOrThrow`/`TryOpenKeyForRestore` registry helpers; removed 4 duplicated try/catch blocks from `Pdf24VirtualPrinter`/`PdfCreatorVirtualPrinter`.
- Simplified `VirtualPrinterQueue`: merged parallel `_installed`/`_mutexes` arrays into one `(Printer, Mutex)[]`; removed a no-op mutex-disposal branch in the `AbandonedMutexException` handler (disposing a never-acquired local `Mutex` handle has no effect on other processes вЂ” the original "prevent deadlock" comment was incorrect).
- Split `PaperSizeManager.Group` out into `SheetFormatGrouper` вЂ” sheet-format grouping is domain logic (no Win32/registry), `PaperSizeManager` now only does WinSpool paper-size lookup/creation. `SheetFormatGrouper` is static and called directly by `PrinterPdfProcessor`.

### Dynamic PDF24 Clone Pool (2026-07-01)

- Replaced the fixed `PDF24`/`PDFCreator` list with Windows Spooler discovery of `PDF24`, positive-numbered `PDF24-N` clones, and optional `PDFCreator`.
- Each selected PDF24 queue writes to its own `Services\PDF` or `Services\PDF24-N` profile and keeps the existing per-printer global mutex.
- Removed the redundant `VirtualPrinterBase.IsInstalled()` check; registry keys are not used as installation evidence.

### Per-Run Temp-Dir Isolation and Acquire Diagnostics (2026-07-02)

- Replaced the shared `%TEMP%` folder with a per-run GUID directory `%TEMP%\RevitBIMFusion\{RevitFileName}_{Guid(N)}`, deleted recursively in a `finally`. Closes the cross-contamination bug where two Revit processes exporting a file with the same name could delete or merge each other's PDF (TODO #9).
- `MergeAndReturn` moved inside the `try` so temp files survive until merge; the old `FileCleaner.CleanupFiles` per-file deletion is removed (the whole dir is cleaned).
- Removed `_tempFileCounter`/`Interlocked.Increment` and the pre-print `FileCleaner.DeleteExistsFile` + 6-line comment. In a freshly created per-run dir the file cannot pre-exist, so `SubmitPrint`'s "files already exist" path is unreachable. `TryPrintSingleSheet` drops the `revitFileName` parameter; the temp name is `{SafeNumber}_{SafeName}.pdf`.
- `VirtualPrinterQueue.TryAcquire` now returns the **reason** via `out string failureReason` (no printer installed / all busy after N min) which `ExportCore` propagates into `ExportResult.Failure`. Default acquire timeout is 5 min — short enough to surface a busy/under-provisioned printer fleet quickly; the hard bound on a truly hung process lives in the in-process `TaskExecutionWatch` (TODO #1), not here, so the two limits are not duplicated.
- `SetupPrintManager` return type changed from `PrintManager` to `void` — the caller no longer used the return value.
