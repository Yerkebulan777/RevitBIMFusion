# Modules

Индекс всех проектов решения, сгруппированный по **архитектурным категориям** (Host / Module / Bridge / Infrastructure). Определение категорий и обоснование классификации — в [`Architecture.md`](Architecture.md#категории-проектов).

> **Структура плоская**: все 5 проектов лежат в корне `.sln`. Категории — концептуальные, не отражены в путях. По мере роста числа bridges/модулей — вынести в `Bridges/`, `Modules/`, `Infrastructure/`.

---

## Host

### RevitBIMFusion

**Путь:** `RevitBIMFusion/`  
**Категория:** Host — точка входа AddIn, DI-корень, риббон, dispatched commands. **Один в решении.**

| Файл | Роль |
|------|------|
| `Application.cs` | `ExternalApplication`, старт DI и ribbon |
| `Infrastructure/Hosting/ServiceCollectionBuilder.cs` | Сборка `IServiceProvider`, регистрация всех модулей |
| `Infrastructure/Ui/RibbonPanelBuilder.cs` | Создание кнопок и панелей ленты |
| `Infrastructure/Availability/` | 10 контроллеров доступности команд |
| `Commands/Dispatched/` | `DispatchedRevitCommand<THandler>` обёртки |

**Документация:** [`RevitBIMFusion/ALGORITHM.md`](../RevitBIMFusion/ALGORITHM.md) · [`RevitBIMFusion/AGENTS.md`](../RevitBIMFusion/AGENTS.md)

---

## Modules (feature)

> Пользовательские фичи. Имеют кнопку на риббоне, реализуют `ICommandHandler`. Фича = «X в Revit».

### ExportModule

**Путь:** `ExportModule/`  
**Назначение:** Экспорт документов Revit в PDF, DWG, NWC.

| Файл | Роль |
|------|------|
| `ExportModuleModule.cs` | DI-регистрация (статический `RegisterServices`) |
| `Commands/ExportModuleCommandHandler.cs` | `ICommandHandler` — точка входа бизнес-логики |
| `Core/ExportCoordinator.cs` | Координатор: перебирает процессоры по формату |
| `Core/IExportProcessor.cs` | Интерфейс процессора формата |
| `Core/ExportRequest.cs` | Входной DTO экспорта |
| `Core/ExportResult.cs` | Выходной DTO результата |
| `Processors/PdfExportProcessor.cs` | Экспорт в PDF |
| `Processors/DwgExportProcessor.cs` | Экспорт в DWG |
| `Processors/NwcExportProcessor.cs` | Экспорт в NWC |

**Добавить формат:** реализовать `IExportProcessor`, зарегистрировать в `ExportModuleModule.RegisterServices`.

**Документация:** [`ExportModule/ALGORITHM.md`](../ExportModule/ALGORITHM.md) · [`ExportModule/AGENTS.md`](../ExportModule/AGENTS.md)

---

## Bridges (adapter)

> Адаптеры к внешним системам через файл/сетевой контракт. Имеют кнопку на риббоне, но фича — **не** «сделать X в Revit», а «принять задачу от внешней системы и выполнить её». Когда появится второй bridge — вынести в `Bridges/<Name>/`.

### WorkerBridge

**Путь:** `WorkerBridge/`  
**Назначение:** Мост к внешнему BIM Worker-оркестратору (Telegram Bot, CLI orchestrator). Контракт `TaskFile` / `ResultFile` JSON. Полная спецификация — [`BimPluginContract.md`](BimPluginContract.md).

| Файл | Роль |
|------|------|
| `WorkerBridgeModule.cs` | DI-регистрация (статический `RegisterServices`) |
| `Commands/WorkerCommandHandler.cs` | `ICommandHandler` — основной поток выполнения |
| `Core/Contracts.cs` | DTO: `TaskFile`, `ResultFile` |
| `Core/JsonIo.cs` | `TaskFileParser`, `ResultFileWriter` (атомарная запись) |
| `Core/MockBimTaskExecutor.cs` | Dev-mock: задержка 30–300 с, 20% сбоев |

> **Это не feature module.** Хотя `WorkerBridge` зарегистрирован через `WorkerBridgeModule.RegisterServices(...)` и имеет кнопку на риббоне, он **не** реализует Revit-операцию — он реализует **transport-протокол** между AddIn и внешним orchestrator. Подробнее — в [`Architecture.md`](Architecture.md#категории-проектов).

**Документация:** [`WorkerBridge/ALGORITHM.md`](../WorkerBridge/ALGORITHM.md) · [`WorkerBridge/AGENTS.md`](../WorkerBridge/AGENTS.md)

---

## Infrastructure

> Stateless хелперы и примитивы. **Не имеют** собственных dispatched commands и кнопок на риббоне. Используются другими проектами как зависимости.

### CommonUtils

**Путь:** `CommonUtils/`  
**Назначение:** Общая инфраструктура команд, хостинг, файловые утилиты.

| Область | Файлы |
|---------|-------|
| Команды | `Commands/ICommandHandler.cs`, `Commands/DispatchedRevitCommand.cs`, `Commands/CommandContext.cs`, `Commands/CommandBehaviorAttribute.cs`, `Commands/CopyResultToClipboardAttribute.cs` |
| Хостинг | `Hosting/ServiceProviderHost.cs` |
| Файловая система | `FileSystem/PathHelper.cs`, `FileSystem/ExplorerWindowService.cs`, `FileSystem/FileUnlockHelper.cs` |
| Guards | `Guards/ArgumentGuard.cs` |
| Helpers | `Helpers/StringHelper.cs` |

**Документация:** [`CommonUtils/AGENTS.md`](../CommonUtils/AGENTS.md)

### RevitUtils

**Путь:** `RevitUtils/`  
**Назначение:** Хелперы Revit API — геометрия, параметры, листы, семейства, виды, категории. Tier 2 в слоистой архитектуре (см. [CONTRIBUTING.md → Слои зависимостей](../CONTRIBUTING.md#слои-зависимостей-revitutils--nice3pointrevitextensions)).

| Категория | Хелперы |
|-----------|---------|
| Геометрия | `GeometryHelper`, `SolidHelper`, `VectorHelper` |
| Параметры | `ParameterHelper`, `SharedParameterHelper`, `GlobalParameterHelper` |
| Виды и листы | `ViewHelper`, `SheetModelHelper`, `ScheduleHelper` |
| Семейства | `FamilyHelper`, `FamilyLoadOptions`, `ElementTypeHelper` |
| Уровни / группы | `LevelHelper`, `GroupHelper`, `MassHelper`, `MassVisibilityHelper` |
| Связи / системы | `LinkHelper`, `SystemsHelper`, `RevitWorksetHelper` |
| Сбои и диалоги | `WarningSwallower`, `FailureHandlingService`, `RevitDialogHandler` |
| Коллекторы | `CollectorHelper`, `CategoryHelper` |
| Единицы | `UnitManager` |

**Документация:** [`RevitUtils/AGENTS.md`](../RevitUtils/AGENTS.md)
