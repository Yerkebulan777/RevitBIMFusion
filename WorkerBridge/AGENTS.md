# WorkerBridge — AI Agent Guide

> Code conventions and priorities: [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md).

Accepts BIM tasks through the XML contract (`TaskFile`/`ResultFile`).
Full contract: [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md).

> **Dependencies:** `WorkerBridge` depends on `RevitUtils` for `RevitUtils.Commands` (`IApplicationCommandHandler`, `ExternalCommandData`) and on `CommonUtils` for `PathValidator`/`FileCleaner`. The Revit API is available transitively through `Nice3point.Revit.Api.RevitAPIUI` (`PrivateAssets="All"`).
>
> **Architecture boundary:** any new business logic that uses the Revit API inside `WorkerBridge` is an **architecture error**. Move it to `RevitBIMFusion/Infrastructure/Worker/` through `IBimTaskExecutor` and call it from host code. The rule is documented in [CONTRIBUTING.md → SOLID and Architecture, item 2](../CONTRIBUTING.md#2-solid-and-architecture).

## Structure

```
WorkerBridge/
├── Commands/
│   └── WorkerCommandHandler.cs     # IApplicationCommandHandler; two Execute overloads (button click + headless)
├── Services/
│   ├── TaskFilePathResolver.cs     # REVITBIMFUSION_TASK_FILE env var + OpenFileDialog fallback
│   └── ErrorFormatter.cs           # Exception → short user-facing message (category + location)
└── Core/
    ├── Contracts.cs                # TaskFile, ResultFile DTOs
    ├── IBimTaskExecutor.cs         # BIM command executor interface
    └── XmlIo.cs                    # TaskFileParser, ResultFileWriter

Host registers IBimTaskExecutor:
  RevitBIMFusion/Infrastructure/Worker/
  └── TaskExecutor.cs            # the only IBimTaskExecutor implementation → ExportCoordinator
```

`WorkerBridge` references `ExportModule` for `ExportRequest`/`ExportType` (used by `CheckFreshResult`). `TaskExecutor` still lives in the host — it drives `ExportCoordinator` with an open `UIDocument`, and Revit API usage stays forbidden inside `WorkerBridge`.
`AppServices.Initialize()` constructs `TaskExecutor` directly — there is no `appsettings.json`, config switch, or test executor in production.

## Service Layer

Per `code-structure`: `Commands/` owns orchestration, `Services/` owns reusable mechanics.

| Service | Purpose | Used by |
|---------|---------|---------|
| `TaskFilePathResolver.TryResolveEnvTaskFile(out taskFilePath)` | Reads `REVITBIMFUSION_TASK_FILE`, validates it (non-empty, absolute, `.xml`, `PathValidator.IsValidFilePath`, exists, `Path.GetFullPath` round-trips to the same string). | `Application.OnStartup`, `WorkerEventHandler.Execute`, `TaskFilePathResolver.TryResolve` |
| `TaskFilePathResolver.TryResolve(out taskFilePath, out isHeadless)` | Tries the env var first (`isHeadless = true`); on failure falls back to `OpenFileDialog` (suppressed when `Environment.UserInteractive` is false, `isHeadless = false`). | `WorkerCommandHandler.Execute(ExternalCommandData, ...)` (manual button click) |
| `ErrorFormatter.FormatUserError(Exception)` | Classifies the exception type and extracts the first non-framework stack frame into a short, Telegram-friendly message. | `WorkerCommandHandler` |

## Flow

Two entry points feed the same `WorkerCommandHandler.Execute(UIApplication, string taskFilePath, bool isHeadless, out string message)`:

```
A) Headless (orchestrator-driven)
Application.OnStartup (RevitBIMFusion/Application.cs)
  └─ TaskFilePathResolver.TryResolveEnvTaskFile(out _)   → REVITBIMFUSION_TASK_FILE valid?
       └─ true: ExternalEvent.Create(WorkerEventHandler), subscribes one-shot UIControlledApplication.Idling → RaiseWorkerEvent
            └─ on first Idling: unsubscribes, calls _workerEvent.Raise() — does NOT run the command itself
                 └─ Revit invokes WorkerEventHandler.Execute(UIApplication) in a full API context, outside Idling
                      → re-resolves the env var, resolves WorkerCommandHandler via HandlerRegistry, calls
                        handler.Execute(application, taskFilePath, isHeadless: true, out message) directly
                      — no RevitCommandId/PostCommand indirection
                      — if resolution/execution throws before Execute completes: log + RevitFileHelper.CloseRevitApplication

  Why the extra hop: see RevitBIMFusion/AGENTS.md § Startup Flow ("Why the headless handoff goes
  through ExternalEvent").

B) Manual (ribbon button click)
WorkerCommand (RevitBIMFusion/Commands/Dispatched/)
  └─ RevitApplicationCommand<WorkerCommandHandler>   ← no CommandContext.Create(); works without open project
       └─ WorkerCommandHandler.Execute(ExternalCommandData, out message)
            └─ TaskFilePathResolver.TryResolve()   → env var first, else OpenFileDialog (interactive only)
                 └─ delegates to Execute(commandData.Application, taskFilePath, isHeadless, out message)

Shared core — WorkerCommandHandler.Execute(UIApplication, taskFilePath, isHeadless, out message):
  ├─ try
  │    ├─ TaskFileParser.Parse()         → TaskFile, required-field + ResultFilePath shape validation
  │    ├─ CheckFreshResult()             → skip export if output is newer than source and ≤30 days old; also hands the export request downstream for reuse
  │    ├─ IBimTaskExecutor.Execute(app)  → TaskExecutor opens task.FilePath safely → ExportCoordinator, reusing that request instead of rebuilding it
  │    └─ catch → ErrorFormatter.FormatUserError(ex) → ResultFile.Failed(message, ex.ToString())
  ├─ if resultFilePath known: ResultFileWriter.WriteSafe()   ← MUST use this path; never derives a path on its own
  │    └─ if isHeadless: TryDeleteTaskFile(taskFilePath)
  └─ if isHeadless: RevitFileHelper.CloseRevitApplication(app)   ← manual button click keeps Revit open
```

## Critical Rules

- **`CheckFreshResult` stays a thin call into `ExportRequest`** (`FromRevitPath` + `IsFreshOutputAvailable`). No local path/extension duplication, no dedicated try/catch, no wrapper method. Do not restore the old pre-`7ab198f` shape.
- **`CheckFreshResult` also returns the export request it built for the freshness check**, so the actual export downstream reuses it instead of rebuilding one from the same file path a second time.
- **Revit does not support triggering an `IExternalCommand` via CLI arguments.** `Revit.exe /command "WORKER" "task.xml"` is a contract violation — Revit treats `"WORKER"` as a file name to open, not a command dispatcher. The orchestrator launches `Revit.exe` with no contractual CLI arguments at all.
- **TaskFile path travels through the `REVITBIMFUSION_TASK_FILE` environment variable**, exposed as `TaskFilePathResolver.TaskFileEnvVar` — the single source of truth. It is set per `ProcessStartInfo`, so parallel headless Revit processes never share a task file. A machine/user-level env var is forbidden by the contract — see `BimPluginContract.md §Revit Startup Handoff`.
- **`TaskFilePathResolver.TryResolveEnvTaskFile` validates the env var value**: non-empty, absolute (`Path.IsPathRooted`), ends in `.xml`, passes `PathValidator.IsValidFilePath`, exists on disk, and `Path.GetFullPath(candidate)` must equal `candidate` exactly (rejects relative-looking or non-canonical paths even if `IsPathRooted` passed). Any failure falls through to `OpenFileDialog` (interactive only) or leaves the add-in idle (headless, no auto-run, no `ResultFile`).
- **`Application.OnStartup` drives the headless auto-run, not Revit's command dispatch.** If `TaskFilePathResolver.TryResolveEnvTaskFile` succeeds at startup, the host creates an `ExternalEvent` and subscribes a one-shot `UIControlledApplication.Idling` handler. On first fire the `Idling` handler only unsubscribes itself and raises the `ExternalEvent` — it does not call `WorkerCommandHandler.Execute` itself (see § Flow above for why). Revit then invokes the event's `IExternalEventHandler.Execute(UIApplication)` (`WorkerEventHandler`, a `file`-scoped class at the bottom of `Application.cs`), which resolves `WorkerCommandHandler` via `HandlerRegistry.Resolve<WorkerCommandHandler>()` and calls `Execute(UIApplication, taskFilePath, isHeadless: true, out message)` directly — it does **not** go through `RevitCommandId`/`PostCommand` or `WorkerCommand`'s `IExternalCommand.Execute`. See `RevitBIMFusion/Application.cs`.
- **`task.ResultFilePath` is the source of truth.** The add-in must write the result exactly there. Never compute the path independently — `Path.GetTempPath()`, `Directory.GetCurrentDirectory()`, and `result_error.xml`-in-cwd fallbacks are forbidden by the contract. `ResultFileWriter.WriteSafe` never invents a fallback path: on write failure it logs the exception and returns `false`.
- **Atomic write:** `result.tmp` → `File.Delete(resultFilePath)` + `File.Move(tmp, resultFilePath)` (`ResultFileWriter.Write`). Same code path on every target framework — `overwrite: true` `File.Move` is .NET 5+ only, so the implementation deliberately stays with `Delete + Move` everywhere instead of branching on `#if NET5_0_OR_GREATER`.
- **Add-in never deletes the task file except in headless mode after a written `ResultFile`.** `TryDeleteTaskFile` runs only when `isHeadless` is true and only after `ResultFileWriter.WriteSafe` succeeds; failure to delete is logged as a warning and does not affect the already-written `ResultFile`. In manual/button-click mode the task file is left for analysis.
- **`isHeadless` is a parameter, not a live environment check.** It is decided once — by the caller (`WorkerEventHandler.Execute` passes `true`; `WorkerCommandHandler.Execute(ExternalCommandData, ...)` passes whatever `TaskFilePathResolver.TryResolve` returned) — and threaded through `Execute(UIApplication, ...)` to gate both `TryDeleteTaskFile` and `RevitFileHelper.CloseRevitApplication`. Do not re-derive it from the environment inside `Execute`.
- **`ResultFile.OutputFiles` is a single nullable `string`, not an array**, despite the plural field name. Every layer underneath (`ExportResult.OutputPath`, `TaskExecutor.ExecuteExport`) carries exactly one path end-to-end. For DWG (one `.dwg` file per sheet) that one path is the export directory, not a file list — there is currently no way to report individual per-sheet output paths through the contract.
- **`WorkerCommandHandler.CheckFreshResult` recognizes only `PDF`, `DWG`, `NWC`, `DATA`, `IFC` (parsed as `ExportType`)** — see `BimPluginContract.md`'s "Supported commands" table for the authoritative list. Any addition/removal here must be mirrored in that table in the same commit. `DIMENSION` (auto-dimensioning) is interactive-only — invoked from the ribbon via `AutoDimensionCommandHandler`, never through the Worker/TaskFile pipeline.
- **Worker orchestrator must not pass `task.FilePath` as a Revit file-open argument.** It only ever travels inside the TaskFile XML; `TaskExecutor` opens `task.FilePath` itself with safe `OpenOptions`.
- `WorkerCommandHandler` receives `IBimTaskExecutor` through constructor injection; the host creates it through `AppServices.ResolveHandlerType(...)`.
- **`ResultFile.Status` is the `ResultStatus` enum** (`Done`, `Failed`, `Cancelled`), serialized to XML as `done`/`failed`/`cancelled`. Do not compare it to raw strings.
- **The result contract has no partial-success state.** `Done` means the requested command completed in full; every incomplete export is `Failed`, without a partial flag.
- **`task.FilePath`** is validated in `TaskExecutor.Execute`: it must have the `.rvt` extension and exist on disk.
- **Revit file open safety:** any automated WorkerBridge flow that opens `task.FilePath` must use Revit `OpenOptions` with `Audit = true` and detach from central before processing (for workshared models, prefer `DetachAndPreserveWorksets` unless explicitly documented otherwise). Never process the original central/local file in-place.
- **`task.Options`** is reserved for future command parameters and must currently be empty.

## Self-Check Protocol (Worker pre-commit gate)

Any change touching `WorkerBridge/` MUST pass these checks **before** the change is declared done. Each step is a one-line command; treat any failure as a blocking defect.

1. `dotnet format --verify-no-changes` from the solution root — no formatting drift.
2. `dotnet build "RevitBIMFusion.sln" -c "Debug.R19"` — must produce 0 errors and 0 new warnings in `WorkerBridge/`.
3. `dotnet build "RevitBIMFusion.sln" -c "Debug.R23"` — same.
4. `dotnet build "RevitBIMFusion.sln" -c "Debug.R26"` — same.
5. If `Core/Contracts.cs` or `Core/XmlIo.cs` was touched, re-verify `Docs/TaskFile.schema.xsd` and `Docs/ResultFile.schema.xsd` match the C# DTOs field-by-field. XML Schema is the contract; the C# is one implementation of it.
6. If the headless handoff changed (anything in `Services/TaskFilePathResolver.cs`, `Commands/WorkerCommandHandler.cs`, or `RevitBIMFusion/Application.cs`), update `Docs/BimPluginContract.md §Revit Startup Handoff` in the same commit. The orchestrator (`…\TelegramBot\`) reads the contract doc, not the C# code.
7. **Cross-repo action item (cannot be done from this repo):** `TelegramBot.Worker` must launch `Revit.exe` with no CLI contract arguments and set `REVITBIMFUSION_TASK_FILE` in the child process environment instead. If the orchestrator still passes `/command "WORKER" "task.xml"`, Revit opens (or fails to open) a file literally named `WORKER` — the add-in never sees a task and no `ResultFile` is written. Both sides (`TelegramBot.Worker/appsettings.json` process-launch config and this add-in) must ship in the **same release**; a mismatch produces silent no-ops with no diagnostic beyond a missing `ResultFile`.
8. No new `File.Move(..., overwrite: true)`, no new `Path.Exists` (use `File.Exists`/`Directory.Exists`), no new `init`-only properties without verifying PolySharp coverage. These are the §7 cross-target hazards.
9. **Smoke test** before merge: from a Windows shell with `Debug.R26` deployed, set `REVITBIMFUSION_TASK_FILE` to the absolute path of a hand-written valid `task.xml`, launch `Revit.exe` with no arguments, and confirm `result.xml` is written by the add-in within seconds with `<status>done</status>` and that Revit closes itself afterward. If the smoke test is not feasible in the dev environment, document the skipped step explicitly in the PR description.

If any step is skipped, the PR must say so. Silent skips are the root cause of the silent-no-result failure mode this module keeps hitting.

## Host Wiring

```csharp
// AppServices.ResolveHandlerType:
return new WorkerCommandHandler(_executor!, LoggerFactory.CreateLogger<WorkerCommandHandler>());

// AppServices.Initialize — no config switch, one implementation:
_executor = new TaskExecutor(exportCoordinator, LoggerFactory.CreateLogger<TaskExecutor>());
```

`IBimTaskExecutor` is selected and owned by the host, **not** by `WorkerBridge`, because executor configuration is the host's responsibility.

## Add a New Command

Extend the private `_commandMap` field on `TaskExecutor` in `RevitBIMFusion/Infrastructure/Worker/`:

```csharp
["IFC"] = ExportType.Ifc,
```

Then add the matching `IExportProcessor` in `ExportModule`.
