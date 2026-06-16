# Changelog

Все заметные изменения фиксируются в этом файле.
Формат основан на [Keep a Changelog](https://keepachangelog.com/ru/1.0.0/).

---

## [Unreleased]

### Changed
- **M2 — StopOnFirstError: дефолт изменён на `false` (collect all errors).** Аудит подтвердил, что флаг реально используется `DwgExportProcessor` → `SheetExportService.ExportSheets()` (break в per-sheet loop). По решению PM: флаг оставлен, но дефолт в `ExportRequest.FromDocument()` изменён с `true` на `false` — все ошибки собираются и возвращаются одним списком. При `true` экспорт останавливается на первой ошибке (opt-in).
- **M6 — WorkerBridge: переключение исполнителя через конфиг.** Создан `appsettings.json` с секцией `WorkerBridge.ExecutorType` ("Production" / "Mock"). `ServiceCollectionBuilder` читает конфиг и регистрирует `BimTaskExecutor` или `MockBimTaskExecutor` в зависимости от значения. Реализован `MockBimTaskExecutor` с настраиваемой задержкой (5–15с) и вероятностью сбоя (20%).
- **ExportMetrics — поля метрик в ExportResult.** Добавлены `SheetsCount`, `ErrorsCount`, `OutputSizeBytes` в `ExportResult`. Все три процессора (DWG, PDF, NWC) передают метрики. Добавлен `PathHelper.EstimateDirectorySize()`.
- **Docs/USER_GUIDE.md — инструкция для пользователя.** Установка, использование 3 кнопок, расположение логов, режим Worker, FAQ.

### Added
- **M5.3 — Schema sync & edge cases (2026-06-16).** Полный аудит 4 направлений + код-реализация:
  - **CLI-args validation:** `WorkerCommandHandler.ResolveTaskFilePath` проверяет формат `/command "{Cmd}" "{File}" "{TaskJson}"` (args[1]=="/command", args[4] is .json). Fallback на сканирование всех args для обратной совместимости.
  - **Temp cleanup:** после успешной обработки task-файл удаляется (best-effort). Worker уже чистит, но при AddIn-crash файл мог оставаться.
  - **Cancelled semantics:** изменено условие записи ResultFile — при mid-execution cancellation (resultFilePath не null) пишется cancelled-ResultFile, чтобы Worker не ждал таймаут. OpenFileDialog cancel (resultFilePath null) по-прежнему пропускает запись.
  - **Path normalization:** добавлен `PathHelper.NormalizeForContract()` — замена `\` на `/` для единообразия в контракте.
  - **Документация:** разделы «CLI-аргументы», «Таймауты и Retry Policy», «Пути и Cross-Platform», обновлён «Аудит синхронизации».

- **M4 — Logging audit (2026-06-16).** Все 10 пунктов закрыты:
  - **Условный MinimumLevel:** `LoggingExtensions.cs` — `#if DEBUG` → `MinimumLevel.Debug()`, `#else` → `MinimumLevel.Information()`. Debug-логи только в development.
  - **Correlation ID:** `RevitCommand<THandler>` генерирует `Guid` (`CommandId`) через `LogContext.PushProperty("CommandId", id)` — логи `ExportCoordinator`, `BimTaskExecutor` и хендлеров склеиваются по одному ID.
  - **Elapsed time:** `Stopwatch` в `RevitCommand.Execute`. Успех: `LogInformation("Command {Command} completed with {Result} in {ElapsedMs}ms")`. Ошибка: `LogError("Command {Command} failed after {ElapsedMs}ms")`.
  - **Serilog config review:** `retainedFileCountLimit: 31` (месяц логов), `fileSizeLimitBytes: 10 MB` на файл. Бесконечное накопление устранено.
  - **PII sanitization:** добавлен `PathHelper.SanitizeForLog()` — маскирует `C:\Users\...` → `...\Export\file.dwg`. Применён к `Information`-логам в `DwgExportProcessor`, `PrinterPdfProcessor`, `WorkerCommandHandler`.
  - **Progress logging:** `SheetExportService` логирует `Export progress: {N} of {Total} sheets` каждые 50 листов + финальный `Export finished`.
  - **Coverage audit:** все команды (`DWG`, `PDF`, `NWC`) логируют `start`, `finish`/`error` на `Information`/`Error`.
  - **Hot loop:** per-sheet логи только на `LogDebug` (невидимы в Release).
  - **Structured logging:** grep подтверждает 0 `$`-интерполяций внутри `LogX()`.
  - **CHANGELOG.md:** обновлён.
  - **Build fix:** добавлен `Serilog` PackageReference в `CommonUtils.csproј`.

- **M3.6 — Error Handling audit — закрытие (2026-06-16).** Оставшиеся 2 из 7 CRITICAL issues исправлены:
  - `ScheduleHelper.cs` — добавлен `ILogger?` параметр, логирование в `catch (Exception)` перед `RollBack()`.
  - `SharedParamHelper.cs` — пустые `catch { }` заменены на `catch (IOException ex) { logger?.LogDebug(...) }` в обоих методах.
  - `ErrorCollector.cs` — добавлен `Count` property для progress tracking.
  - `CONTRIBUTING.md` — добавлен чек-лист ревью по Error Handling (6 правил).

- **M0.6 — AppDomain safety — TaskScheduler handler (2026-06-16).** Добавлен `TaskScheduler.UnobservedTaskException` handler: подписка в `OnStartup()`, отписка в `OnShutdown()`, логирование всех вложенных исключений + `SetObserved()`.

- **M5.2 — Contract version & TelegramBot sync (2026-06-16).** Аудит расхождений между RevitBIMFusion и TelegramBot репозиторием:
  - Созданы JSON Schema: `Docs/TaskFile.schema.json`, `Docs/ResultFile.schema.json`.
  - Выявлены 3 CRITICAL расхождения: отсутствие `ContractVersion` в обоих DTO TelegramBot, отсутствие `ErrorDetails` в `ResultFile` TelegramBot.
  - `Docs/BimPluginContract.md` — добавлен раздел «Аудит синхронизации с TelegramBot» с таблицей discrepancies и рекомендациями.
  - TelegramBot pending: добавить `ContractVersion`, `ErrorDetails`, рассмотреть enum для `Status`.

- **Service Layer (code-structure рефакторинг).** Операционная логика вынесена из процессоров в `ExportModule/Services/`:
  - `ErrorCollector.cs` — замена `StringBuilder errors` с ad-hoc `AppendLine`. `HasErrors`, `ToStringWithSummary()`.
  - `DirectoryService.cs` — централизованное создание папок с логгированием. `EnsureCreated(path)`.
  - `SheetExportService.cs` — единый цикл итерации по листам с try/catch, сбором ошибок и stopOnFirstError. Возвращает `SheetExportBatchResult`.
  - `DwgExportProcessor` переведён на `SheetExportService.ExportSheets()` — удалён ручной `foreach+StringBuilder`.
  - `SheetProcessorBase` и `NwcExportProcessor` переведены на `DirectoryService.EnsureCreated()` — удалён прямой `Directory.CreateDirectory` с ручным логгированием.
  - Все сервисы зарегистрированы в `ExportModuleModule.cs` как Transient.
  - Сборка `Debug.R25` — 0 errors, 0 warnings.

- **M2.6 — PDF printer migration (спецификация).** Полная спецификация замены внутреннего PDF-экспорта Revit API (`PdfExportProcessor`, `PDFExportOptions`, `doc.Export`) на печать через виртуальный PDF-принтер (`System.Drawing.Printing.PrintDocument`). Детали — [`pdf-export-printer-spec.md`](pdf-export-printer-spec.md).
  - Новые файлы: `PrinterPdfProcessor`, `PrinterPdfHandler`, `PrinterPdfCommand`, `PrintManager`, `PdfMerger` (PDFsharp), `PrinterPdfConfig`.
  - Удаляются: `PdfExportProcessor.cs`, `PdfExportCommandHandler.cs`, `PdfDispatchedCommand.cs`.
  - Решает: перекрёстное загрязнение листов при параллельном экспорте; PDF теперь доступен на Revit 2019.
  - Технологии: `System.Drawing.Printing.PrintDocument`, PDFsharp (MIT), `appsettings.json` конфиг.
  - Статус: спецификация утверждена, реализация — ближайшая неделя.
- **Документация обновлена под PDF printer migration.** `ExportModule/ALGORITHM.md`, `ExportModule/AGENTS.md`, `ROADMAP.md` (M2.6 трек), `Docs/Recommendations.md`, `Docs/Architecture.md`, `RevitBIMFusion/AGENTS.md`, `CHANGELOG.md`.

### Fixed
- **M2.5 п.1 — `BimTaskExecutor`: headless-режим не открывает Explorer.** `ExportRequest.FromDocument` вызывался без аргументов → дефолт `openFolderAfterExport: true` → на headless-сервере (Telegram Bot) открывался Explorer после каждого экспорта. Исправлено: явный `openFolderAfterExport: false` в `BimTaskExecutor.Execute`.
- **M0.5 — `Nice3point.Revit.Toolkit`: исправлен ошибочный аудит "0 использований".** Пакет активно используется в `CommonUtils` (`RevitCommand`, `CommandContext`) и `RevitBIMFusion` (`Application`, `StartupCommand`). Добавлен защитный комментарий в `Directory.Packages.props`; пункт "удалить" в ROADMAP.md закрыт как N/A.

### Added
- **M3.6 — Error Handling audit (code review 2026-06-16).** Полный `/check-code` review выявил **7 CRITICAL + 14 non-CRITICAL** нарушений, задокументированы в `ROADMAP.md → M3.6` (новый трек) и `Docs/Recommendations.md → blind spots`. Главный вывод: `Debug.Fail`/`Debug.WriteLine` в 5+ helper-классах (`ViewHelper`, `LinkHelper`, `PathHelper`) — на `Release.R25/R26` исключения **не доходят до Serilog-файла** → silent failure в production. Дополнительно: 2 бессмысленных `catch (Exception) { throw; }` маскирующих состояние транзакций, 1 пустой `catch { }` (`SharedParamHelper:58-59`), `FilteredElementCollector` без `using` (`ViewHelper.cs:57` — leak risk), `output +=` в цикле (`FailureService.cs:89` — O(N²)), 3 wrapper-метода `OpenFolder` без логики. Реализация отложена (YAGNI — code review, не фича).
- **M5.1 — ResultFile-on-error guarantee (CRITICAL).** `WorkerCommandHandler.Execute` перестроен на `try/finally`-паттерн: `ResultFile` пишется при ЛЮБОМ исходе (success, expected fail, unknown command, неожиданный crash в `executor.Execute`, битый JSON, отсутствующий `resultFilePath`). Новый метод `ResultFileWriter.WriteSafe` — безопасная запись с fallback на `{resultFilePath}.error.json` рядом, если основной путь недоступен (нет прав, диск заполнен, файл залочен). Добавлено поле `errorDetails` (string?) в `ResultFile` DTO — full stack trace при неожиданных исключениях. `BimTaskExecutor` заменяет "Unknown command" на структурное "NotImplemented: {cmd}. See BimPluginContract v0.x §Commands" (задел под M5.2). `Docs/WorkerBridge/ERROR_SCENARIOS.md` — manual reproduction для 6 сценариев. `BimPluginContract.md` обновлён: убран техдолг-пункт, добавлен `errorDetails` в таблицу `ResultFile`, fallback-семантика зафиксирована.
- **CI/CD: GitHub Actions build matrix** (`.github/workflows/build.yml`). Три параллельных job: `Debug.R19` (net47), `Debug.R23` (net48), `Debug.R26` (net8.0-windows). Флаги: `-p:LaunchRevit=false -p:DeployAddin=false -p:DeployRevitAddin=false`. NuGet кеш per-configuration, без `--locked-mode` (lock-файлы однозначно TFM-специфичны, несовместимы с matrix-режимом `--locked-mode`). Закрывает пункт «CI/CD через GitHub Actions» в M7 release criteria.
- **Documentation Standards в `CLAUDE.md`.** Новое правило: читать `AGENTS.md` и `ALGORITHM.md` перед работой с модулем; обновлять доки в том же коммите что и код; устаревшая документация — баг.
- **Диаграмма кодовой базы в `ROADMAP.md`.** Добавлен пункт в «Инфраструктура»: Mermaid-диаграмма всех логических взаимосвязей (модули → сервисы → команды → DI) в `Docs/Architecture.md`, источник — граф GitNexus.
- **GitNexus переиндексирован.** 962→983 символов, 1596→1648 связей, 60→63 execution flows.

### Changed
- **M2 — ExportModule UX-фиксы.** `ExportRequest` получил `StopOnFirstError`; DWG per-sheet export теперь прерывается на первом `doc.Export(...) == false` или исключении при включенном флаге. `ExportCoordinator` делает pre-check: если выбранный процессор не может экспортировать и ни один другой зарегистрированный процессор тоже не может, экспорт не стартует. `CanExport` в PDF/DWG/NWC логирует конкретную причину отказа.
- **DWG export больше не архивируется.** `DwgExportProcessor` экспортирует листы напрямую в `Export/02_DWG/{RevitFileName}` и возвращает путь к папке результата вместо ZIP-файла. Временная папка и `ZipFile.CreateFromDirectory` удалены.
- **Структура документации приведена к общепринятым стандартам.** `README.md` — теперь только обзор проекта (архитектура, технологии, quick start, ссылки). Удалены разделы «КРИТИЧЕСКОЕ ТРЕБОВАНИЕ: Универсальный код», «Nullable Reference Types Configuration» — перенесены в `CONTRIBUTING.md`. Все правила кодинга, сборки и CI/CD — в `CONTRIBUTING.md`, как и должно быть по стандартам.
- **PR2 Roadmap: `CollectorHelper` → `Nice3point.Revit.Extensions`.** Заменены 6 `new FilteredElementCollector(doc)` на `doc.CollectElements()`. Заменены 2 `.OfClass(typeof(T))` на `.OfClass<T>()`. Добавлен `PackageReference Nice3point.Revit.Extensions` в `RevitUtils.csproj`. Исправлен параметр `doс` (Cyrillic) → `doc` в `GetCADIds`. Сборка проверена на всех 3 платформах (R19/R25/R26) — 0 errors.

### Added
- **Blind spots задокументированы в `Docs/Recommendations.md`.** Добавлены 7 незадокументированных рисков: совместимость Hosting 9.0.3 на net47, отсутствие UnhandledException handler, R24/R25 не проверяются, .addin на 5 версиях, 3 мёртвые зависимости (Toolkit, ApiMacros, PolySharp на net8.0).
- **Приоритет №1: 3 отдельные кнопки экспорта (PDF/DWG/NWC).** Вместо одной общей кнопки «Export» — три отдельные (Pdf/Dwg/NwcCommand). Каждая кнопка запускает свой `ExportSingleHandler`, который резолвит `ExportCoordinator` и экспортирует один формат. Старый `ExportModuleCommandHandler` и `ExportModuleDispatchedCommand` удалены.
- **M0 — Critical fixes: стабильность (5 задач).** `NwcExportProcessor.CanExport()` — убран `get_Geometry(new Options())` (OOM-бомба). `ExportCoordinator.ToDictionary` — защита от дубликатов ключей. `PrepareDocumentForNwcExport` — удалён (NWC больше не удаляет CAD-импорты). `GetOrCreate3DView` — созданный 3D-вид чистится при ошибке экспорта. `SheetModelHelper.IsValidSheet` — убран магический фильтр `sheetNumber is > 0 and < 500`.
- **M1 — ExportModule: DI + базовая гигиена (4 задачи).** `ILogger<T>` через DI во все 3 процессора (Pdf/Dwg/NwcExportProcessor). `ExportResult` и `ExportRequest` — immutable (readonly свойства, приватные конструкторы). Пустые `catch` в `NwcExportProcessor` заменены на логирование. Мёртвый `SpinWait` удалён из `DwgExportProcessor`. `Thread.Sleep(100)` удалён из `DwgExportProcessor`.
- **ExportModule/AGENTS.md: раздел Приоритет №1 заменён на «Готово», структура обновлена.**
- **ROADMAP.md: M0, M1, Приоритет №1 отмечены как выполненные.**

### Security / Audit
- **Docs/Recommendations.md: создан документ со стратегическими рекомендациями.** Приоритеты работ, архитектурные улучшения, процессные рекомендации (CI/CD), сводка рисков.
- **ROADMAP.md: добавлен «Рекомендуемый порядок работ».** Приоритизация M2 → M4 → M5 → M3 → M6 с обоснованием.
- **Docs/Recommendations.md: добавлен раздел «Оценка соответствия best practices».** SOLID (8/10), DRY/KISS/YAGNI (8/10), .NET Practices (7/10), Revit Practices (7/10), DI (9/10), Code Organization (9/10), Build/Deploy (6/10), Documentation (9/10), Error Handling (7/10), Performance (7/10). Итого: 77/100. Топ-5 расхождений: CI/CD, Nice3point.Revit.Extensions, тесты, версионирование, ручные FilteredElementCollector.
- **AGENTS.md, CONTRIBUTING.md, ROADMAP.md, Architecture.md, README.md: все доки обновлены — обязательная проверка сборки на R19 + R23 + R26.**
- **Полный статический анализ ExportModule.** Проверены: пустые `catch`, `Thread.Sleep`, `get_Geometry`, дубликаты ключей, immutable DTO, утечка CAD-импортов, мусорные 3D-виды, магические фильтры. В ExportModule/AGENTS.md добавлена сводная таблица «Не найдено» (все критические риски закрыты). Оставшиеся Medium/Low проблемы (CanExport без лога, BimTaskExecutor открывает папку, пустые `catch` в SharedParamHelper) задокументированы.
- **Документация оптимизирована:** устранены дубли, файлы ссылаются друг на друга:
  - `AGENTS.md` (root): архитектура заменена ссылками на `Docs/Architecture.md`
  - `Docs/Modules.md`: пофайловые таблицы заменены ссылками на модульные `AGENTS.md`
  - `RevitBIMFusion/ALGORITHM.md`: удалён (дубль `AGENTS.md` + `Docs/Architecture.md`)
  - `WorkerBridge/ALGORITHM.md`: сокращён (удалены компоненты, контракт, архитектура → ссылки на `AGENTS.md` и `BimPluginContract.md`)
  - `ExportModule/ALGORITHM.md`: сокращён (удалены flow, ошибки, логирование → ссылки на `AGENTS.md`)
  - `ROADMAP.md`: принципы DRY/KISS/YAGNI заменены ссылкой на `CONTRIBUTING.md`

### Added
- `IBimTaskExecutor` интерфейс и `BimTaskExecutor` (host-имплементация, `RevitBIMFusion/Infrastructure/Worker/`) — маппинг команд `PDF`/`DWG`/`NWC` на `ExportCoordinator`

- **M3 — Coding Standards: правила DRY/KISS/YAGNI в IDE/CI.** `.editorconfig` с форматированием, naming-conventions (`_camelCase` для private fields, `I` prefix для интерфейсов), выбранными CA-правилами (`CA1822`, `CA1310`, `CA1860`, `CA1851`, `CA1724`, `CA1051` и др.) и IDE-стилем. В `Directory.Build.props` включён `EnableNETAnalyzers` на R25/R26 (`AnalysisLevel=latest`, `AnalysisMode=Default`). Полные определения принципов с примерами «хорошо/плохо» — в разделе «Best Practices: DRY / KISS / YAGNI» `CONTRIBUTING.md`.
- **M3 — Новое правило «Libraries: prefer project dependencies» в `CONTRIBUTING.md`.** Quick Reference по `Nice3point.Revit.Extensions` (R25/R26): `ElementExtensions.FindParameter`, `ElementIdExtensions.ToElement<T>`, `ParameterExtensions.AsBool/AsColor/Set(bool)/Set(Color)`, `FilteredElementCollectorExtensions.CollectElements()/OfClass<T>()`, `ImperialExtensions.ToMillimeters()/ToFeet()`, `RibbonExtensions.*` (риббон). Каждое правило с before/after примером **из кода этого проекта** (`ParameterHelper.GetInstanceOrTypeParameter`, `ViewHelper.Create3DView`, `CollectorHelper.GetElements`). В `RevitUtils/AGENTS.md` добавлен warning-баннер со ссылкой на раздел.
- **M3 — Новое правило «Слои зависимостей: RevitUtils ↔ Nice3point.Revit.Extensions» в `CONTRIBUTING.md`.** Явная трёхуровневая архитектура: Tier 3 (модули) → Tier 2 (`RevitUtils`) → Tier 1 (`Nice3point.Revit.Extensions`) → Tier 0 (`Autodesk.Revit.*`). **Аудит до введения правила:** 0/34 файлов в `RevitUtils` используют `Nice3point`, 38 ручных `new FilteredElementCollector` в `RevitUtils`, 9 ручных `FilteredElementCollector` в `ExportModule`, 0 `using RevitUtils` в хосте. Правило с конкретными нарушениями из текущего кода, диаграммой слоёв, чеклистом ревьюера и пошаговым roadmap (7+ PR для рефакторинга). Указатели в `ExportModule/AGENTS.md`, `WorkerBridge/AGENTS.md`, `RevitUtils/AGENTS.md`.
- **Roadmap restructured по milestones (M0–M7).** 11 пунктов v0.x техдолга разнесены по M0–M2 и M6, явные release criteria для v1.0, треки M3 (Coding Standards), M4 (Logging audit), **M5 (WorkerBridge ↔ TelegramBot integration audit — новая веха: сверка DTO, CLI-args, timeout/retry policy, contract versioning, «NotImplemented yet»-семантика)**, M6 (WorkerBridge production executor), M7 (v1.0 release). В таблице версий `v0.8` под M5, `v0.9` под M6, `v1.0` под M7.

### Removed
- Тестовый проект `WorkerBridge.Tests` (xUnit) вместе с пакетами `Microsoft.NET.Test.Sdk`, `xunit`, `xunit.runner.visualstudio` и записями в `RevitBIMFusion.sln`. Тесты больше не входят в workflow проекта.

### Changed
- **Политика проекта: unit-тесты не используются.** Тестовые проекты (xUnit/NUnit и пр.) не создаются и в ROADMAP не планируются. Верификация — ручная: запуск в реальном Revit, инспекция артефактов экспорта, code review, сборка на ключевых конфигурациях.
- **Поведение analyzer'ов на R25/R26.** После включения `EnableNETAnalyzers` сборка начала показывать 31+ новых предупреждений в `ExportModule`/`RevitUtils` (CA1822 mark-static, CA1310 StringComparison, CA1860 prefer Count>0 vs Any, CA1851 possible multiple enumeration). Это baseline — **не ошибки**, видимый список мест, которые попадают под M3 в следующих PR. Сборка по-прежнему зелёная (0 errors).
- **Документация: WorkerBridge явно классифицирован как Bridge, не feature module.** В `Docs/Architecture.md` добавлена секция «Категории проектов» (Host / Module / Bridge / Infrastructure) с обоснованием и признаками. `Docs/Modules.md` реструктурирован по категориям (Host / Modules / Bridges / Infrastructure). `README.md` обновлён: добавлена явная категоризация и краткая таблица-обзор. Добавлена терминологическая оговорка: `XxxModule.RegisterServices` — это **DI-регистрация**, а не архитектурная категория. Структура папок **не меняется** (YAGNI — пока один bridge, нет смысла создавать `Bridges/` подпапку; когда появится второй — отдельный PR с переносом).

### Removed
- **`[CopyResultToClipboard]` удалён из всех команд.** Атрибут больше не используется.
- **Мёртвый код удалён:** `CopyResultToClipboardAttribute.cs` удалён, блок копирования из `RevitCommand.cs` убран, `StringHelper.CopyToClipboard` удалён, вызовы из `DialogHelper.cs` убраны.
- **Логирование: расчищены legacy-модули, добавлен WorkerBridge.** Из `LoggingExtensions.cs` удалены 8 несуществующих модулей (`SiteLayout`, `Apartography`, `AIAssistant`, `AIManager`, `ResaveGuard`, `LevelAssignment`, `LintelMaster`, `PdfTableExtractor`). Добавлен `WorkerBridge` в список модулей для отдельного файла лога. Теперь `~/Documents/RevitBIMFusion/ExportModule.log` и `WorkerBridge.log`.
- `Docs/Architecture.md` и `Docs/Modules.md` — обновлена секция логирования.

### Removed
- **YAGNI cleanup: 8 мёртвых файлов (0 вызывающих по `grep`).** Подтверждено по **имени класса** в каждом файле — каждое имя объявлено ровно один раз, в собственном файле. Удалено:
  - `CommonUtils/Helpers/StingSimilarityHelper.cs` (плюс опечатка `Sting` → `String` в имени файла)
  - `CommonUtils/ExplorerFolderManager.cs`
  - `CommonUtils/PrinterApiUtility.cs`
  - `CommonUtils/PrinterApiWrapper.cs`
  - `CommonUtils/ProcessTasks.cs`
  - `CommonUtils/RegistryHelper.cs`
  - `CommonUtils/GlobalConfig.cs`
  - `RevitUtils/Maintenance/PurgeUtilityCompatibility.cs` (вместе с пустой папкой `Maintenance/` — 1 файл в папке = YAGNI категоризация)
- **Baseline warnings снизились** с 46 → 44 на R25 (CA-warnings, жившие в удалённых файлах). `CommonUtils` теперь без файлов в корне — только подпапки `Commands/`, `FileSystem/`, `Guards/`, `Helpers/`, `Hosting/`.

### Removed
- **Неиспользуемые NuGet-пакеты: 14 версий удалены из `Directory.Packages.props`.**
  - `CommunityToolkit.Mvvm`, `Microsoft.Extensions.Http`, `Dapper`, `Newtonsoft.Json`
  - `System.Data.Odbc`, `System.Configuration.ConfigurationManager`
  - `Tabula`, `ClosedXML`, `F23.StringSimilarity`
  - `Microsoft.Windows.CsWin32`, `System.Drawing.Common`, `System.Security.Cryptography.ProtectedData`
  - `BenchmarkDotNet`, `Microsoft.VisualStudio.DiagnosticsHub.BenchmarkDotNetDiagnosers`
- **Дубликаты lock-файлов:** удалены 4 файла `packages.lock (копия с компьютера TP-PC52).json` из CommonUtils, RevitUtils, ExportModule, RevitBIMFusion.
- **`System.Drawing.Common`** удалён из `CommonUtils.csproj` (пакет не используется).

### Fixed
- **`Docs/BimPluginContract.md` приведён в соответствие с реализацией:**
  - CLI-аргументы: убрана фиктивная позиционная схема `/command "{CommandText}" "{FilePath}"` — документирован реальный алгоритм (сканирование всех args на первый `.json`)
  - `options`: тип исправлен с `object` на `JsonElement?` с пояснением
  - Атомарная запись: добавлены платформозависимые детали (`File.Move` с overwrite на .NET 5+, `Delete+Move` на net4x)
  - Cancelled: уточнено — ResultFile пишется всегда, кроме двух исключений (отмена диалога и ошибка валидации TaskFile)
  - Добавлена строка про битый JSON в таблицу трактовки результата Worker-ом

### Changed
- **Scrutor удалён, вся DI-регистрация явная.** Scrutor auto-registration сканировал сборки по соглашению (suffix Service/Provider/Repository, `.Services` namespace, `[ServiceLifetime]`), но не находил ни одного регистрируемого класса — все совпадения были static или отсутствовали. Scrutor удалён из `Directory.Packages.props` и `RevitBIMFusion.csproj`. `ServiceCollectionExtensions.cs` упрощён до зарезервированных extensibility-точек. `ServiceLifetimeAttribute` удалён.
- **`ExportModuleCommandHandler` — TaskDialog удалены, добавлен ILogger.** Handler больше не показывает UI-диалоги — работает в безголовом режиме. `ILogger<ExportModuleCommandHandler>` через DI. `OpenFolderAfterExport` убран.
- **Документация: ошибки должны доходить до Telegram Bot.** В `Docs/BimPluginContract.md`, `WorkerBridge/ALGORITHM.md` документировано, что при битом JSON / неожиданном исключении исполнителя ResultFile не пишется — Telegram видит таймаут. Задача добавлена в M6 ROADMAP.

### Changed
- **Документация техдолга — полный аудит стабильности зафиксирован в доках.**
  - `ExportModule/AGENTS.md`: расширен раздел «Известные ограничения» — добавлены все проблемы из аудита, сгруппированные по severity (Critical / High / Medium / Low)
  - `ExportModule/ALGORITHM.md`: добавлен раздел «Известные проблемы производительности» (CanExport get_Geometry, Thread.Sleep); обновлены NWC-секции с техдолгом
  - `ROADMAP.md`:
    - Добавлен **M0 — Critical fixes: стабильность** (5 задач: CanExport, ToDictionary, CAD delete, мусорные виды, магический фильтр листов)
    - M1: добавлены задачи на immutable ExportResult/ExportRequest, пустые catch-блоки, мёртвый SpinWait; отмечен выполненным ILogger в хендлере
    - M2: UI диалоги помечены выполненными, добавлены задачи на CanExport-логирование и удаление Thread.Sleep(100)

---

## [0.3.0] — 2026-06

### Added
- **WorkerBridge** — полная реализация контракта `TaskFile` / `ResultFile` с атомарной записью
- Поддержка `task.options: JsonElement?` (extensible JSON, кроссплатформенно)
- Автоматическое определение task-файла из `Environment.GetCommandLineArgs()`
- Fallback на `OpenFileDialog` для ручной отладки без Worker
- `MockBimTaskExecutor` — dev-mock с рандомной задержкой 30–300 с и 20% сбоев
- `[CopyResultToClipboard]` атрибут для автокопирования результата команды

### Changed
- `CommandContext` — иммутабельный снапшот (убран статический `Context.UiApplication`)
- `[CommandBehavior]` заменяет пару `[Transaction]` + `[Regeneration]`
- `ResultFileWriter.Write` использует путь из `task.resultFilePath` (раньше вычислял сам)
- `WorkerBridge` добавлен в `.sln` и `RevitBIMFusion.csproj` как `ProjectReference`

### Fixed
- `TaskFile.Options` был `string?`, теперь `JsonElement?` (корректная десериализация сложных JSON-объектов)
- Атомарная запись: `result.tmp` → `File.Move` с `overwrite` на net5+, `Delete+Move` на net48

---

## [0.2.0] — 2025

### Added
- **ExportModule** — экспорт PDF / DWG / NWC через `ExportCoordinator` + `IExportProcessor`
- `DwgExportProcessor`, `NwcExportProcessor`, `PdfExportProcessor`
- 10 контроллеров доступности команд (`Availability/`)
- Поддержка Revit 2025 и 2026 (.NET 8.0-windows)

### Changed
- Переход на Centralized Package Management (`Directory.Packages.props`)
- `PolySharp` добавлен для полифиллов на .NET Framework 4.x

---

## [0.1.0] — 2024

### Added
- Начальная архитектура: `RevitCommand<THandler>`, `ICommandHandler`, `CommandContext`
- Dependency Injection через `Microsoft.Extensions.Hosting`
- Structured logging через Serilog (файл + Debug sink)
- `ServiceCollectionBuilder` — точка сборки DI-контейнера
- `RibbonPanelBuilder` — лента Revit
- **CommonUtils**: `ArgumentGuard`, `PathHelper`, `ServiceProviderHost`, `ProcessTasks`
- **RevitUtils**: 30+ helpers (параметры, геометрия, листы, семейства, уровни и др.)
- Поддержка Revit 2019, 2023, 2024 (.NET Framework 4.7/4.8)
