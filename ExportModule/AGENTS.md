# ExportModule — AI Agent Guide

Экспорт активного документа Revit в **PDF**, **DWG** (zip-архив по листам) и **NWC** (Navisworks-экспорт 3D-вида).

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
│   └── ExportCoordinator.cs               # Координатор: словарь процессоров
└── Processors/
    ├── PdfExportProcessor.cs              # PDF (R23+, обёрнут в #if !REVIT2019)
    ├── DwgExportProcessor.cs              # DWG per-sheet → ZIP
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
                        └─ ExportCoordinator.Export(uidoc, ExportType.Xxx, request)
                              └─ IExportProcessor.Execute(uidoc, request) → ExportResult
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
| DWG  | `02_DWG`   | `{RevitFileName}.zip`        | `DwgExportProcessor.DefaultDwgOptions` |
| NWC  | `05_NWC`   | `{RevitFileName}.nwc`        | `NwcExportProcessor.CreateNavisworksOptions` |

## Условная компиляция (universal code)

| Условие | Что под ним |
|---------|-------------|
| `!REVIT2019` | `PdfExportProcessor.cs`, `PdfExportCommandHandler.cs`, `PdfDispatchedCommand.cs`, PDF-кнопка в риббоне |
| `REVIT2019`  | `SheetModelHelper.GetViewSheetByNumber` — конструктор `FilterStringRule` требует булев `caseSensitive` (R23+ — нет). |

## Ключевые правила

- **`TransactionMode.ReadOnly`** на всех dispatched commands — сам экспорт DWG/PDF не требует транзакции; NWC внутри себя открывает транзакции для конфигурации 3D-вида.
- **NO `async/await` в `Execute`** — UI-поток Revit.
- **Кэш листов** — оба процессора PDF/DWG идут через `SheetModelHelper.GetSortedSheetModels(doc, true, out _)`, который уже фильтрует листы по `CanBePrinted && !IsPlaceholder`.

## Как добавить новый формат

1. Создать `Processors/{Fmt}ExportProcessor.cs` с реализацией `IExportProcessor`.
2. Добавить значение в `ExportType` (`Core/IExportProcessor.cs`).
3. Создать `{Fmt}ExportCommandHandler : ExportSingleHandler` и `{Fmt}DispatchedCommand : DispatchedRevitCommand<{Fmt}ExportCommandHandler>`.
4. Зарегистрировать процессор и хендлер в `ExportModuleModule.RegisterServices`.
5. Добавить кнопку в `RibbonPanelBuilder`.
6. При необходимости — обновить `AGENTS.md` и `ALGORITHM.md`.

## Известные ограничения (техдолг)

> ✅ M0 (Critical fixes) и M1 (DI + гигиена) выполнены — см. [ROADMAP.md](../ROADMAP.md).

### 🟠 High — потеря данных / зависание Revit

- *(пусто — M0 закрыл критические проблемы)*

### 🟡 Medium — качество кода / отладка

- **`CanExport` не пишет причину отказа.** Все три `CanExport` возвращают `false` без логирования «почему». Оператор видит только «skipped: preconditions not met».
- **`StopOnFirstError` объявлен в `ExportConfiguration`, но `ExportConfiguration` удалён** — больше не актуально.

### 🟢 Low — косметика

- `BimTaskExecutor` — `ResultFile.OutputFiles` всегда массив из 1 файла (хотя контракт поддерживает множество).
- `SheetModelHelper.SortSheetModels` — `StringBuilder(folderItems.Count())`: конструктору передаётся `count` вместо `capacity`, `Count()` выполняется впустую.

Детальный план — в [`ROADMAP.md`](../ROADMAP.md).

## Алгоритм

[`ExportModule/ALGORITHM.md`](ALGORITHM.md) — per-processor детали, контракты DTO, технические особенности.
