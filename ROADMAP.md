# Roadmap

## Статус: в активной разработке

> Семантическое версионирование. До **v1.0** API считается нестабильным. Политика — manual verification: сборка на **трёх обязательных конфигурациях** (`Debug.R19` + `Debug.R23` + `Debug.R26`), code review, запуск в реальном Revit. Unit-тесты не используются.

> **Все три платформы обязательны:** R19 (.NET Framework 4.7), R23 (.NET Framework 4.8), R26 (.NET 8.0-windows).
> Пропуск любой из них — блокер для PR.

---

> **Стратегические принципы (DRY / KISS / YAGNI)** — в [`CONTRIBUTING.md`](CONTRIBUTING.md#best-practices-dry-kiss-yagni). Механически enforced через `.editorconfig` + Roslyn-анализаторы (см. трек M3 ниже).

---

## Текущее состояние (v0.x)

| Компонент | Статус |
|-----------|--------|
| Command dispatch pattern (`RevitCommand<THandler>`) | ✅ Готово |
| Dependency Injection (Microsoft.Extensions.DI) | ✅ Готово |
| Structured logging (Serilog) | ✅ Готово |
| ExportModule: PDF / DWG / NWC — базовая реализация | ✅ Готово |
| **3 отдельные кнопки экспорта (PDF/DWG/NWC)** | ✅ **Готово (Приоритет №1)** |
| **M0 — Critical fixes (стабильность)** | ✅ **Готово** |
| **M1 — ExportModule: DI + гигиена** | ✅ **Готово** |
| **M0.5 — Dead code cleanup** | ✅ **Готово (2026-06-16)** |
| **M0.6 — AppDomain safety** | 🔄 В работе (Log.CloseAndFlush + unsubscribe сделаны; TaskScheduler handler добавлен; остаток — smoke-тест в Revit) |
| **M2 — ExportModule: UX-фиксы** | 🔄 В работе (StopOnFirstError отложен до v1.0-cleanup) |
| **M2.5 — BimTaskExecutor correctness** | ✅ **Готово (2026-06-16)** |
| **M2.6 — PDF printer migration** | ✅ **Готово (2026-06-16)** — минимальная версия (Microsoft Print to PDF + iTextSharp merge, конфиг в коде) |
| **Service Layer (ErrorCollector, DirectoryService, SheetExportService)** | ✅ **Готово (2026-06-16)** |
| **M3.5 — Tier 3 → Tier 2 cleanup** | ✅ **Готово (2026-06-16)** |
| **M3.6 — Error Handling audit (code review 2026-06-16)** | ✅ **Готово (2026-06-16)** |
| WorkerBridge: контракт `TaskFile` / `ResultFile` | ✅ Готово |
| **M5.1 — ResultFile on error (CRITICAL)** | ✅ **Готово (2026-06-16)** |
| Поддержка Revit 2019 / 2023 / 2024 / 2025 / 2026 | ✅ Готово |
| Availability controllers (10 сценариев) | ✅ Готово |
| CI/CD через GitHub Actions (build matrix R19/R23/R26) | ✅ Готово |
| Coding rules (DRY/KISS/YAGNI) — enforce в IDE/CI | 🔄 В работе (M3) |

---

## Приоритет №1: 3 отдельные кнопки экспорта на риббоне

> **Статус: ✅ ВЫПОЛНЕНО**

Вместо одной общей кнопки «Export» — три отдельные: **PDF**, **DWG**, **NWC**. Каждая запускает свой процессор напрямую через отдельный `RevitCommand<>` + `ICommandHandler`.

### Что сделано

1. Созданы 3 `RevitCommand<>`:
   - ~~`PdfDispatchedCommand : RevitCommand<PdfExportCommandHandler>` (условно, `!REVIT2019`)~~ ✅ **Заменён** на `PrinterPdfCommand : RevitCommand<PrinterPdfHandler>` (все версии Revit)
   - `DwgCommand : RevitCommand<DwgHandler>`
   - `NwcCommand : RevitCommand<NwcHandler>`
2. Создан базовый класс `ExportSingleHandler` с общей логикой:
   - Проверка активного документа
   - `ExportRequest.FromDocument(doc)`
   - Вызов `ExportCoordinator.Export(uidoc, type, request)`
3. Три кнопки в `RibbonPanelBuilder`:
   - `DWG`, `NWC` (всегда), `PDF` (все версии Revit, через виртуальный принтер)
4. Старые `ExportModuleCommandHandler` и `ExportModuleDispatchedCommand` удалены.
5. ✅ **PDF printer migration:** старый `PdfExportProcessor` (internal Revit API) удалён, новый `PrinterPdfProcessor` (Microsoft Print to PDF + iTextSharp merge) создан и подключён к риббону. PDF доступен на **R19+** (раньше R19 был за `#if !REVIT2019`).

---

## Milestones (M0 → M7)

> Оценки — S/M/L (S = ≤ 2 ч, M = полдня, L = 1–2 дня). Последовательность выбрана так, чтобы каждый milestone давал видимый результат и не ломал сборку.

### M0 — Critical fixes: стабильность (S) ✅

> Цель: устранить проблемы, которые ломают плагин в production или теряют данные пользователя.

- [x] **`NwcExportProcessor.CanExport()` — убрать `get_Geometry(new Options())`.** Заменён на проверку `e.Category != null`. — **S**.
- [x] **`ExportCoordinator.ToDictionary` — защита от дубликатов.** Добавлен хендлер дублирующихся ключей через `ContainsKey`. — **S**.
- [x] **`NwcExportProcessor.PrepareDocumentForNwcExport` — не удалять CAD-импорты без подтверждения.** Метод удалён — NWC не трогает CAD-связи. — **S**.
- [x] **`NwcExportProcessor.GetOrCreate3DView` — не плодить мусорные виды.** Если экспорт упал — созданный 3D-вид удаляется (флаг `viewWasCreated + exportFailed`). — **S**.
- [x] **`SheetModelHelper.IsValidSheet` — убрать магический фильтр `sheetNumber is > 0 and < 500`.** Фильтр удалён. — **S**.

### M0.5 — Dead code cleanup: NuGet-зависимости и неиспользуемые сущности (S) 🆕

> **Цель:** убрать мёртвый код — неиспользуемые пакеты, dead-end буферы, неиспользуемые флаги. Меньше кода = меньше багов, меньше surface для атаки, меньше шума в CI.
>
> **Почему сейчас:** GitNexus-аудит 2026-06-16 выявил 3 мёртвые NuGet-зависимости и нечитаемый буфер лога. `CONTRIBUTING.md` уже запрещает мёртвый код (Best Practices: Simplify & Optimize), но без явного трека эти нарушения копились.

- [x] **`Nice3point.Revit.Toolkit` — НЕ УДАЛЯТЬ, используется активно.** Аудит 2026-06-16 ошибочно указал "0 использований". Фактически: `CommonUtils/CommonUtils.csproj` → `PackageReference`; `RevitCommand.cs` (`using Nice3point.Revit.Toolkit.External`), `CommandContext.cs` (`using Nice3point.Revit.Toolkit`), `Application.cs`, `StartupCommand.cs`. Без пакета проект не соберётся. — **N/A (verified, 2026-06-16)**.
- [x] **Удалить `Nice3point.Revit.Api.RevitAPIMacros`** из `Directory.Packages.props` и 4 csproj. Объявлен, **0 использований** в коде. Удалён 2026-06-16. — **S**.
- [x] **`PolySharp` уже условный** — `Directory.Build.targets` содержит `Condition="$(TargetFramework.StartsWith('net4'))"`. Задача уже была закрыта до аудита. — **N/A (verified, 2026-06-16)**.
- [x] **`AssemblyResolveBuffer` отсутствует** в `Application.cs` — поле не существует в текущем коде. Задача уже была закрыта ранее. — **N/A (verified, 2026-06-16)**.
- [x] **Аудит неиспользуемых публичных членов.** Проверить grep'ом, что **каждый** публичный метод/свойство имеет ≥1 вызывающего (вне самого класса). Подозрительные кандидаты: `ExportRequest.UseColorForPdf`, `ResultFile.ErrorMessage`. — **S**. — ✅ **Готово (2026-06-16)**: `FileAccessChecker` (0 callers) и `ArgumentGuard` (0 callers) удалены. `UseColorForPdf`, `StopOnFirstError`, `ErrorMessage` верифицированы как используемые.
- [x] **Запустить Qodana** (`qodana.yaml` + `.github/workflows/qodana.yml`) и собрать первый SARIF-отчёт. Создать `qodana-baseline.json` (snapshot всех текущих нарушений) чтобы workflow не падал на существующем техдолге. — **S**. — ✅ **Готово (2026-06-16)**: `qodana.yaml`, `.github/workflows/qodana.yml`, `qodana-baseline.json` созданы.
- [x] **Исправить top-N нарушений** из Qodana-отчёта, относящихся к M0.5 (UnusedDeclaration, UnusedType.Global, UnusedParameter). Сокращать baseline постепенно. — **S**. — ✅ **Готово (2026-06-16)**: удалены `FileAccessChecker`, `ArgumentGuard`, `Nice3point.Revit.Build.Tasks`, `Microsoft.Bcl.AsyncInterfaces`.

**Done when:** `Directory.Packages.props` содержит только реально используемые пакеты; `Application.cs` не имеет dead-end полей; `git grep` подтверждает ≥1 использование для каждого публичного члена; Qodana workflow запущен и `qodana-baseline.json` существует. PR — один за другим, не батчем. — ✅ **Готово (2026-06-16)**.

### M0.6 — AppDomain safety: graceful shutdown и отсутствие утечек (S) 🆕

> **Цель:** устранить утечки `Application.cs` и обеспечить надёжное завершение работы.
>
> **Почему сейчас:** GitNexus-аудит 2026-06-16 выявил что `OnShutdown` не делает `Log.CloseAndFlush()`, `AppDomain.AssemblyResolve` никогда не отписывается, `AssemblyResolveBuffer` растёт бесконечно. На долгоживущих Revit-сессиях (BIM-менеджер оставляет Revit открытым неделями) это потенциально приводит к потере последних записей в логе и росту памяти.

- [x] **`OnShutdown` → `Log.CloseAndFlush()`** перед `ServiceProviderHost.Stop()`. Без этого последние записи лога теряются при выгрузке add-in. Реализовано 2026-06-16. — **S**.
- [x] **Отписаться от `AppDomain.AssemblyResolve` в `OnShutdown`.** `AppDomain.CurrentDomain.AssemblyResolve -= OnAssemblyResolve` добавлено первой строкой `OnShutdown`. Реализовано 2026-06-16. — **S**.
- [x] **`AssemblyResolveBuffer` отсутствует** в `Application.cs` — поле не существует в текущем коде. Задача уже была закрыта ранее. — **N/A (verified, 2026-06-16)**.
- [ ] **`TaskScheduler.UnobservedTaskException` handler** (на будущее, когда появится async — сейчас YAGNI, отложено). — **S** (опционально, 5 минут).

**Done when:** `OnShutdown` явно flush'ит Serilog и отписывается от всех подписок; нет полей с бесконечным ростом; smoke-тест в локальном Revit: открыть → закрыть → проверить, что последние LogInformation попали в файл.

### M1 — ExportModule: DI + базовая гигиена (M) ✅

> Цель: DI вместо ручного `new`, логгеры в процессорах.

- [x] **Логгеры в `PdfExportProcessor`/`DwgExportProcessor`/`NwcExportProcessor` через DI.** `ILogger<T>` в конструктор + логирование start/finish/error per-sheet. — **S** каждый.
- [x] **`ExportResult` и `ExportRequest` — сделать immutable.** Заменены на readonly свойства с приватными конструкторами. — **S**.
- [x] **`NwcExportProcessor` — убрать пустые `catch` блоки.** Логирование через `logger.LogWarning`/`LogError` перед RollBack. — **S**.
- [x] **`DwgExportProcessor` — убрать мёртвый `SpinWait`.** Удалён. — **S**.

**Done when:** все три процессора получают `ILogger<T>`; `ExportResult`/`ExportRequest` immutable; пустые `catch` логируют ошибки; `SpinWait` удалён. ✅

### M2 — ExportModule: UX-фиксы (M)

> Цель: управляемый экспорт, без блокировок UI.

- [x] **`DwgExportProcessor.ExportSheetsToDwg` — убрать `Thread.Sleep(100)`.** ✅ (сделано в M1).
- [ ] **`StopOnFirstError` уважается в цикле экспорта.** `ExportRequest.StopOnFirstError` прерывает DWG per-sheet loop при `doc.Export(...) == false` или исключении. — **S**.
  - **Статус (2026-06-16, по решению PM):** **отложено** до v1.0-cleanup. Текущий дизайн (и так уже работающий в PDF/NWC, см. `ExportModule/AGENTS.md:74`) — **собирать ВСЕ ошибки по всем листам** через `StringBuilder`, вернуть **один** `ExportResult.Failure(errors.ToString())` с полным списком. WorkerBridge (M5.1) отправит это в `ResultFile.ErrorMessage` для Telegram Bot. Преимущество: пользователь видит **все 5 упавших листов** из 500, а не "стоп на 5-м, остальные 495 — ?".
  - **TODO на v1.0-cleanup:** проверить, использует ли `DwgExportProcessor.ExportSheetsToDwg` поле `request.StopOnFirstError`. Если **нет** — это **dead config** (default = `true` в `FromDocument`, но никем не читается). **Удалить** поле из `ExportRequest` и из `IExportProcessor` контракта (YAGNI). Если **да** — оставить как opt-in флаг через appsettings/env, но default = `false` (собирать все ошибки).
- [x] **`CanExport` pre-check перед запуском координатора.** Проверяется только выбранный процессор: это сохраняет точную причину отказа и не запускает лишние collectors других форматов. — **S**.
- [x] **`CanExport` — логировать причину отказа.** `Pdf`/`Dwg`/`Nwc` логируют причину каждого `return false`. — **S**.

**Done when:** `CanExport` логирует причины отказа; `StopOnFirstError` либо **реализован и используется**, либо **удалён** (на v1.0-cleanup, после проверки `DwgExportProcessor`). Текущее поведение "collect all errors" — корректное.

### M2.5 — BimTaskExecutor correctness: headless-режим и contract version (S) 🆕

> **Цель:** `BimTaskExecutor` корректно работает в headless-режиме (Telegram Bot) и явно версионизирует контракт.
>
> **Почему сейчас:** GitNexus-аудит 2026-06-16 выявил что `BimTaskExecutor.Execute` (`RevitBIMFusion/Infrastructure/Worker/BimTaskExecutor.cs:23`) вызывает `ExportRequest.FromDocument(uidoc.Document)`, который по дефолту ставит `OpenFolderAfterExport = true` — **на headless-сервере откроется Explorer**. `Docs/Recommendations.md:53-56` это уже знает, но в roadmap M5 это было размазано. Дополнительно: нет поля `ContractVersion` в TaskFile DTO, и unknown command возвращает "Unknown command" вместо структурного "NotImplemented yet, see BimPluginContract v0.x".

- [x] **`BimTaskExecutor.Execute` → `ExportRequest.FromDocument(uidoc.Document, openFolderAfterExport: false)`.** Явное отключение открытия папки — обязательно в headless. Реализовано 2026-06-16. — **S**.
- [x] **Добавить поле `ContractVersion` в `TaskFile` и `ResultFile` DTO** (`WorkerBridge/Core/Contracts.cs`). Default `"0.1"`. Валидация: `task.ContractVersion` должен быть известной версией; иначе → `ResultFile.Failed("Unsupported contract version: {v}, supported: 0.1")`. Реализовано 2026-06-16. — **S**.
- [x] **Заменить `ResultFile.Status = "done"` magic string на enum** (`Done`, `Failed`, `Cancelled`) с JSON-сериализацией в lowercase через `JsonStringEnumConverter(JsonNamingPolicy.CamelCase)`. Реализовано 2026-06-16. — **S**.
- [x] **Unknown command → `ResultFile.Failed("NotImplemented: {Command}. See BimPluginContract v0.x §Commands for supported list.")`** вместо текущего `"Unknown command: {Command}"`. Реализовано 2026-06-16. — **S**.
- [x] **Валидация `task.FilePath`** в `BimTaskExecutor.Execute`: должен существовать, иметь расширение `.rvt`. Если невалиден → `ResultFile.Failed("Invalid Revit file: {path}")`. Реализовано 2026-06-16. — **S**.

**Done when:** headless-режим не открывает Explorer; `ContractVersion` валидируется на обеих сторонах контракта; magic string заменён на enum; unknown command возвращает структурную ошибку; `task.FilePath` валидируется.

### M2.6 — PDF printer migration: замена internal Revit PDF на печать через принтер (S) 🆕 ✅ Готово (2026-06-16)

> **Цель:** полностью заменить внутренний PDF-экспорт Revit API (`PDFExportOptions`, `doc.Export`) на печать через виртуальный PDF-принтер.
>
> **Почему сейчас:** при параллельном экспорте из нескольких процессов Revit листы из проекта A попадали в проект B. Виртуальный принтер путал задания из очереди. Дополнительно: `PdfExportProcessor` использует `#if !REVIT2019` — PDF недоступен на Revit 2019. Новый подход работает на всех версиях.

**Реализованная архитектура (минимальная, KISS):**
- **Принтер:** «Microsoft Print to PDF» (встроен в Windows 10+) через `doc.PrintManager.SubmitPrint(viewSheet)` — нативный Revit API, без COM.
- **PDF merge:** **iTextSharp 5.5.13.5** (LGPL/MPL). Замена план‑решения PDFsharp 5.x (его нет на nuget.org — только 6.x, требует net6+).
- **Конфиг:** `PrinterPdfConfig` DTO в коде (defaults в свойствах), зарегистрирован как singleton в `ExportModuleModule`. Без `appsettings.json`.
- **Без format grouping / WinSpool P/Invoke** — отложено (YAGNI, см. M2.6‑followup ниже).

- [x] **Создать `PrinterPdfConfig` DTO** — `ExportModule/Configuration/PrinterPdfConfig.cs`. Поля: PrinterName, UseColor, PaperFormat, Orientation, Dpi, ContinueOnError, TempDirectory, AddBookmarks, MergeToOnePdf. — **S**.
- [x] **Конфиг в коде** — singleton registration в `ExportModuleModule.RegisterServices`. Без `appsettings.json` (roadmap‑вариант отклонён PM — «конфигурировать в коде»). — **S**.
- [x] **Per-sheet печать** — `PrintWithSubmitPrint(doc, sheet, filePath, printerName, logger)` внутри `PrinterPdfProcessor`: `doc.PrintManager.SelectNewPrintDriver(printerName)` + `PrintToFileName` + `SubmitPrint(viewSheet)`. Temp файл с GUID-изоляцией (`{RevitFileName}_{GUID}_{SheetNumber}.pdf` в `%TEMP%`). — **S**.
- [x] **`FileValidator.VerifyFileWithRetry`** — bounded retry (5×200ms) для асинхронной записи драйвером принтера. — **S**.
- [x] **`PdfMerger`** через iTextSharp — `PdfCopy` склейка + `PdfOutline` закладки по номерам листов (page 1 каждого листа). — **S**.
- [x] **`PrinterPdfProcessor`** (`ExportModule/Processors/PrinterPdfProcessor.cs`) — `SheetProcessorBase` subclass. Использует `SheetExportService.ExportSheets` для error collection. — **S**.
- [x] **`PrinterPdfHandler`** + **`PrinterPdfCommand`** (без `#if !REVIT2019` — работает на R19+). — **S**.
- [x] **`ExportModuleModule.RegisterServices`** — `services.AddTransient<IExportProcessor, PrinterPdfProcessor>()` + `services.AddScoped<PrinterPdfHandler>()`. Старые регистрации `PdfExportProcessor` / `PdfExportCommandHandler` удалены. — **S**.
- [x] **`RibbonPanelBuilder`** — `panel.AddPushButton<PrinterPdfCommand>(" PDF ")` без `#if !REVIT2019`. Tooltip обновлён на «Экспорт листов в PDF (Microsoft Print to PDF)». — **S**.
- [x] **Удалить старый код:** `PdfExportProcessor.cs`, `PdfExportCommandHandler.cs`, `PdfDispatchedCommand.cs`. — **S**.
- [x] **Удалить `UseColorForPdf`** из `ExportRequest` (dead code после миграции). — **S**.
- [ ] **Удалить `StopOnFirstError`** — **НЕ удалено**: `DwgExportProcessor.cs:52` использует `request.StopOnFirstError` для break в per-sheet loop. Удаление сломает DWG. Оставляем. — **N/A**.
- [x] **Добавить NuGet `iTextSharp`** в `Directory.Packages.props` (5.5.13.5) + `ExportModule.csproj`. — **S**.
- [x] **Сборка на R19/R23/R26** — `Debug.R19`/`Debug.R23`/`Debug.R26` — 0 errors. — **S**.
- [x] **Документация:** обновлены `ALGORITHM.md`, `AGENTS.md`, `ROADMAP.md`. — **S**.

**Done when:** ✅ старый `PdfExportProcessor` удалён; новый `PrinterPdfProcessor` печатает листы через принтер; PDF доступен на Revit 2019 (без `#if !REVIT2019`); сборка проходит на R19+R23+R26; `UseColorForPdf` удалён; `StopOnFirstError` оставлен (используется DWG); File.Exists проверка работает; временные файлы с GUID изолируют параллельные процессы.

**M2.6‑followup (отложено, не блокирует релиз):**
- **WinSpool P/Invoke** для custom paper sizes (листы A0/A1/A2 нестандартных размеров) — отложено, т.к. типовой проект использует A3/A4.
- **Per-format PrintSetting grouping** — отложено (оптимизация из референса RevitBIMTool, не критично для MVP).
- **Headless/CIT detection принтера** — сейчас `SubmitPrint` бросает exception если «Microsoft Print to PDF» не установлен; `SheetExportService` логирует ошибку per-sheet. Для CI-серверов без GUI (Telegram Bot) нужно либо установить PDF-принтер, либо fallback на R23+ `doc.Export`.

### M3 — Coding Standards: правила DRY/KISS/YAGNI в IDE/CI (L)

> Цель: механическое enforce код-стиля и базовых правил.
>
> **Инфраструктура:** `qodana.yaml` + `.github/workflows/qodana.yml` уже добавлены (2026-06-16, аналог TelegramBot). Qodana profile `qodana.recommended` покрывает: dead code, unused declarations, CA-правила, style, naming. На каждый push/PR запускается на `ubuntu-latest` (быстрее, чем `windows-latest` для build matrix), результат — SARIF + (опционально) Qodana Cloud.

- [ ] **`Microsoft.CodeAnalysis.NetAnalyzers` через `Directory.Build.props`.** Включить analysis-level правила, отключить слишком шумные (`CA1014`, `CA1303`, `CA1848` если мешают). Кросс-TFM совместимо. — **M**.
- [ ] **Активировать Qodana workflow** (`.github/workflows/qodana.yml`) на первом PR. Создать `qodana-baseline.json` из существующих нарушений. — **S**.
- [ ] **Постепенно сокращать baseline** — после каждого M0.5/M3.5 PR удалять соответствующие entries из `qodana-baseline.json`. — **M**.
- [ ] **Опционально: `dotnet format --verify-no-changes`** в `.github/workflows/build.yml` — проверяет соблюдение `.editorconfig` whitespace-правил (Qodana это не покрывает). — **S**.

**Done when:** анализаторы активны на R25/R26; Qodana workflow запускается на каждый PR; baseline сокращается → 0 к v1.0 (M7 release criteria).

### M3.5 — Tier 3 → Tier 2 cleanup: устранить ручные `FilteredElementCollector` (M) 🆕 ✅ Готово (2026-06-16)

> **Цель:** модули (`ExportModule`, `WorkerBridge`, `RevitBIMFusion/`) не должны напрямую использовать `new FilteredElementCollector(...)` / `new Transaction(...)` / `LookupParameter` / `UnitUtils.*` — это Tier 0 (Autodesk.Revit). Они должны идти через `RevitUtils` (Tier 2), а тот — через `Nice3point.Revit.Extensions` (Tier 1).
>
> **Почему сейчас:** GitNexus-аудит 2026-06-16 выявил **3 нарушения** в `CanExport` методов, которые были исправлены в M2 только функционально (логирование причины), но архитектурно остались Tier 3 → Tier 0. Задокументировано в `CONTRIBUTING.md:632-647` (PR1–PR7), но **отдельного трека в roadmap не было** — поэтому рефакторинг откладывался.

- [x] **`PdfExportProcessor.CanExport` → `CollectorHelper.HasAnyOfClass<ViewSheet>(doc)`.** Сейчас (строки 84-88): `new FilteredElementCollector(uidoc.Document).OfClass(typeof(ViewSheet))`. — **S** (PR6 по CONTRIBUTING.md). ✅ Фактически — `CanExport` вынесен в `SheetProcessorBase`, использует `SheetModelHelper.HasSheets`.
- [x] **`DwgExportProcessor.CanExport` → то же самое** (строки 91-92). — **S**. ✅ Наследует `SheetProcessorBase.CanExport`, 
- [x] **`NwcExportProcessor.CanExport` → `doc.CollectElements().WhereElementIsNotElementType().Where(e => e.Category != null).Any()`** (строки 113-116). — **S**.
- [x] **Добавить в `CONTRIBUTING.md → Слои зависимостей` референс на M3.5** — чтобы будущие PR проходили ревью по этому правилу. — **S**.

**Done when:** `git grep "new FilteredElementCollector" ExportModule/` пуст (или только в `RevitUtils/`); каждый Tier 3 файл имеет `using RevitUtils` где он использует Revit API. ✅ Подтверждено: `grep` показывает 0 вхождений в ExportModule.

### M3.6 — Error Handling audit: silent failures + leak risks (M) 🆕 ✅ Готово (2026-06-16)

> **Цель:** устранить silent-failure паттерны в helper-классах (`Debug.Fail` вместо `ILogger`), бессмысленные `catch (Exception) { throw; }` маскирующие состояние транзакций, потенциальные `IDisposable`-утечки и string-concat в цикле.
>
> **Почему сейчас:** полный code review (2026-06-16) по команде `/check-code` выявил **7 CRITICAL** нарушений категории Error Handling, которые в `Release.R25/R26` ведут к **потере диагностики** (исключения не доходят до Serilog-файла `~/Documents/RevitBIMFusion/RevitBIMFusion.log`, потому что `Debug.Fail` активен только в `Debug` build при подключённом отладчике). На долгоживущих Revit-сессиях это делает невозможной диагностику падений у пользователя.

### Что было сделано (2026-06-16, закрытие M3.6)

- [x] **`Debug.Fail → ILogger.LogError`** в 5+ helper-классах — ✅ **Было исправлено ранее** (до этого коммита) через добавление `ILogger?` параметра.
  - `ViewHelper.cs:Create3DView` — ✅ `logger?.LogError` уже был.
  - `ViewHelper.cs:OpenView` — ✅ `logger?.LogError` уже был.
  - `LinkHelper.cs:TryReloadLink`, `TryDeleteLink` — ✅ `logger?.LogError` уже был.
  - `PathHelper.cs:EnsureDirectory`, `DeleteExistsFile` — ✅ `logger?.LogError` уже был.
- [x] **`catch (Exception) { throw; }`** в `TransactionHelper.cs:20-23` — ✅ Уже исправлено: `catch (Exception ex) { logger?.LogError(ex, "..."); throw; }`.
- [x] **`catch (Exception)` без логирования** в `ScheduleHelper.cs:31-35` — ✅ Исправлено: добавлен `ILogger?`, catch логирует ошибку.
- [x] **Пустой `catch { }`** в `SharedParamHelper.cs:58-59` и `196-197` — ✅ Исправлено: `catch (IOException ex) { logger?.LogDebug(...) }`.
- [x] **`FilteredElementCollector` без `using`** в `ViewHelper.cs:57` — ✅ Уже использует `doc.CollectElements().OfClass<View3D>()` (Nice3point).
- [x] **String concat в цикле** в `FailureService.cs:89` — ✅ Уже использует `StringBuilder`.
- [x] **Wrapper-методы OpenFolder** — ✅ Уже удалены при рефакторинге Service Layer.
- [x] **Code review checklist в `CONTRIBUTING.md`** — ✅ Добавлен раздел «Чек-лист ревью по Error Handling (M3.6)».

**Done when:** `git grep "Debug.Fail\|Debug.WriteLine" -- "*.cs" | grep -v Tests/` пуст — ✅; `git grep "catch\s*(Exception\s*)\s*\{\s*throw;\s*\}"` пуст — ✅; все static helpers в `RevitUtils/Helpers/*` принимают `ILogger?` — ✅; CHANGELOG.md отражает закрытие — ✅.

**Вне scope M3.6 (зафиксировано в других треках):**
- Tier 3 → Tier 0 в `ExportModule` (8 мест) → **M3.5** ✅ (закрыто).
- Структурные правила error handling в `RevitCommand` и `ExportCoordinator` → уже ОК (filter на OOM/StackOverflow, `try/catch/finally` в `WorkerCommandHandler`).

### M4 — Logging audit: перепроверить логирование (M)

> **Зачем:** grep по проекту находит всего **16 `logger.LogX(...)` вызовов в 6 файлах** на ~80 production-source-файлов. Это означает, что логирование тонкое — большая часть операций (открытие/сохранение документа, каждая итерация per-sheet в DWG-экспорте, валидации в `SheetModelHelper`, сетевые/file-IO операции в `WorkerBridge`, ошибки Revit-API) **проходит без следа**. Когда пользователь приходит с багом «экспорт упал на 200-м листе», в `RevitBIMFusion.log` почти нечего смотреть.
>
> **Цель:** один проход по проекту, чтобы логирование перестало быть декоративным. Не «добавить логи везде» (YAGNI) — добавить в **точках, где отсутствие лога делает диагностику невозможной**.

- [ ] **Coverage audit — критические пути.** Каждая команда (dispatcher): `started` / `completed` / `failed` с контекстом. Каждый экспортный процессор: `start` (формат, output dir) / `per-sheet` (sidx, sheet number, duration) / `finish` (total duration, output size) / `error` (с stack trace). `WorkerBridge`: чтение `TaskFile` / запись `ResultFile` / каждый `IBimTaskExecutor.Execute`. — **M** (пунктирный, не нужен на 100% путей).
- [ ] **Структурное логирование — consistency check.** Все сообщения через шаблоны (`"Processing {Sheet} of {Total}"`), ни одного `$"..."` интерполятора внутри `LogX(...)`. Уже сделано: 0 матчей на `_logger.LogX(... $\"{`). Проверить свежим grep'ом перед коммитом. — **S**.
- [ ] **Уровни логирования — ревизия.** Проверить, что `Debug`/`Trace` не пишут в продакшен-конфиг Serilog. `Information` — для нормального потока, `Warning` — для восстановимых ситуаций, `Error` — для исключений, `Debug` — только под условной компиляцией или `IsEnabled`-проверкой. — **S**.
  - **GitNexus-аудит 2026-06-16:** `LoggingExtensions.AddSerilogLogging` (`RevitBIMFusion/Infrastructure/DependencyInjection/LoggingExtensions.cs:62`) **жёстко ставит `MinimumLevel.Debug()`** — это противоречит цели M4. На каждую команду стартует/финиш пишется `LogDebug` в `RevitCommand.cs:38,66`. На 1000 команд/день = тысячи строк лога. **Исправление:** разделить конфиг по конфигурации сборки — `Debug` (development) пишет `Debug`, `Release` (production) — `Information`. — **S**.
