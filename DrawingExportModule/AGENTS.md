# DrawingExportModule

> Алгоритм, пути, имена, инварианты — [`Docs/Export.md`](../Docs/Export.md). Печать: [`RevitUtils/AGENTS.md`](../RevitUtils/AGENTS.md). Worker: [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md). Стиль: [`STYLEGUIDE.md`](../STYLEGUIDE.md).

`TaskExecutor` / `ExportCommandHandler` → `ExportCoordinator.Export` → `IExportProcessor`. Revit API — через `RevitUtils.Helpers`.

Оркестрация (`Core/`, `Processors/`) — когда/почему. Механика (`Services/`, `Infrastructure/`) — как. Общее двум+ процессорам → `Services/`; одному — в процессоре.

| Файл | Роль |
|------|------|
| `ExportCoordinator` | `CannotExport` → процессор по `ExportType` |
| `ExportRequest` / `ExportResult` | пути; `Success` только полный прогон |
| `SheetProcessorBase` | PDF/DWG: листы → `ExportCore`; TEMP `%TEMP%/RBF-{GUID}` |
| `PrinterPdfProcessor` | `TryLoadBundled(PdfFilesMerger.AssemblyNames)` → принтеры → печать → merge |
| `DwgExportProcessor` | сразу в итоговую папку; стоп + удаление папки |
| `Nwc` / `Ifc` / `Data` | 3D-вид / IFC2x3 / ФОП+Markdown |
| `SheetExportService` | пакет листов, стоп на ошибке |
| `PdfFilesMerger` | merge в порядке Project Browser |
| `VirtualPrinterQueue` | mutex `Global\VirtualPrinter{Имя}`, 5 мин |
| `SheetFormatGrouper` | ГОСТ/ISO A0–A4, допуск 3 мм |
| `Printers/` + `PrinterApiWrapper` | PDF24/PDFCreator, WinSpool |

Новый формат: `ExportType` + процессор → `AppServices` → `DirectoryLocator` → ribbon/контракт → [`Export.md`](../Docs/Export.md). Лист в логах — только `SheetNumber`.
