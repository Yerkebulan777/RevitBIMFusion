# DrawingExpor
if (Test-Path (Join-Path $root $old)) { Rename-Item (Join-Path $root $old) (Join-Path $root $new) }
tModule — AI Agent Guide

> Style: [`STYLEGUIDE.md`](../STYLEGUIDE.md) · Algorithm: [`Docs/Export.md`](../Docs/Export.md) — эталон алгоритма (конвейер, все пути, именование листов, инварианты) · Contract: [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md) · Механика печати: [`RevitUtils/AGENTS.md`](../RevitUtils/AGENTS.md)

Экспорт активного документа в PDF/DWG/NWC/IFC/DATA. Revit-механика — только через `RevitUtils.Helpers` (frozen zone: править тела можно, удалять нельзя).

> **Алгоритм — контракт:** шаги, пути, имена файлов и инварианты зафиксированы в [`Docs/Export.md`](../Docs/Export.md). Не меняй их самовольно (см. «Запрет отката реализованного» в корневом `AGENTS.md`).

## Двухслойная архитектура (Service Layer)

| Слой | Папка | Отвечает за |
|------|-------|-------------|
| Оркестрация | `Core/`, `Processors/` | когда/почему: preflight, выбор процессора, инвариант «нет частичного успеха», классификация ошибок |
| Механика | `Services/`, `Infrastructure/` | как: пакетная печать, merge, принтеры, размеры бумаги, WinSpool P/Invoke |

Правило: логика повторяется в 2+ процессорах → в `Services/`; используется одним вызывающим → остаётся в процессоре (без over-abstraction). Примеры уже извлечённого: `SheetExportService.ExportSheets` (общая для PDF/DWG), `SheetExportService.BuildIncompleteBatchMessage`, `SheetProcessorBase.CreateTempDirectory`.

## Поток выполнения

```
TaskExecutor (Worker) ─┐
ExportCommandHandler ──┴→ ExportCoordinator.Export → CanExport → IExportProcessor.Execute
```

- **Worker (headless):** `WorkerBridge/TaskExecutor` — `OpenAndActivateDocument` + `LinkHelper.ManageDocumentLinks` (секция + невыгруженные связи) → `ExportRequest.FromRevitPath` → `ExportCoordinator.Export`. `IsFreshOutputAvailable` — пропуск повторного экспорта, если output новее RVT и ≤30 дней.
- **Интерактив:** ribbon-кнопки PDF/DWG/NWC/IFC/DATA → `ExportCommandHandler` напрямую (без Worker).
- **Preflight (`CanExport`):** валидный документ, есть элементы; для PDF/DWG — есть листы. Ошибка до процессора → `ExportResult.Failure` с текстом причины.

## Структура