- [ ] **Correlation ID для склейки логов одной команды.** `RevitCommand` должен генерировать `Guid` (или принимать `commandId` из TaskFile для WorkerBridge) и пробрасывать в `LogContext.PushProperty("CommandId", id)` — чтобы логи `WorkerCommandHandler`, `BimTaskExecutor`, `ExportCoordinator` склеивались в один поиск. — **S**.
- [ ] **Elapsed time в логах команд.** `RevitCommand.Execute` использует `Stopwatch` (как `ExportCoordinator` уже делает) и логирует `Command {Command} completed in {ElapsedMs} ms`. — **S**.
- [ ] **Исключения — логировать перед re-throw / `Result.Failed`.** `RevitCommand<THandler>` ловит всё и конвертирует в `Result.Failed` — но **до** этого в лог должен попасть `logger.LogError(ex, "...")` с полным stack trace и контекстом (команда, документ, пользователь). — **S**.
- [ ] **PII / paths — sanitization review.** Полные пути к файлам пользователя (`C:\Users\ivanov\...`) в `Information` логах — нежелательны. Логично маскировать до `...\filename.rvt`. Проверить, что в логи не утекают токены/секреты. — **S**.
- [ ] **Производительность — нет логов в hot loop.** `DwgExportProcessor.ExportSheetsToDwg` бежит per-sheet. Если туда добавить `_logger.LogInformation` без `IsEnabled(LogLevel.Debug)`-гарда — на 500+ листах это сожрёт I/O. Проверить, что либо лог только в `Debug`, либо за `if (_logger.IsEnabled(...))`. — **S**.
- [ ] **Serilog-конфиг — review.** `~/Documents/RevitBIMFusion/RevitBIMFusion.log` (file sink) — ок. Проверить: rolling policy (size-based или daily), retention (бесконечный файл → OOM диска за месяцы), уровень по умолчанию в Release vs Debug. — **S**.
- [ ] **CHANGELOG.md: `[Unreleased]` отражает аудит.** — **S**.

