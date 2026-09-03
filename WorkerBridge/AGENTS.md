# WorkerBridge — AI Agent Guide

> [`STYLEGUIDE.md`](../STYLEGUIDE.md). Contract: [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md).

XML task adapter (`TaskFile`/`ResultFile`). Revit API export logic — в `Services/TaskExecutor` → `ExportCoordinator`.

## Structure

```
Commands/WorkerCommandHandler.cs — orchestration (headless, contract)
Services/TaskExecutor.cs         — open RVT, LinkHelper, ExportCoordinator
Services/ResultFileMapper.cs     — ExportResult → ResultFile (Worker и ribbon)
Services/TaskFilePathResolver.cs — REVITBIMFUSION_TASK_FILE + file picker
Core/Contracts.cs, XmlIo.cs
```

## Flow

**Headless:** `REVITBIMFUSION_TASK_FILE` → `OnStartup` → one-shot `Idling` → `ExternalEvent` → `WorkerEventHandler` → `WorkerCommandHandler.Execute(..., isHeadless: true)`.

Интерактивный экспорт — ribbon pulldown «EXPORT» в `RevitBIMFusion` (`ExportCommandHandler` → `ExportCoordinator` напрямую, без записи TaskFile/ResultFile). Итог пользователю — `ResultFileMapper` (те же поля ResultFile), только для активного файла. WorkerBridge остаётся headless-only для XML.

**Core:** parse TaskFile → `CheckFreshResult` → `TaskExecutor` → write ResultFile to `task.ResultFilePath` → headless: delete task file + close Revit.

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
- `CheckFreshResult` — `Enum.TryParse<ExportType>` + `ExportRequest.FromRevitPath` (с `revitUsername` — имя без суффикса `_{пользователь}`) + `IsFreshOutputAvailable`; reuse request downstream (в т.ч. `LogManager.Initialize(request.RevitFileName, …)`)

## Pre-commit (Worker changes)

1. `dotnet format --verify-no-changes`
2. Build `Debug.R19`, `Debug.R23`, `Debug.R26`
3. If `Contracts.cs`/`XmlIo.cs` touched — sync XSD schemas ([`Docs/TaskFile.schema.xsd`](../Docs/TaskFile.schema.xsd), [`Docs/ResultFile.schema.xsd`](../Docs/ResultFile.schema.xsd))
