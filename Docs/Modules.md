# Modules

Индекс всех проектов решения, сгруппированный по **архитектурным категориям** (Host / Module / Bridge / Infrastructure). Определение категорий — в [`Architecture.md`](Architecture.md#категории-проектов).

> **Структура плоская**: все 5 проектов лежат в корне `.sln`, WorkerBridge вынесен в отдельную Solution Folder «Bridge». По мере роста числа bridges/модулей — вынести в `Bridges/`, `Modules/`, `Infrastructure/`.

---

## Host

### RevitBIMFusion

**Путь:** `RevitBIMFusion/` · **Категория:** Host — точка входа AddIn, DI-корень, риббон, dispatched commands.

Пофайловый состав — [`RevitBIMFusion/AGENTS.md`](../RevitBIMFusion/AGENTS.md).

> **Логирование:** `LoggingExtensions.AddSerilogLogging()` → `~/Documents/RevitBIMFusion/`. Каждый модуль (`ExportModule`, `WorkerBridge`) — отдельный файл `{Module}.log`. Хост, CommonUtils, RevitUtils — в общий `RevitBIMFusion.log`. Serilog, Debug-level, daily rotation.
>
> **WorkerBridge executor:** `RevitBIMFusion/appsettings.json` управляет `WorkerBridge.ExecutorType` (`Production` / `Mock`). Production делегирует в `ExportCoordinator`, Mock имитирует выполнение для отладки bridge-сценариев.

---

## Modules (feature)

### ExportModule

**Путь:** `ExportModule/` · **Назначение:** Экспорт Revit-документов в PDF, DWG, NWC.

Пофайловый состав, поток команды, техдолг — [`ExportModule/AGENTS.md`](../ExportModule/AGENTS.md).  
Детальный алгоритм каждого процессора — [`ExportModule/ALGORITHM.md`](../ExportModule/ALGORITHM.md).

**Добавить формат:** реализовать `IExportProcessor`, зарегистрировать в `ExportModuleModule.RegisterServices`, добавить значение в `ExportType`.

---

## Bridges (adapter)

### WorkerBridge

**Путь:** `WorkerBridge/` · **Назначение:** Принимает BIM-задачи через JSON-контракт (TaskFile/ResultFile). Полная спецификация — [`BimPluginContract.md`](BimPluginContract.md), схемы — [`TaskFile.schema.json`](TaskFile.schema.json) и [`ResultFile.schema.json`](ResultFile.schema.json).

Пофайловый состав, поток, DI — [`WorkerBridge/AGENTS.md`](../WorkerBridge/AGENTS.md).  
Детальный алгоритм, обработка ошибок, технические особенности — [`WorkerBridge/ALGORITHM.md`](../WorkerBridge/ALGORITHM.md).

> **Это не feature module.** Bridge — адаптер к внешней системе, реализует transport-протокол. Подробнее — в [`Architecture.md`](Architecture.md#категории-проектов).

---

## Infrastructure

### CommonUtils

**Путь:** `CommonUtils/` · **Назначение:** Общая инфраструктура команд, хостинг, файловые утилиты.

Пофайловый состав — [`CommonUtils/AGENTS.md`](../CommonUtils/AGENTS.md).

### RevitUtils

**Путь:** `RevitUtils/` · **Назначение:** Хелперы Revit API — Tier 2 архитектуры. См. [CONTRIBUTING.md → Слои зависимостей](../CONTRIBUTING.md#слои-зависимостей-revitutils--nice3pointrevitextensions).

Пофайловый состав по категориям — [`RevitUtils/AGENTS.md`](../RevitUtils/AGENTS.md).
