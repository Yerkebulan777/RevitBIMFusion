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
| **M0.6 — AppDomain safety** | 🔄 В работе (Log.CloseAndFlush + unsubscribe сделаны; остаток — smoke-тест в Revit) |
| **M2 — ExportModule: UX-фиксы** | 🔄 В работе (StopOnFirstError отложен до v1.0-cleanup) |
| **M5.2 — Contract sync (TelegramBot)** | ⏳ TelegramBot DTO не обновлены |
| **M5.3 — Schema sync & edge cases** | ⬜ Не начат |
| **M3 — Coding Standards** | 🔄 В работе (Qodana workflow, analyzers) |
| **M6 — WorkerBridge config switching** | ⬜ Не начат |

---

## Milestones

### M0.6 — AppDomain safety: graceful shutdown и отсутствие утечек (S)

> **Цель:** устранить утечки `Application.cs` и обеспечить надёжное завершение работы.

- [ ] **`TaskScheduler.UnobservedTaskException` handler** (на будущее, когда появится async — сейчас YAGNI, отложено). — **S** (опционально, 5 минут).

**Done when:** `OnShutdown` явно flush'ит Serilog и отписывается от всех подписок; нет полей с бесконечным ростом; smoke-тест в локальном Revit: открыть → закрыть → проверить, что последние LogInformation попали в файл.

### M2 — ExportModule: UX-фиксы (M)

> **Цель:** управляемый экспорт, без блокировок UI.

- [ ] **`StopOnFirstError` уважается в цикле экспорта.** `ExportRequest.StopOnFirstError` прерывает DWG per-sheet loop при `doc.Export(...) == false` или исключении. — **S**.
  - **Статус (2026-06-16, по решению PM):** **отложено** до v1.0-cleanup. Текущий дизайн (и так уже работающий в PDF/NWC, см. `ExportModule/AGENTS.md:74`) — **собирать ВСЕ ошибки по всем листам** через `StringBuilder`, вернуть **один** `ExportResult.Failure(errors.ToString())` с полным списком. WorkerBridge (M5.1) отправит это в `ResultFile.ErrorMessage` для Telegram Bot. Преимущество: пользователь видит **все 5 упавших листов** из 500, а не "стоп на 5-м, остальные 495 — ?".
  - **TODO на v1.0-cleanup:** проверить, использует ли `DwgExportProcessor.ExportSheetsToDwg` поле `request.StopOnFirstError`. Если **нет** — это **dead config** (default = `true` в `FromDocument`, но никем не читается). **Удалить** поле из `ExportRequest` и из `IExportProcessor` контракта (YAGNI). Если **да** — оставить как opt-in флаг через appsettings/env, но default = `false` (собирать все ошибки).

**Done when:** `StopOnFirstError` либо **реализован и используется**, либо **удалён** (на v1.0-cleanup, после проверки `DwgExportProcessor`). Текущее поведение "collect all errors" — корректное.

#### M2.6‑followup (отложено, не блокирует релиз)

- **WinSpool P/Invoke** для custom paper sizes (листы A0/A1/A2 нестандартных размеров) — отложено, т.к. типовой проект использует A3/A4.
- **Per-format PrintSetting grouping** — отложено (оптимизация из референса RevitBIMTool, не критично для MVP).
- **Headless/CIT detection принтера** — сейчас `SubmitPrint` бросает exception если «Microsoft Print to PDF» не установлен; `SheetExportService` логирует ошибку per-sheet. Для CI-серверов без GUI (Telegram Bot) нужно либо установить PDF-принтер, либо fallback на R23+ `doc.Export`.

### M3 — Coding Standards: правила DRY/KISS/YAGNI в IDE/CI (L)

> **Цель:** механическое enforce код-стиля и базовых правил.
>
> **Инфраструктура:** `qodana.yaml` + `.github/workflows/qodana.yml` уже добавлены (2026-06-16, аналог TelegramBot). Qodana profile `qodana.recommended` покрывает: dead code, unused declarations, CA-правила, style, naming. На каждый push/PR запускается на `ubuntu-latest` (быстрее, чем `windows-latest` для build matrix), результат — SARIF + (опционально) Qodana Cloud.

- [ ] **`Microsoft.CodeAnalysis.NetAnalyzers` через `Directory.Build.props`.** Включить analysis-level правила, отключить слишком шумные (`CA1014`, `CA1303`, `CA1848` если мешают). Кросс-TFM совместимо. — **M**.
- [ ] **Активировать Qodana workflow** (`.github/workflows/qodana.yml`) на первом PR. Создать `qodana-baseline.json` из существующих нарушений. — **S**.
- [ ] **Постепенно сокращать baseline** — после каждого рефакторинга PR удалять соответствующие entries из `qodana-baseline.json`. — **M**.
- [ ] **Опционально: `dotnet format --verify-no-changes`** в `.github/workflows/build.yml` — проверяет соблюдение `.editorconfig` whitespace-правил (Qodana это не покрывает). — **S**.

