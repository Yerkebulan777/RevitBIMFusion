# ExportModule — AI Agent Guide

> [`STYLEGUIDE.md`](../STYLEGUIDE.md)

Export PDF/DWG/NWC/IFC/DATA via Worker → `ExportCoordinator`. Revit mechanics — `RevitUtils.Helpers` only.

## Flow

`TaskExecutor` → `ExportCoordinator.Export` → `CanExport` → `IExportProcessor.Execute`

Preflight: valid doc, sheets (PDF/DWG). PDF printer — at execution via `VirtualPrinterQueue`. Incomplete output = failure.

## Processors

| Type | Processor | Output |
|------|-----------|--------|
| PDF | `PrinterPdfProcessor` | `03_PDF/{RevitFileName}.pdf` |
| DWG | `DwgExportProcessor` | `02_DWG/{RevitFileName}/*.dwg` |
| NWC | `NwcExportProcessor` | `05_NWC/{RevitFileName}.nwc` |
| IFC | `IfcExportProcessor` | `07_IFC/{RevitFileName}.ifc` |
| DATA | `DataExportProcessor` | `08_DATA/{RevitFileName}.md` |

PDF/DWG: temp dir first → move/merge on full success only. `SheetExportService` stops on first sheet error; PDF also stops remaining format groups. Incomplete (`printed/exported != valid`) → `failed` with list of missing sheets / reasons — **merge и MoveFiles не выполняются**. `IsFreshOutputAvailable` skips re-export if output newer than RVT (≤30 days).

## PDF essentials

- Queues: `PDF24`, `PDF24-N`, optional `PDFCreator`; mutex per queue
- Pre-print: refresh viewport views → activate sheet → `TryPrepareSheetLayout` (hide elements/viewports with <50% area inside title block) → один `Regenerate` → `TryZoomToRectangle` / `TryZoomSheetNative` → delete target if exists → `SubmitPrint`
- Temp PDF dir: `{Temp}/{RevitFileName}-{Printer}-{Guid}` (уникален на запуск; иначе leftover → Revit `The files already exist!`)
- Merge: `PdfFilesMerger` (закладки по **номеру листа**); порядок — Project Browser; перед merge — один лог порядка через `StringBuilder` (`PDF merge order…` + строки `[i/n] Sheet {номер}`); после успеха — `PDF done: {Merged}/{Total} sheets`; raster quality `Medium`
- Incomplete print (`printed != total`) → failure **до** merge с текстом «напечатано X из Y валидных» + список ненапечатанных + причины; остальные форматные группы не печатаются
- DWG: incomplete (`exported != valid`) → failure **до** MoveFiles с текстом «экспортировано X из Y валидных» + причины
- `TempFilePath` выставляется только после успешного `VerifyFileWithRetry`
- `AssemblyResolver` резолвит `itextsharp` / зависимости из папки add-in (Revit LoadFrom)
- Идентификация листа в экспорте/логах — **только `SheetNumber`** (имя не используется в файлах, закладках, ошибках)
- Pre-print: `ViewHelper.LogSheetViewportDiagnostics` — только Warning при пустом листе (без перечисления имён видов)

## Structure

`Core/` coordinator · `Processors/` · `Services/` · `Infrastructure/` (printers, paper size, WinSpool P/Invoke)

## Add Format

1. `ExportType` + `IExportProcessor`
2. `AppServices.Initialize()` + `DirectoryLocator.TryGetExportFolderName` (папки `03_PDF`/`02_DWG`/`05_NWC`/`07_IFC`/`08_DATA`)
3. Update [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md) (`PDF`/`DWG`/`NWC`/`IFC`/`DATA`)
4. Build `Debug.R19`, `Debug.R23`, `Debug.R26`
