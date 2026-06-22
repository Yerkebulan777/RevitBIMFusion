# WorkerBridge — AI Agent Guide

> Code conventions and priorities: [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md).

Accepts BIM tasks through the JSON contract (`TaskFile`/`ResultFile`).
Full contract: [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md). Step-by-step execution trace: [`Docs/CommandExecutionAlgorithm.md`](../Docs/CommandExecutionAlgorithm.md).

> **Dependencies:** `WorkerBridge` depends on `RevitUtils` for `RevitUtils.Commands` (`ICommandHandler`, `CommandContext`) and on `CommonUtils` for `PathHelper`. The Revit API is available transitively through `Nice3point.Revit.Api.RevitAPIUI` (`PrivateAssets="All"`).
>
> **Architecture boundary:** any new business logic that uses the Revit API inside `WorkerBridge` is an **architecture error**. Move it to `RevitBIMFusion/Infrastructure/Worker/` through `IBimTaskExecutor` and call it from host code. The rule is documented in [CONTRIBUTING.md → Dependency Layers](../CONTRIBUTING.md#dependency-layers-revitutils--nice3pointrevitextensions).

## Structure

```
WorkerBridge/
├── Commands/
│   └── WorkerCommandHandler.cs     # ICommandHandler, orchestration only (~75 lines)
├── Services/
│   ├── TaskFilePathResolver.cs     # CLI args + OpenFileDialog fallback, headless-safe
│   ├── ResultMapper.cs             # ResultFile → (Revit Result, UI message)
│   └── WorkerErrorFormatter.cs     # Exception → short user-facing message (category + location)
└── Core/
    ├── Contracts.cs                # TaskFile, ResultFile DTOs
    ├── IBimTaskExecutor.cs         # BIM command executor interface
    └── JsonIo.cs                   # TaskFileParser, ResultFileWriter

Host registers IBimTaskExecutor:
  RevitBIMFusion/Infrastructure/Worker/
  └── BimTaskExecutor.cs            # the only IBimTaskExecutor implementation → ExportCoordinator
```

The real executor (`BimTaskExecutor`) lives in `RevitBIMFusion/Infrastructure/Worker/` because it depends on `ExportCoordinator` from `ExportModule`, which is not referenced by `WorkerBridge`.
`AppServices.CreateExecutor()` always returns `new BimTaskExecutor(...)` — there is no `appsettings.json`, no config switch, and no mock/test executor in the current code. If WorkerBridge-only debugging without a real export is needed again, add an `IBimTaskExecutor` test double and wire the switch back into `AppServices`; do not assume one exists.

## Service Layer

Per `code-structure`: `Commands/` owns orchestration, `Services/` owns reusable mechanics.

| Service | Purpose | Used by |
|---------|---------|---------|
| `TaskFilePathResolver.Resolve()` | Scans Revit CLI args for the task JSON, falls back to `OpenFileDialog` (suppressed in non-interactive hosts). | `WorkerCommandHandler` |
| `ResultMapper.ToRevitResult(ResultFile)` | Pure transformation from `ResultFile` to the `(Result, message)` pair that `IExternalCommand` returns. | `WorkerCommandHandler` |
| `WorkerErrorFormatter.FormatUserError(Exception)` | Classifies the exception type and extracts the first non-framework stack frame into a short, Telegram-friendly message. | `WorkerCommandHandler` |

## Flow

```
WorkerCommand (RevitBIMFusion/Commands/Dispatched/)
  └─ WorkerCommandHandler.Execute(CommandContext, out message)
       ├─ TaskFilePathResolver.Resolve()      → CLI args, or OpenFileDialog; null → Result.Cancelled, no ResultFile
       ├─ TaskFileParser.Parse()              → TaskFile, required-field + ResultFilePath shape validation
       │                                        ⚠ NOT inside the try/finally below — a parse failure throws
       │                                          out of Execute and no ResultFile is written for it (see Critical Rules).
       ├─ try
       │    ├─ IBimTaskExecutor.Execute(app)  → BimTaskExecutor opens task.FilePath safely → ExportCoordinator
       │    ├─ catch → WorkerErrorFormatter.FormatUserError(ex) → ResultFile.Failed(message, ex.ToString())
       │    └─ ResultMapper.ToRevitResult()   → (Result, message)
       └─ finally
            ├─ ResultFileWriter.WriteSafe()   ← MUST use this path
            └─ RevitFileHelper.CloseRevitApplication(...)
```

## Critical Rules

- **`task.ResultFilePath` is the source of truth.** The add-in must write the result exactly there. Never compute the path independently.
- **Atomic write:** `result.tmp` → `File.Delete(resultFilePath)` + `File.Move(tmp, resultFilePath)` (`ResultFileWriter.Write`). Same code path on every target framework — `overwrite: true` `File.Move` is .NET 5+ only, so the implementation deliberately stays with `Delete + Move` everywhere instead of branching on `#if NET5_0_OR_GREATER`.
- **`TaskFileParser.Parse()` runs before the `try/finally` in `WorkerCommandHandler.Execute`.** A parse failure (invalid JSON, missing `commandText`/`filePath`/`resultFilePath`, invalid `resultFilePath` shape) throws out of `Execute` without writing a `ResultFile` — it is not covered by the "always write a result" guarantee. Move the call inside the `try` if that gap needs closing.
- **`ResultFile.OutputFiles` is a single nullable `string`, not an array**, despite the JSON field name. Every layer underneath (`ExportResult.OutputPath`, `BimTaskExecutor.ExecuteExport`) carries exactly one path end-to-end. For DWG (one `.dwg` file per sheet) that one path is the export directory, not a file list — there is currently no way to report individual per-sheet output paths through the contract.
- **Worker CLI must not pass `task.FilePath` as a Revit file-open argument.** Pass only the task JSON path; `BimTaskExecutor` opens `task.FilePath` itself with safe `OpenOptions`.
- `WorkerCommandHandler` receives `IBimTaskExecutor` through constructor injection; the host creates it through `AppServices.ResolveHandlerType(...)`.
- **`ResultFile.Status` is the `ResultStatus` enum** (`Done`, `Failed`, `Cancelled`), serialized to JSON as `"done"`/`"failed"`/`"cancelled"` through `JsonStringEnumConverter(JsonNamingPolicy.CamelCase)`. Do not compare it to raw strings.
- **`task.FilePath`** is validated in `BimTaskExecutor.Execute`: it must have the `.rvt` extension and exist on disk.
- **Revit file open safety:** any automated WorkerBridge flow that opens `task.FilePath` must use Revit `OpenOptions` with `Audit = true` and detach from central before processing (for workshared models, prefer `DetachAndPreserveWorksets` unless explicitly documented otherwise). Never process the original central/local file in-place.
- **`task.Options`** is a closed contract whitelist: `continueOnError`. Unknown keys are outside the contract. `openFolder`, `addBookmarks`, `paperFormat`, `orientation`, and `dpi` must not appear in TaskFile.

## Host Wiring

```csharp
// AppServices.ResolveHandlerType:
return new WorkerCommandHandler(_executor!, AppLoggerFactory.CreateLogger<WorkerCommandHandler>());

// AppServices.CreateExecutor — no config, no switch, one implementation:
private static IBimTaskExecutor CreateExecutor() =>
    new BimTaskExecutor(_exportCoordinator!, AppLoggerFactory.CreateLogger<BimTaskExecutor>());
```

`IBimTaskExecutor` is selected and owned by the host, **not** by `WorkerBridge`, because executor configuration is the host's responsibility.

## Add a New Command

Extend the private `_commandMap` field on `BimTaskExecutor` in `RevitBIMFusion/Infrastructure/Worker/`:

```csharp
["IFC"] = ExportType.Ifc,
```

Then add the matching `IExportProcessor` in `ExportModule`.
