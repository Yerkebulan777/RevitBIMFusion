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
| Command dispatch pattern (`DispatchedRevitCommand<THandler>`) | ✅ Готово |
| Dependency Injection (Microsoft.Extensions.DI) | ✅ Готово |
| Structured logging (Serilog) | ✅ Готово |
| ExportModule: PDF / DWG / NWC — базовая реализация | ✅ Готово |
| **3 отдельные кнопки экспорта (PDF/DWG/NWC)** | ✅ **Готово (Приоритет №1)** |
| **M0 — Critical fixes (стабильность)** | ✅ **Готово** |
| **M1 — ExportModule: DI + гигиена** | ✅ **Готово** |
| WorkerBridge: контракт `TaskFile` / `ResultFile` | ✅ Готово |
| Поддержка Revit 2019 / 2023 / 2024 / 2025 / 2026 | ✅ Готово |
| Availability controllers (10 сценариев) | ✅ Готово |
| CI/CD через GitHub Actions (build matrix R19/R23/R26) | ✅ Готово |
| Coding rules (DRY/KISS/YAGNI) — enforce в IDE/CI | 🔄 В работе (M3) |

---

## Приоритет №1: 3 отдельные кнопки экспорта на риббоне

> **Статус: ✅ ВЫПОЛНЕНО**

Вместо одной общей кнопки «Export» — три отдельные: **PDF**, **DWG**, **NWC**. Каждая запускает свой процессор напрямую через отдельный `DispatchedRevitCommand<>` + `ICommandHandler`.

### Что сделано

1. Созданы 3 `DispatchedRevitCommand<>`:
   - `PdfDispatchedCommand : DispatchedRevitCommand<PdfExportCommandHandler>` (условно, `!REVIT2019`)
   - `DwgDispatchedCommand : DispatchedRevitCommand<DwgExportCommandHandler>`
   - `NwcDispatchedCommand : DispatchedRevitCommand<NwcExportCommandHandler>`
2. Создан базовый класс `ExportSingleHandler` с общей логикой:
   - Проверка активного документа
   - `ExportRequest.FromDocument(doc)`
   - Вызов `ExportCoordinator.Export(uidoc, type, request)`
3. Три кнопки в `RibbonPanelBuilder`:
   - `DWG`, `NWC` (всегда), `PDF` (только `!REVIT2019`)
4. Старые `ExportModuleCommandHandler` и `ExportModuleDispatchedCommand` удалены.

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
- [x] **`StopOnFirstError` уважается в цикле экспорта.** `ExportRequest.StopOnFirstError` прерывает DWG per-sheet loop при `doc.Export(...) == false` или исключении. — **S**.
- [x] **`CanExport` pre-check перед запуском координатора.** Если выбранный процессор не может экспортировать и ни один другой зарегистрированный процессор тоже не может — логируется общий отказ и экспорт не стартует. — **S**.
- [x] **`CanExport` — логировать причину отказа.** `Pdf`/`Dwg`/`Nwc` логируют причину каждого `return false`. — **S**.

**Done when:** `StopOnFirstError` работает; `CanExport` логирует причины отказа.

### M3 — Coding Standards: правила DRY/KISS/YAGNI в IDE/CI (L)

> Цель: механическое enforce код-стиля и базовых правил.

- [ ] **`Microsoft.CodeAnalysis.NetAnalyzers` через `Directory.Build.props`.** Включить analysis-level правила, отключить слишком шумные (`CA1014`, `CA1303`, `CA1848` если мешают). Кросс-TFM совместимо. — **M**.

**Done when:** анализаторы активны на R25/R26.

### M4 — Logging audit: перепроверить логирование (M)

> **Зачем:** grep по проекту находит всего **16 `logger.LogX(...)` вызовов в 6 файлах** на ~80 production-source-файлов. Это означает, что логирование тонкое — большая часть операций (открытие/сохранение документа, каждая итерация per-sheet в DWG-экспорте, валидации в `SheetModelHelper`, сетевые/file-IO операции в `WorkerBridge`, ошибки Revit-API) **проходит без следа**. Когда пользователь приходит с багом «экспорт упал на 200-м листе», в `RevitBIMFusion.log` почти нечего смотреть.
>
> **Цель:** один проход по проекту, чтобы логирование перестало быть декоративным. Не «добавить логи везде» (YAGNI) — добавить в **точках, где отсутствие лога делает диагностику невозможной**.

