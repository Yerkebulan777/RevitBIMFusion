# BIM Plugin Contract

XML contract specification for the **Revit AddIn** (RevitBIMFusion).

## Table of Contents

- [1. Overview](#1-overview)
- [2. TaskFile](#2-taskfile)
  - [2.1 Fields](#21-fields)
  - [2.2 Options](#22-options)
- [3. ResultFile](#3-resultfile)
  - [3.1 Fields](#31-fields)
  - [3.2 Error Reporting Convention](#32-error-reporting-convention)
- [4. TaskFile Location](#4-taskfile-location)
  - [4.1 Rules](#41-rules)
  - [4.2 Why Not `Path.GetTempPath()`](#42-why-not-pathgettemppath)
- [5. CLI Arguments](#5-cli-arguments)
  - [5.1 Format](#51-format)
  - [5.2 TaskFilePathResolver.TryResolve Flow](#52-taskfilepathresolvertryresolve-flow)
  - [5.3 Compatibility](#53-compatibility)
- [6. Contract Execution Flow](#6-contract-execution-flow)
  - [6.1 How the Add-In Reads TaskFile](#61-how-the-add-in-reads-taskfile)
  - [6.2 How the Add-In Writes ResultFile](#62-how-the-add-in-writes-resultfile)
  - [6.3 Cases Where ResultFile Is Not Written](#63-cases-where-resultfile-is-not-written)
  - [6.4 Worker-Side Watch Timeout](#64-worker-side-watch-timeout)
- [7. Paths](#7-paths)
- [8. Supported Commands](#8-supported-commands)
- [9. XML Schema](#9-xml-schema)
- [10. Implementation Reference](#10-implementation-reference)
- [11. Open Questions](#11-open-questions)

---

## 1. Overview

The add-in reads `TaskFile`, executes the command, and atomically writes `ResultFile` to `task.resultFilePath`.

> **Critical:** the add-in must use `resultFilePath` from the task file. It must not derive its own result path.
>
> **Revit language:** the orchestrator must launch the Russian (`RU`) version of Revit. Language selection is an orchestrator prerequisite and must not add or reorder the four CLI arguments defined in [§5 CLI Arguments](#5-cli-arguments).

---

## 2. TaskFile

**File name:** `task_{commandId}_{attemptToken}.xml`

```xml
<?xml version="1.0" encoding="utf-8"?>
<taskFile>
  <commandId>42</commandId>
  <commandText>PDF</commandText>
  <filePath>C:/Projects/building.rvt</filePath>
  <resultFilePath>C:/Tasks/result_42_abc123.xml</resultFilePath>
  <options />
</taskFile>
```

### 2.1 Fields

| Field | Type | Required | Description |
|-------|------|:--------:|-------------|
| `commandId` | `int` | yes | Unique command id |
| `commandText` | `string` | yes | Command type: `PDF`, `DWG`, `NWC`; see [В§8 Supported Commands](#8-supported-commands) |
| `filePath` | `string` | yes | Absolute path to the `.rvt` file. The add-in validates `.rvt` extension and file existence. **Automated worker flows must open with `Audit=true` and detach from central before processing.** |
| `resultFilePath` | `string` | yes | Absolute path where the add-in **must** write `ResultFile` |
| `options` | XML element | no | Reserved empty element for future command parameters. See [В§2.2 Options](#22-options). |

### **Revit File Open Safety**

Any automated flow that opens `task.filePath` must use Revit `OpenOptions` with:
- `Audit = true`
- Detach from central (`DetachAndPreserveWorksets` unless a documented command requires otherwise)

This protects the source `.rvt` from accidental central/local modification during headless worker execution. Do not open the task file directly in-place.

### 2.2 Options

`TaskFile.options` is reserved for future command parameters and must currently be empty.

PDF export behavior is owned by the add-in, not TaskFile options:
- Bookmarks are always enabled in the PDF merge
- Paper format and orientation are auto-detected from sheet sizes
- DPI/print quality come from Revit and the selected virtual printer
- Printer availability is checked through Windows Spooler, not registry-key existence; without `PDF24`, a positive-numbered `PDF24-N` clone, or `PDFCreator`, the PDF command fails its precondition without starting export

---

## 3. ResultFile

The add-in writes this file atomically to `task.resultFilePath`.

```xml
<?xml version="1.0" encoding="utf-8"?>
<resultFile>
  <status>done</status>
  <outputFiles>C:/Export/building.pdf</outputFiles>
</resultFile>
```

```xml
<?xml version="1.0" encoding="utf-8"?>
<resultFile>
  <status>failed</status>
  <errorMessage>Document is not saved</errorMessage>
</resultFile>
```

```xml
<?xml version="1.0" encoding="utf-8"?>
<resultFile>
  <status>failed</status>
  <errorMessage>AddIn failed: Object reference not set to an instance of an object.</errorMessage>
  <errorDetails>System.NullReferenceException: ...</errorDetails>
</resultFile>
```

> `ResultFileWriter` omits null/empty optional elements entirely.

### 3.1 Fields

| Field | Type | Description |
|-------|------|-------------|
| `status` | `ResultStatus` enum | `done`, `failed`, or `cancelled`. `done` means the requested command completed in full; any incomplete export is `failed`. The contract has no partial-success state or flag. |
| `errorMessage` | `string?` | Short, human-readable error. Format: `<Category> in <Location>: <reason>`. `null` when `done`. Category is a Russian phrase mapped from exception type (e.g. `РЎР±РѕР№ РЅР°СЃС‚СЂРѕР№РєРё` for `InvalidOperationException`). Location is the first non-system stack frame. |
| `errorDetails` | `string?` | Full stack trace from `Exception.ToString()`. `null` when `done` and for expected failures. |
| `outputFiles` | `string?` | **Despite the plural name, this is a single nullable path, not an array.** `ResultFile.OutputFiles` and every layer feeding it (`ExportResult.OutputPath`, `TaskExecutor`) carry exactly one string. For PDF/NWC вЂ” path to the merged/exported file. For DWG (one `.dwg` per sheet) вЂ” path to the **export directory**, not a list of sheet files. Element is absent when empty. |

### 3.2 Error Reporting Convention

- **`errorMessage`** вЂ” what the Telegram bot shows to the user. Short enough for a chat message, points at **what went wrong** + **where**. The bot should display it as-is, not parse it.
- **`errorDetails`** вЂ” what the user (or support) copies for debugging. Full stack trace preserved verbatim. The bot may surface it under a "show details" affordance.

Setup errors (printer configuration, registry access, WinSpool, file logger init) propagate as exceptions to the boundary catch in `WorkerCommandHandler.Execute`, which fills both fields.

An output is reported only for `done`. If some sheets were exported but the requested set was not completed, the result is `failed`; incomplete files are not exposed through `outputFiles`.

---

## 4. TaskFile Location

`TaskFile` and `ResultFile` are exchanged through a **fixed, well-known directory** вЂ” the same directory on both sides. This directory is part of the contract, not a per-side implementation detail.

**The orchestrator (Worker) writes `TaskFile` to this directory; the add-in reads it from there and writes `ResultFile` back to `task.resultFilePath` in the same directory.** Neither side may substitute its own `Path.GetTempPath()`, environment-derived temp folder, or any other path.

The default path is:

```text
%USERPROFILE%\Documents\RevitBIMFusion\TaskDirectory\
```

(resolved to `C:\Users\<user>\Documents\RevitBIMFusion\TaskDirectory\` for an interactive user). The orchestrator may override it through configuration; whichever value is used **must be identical on both sides** and is communicated to the add-in through `TaskFile.resultFilePath` (a fully qualified absolute path).

### 4.1 Rules

- The add-in **must not** compute a result path on its own. It must use `task.resultFilePath` verbatim.
- The add-in **must not** write `ResultFile` to `Path.GetTempPath()`, the current working directory, or any path it derived locally.
- The add-in **must** create the `resultFilePath` directory if it does not exist.
- **Responsibility split (target):** after writing `ResultFile` (or reaching a terminal failure), the add-in **deletes the `TaskFile` it read**. The orchestrator stays responsible for deleting `ResultFile` after it has consumed the result. This replaces the earlier rule "the add-in does not delete the files it reads or writes".
  > **Implementation status:** the add-in code change (delete `task.xml` after `ResultFileWriter.WriteSafe` in `WorkerCommandHandler.Execute`) is tracked in [`Docs/TODO.md`](TODO.md) → task **#16**. Until #16 lands, the previous orchestrator-owned cleanup still runs, so deleting in both places would be a no-op at worst.

### 4.2 Why Not `Path.GetTempPath()`

`Path.GetTempPath()` is **not a contract location** for three independent reasons:

1. **Cross-account mismatch.** Worker (Windows service/scheduled task) and Revit (interactive session) run under different user accounts. Each has its own `%TEMP%` вЂ” each side writing to its own temp means the other side cannot see the file.

2. **Service-profile isolation.** Even when both run as the same user, services impersonating `LocalSystem` have a temp directory the interactive Revit session cannot access without elevation.

3. **Volatility.** `%TEMP%` is not stable вЂ” Disk Cleanup, third-party cleaners, reboot, and profile recreation can remove files mid-execution. A long Revit export (1вЂ“3 hours) cannot rely on temp directory survival.

The `TaskDirectory` resolves these: an ordinary, persistent folder reachable by both processes.

---

## 5. CLI Arguments

Revit.exe is launched with **exactly four** command-line arguments. No additional flags are permitted; the contract is positional and strict.

```text
/path/to/Revit.exe /command "WORKER" "{TaskFilePath}"
```

### 5.1 Format

| Position | Argument | Value | Required | Source of truth |
|:--------:|----------|-------|:--------:|-----------------|
| 0 | Revit executable | `Revit.exe` (full path or bare) | yes | OS, not contract |
| 1 | `/command` | literal `/command` | yes | Revit API requirement |
| 2 | dispatcher | literal `WORKER` | yes | **add-in only** (see below) |
| 3 | `taskFilePath` | absolute path to `task.xml` | yes | orchestrator |

### `args[2]` is a fixed dispatcher, not a command selector

`args[2]` must be the literal string `WORKER` (case-insensitive). It exists **only** to satisfy Revit API's external-command selection вЂ” Revit must know which `IExternalCommand` to instantiate before the add-in reads the XML task. The dispatcher has **no semantic meaning** beyond that:

- It is **not** the export type (PDF / DWG / NWC).
- The real command lives in `TaskFile.commandText` and is the only source the add-in uses (`TaskExecutor._commandMap` reads from XML, never from argv).
- If the orchestrator passes any other value at `args[2]` вЂ” including a real command text like `"PDF"` вЂ” the add-in falls back to `OpenFileDialog` (debug only) and, in headless production, returns `Result.Cancelled` with no `ResultFile`. **This is a contract violation by the orchestrator**, not a bug in the add-in.

The dispatcher literal is exposed as `WorkerBridge.Services.TaskFilePathResolver.DispatcherLiteral` and must stay in sync with the orchestrator's `ArgumentsTemplate`.

> **Important:**
> - Pass arguments in quotes (`"..."`) so paths with spaces are handled correctly.
> - **Do not pass the `.rvt` path as a Revit file-open argument.** The `.rvt` path belongs only in `TaskFile.filePath`; the add-in opens it itself with `Audit = true` and `DetachFromCentralOption.DetachAndPreserveWorksets`.
> - **Do not insert extra flags** (`/language`, `/nosplash`, etc.) between the dispatcher and `taskFilePath`. The argv layout is strictly positional.

### 5.2 TaskFilePathResolver.TryResolve Flow

`WorkerBridge/Services/TaskFilePathResolver.cs` вЂ” `TaskFilePathResolver.TryResolve()`:

1. Reads `Environment.GetCommandLineArgs()`.
2. **Validates the fixed layout** in this order:
   - `args.Length == 4` (otherwise fallback to step 4)
   - `args[1].Equals("/command", OrdinalIgnoreCase)`
   - `args[2].Equals(DispatcherLiteral, OrdinalIgnoreCase)` (currently `"WORKER"`)
   If any check fails в†’ step 4.
3. **Reads `args[3]` as the candidate task path.** Validates `.xml` extension (case-insensitive), valid file path, and file existence. If any check fails в†’ step 4.
4. **Falls back to `OpenFileDialog`** for manual debugging вЂ” but only when `Environment.UserInteractive` is `true`. On a headless host (server/CI/Telegram-Bot worker) it returns `false` immediately to avoid hanging on an invisible dialog.

The resolver never scans beyond `args[3]` and never invents a path. If the orchestrator's argv is malformed, the add-in does **not** guess вЂ” it falls back to interactive prompt (debug) or returns `false` (headless production).

### 5.3 Compatibility

- Backslashes (`\`) and forward slashes (`/`) are handled correctly by Windows .NET I/O APIs.
- Paths with spaces must be quoted in CLI arguments. XML escapes path text correctly.
- UNC paths (`\\server\share\file.rvt`) are supported through standard .NET I/O APIs.
- Git Bash / WSL paths (`/c/Projects/file.rvt`) are **not supported**. Windows-native paths are required.

---

## 6. Contract Execution Flow

### 6.1 How the Add-In Reads TaskFile

1. Revit starts with CLI arguments. The CLI must include the task XML path, **not** the `.rvt` as a file-open argument.
2. `TaskFilePathResolver.TryResolve()` checks `args[3]` for an existing `.xml`. If none is found, `WorkerCommandHandler.Execute` returns `Result.Cancelled` without writing a `ResultFile` вЂ” the only legitimate "no result" path.
3. `TaskFileParser.Parse` reads XML and validates required fields (`commandText`, `filePath`, `resultFilePath`) plus the shape of `resultFilePath`. The call sits **inside** `WorkerCommandHandler.Execute`'s `try/finally` so a parse failure is caught at the boundary.
   - If parse fails: add-in returns `Result.Cancelled` with no `ResultFile` (no valid `resultFilePath` to write to). The orchestrator should treat this as a parse-time failure and fall back to its retry policy.
4. `TaskExecutor.Execute` additionally validates `filePath` (`.rvt` extension + file exists).
5. `TaskExecutor.Execute` opens `filePath` through `UIApplication.OpenAndActivateDocument(ModelPath, OpenOptions, detachAndPrompt: true)` with:
   - `Audit = true`
   - `DetachFromCentralOption.DetachAndPreserveWorksets`
   - `WorksetConfiguration(OpenAllWorksets)`
   Runs the export on that detached document, then closes it without saving (`Document.Close(false)` in a `finally`).
6. Missing required fields throw `InvalidDataException`; invalid `resultFilePath` shape throws `ArgumentException`. Both are caught by `WorkerCommandHandler.Execute`'s inner try.

### 6.2 How the Add-In Writes ResultFile

Atomic write uses `.tmp` в†’ rename in `ResultFileWriter.Write`:

1. Create the `resultFilePath` directory if needed.
2. Serialize `ResultFile` to `{resultFilePath}.tmp`.
3. `FileCleaner.DeleteExistsFile(resultFilePath)` then `File.Move(tmp, resultFilePath)`.

This is the same `Delete + Move` sequence on **every** target framework вЂ” there is no `#if NET5_0_OR_GREATER` branch. `File.Move(src, dst, overwrite: true)` exists only on .NET 5+, so the implementation deliberately stays with the framework-agnostic `Delete + Move` pair.

`ResultFile` is written for every outcome that reaches `WorkerCommandHandler`'s `try/finally`: success, expected (caught) error, unknown command, or unexpected executor exception.

After a successful `ResultFile` write, the add-in **deletes its input `TaskFile`** (target behavior, see [§4.1](#41-rules) and [`Docs/TODO.md`](TODO.md) #16). Deletion failure is logged as a warning and does not invalidate the already-written `ResultFile`. The add-in only deletes the path it obtained from CLI parsing / `TaskFileParser` — never a path from the debug `OpenFileDialog` flow.

### 6.3 Cases Where ResultFile Is Not Written

1. **Task-file selection cancelled** (`OpenFileDialog` в†’ Cancel, or headless host with `Environment.UserInteractive == false`). `TaskFilePathResolver.TryResolve()` returns `false`; add-in returns `Result.Cancelled` without writing `ResultFile`.
2. **`task.ResultFilePath` is empty or null** (parse succeeded but field is missing/blank). `ResultFileWriter.WriteSafe` returns `false` вЂ” no cwd/temp fallback (the add-in must never invent a destination).
3. **`TaskFileParser.Parse` throws** (invalid XML, missing required field, invalid `resultFilePath` shape). Exception caught by inner `try` in `WorkerCommandHandler.Execute`; no `ResultFile` written since no `resultFilePath` was established.
4. **Primary-path write failed** (permissions, disk space, file lock). `ResultFileWriter.WriteSafe` logs the exception and returns `false`; no `ResultFile` is written and no fallback path is attempted.
5. **The add-in cannot start** вЂ” Revit crashes before the handler runs. This is outside the contract implementation.

### 6.4 Worker-Side Watch Timeout

A hung Revit process (stuck modal dialog the monitor cannot dismiss, a blocking Revit API call that never returns, a network/workset stall) would otherwise block the orchestrator's job queue indefinitely. To bound this, **the add-in (Worker) implements its own in-process watch timeout** — the orchestrator does not need to impose an external kill timer.

| Property | Value |
|----------|-------|
| **Owner** | Worker (add-in), in-process. Not the orchestrator. |
| **Timeout** | **15 minutes** (hardcoded default in `TaskExecutionWatchdog`). |
| **Liveness signal** | `UIApplication.Idling` event. Idling does **not** fire during synchronous blocking Revit API calls (document open with `Audit=true`, `SubmitPrint`, export) or while an undismissible modal dialog is open, so "no Idling for longer than the timeout" is a reliable hang signal. Each Idling event resets the countdown. |
| **Action on timeout** | `LogCritical`, then `Process.GetCurrentProcess().Kill()` (same mechanism as `RevitFileHelper.CloseRevitApplication`). The process exits with **no `ResultFile` written**, which is the contract-valid failure signal the orchestrator already handles (see [В§6.3](#63-cases-where-resultfile-is-not-written)). |
| **Result** | The orchestrator detects process exit without `ResultFile` and applies its retry policy. The queue is unblocked. |

> **Why 15 minutes:** a stuck modal dialog or a truly hung Revit API call produces no `Idling` at all, so even a short window reliably catches it. 15 minutes bounds queue blocking tightly while leaving a margin for legitimately slow intermediate steps (each completed step resets the countdown via `Idling`). Raise the constant only if a specific, reproducible slow step gets falsely killed.

> **No user cancellation:** the Worker runs autonomously on the server with no interactive user. There is no cancellation surface and no graceful shutdown path вЂ” the only recovery from a hang is to terminate the process.

---

## 7. Paths

All contract paths are **absolute Windows paths** with a drive letter:

```text
C:\Projects\building.rvt
C:/Projects/building.rvt
```

The add-in does not normalize separators. Windows .NET I/O APIs handle both styles.

**Unsupported path styles:**

| Style | Example | Reason |
|-------|---------|--------|
| Git Bash | `/c/Projects/file.rvt` | Not a Windows path |
| WSL | `/mnt/c/Projects/file.rvt` | Linux path for Windows |
| Relative paths | `../Projects/file.rvt` | Working directory is unknown |
| Root-relative paths | `\Projects\file.rvt` | Missing drive letter |

---

## 8. Supported Commands

`commandText` values and their status:

| Value | Description | Status |
|-------|-------------|:------:|
| `PDF` | Export sheets to PDF | supported |
| `DWG` | Export to AutoCAD DWG | supported |
| `NWC` | Export to Navisworks NWC | supported |
| `IFC` | Export to IFC | planned |
| `BIMDOC` | BIM documentation | planned |
| `CLASHREP` | Clash report | planned |
| `AUTORES` | Automatic clash resolution | planned |

Unknown commands return a `NotImplemented:` error prefix so callers can distinguish typos/unsupported features from transient failures.

---

## 9. XML Schema

Official XML Schemas for validating the contract on both sides:

| Document | File |
|----------|------|
| TaskFile schema | [`TaskFile.schema.xsd`](TaskFile.schema.xsd) |
| ResultFile schema | [`ResultFile.schema.xsd`](ResultFile.schema.xsd) |

Schemas match the implementation in `WorkerBridge/Core/Contracts.cs`. Use them for validation on both sides.

---

## 10. Implementation Reference

| Contract Area | Class / File |
|---------------|--------------|
| TaskFile read | `TaskFileParser` in `WorkerBridge/Core/XmlIo.cs` |
| ResultFile write | `ResultFileWriter` in `WorkerBridge/Core/XmlIo.cs` |
| TaskFile DTO | `TaskFile` in `WorkerBridge/Core/Contracts.cs` |
| ResultFile DTO | `ResultFile` in `WorkerBridge/Core/Contracts.cs` |
| XML schemas | [`TaskFile.schema.xsd`](TaskFile.schema.xsd), [`ResultFile.schema.xsd`](ResultFile.schema.xsd) |
| Executor interface | `IBimTaskExecutor` in `WorkerBridge/Core/IBimTaskExecutor.cs` |
| Production executor | `TaskExecutor` in `RevitBIMFusion/Infrastructure/Worker/TaskExecutor.cs`; delegates to `ExportCoordinator` |
| Command handler | `WorkerCommandHandler` in `WorkerBridge/Commands/WorkerCommandHandler.cs` |
| Dispatched command | `WorkerCommand` in `RevitBIMFusion/Commands/Dispatched/` |

---

## 11. Open Questions

Нерешённые вопросы контракта. Не блокируют текущую реализацию; ответ фиксируется здесь, после чего переносится в основной текст и схему.

### 11.1 Избыточный GUID в имени TaskFile / схема `correlationId`

Имя файла задачи сегодня — `task_{commandId}_{attemptToken}.xml` (см. [§2 TaskFile](#2-taskfile)), где `attemptToken` — отдельный токен попытки. В самом `TaskFile` уже есть уникальный `commandId` (`int`, `WorkerBridge/Core/Contracts.cs:15`). Возникает вопрос: зачем избыточный GUID-подобный `attemptToken` в имени, если `commandId` уже идентифицирует команду?

**Предлагаемая альтернатива (на обсуждение):**

- Имя файла = `task_{projectName}_{correlationId}.xml`, где `projectName` — наименование проекта (RevitFileName без расширения, санитаризованное), а `correlationId` — единый идентификатор корреляции на весь цикл «оркестратор → плагин → результат».
- **Плюсы:** имя читаемо в проводнике и журнале (`task_buildingA_42.xml` вместо `task_42_a1b2…xml`); один и тот же `correlationId` связывает TaskFile, ResultFile и per-file лог (см. [`Docs/TODO.md`](TODO.md) #15) → результат и лог проще сравнивать и трассировать.
- **Плюс для сравнения результатов:** один `correlationId` на задание позволяет оркестратору и плагину однозначно сопоставлять «этот результат относится к этой попытке этого файла», а не выводить соответствие косвенно по `commandId` + времени.

**Подвопросы, требующие решения (до любой реализации):**

1. Оставить ли `commandId` (`int`) в теле XML как внутренний идентификатор команды, а `correlationId` вынести в имя файла и/или в новое поле `<correlationId>` схемы ([`TaskFile.schema.xsd`](TaskFile.schema.xsd))?
2. Кто генерирует `correlationId` — оркестратор (при постановке задания) или плагин (при первом чтении)?
3. Как `correlationId` согласуется с политикой из [`Docs/TODO.md`](TODO.md) #3 (сравнение актуальности результата): он должен быть **стабильным** при перезапуске того же задания (чтобы найти прошлый результат) или **меняться** при каждой попытке (чтобы различать попытки)?

До решения — текущая схема `task_{commandId}_{attemptToken}.xml` остаётся. Детали отслеживания — [`Docs/TODO.md`](TODO.md) #17.
