# ExportModule — AI Agent Guide

> Code conventions and priorities: [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md).

Exports Revit documents to PDF, DWG, NWC, IFC, or an aggregated DATA Markdown report. The module has no ribbon commands; `WorkerBridge` reaches every processor through `ExportCoordinator`.

Do not duplicate Revit API mechanics here. Use `RevitUtils.Helpers`; add a helper there only when Nice3point.RevitExtensions does not already provide the operation.

## Structure

```text
ExportModule/
├── Core/             # ExportRequest, ExportResult, IExportProcessor, coordinator
├── Processors/       # one processor per export format
├── Services/         # export-domain operations shared by processors
└── Infrastructure/   # printer, paper-size, grouping, and Win32 mechanics
```

`CommonUtils` owns Revit-independent filesystem, diagnostics, and logging mechanics. `RevitUtils` owns reusable Revit API mechanics. Export-specific grouping, merging, and view preparation remain in this module.

## Runtime Flow

```text
TaskExecutor
└── ExportCoordinator.Export
    ├── IExportProcessor.CanExport
    └── IExportProcessor.Execute
```

`ExportCoordinator` converts non-fatal processor exceptions to `ExportResult.Failure`. Success is binary: incomplete output is a failure.

## Processors

| Type | Processor | Output |
|------|-----------|--------|
| PDF | `PrinterPdfProcessor` | `03_PDF/{RevitFileName}.pdf` |
| DWG | `DwgExportProcessor` | `02_DWG/{RevitFileName}/*.dwg` |
| NWC | `NwcExportProcessor` | `05_NWC/{RevitFileName}.nwc` |
| IFC | `IfcExportProcessor` | `06_IFC/{RevitFileName}.ifc` |
| DATA | `DataExportProcessor` | `07_DATA/{RevitFileName}.md` |

`ExportRequest.ExportDirectory` is the only format-path implementation. `DirectoryLocator.GetBaseDirectory` selects the nearest ancestor whose name contains a known section suffix; without one it uses the RVT file directory.

`ExportRequest.IsFreshOutputAvailable` (used by `WorkerBridge.CheckFreshResult`) skips re-export when the output is newer than the RVT and within a max age, per `OutputFileExtension`.

## PDF Invariants

- PDF uses the Revit print API on every supported version.
- Supported queues are `PDF24`, positive-numbered `PDF24-N`, and optional `PDFCreator`.
- `VirtualPrinterQueue` acquires one global named mutex per printer. Registry settings may be changed only while that mutex is held.
- Each run uses `%TEMP%\RevitBIMFusion\{RevitFileName}_{Guid(N)}` and removes the directory in `finally`.
- `SheetExportService` owns the per-sheet loop and error accumulation.
- `FileValidator.VerifyFileWithRetry` waits for a non-empty, unlocked printer output without delaying an already-ready file.
- `PdfMerger` reports missing or unreadable sheet PDFs; a partial merge is not success.
- Raster quality stays `High`; lower quality causes visible artifacts.

## NWC and DATA

- NWC uses intentional Levenshtein matching for `3DNavisView`, because users may mistype a manually named Revit view.
- DATA streams collected elements into category/type groups; do not reintroduce complete `Element` and `ElementSummary` lists.

## Add a Format

1. Add `ExportType`.
2. Implement `IExportProcessor`.
3. Register the processor in `AppServices.Initialize()`.
4. Add the command mapping in `TaskExecutor._commandMap`.
5. Add the folder mapping in `DirectoryLocator`.
6. Update [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md).

All changes must build under `Debug.R19`, `Debug.R23`, and `Debug.R26`.