| Файл | Роль |
|------|------|
| `Core/ExportCoordinator.cs` | Preflight (`CanExport`) → выбор процессора по `ExportType` → единый try/catch |
| `Core/ExportRequest.cs` | `FromRevitPath` (Worker): `BaseDirectory`/`SectionName` (`DirectoryLocator.GetBaseDirectory`), `ExportDirectory`/`OutputFilePath` (DWG — подпапка `{RevitFileName}`), `IsColorEnabled = SectionName != "STR"`, `IsFreshOutputAvailable` (≤ 30 дней). `FromDocument` (интерактив): база/секция и имя файла — от пути центральной модели; недоступен — от локального пути |
| `Core/ExportResult.cs` | `Success(path)` = полное выполнение; `Failure(message)` — частичного успеха не существует |
| `Core/IExportProcessor.cs` | Контракт процессора + `ExportType` (Pdf/Dwg/Nwc/Ifc/Data) |
| `Processors/SheetProcessorBase.cs` | Общий `Execute` листовых форматов: EnsureCreated выходной папки → `GetSheetModels` → `ExportCore`; `CreateTempDirectory` (`%TEMP%/RBF-{GUID}`) |
| `Processors/PrinterPdfProcessor.cs` | PDF: очередь виртуальных принтеров → группы форматов → печать листов → merge (iTextSharp) → `{Base}/03_PDF/{RevitFileName}.pdf` |
| `Processors/DwgExportProcessor.cs` | DWG: экспорт в temp → `FileHelper.MoveFiles` в `{Base}/02_DWG/{RevitFileName}/` при полном наборе |
| `Processors/NwcExportProcessor.cs` | NWC через `NwcViewService` (3D-вид) → `{Base}/05_NWC/{RevitFileName}.nwc` |
| `Processors/IfcExportProcessor.cs` | IFC2x3 в транзакции → `{Base}/07_IFC/{RevitFileName}.ifc` |
| `Processors/DataExportProcessor.cs` | Markdown-снимок элементов → `{Base}/08_DATA/{RevitFileName}.md` |
| `Services/SheetExportService.cs` | `ExportSheets` — пакетный цикл листов (стоп на первой ошибке, ошибки в `Errors` + лог), `BuildIncompleteBatchMessage` |
| `Services/PdfFilesMerger.cs` | Merge PDF по порядку Project Browser, закладки `ExportName` |
| `Services/NwcViewService.cs` | 3D-вид для NWC (reuse при точном совпадении имени, cleanup при неудаче) |
| `Services/ElementDataExporter.cs`, `ElementDataAggregator.cs` | DATA: категории → (категория, тип) → параметры, Markdown |
| `Infrastructure/VirtualPrinterQueue.cs` | Мьютексы `Global\VirtualPrinter{Имя}`, случайный старт сканирования, ожидание 5 мин |
| `Infrastructure/SheetFormatGrouper.cs` | ГОСТ/ISO A0–A4 + удлинённые, допуск 3 мм, группы (формат, ориентация) |
| `Infrastructure/PrintSettingsManager.cs`, `PaperSizeManager.cs` | Настройка печати и размера бумаги принтера |
| `Infrastructure/Printers/` | `VirtualPrinterBase` (реестр: `Initialize`/`ResetToDefaults`), PDF24, PDFCreator |
| `Infrastructure/Native/PrinterApiWrapper.cs` | WinSpool P/Invoke |

## Документы

| Документ | Содержание |
|----------|-----------|
| [`Docs/Export.md`](../Docs/Export.md) | Алгоритм-контракт: входные точки, preflight, конвейер, стандарт имени листа, **все пути** (секции, папки, temp, логи, TaskFile/ResultFile), инварианты, essentials PDF/DWG/NWC/IFC/DATA |
| [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md) | TaskFile/ResultFile XML, fresh skip, headless startup, `/language RUS` |
| [`RevitUtils/AGENTS.md`](../RevitUtils/AGENTS.md) | Механика печати (`SheetPrintHelper`), frozen zone |

## Добавить формат

1. `ExportType` + `IExportProcessor` в `Processors/`.
2. `AppServices.Initialize()` (хост) + `DirectoryLocator.TryGetExportFolderName` (папка `NN_XXX`).
3. Ribbon-кнопка в `RevitBIMFusion/Infrastructure/Ui/RibbonPanelBuilder.cs` + dispatched command, если нужен интерактив.
4. Обновить [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md), [`Docs/Export.md`](../Docs/Export.md) и этот документ.
5. Сборка `Debug.R19`, `Debug.R23`, `Debug.R26`.

## Логирование

- Идентификация листа — только `SheetNumber`. Per-sheet Warning/Error при сбое (`Sheet {номер}: {причина}`).
- Проверка settle UI перед PDF: `PumpNativeUi` (100 мс, до 100 циклов при неуспехе) в `ViewHelper`; см. [`Docs/TODO.md`](../Docs/TODO.md).
- Детали цикла — через `StringBuilder`, один `Log*` (STYLEGUIDE).
- `ViewHelper.LogSheetViewportDiagnostics` — только Warning при пустом листе (без перечисления имён видов).
- Пути логов — `Logs/{КОМАНДА}/{RevitFileName} {Команда}.log` (см. `Docs/Export.md` → «Все пути»).
