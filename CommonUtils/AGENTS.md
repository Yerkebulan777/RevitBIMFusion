# CommonUtils — AI Agent Guide

Shared infrastructure: hosting and file utilities. Used by all modules.

> **Commands (`RevitCommand`, `ICommandHandler`, `CommandContext`) were moved to [`RevitUtils.Commands`](../RevitUtils/AGENTS.md#commands).**
> CommonUtils is now Revit-free and contains only infrastructure code.

## Hosting (`Hosting/`)

`ServiceProviderHost.cs` stores the root `IServiceProvider`.

```csharp
// Direct access when DI is unavailable:
var svc = ServiceProviderHost.GetRequiredService<MyService>();
```

Prefer constructor injection. Use `GetRequiredService` only when there is no DI context.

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
| `BimLogManager` | Static facade. `Configure(dir, modules)` sets up per-module `BimLogger` instances; `GetLogger(name)` returns an NLog-style logger; `Shutdown()` flushes and disposes every writer. |
| `BimLogger` | Background-thread, thread-safe rolling file writer. 10 MB / day rotation, 31 archives retained, NLog-compatible layout (`{longdate} [{LEVEL}] {logger}: {message}{exception?newline+exception}`). |
| `BimLogProvider` | MEL `ILoggerProvider`; routes records to the per-module `BimLogger` selected from the category name. |
| `IBimLegacyLogger` | Minimal NLog-style logger surface used by the `Application` unhandled-exception hook (so we don't need to inject `ILogger` there). |

> The host wires everything up via
> `RevitBIMFusion.Infrastructure.DependencyInjection.LoggingExtensions.AddNLogLogging`
> — the method name and signature are preserved for backward compatibility.
> Records written from `ILogger<T>` (the standard MEL abstraction) keep
> working unchanged: the `BimLogProvider` is added to the MEL pipeline at
> startup, and category names like `ExportModule.*` / `WorkerBridge.*` are
> routed to their own files; everything else goes to `RevitBIMFusion.log`.
