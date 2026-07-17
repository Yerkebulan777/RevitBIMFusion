# ExportModule — AI Agent Guide

> Code conventions and priorities: [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md).

Exports Revit docs to PDF, DWG, NWC, IFC, DATA Markdown. No ribbon commands; `WorkerBridge` reaches processors via `ExportCoordinator`.

No duplicate Revit API mechanics. Use `RevitUtils.Helpers`; add helper only when Nice3point.RevitExtensions lacks operation.

## Structure

```text
ExportModule/
├── Core/             # ExportRequest, ExportResult, IExportProcessor, coordinator
├── Processors/       # one processor per export format
├── Services/         # export-domain operations shared by processors
└── Infrastructure/   # printer, paper-size, grouping, and Win32 mechanics
    ├── Native/       # P/Invoke Win32 Spool API wrappers (winspool.drv)
    └── Printers/     # per-printer registry configuration (PDF24, PDFCreator)
```

`CommonUtils` owns Revit-independent filesystem, diagnostics, logging. `RevitUtils` owns reusable Revit API mechanics. Export-specific grouping, merging, view prep stay here.

## Runtime Flow

```text
TaskExecutor
└── ExportCoordinator.Export
    ├── ExportCoordinator.CanExport
    └── IExportProcessor.Execute
```

`ExportCoordinator.CanExport` is the single shared preflight: valid active document, non-empty model, and sheets for PDF/DWG. PDF printer availability is checked only during PDF execution by `VirtualPrinterQueue.TryAcquire`. The preflight returns the exact rejection reason.
`ExportCoordinator` converts non-fatal processor exceptions to `ExportResult.Failure`. Success binary: incomplete output = failure.

## Processors

| Type | Processor | Output |
|------|-----------|--------|
| PDF | `PrinterPdfProcessor` : `SheetProcessorBase` | `03_PDF/{RevitFileName}.pdf` |
| DWG | `DwgExportProcessor` : `SheetProcessorBase` | `02_DWG/{RevitFileName}/*.dwg` |
| NWC | `NwcExportProcessor` | `05_NWC/{RevitFileName}.nwc` |
| IFC | `IfcExportProcessor` | `07_IFC/{RevitFileName}.ifc` |
| DATA | `DataExportProcessor` | `08_DATA/{RevitFileName}.md` |

`SheetProcessorBase` is the shared abstract base for sheet-based processors (PDF, DWG): per-sheet loop, error accumulation, print settings.

DWG, like PDF, exports every sheet into `%TEMP%\{RevitFileName}-DWG` first; files move to `ExportDirectory` only after all sheets export without error (guaranteed by `SheetExportService` stopping on first failure), so a partial run never pollutes the target folder.

`ExportRequest.ExportDirectory` sole format-path implementation. `DirectoryLocator.GetBaseDirectory` selects nearest ancestor with known section suffix; fallback: RVT file directory.

`ExportRequest.IsFreshOutputAvailable` (used by `WorkerBridge.CheckFreshResult`) skips re-export when output newer than RVT and within max age, per `OutputFileExtension`.

## Infrastructure Details

### Printer Layer

| Class | Purpose |
|-------|---------|
| `VirtualPrinterBase` | Abstract base: `Initialize(outputDirectory)` + `ResetToDefaults()` via registry |
| `Pdf24VirtualPrinter` | Configures PDF24 `autoSave` mode (`SOFTWARE\PDF24\Services\`); uses `$fileName` template, disables dialogs |
| `PdfCreatorVirtualPrinter` | Configures pdfforge PDFCreator headless (`SOFTWARE\pdfforge\PDFCreator\Settings`); enables AutoSave with overwrite, disables open-in-viewer |

### Print Infrastructure

| Class | Purpose |
|-------|---------|
| `VirtualPrinterQueue` | Mutex-based printer acquisition: one global named mutex per printer queue |
| `PrintSettingsManager` | Revit PrintManager configuration, color mode, named print settings |
| `PaperSizeManager` | WinSpool paper size lookup and creation with micrometer tolerance |
| `SheetFormatGrouper` | Groups sheets by ISO/extended format + orientation |
| `SheetFormatGroup` | DTO: format group with `FormatName`, dimensions, `Orientation`, `Sheets` |

### Win32 Printer API

| Class | Purpose |
|-------|---------|
| `PrinterApiWrapper` | P/Invoke wrappers for `winspool.drv`: `OpenPrinter`, `ClosePrinter`, `AddForm`, `DeleteForm` |

## PDF Invariants

- PDF uses Revit print API on all supported versions.
- Supported queues: `PDF24`, positive-numbered `PDF24-N`, optional `PDFCreator`.
- `VirtualPrinterQueue` acquires one global named mutex per printer. Registry settings changeable only while mutex held.
- Each run uses `%TEMP%\RevitBIMFusion\{RevitFileName}_{Guid(N)}`; directory removed in `finally`.
- `SheetExportService` owns per-sheet loop and error accumulation and stops after the first error (no partial success — contract ResultFile forbids it).
- `FileValidator.VerifyFileWithRetry` waits for non-empty, unlocked printer output without delaying ready file.
- `PdfMerger` reports missing/unreadable sheet PDFs; partial merge not success.
- Raster quality stays `High`; lower causes visible artifacts.

## NWC and DATA

- NWC uses intentional Levenshtein matching for `3DNavisView`; users may mistype manually named Revit view. `NwcViewService` manages 3D view lifecycle for export.
- DATA streams collected elements into category/type groups via `ElementDataAggregator`; `ElementDataExporter` collects elements and writes Markdown to `07_DATA/`. No complete `Element`/`ElementSummary` lists.

## Add a Format

1. Add `ExportType`.
2. Implement `IExportProcessor`.
3. Register in `AppServices.Initialize()`.
4. Add command mapping in `TaskExecutor._commandMap`.
5. Add folder mapping in `DirectoryLocator`.
6. Update [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md).

All changes must build under `Debug.R19`, `Debug.R23`, `Debug.R26`.
