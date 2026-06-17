# Roadmap

## Статус

Проект находится в активной разработке до `v1.0`. API и JSON-контракт считаются
нестабильными до первого стабильного релиза.

Перед каждым PR обязательна ручная проверка трёх ключевых конфигураций:

```powershell
dotnet build -c "Debug.R19"   # Revit 2019 / .NET Framework 4.7
dotnet build -c "Debug.R23"   # Revit 2023 / .NET Framework 4.8
dotnet build -c "Debug.R26"   # Revit 2026 / .NET 8.0-windows
```

Эти конфигурации покрывают все три runtime-платформы. Пропуск любой из них —
блокер для PR.

---

## Текущий фокус

| Приоритет | Трек | Риск | Суть |
|-----------|------|------|------|
| 1 | WorkerBridge contract sync | High | Синхронизировать DTO, JSON Schema и retry/timeout semantics с TelegramBot |
| 2 | Security & input validation | High | Ограничить доверие к TaskFile, путям и входным файлам |
| 3 | Process quality | Medium | Довести PR/issue templates, CODEOWNERS и installation docs |
| 4 | RevitUtils modernization | Medium | Постепенно заменить ручной Revit API boilerplate на `Nice3point.Revit.Extensions` |
| 5 | Observability | Low | Добавить production-метрики и трассировку для headless-режима |

---

## До v1.0

### WorkerBridge contract sync

- [ ] Синхронизировать `TaskFile` DTO с TelegramBot: `contractVersion`, `commandId`, `commandText`, `filePath`, `resultFilePath`, `options`.
- [ ] Синхронизировать `ResultFile` DTO с TelegramBot: `contractVersion`, `status`, `errorMessage`, `errorDetails`, `outputFiles`.
- [ ] Зафиксировать одинаковый enum/casing для `status`: `done`, `failed`, `cancelled`.
- [ ] Подключить `Docs/TaskFile.schema.json` и `Docs/ResultFile.schema.json` к валидации на обеих сторонах.
- [ ] Согласовать поведение TelegramBot для `NotImplemented:` ошибок: не retry'ить неподдерживаемые команды.
- [ ] Согласовать timeout/retry policy: базовый timeout, backoff, отдельные лимиты для долгих экспортов.
- [ ] Сверить CLI-запуск Revit: `/command "{CommandText}" "{FilePath}" "{TaskFilePath}"`, пути с пробелами, UNC-пути.
- [ ] Зафиксировать cancelled-семантику: пользовательская отмена manual debug не должна выглядеть как зависание production worker.

**Done when:** DTO и schema совпадают в обоих репозиториях, edge cases превращены в закрытые задачи или issues TelegramBot, production retry не маскирует ожидаемые ошибки.

### Security & input validation

- [ ] Валидировать `TaskFile` и `ResultFile` по JSON Schema, а не только ручными guard clauses.
- [ ] Ограничить размер TaskFile, например `<= 1 MB`, до десериализации.
- [ ] Нормализовать `taskFilePath` в `WorkerCommandHandler.ResolveTaskFilePath` и ограничить allowed directory для production-режима.
- [ ] Валидировать `task.ResultFilePath`: абсолютный Windows-путь, допустимая директория, запрет device paths.
- [ ] Проверять `.rvt` входной файл глубже расширения: существование, доступность, ожидаемый Revit-файл или безопасный fallback.
- [ ] Явно валидировать `WorkerBridge.ExecutorType`: разрешены только `Production` и `Mock`; неизвестное значение должно логироваться как ошибка конфигурации.
- [ ] Решить политику `TaskFile.options`: какие ключи officially supported, какие игнорируются, какие запрещены.

**Done when:** недоверенные JSON и пути не могут заставить AddIn читать/писать вне разрешённого сценария, а TelegramBot получает структурированную ошибку вместо таймаута.

### Process quality

