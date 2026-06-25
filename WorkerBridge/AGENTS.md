# WorkerBridge вЂ” AI Agent Guide

> Code conventions and priorities: [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md).

Accepts BIM tasks through the XML contract (`TaskFile`/`ResultFile`).
Full contract: [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md). Step-by-step execution trace: [`Docs/CommandExecutionAlgorithm.md`](../Docs/CommandExecutionAlgorithm.md).

> **Dependencies:** `WorkerBridge` depends on `RevitUtils` for `RevitUtils.Commands` (`IApplicationCommandHandler`, `ExternalCommandData`) and on `CommonUtils` for `PathHelper`. The Revit API is available transitively through `Nice3point.Revit.Api.RevitAPIUI` (`PrivateAssets="All"`).
>
> **Architecture boundary:** any new business logic that uses the Revit API inside `WorkerBridge` is an **architecture error**. Move it to `RevitBIMFusion/Infrastructure/Worker/` through `IBimTaskExecutor` and call it from host code. The rule is documented in [CONTRIBUTING.md в†’ Dependency Layers](../CONTRIBUTING.md#dependency-layers-revitutils--nice3pointrevitextensions).

## Structure

```
WorkerBridge/
в”њв”Ђв”Ђ Commands/
в”‚   в””в”Ђв”Ђ WorkerCommandHandler.cs     # IApplicationCommandHandler, orchestration only (~75 lines)
в”њв”Ђв”Ђ Services/
в”‚   в”њв”Ђв”Ђ TaskFilePathResolver.cs     # CLI args + OpenFileDialog fallback; IsHeadlessLaunch()
в”‚   в”њв”Ђв”Ђ ResultMapper.cs             # ResultFile в†’ (Revit Result, UI message)
в”‚   в””в”Ђв”Ђ WorkerErrorFormatter.cs     # Exception в†’ short user-facing message (category + location)
в””в”Ђв”Ђ Core/
    в”њв”Ђв”Ђ Contracts.cs                # TaskFile, ResultFile DTOs
    в”њв”Ђв”Ђ IBimTaskExecutor.cs         # BIM command executor interface
    в””в”Ђв”Ђ XmlIo.cs                    # TaskFileParser, ResultFileWriter

Host registers IBimTaskExecutor:
  RevitBIMFusion/Infrastructure/Worker/
  в””в”Ђв”Ђ TaskExecutor.cs            # the only IBimTaskExecutor implementation в†’ ExportCoordinator
```

The real executor (`TaskExecutor`) lives in `RevitBIMFusion/Infrastructure/Worker/` because it depends on `ExportCoordinator` from `ExportModule`, which is not referenced by `WorkerBridge`.
`AppServices.CreateExecutor()` always returns `new TaskExecutor(...)` вЂ” there is no `appsettings.json`, no config switch, and no mock/test executor in the current code. If WorkerBridge-only debugging without a real export is needed again, add an `IBimTaskExecutor` test double and wire the switch back into `AppServices`; do not assume one exists.

## Service Layer

Per `code-structure`: `Commands/` owns orchestration, `Services/` owns reusable mechanics.

| Service | Purpose | Used by |
|---------|---------|---------|
| `TaskFilePathResolver.TryResolve()` | Scans Revit CLI args for the task XML, falls back to `OpenFileDialog` (suppressed in non-interactive hosts). | `WorkerCommandHandler` |
| `TaskFilePathResolver.IsHeadlessLaunch()` | Returns `true` when Revit was launched by the orchestrator via CLI (`args[2] == "WORKER"`). Used to decide whether to close Revit after export. | `WorkerCommandHandler` |
| `ResultMapper.ToRevitResult(ResultFile)` | Pure transformation from `ResultFile` to the `(Result, message)` pair that `IExternalCommand` returns. | `WorkerCommandHandler` |
| `WorkerErrorFormatter.FormatUserError(Exception)` | Classifies the exception type and extracts the first non-framework stack frame into a short, Telegram-friendly message. | `WorkerCommandHandler` |

## Flow

```
WorkerCommand (RevitBIMFusion/Commands/Dispatched/)
  в””в”Ђ RevitApplicationCommand<WorkerCommandHandler>   в†ђ no CommandContext.Create(); works without open project
       в””в”Ђ WorkerCommandHandler.Execute(ExternalCommandData, out message)
            в”њв”Ђ TaskFilePathResolver.TryResolve()   в†’ strict positional check (args[1]=/command, args[2]=WORKER, args[3]=task.xml);
            в”‚                                        null в†’ OpenFileDialog fallback (interactive only) в†’ Result.Cancelled, no ResultFile
            в”њв”Ђ try
            в”‚    в”њв”Ђ TaskFileParser.Parse()         в†’ TaskFile, required-field + ResultFilePath shape validation
            в”‚    в”‚                                    (parse failures caught by inner try; returns Result.Cancelled, no ResultFile)
            в”‚    в”њв”Ђ IBimTaskExecutor.Execute(app)  в†’ TaskExecutor opens task.FilePath safely в†’ ExportCoordinator
            в”‚    в”њв”Ђ catch в†’ WorkerErrorFormatter.FormatUserError(ex) в†’ ResultFile.Failed(message, ex.ToString())
            в”‚    в””в”Ђ ResultMapper.ToRevitResult()   в†’ (Result, message)
            в””в”Ђ finally
                 в”њв”Ђ ResultFileWriter.WriteSafe()   в†ђ MUST use this path; never derives a path on its own
                 в””в”Ђ if TaskFilePathResolver.IsHeadlessLaunch():
                      RevitFileHelper.CloseRevitApplication(app)   в†ђ interactive button click keeps Revit open
```

## Critical Rules

- **`args[2]` is a fixed dispatcher (`"WORKER"`), not a command selector.** It exists only to satisfy Revit API's external-command selection. The real command lives in `TaskFile.commandText` (consumed by `TaskExecutor._commandMap`); `args[2]` is **never** read for command dispatch. The dispatcher literal is exposed as `TaskFilePathResolver.DispatcherLiteral` and is the single source of truth вЂ” see `BimPluginContract.md В§CLI Arguments` for the cross-repo sync contract. If the orchestrator passes any other value at `args[2]`, the add-in falls back to `OpenFileDialog` (debug) or returns `Result.Cancelled` (headless production); the orchestrator learns about the mismatch from the missing `ResultFile`, not from add-in self-recovery.
- **Argv layout is strictly positional, 4 slots, no extra flags.** The add-in does not scan beyond `args[3]` and does not tolerate extra flags between the dispatcher and `taskFilePath`. Inserting `/language`, `/nosplash`, or any other flag is a contract violation.
- **`task.ResultFilePath` is the source of truth.** The add-in must write the result exactly there. Never compute the path independently вЂ” `Path.GetTempPath()`, `Directory.GetCurrentDirectory()`, and `result_error.xml`-in-cwd fallbacks are forbidden by the contract. `ResultFileWriter.WriteSafe` falls back to `{resultFilePath}.error.xml` next to the primary path on write failure; it never invents a new directory.
- **Atomic write:** `result.tmp` в†’ `File.Delete(resultFilePath)` + `File.Move(tmp, resultFilePath)` (`ResultFileWriter.Write`). Same code path on every target framework вЂ” `overwrite: true` `File.Move` is .NET 5+ only, so the implementation deliberately stays with `Delete + Move` everywhere instead of branching on `#if NET5_0_OR_GREATER`.
- **Add-in never deletes the task file.** `task.xml` lifecycle (create, read, delete) belongs to the orchestrator (see `BimPluginContract.md В§TaskFile Location в†’ Rules`). The previous `PathHelper.CleanupFiles([taskFilePath])` call in `WorkerCommandHandler` was removed because it raced with orchestrator-side reads on retry.
- **`TaskFileParser.Parse()` is inside the `try/finally` of `WorkerCommandHandler.Execute`.** A parse failure is caught at the boundary; the add-in returns `Result.Cancelled`. Because no valid `resultFilePath` is known at that point, no `ResultFile` is written вЂ” the orchestrator treats this as a parse-time failure on its side. This is the smallest gap the contract allows without moving the result-destination decision out of the orchestrator's hands.
- **`ResultFile.OutputFiles` is a single nullable `string`, not an array**, despite the plural field name. Every layer underneath (`ExportResult.OutputPath`, `TaskExecutor.ExecuteExport`) carries exactly one path end-to-end. For DWG (one `.dwg` file per sheet) that one path is the export directory, not a file list вЂ” there is currently no way to report individual per-sheet output paths through the contract.
- **Worker CLI must not pass `task.FilePath` as a Revit file-open argument.** Pass only the task XML path; `TaskExecutor` opens `task.FilePath` itself with safe `OpenOptions`.
- `WorkerCommandHandler` receives `IBimTaskExecutor` through constructor injection; the host creates it through `AppServices.ResolveHandlerType(...)`.
- **`ResultFile.Status` is the `ResultStatus` enum** (`Done`, `Failed`, `Cancelled`), serialized to XML as `done`/`failed`/`cancelled`. Do not compare it to raw strings.
- **`task.FilePath`** is validated in `TaskExecutor.Execute`: it must have the `.rvt` extension and exist on disk.
- **Revit file open safety:** any automated WorkerBridge flow that opens `task.FilePath` must use Revit `OpenOptions` with `Audit = true` and detach from central before processing (for workshared models, prefer `DetachAndPreserveWorksets` unless explicitly documented otherwise). Never process the original central/local file in-place.
- **`task.Options`** is a closed contract whitelist: `continueOnError`. Unknown keys are outside the contract. `openFolder`, `addBookmarks`, `paperFormat`, `orientation`, and `dpi` must not appear in TaskFile.

## Self-Check Protocol (Worker pre-commit gate)

Any change touching `WorkerBridge/` MUST pass these checks **before** the change is declared done. Each step is a one-line command; treat any failure as a blocking defect.

1. `dotnet format --verify-no-changes` from the solution root вЂ” no formatting drift.
2. `dotnet build "RevitBIMFusion.sln" -c "Debug.R19"` вЂ” must produce 0 errors and 0 new warnings in `WorkerBridge/`.
3. `dotnet build "RevitBIMFusion.sln" -c "Debug.R23"` вЂ” same.
4. `dotnet build "RevitBIMFusion.sln" -c "Debug.R26"` вЂ” same.
5. If `Core/Contracts.cs` or `Core/XmlIo.cs` was touched, re-verify `Docs/TaskFile.schema.xsd` and `Docs/ResultFile.schema.xsd` match the C# DTOs field-by-field. XML Schema is the contract; the C# is one implementation of it.
6. If CLI behaviour changed (anything in `Services/TaskFilePathResolver.cs` or `Commands/WorkerCommandHandler.cs`), update `Docs/BimPluginContract.md В§CLI Arguments` and `В§TaskFilePathResolver.TryResolve Flow` in the same commit. The orchestrator (`вЂ¦\TelegramBot\`) reads the contract doc, not the C# code.
7. **Cross-repo action item (cannot be done from this repo):** `TelegramBot.Worker/appsettings.json в†’ Worker:Commands.*.ArgumentsTemplate` must be updated to use the dispatcher literal `WORKER` (case-insensitive) at `args[2]`. The orchestrator previously passed the real command text (e.g. `PDF`) at `args[2]`, which was a contract violation masked by the old permissive resolver. After this commit the add-in rejects any value other than `WORKER` вЂ” production runs that still pass `PDF`/`DWG`/`NWC` at `args[2]` will return `Result.Cancelled` with no `ResultFile`. The orchestrator's `ArgumentsTemplate` must be changed in the **same release** as this add-in update, otherwise all headless runs will appear as silent no-ops. The dispatcher literal is a single constant вЂ” `WorkerBridge.Services.TaskFilePathResolver.DispatcherLiteral` вЂ” and the orchestrator must match it byte-for-byte.
8. No new `File.Move(..., overwrite: true)`, no new `Path.Exists` (use `File.Exists`/`Directory.Exists`), no new `init`-only properties without verifying PolySharp coverage. These are the В§7 cross-target hazards.
9. **Smoke test** before merge: from a Windows shell with `Debug.R26` deployed, run
   `Revit.exe /command "WORKER" "<absolute-path-to-task.xml>"`
   with a hand-written valid `task.xml` in `TaskDirectory`, and confirm `result.xml` is written by the add-in within seconds with `<status>done</status>`. **Important:** the dispatcher literal is `"WORKER"`, not the real command text вЂ” using `"PDF"` will exercise the fallback path and will not represent a real production run. If the smoke test is not feasible in the dev environment, document the skipped step explicitly in the PR description.

If any step is skipped, the PR must say so. Silent skips are the root cause of the silent-no-result failure mode this module keeps hitting.

## Host Wiring

```csharp
// AppServices.ResolveHandlerType:
return new WorkerCommandHandler(_executor!, AppLoggerFactory.CreateLogger<WorkerCommandHandler>());

// AppServices.CreateExecutor вЂ” no config, no switch, one implementation:
private static IBimTaskExecutor CreateExecutor() =>
    new TaskExecutor(_exportCoordinator!, AppLoggerFactory.CreateLogger<TaskExecutor>());
```

`IBimTaskExecutor` is selected and owned by the host, **not** by `WorkerBridge`, because executor configuration is the host's responsibility.

## Add a New Command

Extend the private `_commandMap` field on `TaskExecutor` in `RevitBIMFusion/Infrastructure/Worker/`:

```csharp
["IFC"] = ExportType.Ifc,
```

Then add the matching `IExportProcessor` in `ExportModule`.
