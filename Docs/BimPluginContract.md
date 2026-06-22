# BIM Plugin Contract

JSON contract specification for the **Revit AddIn** (RevitBIMFusion).

## Overview

The add-in reads `TaskFile`, executes the command, and atomically writes `ResultFile` to `task.resultFilePath`.

> **Critical:** the add-in must use `resultFilePath` from the task file. It must not derive its own result path.

---

## TaskFile

**File name:** `task_{commandId}_{attemptToken}.json`

```json
{
  "commandId": 42,
  "commandText": "PDF",
  "filePath": "C:/Projects/building.rvt",
  "resultFilePath": "C:/Tasks/result_42_abc123.json",
  "options": {}
}
```

| Field | Type | Required | Description |
|-------|------|:--------:|-------------|
| `commandId` | `int` | yes | Unique command id |
| `commandText` | `string` | yes | Command type: `PDF`, `DWG`, `NWC`; see supported commands below |
| `filePath` | `string` | yes | Absolute path to the `.rvt` file. The add-in validates `.rvt` extension and file existence. Revit files opened by automated worker flows must always be opened with audit enabled and detached from central before processing. |
| `resultFilePath` | `string` | yes | Absolute path where the add-in **must** write `ResultFile` |
| `options` | `JsonElement?` | no | Closed JSON object for supported command parameters. Supported keys are listed below. Unknown keys are outside the contract. |

### Revit File Open Safety

Any automated flow that opens `task.filePath` must use Revit `OpenOptions` with `Audit = true` and detach the model from central before export or other processing. For workshared models, use a detach option such as `DetachAndPreserveWorksets` unless a documented command requires a different detached state.

This rule protects the source `.rvt` from accidental central/local modification during headless worker execution. Do not open the task file directly in-place from WorkerBridge automation.

### Supported `options`

`TaskFile.options` is a closed whitelist. Names are compared case-insensitively by the add-in.

| Key | Type | Default | Commands | Description |
|-----|------|---------|----------|-------------|
| `continueOnError` | `bool` | `false` | PDF, DWG | If `true`, sheet export continues after an error. Inside the add-in this maps to `StopOnFirstError = false`. |

Unknown keys are outside the TaskFile contract and must not be written by Worker/server code. WorkerBridge never opens Explorer after export, and `openFolder` must not appear in TaskFile.

PDF export behavior is owned by the add-in code, not TaskFile options:

- bookmarks are always enabled by the current PDF merge path;
- paper format and orientation are auto-detected from sheet sizes;
- DPI/print quality comes from Revit and the selected virtual printer.

---

## ResultFile

The add-in writes this file to `task.resultFilePath`.

```json
{
  "status": "done",
  "outputFiles": ["C:/Export/Sheet-A1.pdf"]
}
```

```json
{
  "status": "failed",
  "errorMessage": "Document is not saved",
  "outputFiles": []
}
```

```json
{
  "status": "failed",
  "errorMessage": "AddIn failed: Object reference not set to an instance of an object.",
  "errorDetails": "System.NullReferenceException: ...\n   at WorkerBridge.Commands.WorkerCommandHandler.Execute ...",
  "outputFiles": []
}
```

| Field | Type | Description |
|-------|------|-------------|
| `status` | `ResultStatus` enum | `"done"`, `"failed"`, or `"cancelled"`. Serialized as a camelCase JSON string through `JsonStringEnumConverter`. |
| `errorMessage` | `string?` | Short, human-readable error for the user. Format: `<Category> in <Location>: <reason>`. `null` when `done`. The category is a Russian phrase mapped from the exception type (e.g. `Сбой настройки` for `InvalidOperationException`, `Нет доступа` for `UnauthorizedAccessException`). The location is the first non-system frame from the stack trace. |
| `errorDetails` | `string?` | Full stack trace / diagnostics from `Exception.ToString()`. `null` when `done` and for expected failures. Filled for every unexpected exception that propagates from the export pipeline. |
| `outputFiles` | `string[]` | Created file paths. May be empty. |

