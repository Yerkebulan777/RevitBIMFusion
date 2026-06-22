# WorkerBridge — AI Agent Guide

> Code conventions and priorities: [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md).

Accepts BIM tasks through the JSON contract (`TaskFile`/`ResultFile`).
Full contract: [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md)

> **Dependencies:** `WorkerBridge` depends on `RevitUtils` for `RevitUtils.Commands` (`ICommandHandler`, `CommandContext`) and on `CommonUtils` for `PathHelper`. The Revit API is available transitively through `Nice3point.Revit.Api.RevitAPIUI` (`PrivateAssets="All"`).
>
> **Architecture boundary:** any new business logic that uses the Revit API inside `WorkerBridge` is an **architecture error**. Move it to `RevitBIMFusion/Infrastructure/Worker/` through `IBimTaskExecutor` and call it from host code. The rule is documented in [CONTRIBUTING.md → Dependency Layers](../CONTRIBUTING.md#dependency-layers-revitutils--nice3pointrevitextensions).

## Structure

```
WorkerBridge/
├── Commands/
│   └── WorkerCommandHandler.cs     # ICommandHandler, orchestration only (~100 lines)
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
  ├── BimTaskExecutor.cs            # Production executor → ExportCoordinator
  └── MockBimTaskExecutor.cs        # Mock executor for bridge-scenario debugging
```

The real executor (`BimTaskExecutor`) lives in `RevitBIMFusion/Infrastructure/Worker/` because it depends on `ExportCoordinator` from `ExportModule`, which is not referenced by `WorkerBridge`.
The host selects the executor through `RevitBIMFusion/appsettings.json`:

```json
{
  "WorkerBridge": {
    "ExecutorType": "Production"
  }
}
```

Allowed values are `Production` and `Mock`. `MockBimTaskExecutor` simulates delay and random failures for WorkerBridge debugging without a real export.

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
       ├─ TaskFilePathResolver.Resolve()  → CLI args, or OpenFileDialog
       ├─ TaskFileParser.Parse()          → TaskFile, required-field + ResultFilePath shape validation
       ├─ IBimTaskExecutor.Execute(app)   → execution (BimTaskExecutor opens task.FilePath safely → ExportCoordinator, or Mock)
       ├─ ResultMapper.ToRevitResult()    → (Result, message)
       └─ ResultFileWriter.WriteSafe()    ← MUST use this path
```

## Critical Rules

- **`task.ResultFilePath` is the source of truth.** The add-in must write the result exactly there. Never compute the path independently.
- **Atomic write:** `result.tmp` → rename. `ResultFileWriter` handles this automatically.
- **Worker CLI must not pass `task.FilePath` as a Revit file-open argument.** Pass only the task JSON path; `BimTaskExecutor` opens `task.FilePath` itself with safe `OpenOptions`.
- `File.Move(src, dst, overwrite: true)` is available only on .NET 5+; net48 uses `Delete + Move` behind `#if NET5_0_OR_GREATER`.
- `WorkerCommandHandler` receives `IBimTaskExecutor` through constructor injection; the host creates it through `AppServices.ResolveHandlerType(...)`.
- **`ResultFile.Status` is the `ResultStatus` enum** (`Done`, `Failed`, `Cancelled`), serialized to JSON as `"done"`/`"failed"`/`"cancelled"` through `JsonStringEnumConverter(JsonNamingPolicy.CamelCase)`. Do not compare it to raw strings.
- **`task.FilePath`** is validated in `BimTaskExecutor.Execute`: it must have the `.rvt` extension and exist on disk.
- **Revit file open safety:** any automated WorkerBridge flow that opens `task.FilePath` must use Revit `OpenOptions` with `Audit = true` and detach from central before processing (for workshared models, prefer `DetachAndPreserveWorksets` unless explicitly documented otherwise). Never process the original central/local file in-place.
- **`task.Options`** is a closed contract whitelist: `continueOnError`. Unknown keys are outside the contract. `openFolder`, `addBookmarks`, `paperFormat`, `orientation`, and `dpi` must not appear in TaskFile.

## Host Wiring

```csharp
// AppServices.ResolveHandlerType:
return new WorkerCommandHandler(_executor!, AppLoggerFactory.CreateLogger<WorkerCommandHandler>());

// AppServices.CreateExecutor:
return executorType == "Mock"
    ? new MockBimTaskExecutor(AppLoggerFactory.CreateLogger<MockBimTaskExecutor>())
    : new BimTaskExecutor(_exportCoordinator!, AppLoggerFactory.CreateLogger<BimTaskExecutor>());
```

`IBimTaskExecutor` is selected and owned by the host, **not** by `WorkerBridge`, because executor configuration is the host's responsibility.

## Add a New Command

Extend `BimTaskExecutor.CommandMap` in `RevitBIMFusion/Infrastructure/Worker/`:

```csharp
["IFC"] = ExportType.Ifc,
```

Then add the matching `IExportProcessor` in `ExportModule`.