**Done when:** анализаторы активны на R25/R26; Qodana workflow запускается на каждый PR; baseline сокращается → 0 к v1.0 (M7 release criteria).

### M5.2 — Contract version & structured error responses (S) 🔴 HIGH

> **Остаток:** Revit-сторона закрыта (ContractVersion, Status enum, JSON schema, аудит расхождений). Ожидает синхронизации с TelegramBot репозиторием.

- [ ] **Согласовать с `TelegramBot`-репо**: 
  - Добавить `ContractVersion` (string?) в `TaskFile`
  - Добавить `ContractVersion` (string = "0.1") и `ErrorDetails` (string?) в `ResultFile`
  - Рассмотреть enum для `Status` вместо string
  - Убедиться, что бот не retry'ит при `Status == "failed"` с `NotImplemented:` в ErrorMessage. — **S**.

**Done when:** TelegramBot DTO обновлены и синхронизированы с контрактом.

### M5.3 — Schema sync & edge cases (M)

- [ ] **Сверить TaskFile/ResultFile DTO с ботом.** Поля `commandId` / `commandText` / `filePath` / `resultFilePath` / `options` (TaskFile) и `status` / `errorMessage` / `outputFiles` (ResultFile) — в каждом из репо лежат свои классы. Идентичны ли casing, JSON-имена, optional-семантика? Рекомендация: вынести в shared JSON-schema (`Docs/TaskFile.schema.json` / `ResultFile.schema.json`) и валидировать на обеих сторонах. — **M**.
- [ ] **Валидация обязательных полей.** `TaskFileParser.Parse` валидирует обязательные поля (упомянуто в контракте, стр. 71). Проверить, что бот тоже валидирует **свой** вход перед записью TaskFile. И наоборот — что AddIn не пишет `ResultFile` с `Status="done"` и пустым `OutputFiles` без валидации со своей стороны. — **S**.
- [ ] **CLI-аргументы (`Revit.exe /command ...`).** Контракт (стр. 67-68) фиксирует три аргумента. Бот может запускать Revit иначе (через `Process.Start` с другим набором args) — сверить, что `WorkerCommandHandler.ResolveTaskFilePath` понимает оба формата. — **S**.
- [ ] **Timeout / retry policy.** Контракт упоминает «ResultFile отсутствует по таймауту → retry» (стр. 92), но конкретного таймаута нет. Согласовать с ботом: дефолт (60s? 5min?), `commandText`-specific (DWG на 500 листов = дольше), backoff. — **M**.
- [ ] **Кросс-платформенные пути.** Контракт пишет `"C:/Projects/building.rvt"` (прямой слэш). Бот может передавать Windows-стиль `"C:\\Projects\\..."`. `JsonIo` парсит — но `Environment.GetCommandLineArgs` и `Path.Combine` в Windows-стиле могут сломаться на UNC- или путях с пробелами. Проверить end-to-end. — **S**.
- [ ] **Ошибки и cancelled-семантика.** Контракт (стр. 93) говорит: «AddIn вернул `Result.Cancelled` → ResultFile не пишется; Worker трактует как таймаут». Проверить, что бот корректно различает «пользователь нажал Cancel» и «AddIn завис», и не спамит retry на cancel. — **S**.
- [ ] **CHANGELOG.md: `[Unreleased]` отражает результаты аудита.** — **S**.

**Done when:** список расхождений между `RevitBIMFusion` и `TelegramBot` либо закрыт, либо превращён в issues в `TelegramBot`-репо; DTO/DTO-схемы совпадают; schema-файлы в `Docs/*.schema.json` существуют и валидируются.

### M6 — WorkerBridge: переключение исполнителя через конфиг (S)

- [ ] **Переключение исполнителя через конфиг без правки DI-регистрации.** `appsettings.json` или env. — **M**.

### M7 — v1.0 release (после M0–M6)

**Release criteria для v1.0:**

- [ ] **Все пункты M0.6, M2, M5.2 (TelegramBot), M5.3 закрыты**
- [ ] `BimTaskExecutor` используется в production (хотя бы один реальный кейс)
- [ ] `.editorconfig` принят командой, в PR review есть baseline-проверка
- [ ] **`StopOnFirstError` — финальное решение:** проверить, использует ли `DwgExportProcessor.ExportSheetsToDwg` поле `request.StopOnFirstError`. Если **нет** — **удалить** поле из `ExportRequest` (dead code per YAGNI). Если **да** — оставить, но задокументировать default = `false` (collect all errors). См. M2.
- [x] **Code review по best practices:** сводный чек-лист добавлен в `CONTRIBUTING.md → Code Review Checklist`.

