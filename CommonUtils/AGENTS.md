# CommonUtils — AI Agent Guide

Shared infrastructure: logging and file utilities. Used by all modules.

> **Commands (`RevitCommand`, `ICommandHandler`, `CommandContext`) were moved to [`RevitUtils.Commands`](../RevitUtils/AGENTS.md#commands).**
> CommonUtils is now Revit-free and contains only infrastructure code.

## File System (`FileSystem/`)

| Class | Purpose |
|-------|---------|
| `PathHelper` | Path normalization and cross-platform separators |
| `ExplorerService` | Opens a folder in Explorer |
| `FileUnlockHelper` | Unlocks files that are currently in use |

## Miscellaneous

| Class | Purpose |
|-------|---------|
| `ArgumentGuard` | Argument validation (`ThrowIfNull`, `ThrowIfEmpty`) |
| `StringHelper` | String utilities (`NormalizeLength`, `ReplaceInvalidChars`) |

## Logging (`Logging/`)

In-house file logger that replaces the previous NLog dependency. Works on
`net47`, `net48`, and `net8.0-windows7.0` from a single source tree.

| Type | Purpose |
|------|---------|
| `BimLogManager` | Static facade. `Configure(dir, modules)` sets up per-module `BimLogger` instances; `GetLogger(name)` returns an NLog-style logger; `Shutdown()` disposes every logger. |
| `BimLogger` | Simple synchronous, thread-safe file writer. Each record is appended and flushed immediately so logs are visible during a running Revit session. Uses NLog-compatible layout (`{longdate} [{LEVEL}] {logger}: {message}{exception?newline+exception}`). |
| `BimLogProvider` | MEL `ILoggerProvider`; routes records to the per-module `BimLogger` selected from the category name. |
| `IBimLegacyLogger` | Minimal NLog-style logger surface used by the `Application` unhandled-exception hook (so we don't need to inject `ILogger` there). |

> The host wires everything up in `RevitBIMFusion.Infrastructure.AppServices.ConfigureLogging`.
> Records written from `ILogger<T>` (the standard MEL abstraction) keep
> working unchanged: `AppLoggerFactory` creates loggers backed by `BimLogProvider`,
> and category names like `ExportModule.*` / `WorkerBridge.*` are routed to their
> own files; everything else goes to `RevitBIMFusion.log`.