- [ ] **Coverage audit — критические пути.** Каждая команда (dispatcher): `started` / `completed` / `failed` с контекстом. Каждый экспортный процессор: `start` (формат, output dir) / `per-sheet` (sidx, sheet number, duration) / `finish` (total duration, output size) / `error` (с stack trace). `WorkerBridge`: чтение `TaskFile` / запись `ResultFile` / каждый `IBimTaskExecutor.Execute`. — **M** (пунктирный, не нужен на 100% путей).
- [ ] **Структурное логирование — consistency check.** Все сообщения через шаблоны (`"Processing {Sheet} of {Total}"`), ни одного `$"..."` интерполятора внутри `LogX(...)`. Уже сделано: 0 матчей на `_logger.LogX(... $\"{`). Проверить свежим grep'ом перед коммитом. — **S**.
- [ ] **Уровни логирования — ревизия.** Проверить, что `Debug`/`Trace` не пишут в продакшен-конфиг Serilog. `Information` — для нормального потока, `Warning` — для восстановимых ситуаций, `Error` — для исключений, `Debug` — только под условной компиляцией или `IsEnabled`-проверкой. — **S**.
- [ ] **Исключения — логировать перед re-throw / `Result.Failed`.** `DispatchedRevitCommand<THandler>` ловит всё и конвертирует в `Result.Failed` — но **до** этого в лог должен попасть `logger.LogError(ex, "...")` с полным stack trace и контекстом (команда, документ, пользователь). — **S**.
- [ ] **PII / paths — sanitization review.** Полные пути к файлам пользователя (`C:\Users\ivanov\...`) в `Information` логах — нежелательны. Логично маскировать до `...\filename.rvt`. Проверить, что в логи не утекают токены/секреты. — **S**.
- [ ] **Производительность — нет логов в hot loop.** `DwgExportProcessor.ExportSheetsToDwg` бежит per-sheet. Если туда добавить `_logger.LogInformation` без `IsEnabled(LogLevel.Debug)`-гарда — на 500+ листах это сожрёт I/O. Проверить, что либо лог только в `Debug`, либо за `if (_logger.IsEnabled(...))`. — **S**.
- [ ] **Serilog-конфиг — review.** `~/Documents/RevitBIMFusion/RevitBIMFusion.log` (file sink) — ок. Проверить: rolling policy (size-based или daily), retention (бесконечный файл → OOM диска за месяцы), уровень по умолчанию в Release vs Debug. — **S**.
- [ ] **CHANGELOG.md: `[Unreleased]` отражает аудит.** — **S**.

**Done when:** для каждой команды и каждого экспорта в логе есть `started` / `finish` / `error` с контекстом; ни одно исключение не теряется без `LogError` со stack trace; per-sheet логи либо за `IsEnabled`, либо на `Debug`; grep `_logger.LogX(... $\"{` пуст.

### M5 — WorkerBridge ↔ TelegramBot: перепроверить связку (M)

> **Зачем:** `Docs/BimPluginContract.md` — это единственная точка стыка между этим репозиторием и **отдельным** репозиторием `TelegramBot` (проиндексирован в GitNexus рядом с `RevitBIMFusion`, в `C:\Users\y.zhumabayev\Repository\TelegramBot`). Когда оба репо эволюционируют параллельно, контракт может разойтись: новое поле в `TaskFile` появится в одном, но не в другом; статусная строка сменит casing; таймауты не сойдутся. До того, как M5 (production executor) пойдёт в прод, нужно убедиться, что обе стороны говорят на одном языке.
>
> **Цель:** один проход end-to-end, чтобы контракт, реализация и UI бота не разъезжались. **Не «переписать бота»** (он в другом репо) — только сверить и зафиксировать расхождения, потом либо закрыть тут, либо выдать issue в `TelegramBot`.


