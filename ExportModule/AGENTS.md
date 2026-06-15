# ExportModule — AI Agent Guide

Экспорт активного документа Revit в **PDF**, **DWG** (zip-архив по листам) и **NWC** (Navisworks-экспорт 3D-вида).

> **⚠️ При работе с Revit API внутри этого модуля** (Tier 3): не пишите `new FilteredElementCollector(...)` / `new Transaction(...)` / `LookupParameter` / `UnitUtils.*` руками. Используйте хелперы из `RevitUtils.Helpers.*` (Tier 2). Если нужного хелпера нет — добавьте его в `RevitUtils`, а не дублируйте. Полное правило с диаграммой слоёв и списком конкретных мест для рефакторинга — в [CONTRIBUTING.md → Слои зависимостей](../../CONTRIBUTING.md#слои-зависимостей-revitutils--nice3pointrevitextensions).

## Структура

```
ExportModule/
├── ExportModuleModule.cs                  # DI-регистрация (только CommandHandler на текущий момент)
├── ALGORITHM.md                           # Реальный поток и контракты
├── Commands/
│   └── ExportModuleCommandHandler.cs      # ICommandHandler — точка входа
├── Core/
│   ├── IExportProcessor.cs                # Контракт процессора + ExportType enum
│   ├── ExportRequest.cs                   # Входной DTO (+ ExportConfiguration)
│   ├── ExportResult.cs                    # Выходной DTO (Success / Failure factories)
│   └── ExportCoordinator.cs               # Координатор: словарь процессоров
└── Processors/
    ├── PdfExportProcessor.cs              # PDF (R23+, обёрнут в #if !REVIT2019)
    ├── DwgExportProcessor.cs              # DWG per-sheet → ZIP
    └── NwcExportProcessor.cs              # NavisworksExportOptions на 3D-виде
```

## Поток команды

```
[Риббон]  ExportModuleDispatchedCommand
              (Commands/Dispatched/ExportModuleDispatchedCommand.cs)
              └─ DispatchedRevitCommand<ExportModuleCommandHandler> (CommonUtils)
                   └─ DI-scope → ExportModuleCommandHandler.Execute(...)
                        ├─ Проверка activeUIDocument и сохранения документа
                        ├─ TaskDialog подтверждения запуска
                        ├─ Build ExportRequest (ExportRequest.FromDocument)
                        ├─ new ExportCoordinator(...)  ← ⚠ см. «Известные ограничения»
                        └─ Для каждого формата: coordinator.Export(uidoc, type, request)
                              └─ IExportProcessor.Execute(uidoc, request) → ExportResult
```

Контракт см. в `Core/IExportProcessor.cs`:

```csharp
ExportType  Type          { get; }   // Pdf | Dwg | Nwc
string      FileExtension { get; }   // ".pdf" | ".zip" | ".nwc"
string      FolderName    { get; }   // "03_PDF" | "02_DWG" | "05_NWC"
ExportResult Execute(UIDocument uidoc, ExportRequest request);
bool        CanExport(UIDocument uidoc);
```

## Соглашения по папкам

Все процессоры пишут в `{BaseExportDirectory}\{FolderName}\`. По умолчанию
`ExportRequest.FromDocument` кладёт базу в `{RevitFolder}\Export`.

| Тип  | Папка      | Файл на выходе              | Источник опций |
|------|------------|------------------------------|----------------|
| PDF  | `03_PDF`   | `{RevitFileName}.pdf`        | `PdfExportProcessor.CreatePDFOptions` |
| DWG  | `02_DWG`   | `{RevitFileName}.zip`        | `DwgExportProcessor.DefaultDwgOptions` |
| NWC  | `05_NWC`   | `{RevitFileName}.nwc`        | `NwcExportProcessor.CreateNavisworksOptions` |

## Условная компиляция (universal code)

| Условие | Что под ним |
|---------|-------------|
| `!REVIT2019` | Весь файл `PdfExportProcessor.cs` — `PDFExportOptions` добавлен в Revit 2022. На R19 PDF недоступен. |
| `REVIT2019`  | `SheetModelHelper.GetViewSheetByNumber` — конструктор `FilterStringRule` требует булев `caseSensitive` (R23+ — нет). |
| `NET5_0_OR_GREATER` | Не используется в модуле на текущий момент. `ZipFile.CreateFromDirectory` работает на обеих платформах. |

## Ключевые правила

- **`TransactionMode.ReadOnly`** на `ExportModuleDispatchedCommand` — сам экспорт DWG/PDF не требует транзакции; NWC внутри себя открывает транзакции для конфигурации 3D-вида и потенциально для удаления CAD-связей.
- **NO `async/await` в `Execute`** — UI-поток Revit.
- **Деструктивные операции делать только с явного согласия пользователя.** NWC-процессор сейчас удаляет CAD-связи без подтверждения — см. «Известные ограничения».
- **Кэш листов** — оба процессора PDF/DWG идут через `SheetModelHelper.GetSortedSheetModels(doc, true, out _)`, который уже фильтрует листы по `CanBePrinted && !IsPlaceholder` и валидному номеру.

## Как добавить новый формат

1. Создать `Processors/{Fmt}ExportProcessor.cs` с реализацией `IExportProcessor`.
2. Добавить значение в `ExportType` (`Core/IExportProcessor.cs`).
3. Зарегистрировать в `ExportModuleModule.RegisterServices` (сейчас — вручную в словарь `ExportCoordinator`; см. ограничения ниже).
4. При необходимости — обновить `AGENTS.md` и `ALGORITHM.md`.

## Известные ограничения (техдолг)

- `ExportCoordinator` инстанцирует процессоры через `new` в конструкторе — DI не используется, логгеры в процессорах фактически мёртвые.
- `ExportModuleCommandHandler` сам конструирует `ExportCoordinator` с `loggerFactory.CreateLogger<>()` — обход DI.
- `TaskDialog` в `ExportModuleCommandHandler.Execute` не позволяет выбирать форматы — флаги `ExportConfiguration` захардкожены `true/true/true`.
- `StopOnFirstError` объявлен в `ExportConfiguration`, но `ExportCoordinator.Export` его не уважает.
- `DwgExportProcessor.ExportSheetsToDwg` вызывает `Thread.Sleep(100)` на каждый лист — на больших моделях блокирует UI-поток.
- `NwcExportProcessor.PrepareDocumentForNwcExport` без спроса удаляет CAD-связи внутри транзакции — деструктивно.
- `ExportModuleDispatchedCommand` не помечен `[CopyResultToClipboard]`.

Детальный план — в `ROADMAP.md` (раздел «ExportModule — техдолг»).

## Алгоритм

[`ExportModule/ALGORITHM.md`](ALGORITHM.md)
