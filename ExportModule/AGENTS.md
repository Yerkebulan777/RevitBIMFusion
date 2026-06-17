# ExportModule — AI Agent Guide

Экспорт активного документа Revit в **PDF** (через виртуальный принтер + iTextSharp merge с bookmarks), **DWG** (папка с файлами по листам) и **NWC** (Navisworks-экспорт 3D-вида).

> **⚠️ При работе с Revit API внутри этого модуля** (Tier 3): не пишите `new FilteredElementCollector(...)` / `new Transaction(...)` / `LookupParameter` / `UnitUtils.*` руками. Используйте хелперы из `RevitUtils.Helpers.*` (Tier 2). Если нужного хелпера нет — добавьте его в `RevitUtils`, а не дублируйте. Полное правило с диаграммой слоёв и списком конкретных мест для рефакторинга — в [CONTRIBUTING.md → Слои зависимостей](../../CONTRIBUTING.md#слои-зависимостей-revitutils--nice3pointrevitextensions).

---

## Структура

```
ExportModule/
├── ExportModuleModule.cs                  # DI-регистрация (сервисы + процессоры + координатор + хендлеры)
├── ALGORITHM.md                           # Реальный поток и контракты
├── Services/                              # Service layer — общая операционная логика
│   ├── ErrorCollector.cs                  # Сбор ошибок (замена StringBuilder errors)
│   ├── DirectoryService.cs                # Создание папок с логгированием
│   ├── SheetExportService.cs              # Итерация по листам с обработкой ошибок
│   ├── FileValidator.cs                   # verify файл создан + bounded retry
│   └── PdfMerger.cs                       # склейка PDF через iTextSharp + закладки
├── Configuration/
│   └── PrinterPdfConfig.cs                # DTO настроек PDF-принтера (singleton, в коде)
├── Commands/
│   ├── ExportSingleHandler.cs             # Базовый класс для single-format хендлеров
│   ├── PrinterPdfHandler.cs  # PDF-хендлер (все версии Revit)
│   ├── DwgHandler.cs         # DWG-хендлер
│   └── NwcHandler.cs         # NWC-хендлер
├── Core/
│   ├── IExportProcessor.cs                # Контракт процессора + ExportType enum
│   ├── ExportRequest.cs                   # Входной DTO (immutable; StopOnFirstError для DWG)
│   ├── ExportResult.cs                    # Выходной DTO (immutable, factories)
│   ├── ExportCoordinator.cs               # Координатор: словарь процессоров + OpenFolder
│   └── SheetLoader.cs                     # Централизованная загрузка листов (PDF/DWG)
├── Infrastructure/                        # per-group PDF print setup + printer queue
│   ├── SheetFormatGroup.cs                # DTO: группа листов одного формата (FormatName, Min/MaxSideMm, Orientation, Sheets)
│   ├── PrintSettingsManager.cs            # Per-group InSession PrintSetting (PaperSize, Orientation, ColorDepth, …)
│   ├── CustomPaperSizeManager.cs          # Группировка листов + поиск/создание custom paper size через WinSpool + mutex
│   ├── VirtualPrinterQueue.cs             # Межпроцессная очередь принтеров (WaitHandle.WaitAny + Named Mutex)
│   ├── Printers/
│   │   ├── VirtualPrinterBase.cs          # Абстрактный принтер: PrinterName, IsInstalled(), Initialize/Restore
│   │   ├── Pdf24VirtualPrinter.cs         # PDF24: реестр SOFTWARE\PDF24\Services\PDF
│   │   └── PdfCreatorVirtualPrinter.cs    # PDFCreator: реестр SOFTWARE\pdfforge\PDFCreator\…
│   └── Native/
│       └── PrinterApiWrapper.cs           # P/Invoke winspool.drv (AddForm/DeleteForm/OpenPrinter/ClosePrinter)
└── Processors/
    ├── SheetProcessorBase.cs        # Абстрактный базовый класс PDF/DWG (Template Method)
    ├── PrinterPdfProcessor.cs       # PDF с per-group печатью через виртуальный принтер + iTextSharp merge
    ├── DwgExportProcessor.cs              # DWG per-sheet → folder
    └── NwcExportProcessor.cs              # NavisworksExportOptions на 3D-виде
```

### Service Layer (`Services/`)

Вынесенная операционная логика, общая для нескольких процессоров. Следует принципу code-structure: оркестрация остаётся в процессорах, механика — в сервисах.

| Сервис | Назначение | Потребители |
|--------|-----------|-------------|
| `ErrorCollector` | Замена `StringBuilder errors` с ad-hoc `AppendLine`. `HasErrors`, `ToStringWithSummary()`. Конструируется внутри `SheetExportService` (не через DI). | `SheetExportService` (внутренне) |
| `DirectoryService` | `EnsureCreated(path)` — создание папки с логгированием. Возвращает path для chaining. | `SheetProcessorBase`, `NwcExportProcessor` |
| `SheetExportService` | `ExportSheets(sheets, exportSheet, stopOnFirstError)` — единый цикл по листам с try/catch, сбором ошибок и stopOnFirstError. Возвращает `SheetExportBatchResult`. | `DwgExportProcessor`, `PrinterPdfProcessor` |
| `FileValidator` | `VerifyFileWithRetry(filePath, logger, retries, delayMs)` — bounded retry для асинхронной записи принтером. | `PrinterPdfProcessor` |
| `PdfMerger` | `Combine(items, outputPath, addBookmarks)` — iTextSharp `PdfCopy` + `PdfOutline` bookmarks. | `PrinterPdfProcessor` |

### Infrastructure Layer (`Infrastructure/`)

Per-group настройка печати и поддержка нестандартных форматов. Изолирована от Services, чтобы не смешивать общую операционную логику с Revit-специфичной.

| Класс | Назначение | Потребители |
|-------|-----------|-------------|
| `SheetFormatGroup` | DTO: имя формата, мин/макс сторона в мм, ориентация, список листов | `CustomPaperSizeManager`, `PrinterPdfProcessor` |
| `PrintSettingsManager` | `SetupPrintSetting(doc, printer, format, orientation, color, paperSize)` — модифицирует InSession PrintSetting (PaperSize, PageOrientation, ColorDepth, hidden line options); транзакция не нужна, т.к. InSession transient. `RestoreDefaultSettings` — возврат к драйверу. | `PrinterPdfProcessor` |
| `VirtualPrinterQueue` | `TryAcquire(timeout)` — ждёт свободный принтер из установленных (`WaitHandle.WaitAny`), захватывает Named Mutex `Global\VirtualPrinter_{Name}`. `Dispose()` освобождает Mutex. `All` — список всех зарегистрированных принтеров. | `PrinterPdfProcessor` |
| `Printers/VirtualPrinterBase` | Базовый класс: `PrinterName`, `IsInstalled()` (через `PrinterSettings.IsValid`), абстрактные `Initialize(outputDir)` / `Restore()`. | `VirtualPrinterQueue` |
| `Printers/Pdf24VirtualPrinter` | Инициализирует `SOFTWARE\PDF24\Services\PDF`: `Handler=autoSave`, папка, подавление диалогов. | `VirtualPrinterQueue._allPrinters` |
| `Printers/PdfCreatorVirtualPrinter` | Инициализирует `SOFTWARE\pdfforge\PDFCreator\…`: AutoSave, SkipPrintDialog, без OpenViewer. | `VirtualPrinterQueue._allPrinters` |
| `CustomPaperSizeManager` | `Group(sheets, printerName)` — группирует листы по ISO/custom формату; `GetOrCreatePaperSize(printer, w, h, out paperSize)` — поиск в `PrinterSettings.PaperSizes` с допуском; если не найден — `AddForm` через WinSpool (защита mutex'ом). | `PrinterPdfProcessor` |
| `Native/PrinterApiWrapper` | P/Invoke winspool.drv: `OpenPrinter`, `ClosePrinter`, `AddForm`, `DeleteForm`, `GetLastError`. | `CustomPaperSizeManager` |

## Поток (3 кнопки на риббоне)

```
[Риббон]  PrinterPdfCommand │ DwgCommand │ NwcCommand
              └─ RevitCommand<PrinterPdfHandler> (RevitUtils.Commands)
              └─ RevitCommand<DwgHandler>
              └─ RevitCommand<NwcHandler>
                   └─ DI-scope → ExportSingleHandler.Execute(...)
                        ├─ Проверка activeUIDocument
                        ├─ Build ExportRequest (ExportRequest.FromDocument)
                        ├─ Stopwatch.StartNew()
                        ├─ ExportCoordinator.Export(uidoc, ExportType.Xxx, request)
                        │     ├─ IExportProcessor.CanExport()
                        │     ├─ IExportProcessor.Execute(uidoc, request) → ExportResult
                        │     └─ (если success) ExplorerService.OpenFolder()
                        └─ LogInformation("completed in {Elapsed:F2}s")
```

Каждая кнопка экспортирует **только один формат**. Ошибки одного формата не блокируют другие.
**PDF-кнопка доступна на всех версиях Revit, включая 2019** (через виртуальный принтер).

Контракты DTO — [`ExportModule/ALGORITHM.md`](ALGORITHM.md#2-контракты-dto).

### Поток печати PDF (PrinterPdfProcessor)

```
PrinterPdfProcessor.ExportCore(doc, sheets, exportDir, request):
  ├─ CanExport(uidoc) — VirtualPrinterQueue.All.Any(p => p.IsInstalled())
  ├─ VirtualPrinterQueue.TryAcquire(30 min) → queue (null = нет принтеров / таймаут)
  ├─ printer = queue.Printer; printerName = printer.PrinterName
  ├─ SelectNewPrintDriver(printerName), PrintToFile = true
  ├─ CustomPaperSizeManager.Group(sheets, printerName) → IReadOnlyList<SheetFormatGroup>
  ├─ printer.Initialize(tempDir)   ← registry headless-настройка
  │
  ├─ Для каждой SheetFormatGroup:
  │   ├─ GetOrCreatePaperSize(printerName, minMm, maxMm) → SysPaperSize?
  │   │   └─ Custom: WinSpool AddForm (mutex-защита) → повторный FindPaper
  │   ├─ PrintSettingsManager.SetupPrintSetting(doc, printerName, format, orient, color, paperSize)
  │   │   └─ InSession PrintSetting: PaperSize/Orientation/ColorDepth + Apply()
  │   └─ SheetExportService.ExportSheets(group.Sheets, TryPrintSheet, stopOnFirstError)
  │       └─ TryPrintSheet: tempFile = {RevitFile}_{GUID}_{Sheet}.pdf → SubmitPrint → FileValidator
  │
  ├─ finally: printer.Restore(); PrintSettingsManager.RestoreDefaultSettings (возврат InSession)
  │           queue.Dispose() — освобождает Named Mutex принтера
  └─ FinalizeExport:
      ├─ Сортировка printed по SheetNumber
      ├─ PdfMerger.Combine(ordered, finalPath)
      │   └─ iTextSharp: PdfCopy → per-sheet PdfReader → AddPage + PdfOutline bookmarks
      ├─ Cleanup temp-файлов
      └─ Return:
           - все OK        → ExportResult.Success(finalPath, elapsed)
           - частично      → ExportResult.Failure("Exported N/M sheets to {path}. Errors: ...")
           - ничего        → ExportResult.Failure("No sheets printed. Errors: ...")
           - merge failed  → ExportResult.Failure("PDF merge failed after N/M sheets printed. ...")
           - нет принтера  → ExportResult.Failure("No virtual PDF printer available ...")
```

## Принтер для PDF (M2.6)

### Почему виртуальный принтер

Для печати PDF используется виртуальный принтер. Управление через нативный Revit API `doc.PrintManager.SubmitPrint(viewSheet)`. Принтер выбирается динамически из очереди установленных.

| Альтернатива | Статус | Причина отказа |
|---|---|---|
| **PDF24** | ✅ **Поддержан** | Headless через реестр `SOFTWARE\PDF24\Services\PDF`; нативный Revit API |
| **PDFCreator** | ✅ **Поддержан** | Headless через реестр `SOFTWARE\pdfforge\PDFCreator\…`; SkipPrintDialog |
| BullZip | ❌ | COM/.NET, лицензия до 10 пользователей |
| Revit Internal (`doc.Export` + `PDFExportOptions`) | ❌ | Только R22+, перекрёстное загрязнение при параллельных процессах |

### Межпроцессная очередь (`VirtualPrinterQueue`)

`TryAcquire(timeout)` ждёт свободный принтер через `WaitHandle.WaitAny(mutexes, timeout)` — первый освободившийся побеждает. Named Mutex `Global\VirtualPrinter_{PrinterName}` обеспечивает кросспроцессную эксклюзивность (два процесса Revit не используют один принтер одновременно). `AbandonedMutexException` от упавшего процесса — handled gracefully.

### Преимущества подхода

- **Без диалогов:** `doc.PrintManager.SubmitPrint` + `PrintToFileName` — полностью программно, без UI.
- **Без COM:** нативный Revit API, не зависит от внешних библиотек.
- **R19+:** работает на всех целевых версиях Revit.
- **Headless-готовность:** на CI/Telegram Bot сервере требуется Windows с установленным принтером. Без принтера — fail с понятной ошибкой в логе, либо кнопка неактивна (см. `CanExport`).

### Per-group печать с нестандартными форматами

`PrinterPdfProcessor` группирует листы по физическому размеру и для каждой группы устанавливает свой `PrintSetting` с правильным `PaperSize`. Это решает проблему из спеки: лист A0 и лист A4 в одном проекте больше не печатаются с одним форматом (раньше все сжималось/растягивалось под A3).

**Алгоритм:**

1. `CustomPaperSizeManager.Group(sheets)` — нормализует (min, max) с округлением до целых мм, маппит в ISO (A0–A4) или создаёт `Custom W x H`.
2. Для каждой группы: `CustomPaperSizeManager.GetOrCreatePaperSize` — если в `PrinterSettings.PaperSizes` нет подходящего формата, создаёт через `AddForm` WinSpool (защита `Global\\{{{AddPrinterFormat}}}` mutex).
3. `PrintSettingsManager.SetupPrintSetting` — модифицирует `printManager.PrintSetup.InSession` PrintSetting: `PaperSize` (Revit `PaperSize`, найденный по имени в `PrintManager.PaperSizes`), `PageOrientation`, `ColorDepth`, hidden line options. **Транзакция не нужна** — InSession transient.
4. `SheetExportService.ExportSheets` печатает все листы группы; следующая группа перезаписывает InSession.

**Настройки `PrinterPdfConfig`:**

| Поле | Тип | Default | Назначение |
|------|-----|---------|-----------|
| `ContinueOnError` | `bool` | `false` | Продолжать экспорт остальных листов при ошибке одного. |
| `SheetSizeTolerance` | `int` | `5` | Допуск в мм при сравнении с ISO-форматами и при поиске PaperSize в драйвере. |

Принтер больше не задаётся конфигом — выбирается динамически через `VirtualPrinterQueue`.

### Известные ограничения

- **Custom paper sizes через WinSpool:** работает через `AddForm` — нужно тестирование на реальном принтере (lab testing). Если драйвер принтера игнорирует `AddForm` (некоторые драйверы PDF это делают) — fallback на ISO-формат из `PaperFormat`.
- **Per-sheet InSession перезапись:** модифицируем `PrintSetup.InSession` на каждой группе. Если пользователь открывает Print Dialog между группами (вряд ли в headless, но возможно) — может увидеть промежуточное состояние.
- **Mutex timeout:** `AddForm` mutex ждёт 30 сек. Если два процесса Revit пытаются одновременно создать один формат — второй ждёт. Таймаут подобран эмпирически.

## Соглашения по папкам

Все процессоры пишут в `{BaseExportDirectory}\{FolderName}\`. По умолчанию
`ExportRequest.FromDocument` кладёт базу в `{RevitFolder}\Export`.

| Тип  | Папка      | Файл на выходе              | Источник опций |
|------|------------|------------------------------|----------------|
| PDF  | `03_PDF`   | `{RevitFileName}.pdf`        | `PrinterPdfConfig` (singleton, в коде) |
| DWG  | `02_DWG/{RevitFileName}` | набор `.dwg` файлов по листам | `DwgExportProcessor.DefaultDwgOptions` |
| NWC  | `05_NWC`   | `{RevitFileName}.nwc`        | `NwcExportProcessor.CreateNavisworksOptions` |

## Условная компиляция (universal code)

| Условие | Что под ним |
|---------|-------------|
| `REVIT2019`  | `SheetModelHelper.GetViewSheetByNumber` — конструктор `FilterStringRule` требует булев `caseSensitive` (R23+ — нет). |
| **–** | **PDF больше не использует `#if !REVIT2019`** — `PrinterPdfProcessor` печатает через `doc.PrintManager`, доступный на всех платформах. |

## Ключевые правила

- **`TransactionMode.ReadOnly`** на всех dispatched commands — экспорт PDF/DWG/NWC не требует транзакции (NWC открывает свои внутри).
- **NO `async/await` в `Execute`** — UI-поток Revit.
- **Кэш листов** — все процессоры идут через `SheetLoader.LoadForExport(doc)` → `SheetModelHelper.GetSortedSheetModels(doc, true, out _, out sheetErrors)`, который фильтрует листы по `CanBePrinted && !IsPlaceholder`. Загрузка централизована в `Core/SheetLoader.cs`.
- **Ошибки листов** — отсутствующий, пустой или состоящий только из пробелов `SheetName` является ошибкой экспорта. Это не warning и не fallback на `SheetNumber`.
- **Накопление ошибок** — все ошибки операции собираются через `ErrorCollector`; процессоры возвращают один `ExportResult.Failure(errors.ToStringWithSummary(...))`, чтобы WorkerBridge передал полный текст в `ResultFile.Failed(...)` для Telegram Bot.
- **Контекст ошибки `SheetName`** — сообщение должно содержать минимум `SheetNumber`, чтобы пользователь мог исправить конкретный лист в Revit.
- **Service Layer** — операционная логика выносится в `Services/` (code-structure принцип). Не дублировать `foreach+try/catch+StringBuilder` — использовать `SheetExportService.ExportSheets()`.
- **PrinterPdfProcessor: File.Exists** — после печати каждого листа проверяется существование временного файла (bounded retry, 5×100ms). После склейки — финальная проверка выходного файла.
- **PrinterPdfProcessor: изоляция** — каждый временный PDF имеет уникальный GUID. При параллельных процессах Revit файлы не пересекаются.
- **PrinterPdfProcessor: iTextSharp (LGPL/MPL)** — склейка и закладки. NuGet: `iTextSharp 5.5.13.5`. LGPL требует динамической линковки и сохранения лицензии (для open-source плагина ок).
- **Настройки PDF** — `PrinterPdfConfig` singleton, defaults в свойствах. Изменить — отредактировать инициализатор в `ExportModuleModule.RegisterServices`.

## Как добавить новый формат

1. Создать `Processors/{Fmt}ExportProcessor.cs` с реализацией `IExportProcessor`.
2. Добавить значение в `ExportType` (`Core/IExportProcessor.cs`).
3. Создать `{Fmt}ExportCommandHandler : ExportSingleHandler` и `{Fmt}DispatchedCommand : RevitCommand<{Fmt}ExportCommandHandler>`.
4. Зарегистрировать процессор и хендлер в `ExportModuleModule.RegisterServices`.
5. Добавить кнопку в `RibbonPanelBuilder`.
6. При необходимости — обновить `AGENTS.md` и `ALGORITHM.md`.

## Результаты статического анализа (2026-06-16)

> Все критические и высокие риски (M0) исправлены. Ниже — оставшиеся проблемы, найденные при полном проходе по проекту.

### 🟡 Medium — качество кода / отладка

- **`TaskFile.options` частично поддержан.** `BimTaskExecutor` читает `continueOnError` и `openFolder`; PDF-related ключи (`addBookmarks`, `paperFormat`, `orientation`, `dpi`) пока только логируются как follow-up.
- **`Thread.Sleep(1000)` остаётся в `PathHelper.cs` и `RevitFileHelper.cs`.** Эти паузы используются для ожидания файловых операций — не в ExportModule, но потенциально медленные. Помечено для ревью в M2/M6.
- **Пустые `catch { }` остались в `SharedParamHelper.cs`.** Комментарий `/* best effort cleanup */` — ошибка проглатывается. Помечено для ревью в M3.

### 🟢 Low — косметика

- **`BimTaskExecutor` — `ResultFile.OutputFiles` всегда массив из 1 файла** (хотя контракт поддерживает множество). (M5)
- **`SheetModelHelper.SortSheetModels` — `StringBuilder(folderItems.Count())`:** конструктору передаётся `count` вместо `capacity`, `Count()` выполняется впустую.
- **`CA1860: Prefer Count over Any()`** — 10 мест в ExportModule/RevitUtils, где `.Any()` на коллекциях можно заменить на проверку `.Count > 0` для производительности. Анализатор уже выдаёт предупреждения.

### 🔍 Не найдено

| Проверка | Результат |
|---------|-----------|
| Empty `catch { }` в ExportModule | ✅ Нет (M1.3) |
| `Thread.Sleep()` в ExportModule | ✅ Нет (M1.5) |
| `get_Geometry()` в ExportModule | ✅ Нет (M0.1) |
| Mutable ExportResult/ExportRequest | ✅ Immutable (M1.2) |
| Duplicate key crash в ExportCoordinator | ✅ Защита (M0.2) |
| CAD-импорты удаляются без спроса | ✅ Нет (M0.3) |
| Мусорные 3D-виды после ошибки NWC | ✅ Чистятся (M0.4) |
| Магический фильтр листов | ✅ Убран (M0.5) |
| Revit internal PDF export (`PDFExportOptions`, `doc.Export`) | ✅ **Заменён на принтер** (M2.6) |
| Service Layer duplication (`foreach+try/catch+StringBuilder`) | ✅ **Вынесено в `SheetExportService`** |
| Сборка (0 errors, 0 new warnings) | ✅ `Debug.R19`/`Debug.R23`/`Debug.R26` |

### Завершено: миграция PDF на виртуальный принтер (2026-06-16)

- Старый `PdfExportProcessor` (internal Revit API) **полностью удалён**
- Новый `PrinterPdfProcessor` — печать через `doc.PrintManager.SubmitPrint` на виртуальный принтер
- Склейка и закладки через **iTextSharp 5.5.13.5** (LGPL/MPL, поддерживает net47+)
- `PrinterPdfConfig` — singleton, defaults в коде (без `appsettings.json`)
- PDF доступен на **всех версиях Revit, включая 2019** (без `#if !REVIT2019`)
- `UseColorForPdf` удалён из `ExportRequest` (dead code)
- `StopOnFirstError` **оставлен** (используется `DwgExportProcessor`)
- `File.Exists` проверка с bounded retry (5×100ms) — `FileValidator`
- GUID-изоляция для параллельных процессов Revit

### Завершено: per-group PDF печать + нестандартные форматы (2026-06-16)

- **`PrintSettingsManager`** — модифицирует `PrintSetup.InSession` (PaperSize, PageOrientation, ColorDepth, hidden line options) для каждой группы. Транзакция не требуется — InSession transient.
- **`CustomPaperSizeManager`** — группирует листы по физическому формату (TitleBlock SHEET_WIDTH/SHEET_HEIGHT), ISO A0–A4 с допуском или `Custom W x H`; `FindMatchingPaperSize` (поиск с допуском в `PrinterSettings.PaperSizes`) + `GetOrCreatePaperSize` (создание через WinSpool `AddForm` под `Global\\{{{AddPrinterFormat}}}` mutex). Размеры нормализуются до целых мм, допуск берётся из `PrinterPdfConfig.SheetSizeTolerance`.
- **`Native/PrinterApiWrapper`** — P/Invoke winspool.drv: `OpenPrinter`, `ClosePrinter`, `AddForm`, `DeleteForm`, `GetLastError`. Windows-only (допустимо — Revit сам Windows-only).
- **`PrinterPdfConfig`** — добавлены `AutoDetectSheetFormat` (default `true`), `SheetSizeToleranceMm` (default `5`). `Orientation` изменён с custom `PaperOrientation` на `Autodesk.Revit.DB.PageOrientationType`.
- **`PrinterPdfProcessor.CanExport`** — `VirtualPrinterQueue.All.Any(p => p.IsInstalled())`. Кнопка в риббоне неактивна, если ни PDF24, ни PDFCreator не установлены.
- **NuGet:** добавлен `System.Drawing.Common 9.0.0` (conditional для `net8.0-windows7.0`; на net47/net48 встроен в .NET Framework).
- **Сборка:** 0 errors на R19/R23/R26.

### Завершено: Service Layer (2026-06-16)

- `ErrorCollector` — замена `StringBuilder errors` с ad-hoc `AppendLine`
- `DirectoryService` — централизованное создание папок с логгированием
- `SheetExportService` — единый цикл итерации по листам с try/catch и сбором ошибок
- `DwgExportProcessor` переведён на `SheetExportService.ExportSheets()` — удалён ручной `foreach+StringBuilder`
- `SheetProcessorBase` и `NwcExportProcessor` переведены на `DirectoryService.EnsureCreated()`

### Завершено: Critical fix в `CustomPaperSizeManager` (2026-06-17)

- **`FindPaper`** — добавлена отсутствовавшая строка `matchedPaper = size;` внутри цикла.
  Без неё функция всегда возвращала `null` (даже при точном совпадении), ломая lookup существующих
  ISO-форматов A0–A4 в `PrinterSettings.PaperSizes`. Опечатка `treshold` → `threshold` заодно.
- **`GetOrCreatePaperSize`** — убран безусловный `throw InvalidOperationException` в конце метода.
  Теперь возвращает `bool`, при `paperSize == null` пишет `LogWarning` (без падения).
  `PrinterPdfProcessor.ExportCore` корректно обрабатывает `null` paperSize → группа пропускается,
  ошибка записывается в `ErrorCollector` с понятным сообщением.
- **Doc-комментарий** класса уточнён: размеры в **µm**, `Tolerance = 5000 µm = 5 mm`
  (раньше говорилось «в миллиметрах», что вводило в заблуждение).
- **`PostCloseDelayMs`** снижен с **1000 мс → 100 мс**. `ClosePrinter` синхронный; 1 сек паузы
  на каждом успешном `CreatePaperFormat` блокировала UI-поток Revit. 100 мс достаточно для
  освобождения хэндла спулером. Если в проде появятся гонки — добавить bounded retry.
- **`DeleteForm`** — добавлен `LogDebug` с `Win32 error` при возврате `false` (для диагностики
  редких случаев, когда `AddForm` падает сразу после). Не шумит в Info-логе.
- **Сборка:** 0 errors на `Debug.R19` / `Debug.R23` / `Debug.R26`.

### Завершено: межпроцессная очередь виртуальных принтеров (2026-06-17)

- **`VirtualPrinterQueue`** — `WaitHandle.WaitAny` на `Mutex[]`; первый свободный принтер захватывается; `AbandonedMutexException` обрабатывается без ошибки.
- **`VirtualPrinterBase`** + **`Pdf24VirtualPrinter`** + **`PdfCreatorVirtualPrinter`** — реестровая headless-инициализация принтеров без диалогов.
- **`PrinterPdfConfig.PrinterName` удалён** — принтер выбирается динамически; конфиг содержит только `ContinueOnError` и `SheetSizeTolerance`.
- **`CustomPaperSizeManager.IsPrinterInstalled` удалён** — заменён на `VirtualPrinterBase.IsInstalled()`.
- **`CustomPaperSizeManager.Group`** — добавлен параметр `printerName` (ранее брался из конфига).
- **Сборка:** 0 errors на `Debug.R19` / `Debug.R23` / `Debug.R26`.

## Алгоритм

[`ExportModule/ALGORITHM.md`](ALGORITHM.md) — per-processor детали, контракты DTO, технические особенности, service layer.
