# Worker Success Log Cleanup Design

## Goal

When Worker processes many files, successful runs leave per-task logs that clutter `Logs/`. Keep a log only when it contains diagnostics (warnings or errors); delete the entire current per-task log file otherwise.

## Scope

- **In scope:** headless Worker only (`WorkerCommandHandler`) — Export (PDF/DWG/NWC/IFC/DATA) and RESAVE go through this path.
- **Out of scope:** ribbon Export, Auto Dimension, Wall Reinforcing, FOP; startup `RevitBIMFusion.log`; other files in `Logs/`; age-based cleanup (`maxAgeDays = 3`) remains unchanged.

## Current behavior

`WorkerCommandHandler` calls `LogManager.Initialize` once per task. The logger writes to  
`%USERPROFILE%\Documents\RevitBIMFusion\Logs\{COMMAND}\{RevitFileName} {COMMAND}.log`.  
On success the file stays until age cleanup. `LogManager.Shutdown` only disposes the writer.

## Chosen design

Track severity while writing, then delete the whole current log file when it stayed clean.

1. **`AppLogger`** — on each `Write`, if `LogLevel` is `Warning`, `Error`, or `Critical`, set a sticky flag (e.g. `HadWarningOrError`). Expose it as a read-only property.
2. **`LogManager`** — add something like `ShutdownAndDiscardIfClean()` (name may vary):
   - Capture current logger path + flag.
   - Dispose the logger (release the file handle) via the existing Shutdown exchange.
   - If the flag is false and the path is under `Logs/` (per-task, not startup), delete **the entire file** with `FileCleaner.DeleteExistsFile` (best-effort; failure must not affect ResultFile or process exit).
   - If the flag is true, leave the file intact.
3. **`WorkerCommandHandler.Execute`** — after ResultFile is written (and TaskFile deleted on success), call the new discard API **instead of relying on a later generic Shutdown for this logger**, and **before** `CloseRevitApplication`. Do not use `ResultStatus` for the keep/delete decision.
4. **Crash / Application handlers** — keep calling plain `LogManager.Shutdown()` (flush, no delete). Incomplete or failed process exit must not wipe a diagnostic log.

### Keep vs delete

| Situation | Action |
|-----------|--------|
| Only INF / DBG / TRC (or empty after dispose) | Delete entire current per-task `.log` |
| Any WRN / ERR / FTL written during the task | Keep entire file |
| `ResultStatus.Done` with `warningMessage` but no WRN/ERR/FTL in the log | Delete (decision is log content / levels, not ResultFile) |
| Failed / cancelled task that logged WRN/ERR/FTL | Keep |
| Failed task that somehow logged only INF | Delete (rare; still level-based) |

## Explicit non-goals

- Do not parse log file text for substrings.
- Do not delete other files in the command folder or empty the folder.
- Do not change ResultFile semantics, fresh-skip, or kill behavior.
- Do not apply this policy to interactive ribbon commands.

## Docs

Update in the same change:

- `Docs/Export.md` — per-task log row: Worker deletes the current log when the run wrote no WRN/ERR/FTL.
- `WorkerBridge/AGENTS.md` — one line under Critical Rules / Flow.

## Verification

- Unit test: logger that only writes Information → after `ShutdownAndDiscardIfClean`, file is gone.
- Unit test: logger that writes a Warning (or Error) → file remains.
- Manual / mental check: Worker success with only INF leaves no file under `Logs/{CMD}/`; a run with a logged warning keeps the file for diagnosis.