**Done when:** для каждой команды и каждого экспорта в логе есть `started` / `finish` / `error` с контекстом; ни одно исключение не теряется без `LogError` со stack trace; per-sheet логи либо за `IsEnabled`, либо на `Debug`; grep `_logger.LogX(... $\"{` пуст.

### M5 — WorkerBridge ↔ TelegramBot: перепроверить связку (M)

> **Зачем:** `Docs/BimPluginContract.md` — это единственная точка стыка между этим репозиторием и **отдельным** репозиторием `TelegramBot` (проиндексирован в GitNexus рядом с `RevitBIMFusion`, в `C:\Users\y.zhumabayev\Repository\TelegramBot`). Когда оба репо эволюционируют параллельно, контракт может разойтись: новое поле в `TaskFile` появится в одном, но не в другом; статусная строка сменит casing; таймауты не сойдутся. До того, как M5 (production executor) пойдёт в прод, нужно убедиться, что обе стороны говорят на одном языке.
>
> **Цель:** один проход end-to-end, чтобы контракт, реализация и UI бота не разъезжались. **Не «переписать бота»** (он в другом репо) — только сверить и зафиксировать расхождения, потом либо закрыть тут, либо выдать issue в `TelegramBot`.
>
> **Структура M5 разбита на подтреки** (после GitNexus-аудита 2026-06-16 — некоторые пункты критичны для production и вынесены отдельно):
>
> - **M5.1 — ResultFile on error (🔴 CRITICAL)** — ✅ Закрыт 2026-06-16 (try/finally + `ResultFileWriter.WriteSafe` + `ErrorDetails` поле; см. `ERROR_SCENARIOS.md`).
> - **M5.2 — Contract version & structured errors (🔴 HIGH)** — без `contractVersion` future breaking changes не отслеживаются; "Unknown command" неотличимо от "NotImplemented".
> - **M5.3 — Schema sync & edge cases** — DTO-схемы, CLI args, кросс-платформенные пути, таймауты.

