# WorkerBridge — Руководство по AI-агенту

> [`STYLEGUIDE.md`](../STYLEGUIDE.md). Контракт: [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md).

XML task adapter (`TaskFile`/`ResultFile`) + диспатч headless-команд. Команда резолвится по `commandText` через `IWorkerCommand`; логика экспорта — в `ExportCoordinator` (`DrawingExportModule`).

## Структура

```
Commands/WorkerCommandHandler.cs — orchestration (headless, contract), резолв IWorkerCommand
Commands/ExportWorkerCommand.cs  — PDF/DWG/NWC/IFC/DATA: fresh-skip + TaskExecutor
Commands/ResaveWorkerCommand.cs  — RESAVE: без fresh-skip
Services/TaskExecutor.cs         — open RVT, LinkHelper, ExportCoordinator
Services/DocumentResaver.cs      — open detached + SaveAs central compact
Services/ResultFileMapper.cs     — ExportResult → ResultFile (Worker и ribbon)
Services/TaskFilePathResolver.cs — REVITBIMFUSION_TASK_FILE + file picker
Core/Contracts.cs, IWorkerCommand.cs, XmlIo.cs
```

## Поток выполнения

**Headless:** `REVITBIMFUSION_TASK_FILE` → `OnStartup` → one-shot `Idling` → `ExternalEvent` → `WorkerEventHandler` → `WorkerCommandHandler.Execute(..., isHeadless: true)`.

Интерактивный экспорт — ribbon pulldown «EXPORT» в `RevitBIMFusion` (`ExportCommandHandler` → `ExportCoordinator` напрямую, без записи TaskFile/ResultFile). Итог пользователю — `ResultFileMapper` (те же поля ResultFile), только для активного файла. WorkerBridge остаётся headless-only для XML.

**Core:** parse TaskFile → резолв `IWorkerCommand` по `commandText` → `Prepare` (имя модели для лога + отложенный запуск) → `Run` → write ResultFile to `task.ResultFilePath` → headless: delete task file → `LogManager.ShutdownAndDiscardIfClean` (delete current per-task log if no ERR/FTL) → close Revit.

Папка лога — `CommandText` найденной команды (для неизвестного кода — `UNSUPPORTED`), не сырой `commandText` из XML: он не валидируется и как сегмент пути увёл бы очистку логов за пределы `Logs`.

**Kill-семантика, Startup Handoff, режимы запуска, коды команд** — эталон в [`BimPluginContract.md`](../Docs/BimPluginContract.md) (§Kill-семантика, §Revit Startup Handoff, §Команды); здесь не дублируется.

Зачем нужен `ExternalEvent`: Revit блокирует смену `ActiveView` внутри `Idling`, а для экспорта листов PDF требуется активация вида каждого листа. См. [`RevitBIMFusion/AGENTS.md`](../RevitBIMFusion/AGENTS.md).

## Критичные правила

Операционные инварианты; поля XML и коды команд — только в контракте.

- **No** `Revit.exe /command "WORKER"` — Revit открывает `"WORKER"` как имя файла
- Worker запускает `Revit.exe /language RUS` (русская локаль) — см. контракт §Revit Startup Handoff
- Путь к задаче передаётся **только** через `REVITBIMFUSION_TASK_FILE` (переменная среды процесса, не всей системы)
- Валидация переменной среды: абсолютный путь, расширение `.xml`, файл существует, `Path.GetFullPath` равен входу
- Worker-режим определяется только наличием переменной среды (`TaskFilePathResolver.TryResolve`); ribbon-команды процесс не закрывают
- Авторазмеры — только интерактивно через ленту, **не** через Worker / TaskFile
- После ResultFile: `LogManager.ShutdownAndDiscardIfClean` — удаляет текущий per-task лог, если в прогоне не было ERR/FTL (решение по уровням лога, не по `ResultStatus`)
- Новая headless-команда: реализовать `IWorkerCommand` и зарегистрировать в `AppServices.Initialize()` — `WorkerCommandHandler` не правится. Команда может жить в отдельном модуле: WorkerBridge её не знает
- `ExportWorkerCommand.Prepare` — `ExportRequest.FromRevitPath` (имя = стем `filePath` без `_{пользователь}`) + `IsFreshOutputAvailable` (PDF/NWC/IFC/DATA — один файл; DWG — все `*.dwg` в `{Base}/02_DWG/{relative}/{RevitFileName}/`); тот же request переиспользуется в `TaskExecutor` и в имени лога (`ModelName`)
- `ResaveWorkerCommand` — без fresh-skip, `outputFiles` = исходный `.rvt`; `SaveAsCentral` только при `document.IsWorkshared`

## Проверки перед коммитом (Worker)

1. `dotnet format --verify-no-changes`
2. Сборка `Debug.R19`, `Debug.R23`, `Debug.R26`
3. При изменении `Contracts.cs` или `XmlIo.cs` — синхронизировать XSD-схемы ([`Docs/TaskFile.schema.xsd`](../Docs/TaskFile.schema.xsd), [`Docs/ResultFile.schema.xsd`](../Docs/ResultFile.schema.xsd))