### Error Reporting Convention

`errorMessage` is what the Telegram bot shows to the user. It is short enough for a chat message and points at **what went wrong** + **where in the code** it happened. The bot should not need to parse it; it should display it as-is.

`errorDetails` is what the user (or support) can copy and paste for debugging. It contains the full stack trace and is preserved verbatim. The bot may surface it under a "show details" affordance or include it in a developer log channel.

Setup errors (printer configuration, registry access, WinSpool, file logger init) propagate as exceptions to the boundary catch in `WorkerCommandHandler.Execute`, which fills both fields. This guarantees that the user always sees a structured failure with a location — never a silent drop, never a timeout.

---

## CLI Arguments

Revit.exe is launched with command arguments that identify the Revit external command and the task JSON:

```text
/path/to/Revit.exe /command "{CommandText}" "{TaskFilePath}"
```

| Position | Argument | Example | Required |
|:--------:|----------|---------|:--------:|
| 0 | Revit executable | `Revit.exe` or full path | yes |
| 1 | `/command` | Revit API command key | yes |
| 2 | `commandText` | `"PDF"` | yes |
| 3 | `taskFilePath` | `"C:\\Temp\\task_42_abc123.json"` | yes |

> **Important:** pass arguments to Revit.exe in quotes (`"..."`) so paths with spaces are handled correctly.
>
> **Do not pass the `.rvt` path as a Revit file-open argument.** The `.rvt` path belongs only in `TaskFile.filePath`; the add-in opens it itself with audit enabled and detach-from-central options. Passing the model path directly to Revit can open the original file before the add-in can apply those safety options.

### ResolveTaskFilePath Flow

`WorkerCommandHandler.ResolveTaskFilePath`:

1. Scans `Environment.GetCommandLineArgs()` and takes the **first existing** argument ending in `.json`.
2. Does not depend on the JSON argument position, which makes the flow tolerant to argument ordering.
3. Requires `File.Exists()` for the discovered path.
4. Falls back to `OpenFileDialog` for manual debugging when no argument is an existing `.json` file.

### Compatibility