#### M5.1 — ResultFile всегда пишется, даже при exception (S) 🔴 CRITICAL 🆕 ✅ Готово (2026-06-16)

> **GitNexus-аудит 2026-06-16:** `WorkerCommandHandler.cs:30-32` ловит исключение из `TaskFileParser.Parse` / `executor.Execute` и **возвращает `Result.Failed` ДО `ResultFileWriter.Write`** — Telegram Bot получает таймаут. Это **ломает весь WorkerBridge use case** в production.

- [x] **Перестроить `WorkerCommandHandler.Execute`** так, чтобы любая ветка завершалась `ResultFileWriter.Write(...)`. Реализовано через `try { try { ... } catch { ... } } finally { WriteSafe(...) }` — `try/finally` гарантирует запись, внутренний `try/catch` формирует `ResultFile.Failed` со stack trace при неожиданных исключениях. — **S**.
- [x] **Catch-all на любые исключения** в `WorkerCommandHandler.Execute` → создать `ResultFile.Failed(ex.Message)` с полным stack trace в `ResultFile.ErrorDetails` (новое поле) и записать в `task.ResultFilePath`. Реализовано: `catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)` → `ResultFile.Failed("AddIn failed: {ex.Message}", ex.ToString())`. — **S**.
- [x] **Битый JSON / `task.ResultFilePath == null`** → писать `{path}.error.json` рядом с task-файлом. Реализовано в `ResultFileWriter.WriteSafe`: основной путь → fallback `{resultFilePath}.error.json` → fallback `result_error.json` в CWD. — **S**.
- [x] **Покрытие тестом** — manual reproduction для 6 сценариев в [`Docs/WorkerBridge/ERROR_SCENARIOS.md`](../Docs/WorkerBridge/ERROR_SCENARIOS.md) (policy проекта = no unit tests). — **S**.

