# Roadmap

## Статус: в активной разработке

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

### ExportModule — техдолг (выявлен при code review)

> Базовый экспорт PDF/DWG/NWC работает end-to-end (кнопка на риббоне → `ExportModuleCommandHandler` → `ExportCoordinator` → `IExportProcessor`). Но в реализации есть конкретные проблемы, которые нужно закрыть до v1.0.

- [ ] **`ExportCoordinator` → DI.** Сейчас процессоры инстанцируются через `new` в конструкторе. Нужно: `IEnumerable<IExportProcessor>` + регистрация `services.AddTransient<IExportProcessor, PdfExportProcessor>()` и т.д. в `ExportModuleModule.RegisterServices`.
- [ ] **`ExportModuleCommandHandler` → DI.** Сейчас сам конструирует `ExportCoordinator` с `loggerFactory.CreateLogger<>()`. Нужно: `ExportCoordinator` через constructor injection.
- [ ] **UI выбора форматов.** Сейчас `TaskDialog` подтверждения не позволяет выбирать форматы — `ExportConfiguration` флаги захардкожены `true/true/true`. Нужен диалог с чекбоксами (или `TaskDialogCommandLink`).
- [ ] **`StopOnFirstError`.** Объявлен в `ExportConfiguration`, но `ExportCoordinator.Export` его не уважает — обработать в `ExportModuleCommandHandler.Execute` (прервать цикл при `!r.IsSuccess && stopOnFirstError`).
- [ ] **Логгеры в процессорах.** `PdfExportProcessor`/`DwgExportProcessor`/`NwcExportProcessor` не получают `ILogger<T>` через конструктор. Добавить и залогировать старт/finish/error per-sheet.
- [ ] **`Thread.Sleep(100)` в DWG.** В `DwgExportProcessor.ExportSheetsToDwg` блокирует UI на каждый лист — на 500+ листах Revit покажет «не отвечает». Заменить на `SpinWait.SpinOnce()` или, лучше, периодический `Application.DoEvents`-эквивалент (для Revit — `UIApplication.Idling`).
- [ ] **NWC: деструктивный `PrepareDocumentForNwcExport`.** Удаляет CAD-связи без подтверждения. Вынести в опциональный шаг с подтверждением или (лучше) убрать совсем — пусть пользователь сам решает, оставлять ли связи перед экспортом.
- [ ] **`[CopyResultToClipboard]` на `ExportModuleDispatchedCommand`.** У `WorkerDispatchedCommand` есть, у экспорта нет — стоит добавить для удобной диагностики.
- [ ] **`CanExport` не используется.** На `IExportProcessor` есть метод, но `ExportModuleCommandHandler` его не вызывает — кнопка на риббоне доступна всегда, пока есть активный графический вид. Включить pre-check и показать причину в `TaskDialog`.
- [ ] **Юнит-тесты:** `IExportProcessor` mock'и + `ExportCoordinator` (start/finish/StopOnFirstError); опционально — `ExportRequest.FromDocument` с замороженным `Document`.

### WorkerBridge — production-исполнитель
- [ ] Ввести `IBimTaskExecutor` интерфейс с реализациями `Mock` и `Export`
- [ ] Реализовать `RevitExportBimTaskExecutor`, делегирующий в `ExportCoordinator` по `commandText` (`PDF`/`DWG`/`IFC`/`NWC`)
- [ ] Переключение исполнителя через конфиг, без правки DI-регистрации

### WorkerBridge — расширение контракта
- [ ] Поддержать команды `BIMDOC`, `CLASHREP`
- [ ] Поддержать `AUTORES` → внешний Python-скрипт по контракту

### Тесты
- [ ] Unit-тесты: `TaskFileParser` / `ResultFileWriter` (golden JSON, атомарная запись)
- [ ] Тест atomic write на уже существующий result-файл

---

## Среднесрочные задачи

### Новые модули
- [ ] **ParameterModule** — массовое редактирование параметров элементов
- [ ] **SheetModule** — автогенерация листов и видов по шаблону
- [ ] **LinkModule** — управление связанными файлами (загрузка / перезагрузка / статус)

### Инфраструктура
- [ ] CI/CD через GitHub Actions (сборка для всех конфигураций, артефакты по релизам)
- [ ] NuGet-пакет для `CommonUtils` / `RevitUtils` (переиспользование в других плагинах)
- [ ] `.editorconfig` для унификации стиля кода

### WorkerBridge
- [ ] Интеграционные тесты с реальным Worker-оркестратором
- [ ] Поддержка вложенных `options` (типизированные DTO по `commandText`)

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
| v0.x | WorkerBridge production executor, IBimTaskExecutor, unit tests, **ExportModule техдолг** |
| v1.0 | Stable command contract, CI/CD, 3 production-ready модуля |
| v1.x | ParameterModule, SheetModule, NuGet packages |