---

## Рекомендуемый порядок работ

| Приоритет | Работа | Severity | Обоснование |
|-----------|--------|----------|-------------|
| 🟠 **1** | **M5.3 — Schema sync & edge cases** | 🟠 Medium | DTO-схемы, CLI args, кросс-платформенные пути, таймауты. 🔸 Приоритет зависит от статуса Telegram Bot |
| 🟢 **2** | **M3 — Coding Standards** | 🟢 Low | Analyzers уже включены. Warn-as-error имеет смысл только после CI |
| 🟢 **3** | **M6 — WorkerBridge config switching** | 🟢 Low | YAGNI — пока один executor |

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

> **Контекст:** M5 (Telegram Bot) открывает attack surface: произвольный JSON читается в `TaskFileParser.Parse`, произвольный путь в `WorkerCommandHandler.ResolveTaskFilePath`, `task.FilePath` берётся из ненадёжного источника.

- [ ] **JSON schema validation** для `TaskFile` / `ResultFile` (не только ручные проверки в `TaskFileParser`). Использовать `JsonSchema.Net` или `NJsonSchema`. — **M**.
- [ ] **Path traversal prevention** в `WorkerCommandHandler.ResolveTaskFilePath`: нормализовать путь, проверить что он внутри allowed directory (например, `%TEMP%\RevitWorker\Tasks\`). — **S**.
- [ ] **`.rvt` file signature check** в `BimTaskExecutor`: первые 4 байта файла должны быть валидным Revit header. Защита от подмены `.txt` с расширением `.rvt`. — **S**.
- [ ] **Размер TaskFile ограничить** (например, ≤ 1 MB) — защита от malicious huge files. — **S**.

### Observability & Metrics 🆕

> **Контекст:** M4 закрывает logging. После него — структурированные метрики для мониторинга в production (особенно для headless WorkerBridge, где нет UI-обратной связи).

- [ ] **`ExportMetrics` DTO** в `ExportResult`: `{ SheetsCount, Duration, OutputSize, ErrorsCount }`. `ExportCoordinator` уже измеряет elapsed; добавить остальные поля. — **S**.
- [ ] **Serilog → OpenTelemetry sink** (один NuGet + одна строка в `LoggingExtensions`). Полезно для headless-режима, где логи не интерактивны. — **M**.
- [ ] **Per-sheet metrics** в `DwgExportProcessor` (sidx, sheet number, duration per sheet) — для бот-отчётов "5 из 500 готово". — **M**.

### Process Quality 🆕

> **Контекст:** рекомендации из внешнего аудита. Перед v1.0 — формализовать процесс разработки.

- [ ] **`.github/PULL_REQUEST_TEMPLATE.md`** с секциями: Summary, Related issue, Type of change, Test plan (3 platforms built), CHANGELOG entry, BimPluginContract impact. — **S**.
- [ ] **`.github/ISSUE_TEMPLATE/`** — `bug_report.md` и `feature_request.md`. — **S**.
- [ ] **`CODEOWNERS`** файл — привязать `RevitUtils/` к core maintainer, `ExportModule/` к фичевому owner'у. — **S**.
- [ ] **`Docs/USER_GUIDE.md`** на русском: установка, что делают 3 кнопки, где лежит лог, что такое "Worker". **HIGH priority** — самый крупный gap для конечного пользователя. — **M**.
- [ ] **`Docs/INSTALLATION.md`**: per-user vs per-machine install, .addin манифест тестирование, MSIX как опция. — **M**.

---

## Долгосрочные идеи

- Поддержка Revit 2027+ (по мере выхода)
- REST/WebSocket интерфейс вместо файлового контракта (если Worker перейдёт на API)
- **Installer / MSIX-пакет** для деплоя без ручного копирования `.addin`
- Мониторинг производительности (OpenTelemetry / Prometheus экспортёр)
- Архитектурные диаграммы (Mermaid + `gitnexus wiki`)

---

## Версионирование

Проект следует [Semantic Versioning](https://semver.org/). До v1.0 API считается нестабильным.

| Версия | Планируемые включения |
|--------|----------------------|
| **v0.9** | M3 (Coding Standards) + M6 (Config switching) + M5.2 (TelegramBot sync) + M5.3 — cleanup перед v1.0 |
| **v1.0** | M7 — stable, production-ready, все CRITICAL/HIGH закрыты |
| v1.x | ParameterModule, SheetModule, LinkModule, Security/Process quality треки, NuGet пакеты (если появятся потребители) |
