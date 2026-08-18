# WorkerBridge — AI Agent Guide

> [`STYLEGUIDE.md`](../STYLEGUIDE.md). Contract: [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md).

XML task adapter (`TaskFile`/`ResultFile`). Revit API export logic — в `Services/TaskExecutor` → `ExportCoordinator`.

## Structure

```
Commands/WorkerCommandHandler.cs — orchestration (headless, contract)
Services/TaskExecutor.cs         — open RVT, LinkHelper, ExportCoordinator
Services/TaskFilePathResolver.cs — REVITBIMFUSION_TASK_FILE + file picker
Core/Contracts.cs, XmlIo.cs
```

## Flow

**Headless:** `REVITBIMFUSION_TASK_FILE` → `OnStartup` → one-shot `Idling` → `ExternalEvent` → `WorkerEventHandler` → `WorkerCommandHandler.Execute(..., isHeadless: true)`.

Ribbon-кнопка Worker заменена на интерактивный Export (`RevitBIMFusion`): pulldown «EXPORT» с пунктами PDF/DWG/NWC/IFC/DATA → `ExportCommandHandler` → `ExportCoordinator` напрямую, без TaskFile/ResultFile. WorkerBridge остаётся headless-only.

**Core:** parse TaskFile → `CheckFreshResult` → `TaskExecutor` → write ResultFile to `task.ResultFilePath` → headless: delete task file + close Revit.

**Kill-семантика:** `CloseRevitApplication` — только headless (`isHeadless`, env-var). Ручной запуск (file picker → `isHeadless: false`, ribbon Export) процесс не убивает. Подробно: [`BimPluginContract.md` §Kill-семантика](../Docs/BimPluginContract.md).

Why `ExternalEvent`: Revit blocks `ActiveView` inside `Idling`; PDF activates views per sheet. See [`RevitBIMFusion/AGENTS.md`](../RevitBIMFusion/AGENTS.md).

## Critical Rules

- **No** `Revit.exe /command "WORKER"` — Revit opens `"WORKER"` as file name
- Worker launches `Revit.exe /language RUS` (Russian locale) — see [`BimPluginContract.md` §Revit Startup Handoff](../Docs/BimPluginContract.md)
- Task path **only** via `REVITBIMFUSION_TASK_FILE` (per-process env, not machine-wide)
- Env validation: absolute, `.xml`, exists, `Path.GetFullPath` == input
- `resultFilePath` from TaskFile — never compute locally
- Atomic write: `tmp` → delete + move (all TFM, no `overwrite: true`)
- **No partial success** — incomplete export = `failed`
- `OutputFiles` — single string (file or DWG folder)
- Supported: `PDF`, `DWG`, `NWC`, `IFC`, `DATA` — mirror [`BimPluginContract.md`](../Docs/BimPluginContract.md)
- `DIMENSION` — interactive only, not in Worker
- RVT open: `TaskExecutor` with `Audit=true`, detach; never pass `.rvt` as Revit CLI arg
- `options` — reserved, must be empty
- `CheckFreshResult` — `Enum.TryParse<ExportType>` + `ExportRequest.FromRevitPath` (с `revitUsername` — имя без суффикса `_{пользователь}`) + `IsFreshOutputAvailable`; reuse request downstream (в т.ч. `LogManager.Initialize(request.RevitFileName, …)`)

## Pre-commit (Worker changes)

1. `dotnet format --verify-no-changes`
2. Build `Debug.R19`, `Debug.R23`, `Debug.R26`
3. If `Contracts.cs`/`XmlIo.cs` touched — sync XSD schemas
