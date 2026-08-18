# ExportModule — AI Agent Guide

> [`STYLEGUIDE.md`](../STYLEGUIDE.md) · Контракт с очередью: [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md) · Механика печати: [`RevitUtils/AGENTS.md`](../RevitUtils/AGENTS.md)

Экспорт активного документа в PDF/DWG/NWC/IFC/DATA. Revit-механика — только через `RevitUtils.Helpers` (frozen zone: править тела можно, удалять нельзя).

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

## Процессоры

| Type | Processor | Выход |
|------|-----------|-------|
| PDF | `PrinterPdfProcessor` | `03_PDF/{RevitFileName}.pdf` |
| DWG | `DwgExportProcessor` | `02_DWG/{RevitFileName}/*.dwg` |
| NWC | `NwcExportProcessor` | `05_NWC/{RevitFileName}.nwc` |
| IFC | `IfcExportProcessor` | `07_IFC/{RevitFileName}.ifc` |
| DATA | `DataExportProcessor` | `08_DATA/{RevitFileName}.md` |

PDF/DWG — наследники `SheetProcessorBase` (листовые); NWC/IFC/DATA — `IExportProcessor` напрямую (без листов, `Execute` переопределён полностью).

## Контракты

- `ExportRequest` — из пути RVT (`FromRevitPath`): `BaseDirectory`/`SectionName` через `DirectoryLocator.GetBaseDirectory`, `IsColorEnabled = SectionName != "STR"`.
- `ExportRequest.ExportDirectory` — DWG: `{Base}/02_DWG/{RevitFileName}`, остальные: `{Base}/{папка}`. `OutputFilePath` — `{ExportDirectory}/{RevitFileName}.{ext}` (для не-листовых форматов; создаёт папку).
- `ExportResult` — `Success(path)` = полное выполнение; `Failure(message)` = частичный успех не существует.
- `SheetExportBatchResult(Total, Success, IsFailed, Errors, ErrorCount)` — структурированный результат пакета.

## Директории и секции (CommonUtils/DirectoryLocator)

| Код | Папка | Секция (ключ в пути) | ISO-код |
|-----|-------|---------------------|---------|
| PDF | `03_PDF` | `_AR`, `_AS`, `_APT` | ARC |
| DWG | `02_DWG` | `_OV`, `_VK`, `_OViK`, `_OVIK` | MEP |
| NWC | `05_NWC` | `_KJ`, `_KR`, `_KG` | STR |
| IFC | `07_IFC` | `_EOM`, `_EM` | ELE |
| DATA | `08_DATA` | `_PS`, `_SS` | ELV |
| — | — | не найдено | BIM |

`GetBaseDirectory` ищет ключ секции вверх по родителям пути RVT; не найдено → папка самого RVT. STR-секция печатается без цвета (`IsColorEnabled = false`).

## Именование и идентификация

- Имя файла листа: `StringHelper.BuildSheetExportName` → `"{RevitFileName} - Лист-{№} - {Имя}"`, очистка `GetSafeFileName` (Windows/Autodesk-символы `,;=`, управляющие, Format/Surrogate), максимум **125** символов (обрезка по последнему пробелу + `...`); префикс `RevitFileName` > 25 символов игнорируется.
- Идентификация листа в файлах/закладках/ошибках/логах — **только `SheetNumber`**.
- Валидные листы (`SheetModelHelper.GetSheetModels`): видимы в текущей Browser Organization, `CanBePrinted`, не placeholder, есть title block, номер < 1000, группа без `#`. `OrderByBrowser` — порядок Project Browser (или SheetNumber+Name).

## Общие инварианты (листовые форматы)

- **Нет частичного успеха:** `printed/exported != valid` → `failed` **до** merge/переноса. Текст «X из Y валидных» + причины — `SheetExportService.BuildIncompleteBatchMessage` (общий для PDF/DWG; PDF добавляет список ненапечатанных листов через details).
- `SheetExportService.ExportSheets` — стоп на первой ошибке листа.
- `TempFilePath` выставляется только после успешного `FileValidator.VerifyFileWithRetry` (существует, не пуст, разблокирован).
- Temp-каталоги: `SheetProcessorBase.CreateTempDirectory` → `%TEMP%` пользователя, **уникальны на запуск** (GUID в имени): PDF и DWG — `{Temp}/{RevitFileName}-{Guid}`; файлы внутри уникальны по номеру листа. Уникальность каталога исключает пересечение с leftover от прошлого сбоя (PDF: Revit «The files already exist!», лог S9 ОРС04).

## PDF essentials

