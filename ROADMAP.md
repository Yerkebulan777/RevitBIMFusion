# Roadmap

## Статус: в активной разработке

> Семантическое версионирование. До **v1.0** API считается нестабильным. Политика — manual verification: сборка на ключевых конфигурациях (`Debug.R19`/`Debug.R23`/`Debug.R25`), code review, запуск в реальном Revit. Unit-тесты не используются.

---

> **Стратегические принципы (DRY / KISS / YAGNI)** — в [`CONTRIBUTING.md`](CONTRIBUTING.md#best-practices-dry-kiss-yagni). Механически enforced через `.editorconfig` + Roslyn-анализаторы (см. трек M3 ниже).

---

## Текущее состояние (v0.x)

| Компонент | Статус |
|-----------|--------|
| Command dispatch pattern (`DispatchedRevitCommand<THandler>`) | ✅ Готово |
| Dependency Injection (Microsoft.Extensions.DI) | ✅ Готово |
| Structured logging (Serilog) | ✅ Готово |
| ExportModule: PDF / DWG / NWC — базовая реализация | ✅ Готово (с техдолгом, см. ниже) |
| WorkerBridge: контракт `TaskFile` / `ResultFile` | ✅ Готово |
| WorkerBridge: mock-исполнитель для отладки | ✅ Готово |
| Поддержка Revit 2019 / 2023 / 2024 / 2025 / 2026 | ✅ Готово |
| Availability controllers (10 сценариев) | ✅ Готово |
| Coding rules (DRY/KISS/YAGNI) — enforce в IDE/CI | 🔄 В работе (M3) |

---

## Milestones (M0 → M4)

> Оценки — S/M/L (S = ≤ 2 ч, M = полдня, L = 1–2 дня). Последовательность выбрана так, чтобы каждый milestone давал видимый результат и не ломал сборку.

### M0 — Critical fixes: стабильность (S)

> Цель: устранить проблемы, которые ломают плагин в production или теряют данные пользователя.

- [ ] **`NwcExportProcessor.CanExport()` — убрать `get_Geometry(new Options())`.** Заменить на проверку `e.Category != null`. Текущий код вызывает вычисление геометрии на каждом элементе документа — минуты выполнения, OOM на больших проектах. — **S**.
- [ ] **`ExportCoordinator.ToDictionary` — защита от дубликатов.** Добавить хендлер дублирующихся ключей или перейти на `AddSingleton` для `ExportCoordinator`. — **S**.
- [ ] **`NwcExportProcessor.PrepareDocumentForNwcExport` — не удалять CAD-импорты без подтверждения.** Либо предупреждать пользователя, либо не удалять (NWC-экспорт работает и с CAD-связями). — **S**.
- [ ] **`NwcExportProcessor.GetOrCreate3DView` — не плодить мусорные виды.** Если экспорт упал — удалить созданный 3D-вид. — **S**.
- [ ] **`SheetModelHelper.IsValidSheet` — убрать магический фильтр `sheetNumber is > 0 and < 500`.** Либо документировать, либо заменить на явную конфигурацию. — **S**.

### M1 — ExportModule: DI + базовая гигиена (M)

> Цель: убрать анти-паттерн «new в конструкторе», сделать процессоры тестируемыми и логируемыми.

- [x] **`ExportCoordinator` принимает `IEnumerable<IExportProcessor>` через DI.** — **M**. ✅ Выполнено: `ExportCoordinator` получает процессоры через DI-контейнер (`ExportModuleModule.RegisterServices` регистрирует `IExportProcessor` реализации).
- [x] **`ExportModuleCommandHandler` получает `ExportCoordinator` через constructor injection.** — **S**. ✅ Выполнено: хендлер принимает `ExportCoordinator` напрямую.
- [x] **`ILogger<ExportModuleCommandHandler>` добавлен.** — **S**. ✅ Выполнено: хендлер получает логгер через DI, UI-диалоги удалены.
- [ ] **Логгеры в `PdfExportProcessor`/`DwgExportProcessor`/`NwcExportProcessor` через DI.** `ILogger<T>` в конструктор + логирование start/finish/error per-sheet. — **S** каждый.
- [ ] **`ExportResult` и `ExportRequest` — сделать immutable.** Заменить `class` с `public set` на `record` или `init`-only properties. — **S**.
- [ ] **`NwcExportProcessor` — убрать пустые `catch` блоки.** Логировать ошибку через `ILogger<T>` перед RollBack. — **S**.
- [ ] **`DwgExportProcessor` — убрать мёртвый `SpinWait`.** Нигде не используется. — **S**.

**Done when:** все три процессора получают зависимости только из DI; ~~`ExportCoordinator` не делает `new`~~ ✅; ~~хэндлер не знает про `ILoggerFactory`~~ ✅; `ExportResult`/`ExportRequest` immutable; пустые `catch` логируют ошибки.

### M2 — ExportModule: UX-фиксы (M)

> Цель: сделать экспорт управляемым и наблюдаемым. **Требует** решения по UI-диалогу (TaskDialog с CommandLink vs. WPF-окно).

- [x] **UI диалоги удалены.** ExportModuleCommandHandler больше не показывает TaskDialog — работает в безголовом режиме. `ILogger` добавлен. — **S**. ✅ Выполнено.
- [ ] **`StopOnFirstError` уважается в цикле экспорта.** Прервать на `!r.IsSuccess && stopOnFirstError`. — **S**.
- [ ] **`CanExport` pre-check перед запуском координатора.** Если ни один процессор не может — залогировать и не стартовать. — **S**.
- [ ] **`CanExport` — логировать причину отказа.** Каждый `return false` должен сопровождаться `_logger.LogWarning("... skipped: {Reason}", ...)`. — **S**.
- [ ] **`DwgExportProcessor.ExportSheetsToDwg` — убрать `Thread.Sleep(100)`.** Вместо блокировки UI — нормальная обработка без задержки, либо `Task.Delay` на фоновом потоке (если причина — ожидание файловой системы). — **S**.

**Done when:** `StopOnFirstError` работает; `Thread.Sleep(100)` удалён; `CanExport` логирует причины отказа.

### M3 — Coding Standards: правила DRY/KISS/YAGNI в IDE/CI (L)

> Цель: механическое enforce код-стиля и базовых правил, без переписывания существующего кода. Включает `.editorconfig`, Roslyn-анализаторы, обновлённый `CONTRIBUTING.md`.

- [ ] **`.editorconfig` в корне репозитория.** Форматирование, naming conventions, выбранные IDE/CA-правила. Подавляет шум на R19 (PolySharp-маркеры). — **M**.
- [ ] **`Microsoft.CodeAnalysis.NetAnalyzers` через `Directory.Build.props`.** Включить analysis-level правила, отключить слишком шумные (`CA1014`, `CA1303`, `CA1848` если мешают). Кросс-TFM совместимо. — **M**.
- [ ] **Раздел «Best Practices: DRY / KISS / YAGNI» в `CONTRIBUTING.md`.** Конкретные примеры «хорошо/плохо» для каждого принципа в контексте RevitBIMFusion. — **M**.
- [ ] **CHANGELOG.md: `[Unreleased]` отражает введение правил.** — **S**.

**Done when:** новый код автоматически проверяется в IDE; PR-review имеет объективный baseline.

### M4 — Logging audit: перепроверить логирование (M)

> **Зачем:** grep по проекту находит всего **16 `logger.LogX(...)` вызовов в 6 файлах** на ~80 production-source-файлов. Это означает, что логирование тонкое — большая часть операций (открытие/сохранение документа, каждая итерация per-sheet в DWG-экспорте, валидации в `SheetModelHelper`, сетевые/file-IO операции в `WorkerBridge`, ошибки Revit-API) **проходит без следа**. Когда пользователь приходит с багом «экспорт упал на 200-м листе», в `RevitBIMFusion.log` почти нечего смотреть.
>
> **Цель:** один проход по проекту, чтобы логирование перестало быть декоративным. Не «добавить логи везде» (YAGNI) — добавить в **точках, где отсутствие лога делает диагностику невозможной**.

- [ ] **Coverage audit — критические пути.** Каждая команда (dispatcher): `started` / `completed` / `failed` с контекстом. Каждый экспортный процессор: `start` (формат, output dir) / `per-sheet` (sidx, sheet number, duration) / `finish` (total duration, output size) / `error` (с stack trace). `WorkerBridge`: чтение `TaskFile` / запись `ResultFile` / каждый `IBimTaskExecutor.Execute`. — **M** (пунктирный, не нужен на 100% путей).
- [ ] **Структурное логирование — consistency check.** Все сообщения через шаблоны (`"Processing {Sheet} of {Total}"`), ни одного `$"..."` интерполятора внутри `LogX(...)`. Уже сделано: 0 матчей на `_logger.LogX(... $"{`). Проверить свежим grep'ом перед коммитом. — **S**.
- [ ] **Уровни логирования — ревизия.** Проверить, что `Debug`/`Trace` не пишут в продакшен-конфиг Serilog. `Information` — для нормального потока, `Warning` — для восстановимых ситуаций, `Error` — для исключений, `Debug` — только под условной компиляцией или `IsEnabled`-проверкой. — **S**.
- [ ] **Исключения — логировать перед re-throw / `Result.Failed`.** `DispatchedRevitCommand<THandler>` ловит всё и конвертирует в `Result.Failed` — но **до** этого в лог должен попасть `logger.LogError(ex, "...")` с полным stack trace и контекстом (команда, документ, пользователь). — **S**.
- [ ] **PII / paths — sanitization review.** Полные пути к файлам пользователя (`C:\Users\ivanov\...`) в `Information` логах — нежелательны. Логично маскировать до `...\filename.rvt`. Проверить, что в логи не утекают токены/секреты. — **S**.
- [ ] **Производительность — нет логов в hot loop.** `DwgExportProcessor.ExportSheetsToDwg` бежит per-sheet. Если туда добавить `_logger.LogInformation` без `IsEnabled(LogLevel.Debug)`-гарда — на 500+ листах это сожрёт I/O. Проверить, что либо лог только в `Debug`, либо за `if (_logger.IsEnabled(...))`. — **S**.
- [ ] **Serilog-конфиг — review.** `~/Documents/RevitBIMFusion/RevitBIMFusion.log` (file sink) — ок. Проверить: rolling policy (size-based или daily), retention (бесконечный файл → OOM диска за месяцы), уровень по умолчанию в Release vs Debug. — **S**.
- [ ] **CHANGELOG.md: `[Unreleased]` отражает аудит.** — **S**.