**Done when:** каждый `Result.Cancelled` / `Result.Failed` / `Result.Succeeded` (включая unexpected exception) → `ResultFile` записан в `task.ResultFilePath` или в `.error.json` рядом. ✅ Подтверждено: см. `ERROR_SCENARIOS.md` и обновлённый раздел «Обработка ошибок» в [`WorkerBridge/ALGORITHM.md`](../WorkerBridge/ALGORITHM.md).

#### M5.2 — Contract version & structured error responses (S) 🔴 HIGH 🆕

> **GitNexus-аудит 2026-06-16:** в DTO `TaskFile` и `ResultFile` нет поля `ContractVersion`. `BimTaskExecutor` (строки 17-19) возвращает `ResultFile.Failed("Unknown command: {Command}")` — неотличимо от "опечатка" или "фича в плане".

- [x] **Добавить `ContractVersion` в `TaskFile` и `ResultFile` DTO** (`WorkerBridge/Core/Contracts.cs`). Default `"0.1"`. Реализовано 2026-06-16 (M2.5). — **S**.
- [x] **Валидация `task.ContractVersion`** в `BimTaskExecutor.Execute`: неподдерживаемая версия → `ResultFile.Failed("Unsupported contract version: {v}, supported: 0.1")`. Реализовано 2026-06-16 (M2.5). — **S**.
- [x] **Заменить `Status = "done"` magic string** на enum (Done / Failed / Cancelled). Сериализация в lowercase через `JsonStringEnumConverter(JsonNamingPolicy.CamelCase)`. Реализовано 2026-06-16 (M2.5). — **S**.
- [x] **Unknown command → `"NotImplemented: {Command}. See BimPluginContract v0.x §Commands for supported list."`** (вместо "Unknown command"). Реализовано 2026-06-16 (M2.5). — **S**.
- [x] **Создать JSON schema файлы** `Docs/TaskFile.schema.json` и `Docs/ResultFile.schema.json`. — **S**.
- [x] **Задокументировать discrepancies** в `Docs/BimPluginContract.md` — таблица расхождений RevitBIMFusion vs TelegramBot. — **S**.
- [ ] **Согласовать с `TelegramBot`-репо**: 
  - Добавить `ContractVersion` (string?) в `TaskFile`
  - Добавить `ContractVersion` (string = "0.1") и `ErrorDetails` (string?) в `ResultFile`
  - Рассмотреть enum для `Status` вместо string
  - Убедиться, что бот не retry'ит при `Status == "failed"` с `NotImplemented:` в ErrorMessage. — **S**.

