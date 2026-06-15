# Roadmap

## Статус: в активной разработке

---

## Текущее состояние (v0.x)

| Компонент | Статус |
|-----------|--------|
| Command dispatch pattern (`DispatchedRevitCommand<THandler>`) | ✅ Готово |
| Dependency Injection (Microsoft.Extensions.DI) | ✅ Готово |
| Structured logging (Serilog) | ✅ Готово |
| ExportModule: PDF / DWG / NWC | ✅ Готово |
| WorkerBridge: контракт `TaskFile` / `ResultFile` | ✅ Готово |
| WorkerBridge: mock-исполнитель для отладки | ✅ Готово |
| Поддержка Revit 2019 / 2023 / 2024 / 2025 / 2026 | ✅ Готово |
| Availability controllers (10 сценариев) | ✅ Готово |

---

## Ближайшие задачи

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
| v0.x | WorkerBridge production executor, IBimTaskExecutor, unit tests |
| v1.0 | Stable command contract, CI/CD, 3 production-ready модуля |
| v1.x | ParameterModule, SheetModule, NuGet packages |