- Backslashes (`\`) and forward slashes (`/`) in paths are handled correctly by Windows .NET I/O APIs.
- Paths with spaces must be quoted in CLI arguments. `System.Text.Json` escapes paths correctly in JSON.
- UNC paths (`\\server\share\file.rvt`) are supported through standard .NET I/O APIs.
- Git Bash / WSL paths such as `/c/Projects/file.rvt` are **not supported**. Windows-native paths are required.

---

## How the Add-In Reads TaskFile

1. Revit starts with CLI arguments. The CLI must include the task JSON path, not the `.rvt` as a file-open argument.
2. `WorkerCommandHandler.ResolveTaskFilePath` finds the JSON argument.
3. `TaskFileParser.Parse` deserializes JSON and validates required fields: `commandText`, `filePath`, `resultFilePath`.
4. `BimTaskExecutor.Execute` additionally validates `filePath` (`.rvt` extension + file exists).
5. `BimTaskExecutor.Execute` opens `filePath` through `Application.OpenDocumentFile(ModelPath, OpenOptions)` with `Audit = true` and `DetachFromCentralOption.DetachAndPreserveWorksets`, runs the export on that detached document, then closes it without saving.
6. Missing required fields throw `InvalidDataException`.

---

## How the Add-In Writes ResultFile

Atomic write uses `.tmp` -> rename in `ResultFileWriter.Write`:

1. Create the `resultFilePath` directory if needed.
2. Serialize `ResultFile` to `{resultFilePath}.tmp`.
3. Rename `.tmp` to `resultFilePath`:
   - .NET 5+ (`REVIT2025`/`REVIT2026`): `File.Move(tmp, resultFilePath, overwrite: true)`
   - .NET Framework 4.x (`REVIT2019`/`REVIT2023`/`REVIT2024`): `File.Delete(resultFilePath) + File.Move(tmp, resultFilePath)`

This guarantees atomic result publication from the worker's point of view.

`ResultFile` is written for every command outcome: success, expected error, unknown command, invalid JSON, or unexpected executor exception. The implementation uses `try/finally` in `WorkerCommandHandler.Execute` plus `ResultFileWriter.WriteSafe`.

### Cases Where ResultFile Is Not Written to the Primary Path

1. **Task-file selection cancelled** (`OpenFileDialog` -> Cancel). The add-in returns `Result.Cancelled` without writing `ResultFile`. This is only for manual debug; production always passes a task file.
2. **`task.ResultFilePath` is empty or null.** The add-in attempts fallback write to `result_error.json` in the current directory.
3. **Primary-path write failed** because of permissions, disk space, or file lock. The add-in writes `resultFilePath + ".error.json"` next to the target.
4. **The add-in cannot start** because Revit crashes or command startup fails before the handler runs. This is outside the contract implementation.

---

## Paths

All contract paths are **absolute Windows paths** with a drive letter:

```text
C:\Projects\building.rvt
C:/Projects/building.rvt
```

The add-in does not normalize separators. Windows .NET I/O APIs handle both styles.

Unsupported path styles:

| Style | Example | Reason |
|-------|---------|--------|
| Git Bash | `/c/Projects/file.rvt` | Not a Windows path |
| WSL | `/mnt/c/Projects/file.rvt` | Linux path for Windows |
| Relative paths | `../Projects/file.rvt` | Working directory is unknown |
| Root-relative paths | `\Projects\file.rvt` | Missing drive letter |

---

## Supported Commands (`commandText`)

| Value | Description | Status |
|-------|-------------|:------:|
| `PDF` | Export sheets to PDF | supported |
| `DWG` | Export to AutoCAD DWG | supported |
| `NWC` | Export to Navisworks NWC | supported |
| `IFC` | Export to IFC | planned -> `NotImplemented: IFC. See BimPluginContract v0.x §Commands for supported list.` |
| `BIMDOC` | BIM documentation | planned -> same |
| `CLASHREP` | Clash report | planned -> same |
| `AUTORES` | Automatic clash resolution | planned -> same |

Unknown commands return a `NotImplemented:` error prefix so callers can distinguish typo/unsupported feature cases from transient failures.

---

## JSON Schema

Official JSON Schemas for validating the contract on both sides:

| Document | File |
|----------|------|
| TaskFile schema | [`TaskFile.schema.json`](TaskFile.schema.json) |
| ResultFile schema | [`ResultFile.schema.json`](ResultFile.schema.json) |

Schemas match the implementation in `WorkerBridge/Core/Contracts.cs`. Use them for validation on both sides.

---

## RevitBIMFusion Implementation

| Contract Area | Class / File |
|---------------|--------------|
| TaskFile read | `TaskFileParser` in `WorkerBridge/Core/JsonIo.cs` |
| ResultFile write | `ResultFileWriter` in `WorkerBridge/Core/JsonIo.cs` |
| TaskFile DTO | `TaskFile` in `WorkerBridge/Core/Contracts.cs` |
| ResultFile DTO | `ResultFile` in `WorkerBridge/Core/Contracts.cs` |
| JSON schemas | [`TaskFile.schema.json`](TaskFile.schema.json), [`ResultFile.schema.json`](ResultFile.schema.json) |
| Executor interface | `IBimTaskExecutor` in `WorkerBridge/Core/IBimTaskExecutor.cs` |
| Production executor | `BimTaskExecutor` in `RevitBIMFusion/Infrastructure/Worker/BimTaskExecutor.cs`; delegates to `ExportCoordinator` |
| Command handler | `WorkerCommandHandler` in `WorkerBridge/Commands/WorkerCommandHandler.cs` |
| Dispatched command | `WorkerCommand` in `RevitBIMFusion/Commands/Dispatched/` |