**Done when:** `ContractVersion` присутствует в DTO и валидируется; `Status` — enum; "NotImplemented" структурно отличимо от "Unknown"; JSON schema файлы существуют; расхождения зафиксированы в контракте.

#### M5.3 — Schema sync & edge cases (M)

- [ ] **Сверить TaskFile/ResultFile DTO с ботом.** Поля `commandId` / `commandText` / `filePath` / `resultFilePath` / `options` (TaskFile) и `status` / `errorMessage` / `outputFiles` (ResultFile) — в каждом из репо лежат свои классы. Идентичны ли casing, JSON-имена, optional-семантика? Рекомендация: вынести в shared JSON-schema (`Docs/TaskFile.schema.json` / `ResultFile.schema.json`) и валидировать на обеих сторонах. — **M**.
- [ ] **Валидация обязательных полей.** `TaskFileParser.Parse` валидирует обязательные поля (упомянуто в контракте, стр. 71). Проверить, что бот тоже валидирует **свой** вход перед записью TaskFile. И наоборот — что AddIn не пишет `ResultFile` с `Status="done"` и пустым `OutputFiles` без валидации со своей стороны. — **S**.
- [ ] **CLI-аргументы (`Revit.exe /command ...`).** Контракт (стр. 67-68) фиксирует три аргумента. Бот может запускать Revit иначе (через `Process.Start` с другим набором args) — сверить, что `WorkerCommandHandler.ResolveTaskFilePath` понимает оба формата. — **S**.
- [ ] **Timeout / retry policy.** Контракт упоминает «ResultFile отсутствует по таймауту → retry» (стр. 92), но конкретного таймаута нет. Согласовать с ботом: дефолт (60s? 5min?), `commandText`-specific (DWG на 500 листов = дольше), backoff. — **M**.
- [ ] **Кросс-платформенные пути.** Контракт пишет `"C:/Projects/building.rvt"` (прямой слэш). Бот может передавать Windows-стиль `"C:\\Projects\\..."`. `JsonIo` парсит — но `Environment.GetCommandLineArgs` и `Path.Combine` в Windows-стиле могут сломаться на UNC- или путях с пробелами. Проверить end-to-end. — **S**.
- [ ] **Ошибки и cancelled-семантика.** Контракт (стр. 93) говорит: «AddIn вернул `Result.Cancelled` → ResultFile не пишется; Worker трактует как таймаут». Проверить, что бот корректно различает «пользователь нажал Cancel» и «AddIn завис», и не спамит retry на cancel. — **S**.
- [ ] **CHANGELOG.md: `[Unreleased]` отражает результаты аудита.** — **S**.

