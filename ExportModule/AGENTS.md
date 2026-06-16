# ExportModule — AI Agent Guide

Экспорт активного документа Revit в **PDF** (через **PDFCreator** — виртуальный принтер с COM/.NET API + PDFsharp склейка), **DWG** (папка с файлами по листам) и **NWC** (Navisworks-экспорт 3D-вида).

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
│   └── SheetExportService.cs              # Итерация по листам с обработкой ошибок
├── Commands/
│   ├── ExportSingleHandler.cs             # Базовый класс для single-format хендлеров
│   ├── PrinterPdfExportCommandHandler.cs  # PDF-хендлер (все версии Revit)
│   ├── DwgExportCommandHandler.cs         # DWG-хендлер
│   └── NwcExportCommandHandler.cs         # NWC-хендлер
├── Core/
│   ├── IExportProcessor.cs                # Контракт процессора + ExportType enum
│   ├── ExportRequest.cs                   # Входной DTO (immutable)
│   ├── ExportResult.cs                    # Выходной DTO (immutable, factories)
│   ├── ExportCoordinator.cs               # Координатор: словарь процессоров + OpenFolder
│   └── SheetLoader.cs                     # Централизованная загрузка листов (PDF/DWG)
├── Processors/
│   ├── BaseSheetExportProcessor.cs        # Абстрактный базовый класс PDF/DWG (Template Method)
│   ├── PrinterPdfExportProcessor.cs       # PDF через виртуальный принтер + склейка (все версии Revit)
│   ├── DwgExportProcessor.cs              # DWG per-sheet → folder
│   └── NwcExportProcessor.cs              # NavisworksExportOptions на 3D-виде
└── Infrastructure/
    ├── PrintManager.cs                    # Управление печатью: PrintDocument, GUID-изоляция
    ├── PdfMerger.cs                       # Склейка PDF через PDFsharp + закладки
    └── PrinterPdfConfig.cs                # DTO настроек принтера из appsettings.json
```

### Service Layer (`Services/`)

Вынесенная операционная логика, общая для нескольких процессоров. Следует принципу code-structure: оркестрация остаётся в процессорах, механика — в сервисах.

| Сервис | Назначение | Потребители |
|--------|-----------|-------------|
| `ErrorCollector` | Замена `StringBuilder errors` с ad-hoc `AppendLine`. `HasErrors`, `ToStringWithSummary()`. Конструируется внутри `SheetExportService` (не через DI). | `SheetExportService` (внутренне) |
| `DirectoryService` | `EnsureCreated(path)` — создание папки с логгированием. Возвращает path для chaining. | `BaseSheetExportProcessor`, `NwcExportProcessor` |
| `SheetExportService` | `ExportSheets(sheets, exportSheet, stopOnFirstError)` — единый цикл по листам с try/catch, сбором ошибок и stopOnFirstError. Возвращает `SheetExportBatchResult`. | `DwgExportProcessor` (и будущий `PrinterPdfExportProcessor`) |

## Поток (3 кнопки на риббоне)

```
[Риббон]  PrinterPdfDispatchedCommand │ DwgDispatchedCommand │ NwcDispatchedCommand
              └─ DispatchedRevitCommand<PrinterPdfExportCommandHandler> (CommonUtils)
              └─ DispatchedRevitCommand<DwgExportCommandHandler>
              └─ DispatchedRevitCommand<NwcExportCommandHandler>
                   └─ DI-scope → ExportSingleHandler.Execute(...)
                        ├─ Проверка activeUIDocument
                        ├─ Build ExportRequest (ExportRequest.FromDocument)
                        ├─ Stopwatch.StartNew()
                        ├─ ExportCoordinator.Export(uidoc, ExportType.Xxx, request)
                        │     ├─ IExportProcessor.CanExport()
                        │     ├─ IExportProcessor.Execute(uidoc, request) → ExportResult
                        │     └─ (если success) ExplorerWindowService.OpenFolder()
                        └─ LogInformation("completed in {Elapsed:F2}s")
