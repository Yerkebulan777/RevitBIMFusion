# ExportModule Algorithm

> **Поток команды, контракты, техдолг:** [`ExportModule/AGENTS.md`](AGENTS.md)

---

## 1. Что делает каждый процессор

### `PrinterPdfProcessor` (все версии Revit, включая 2019)

> **Замена `PdfExportProcessor` (M2.6, готово 2026-06-16).** Вместо внутреннего PDF-экспорта Revit API (`PDFExportOptions`, `doc.Export`) используется **«Microsoft Print to PDF»** (встроен в Windows 10+) через нативный `doc.PrintManager.SubmitPrint(viewSheet)`.

- **Мотивация:** внутренний Revit PDF-экспорт (`doc.Export` с `PDFExportOptions`) приводил к перекрёстному загрязнению листов при параллельном экспорте из нескольких процессов Revit. Виртуальный принтер, обрабатывающий одновременные задания, путал выходные файлы.
- **Принтер:** «Microsoft Print to PDF» — встроен в Windows 10+. Не требует установки. На headless/CI-серверах без GUI — `SubmitPrint` бросает exception, `SheetExportService` логирует ошибку per-sheet.
- **Per-sheet печать:** для каждого листа — `doc.PrintManager.SelectNewPrintDriver(_config.PrinterName)` + `PrintToFileName` + `SubmitPrint(viewSheet)`. Temp файл в `%TEMP%` (или `_config.TempDirectory`) с GUID в имени для изоляции параллельных процессов.
- **Изоляция:** каждый лист → временный PDF с уникальным GUID (`{RevitFileName}_{Guid.NewGuid():N}_{SheetNumber}.pdf`) → склейка в итоговый PDF через **iTextSharp 5.5.13.5** (LGPL/MPL).
- **PDF merge:** `PdfMerger.Combine(items, outputPath, addBookmarks)` — `PdfCopy` склеивает все temp PDF, добавляет outline-закладки по номерам листов на первую страницу каждого листа.
- **Папка выхода:** `{BaseExportDirectory}\03_PDF`. Итоговый файл: `{RevitFileName}.pdf`.
- **Листы:** `SheetLoader.LoadForExport(doc)` (внутри `SheetProcessorBase.Execute`) — фильтр `CanBePrinted && !IsPlaceholder`.
- **Ошибки:** при ошибке печати листа экспорт продолжается (если `_config.ContinueOnError = true`), ошибки собираются через `SheetExportService.ExportSheets` → `ErrorCollector`. Возвращается `ExportResult.Failure(errors.ToStringWithSummary(...))` со списком всех упавших листов и количеством успешных.
- **Verify file:** `FileValidator.VerifyFileWithRetry(tempFile, logger, retries: 5, delayMs: 200)` — bounded retry для асинхронной записи драйвером принтера.
- **Cleanup:** временные PDF удаляются после успешной склейки (или при ошибке merge, если хотя бы один temp остался).
- **Конфигурация:** `PrinterPdfConfig` DTO (`ExportModule/Configuration/PrinterPdfConfig.cs`) — singleton через DI, defaults в свойствах, без `appsettings.json`.
- `ILogger<PrinterPdfProcessor>` через DI.
- **Совместимость:** `net47`/`net48`/`net8.0-windows` — `doc.PrintManager` доступен на всех целевых платформах; iTextSharp 5.5.x поддерживает все три TFM.

### `DwgExportProcessor`

- Папка выхода: `{BaseExportDirectory}\02_DWG\{RevitFileName}`.
- Листы: `SheetLoader.LoadForExport(doc)` → `SheetModelHelper.GetSortedSheetModels(doc, true, out _, out sheetErrors)`.
- Если `SheetName` отсутствует или пустой, это сразу ошибка экспорта листа. Ошибки листов собираются через `SheetExportService.ExportSheets` → `ErrorCollector`.
- На каждый лист: `doc.Export(exportDirectory, safeSheetName, [sheetId], DefaultDwgOptions)` с
  `DWGExportOptions` (Millimeter, ACIS, ACAD 2007, TrueColorPerView, HideReferencePlane, HideScopeBox, HideUnreferenceViewTags, MergedViews, SharedCoords, PreserveCoincidentLines).