- [ ] **Сверить TaskFile/ResultFile DTO с ботом.** Поля `commandId` / `commandText` / `filePath` / `resultFilePath` / `options` (TaskFile) и `status` / `errorMessage` / `outputFiles` (ResultFile) — в каждом из репо лежат свои классы. Идентичны ли casing, JSON-имена, optional-семантика? Рекомендация: вынести в shared JSON-schema (`Docs/TaskFile.schema.json` / `ResultFile.schema.json`) и валидировать на обеих сторонах. — **M**.
- [ ] **Валидация обязательных полей.** `TaskFileParser.Parse` валидирует обязательные поля (упомянуто в контракте, стр. 71). Проверить, что бот тоже валидирует **свой** вход перед записью TaskFile. И наоборот — что AddIn не пишет `ResultFile` с `status="done"` и пустым `outputFiles` без валидации со своей стороны. — **S**.
- [ ] **CLI-аргументы (`Revit.exe /command ...`).** Контракт (стр. 67-68) фиксирует три аргумента. Бот может запускать Revit иначе (через `Process.Start` с другим набором args) — сверить, что `WorkerCommandHandler.ResolveTaskFilePath` понимает оба формата. — **S**.
- [ ] **Timeout / retry policy.** Контракт упоминает «ResultFile отсутствует по таймауту → retry» (стр. 92), но конкретного таймаута нет. Согласовать с ботом: дефолт (60s? 5min?), `commandText`-specific (DWG на 500 листов = дольше), backoff. — **M**.
- [ ] **Кросс-платформенные пути.** Контракт пишет `"C:/Projects/building.rvt"` (прямой слэш). Бот может передавать Windows-стиль `"C:\\Projects\\..."`. `JsonIo` парсит — но `Environment.GetCommandLineArgs` и `Path.Combine` в Windows-стиле могут сломаться на UNC- или путях с пробелами. Проверить end-to-end. — **S**.
- [ ] **Команды в roadmap контракта vs. реализация.** `BIMDOC`, `CLASHREP`, `AUTORES`, `IFC` (строки 102-107) — все `🔜 план`. Бот может уже слать одну из них; AddIn вернёт `ResultFile.Failed("Unknown command: IFC")`. Согласовать с ботом, что бот НЕ шлёт неподдерживаемые команды, а AddIn умеет отвечать структурной ошибкой (не «Unknown command», а «NotImplemented yet, see BimPluginContract v0.x»). — **S**.
- [ ] **Ошибки и cancelled-семантика.** Контракт (стр. 93) говорит: «AddIn вернул `Result.Cancelled` → ResultFile не пишется; Worker трактует как таймаут». Проверить, что бот корректно различает «пользователь нажал Cancel» и «AddIn завис», и не спамит retry на cancel. — **S**.
- [ ] **Версионирование контракта.** Сейчас контракт в `BimPluginContract.md` без явной версии. Ввести `contractVersion: "0.x"` в TaskFile/ResultFile или в комментарий файла, чтобы будущие breaking changes можно было отслеживать. — **S**.
- [ ] **Ошибки всегда пишутся в ResultFile.** Сейчас при битом JSON или неожиданном исключении `executor.Execute` ResultFile не пишется — Telegram видит таймаут. Нужно переписать `WorkerCommandHandler`: всегда писать `ResultFile.Failed`, даже при исключении. Для битого JSON — писать `.error.json` рядом с task-файлом. — **S**.
- [ ] **CHANGELOG.md: `[Unreleased]` отражает результаты аудита.** — **S**.

**Done when:** список расхождений между `RevitBIMFusion` и `TelegramBot` либо закрыт, либо превращён в issues в `TelegramBot`-репо; в `BimPluginContract.md` появился `contractVersion`; бот умеет корректно интерпретировать «NotImplemented yet»; DTO/DTO-схемы совпадают; ResultFile пишется при любой ошибке.

### M6 — WorkerBridge: переключение исполнителя через конфиг (S) ✅ Частично

> **Статус:** `IBimTaskExecutor` существует, `BimTaskExecutor` (production) реализован. Mock-исполнитель не нужен — исполнитель сразу production-ready.

