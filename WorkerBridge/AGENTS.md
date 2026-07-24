# WorkerBridge — AI Agent Guide

> [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md). Contract: [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md).

XML task adapter (`TaskFile`/`ResultFile`). **No Revit API logic here** — executor in host (`TaskExecutor` → `ExportCoordinator`).

## Structure

```
Commands/WorkerCommandHandler.cs     — orchestration (button + headless)
Commands/TestExportCommandHandler.cs — interactive test: format + RVT pickers → temp TaskFile → WorkerCommandHandler
Services/TaskFilePathResolver.cs     — REVITBIMFUSION_TASK_FILE + file picker
Services/TaskFileBuilder.cs          — temp TaskFile XML for TestExportCommandHandler
Services/ErrorFormatter.cs
Core/Contracts.cs, XmlIo.cs, IBimTaskExecutor.cs
Host: RevitBIMFusion/Infrastructure/Worker/TaskExecutor.cs
```

## Flow

**Headless:** `REVITBIMFUSION_TASK_FILE` → `OnStartup` → one-shot `Idling` → `ExternalEvent` → `WorkerEventHandler` → `WorkerCommandHandler.Execute(..., isHeadless: true)`.

**Manual:** ribbon `WorkerCommand` → env var or `OpenFileDialog` → same `Execute`.

**Test Export:** ribbon `TestExportCommand` → format + RVT pickers (`TestExportCommandHandler`) → `TaskFileBuilder.Build` (temp `%TEMP%` TaskFile) → `WorkerCommandHandler.Execute(..., isHeadless: false)` (Revit stays open, document not closed). Тот же боевой путь, без Worker/`ExternalEvent`.

**Core:** parse TaskFile → `CheckFreshResult` → `IBimTaskExecutor` → write ResultFile to `task.ResultFilePath` → headless: delete task file + close Revit.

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
- `CheckFreshResult` — `Enum.TryParse<ExportType>` + `ExportRequest.FromRevitPath` + `IsFreshOutputAvailable`; reuse request downstream

## Pre-commit (Worker changes)

1. `dotnet format --verify-no-changes`
2. Build `Debug.R19`, `Debug.R23`, `Debug.R26`
3. If `Contracts.cs`/`XmlIo.cs` touched — sync XSD schemas
4. If headless handoff touched — update `BimPluginContract.md §Revit Startup Handoff`

## Add Command

`ExportType` + `IExportProcessor` + `DirectoryLocator.ExportFolderNames` + row in [`BimPluginContract.md`](../Docs/BimPluginContract.md). Parse остаётся через `Enum.TryParse` в `CheckFreshResult` (отдельной `_commandMap` нет).

Host wiring: `AppServices.Initialize()` → processor в `ExportCoordinator`, `ResolveHandlerType` → `WorkerCommandHandler`.
