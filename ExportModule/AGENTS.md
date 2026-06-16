# ExportModule — AI Agent Guide

Экспорт активного документа Revit в **PDF**, **DWG** (папка с файлами по листам) и **NWC** (Navisworks-экспорт 3D-вида).

> **⚠️ При работе с Revit API внутри этого модуля** (Tier 3): не пишите `new FilteredElementCollector(...)` / `new Transaction(...)` / `LookupParameter` / `UnitUtils.*` руками. Используйте хелперы из `RevitUtils.Helpers.*` (Tier 2). Если нужного хелпера нет — добавьте его в `RevitUtils`, а не дублируйте. Полное правило с диаграммой слоёв и списком конкретных мест для рефакторинга — в [CONTRIBUTING.md → Слои зависимостей](../../CONTRIBUTING.md#слои-зависимостей-revitutils--nice3pointrevitextensions).

---

## Структура

```
ExportModule/
├── ExportModuleModule.cs                  # DI-регистрация (3 хендлера + процессоры + координатор)
├── ALGORITHM.md                           # Реальный поток и контракты
├── Commands/
│   ├── ExportSingleHandler.cs             # Базовый класс для single-format хендлеров
│   ├── PdfExportCommandHandler.cs         # PDF-хендлер (#if !REVIT2019)
│   ├── DwgExportCommandHandler.cs         # DWG-хендлер
│   └── NwcExportCommandHandler.cs         # NWC-хендлер
├── Core/
│   ├── IExportProcessor.cs                # Контракт процессора + ExportType enum
│   ├── ExportRequest.cs                   # Входной DTO (immutable)
│   ├── ExportResult.cs                    # Выходной DTO (immutable, factories)
│   ├── ExportCoordinator.cs               # Координатор: словарь процессоров + OpenFolder
│   └── SheetLoader.cs                     # Централизованная загрузка листов (PDF/DWG)
└── Processors/
    ├── BaseSheetExportProcessor.cs        # Абстрактный базовый класс PDF/DWG (Template Method)
    ├── PdfExportProcessor.cs              # PDF (R23+, обёрнут в #if !REVIT2019)
    ├── DwgExportProcessor.cs              # DWG per-sheet → folder
    └── NwcExportProcessor.cs              # NavisworksExportOptions на 3D-виде
```

## Поток (3 кнопки на риббоне)

```
[Риббон]  PdfDispatchedCommand │ DwgDispatchedCommand │ NwcDispatchedCommand
              └─ DispatchedRevitCommand<PdfExportCommandHandler> (CommonUtils)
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
PDF-кнопка доступна только на Revit 2023+ (`#if !REVIT2019`).

Контракты DTO — [`ExportModule/ALGORITHM.md`](ALGORITHM.md#2-контракты-dto).

## Соглашения по папкам

Все процессоры пишут в `{BaseExportDirectory}\\{FolderName}\\`. По умолчанию
`ExportRequest.FromDocument` кладёт базу в `{RevitFolder}\\Export`.

| Тип  | Папка      | Файл на выходе              | Источник опций |
|------|------------|------------------------------|----------------|
| PDF  | `03_PDF`   | `{RevitFileName}.pdf`        | `PdfExportProcessor.CreatePDFOptions` |
| DWG  | `02_DWG/{RevitFileName}` | набор `.dwg` файлов по листам | `DwgExportProcessor.DefaultDwgOptions` |
| NWC  | `05_NWC`   | `{RevitFileName}.nwc`        | `NwcExportProcessor.CreateNavisworksOptions` |

## Условная компиляция (universal code)

| Условие | Что под ним |
|---------|-------------|
| `!REVIT2019` | `PdfExportProcessor.cs`, `PdfExportCommandHandler.cs`, `PdfDispatchedCommand.cs`, PDF-кнопка в риббоне |
| `REVIT2019`  | `SheetModelHelper.GetViewSheetByNumber` — конструктор `FilterStringRule` требует булев `caseSensitive` (R23+ — нет). |

## Ключевые правила

- **`TransactionMode.ReadOnly`** на всех dispatched commands — сам экспорт DWG/PDF не требует транзакции; NWC внутри себя открывает транзакции для конфигурации 3D-вида.
- **NO `async/await` в `Execute`** — UI-поток Revit.
- **Кэш листов** — оба процессора PDF/DWG идут через `SheetLoader.LoadForExport(doc)` → `SheetModelHelper.GetSortedSheetModels(doc, true, out _, out sheetErrors)`, который уже фильтрует листы по `CanBePrinted && !IsPlaceholder`. Загрузка централизована в `Core/SheetLoader.cs`.
- **Ошибки листов** — отсутствующий, пустой или состоящий только из пробелов `SheetName` является ошибкой экспорта. Это не warning и не fallback на `SheetNumber`.
- **Накопление ошибок** — все ошибки операции собираются через `StringBuilder`; процессоры возвращают один `ExportResult.Failure(errors.ToString())`, чтобы WorkerBridge передал полный текст в `ResultFile.Failed(...)` для Telegram Bot.
- **Контекст ошибки `SheetName`** — сообщение должно содержать минимум `SheetNumber`, чтобы пользователь мог исправить конкретный лист в Revit.

## Как добавить новый формат

1. Создать `Processors/{Fmt}ExportProcessor.cs` с реализацией `IExportProcessor`.
2. Добавить значение в `ExportType` (`Core/IExportProcessor.cs`).
3. Создать `{Fmt}ExportCommandHandler : ExportSingleHandler` и `{Fmt}DispatchedCommand : DispatchedRevitCommand<{Fmt}ExportCommandHandler>`.
4. Зарегистрировать процессор и хендлер в `ExportModuleModule.RegisterServices`.
5. Добавить кнопку в `RibbonPanelBuilder`.
6. При необходимости — обновить `AGENTS.md` и `ALGORITHM.md`.

## Результаты статического анализа (2026-06-15)

> Все критические и высокие риски (M0) исправлены. Ниже — оставшиеся проблемы, найденные при полном проходе по проекту.

### 🟡 Medium — качество кода / отладка

- **`CanExport` пишет причину отказа.** Все три `CanExport` логируют конкретную причину перед `return false`; координатор проверяет только выбранный процессор, чтобы не запускать лишние collectors других форматов. (M2)
- **PDF success без проверки файла.** Сейчас `PdfExportProcessor` доверяет `doc.Export(...) == true`. Проверку фактического `{RevitFileName}.pdf` нужно рассмотреть отдельно: она полезна против ложного success, но может дать false negative, если Revit создаёт файл с задержкой или альтернативным именем. Подробности — [`ALGORITHM.md`](ALGORITHM.md#4-на-рассмотрение-проверка-pdf-файла-после-docexport).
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
| Сборка (0 errors, 0 new warnings) | ✅ `Debug.R25` |

Детальный план — в [`ROADMAP.md`](../ROADMAP.md).

## Алгоритм

[`ExportModule/ALGORITHM.md`](ALGORITHM.md) — per-processor детали, контракты DTO, технические особенности.
