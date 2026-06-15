# Roadmap

## Статус: в активной разработке

> Семантическое версионирование. До **v1.0** API считается нестабильным. Политика — manual verification: сборка на ключевых конфигурациях (`Debug.R19`/`Debug.R23`/`Debug.R25`), code review, запуск в реальном Revit. Unit-тесты не используются.

---

## Стратегические принципы (Best Practices)

Все изменения в кодовой базе сверяются с тремя правилами. Полные определения и примеры — в [`CONTRIBUTING.md`](CONTRIBUTING.md#best-practices-dry-kiss-yagni).

| Принцип | Коротко | Когда нарушать |
|---|---|---|
| **DRY** | Один источник истины. Дублирование логики, конфигурации, валидации — выноси в общий компонент. | Когда абстракция дороже копирования (1–2 места) |
| **KISS** | Минимальное решение для текущей задачи. Никаких «на будущее». | Когда сложность диктуется внешней системой (Revit API) |
| **YAGNI** | Не добавляй фичи, интерфейсы, конфиги, пока нет конкретного требования. | Никогда (это и есть определение) |

Эти правила **механически enforced** через `.editorconfig` + Roslyn-анализаторы (см. трек M3 ниже).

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

### M0 — Hotfixes (S)

- [ ] **`[CopyResultToClipboard]` на `ExportModuleDispatchedCommand`** — S. У `WorkerDispatchedCommand` есть, у экспорта нет. Диагностика улучшится немедленно.

### M1 — ExportModule: DI + базовая гигиена (M)

> Цель: убрать анти-паттерн «new в конструкторе», сделать процессоры тестируемыми и логируемыми.

- [ ] **`ExportCoordinator` принимает `IEnumerable<IExportProcessor>` через DI.** Заменить ручной словарь в конструкторе на `services.AddTransient<IExportProcessor, PdfExportProcessor>()` и т.д. — **M**, KISS-выигрыш.
- [ ] **`ExportModuleCommandHandler` получает `ExportCoordinator` через constructor injection.** Убрать `loggerFactory.CreateLogger<>()` из хэндлера. — **S**.
- [ ] **Логгеры в `PdfExportProcessor`/`DwgExportProcessor`/`NwcExportProcessor` через DI.** `ILogger<T>` в конструктор + логирование start/finish/error per-sheet. — **S** каждый.

**Done when:** все три процессора получают зависимости только из DI; `ExportCoordinator` не делает `new`; хэндлер не знает про `ILoggerFactory`.

### M2 — ExportModule: UX-фиксы (M)

> Цель: сделать экспорт управляемым и наблюдаемым. **Требует** решения по UI-диалогу (TaskDialog с CommandLink vs. WPF-окно).

- [ ] **UI выбора форматов.** Заменить заглушку `true/true/true` на диалог с чекбоксами (`TaskDialogCommandLink`) или WPF-окно. — **M**, требует решения.
- [ ] **`StopOnFirstError` уважается в цикле экспорта.** Прервать на `!r.IsSuccess && stopOnFirstError`. — **S**.
- [ ] **`CanExport` pre-check перед запуском координатора.** Если ни один процессор не может — показать причину в `TaskDialog`, не стартовать. — **S**.

**Done when:** пользователь явно выбирает форматы; кнопка на риббоне скрыта/неактивна, когда экспорт невозможен; `StopOnFirstError` работает.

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

### M5 — WorkerBridge: production executor (L)

> Цель: `IBimTaskExecutor` с двумя реализациями (`Mock`, `Export`), переключение через конфиг.

- [ ] **`IBimTaskExecutor` интерфейс.** Контракт: `TaskFile → ResultFile`. — **S**.
- [ ] **`RevitExportBimTaskExecutor`, делегирующий в `ExportCoordinator` по `commandText`.** `PDF`/`DWG`/`NWC` маппинг. — **M**.
- [ ] **Переключение исполнителя через конфиг без правки DI-регистрации.** `appsettings.json` или env. — **M**.

### M6 — v1.0 release (после M0–M5)

**Release criteria для v1.0:**

- [ ] Все пункты M0–M5 закрыты
- [ ] CI/CD через GitHub Actions: сборка для всех 5 конфигураций на каждый push
- [ ] `ROADMAP.md` секция «v0.x техдолг» полностью перенесена в CHANGELOG
- [ ] `RevitExportBimTaskExecutor` используется в production (хотя бы один реальный кейс)
- [ ] NuGet-пакет для `CommonUtils` / `RevitUtils` опубликован
- [ ] `.editorconfig` принят командой, в PR review есть baseline-проверка
- [ ] **Логирование в каждой команде и каждом экспорте** (закрывает M4)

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
| v0.4   | M0 (hotfixes), M1 (DI в ExportModule) |
| v0.5   | M2 (UX-фиксы экспорта) |
| v0.6   | M3 (Coding Standards) |
| v0.7   | M4 (Logging audit) |
| v0.8   | M5 (WorkerBridge production executor) |
| **v1.0** | M6 — stable command contract, CI/CD, 3 production-ready модуля |
| v1.x   | ParameterModule, SheetModule, NuGet packages |
