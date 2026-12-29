# DrawingExportModule

Алгоритм, пути и инварианты — [Export](../Docs/Export.md). Печать — [RevitUtils](../RevitUtils/AGENTS.md#печать-pdf).

`ExportCoordinator.Export` → процессор по `ExportType` → `IExportProcessor`. `Core/` и `Processors/` решают, что и когда делать, `Services/` и `Infrastructure/` — как. Общее для двух и более процессоров — в `Services/`.

- `ExportResult.Success` — только полный прогон.
- **3D (NWC, IFC, VRPACK):** все изменения модели — внутри группы `NwcViewService.Export3D`, она всегда откатывается.
- **PDF:** `PrinterPdfProcessor` → `PaperSizeManager` → `PrintSettingsManager` → `SheetPrintHelper` → `PdfFilesMerger` и `PdfPageOverlay` (цветной штамп).
- **Формат бумаги** держится на временном сохранённом `PrintSetting` `RBF …`. С одним `InSession` появляются свободные края: не заменяйте без проверки в Revit.
- **Принтеры:** `VirtualPrinterQueue` захватывает именованный mutex; номерные `PDF24-N` — только для Worker.
- **Новый формат:** `ExportType` + процессор → `AppServices` → `DirectoryLocator` → лента и [контракт](../Docs/BimPluginContract.md) → [Export](../Docs/Export.md).
