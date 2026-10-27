# DrawingExportModule

> Алгоритм, пути, имена, инварианты — [`Export.md`](../Docs/Export.md). Печать — [`RevitUtils`](../RevitUtils/AGENTS.md). Worker — [контракт](../Docs/BimPluginContract.md).

`TaskExecutor` / `ExportCommandHandler` → `ExportCoordinator.Export` (`CannotExport` → процессор по `ExportType`) → `IExportProcessor`; Revit API — через `RevitUtils.Helpers`. `Core/`, `Processors/` — когда и почему; `Services/`, `Infrastructure/` — как. Общее двум+ процессорам — в `Services/`, одному — в процессоре.

- `ExportResult.Success` — только полный прогон.
- PDF/DWG (`SheetProcessorBase`): листы → `ExportCore`, TEMP `%TEMP%/RBF-{GUID}`. PDF (`PrinterPdfProcessor`): `TryLoadBundled(PdfFilesMerger.AssemblyNames)` → принтеры → печать → merge в порядке Project Browser. DWG — сразу в итоговую папку; стоп + удаление папки.
- NWC — 3D-вид; IFC — IFC2x3; DATA — ФОП + Markdown. `SheetExportService`: пакет листов, стоп на ошибке.
- `VirtualPrinterQueue`: mutex `Global\VirtualPrinter{Имя}`, 5 мин. Кнопка (`FromDocument`) → `StandardPrinterOnly`: только `PDF24` без номера; worker — все `PDF24-N`. `SheetFormatGrouper`: ГОСТ/ISO A0–A4, допуск 3 мм. `Printers/` + `PrinterApiWrapper`: PDF24, WinSpool.

Новый формат: `ExportType` + процессор → `AppServices` → `DirectoryLocator` → лента/контракт → [`Export.md`](../Docs/Export.md). Лист в логах — только `SheetNumber`.