- Ошибки per-sheet экспорта (`doc.Export == false` или exception) добавляются в общий `ErrorCollector`. При наличии ошибок DWG возвращает `Failure` с количеством успешно выгруженных листов и полным списком ошибок.
- `request.StopOnFirstError` (из `ExportRequest`) управляет break в per-sheet loop.
- ✅ `Thread.Sleep(100)` удалён (M1).
- ✅ `SpinWait` удалён (M1).
- Архивирование удалено: DWG-файлы остаются в папке результата.
- `ILogger<DwgExportProcessor>` через DI.

### `NwcExportProcessor`

- Папка выхода: `{BaseExportDirectory}\05_NWC`.
- ✅ `PrepareDocumentForNwcExport` удалён — CAD-импорты больше не удаляются (M0).
- `GetOrCreate3DView(doc, "3DNavisView")` — ищет существующий 3D-вид, иначе `View3D.CreateIsometric`. ✅ При ошибке экспорта созданный вид автоматически удаляется (M0.4).
- `Configure3DView` — `DetailLevel = Fine`, `DisplayStyle = ShadingWithEdges`, скрывает `OST_MassForm`/`OST_Lines`, элементы с именем, начинающимся с `#`. ✅ Пустые `catch` заменены на `logger.LogWarning` (M1).
- `NavisworksExportOptions` (`ExportScope = View`, `Coordinates = Shared`, `ConvertElementProperties`, `ExportRoomAsAttribute`, `DivideFileIntoLevels`, без `ExportRoomGeometry`/`ExportParts`/`ExportLinks`/`ExportUrls`).
- `ILogger<NwcExportProcessor>` через DI.

---

## 2. Контракты DTO

### `IExportProcessor` (`Core/IExportProcessor.cs`)
```csharp
public interface IExportProcessor
{
    ExportType  Type          { get; }   // Pdf | Dwg | Nwc
    string      FileExtension { get; }
    string      FolderName    { get; }
    ExportResult Execute(UIDocument uidoc, ExportRequest request);
    bool        CanExport(UIDocument uidoc);
}
```

### `ExportRequest` (immutable)
- `RevitFilePath`, `RevitFileName`, `BaseExportDirectory`, `OpenFolderAfterExport` (default `true`), `StopOnFirstError` (default `false`, собирать все ошибки).
- Только чтение — приватный конструктор, фабрика `static ExportRequest FromDocument(Document doc)`.
- **Историческое:** `UseColorForPdf` удалён в M2.6 (dead code после миграции PDF).

### `ExportResult` (immutable)
- `IsSuccess`, `Message`, `Duration`, `OutputPath`.
- Только чтение — приватный конструктор, фабрики `Success(outputPath, duration)`, `Failure(message)`.

### `PrinterPdfConfig` (singleton, M2.6)
- `PrinterName` (default `"Microsoft Print to PDF"`), `UseColor`, `PaperFormat` (enum: A0..A4, Letter, Tabloid), `Orientation` (Portrait, Landscape), `Dpi` (300), `ContinueOnError`, `TempDirectory` (null = `%TEMP%`), `AddBookmarks` (true), `MergeToOnePdf` (true).
- Defaults захардкожены в свойствах. Изменить — отредактировать инициализатор в `ExportModuleModule.RegisterServices` (одна строка, в коде).
- **Семантика fallback:** `PaperFormat` / `Orientation` / `Dpi` действуют как **fallback** для листов без TitleBlock или когда создание custom paper size не удалось. Реальный размер бумаги per-sheet определяется в `doc.PrintManager` через драйвер принтера.

---

## 3. Service Layer (ExportModule/Services/)

Вынесенная операционная логика, общая для нескольких процессоров. Следует принципу **code-structure**: оркестрация (бизнес-правила) остаётся в процессорах, механика (как делать операцию) — в сервисах.

### `ErrorCollector`

Замена `StringBuilder errors` с ad-hoc `AppendLine`. Единый формат сообщений, `HasErrors`, `ToStringWithSummary()`.
- Конструируется внутри `SheetExportService` (`new ErrorCollector()`) — не требует DI.
- Используется: `DwgExportProcessor`, `PrinterPdfProcessor` (через `SheetExportService`).