- [ ] Добавить `.github/PULL_REQUEST_TEMPLATE.md` с секциями: Summary, Related issue, Type of change, Test plan, 3-platform build, BimPluginContract impact.
- [ ] Добавить `.github/ISSUE_TEMPLATE/bug_report.md`.
- [ ] Добавить `.github/ISSUE_TEMPLATE/feature_request.md`.
- [ ] Добавить `CODEOWNERS` для ключевых зон: `RevitUtils/`, `ExportModule/`, `WorkerBridge/`, `Docs/`.
- [ ] Добавить `Docs/INSTALLATION.md`: per-user/per-machine install, `.addin` manifest, ручное тестирование, MSIX как опция.
- [ ] Решить нужен ли `CHANGELOG.md`; если нужен — добавить и закрепить формат, если нет — убрать ссылки на него из PR-процесса.

**Done when:** новый PR можно проверить по шаблону без устных договорённостей, установка описана отдельно от user guide.

### RevitUtils modernization

- [ ] `RevitUtils/Helpers/ParameterHelper.cs`: заменить ручной поиск instance/type параметров на `FindParameter`, сохранив обратную совместимость API.
- [ ] `RevitUtils/Helpers/CollectorHelper.cs`: заменить ручные `FilteredElementCollector` boilerplate на `CollectElements()` там, где это кросс-TFM совместимо.
- [ ] `RevitUtils/Helpers/ViewHelper.cs`: постепенно перевести поиск view types/views на `Nice3point.Revit.Extensions`.
- [ ] `RevitUtils/Helpers/UnitManager.cs`: оценить замену `UnitUtils.*` на `ToMillimeters()` / `ToFeet()` с учётом pre-2021 API.
- [ ] `ExportModule/Processors/*.cs`: убрать оставшиеся прямые обходы `RevitUtils`, если для сценария уже есть helper.
- [ ] Зафиксировать исключения, где прямой Revit API проще и безопаснее, комментарием `WHY`.

**Done when:** новые Revit API сценарии добавляются через `RevitUtils`, а не копируют collector/parameter/transaction boilerplate в feature modules.

### Observability

- [ ] Добавить Serilog sink или adapter для OpenTelemetry в headless-сценариях.
- [ ] Добавить per-sheet metrics для DWG/PDF: номер листа, длительность, результат, путь.
- [ ] Протащить export metrics в `ResultFile` или отдельный sidecar, если TelegramBot должен показывать прогресс/статистику.
- [ ] Добавить correlation id из `TaskFile.commandId` в scope логирования WorkerBridge.

**Done when:** production worker можно диагностировать по логам/метрикам без доступа к UI Revit.

---

## После v1.0

### Новые модули

- [ ] `ParameterModule` — массовое редактирование параметров элементов.
- [ ] `SheetModule` — автогенерация листов и видов по шаблону.
- [ ] `LinkModule` — управление связанными файлами: загрузка, перезагрузка, статус.

### WorkerBridge

- [ ] Поддержать команды `IFC`, `BIMDOC`, `CLASHREP`.
- [ ] Поддержать `AUTORES` через внешний Python-скрипт по контракту.
- [ ] Типизировать `TaskFile.options` по `commandText`.
- [ ] Настроить кастомный `BaseExportDirectory` для WorkerBridge без нарушения контракта.
- [ ] Рассмотреть REST/WebSocket transport вместо файлового контракта, если Worker перейдёт на API.

### Инфраструктура

- [ ] Диаграмма кодовой базы: Mermaid в `Docs/Architecture.md` или интерактивная карта через `gitnexus wiki`.
- [ ] NuGet-пакеты для `CommonUtils` / `RevitUtils`, если появятся внешние потребители.
- [ ] Installer/MSIX для деплоя без ручного копирования `.addin`.
- [ ] Вторая волна analyzers: performance rules (`CA18xx`) и точечные suppressions с `WHY`.

---

## Версионирование

Проект следует [Semantic Versioning](https://semver.org/).

| Версия | Планируемое содержание |
|--------|------------------------|
| `v0.9` | WorkerBridge contract sync, security validation, process docs |
| `v1.0` | Stable JSON contract, production-ready WorkerBridge, закрытые High/Critical риски |
| `v1.x` | Новые feature modules, installer, расширенные метрики, дополнительные transports |