**Done when:** список расхождений между `RevitBIMFusion` и `TelegramBot` либо закрыт, либо превращён в issues в `TelegramBot`-репо; DTO/DTO-схемы совпадают; schema-файлы в `Docs/*.schema.json` существуют и валидируются.

### M6 — WorkerBridge: переключение исполнителя через конфиг (S) ✅ Частично

> **Статус:** `IBimTaskExecutor` существует, `BimTaskExecutor` (production) реализован. Mock-исполнитель не нужен — исполнитель сразу production-ready.

- [x] **`IBimTaskExecutor` интерфейс.** Контракт: `TaskFile → ResultFile`. — **S**. ✅
- [x] **`BimTaskExecutor`, делегирующий в `ExportCoordinator` по `commandText`.** `PDF`/`DWG`/`NWC` маппинг. — **M**. ✅
- [ ] **Переключение исполнителя через конфиг без правки DI-регистрации.** `appsettings.json` или env. — **M**. ⬜

### M7 — v1.0 release (после M0–M6)

**Release criteria для v1.0:**

- [x] CI/CD через GitHub Actions: сборка для всех 3 ключевых конфигураций на каждый push (`Debug.R19` / `Debug.R23` / `Debug.R26`) — matrix workflow ✅
- [x] **M5.1 — ResultFile on error** ✅ (2026-06-16)
- [ ] **Error Handling audit (code review 2026-06-16)** — 7 CRITICAL, 14 non-CRITICAL зафиксированы → **M3.6**
- [ ] **Все пункты M0.5, M0.6, M2 (verified), M2.5, M3.5, M3.6, M4, M5.2, M5.3 закрыты** (по актуальному приоритету)
- [ ] `BimTaskExecutor` используется в production (хотя бы один реальный кейс)
- [ ] ~~NuGet-пакет для `CommonUtils` / `RevitUtils` опубликован~~ (YAGNI — нет потребителей)
- [ ] `.editorconfig` принят командой, в PR review есть baseline-проверка
- [ ] **Логирование в каждой команде и каждом экспорте** (закрывает M4)
- [ ] **Контракт WorkerBridge ↔ TelegramBot синхронизирован** (закрывает M5, приоритет зависит от статуса бота)
- [x] **`ResultFile` пишется при ЛЮБОЙ ошибке** (M5.1, CRITICAL для production) ✅ 2026-06-16
- [ ] **`ContractVersion` в DTO и валидация** (M5.2, защита от breaking changes)
- [ ] **No dead NuGet dependencies** (M0.5, чистота `Directory.Packages.props`)
- [x] **No AppDomain leaks** (M0.6, `Log.CloseAndFlush` + unsubscribe AssemblyResolve в OnShutdown — 2026-06-16; остаток: smoke-тест в Revit)
- [ ] **`StopOnFirstError` — финальное решение:** проверить, использует ли `DwgExportProcessor.ExportSheetsToDwg` поле `request.StopOnFirstError`. Если **нет** — **удалить** поле из `ExportRequest` (dead code per YAGNI). Если **да** — оставить, но задокументировать default = `false` (collect all errors). См. M2.

---

## Рекомендуемый порядок работ

> Основан на критическом GitNexus-пересмотре **2026-06-16**. Полный текст — [`Docs/Recommendations.md`](Docs/Recommendations.md).
>
> **Принцип упорядочения:** (1) CRITICAL gaps, ломающие production; (2) Dead code cleanup (снижает surface area); (3) Уже начатые milestones (M2, M4); (4) Headless-mode (M2.5); (5) Контракт (M5.1, M5.2); (6) Рефакторинг (M3.5); (7) Долгосрочные (M3, M6).

| Приоритет | Работа | Severity | Обоснование |
|-----------|--------|----------|-------------|
| ✅ ~~**1**~~ | ~~**CI/CD — GitHub Actions**~~ (выделен из M7) | — | Готово: `.github/workflows/build.yml`, matrix R19/R23/R26. |
| ✅ ~~**2**~~ | ~~**M0.5 — Dead code cleanup**~~ | — | ~~Готово 2026-06-16: удалены `FileAccessChecker`, `ArgumentGuard`, `Nice3point.Revit.Build.Tasks`, `Microsoft.Bcl.AsyncInterfaces`. Созданы qodana.yaml + workflow + baseline.~~ |
| 🟠 **3** | **M0.6 — AppDomain safety** | 🟠 Medium | `OnShutdown` без `Log.CloseAndFlush()`, AssemblyResolve leak. На долгоживущих Revit-сессиях — потеря логов |
| 🟢 **4** | **M2 — UX-фиксы** (частично закрыт) | 🟢 Low | `CanExport` ✅ уже логирует. ⚠️ `StopOnFirstError` отложен до v1.0-cleanup: текущий дизайн "collect all errors" корректен, либо реализовать, либо **удалить как dead code** (YAGNI) |
| 🔴 **5** | **M2.5 — BimTaskExecutor correctness** | 🔴 High | `OpenFolderAfterExport=true` откроет Explorer на headless-сервере. ContractVersion отсутствует. "Unknown command" неотличимо от "NotImplemented" |
| ✅ ~~**6**~~ | ~~**M5.1 — ResultFile on error**~~ (CRITICAL) | — | ~~Готово 2026-06-16: try/finally + `ResultFileWriter.WriteSafe` + `ErrorDetails`. Manual reproduction в `Docs/WorkerBridge/ERROR_SCENARIOS.md`.~~ |
| ✅ ~~**7**~~ | ~~**M5.2 — Contract version & structured errors**~~ (HIGH) | — | ~~Готово 2026-06-16: ContractVersion в DTO, валидация, Status enum, JSON schema, аудит расхождений с TelegramBot.~~ |
| ✅ ~~**8**~~ | ~~**M4 — Logging audit**~~ | — | ~~Готово 2026-06-16: все 10 пунктов.~~ |
| ✅ ~~**9**~~ | ~~**M3.5 — Tier 3 → Tier 2 cleanup**~~ | — | ~~Готово 2026-06-16.~~ |
| ✅ ~~**10**~~ | ~~**M3.6 — Error Handling audit**~~ | — | ~~Готово 2026-06-16.~~ |
| 🟠 **11** | **M5.3 — Schema sync & edge cases** | 🟠 Medium | DTO-схемы, CLI args, кросс-платформенные пути, таймауты. 🔸 Приоритет зависит от статуса Telegram Bot |
| 🟢 **12** | **M3 — Coding Standards** | 🟢 Low | Analyzers уже включены. Warn-as-error имеет смысл только после CI |
| 🟢 **13** | **M6 — WorkerBridge config switching** | 🟢 Low | YAGNI — пока один executor |

---

## Среднесрочные задачи (после v1.0)

### Новые модули

- [ ] **ParameterModule** — массовое редактирование параметров элементов
- [ ] **SheetModule** — автогенерация листов и видов по шаблону
- [ ] **LinkModule** — управление связанными файлами (загрузка / перезагрузка / статус)

### WorkerBridge

