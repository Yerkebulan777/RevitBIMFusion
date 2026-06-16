# ExportModule — AI Agent Guide

Экспорт активного документа Revit в **PDF** (через «Microsoft Print to PDF» — встроенный виртуальный принтер Windows 10+ + iTextSharp merge с bookmarks), **DWG** (папка с файлами по листам) и **NWC** (Navisworks-экспорт 3D-вида).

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
│   ├── FileValidator.cs                   # (M2.6) verify файл создан + bounded retry
│   └── PdfMerger.cs                       # (M2.6) склейка PDF через iTextSharp + закладки
├── Configuration/
│   └── PrinterPdfConfig.cs                # (M2.6) DTO настроек PDF-принтера (singleton, в коде)
├── Commands/
│   ├── ExportSingleHandler.cs             # Базовый класс для single-format хендлеров
│   ├── PrinterPdfHandler.cs  # (M2.6) PDF-хендлер (все версии Revit)
│   ├── DwgHandler.cs         # DWG-хендлер
│   └── NwcHandler.cs         # NWC-хендлер
├── Core/
│   ├── IExportProcessor.cs                # Контракт процессора + ExportType enum
│   ├── ExportRequest.cs                   # Входной DTO (immutable; StopOnFirstError для DWG)
│   ├── ExportResult.cs                    # Выходной DTO (immutable, factories)
│   ├── ExportCoordinator.cs               # Координатор: словарь процессоров + OpenFolder
│   └── SheetLoader.cs                     # Централизованная загрузка листов (PDF/DWG)
└── Processors/
    ├── SheetProcessorBase.cs        # Абстрактный базовый класс PDF/DWG (Template Method)
    ├── PrinterPdfProcessor.cs       # (M2.6) PDF через Microsoft Print to PDF + iTextSharp merge (все версии Revit)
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
| `FileValidator` (M2.6) | `VerifyFileWithRetry(filePath, logger, retries, delayMs)` — bounded retry для асинхронной записи принтером. | `PrinterPdfProcessor` |
| `PdfMerger` (M2.6) | `Combine(items, outputPath, addBookmarks)` — iTextSharp `PdfCopy` + `PdfOutline` bookmarks. | `PrinterPdfProcessor` |

## Поток (3 кнопки на риббоне)

```
[Риббон]  PrinterPdfCommand │ DwgCommand │ NwcCommand
              └─ RevitCommand<PrinterPdfHandler> (CommonUtils)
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
**PDF-кнопка доступна на всех версиях Revit, включая 2019** (через встроенный принтер Windows 10+).

Контракты DTO — [`ExportModule/ALGORITHM.md`](ALGORITHM.md#2-контракты-dto).

### Поток печати PDF (PrinterPdfProcessor)

```
PrinterPdfProcessor.Execute(uidoc, request):
  ├─ DI: PrinterPdfConfig (singleton, defaults в коде)
  ├─ Directory.CreateDirectory(exportDir)
  ├─ SheetExportService.ExportSheets(sheets, perSheetPrint, !_config.ContinueOnError)
  │   └─ perSheetPrint(sheet):
  │        ├─ tempFile = %TEMP%/{RevitFileName}_{GUID}_{SheetNumber}.pdf
  │        ├─ doc.PrintManager.SelectNewPrintDriver(_config.PrinterName)
  │        ├─ doc.PrintManager.PrintToFileName = tempFile
  │        ├─ doc.GetElement(sheet.ElementId) as ViewSheet → viewSheet
  │        ├─ doc.PrintManager.SubmitPrint(viewSheet)
  │        └─ FileValidator.VerifyFileWithRetry(tempFile, logger, 5, 200ms)
  │              └─ true → printed.Add((sheet, tempFile))
  │              └─ false → return false (error в ErrorCollector)
  │
  ├─ Сортировка printed по SheetNumber
  ├─ PdfMerger.Combine(ordered, finalPath, _config.AddBookmarks)
  │   └─ iTextSharp: PdfCopy → per-sheet PdfReader → AddPage
  │   └─ iTextSharp: PdfOutline(root, GotoLocalPage, "{SheetNumber} — {SheetName}")
  ├─ Cleanup: File.Delete(tempFile) для каждого printed
  └─ Return:
       - все OK        → ExportResult.Success(finalPath, elapsed)
       - частично      → ExportResult.Failure("Exported N/M sheets to {path}. Errors: ...")
       - ничего        → ExportResult.Failure("No sheets printed. Errors: ...")
       - merge failed  → ExportResult.Failure("PDF merge failed after N/M sheets printed. ...")
