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
  "outputFiles": "C:/Export/building.pdf"
}
```

```json
{
  "status": "failed",
  "errorMessage": "Document is not saved"
}
```

```json
{
  "status": "failed",
  "errorMessage": "AddIn failed: Object reference not set to an instance of an object.",
  "errorDetails": "System.NullReferenceException: ...\n   at WorkerBridge.Commands.WorkerCommandHandler.Execute ..."
}
```

> `ResultFileWriter` serializes with `JsonIgnoreCondition.WhenWritingNull` — a `null` field (including `outputFiles` on failure) is **omitted from the JSON entirely**, not written as `null` or `[]`.

| Field | Type | Description |
|-------|------|-------------|
| `status` | `ResultStatus` enum | `"done"`, `"failed"`, or `"cancelled"`. Serialized as a camelCase JSON string through `JsonStringEnumConverter`. |
| `errorMessage` | `string?` | Short, human-readable error for the user. Format: `<Category> in <Location>: <reason>`. `null` when `done`. The category is a Russian phrase mapped from the exception type (e.g. `Сбой настройки` for `InvalidOperationException`, `Нет доступа` for `UnauthorizedAccessException`). The location is the first non-system frame from the stack trace. |
| `errorDetails` | `string?` | Full stack trace / diagnostics from `Exception.ToString()`. `null` when `done` and for expected failures. Filled for every unexpected exception that propagates from the export pipeline. |
| `outputFiles` | `string?` | **Despite the plural name, this is a single nullable path, not an array.** `ResultFile.OutputFiles` and every layer feeding it (`ExportResult.OutputPath`, `BimTaskExecutor`) carry exactly one string end-to-end. For PDF/NWC it is the one merged/exported file. For DWG (one `.dwg` per sheet) it is the **export directory**, not a list of the individual sheet files — the contract currently has no way to report per-sheet DWG paths. `null`/absent when `status` is `failed` with no output produced. |

### Error Reporting Convention

`errorMessage` is what the Telegram bot shows to the user. It is short enough for a chat message and points at **what went wrong** + **where in the code** it happened. The bot should not need to parse it; it should display it as-is.

`errorDetails` is what the user (or support) can copy and paste for debugging. It contains the full stack trace and is preserved verbatim. The bot may surface it under a "show details" affordance or include it in a developer log channel.

Setup errors (printer configuration, registry access, WinSpool, file logger init) propagate as exceptions to the boundary catch in `WorkerCommandHandler.Execute`, which fills both fields. This guarantees that the user always sees a structured failure with a location — never a silent drop, never a timeout.

---

## TaskFile Location

`TaskFile` and `ResultFile` are exchanged through a **fixed, well-known directory** — the same directory on
both sides. This directory is part of the contract, not a per-side implementation detail.

**The orchestrator (Worker) writes `TaskFile` to this directory, the add-in reads it from there and writes
`ResultFile` back to `task.resultFilePath` in the same directory.** Neither side may substitute its own
`Path.GetTempPath()`, environment-derived temp folder, or any other path: `Path.GetTempPath()` resolves to
different directories for processes running under different user accounts (e.g. a Windows service vs. an
interactive Revit session) and for service profiles (`LocalSystem`, `NetworkService`) that the add-in has no
access to. The orchestrator and the add-in must agree on a directory that both can read and write.

The default path is:

```text
%USERPROFILE%\Documents\RevitBIMFusion\TaskDirectory\
```

(resolved to `C:\Users\<user>\Documents\RevitBIMFusion\TaskDirectory\` for an interactive user). The
orchestrator may override it through configuration; whichever value is used **must be identical on both
sides** of the contract and is communicated to the add-in through `TaskFile.resultFilePath` (a fully
qualified absolute path, not a directory the add-in derives on its own).

### Rules

- The add-in **must not** compute a result path on its own. It must use `task.resultFilePath` verbatim.
- The add-in **must not** write `ResultFile` to `Path.GetTempPath()`, the current working directory, or any
  path it derived locally. Doing so silently breaks the contract — the orchestrator will not find the file
  and will fall back to exit-code interpretation, which loses structured error data.
- The add-in **must** create the `resultFilePath` directory if it does not exist (the orchestrator also
  creates the directory at startup, but the add-in cannot rely on that).
- The orchestrator is responsible for cleaning up `TaskFile`/`ResultFile` after a successful or terminal
  attempt. The add-in does not need to delete the files it reads or writes.

### Why not `Path.GetTempPath()`

`Path.GetTempPath()` is **not a contract location** for three independent reasons, in order of severity:

1. **Cross-account mismatch.** Worker typically runs as a Windows service or scheduled task under one user
   account; the Revit AddIn runs inside an interactive Revit session under another. Each account has its
   own `%TEMP%` (e.g. `C:\Windows\System32\config\systemprofile\AppData\Local\Temp\` for `LocalSystem`,
   `C:\Users\<user>\AppData\Local\Temp\` for the interactive user). Each side writing to its own `TempPath`
   means the other side cannot see the file.
2. **Service-profile isolation.** Even when both run as the same user, services that impersonate
   `LocalSystem` have a temp directory the interactive Revit session cannot access without elevation. The
   add-in would either fail to open the task file (access denied) or fail to write the result.
3. **Volatility.** `%TEMP%` is not a stable location — Disk Cleanup, third-party cleaners, reboot, and
   profile recreation can all remove files mid-execution. A long Revit export (1–3 hours) cannot rely on
   the temp directory surviving the attempt.

The `TaskDirectory` resolves these: it is an ordinary, persistent folder on a path both processes can
reach, and the orchestrator documents its location to the add-in by embedding the full `resultFilePath`
into every `TaskFile`.

---

## CLI Arguments

Revit.exe is launched with **exactly four** command-line arguments. No additional flags are permitted; the contract is positional and strict.

```text
/path/to/Revit.exe /command "WORKER" "{TaskFilePath}"
```

| Position | Argument | Value | Required | Source of truth |
|:--------:|----------|-------|:--------:|-----------------|
| 0 | Revit executable | `Revit.exe` (full path or bare) | yes | OS, not contract |
| 1 | `/command` | literal `/command` | yes | Revit API requirement |
| 2 | dispatcher | literal `WORKER` | yes | **add-in only** (see below) |
| 3 | `taskFilePath` | absolute path to `task.json` | yes | orchestrator |

### `args[2]` is a fixed dispatcher, not a command selector

`args[2]` must be the literal string `WORKER` (case-insensitive). It exists **only** to satisfy Revit API's external-command selection — Revit must know which `IExternalCommand` to instantiate before the add-in reads any JSON. The dispatcher has **no semantic meaning** beyond that:

- It is **not** the export type (PDF / DWG / NWC).
- The real command lives in `TaskFile.commandText` and is the only source the add-in uses (`BimTaskExecutor._commandMap` reads from JSON, never from argv).
- If the orchestrator passes any other value at `args[2]` — including a real command text like `"PDF"` — the add-in falls back to `OpenFileDialog` (debug only) and, in headless production, returns `Result.Cancelled` with no `ResultFile`. **This is a contract violation by the orchestrator**, not a bug in the add-in.

The dispatcher literal is exposed as `WorkerBridge.Services.TaskFilePathResolver.DispatcherLiteral` and **must** stay in sync with this document and with the orchestrator's `ArgumentsTemplate`.

> **Important:** pass arguments to Revit.exe in quotes (`"..."`) so paths with spaces are handled correctly.
>
> **Do not pass the `.rvt` path as a Revit file-open argument.** The `.rvt` path belongs only in `TaskFile.filePath`; the add-in opens it itself with audit enabled and detach-from-central options. Passing the model path directly to Revit can open the original file before the add-in can apply those safety options.
>
> **Do not insert extra flags** (e.g. `/language`, `/nosplash`) between the dispatcher and `taskFilePath`. The argv layout is strictly positional. Any extra flag is a contract violation.

### TaskFilePathResolver.Resolve Flow

`WorkerBridge/Services/TaskFilePathResolver.cs` — `TaskFilePathResolver.Resolve()`:

1. Reads `Environment.GetCommandLineArgs()`.
2. **Validates the fixed layout** in this order:
   - `args.Length >= 4` (otherwise fallback to step 4);
   - `args[1].Equals("/command", OrdinalIgnoreCase)`;
   - `args[2].Equals(DispatcherLiteral, OrdinalIgnoreCase)` (currently `"WORKER"`).
   If any check fails → step 4.
3. **Reads `args[3]` as the candidate task path.** Validates that it ends with `.json` (case-insensitive), passes `PathHelper.IsValidFilePath`, and the file exists on disk. If any check fails → step 4.
4. **Falls back to `OpenFileDialog`** for manual debugging — but only when `Environment.UserInteractive` is `true`. On a headless host (server/CI/Telegram-Bot worker) it returns `null` immediately instead of risking a hang on an invisible dialog.

The resolver never scans beyond `args[3]` and never invents a path. If the orchestrator's argv is malformed, the add-in does **not** guess — it falls back to interactive prompt (debug) or returns `null` (headless production). The orchestrator learns about the mismatch through the resulting missing `ResultFile` and exit code, not through add-in self-recovery.

### Compatibility

- Backslashes (`\`) and forward slashes (`/`) in paths are handled correctly by Windows .NET I/O APIs.
- Paths with spaces must be quoted in CLI arguments. `System.Text.Json` escapes paths correctly in JSON.
- UNC paths (`\\server\share\file.rvt`) are supported through standard .NET I/O APIs.
- Git Bash / WSL paths such as `/c/Projects/file.rvt` are **not supported**. Windows-native paths are required.

---

## How the Add-In Reads TaskFile

1. Revit starts with CLI arguments. The CLI must include the task JSON path, not the `.rvt` as a file-open argument.
2. `TaskFilePathResolver.Resolve()` scans argv for the first existing `.json` (see §TaskFilePathResolver.Resolve Flow). If none is found, `WorkerCommandHandler.Execute` returns `Result.Cancelled` without writing a `ResultFile` — this is the only legitimate "no result" path.
3. `TaskFileParser.Parse` deserializes JSON and validates required fields (`commandText`, `filePath`, `resultFilePath`) plus the shape of `resultFilePath`. The call sits **inside** `WorkerCommandHandler.Execute`'s `try/finally` so a parse failure is caught at the boundary: the add-in returns `Result.Cancelled` with a structured `ResultFile` left as **unwritten** (we have no `resultFilePath` to write to). The orchestrator should treat `Result.Cancelled` from the add-in + no `ResultFile` as a parse-time failure and fall back to its retry policy.
4. `BimTaskExecutor.Execute` additionally validates `filePath` (`.rvt` extension + file exists).
5. `BimTaskExecutor.Execute` opens `filePath` through `UIApplication.OpenAndActivateDocument(ModelPath, OpenOptions, activate: true)` with `Audit = true`, `DetachFromCentralOption.DetachAndPreserveWorksets`, and `WorksetConfiguration(OpenAllWorksets)`, runs the export on that detached document, then closes it without saving (`Document.Close(false)` in a `finally`).
6. Missing required fields throw `InvalidDataException`; an invalid `resultFilePath` shape throws `ArgumentException`. Both happen inside `TaskFileParser.Parse` and are caught by `WorkerCommandHandler.Execute`'s inner try.

---

## How the Add-In Writes ResultFile

Atomic write uses `.tmp` -> rename in `ResultFileWriter.Write`:

1. Create the `resultFilePath` directory if needed.
2. Serialize `ResultFile` to `{resultFilePath}.tmp`.
3. `PathHelper.DeleteExistsFile(resultFilePath)` then `File.Move(tmp, resultFilePath)`.

This is the same `Delete + Move` sequence on **every** target framework — there is no `#if NET5_0_OR_GREATER` branch. `File.Move(src, dst, overwrite: true)` exists only on .NET 5+, so the implementation deliberately stays with the framework-agnostic `Delete + Move` pair instead of branching per target.