**Done when:** для каждой команды и каждого экспорта в логе есть `started` / `finish` / `error` с контекстом; ни одно исключение не теряется без `LogError` со stack trace; per-sheet логи либо за `IsEnabled`, либо на `Debug`; grep `_logger.LogX(... $"{` пуст.

### M5 — WorkerBridge ↔ TelegramBot: перепроверить связку (M)

> **Зачем:** `Docs/BimPluginContract.md` — это единственная точка стыка между этим репозиторием и **отдельным** репозиторием `TelegramBot` (проиндексирован в GitNexus рядом с `RevitBIMFusion`, в `C:\Users\y.zhumabayev\Repository\TelegramBot`). Когда оба репо эволюционируют параллельно, контракт может разойтись: новое поле в `TaskFile` появится в одном, но не в другом; статусная строка сменит casing; таймауты не сойдутся. До того, как M5 (production executor) пойдёт в прод, нужно убедиться, что обе стороны говорят на одном языке.
>
> **Цель:** один проход end-to-end, чтобы контракт, реализация и UI бота не разъезжались. **Не «переписать бота»** (он в другом репо) — только сверить и зафиксировать расхождения, потом либо закрыть тут, либо выдать issue в `TelegramBot`.

- [ ] **Соответствие `BimPluginContract.md` фактической реализации в `WorkerBridge/`.** Контракт описывает `MockBimTaskExecutor` (стр. 119), но в текущем коде его нет — заменён на `BimTaskExecutor` в хосте. Либо вернуть mock в `WorkerBridge/`, либо обновить доку. — **S**.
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