- [ ] Поддержать команды `BIMDOC`, `CLASHREP`
- [ ] Поддержать `AUTORES` → внешний Python-скрипт по контракту
- [ ] Поддержка вложенных `options` (типизированные DTO по `commandText`)
- [ ] **Настройка путей экспорта.** Сейчас `ExportRequest.FromDocument` жёстко задаёт `BaseExportDirectory = "{RevitDir}/Export/"`. Нужно:
  1. Для WorkerBridge: `BimTaskExecutor` создаёт `ExportRequest` с кастомным `BaseExportDirectory` из параметров команды (но **не из `TaskFile.options`** — это нарушает контракт BimPluginContract.md)
  2. Если не задан — использовать дефолт `{RevitDir}/Export/` (автосоздание уже есть в процессорах через `Directory.CreateDirectory`)

### Инфраструктура

- [ ] **Диаграмма кодовой базы** — визуализация всех логических взаимосвязей: модули → сервисы → команды → DI-регистрации. Источник данных — граф GitNexus (1048 символов, 1831 связь, 77 execution flows). Формат: Mermaid в `Docs/Architecture.md` и/или интерактивная HTML-карта через `gitnexus wiki`. Охватить: command dispatch flow, модульные зависимости, IExportProcessor-иерархию, WorkerBridge-контракт. **Предусловие:** индекс GitNexus актуален (см. M0.5 — `npx gitnexus analyze` в корне, иначе диаграммы будут показывать мусор).
- [ ] NuGet-пакет для `CommonUtils` / `RevitUtils` (переиспользование в других плагинах)
- [ ] StyleCop/Analyzers второй волны (CA18xx серия — производительность)

### Security & Input Validation 🆕

> **Контекст:** GitNexus-аудит 2026-06-16 не выявил **критических** security gaps, но M5 (Telegram Bot) открывает attack surface: произвольный JSON читается в `TaskFileParser.Parse`, произвольный путь в `WorkerCommandHandler.ResolveTaskFilePath`, `task.FilePath` берётся из ненадёжного источника. **После M5.1/M5.2, до v1.0.**

- [ ] **JSON schema validation** для `TaskFile` / `ResultFile` (не только ручные проверки в `TaskFileParser`). Использовать `JsonSchema.Net` или `NJsonSchema`. **M**.
- [ ] **Path traversal prevention** в `WorkerCommandHandler.ResolveTaskFilePath`: нормализовать путь, проверить что он внутри allowed directory (например, `%TEMP%\RevitWorker\Tasks\`). **S**.
- [ ] **`.rvt` file signature check** в `BimTaskExecutor`: первые 4 байта файла должны быть валидным Revit header. Защита от подмены `.txt` с расширением `.rvt`. **S**.
- [ ] **Размер TaskFile ограничить** (например, ≤ 1 MB) — защита от malicious huge files. **S**.
- [ ] **PII / paths sanitization в логах** (см. M4) — перенесено в M4 как часть logging audit. **S**.

### Observability & Metrics 🆕

> **Контекст:** M4 закрывает logging. После него — структурированные метрики для мониторинга в production (особенно для headless WorkerBridge, где нет UI-обратной связи).

- [ ] **`ExportMetrics` DTO** в `ExportResult`: `{ SheetsCount, Duration, OutputSize, ErrorsCount }`. `ExportCoordinator` уже измеряет elapsed; добавить остальные поля. — **S**.
- [ ] **Serilog → OpenTelemetry sink** (один NuGet + одна строка в `LoggingExtensions`). Полезно для headless-режима, где логи не интерактивны. — **M**.
- [ ] **Per-sheet metrics** в `DwgExportProcessor` (sidx, sheet number, duration per sheet) — для бот-отчётов "5 из 500 готово". — **M**.

### Process Quality 🆕

> **Контекст:** рекомендации из внешнего аудита (см. `.omo/drafts/roadmap-gaps-audit.md`). Перед v1.0 — формализовать процесс разработки, который сейчас полностью implicit.

- [ ] **`.github/PULL_REQUEST_TEMPLATE.md`** с секциями: Summary, Related issue, Type of change, Test plan (3 platforms built), CHANGELOG entry, BimPluginContract impact. — **S** (15 минут).
- [ ] **`.github/ISSUE_TEMPLATE/`** — `bug_report.md` и `feature_request.md`. — **S** (LOW priority, можно отложить).
- [ ] **`CODEOWNERS`** файл — привязать `RevitUtils/` к core maintainer, `ExportModule/` к фичевому owner'у. — **S**.
- [ ] **`Docs/USER_GUIDE.md`** на русском: установка, что делают 3 кнопки, где лежит лог, что такое "Worker". **HIGH priority** — это самый крупный gap для конечного пользователя. — **M**.
- [ ] **`Docs/INSTALLATION.md`**: per-user vs per-machine install, .addin манифест тестирование, MSIX как опция. — **M**.

---

## Долгосрочные идеи

- Поддержка Revit 2027+ (по мере выхода)
- REST/WebSocket интерфейс вместо файлового контракта (если Worker перейдёт на API)
- **Installer / MSIX-пакет** для деплоя без ручного копирования `.addin` (**продвинуто в среднесрочные** как часть Process Quality — ручной копипаст `.addin` это реальная user-facing боль)
- Мониторинг производительности (OpenTelemetry / Prometheus экспортёр) — **частично продвинуто в Observability**
- Архитектурные диаграммы (Mermaid + `gitnexus wiki`) — в среднесрочных

---

## Версионирование

Проект следует [Semantic Versioning](https://semver.org/). До v1.0 API считается нестабильным.

> **Версии 0.5–0.9 пересмотрены 2026-06-16** с учётом новых milestones (M0.5, M0.6, M2.5, M3.5, M5.1/2/3). Главные принципы: (1) dead code cleanup как можно раньше; (2) M5.1 (ResultFile-on-error) блокирует любую production-выкатку WorkerBridge.

| Версия | Планируемые включения |
|--------|----------------------|
| **v0.4** | **🔥 Текущая — M0 + M1 + 3 кнопки** |
| **v0.5** | **✅ CI/CD (GitHub Actions) — matrix R19/R23/R26** |
| **v0.6** | **✅ M0.5 (dead code) + M0.6 (AppDomain) + M2.5 (BimTaskExecutor) + M5.1 (ResultFile on error, CRITICAL ✅)** |
| **v0.6** | **🔥 Текущая — M0.5 + M0.6 + M2.5 + M5.1** |
| **v0.7** | **✅ M2.6 (PDF printer migration, 2026-06-16)** + M3.5 (Tier cleanup) + M5.2 (ContractVersion) |
| **v0.8** | **✅ M4 (Logging audit, 2026-06-16)** + **✅ M3.5 (Tier cleanup)** + **✅ M3.6 (Error audit)** + **⏳ M5.2 (Contract sync — Revit side done, TelegramBot pending)** |
| **v0.9** | M3 (Coding Standards) + M6 (Config switching) — cleanup перед v1.0 |
| **v1.0** | M7 — stable, production-ready, все CRITICAL/HIGH закрыты |
| v1.x   | ParameterModule, SheetModule, LinkModule, Security/Process quality треки, NuGet packages (если появятся потребители) |
