# WorkerBridge — AI Agent Guide

> [`STYLEGUIDE.md`](../STYLEGUIDE.md). Contract: [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md).

XML task adapter (`TaskFile`/`ResultFile`) + диспатч headless-команд. Команда резолвится по `commandText` через `IWorkerCommand`; логика экспорта — в `ExportCoordinator` (`DrawingExportModule`).

## Structure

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

## Flow

**Headless:** `REVITBIMFUSION_TASK_FILE` → `OnStartup` → one-shot `Idling` → `ExternalEvent` → `WorkerEventHandler` → `WorkerCommandHandler.Execute(..., isHeadless: true)`.

Интерактивный экспорт — ribbon pulldown «EXPORT» в `RevitBIMFusion` (`ExportCommandHandler` → `ExportCoordinator` напрямую, без записи TaskFile/ResultFile). Итог пользователю — `ResultFileMapper` (те же поля ResultFile), только для активного файла. WorkerBridge остаётся headless-only для XML.

**Core:** parse TaskFile → резолв `IWorkerCommand` по `commandText` → `Prepare` (имя модели для лога + отложенный запуск) → `Run` → write ResultFile to `task.ResultFilePath` → headless: delete task file → `LogManager.ShutdownAndDiscardIfClean` (delete current per-task log if no WRN/ERR/FTL) → close Revit.

Папка лога — `CommandText` найденной команды (для неизвестного кода — `UNSUPPORTED`), не сырой `commandText` из XML: он не валидируется и как сегмент пути увёл бы очистку логов за пределы `Logs`.

**Kill-семантика, Startup Handoff, режимы запуска, коды команд** — эталон в [`BimPluginContract.md`](../Docs/BimPluginContract.md) (§Kill-семантика, §Revit Startup Handoff, §Команды); здесь не дублируется.

Why `ExternalEvent`: Revit blocks `ActiveView` inside `Idling`; PDF activates views per sheet. See [`RevitBIMFusion/AGENTS.md`](../RevitBIMFusion/AGENTS.md).

## Critical Rules

Operational invariants; поля XML и коды команд — только в контракте.

- **No** `Revit.exe /command "WORKER"` — Revit opens `"WORKER"` as file name
- Worker launches `Revit.exe /language RUS` (Russian locale) — см. контракт §Revit Startup Handoff
- Task path **only** via `REVITBIMFUSION_TASK_FILE` (per-process env, not machine-wide)
- Env validation: absolute, `.xml`, exists, `Path.GetFullPath` == input
- Worker-режим определяется только наличием env (`TaskFilePathResolver.TryResolve`); ribbon-команды процесс не убивают
- Auto-dimension — interactive only, **not** in Worker / TaskFile
- После ResultFile: `LogManager.ShutdownAndDiscardIfClean` — удаляет текущий per-task лог, если в прогоне не было WRN/ERR/FTL (решение по уровням лога, не по `ResultStatus`)
- Новая headless-команда: реализовать `IWorkerCommand` и зарегистрировать в `AppServices.Initialize()` — `WorkerCommandHandler` не правится. Команда может жить в отдельном модуле: WorkerBridge её не знает
- `ExportWorkerCommand.Prepare` — `ExportRequest.FromRevitPath` (имя = стем `filePath` без `_{пользователь}`) + `IsFreshOutputAvailable`; тот же request переиспользуется в `TaskExecutor` и в имени лога (`ModelName`)
- `ResaveWorkerCommand` — без fresh-skip, `outputFiles` = исходный `.rvt`; `SaveAsCentral` только при `document.IsWorkshared`

## Pre-commit (Worker changes)

1. `dotnet format --verify-no-changes`
2. Build `Debug.R19`, `Debug.R23`, `Debug.R26`
3. If `Contracts.cs`/`XmlIo.cs` touched — sync XSD schemas ([`Docs/TaskFile.schema.xsd`](../Docs/TaskFile.schema.xsd), [`Docs/ResultFile.schema.xsd`](../Docs/ResultFile.schema.xsd))
