# CommonUtils — AI Agent Guide

> Code conventions and priorities: [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md).

Shared infrastructure: logging and file utilities. Used by all modules.

> **`RevitCommand`, `ICommandHandler`, `CommandContext` were moved to [`RevitUtils.Commands`](../RevitUtils/AGENTS.md#commands).**
> `HandlerRegistry` stayed in `CommonUtils.Commands` — it is a plain `Func<Type, object>` resolver registry with no Revit API dependency, so it does not need to move. CommonUtils otherwise contains only Revit-free infrastructure code.

## Commands (`Commands/`)

| Class | Purpose |
|-------|---------|
| `HandlerRegistry` | Static resolver registry: `SetResolver(Func<Type, object>)` is called once by `AppServices.Initialize()`; `Resolve<T>()` is called by `RevitCommand<THandler>` to obtain the handler instance. No DI container involved. |

## File System (`FileSystem/`)

| Class | Purpose |
|-------|---------|
| `PathValidator` | `IsValidFilePath(path)` — filesystem path validity check |
| `PathNormalizer` | `SanitizeForLog`, `GetSafeFileName`, `GetAsciiSafeFileName` — cross-platform name/log normalization |
| `DirectoryLocator` | `GetBaseDirectory`, `EnsureCreated`, `IsColorEnabled`, `TryGetExportFolderName(commandText, out folderName)` — section export paths, directory creation, color-mode detection from section suffix, and the single `PDF`/`DWG`/`NWC`/`DATA` → subfolder-name table shared by `ExportModule.Core.ExportRequest` and `WorkerBridge.Commands.WorkerCommandHandler` |
| ~~`SectionColorResolver`~~ | **Merged into `DirectoryLocator`.** `IsColorEnabled()` moved directly to `DirectoryLocator`; the separate class no longer exists. |
| `SectionColorResolver` | Determines export color mode from the section directory found by `DirectoryLocator` |
| `FileCleaner` | `DeleteExistsFile`, `CleanupFiles` — best-effort file deletion |
| `ExplorerService` | Opens a folder in Explorer |
| `FileValidator` | `VerifyFileWithRetry(filePath, logger)` — bounded-retry check that a file was created on disk and is non-empty (waits for virtual-printer output). Rejects Windows device paths (`CON`, `PRN`, `COM1`, etc.). |

## Diagnostics (`Diagnostics/`)

| Class | Purpose |
|-------|---------|
| `ErrorCollector` | Generic StringBuilder-based error accumulator. `AddError(msg)` / `AddError(format, args)` (InvariantCulture), `HasErrors`, `Count`, `ToStringWithSummary(summary)`. No Revit dependencies — usable from any module. |

## Miscellaneous

| Class | Purpose |
|-------|---------|
| `StringHelper` | String utilities (`NormalizeLength`, `ReplaceInvalidChars`, `SimilarityTo`) |

## Logging (`Logging/`)

In-house file logger that replaces the previous external dependency. Works on
`net47`, `net48`, and `net8.0-windows7.0` from a single source tree.

| Type | Purpose |
|------|---------|
| `LogManager` | Static facade. `Configure(dir)` sets up the single file logger; `ResolveLogger()` returns it; `Shutdown()` releases it. |
| `BimLogger` | Simple synchronous, thread-safe file writer. Each record is appended and flushed immediately so logs are visible during a running Revit session. Uses a flat file layout (`{longdate} [{LEVEL}] {logger}: {message}{exception?newline+exception}`). |
| `BimMelLogger` | `ILogger` adapter routing one category's records to the single `BimLogger`. |
| `LoggerFactory` | `CreateLogger<T>()` returns one cached `ILogger<T>` per type (cached via a static generic field — no separate cache needed). `CreateLogger(string)` is for static classes that cannot be used as `ILogger<T>` categories. |

> The host wires everything up in `RevitBIMFusion.Infrastructure.AppServices.ConfigureLogging`.
> Records written from `ILogger<T>` (the standard MEL abstraction) keep
> working unchanged: `LoggerFactory` creates a `BimMelLogger` per category;
> every category is written to `RevitBIMFusion.log`.

## Wrapper-классы (обоснованные исключения)

В этом модуле есть один класс, формально подпадающий под запрет wrapper-классов ([CODESTYLEGUIDE.md → Code Quality](../CODESTYLEGUIDE.md#code-quality)), но оставленный по уважительной причине. **Не удалять, не «упрощать», не сливать** без отдельного решения.

| Класс | Файл | Причина | Помечать методы `// WHY:` |
|---|---|---|---|
| `LoggerFactory.LoggerAdapter<T>` | `Logging/LoggerFactory.cs` | **Обязательный MEL-адаптер `ILogger<T>`.** MEL не предоставляет дефолтной реализации `ILogger<T>` поверх `ILogger`, поэтому нужен явный адаптер. Все 3 метода — форвард в `_inner`. | `// WHY: обязательный MEL-адаптер ILogger<T> поверх ILogger` |

Полные правила — в [CODESTYLEGUIDE.md → Wrapper methods](../CODESTYLEGUIDE.md#wrapper-methods) и [CODESTYLEGUIDE.md → `// WHY:`-комментарии](../CODESTYLEGUIDE.md#why-комментарии-для-wrapper-методов-и-wrapper-классов).
