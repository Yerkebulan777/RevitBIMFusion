# ExportModule Algorithm

> **Поток команды, контракты, техдолг:** [`ExportModule/AGENTS.md`](AGENTS.md)

---

## 1. Что делает каждый процессор

### `PrinterPdfExportProcessor` (все версии Revit, включая 2019)

> **Замена `PdfExportProcessor`.** Вместо внутреннего PDF-экспорта Revit API (`PDFExportOptions`, `doc.Export`) используется **PDFCreator (pdfforge)** — виртуальный PDF-принтер с программным управлением через COM/.NET API.

- **Мотивация:** внутренний Revit PDF-экспорт (`doc.Export` с `PDFExportOptions`) приводил к перекрёстному загрязнению листов при параллельном экспорте из нескольких процессов Revit. Виртуальный принтер, обрабатывающий одновременные задания, путал выходные файлы.
- **Принтер:** [PDFCreator от pdfforge](https://www.pdfforge.org/pdfcreator/) — бесплатный, с COM/.NET API для программного управления. Пользователь устанавливает самостоятельно.
- **Фоновая печать (критическое требование):** вся печать выполняется полностью в фоне — ни одного диалогового окна, окна сохранения, окна прогресса. PDFCreator работает в режиме **Autosave** (без UI). Если принтер показывает хотя бы одно окно — это баг.
- Метод: каждый лист печатается отдельно через `System.Drawing.Printing.PrintDocument` на **PDFCreator**. Управление настройками через COM API (`PdfCreatorComWrapper`): `UseAutosave=1`, `ColorModel`, `Dpi`, `Compression`, `FileNameTemplate=<Guid>`.
- Изоляция: каждый лист → временный PDF с уникальным GUID → склейка в итоговый PDF через **PDFsharp**.
- Папка выхода: `{BaseExportDirectory}\03_PDF`.
- Листы: `SheetModelHelper.GetSortedSheetModels(doc, true, out _, out sheetErrors)` — фильтр `CanBePrinted && !IsPlaceholder`.
- Склейка: все временные PDF объединяются в один `{RevitFileName}.pdf`. Добавляются закладки (bookmarks) по номерам листов.
- COM-управление: `PdfCreatorComWrapper` (обёртка над COM `PDFCreator.JobQueue`) — инициализация, настройка Autosave профиля, `WaitForJob` с таймаутом, освобождение COM-объекта.
- Ошибки: при ошибке печати листа экспорт продолжается (если `ContinueOnError = true`), ошибки собираются в `StringBuilder`. Возвращается `ExportResult.Failure(errors.ToString())` со списком всех упавших листов.
- Проверка наличия: `CanExport()` проверяет `Type.GetTypeFromProgID("PDFCreator.JobQueue")`. Если COM не найден — PDF-экспорт недоступен.
- Настройки: `appsettings.json` → секция `PdfExport` (PrinterName, UseColor, DPI, Orientation, Compression, ComTimeoutSeconds и т.д.).
- `File.Exists` проверка:
  - После печати каждого листа: поиск `{guid}.pdf` с bounded retry (3 попытки по 500ms) и fallback (`(1)`, `(2)` суффиксы, поиск новых файлов в папке).
  - После склейки: `File.Exists(outputPath)` — финальная проверка.
- `ILogger<PrinterPdfExportProcessor>` через DI.
- Совместимость: `net47`/`net48` — COM встроен; `net8.0-windows` — `System.Drawing.Common` + COM interop ✅

### `DwgExportProcessor`

- Папка выхода: `{BaseExportDirectory}\02_DWG\{RevitFileName}`.
- Листы: `SheetModelHelper.GetSortedSheetModels(doc, true, out _, out sheetErrors)`.
- Если `SheetName` отсутствует или пустой, это сразу ошибка экспорта листа. Ошибки листов собираются через `StringBuilder` и возвращаются в `ExportResult.Failure(...)`.
- На каждый лист: `doc.Export(exportDirectory, safeSheetName, [sheetId], DefaultDwgOptions)` с
  `DWGExportOptions` (Millimeter, ACIS, ACAD 2007, TrueColorPerView, HideReferencePlane, HideScopeBox, HideUnreferenceViewTags, MergedViews, SharedCoords, PreserveCoincidentLines).
- Ошибки per-sheet экспорта (`doc.Export == false` или exception) добавляются в общий `StringBuilder`. При наличии ошибок DWG возвращает `Failure` с количеством успешно выгруженных листов и полным списком ошибок.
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
- `RevitFilePath`, `RevitFileName`, `BaseExportDirectory`, `OpenFolderAfterExport` (default `true`).
- Только чтение — приватный конструктор, фабрика `static ExportRequest FromDocument(Document doc)`.

### `ExportResult` (immutable)
- `IsSuccess`, `Message`, `Duration`, `OutputPath`.
- Только чтение — приватный конструктор, фабрики `Success(outputPath, duration)`, `Failure(message)`.

---

## 3. Service Layer (ExportModule/Services/)

Вынесенная операционная логика, общая для нескольких процессоров. Следует принципу **code-structure**: оркестрация (бизнес-правила) остаётся в процессорах, механика (как делать операцию) — в сервисах.

### `ErrorCollector`

Замена `StringBuilder errors` с ad-hoc `AppendLine`. Единый формат сообщений, `HasErrors`, `ToStringWithSummary()`.
- Конструируется внутри `SheetExportService` (`new ErrorCollector()`) — не требует DI.
- Используется: `DwgExportProcessor` (через `SheetExportService`).

### `DirectoryService`

Централизованное создание папок с логгированием. Замена `Directory.CreateDirectory()` в каждом процессоре.
- `EnsureCreated(path)` → логирует создание, возвращает path для chaining.
- Используется: `BaseSheetExportProcessor`, `NwcExportProcessor`.

### `SheetExportService`

Единый цикл итерации по листам с обработкой ошибок. Замена ручного `foreach (SheetModel sheet in sheets) { try { ... } catch { errors.AppendLine } }`.
- `ExportSheets(sheets, exportSheet, stopOnFirstError)` → `SheetExportBatchResult` со счётчиком успешных и `ErrorCollector`.
- Callback `Func<SheetModel, bool>`: процессор решает, ЧТО экспортировать; сервис — КАК итерировать и собирать ошибки.
- Используется: `DwgExportProcessor`.

---

## 4. Технические особенности

- **Универсальный код:** все процессоры компилируются на `net47`, `net48` и `net8.0-windows`. PDF больше не требует `#if !REVIT2019` — `System.Drawing.Printing` доступен на всех целевых платформах.
- **Транзакции:** NWC открывает свои; DWG/PDF — без транзакций.
- **Идемпотентность:** повторный запуск перезапишет существующий PDF/DWG/NWC результат.
- **Большие проекты:** `NwcExportProcessor.CanExport()` проверяет только `e.Category != null` (без вызова `get_Geometry`). `PrinterPdfExportProcessor.CanExport()` — через `ViewHelper.HasSheets(doc)`.
- **Иммутабельность:** `ExportRequest` и `ExportResult` — readonly после создания.
- **Ошибки для Telegram:** процессоры агрегируют ошибки через `ErrorCollector` и передают их через `ExportResult.Failure(message)`. `BimTaskExecutor` уже конвертирует `result.Message` в `ResultFile.Failed(...)`, поэтому Telegram Bot получает тот же текст. Полный поток — [`WorkerBridge/ALGORITHM.md → Ошибки экспорта для Telegram`](../WorkerBridge/ALGORITHM.md).
- **Конфигурация:** настройки PDF-принтера читаются из `appsettings.json` (секция `PdfExport`) или используются hardcoded defaults при отсутствии файла.

### Правило накопления ошибок экспорта

- `SheetName == null`, пустая строка или строка из пробелов — блокирующая ошибка для экспорта листов. Такой лист не должен попадать в PDF/DWG export set.
- Ошибка по `SheetName` добавляется в общий `StringBuilder` с контекстом листа, минимум `SheetNumber`, чтобы Telegram Bot мог показать пользователю, какой лист нужно исправить.
- Нельзя возвращать только первую ошибку, если можно собрать остальные ошибки той же операции. Процессор должен накопить сообщения в `StringBuilder`, затем вернуть один `ExportResult.Failure(errors.ToString())`.
- Для DWG per-sheet ошибки `doc.Export == false` и исключения по отдельным листам добавляются в тот же `StringBuilder`. Итоговое сообщение должно содержать количество успешно выгруженных листов и полный список ошибок.
- Для PDF ошибки печати конкретного листа (File.Exists false, принтер не отвечает, файл заблокирован) добавляются в тот же `StringBuilder`. Экспорт продолжается с остальными листами (если `ContinueOnError = true`).

### Особенности PrinterPdfExportProcessor

- **Изоляция параллельных процессов:** каждый временный PDF имеет GUID в имени файла. Разные процессы Revit пишут в разные файлы → принтер не путает выходные данные.
- **Fallback имени файла:** принтер может добавить суффикс `(1)`, `(2)` к имени временного файла. Поиск: `{guid}*.pdf` → маска → первый существующий.
- **Cleanup:** временные файлы удаляются после успешной склейки в итоговый PDF.
- **PDFsharp (MIT):** склейка и добавление закладок. NuGet: `PDFsharp`.

### Поддерживаемые форматы бумаги

PDF-принтер использует настройки из конфига. Доступные параметры (будут расширяться):
- PaperFormat: `Default`, `A4`, `A3`, `Letter`, `Tabloid` и т.д.
- Orientation: `Auto`, `Portrait`, `Landscape`
- Color: `true` (цветной) / `false` (ч/б)
- DPI: `300` (default), `150`, `600`

## 4. Миграция: PdfExportProcessor → PrinterPdfExportProcessor

Старый `PdfExportProcessor` (Revit internal API через `PDFExportOptions`, `doc.Export`) **полностью удалён**:
- `ExportModule/Processors/PdfExportProcessor.cs` — удалён
- `ExportModule/Commands/PdfExportCommandHandler.cs` — удалён
- `RevitBIMFusion/Commands/Dispatched/PdfDispatchedCommand.cs` — удалён
- `ExportRequest.UseColorForPdf` — удалён (заменён на `PdfExport.UseColor` в конфиге)
- `ExportRequest.StopOnFirstError` — удалён (заменён на `PdfExport.ContinueOnError` в конфиге)
- `ExportType.Pdf` — удалён из enum (заменён новым процессором с тем же типом)

Новый `PrinterPdfExportProcessor` создан:
- `ExportModule/Processors/PrinterPdfExportProcessor.cs`
- `ExportModule/Commands/PrinterPdfExportCommandHandler.cs`
- `RevitBIMFusion/Commands/Dispatched/PrinterPdfDispatchedCommand.cs`
- `ExportModule/Infrastructure/PrintManager.cs` — управление печатью
- `ExportModule/Infrastructure/PdfMerger.cs` — склейка через PDFsharp
- `ExportModule/Infrastructure/PrinterPdfConfig.cs` — DTO конфига

> Детальный план миграции — [`pdf-export-printer-spec.md`](../pdf-export-printer-spec.md).