```

## Принтер: Microsoft Print to PDF (M2.6)

### Почему Microsoft Print to PDF

Для печати PDF используется **«Microsoft Print to PDF»** — встроенный в Windows 10+ виртуальный принтер. Управление через нативный Revit API `doc.PrintManager.SubmitPrint(viewSheet)`.

| Альтернатива | Статус | Причина отказа |
|---|---|---|
| **Microsoft Print to PDF** | ✅ **Выбран** | Встроен в Windows 10+, без COM/CLI/установки, нативный Revit API |
| PDFCreator (pdfforge) | ❌ | COM API overhead, требует установки, лицензия AGPL |
| PDF24 Creator | ❌ | Registry + CLI, требует профилей |
| BullZip | ❌ | COM/.NET, лицензия до 10 пользователей |
| Revit Internal (`doc.Export` + `PDFExportOptions`) | ❌ | Только R22+, перекрёстное загрязнение при параллельных процессах |

### Преимущества подхода

- **Без диалогов:** `doc.PrintManager.SubmitPrint` + `PrintToFileName` — полностью программно, без UI.
- **Без COM:** нативный Revit API, не зависит от внешних библиотек.
- **R19+:** работает на всех целевых версиях Revit (принтер встроен в Windows 10+).
- **Headless-готовность:** на CI/Telegram Bot сервере требуется Windows 10+ с установленным принтером (по умолчанию он есть). Без принтера — fail с понятной ошибкой в логе.

### Известные ограничения (отложено в M2.6‑followup)

- **Custom paper sizes:** драйвер принтера «Microsoft Print to PDF» имеет фиксированный набор форматов (A0-A4, Letter, Tabloid). Для нестандартных размеров листов (custom title block) может обрезать. Решение: WinSpool P/Invoke для создания custom форматов (отложено).
- **Per-format PrintSetting grouping:** каждый лист печатается со своим `PrintSetting` (вместо одного `PrintSetting` на группу форматов). Оптимизация из референса RevitBIMTool — не критично для MVP.
- **Headless/CI detection:** сейчас если принтер не установлен — `SubmitPrint` бросает exception per-sheet, все листы failed. Для CI без GUI нужно либо установить принтер, либо fallback на R23+ `doc.Export`.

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
- **PrinterPdfProcessor: File.Exists** — после печати каждого листа проверяется существование временного файла (bounded retry, 5×200ms). После склейки — финальная проверка выходного файла.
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

- **`BimTaskExecutor` открывает папку экспорта в headless-режиме.** `ExportRequest.FromDocument` создаёт request с `OpenFolderAfterExport = true`. При запуске через WorkerBridge (Telegram Bot) на сервере открывается Explorer. Нужно передавать `OpenFolderAfterExport = false` явно (не читать из `TaskFile.options` — это нарушает контракт BimPluginContract.md). (M5)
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

### ✅ Завершено: миграция PDF на виртуальный принтер (M2.6, 2026-06-16)

- Старый `PdfExportProcessor` (internal Revit API) **полностью удалён**
- Новый `PrinterPdfProcessor` — печать через `doc.PrintManager.SubmitPrint` на «Microsoft Print to PDF»
- Склейка и закладки через **iTextSharp 5.5.13.5** (LGPL/MPL, поддерживает net47+)
- `PrinterPdfConfig` — singleton, defaults в коде (без `appsettings.json`)
- PDF доступен на **всех версиях Revit, включая 2019** (без `#if !REVIT2019`)
- `UseColorForPdf` удалён из `ExportRequest` (dead code)
- `StopOnFirstError` **оставлен** (используется `DwgExportProcessor`)
- `File.Exists` проверка с bounded retry (5×200ms) — `FileValidator`
- GUID-изоляция для параллельных процессов Revit

### ✅ Завершено: Service Layer (2026-06-16)

- `ErrorCollector` — замена `StringBuilder errors` с ad-hoc `AppendLine`
- `DirectoryService` — централизованное создание папок с логгированием
- `SheetExportService` — единый цикл итерации по листам с try/catch и сбором ошибок
- `DwgExportProcessor` переведён на `SheetExportService.ExportSheets()` — удалён ручной `foreach+StringBuilder`
- `SheetProcessorBase` и `NwcExportProcessor` переведены на `DirectoryService.EnsureCreated()`

## Алгоритм

[`ExportModule/ALGORITHM.md`](ALGORITHM.md) — per-processor детали, контракты DTO, технические особенности, service layer.
