# Modules

Индекс всех модулей RevitBIMFusion.

---

## RevitBIMFusion (хост)

**Путь:** `RevitBIMFusion/`  
**Назначение:** Точка входа add-in, DI-контейнер, лента Revit, диспетчеры команд.

| Файл | Роль |
|------|------|
| `Application.cs` | `ExternalApplication`, старт DI и ribbon |
| `Infrastructure/Hosting/ServiceCollectionBuilder.cs` | Сборка `IServiceProvider`, регистрация всех модулей |
| `Infrastructure/Ui/RibbonPanelBuilder.cs` | Создание кнопок и панелей ленты |
| `Infrastructure/Availability/` | 10 контроллеров доступности команд |
| `Commands/Dispatched/` | `DispatchedRevitCommand<THandler>` обёртки |

**Документация:** [`RevitBIMFusion/ALGORITHM.md`](../RevitBIMFusion/ALGORITHM.md) · [`RevitBIMFusion/AGENTS.md`](../RevitBIMFusion/AGENTS.md)

---

## ExportModule

**Путь:** `ExportModule/`  
**Назначение:** Экспорт документов Revit в PDF, DWG, NWC.

| Файл | Роль |
|------|------|
| `ExportModuleModule.cs` | DI-регистрация модуля |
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

## WorkerBridge

**Путь:** `WorkerBridge/`  
**Назначение:** Мост к внешнему BIM Worker-оркестратору. Контракт `TaskFile` / `ResultFile` JSON.

| Файл | Роль |
|------|------|
| `WorkerBridgeModule.cs` | DI-регистрация модуля |
| `Commands/WorkerCommandHandler.cs` | `ICommandHandler` — основной поток выполнения |
| `Core/Contracts.cs` | DTO: `TaskFile`, `ResultFile` |
| `Core/JsonIo.cs` | `TaskFileParser`, `ResultFileWriter` (атомарная запись) |
| `Core/MockBimTaskExecutor.cs` | Dev-mock: задержка 30–300 с, 20% сбоев |

**Контракт:** [`Docs/BimPluginContract.md`](BimPluginContract.md)

**Документация:** [`WorkerBridge/ALGORITHM.md`](../WorkerBridge/ALGORITHM.md) · [`WorkerBridge/AGENTS.md`](../WorkerBridge/AGENTS.md)

---

## CommonUtils

**Путь:** `CommonUtils/`  
**Назначение:** Общая инфраструктура команд, хостинг, файловые утилиты.

| Область | Файлы |
|---------|-------|
| Команды | `Commands/ICommandHandler.cs`, `Commands/DispatchedRevitCommand.cs`, `Commands/CommandContext.cs`, `Commands/CommandBehaviorAttribute.cs`, `Commands/CopyResultToClipboardAttribute.cs` |
| Хостинг | `Hosting/ServiceProviderHost.cs` |
| Файловая система | `FileSystem/PathHelper.cs`, `FileSystem/ExplorerWindowService.cs`, `FileSystem/FileUnlockHelper.cs` |
| Прочее | `Guards/ArgumentGuard.cs`, `Helpers/StringHelper.cs`, `ProcessTasks.cs`, `RegistryHelper.cs` |

**Документация:** [`CommonUtils/AGENTS.md`](../CommonUtils/AGENTS.md)

---

## RevitUtils

**Путь:** `RevitUtils/`  
**Назначение:** Хелперы Revit API — геометрия, параметры, листы, семейства, виды, категории.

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
