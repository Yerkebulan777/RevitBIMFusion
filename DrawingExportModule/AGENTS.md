# DrawingExportModule

> Алгоритм, пути, имена, инварианты — [`Export.md`](../Docs/Export.md). Печать — [`RevitUtils`](../RevitUtils/AGENTS.md#печать-pdf). Worker — [контракт](../Docs/BimPluginContract.md).

`TaskExecutor` / `ExportCommandHandler` → `ExportCoordinator.Export` (`CannotExport` → процессор по `ExportType`) → `IExportProcessor`; Revit API — через `RevitUtils.Helpers`. `Core/`, `Processors/` — когда и почему; `Services/`, `Infrastructure/` — как. Общее двум+ процессорам — в `Services/`, одному — в процессоре.

- `ExportResult.Success` — только полный прогон.
- PDF/DWG (`SheetProcessorBase`): листы → `ExportCore`, TEMP `%TEMP%/RBF-{GUID}`. DWG — сразу в итоговую папку; стоп + удаление папки. PDF (`PrinterPdfProcessor`): `TryLoadBundled(PdfFilesMerger.AssemblyNames)` → принтеры → цветная печать (`ColorDepthType.Color`) → `PdfFilesMerger.Combine` в порядке Project Browser; для `STR` (`PdfColorMode.GrayscaleWithColorTitleBlock`) `PdfPageGrayscaleConverter` переводит в `DeviceGray` всё вне правого нижнего штампа ГОСТ (185×55 мм).
- NWC — 3D-вид; IFC — IFC2x3; DATA — ФОП + Markdown. `SheetExportService`: пакет листов, стоп на ошибке.
- Печать: `PrinterPdfProcessor` → `PaperSizeManager` (форма бумаги, `AddForm` без полей) → `PrintSettingsManager` (параметры) → `SheetPrintHelper.TryPrintSheetToFile`. Формат бумаги держится на временном `PrintSetting` `RBF …` (`SaveAs`, удаляется после экспорта); один `InSession` вместо него даёт свободные края бумаги — не заменять без проверки в Revit. Формы бумаги: `Docs/PDF24-Scripts/Dump-PrinterForms.ps1`.
- `VirtualPrinterQueue`: mutex `Global\VirtualPrinter{Имя}`, 5 мин. Кнопка (`FromDocument`) → `StandardPrinterOnly`: только `PDF24` без номера; worker — все `PDF24-N`. `SheetFormatGrouper`: ГОСТ/ISO A0–A4, допуск 3 мм. `Printers/` + `PrinterApiWrapper`: PDF24, WinSpool.

Новый формат: `ExportType` + процессор → `AppServices` → `DirectoryLocator` → лента/контракт → [`Export.md`](../Docs/Export.md). Лист в логах — только `SheetNumber`.