- [x] **`IBimTaskExecutor` интерфейс.** Контракт: `TaskFile → ResultFile`. — **S**. ✅
- [x] **`BimTaskExecutor`, делегирующий в `ExportCoordinator` по `commandText`.** `PDF`/`DWG`/`NWC` маппинг. — **M**. ✅
- [ ] **Переключение исполнителя через конфиг без правки DI-регистрации.** `appsettings.json` или env. — **M**. ⬜

### M7 — v1.0 release (после M0–M6)

**Release criteria для v1.0:**

- [x] CI/CD через GitHub Actions: сборка для всех 3 ключевых конфигураций на каждый push (`Debug.R19` / `Debug.R23` / `Debug.R26`) — matrix workflow ✅
- [ ] Все пункты M2–M6 закрыты (по актуальному приоритету)
- [ ] `BimTaskExecutor` используется в production (хотя бы один реальный кейс)
- [ ] ~~NuGet-пакет для `CommonUtils` / `RevitUtils` опубликован~~ (YAGNI — нет потребителей)
- [ ] `.editorconfig` принят командой, в PR review есть baseline-проверка
- [ ] **Логирование в каждой команде и каждом экспорте** (закрывает M4)
- [ ] **Контракт WorkerBridge ↔ TelegramBot синхронизирован** (закрывает M5, приоритет зависит от статуса бота)

---

## Рекомендуемый порядок работ

> Основан на критическом пересмотре 2026-06-15. Полный текст — [`Docs/Recommendations.md`](Docs/Recommendations.md).

| Приоритет | Работа | Обоснование |
|-----------|--------|-------------|
| ✅ ~~**1**~~ | ~~**CI/CD — GitHub Actions**~~ (выделен из M7) | Готово: `.github/workflows/build.yml`, matrix R19/R23/R26. |
| 🔴 **2** | **M2 — UX-фиксы** | CanExport молча отказывает, StopOnFirstError не работает |
| 🟠 **3** | **M4 — Logging audit** | Ключевые пути уже логируются, audit поднимет качество диагностики |
| 🟠 **4** | **M5 — WorkerBridge sync** | 🔸 **Приоритет зависит от статуса Telegram Bot:** если бот в production → 🟠 Medium; если не введён → 🟢 Low (YAGNI) |
| 🟢 **5** | **M3 — Coding Standards** | Analyzers уже включены. Warn-as-error имеет смысл только после CI |
| 🟢 **6** | **M6 — WorkerBridge config switching** | YAGNI — пока один executor |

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

- [ ] **Диаграмма кодовой базы** — визуализация всех логических взаимосвязей: модули → сервисы → команды → DI-регистрации. Источник данных — граф GitNexus (962+ символов, 1648 связей). Формат: Mermaid в `Docs/Architecture.md` и/или интерактивная HTML-карта через `gitnexus wiki`. Охватить: command dispatch flow, модульные зависимости, IExportProcessor-иерархию, WorkerBridge-контракт.
- [ ] NuGet-пакет для `CommonUtils` / `RevitUtils` (переиспользование в других плагинах)
- [ ] StyleCop/Analyzers второй волны (CA18xx серия — производительность)

---

## Долгосрочные идеи

- Поддержка Revit 2027+ (по мере выхода)
- REST/WebSocket интерфейс вместо файлового контракта (если Worker перейдёт на API)
- Installer / MSIX-пакет для деплоя без ручного копирования `.addin`
- Мониторинг производительности (OpenTelemetry / Prometheus экспортёр)

---

## Версионирование

Проект следует [Semantic Versioning](https://semver.org/). До v1.0 API считается нестабильным.

| Версия | Планируемые включения |
|--------|----------------------|
| **v0.4** | **🔥 Текущая — M0 + M1 + 3 кнопки** |
| **v0.5** | **✅ CI/CD (GitHub Actions) — matrix R19/R23/R26** |
| v0.6   | M2 (UX-фиксы экспорта) |
| v0.7   | M4 (Logging audit) |
| v0.8   | M5 (WorkerBridge sync) / M3 (Coding Standards) |
| v0.9   | M6 (WorkerBridge config switching) |
| **v1.0** | M7 — stable, production-ready |
| v1.x   | ParameterModule, SheetModule, NuGet packages (если появятся потребители) |