`ResultFile` is written for every outcome that reaches `WorkerCommandHandler`'s `try/finally`: success, expected (caught) error, unknown command, or unexpected executor exception. The add-in never computes a result path on its own — `Path.GetTempPath()` and `Directory.GetCurrentDirectory()` are forbidden (see §TaskFile Location).

### Cases Where ResultFile Is Not Written

1. **Task-file selection cancelled** (`OpenFileDialog` -> Cancel, or headless host with `Environment.UserInteractive == false`). `TaskFilePathResolver.Resolve()` returns `null`; the add-in returns `Result.Cancelled` without writing `ResultFile`. This is only for manual debug; production always passes a task file via argv.
2. **`task.ResultFilePath` is empty or null** (parse succeeded but the field is missing/blank). `ResultFileWriter.WriteSafe` returns `false` without writing anywhere — there is no cwd/temp fallback by design (the add-in must never invent a destination).
3. **`TaskFileParser.Parse` throws** (invalid JSON, missing required field, invalid `resultFilePath` shape). The exception is caught by the inner `try` in `WorkerCommandHandler.Execute`; because no `resultFilePath` was established yet, no `ResultFile` is written. The add-in returns `Result.Cancelled`; the orchestrator should treat this as a parse-time failure on its side.
4. **Primary-path write failed** because of permissions, disk space, or file lock. The add-in attempts `resultFilePath + ".error.json"` next to the target. If that also fails, no `ResultFile` is written and the add-in logs both failures.
5. **The add-in cannot start** because Revit crashes or command startup fails before the handler runs. This is outside the contract implementation.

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