```

Каждая кнопка экспортирует **только один формат**. Ошибки одного формата не блокируют другие.
**PDF-кнопка доступна на всех версиях Revit, включая 2019** (через виртуальный принтер).

Контракты DTO — [`ExportModule/ALGORITHM.md`](ALGORITHM.md#2-контракты-dto).

### Поток печати PDF (PrinterPdfExportProcessor)

```
PrinterPdfExportProcessor.Execute(uidoc, request):
  ├─ Чтение PrinterPdfConfig из appsettings.json
  ├─ Создание PrintManager
  ├─ Для каждого листа:
  │    ├─ GUID = Guid.NewGuid()
  │    ├─ tempFile = Path.Combine(tempDir, ${GUID}.pdf)
  │    ├─ Печать через PrintDocument на виртуальный PDF-принтер
  │    │    └─ printerName, pageSettings, PrintToFile
  │    ├─ File.Exists(tempFile) — bounded retry (3*500ms) + fallback по маске
  │    └─ Сбор ошибок: ошибка на листе → добавляем в список → продолжаем
  │
  ├─ Если все листы упали → ExportResult.Failure
  ├─ PdfMerger.Merge(tempFiles, outputPath, sheetNumbers)
  │    └─ PDFsharp: склейка + закладки "Лист {N}"
  ├─ Удаление временных файлов
  ├─ File.Exists(outputPath) — финальная проверка
  └─ ExportResult.Success(outputPath)
```

## Виртуальный принтер: PDFCreator

### Почему PDFCreator

Для печати PDF используется [PDFCreator от pdfforge](https://www.pdfforge.org/pdfcreator/) — бесплатный виртуальный PDF-принтер с COM/.NET API.

| Альтернатива | COM API | Фоновая печать | Лицензия |
|-------------|---------|---------------|----------|
| **PDFCreator** | ✅ `PDFCreator.JobQueue` | ✅ Autosave (без диалогов) | ✅ AGPL, бесплатно |
| PDF24 Creator | ⚠️ Registry + DocTool CLI | ⚠️ Через профили | ✅ Бесплатно |
| BullZip | ✅ COM/.NET | — | ⚠️ До 10 пользователей |
| MS Print to PDF | ❌ | ❌ Всегда диалог | ✅ Встроен |

### Фоновая печать (критическое требование)

Вся печать выполняется **полностью в фоне**:
- Ни одного диалога: ни `PrintDialog`, ни `SaveFileDialog`, ни окна прогресса PDFCreator
- PDFCreator в режиме **Autosave**: `UseAutosave = 1`, все окна отключены
- Управление через COM API: `PdfCreatorComWrapper` задаёт `ColorModel`, `Dpi`, `Compression`, `FileNameTemplate=<Guid>`
- Если принтер показывает окно — это баг
- WorkerBridge (Telegram Bot): печать работает без графической сессии Windows

### Ключевые файлы

| Файл | Назначение |
|------|------------|
| `PdfCreatorComWrapper.cs` | Обёртка COM-интерфейса PDFCreator: `Initialize()`, `ConfigureAutosave()`, `WaitForJob()`, `Dispose()` |
| `PrintManager.cs` | Менеджер печати: вызов PdfCreatorComWrapper, контроль временных файлов, retry |
| `PrinterPdfConfig.cs` | DTO с настройками из `appsettings.json` |

## Соглашения по папкам

Все процессоры пишут в `{BaseExportDirectory}\{FolderName}\`. По умолчанию
`ExportRequest.FromDocument` кладёт базу в `{RevitFolder}\Export`.

| Тип  | Папка      | Файл на выходе              | Источник опций |
|------|------------|------------------------------|----------------|
| PDF  | `03_PDF`   | `{RevitFileName}.pdf`        | `appsettings.json → PdfExport` |
| DWG  | `02_DWG/{RevitFileName}` | набор `.dwg` файлов по листам | `DwgExportProcessor.DefaultDwgOptions` |
| NWC  | `05_NWC`   | `{RevitFileName}.nwc`        | `NwcExportProcessor.CreateNavisworksOptions` |

## Условная компиляция (universal code)

| Условие | Что под ним |
|---------|-------------|
| `REVIT2019`  | `SheetModelHelper.GetViewSheetByNumber` — конструктор `FilterStringRule` требует булев `caseSensitive` (R23+ — нет). |
| **–** | **PDF больше не использует `#if !REVIT2019`** — `PrinterPdfExportProcessor` печатает через `System.Drawing.Printing`, доступный на всех платформах. |

## Ключевые правила

