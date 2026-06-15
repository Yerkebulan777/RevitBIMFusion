# ExportModule — AI Agent Guide

Экспорт активного документа Revit в **PDF**, **DWG** (zip-архив по листам) и **NWC** (Navisworks-экспорт 3D-вида).

> **⚠️ При работе с Revit API внутри этого модуля** (Tier 3): не пишите `new FilteredElementCollector(...)` / `new Transaction(...)` / `LookupParameter` / `UnitUtils.*` руками. Используйте хелперы из `RevitUtils.Helpers.*` (Tier 2). Если нужного хелпера нет — добавьте его в `RevitUtils`, а не дублируйте. Полное правило с диаграммой слоёв и списком конкретных мест для рефакторинга — в [CONTRIBUTING.md → Слои зависимостей](../../CONTRIBUTING.md#слои-зависимостей-revitutils--nice3pointrevitextensions).

## Приоритет №1: 3 отдельные кнопки экспорта

> **Детальный план:** [`ROADMAP.md → Приоритет №1`](../ROADMAP.md#приоритет-№1-3-отдельные-кнопки-экспорта-на-риббоне).

Прямо сейчас одна кнопка «Export» гоняет все три формата последовательно. В первую очередь — заменить на три отдельные кнопки **PDF**, **DWG**, **NWC**, каждая со своим `ICommandHandler`.

**Ключевые требования:**
- Каждый handler использует **только `RevitUtils.Helpers.*` и `Nice3point.RevitExtensions`** — без ручного `FilteredElementCollector`, без `LookupParameter`, без `UnitUtils.*`
- `RevitUtils` — frozen zone (см. `RevitUtils/AGENTS.md`). Если нужного хелпера нет — добавить в `RevitUtils`, не дублировать

---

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

## Будущий поток (после разделения на 3 кнопки)

```
[Риббон]  PdfDispatchedCommand │ DwgDispatchedCommand │ NwcDispatchedCommand
              └─ DispatchedRevitCommand<PdfCommandHandler> (CommonUtils)
              └─ DispatchedRevitCommand<DwgCommandHandler>
              └─ DispatchedRevitCommand<NwcCommandHandler>
                   └─ DI-scope → Handler.Execute(...)
                        ├─ Проверка activeUIDocument
                        ├─ Build ExportRequest (ExportRequest.FromDocument)
                        └─ ExportCoordinator.Export(uidoc, ExportType.Xxx, request)
                              └─ IExportProcessor.Execute(uidoc, request) → ExportResult
```

> **Текущий поток (до рефакторинга):** одна кнопка → `ExportModuleDispatchedCommand` → `ExportModuleCommandHandler` → все три формата последовательно. После разделения — удалить общий `ExportModuleCommandHandler`.

Контракты DTO — [`ExportModule/ALGORITHM.md`](ALGORITHM.md#2-контракты-dto).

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
3. Зарегистрировать в `ExportModuleModule.RegisterServices` как `services.AddTransient<IExportProcessor, FmtExportProcessor>()`.
4. При необходимости — обновить `AGENTS.md` и `ALGORITHM.md`.

## Известные ограничения (техдолг)

### 🔴 Critical — сломает плагин в production

- **`NwcExportProcessor.CanExport()` — performance-бомба.** Вызывает `get_Geometry(new Options())` на **каждом элементе** документа. На проекте с 100k+ элементов — минуты выполнения, гигабайты RAM, риск OOM. **Фикс:** достаточно проверки категории (`e.Category != null`).
- **`ExportCoordinator.ToDictionary(p => p.Type)` — crash при дубликате ключа.** Если два `IExportProcessor` зарегистрированы с одинаковым `ExportType`, `ArgumentException` в рантайме при первом вызове. `ExportCoordinator` — `AddTransient`, а процессоры тоже `AddTransient` — теоретически возможна ситуация с дублем. **Фикс:** `ToDictionary(...)` с хендлером дубликатов, или `AddSingleton`.

### 🟠 High — потеря данных / зависание Revit

- **`DwgExportProcessor.ExportSheetsToDwg` — `Thread.Sleep(100)` на UI-потоке.** На 100 листах = 10s фриза Revit. `SpinWait spinWait = new(); spinWait.SpinOnce()` — бесполезный код. Комментарий «для стабильности» маскирует реальную проблему (гонка).
- **`NwcExportProcessor.PrepareDocumentForNwcExport` — удаляет CAD-импорты без backup.** `doc.Delete(cadImportIds)` коммитится до основного экспорта. Если NWC-экспорт упадёт, CAD-связи потеряны навсегда.
- **`NwcExportProcessor.GetOrCreate3DView` — permanent мусор в проекте.** 3D-вид `"3DNavisView"` создаётся и коммитится. Если экспорт упадёт — вид остаётся в браузере проекта навсегда.
- **`SheetModelHelper.IsValidSheet` — магический фильтр `sheetNumber is > 0 and < 500`.** Листы с номером `0` или `>= 500` молча исключаются из экспорта без логирования. Никто не узнает, что лист не уехал.


### 🟡 Medium — качество кода / отладка

- **Логгеров `ILogger<T>` нет в процессорах.** `PdfExportProcessor`, `DwgExportProcessor`, `NwcExportProcessor` не получают `ILogger` через DI.
- **`CanExport` не пишет причину отказа.** Все три `CanExport` возвращают `false` без логирования «почему». Оператор видит только «skipped: preconditions not met».
- **`NwcExportProcessor` — пустые catch-блоки.** `catch { _ = transaction.RollBack(); }` — ошибка проглатывается, stack trace теряется.
- **`ExportResult` и `ExportRequest` — mutable классы.** `public set` на всех свойствах. Любой процессор может мутировать общий объект.
- **`StopOnFirstError` объявлен в `ExportConfiguration`, но `ExportCoordinator.Export` его не уважает.**

### 🟢 Low — косметика

- `PdfExportProcessor` — `Stopwatch` не останавливается при `success == false`.
- `DwgExportProcessor` — `SpinWait` объявлен и дёрнут один раз, не используется в цикле.
- `BimTaskExecutor` — `ResultFile.OutputFiles` всегда массив из 1 файла (хотя контракт поддерживает множество).
- `SheetModelHelper.SortSheetModels` — `StringBuilder(folderItems.Count())`: конструктору передаётся `count` вместо `capacity`, `Count()` выполняется впустую.

Детальный план — в [`ROADMAP.md`](../ROADMAP.md).

## Алгоритм

[`ExportModule/ALGORITHM.md`](ALGORITHM.md) — per-processor детали, контракты DTO, технические особенности.