### M6 — WorkerBridge: production executor (L)

> Цель: `IBimTaskExecutor` с двумя реализациями (`Mock`, `Export`), переключение через конфиг.

- [ ] **`IBimTaskExecutor` интерфейс.** Контракт: `TaskFile → ResultFile`. — **S**.
- [ ] **`RevitExportBimTaskExecutor`, делегирующий в `ExportCoordinator` по `commandText`.** `PDF`/`DWG`/`NWC` маппинг. — **M**.
- [ ] **Переключение исполнителя через конфиг без правки DI-регистрации.** `appsettings.json` или env. — **M**.

### M7 — v1.0 release (после M0–M6)

**Release criteria для v1.0:**

- [ ] Все пункты M0–M6 закрыты
- [ ] CI/CD через GitHub Actions: сборка для всех 5 конфигураций на каждый push
- [ ] `ROADMAP.md` секция «v0.x техдолг» полностью перенесена в CHANGELOG
- [ ] `RevitExportBimTaskExecutor` используется в production (хотя бы один реальный кейс)
- [ ] NuGet-пакет для `CommonUtils` / `RevitUtils` опубликован
- [ ] `.editorconfig` принят командой, в PR review есть baseline-проверка
- [ ] **Логирование в каждой команде и каждом экспорте** (закрывает M4)
- [ ] **Контракт WorkerBridge ↔ TelegramBot синхронизирован** (закрывает M5)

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
  1. Читать `exportDirectory` из `TaskFile.options` (через WorkerBridge)
  2. Если не задан — использовать дефолт `{RevitDir}/Export/` (автосоздание уже есть в процессорах через `Directory.CreateDirectory`)
  3. Для ручного режима (кнопка риббона) — добавить `ExportConfiguration.BaseExportDirectory`

### Инфраструктура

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
| v0.4   | M1 (DI в ExportModule) |
| v0.5   | M2 (UX-фиксы экспорта) |
| v0.6   | M3 (Coding Standards) |
| v0.7   | M4 (Logging audit) |
| v0.8   | M5 (WorkerBridge ↔ TelegramBot integration audit) |
| v0.9   | M6 (WorkerBridge production executor) |
| **v1.0** | M7 — stable command contract, CI/CD, 3 production-ready модуля |
| v1.x   | ParameterModule, SheetModule, NuGet packages |