### `DirectoryService`

Централизованное создание папок с логгированием. Замена `Directory.CreateDirectory()` в каждом процессоре.
- `EnsureCreated(path)` → логирует создание, возвращает path для chaining.
- Используется: `SheetProcessorBase`, `NwcExportProcessor`.

### `SheetExportService`

Единый цикл итерации по листам с обработкой ошибок. Замена ручного `foreach (SheetModel sheet in sheets) { try { ... } catch { errors.AppendLine } }`.
- `ExportSheets(sheets, exportSheet, stopOnFirstError)` → `SheetExportBatchResult` со счётчиком успешных и `ErrorCollector`.
- Callback `Func<SheetModel, bool>`: процессор решает, ЧТО экспортировать; сервис — КАК итерировать и собирать ошибки.
- Используется: `DwgExportProcessor`, `PrinterPdfProcessor`.

### `FileValidator` (M2.6)

Проверка, что файл создан на диске, с bounded retry. Принтеры (особенно «Microsoft Print to PDF») пишут в файл асинхронно после возврата из `SubmitPrint` — между «SubmitPrint вернул true» и реальным появлением файла может пройти 100-500 мс.
- `VerifyFileWithRetry(filePath, logger, retries, delayMs)` → `true` если файл появился и его размер > 0.
- Используется: `PrinterPdfProcessor` после каждого `SubmitPrint`.

### `PdfMerger` (M2.6)

Склейка per-sheet PDF в один итоговый файл + добавление закладок по номерам листов. Использует **iTextSharp 5.5.13.5** (LGPL/MPL).
- `Combine(items, outputPath, addBookmarks)` → `bool` (успех merge).
- Per-sheet: `PdfReader` → `copy.GetImportedPage` → `copy.AddPage`. Закладки: `PdfOutline(root, PdfAction.GotoLocalPage(page, dest, null), title)` — только на первую страницу каждого листа.
- Удаляет старый выходной файл перед записью (iTextSharp не перезаписывает).
- Возвращает `false` если 0 страниц добавлено (итоговый файл удаляется).
- Используется: `PrinterPdfProcessor` после успешной печати всех листов.

---

## 4. Технические особенности

- **Универсальный код:** все процессоры компилируются на `net47`, `net48` и `net8.0-windows`. PDF **больше не требует `#if !REVIT2019`** — `doc.PrintManager` + iTextSharp работают на всех TFM.
- **Транзакции:** NWC открывает свои; DWG/PDF — без транзакций.
- **Идемпотентность:** повторный запуск перезапишет существующий PDF/DWG/NWC результат.
- **Большие проекты:** `NwcExportProcessor.CanExport()` проверяет только `e.Category != null` (без вызова `get_Geometry`). `PrinterPdfProcessor.CanExport()` — через `ViewHelper.HasSheets(doc)`.
- **Иммутабельность:** `ExportRequest` и `ExportResult` — readonly после создания.
- **Ошибки для Telegram:** процессоры агрегируют ошибки через `ErrorCollector` и передают их через `ExportResult.Failure(message)`. `BimTaskExecutor` уже конвертирует `result.Message` в `ResultFile.Failed(...)`, поэтому Telegram Bot получает тот же текст. Полный поток — [`WorkerBridge/ALGORITHM.md → Ошибки экспорта для Telegram`](../WorkerBridge/ALGORITHM.md).
- **Конфигурация PDF:** `PrinterPdfConfig` (singleton, в коде). Defaults в свойствах. Изменить — одна строка в `ExportModuleModule.RegisterServices`.

### Правило накопления ошибок экспорта