- **`TransactionMode.ReadOnly`** на всех dispatched commands — экспорт PDF/DWG/NWC не требует транзакции (NWC открывает свои внутри).
- **NO `async/await` в `Execute`** — UI-поток Revit.
- **Кэш листов** — оба процессора PDF/DWG идут через `SheetLoader.LoadForExport(doc)` → `SheetModelHelper.GetSortedSheetModels(doc, true, out _, out sheetErrors)`, который уже фильтрует листы по `CanBePrinted && !IsPlaceholder`. Загрузка централизована в `Core/SheetLoader.cs`.
- **Ошибки листов** — отсутствующий, пустой или состоящий только из пробелов `SheetName` является ошибкой экспорта. Это не warning и не fallback на `SheetNumber`.
- **Накопление ошибок** — все ошибки операции собираются через `ErrorCollector`; процессоры возвращают один `ExportResult.Failure(errors.ToStringWithSummary(...))`, чтобы WorkerBridge передал полный текст в `ResultFile.Failed(...)` для Telegram Bot.
- **Контекст ошибки `SheetName`** — сообщение должно содержать минимум `SheetNumber`, чтобы пользователь мог исправить конкретный лист в Revit.
- **Service Layer** — операционная логика выносится в `Services/` (code-structure принцип). Не дублировать `foreach+try/catch+StringBuilder` — использовать `SheetExportService.ExportSheets()`.
- **PrinterPdfExportProcessor: File.Exists** — после печати каждого листа проверяется существование временного файла (bounded retry). После склейки — финальная проверка выходного файла.
- **PrinterPdfExportProcessor: изоляция** — каждый временный PDF имеет уникальный GUID. При параллельных процессах Revit файлы не пересекаются.
- **PrinterPdfExportProcessor: PDFsharp (MIT)** — склейка и закладки. Временные файлы удаляются после склейки.
- **Настройки принтера** — читаются из `appsettings.json` (секция `PdfExport`). При отсутствии файла — hardcoded defaults.

## Как добавить новый формат

1. Создать `Processors/{Fmt}ExportProcessor.cs` с реализацией `IExportProcessor`.
2. Добавить значение в `ExportType` (`Core/IExportProcessor.cs`).
3. Создать `{Fmt}ExportCommandHandler : ExportSingleHandler` и `{Fmt}DispatchedCommand : DispatchedRevitCommand<{Fmt}ExportCommandHandler>`.
4. Зарегистрировать процессор и хендлер в `ExportModuleModule.RegisterServices`.
5. Добавить кнопку в `RibbonPanelBuilder`.
6. При необходимости — обновить `AGENTS.md` и `ALGORITHM.md`.

## Результаты статического анализа (2026-06-16)

> Все критические и высокие риски (M0) исправлены. Ниже — оставшиеся проблемы, найденные при полном проходе по проекту.

### 🟡 Medium — качество кода / отладка

- **`BimTaskExecutor` открывает папку экспорта в headless-режиме.** `ExportRequest.FromDocument` создаёт request с `OpenFolderAfterExport = true`. При запуске через WorkerBridge (Telegram Bot) на сервере открывается Explorer. Нужно передавать `OpenFolderAfterExport = false` явно (не читать из `TaskFile.options` — это нарушает контракт BimPluginContract.md). (M5)
- **`Thread.Sleep(1000)` остаётся в `PathHelper.cs` и `RevitFileHelper.cs`.** Эти паузы используются для ожидания файловых операций — не в ExportModule, но потенциально медленные. Помечено для ревью в M2/M6.
- **Пустые `catch { }` остались в `SharedParameterHelper.cs`.** Комментарий `/* best effort cleanup */` — ошибка проглатывается. Помечено для ревью в M3.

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
| Revit internal PDF export (`PDFExportOptions`, `doc.Export`) | ✅ **Заменён на принтер** |
| Service Layer duplication (`foreach+try/catch+StringBuilder`) | ✅ **Вынесено в `SheetExportService`** |
| Сборка (0 errors, 0 new warnings) | ✅ `Debug.R25` |

### ✅ Завершено: миграция PDF на виртуальный принтер

- Старый `PdfExportProcessor` (internal Revit API) **полностью удалён** — больше не используется
- Новый `PrinterPdfExportProcessor` — печать через `PrintDocument` на виртуальный PDF-принтер
- Склейка и закладки через **PDFsharp (MIT)**
- `PrinterPdfConfig` — настройки из `appsettings.json`
- PDF доступен на **всех версиях Revit**, включая 2019 (без `#if !REVIT2019`)
- `UseColorForPdf` удалён из `ExportRequest` → настройка цвета в конфиге
- `StopOnFirstError` удалён из `ExportRequest` → `ContinueOnError` в конфиге
- `File.Exists` проверка с bounded retry и fallback
- GUID-изоляция для параллельных процессов Revit

### ✅ Завершено: Service Layer (2026-06-16)

- `ErrorCollector` — замена `StringBuilder errors` с ad-hoc `AppendLine`
- `DirectoryService` — централизованное создание папок с логгированием
- `SheetExportService` — единый цикл итерации по листам с try/catch и сбором ошибок
- `DwgExportProcessor` переведён на `SheetExportService.ExportSheets()` — удалён ручной `foreach+StringBuilder`
- `BaseSheetExportProcessor` и `NwcExportProcessor` переведены на `DirectoryService.EnsureCreated()`

## Алгоритм

[`ExportModule/ALGORITHM.md`](ALGORITHM.md) — per-processor детали, контракты DTO, технические особенности, service layer.
