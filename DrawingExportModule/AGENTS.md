# DrawingExportModule — Руководство по AI-агенту

> Стиль: [`STYLEGUIDE.md`](../STYLEGUIDE.md) · Алгоритм: [`Docs/Export.md`](../Docs/Export.md) (конвейер, пути, именование листов, инварианты) · Контракт: [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md) · Механика печати: [`RevitUtils/AGENTS.md`](../RevitUtils/AGENTS.md)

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
ExportCommandHandler ──┴→ ExportCoordinator.Export → CannotExport → IExportProcessor.Execute
                              └→ ResultFileMapper.FromExport → XML (Worker) / TaskDialog (ribbon)
```

Входные точки (интерактив / headless / fresh skip), preflight и конвейер — эталон в [`Docs/Export.md` → «Входные точки», «Preflight», «Конвейер»](../Docs/Export.md); здесь не дублируются.

## Структура

| Файл | Роль |
|------|------|
| `Core/ExportCoordinator.cs` | Preflight (`CannotExport`) → выбор процессора по `ExportType` → единый try/catch |
| `Core/ExportRequest.cs` | `FromRevitPath` (Worker) и `FromDocument` (интерактив): база/секция/имя — один путь (`FromDocument` берёт central или `PathName`); имя = стем без `_{пользователь}`; `{relative}` после папки формата, см. [`Docs/Export.md`](../Docs/Export.md); `ExportDirectory`/`OutputFilePath` (канонический файл формата), `IsColorEnabled = SectionName != "STR"`, `IsFreshOutputAvailable` (≤ 30 дней; файловые форматы — все объявленные расширения, DATA = `.md`+`.txt`; DWG — маркер + все `*.dwg` в каталоге модели) |
| `Core/ExportResult.cs` | `Success(path)` = полное выполнение; `Failure(message)` — частичного успеха не существует |
| `Core/IExportProcessor.cs` | Контракт процессора + `ExportType` (Pdf/Dwg/Nwc/Ifc/Data) |
| `Processors/SheetProcessorBase.cs` | Общий `Execute` листовых форматов: EnsureCreated выходной папки → `GetSheetModels` → `ExportCore`; `CreateTempDirectory` (`%TEMP%/RBF-{GUID}`) |
| `Processors/PrinterPdfProcessor.cs` | PDF: очередь виртуальных принтеров → группы форматов → печать листов → merge (iTextSharp) → `{Base}/03_PDF/{RevitFileName}.pdf` |
| `Processors/DwgExportProcessor.cs` | DWG: прямой экспорт сохраняет абсолютные ссылки на картинки; первая ошибка → остановка → `FileCleaner.TryDeleteDirectory` для всей итоговой папки; fresh skip требует `.rbf-dwg-export-complete`; причины и ограничения — `Docs/Export.md` |
| `Processors/NwcExportProcessor.cs` | NWC через `NwcViewService` (3D-вид) → `{Base}/05_NWC/{RevitFileName}.nwc` |
| `Processors/IfcExportProcessor.cs` | IFC2x3 в транзакции → `{Base}/07_IFC/{RevitFileName}.ifc` |
| `Processors/DataExportProcessor.cs` | Сначала ФОП (`ProjectParameterFopExporter`) → `{Base}/08_DATA/{RevitFileName}.txt`, затем Markdown: листы `GetSheetModels` (Project Browser) + снимок элементов → `{RevitFileName}.md` |
| `Services/SheetExportService.cs` | `ExportSheets` — пакетный цикл листов (стоп на первой ошибке, ошибки в `Errors` + лог), `BuildIncompleteBatchMessage` |
| `Services/PdfFilesMerger.cs` | Merge PDF в порядке `GetSheetModels` (Project Browser / `SheetBrowserSorter`), закладки `ExportName` |
| `Services/NwcViewService.cs` | 3D-вид для NWC (reuse при точном совпадении имени, cleanup при неудаче) |
| `Services/ElementDataExporter.cs` | DATA: таблица листов `GetSheetModels` + категории → (категория, тип) → параметры, Markdown |
| `Infrastructure/VirtualPrinterQueue.cs` | Мьютексы `Global\VirtualPrinter{Имя}`, случайный старт сканирования, ожидание 5 мин |
| `Infrastructure/SheetFormatGrouper.cs` | ГОСТ/ISO A0–A4 + удлинённые, допуск 3 мм, группы (формат, ориентация) |
| `Infrastructure/PrintSettingsManager.cs`, `PaperSizeManager.cs` | Настройка печати и размера бумаги принтера |
| `Infrastructure/Printers/` | `VirtualPrinterBase` (реестр: `Initialize`/`ResetToDefaults`), PDF24, PDFCreator |
| `Infrastructure/Native/PrinterApiWrapper.cs` | WinSpool P/Invoke |

Механика печати (`SheetPrintHelper`, settle UI) — [`RevitUtils/AGENTS.md`](../RevitUtils/AGENTS.md); все пути и инварианты — [`Docs/Export.md`](../Docs/Export.md).

## Добавление формата

`ExportType` + процессор → `AppServices` → `DirectoryLocator` → ribbon/контракт → обновить документ. Полная процедура — [`Docs/Export.md` → «Форматы-потомки»](../Docs/Export.md); общий чеклист модулей — [`Docs/Architecture.md` → «Добавление нового модуля»](../Docs/Architecture.md#добавление-нового-модуля). Сборка — `Debug.R19`/`Debug.R23`/`Debug.R26` (см. [`CLAUDE.md` → Build](../CLAUDE.md#build)).

## Логирование

- Идентификация листа в логах/ошибках/ResultFile — только `SheetNumber` (`Sheet {номер}: {причина}`); контракт — [`Docs/Export.md` → «Стандарт имени листа»](../Docs/Export.md).
- Проверка settle UI перед PDF: `PumpNativeUi` (100 мс, до 100 циклов при неуспехе) в `ViewHelper`.
- Важные детали цикла — через `StringBuilder`, один `Log*` (STYLEGUIDE → Logging).