- **Очереди принтеров** (`VirtualPrinterQueue`): установленные `PDF24` (0), `PDF24-N`, опционально `PDFCreator`; мьютекс `Global\VirtualPrinter{Имя}` на принтер; случайный старт сканирования; ожидание 5 мин; `AbandonedMutexException` обрабатывается. Нет принтеров → `failure`.
- **Пре-печать листа** (`SheetPrintHelper`, RevitUtils): refresh viewport views → activate sheet → `TitleBlockHelper.TryPrepareSheetLayout` (hide элементов/viewports с overlap с bbox title block < 50%) → один `Regenerate` → `TryZoomToRectangle` / `TryZoomSheetNative` → удалить target если существует → `SubmitPrint`.
- **Форматы** (`SheetFormatGrouper`): ГОСТ/ISO A0–A4 + удлинённые (A1x3…A4x9), допуск 3 мм, неизвестные — `Custom {W} x {H}`; группы по (формат, ориентация); размер бумаги в принтере — `PaperSizeManager.GetOrCreatePaperSize`; `PrintSettingsManager.SetupPrintSetting` (ориентация/размер/цвет).
- Первая ошибка группы — **конец выполнения**: остальные группы не печатаются, merge не вызывается.
- **Merge** (`PdfFilesMerger`, iTextSharp): закладки по `SheetNumber` (первая страница листа), порядок — Project Browser; перед merge один лог `PDF merge order…` (`[i/n] Sheet {номер}`, детали через StringBuilder); после успеха — `PDF done: {Merged}/{Total} sheets`; raster quality `Medium`; при неполном/упавшем merge — удаление output и failure с причиной (`itextsharp` не загружена → отдельный текст про AssemblyResolver).
- `AssemblyResolver` (RevitUtils/Hosting) резолвит `itextsharp`/зависимости из папки add-in (Revit LoadFrom) — ставится до `AppServices.Initialize()`.

## DWG essentials

- Опции: ACIS, `TrueColorPerView`, R2007, TargetUnit mm, `MergedViews`, `HideReferencePlane`, `SharedCoords` и др. (`_defaultDwgOptions`).
- Инвариант: перенос в `02_DWG/{RevitFileName}/` только при полном наборе (`FileHelper.MoveFiles`, `*.dwg`); иначе `failed` до MoveFiles.
- Temp-каталог удаляется в `finally`.

## NWC essentials

- `NwcViewService`: 3D-вид `3DNavisView` — переиспользуется (Levenshtein-похожесть имени > 0.5) или создаётся; конфигурация: `Fine` + `ShadingWithEdges`, скрытие категорий Mass/Lines и элементов с префиксом `#`; при неудаче созданный вид удаляется (`CleanupFailedExport`).
- Опции: `ExportScope.View`, `Coordinates.Shared`, `ConvertElementProperties`, `ExportRoomAsAttribute`, `DivideFileIntoLevels` (Room/Links/Urls/Parts — off).
- Проверка файла — `FileValidator.Verify`.

## IFC essentials

- `IFC2x3` — максимальная совместимость R19–R26; `ExportBaseQuantities=false`, `WallAndColumnSplitting=false`.
- **Требует открытой транзакции** — иначе `ModificationOutsideTransactionException` (в отличие от DWG/NWC/PDF).

## DATA essentials

- `ElementDataExporter` + `ElementDataAggregator`: фильтруемые категории, группировка по (категория, тип), имена параметров; Markdown `# Element Data Export` + `export_time` (UTC); размер файла — в лог.

## Структура

```
Core/            ExportCoordinator, ExportRequest, ExportResult, IExportProcessor/ExportType
Processors/      SheetProcessorBase, PrinterPdfProcessor, DwgExportProcessor, Nwc/Ifc/Data
Services/        SheetExportService, PdfFilesMerger, NwcViewService, ElementDataExporter/Aggregator
Infrastructure/  VirtualPrinterQueue, SheetFormatGrouper, PrintSettingsManager, PaperSizeManager,
                 Printers/ (VirtualPrinterBase, Pdf24VirtualPrinter, PdfCreatorVirtualPrinter), Native/ (WinSpool P/Invoke)
```

Принтеры настраиваются через реестр (`VirtualPrinterBase.Initialize/ResetToDefaults`); `ResetToDefaults` — в `finally` после печати.

## Добавить формат

1. `ExportType` + `IExportProcessor` в `Processors/`.
2. `AppServices.Initialize()` (хост) + `DirectoryLocator.TryGetExportFolderName` (папка `NN_XXX`).
3. Ribbon-кнопка в `RevitBIMFusion/Infrastructure/Ui/RibbonPanelBuilder.cs` + dispatched command, если нужен интерактив.
4. Обновить [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md) и этот документ.
5. Сборка `Debug.R19`, `Debug.R23`, `Debug.R26`.

## Логирование

- Идентификация листа — только `SheetNumber`. Per-sheet Warning/Error при сбое (`Sheet {номер}: {причина}`).
- Детали цикла — через `StringBuilder`, один `Log*` (STYLEGUIDE).
- `ViewHelper.LogSheetViewportDiagnostics` — только Warning при пустом листе (без перечисления имён видов).