- `SheetName == null`, пустая строка или строка из пробелов — блокирующая ошибка для экспорта листов. Такой лист не должен попасть в PDF/DWG export set.
- Ошибка по `SheetName` добавляется в общий `ErrorCollector` с контекстом листа, минимум `SheetNumber`, чтобы Telegram Bot мог показать пользователю, какой лист нужно исправить.
- Нельзя возвращать только первую ошибку, если можно собрать остальные ошибки той же операции. Процессор должен накопить сообщения в `ErrorCollector`, затем вернуть один `ExportResult.Failure(errors.ToStringWithSummary(...))`.
- Для DWG per-sheet ошибки `doc.Export == false` и исключения по отдельным листам добавляются в тот же `ErrorCollector`. Итоговое сообщение содержит количество успешно выгруженных листов и полный список ошибок.
- Для PDF ошибки печати конкретного листа (File.Exists false, принтер не отвечает, файл заблокирован) добавляются в тот же `ErrorCollector`. Экспорт продолжается с остальными листами (если `_config.ContinueOnError = true`).

### Особенности `PrinterPdfProcessor`

- **Изоляция параллельных процессов:** каждый временный PDF имеет GUID в имени файла. Разные процессы Revit пишут в разные файлы → принтер не путает выходные данные.
- **Принтер не установлен:** `SubmitPrint` бросает exception → `SheetExportService` логирует warning → результат per-sheet = false → экспорт падает с понятным сообщением (если `ContinueOnError = true` — все листы failed → `Result.Failure("No sheets printed")`).
- **Cleanup:** временные файлы удаляются после успешной склейки. При ошибке merge — temp файлы остаются (можно вручную найти по GUID в имени).
- **iTextSharp (LGPL/MPL):** склейка и добавление закладок. NuGet: `iTextSharp 5.5.13.5`. Требует сохранения LGPL-лицензии при распространении (динамическая линковка, без модификации исходников — выполнено).

---

## 5. Миграция: PdfExportProcessor → PrinterPdfProcessor (M2.6, ✅ 2026-06-16)

Старый `PdfExportProcessor` (Revit internal API через `PDFExportOptions`, `doc.Export`) **полностью удалён**:
- `ExportModule/Processors/PdfExportProcessor.cs` — удалён
- `ExportModule/Commands/PdfExportCommandHandler.cs` — удалён
- `RevitBIMFusion/Commands/Dispatched/PdfDispatchedCommand.cs` — удалён
- `ExportRequest.UseColorForPdf` — удалён (dead code)
- `ExportRequest.StopOnFirstError` — **оставлен** (используется `DwgExportProcessor`)

Новый `PrinterPdfProcessor` создан и подключён:
- `ExportModule/Processors/PrinterPdfProcessor.cs` — основной процессор (~250 строк)
- `ExportModule/Commands/PrinterPdfHandler.cs` — handler
- `RevitBIMFusion/Commands/Dispatched/PrinterPdfCommand.cs` — dispatched (без `#if !REVIT2019`)
- `ExportModule/Services/FileValidator.cs` — verify с bounded retry
- `ExportModule/Services/PdfMerger.cs` — склейка через iTextSharp + закладки
- `ExportModule/Configuration/PrinterPdfConfig.cs` — DTO конфига (singleton, defaults в коде)

**Ключевые архитектурные решения:**
1. **Принтер** — «Microsoft Print to PDF» (встроен в Windows 10+, не требует установки/COM). Не рассматривали PDFCreator (COM overhead, требует установки), PDF24 (registry + CLI), BullZip (лицензия).
2. **PDF merge** — iTextSharp 5.5.13.5 (LGPL/MPL, net47+). PDFsharp 5.x **не существует** на nuget.org (только 6.x для net6+), поэтому отказались от PDFsharp.
3. **Конфиг в коде** — по решению PM, без `appsettings.json`. Defaults в свойствах `PrinterPdfConfig`, переопределение через инициализатор в `ExportModuleModule.RegisterServices`.
4. **Без `WinSpool P/Invoke` / format grouping** — отложено (YAGNI, см. M2.6‑followup в ROADMAP).

**Smoke-test в реальном Revit** (требует R19+ инсталла) — не выполнено в рамках этой итерации. Проверить:
1. Открыть проект с листами A3.
2. Нажать кнопку «PDF» на риббоне.
3. Убедиться, что `~/Documents/<project>/Export/03_PDF/<project>.pdf` создан.
4. Открыть PDF — проверить, что закладки по номерам листов работают.
