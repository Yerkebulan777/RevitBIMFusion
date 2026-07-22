# CommonUtils — AI Agent Guide

> Code conventions and priorities: [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md).

Shared infra: logging + file utils. Used by all modules.

> **`RevitCommand`, `ICommandHandler`, `CommandContext` moved to [`RevitUtils.Commands`](../RevitUtils/AGENTS.md#commands).**
> `HandlerRegistry` stays in `CommonUtils.Commands` — plain `Func<Type, object>` resolver registry, no Revit API dep. CommonUtils: Revit-free infra only.

## Commands (`Commands/`)

| Class | Purpose |
|-------|---------|
| `HandlerRegistry` | Static resolver registry: `SetResolver(Func<Type, object>)` called once by `AppServices.Initialize()`; `Resolve<T>()` called by `RevitCommand<THandler>` to get handler instance. No DI container. |

## File System (`FileSystem/`)

| Class | Purpose |
|-------|---------|
| `PathValidator` | `IsValidFilePath(path)` — path validity check |
| `PathNormalizer` | `SanitizeForLog` — cross-platform path/log normalization |
| `DirectoryLocator` | Section export paths, dir creation, color-mode detection, shared `PDF`/`DWG`/`NWC`/`IFC`/`DATA` folder map |
| `FileCleaner` | `DeleteExistsFile`, `CleanupFilesByAge` — best-effort file delete + age-based log cleanup |
| `FileValidator` | `Verify`, `VerifyFileWithRetry` — bounded retry until output file exists, non-empty, not locked |

## Diagnostics (`Diagnostics/`)

| Class | Purpose |
|-------|---------|
| `ErrorCollector` | Generic StringBuilder error accumulator. `AddError(msg)` / `AddError(format, args)` (InvariantCulture), `HasErrors`, `Count`, `ToStringWithSummary(summary)`. No Revit deps — usable anywhere. |

## Helpers (`Helpers/`)

| Class | Purpose |
|-------|---------|
| `StringHelper` | String utils (`NormalizeLength`, `GetSafeFileName`, `SimilarityTo`); Levenshtein for user-entered Revit view names. `GetSafeFileName` unifies the old `ReplaceInvalidChars`/`GetSafeFileName`/`GetAsciiSafeFileName`. |

## Logging (`Logging/`)

In-house file logger for `net47`, `net48`, `net8.0-windows7.0`.

| Type | Purpose |
|------|---------|
| `LogManager` | Static facade. `Initialize(revitFileName, commandText)` switches all categories to `Logs/{CommandText}/{RevitFileName} {CommandText}.log`; `ResolveLogger()` returns `AppLogger`; `Shutdown()` releases the logger. |
| `AppLogger` | Synchronous thread-safe file writer (`CommonUtils.Logging` backend). Each record appended + flushed immediately — logs visible during live Revit session. Flat layout: `{longdate} [{LEVEL}] {logger}: {message}{exception?newline+exception}`. |
| `AppLoggerAdapter` | `ILogger` adapter routing one category's records to single `AppLogger`. |
| `LoggerFactory` | `CreateLogger<T>()` returns cached `ILogger<T>` per type (static generic field). `CreateLogger(string)` for static classes that cannot be used as `ILogger<T>` categories. |

> Host wires in `RevitBIMFusion.Infrastructure.AppServices`.
> `ILogger<T>` records work unchanged: `LoggerFactory` creates `AppLoggerAdapter` per category; all written through `AppLogger` to `RevitBIMFusion.log`.

## Wrapper-классы (обоснованные исключения)

Один класс формально нарушает запрет wrapper-классов ([CODESTYLEGUIDE.md → Code Quality](../CODESTYLEGUIDE.md#code-quality)), но оставлен по уважительной причине. **Не удалять, не «упрощать», не сливать** без отдельного решения.

| Класс | Файл | Причина | Помечать методы `// WHY:` |
|---|---|---|---|
| `LoggerFactory.LoggerAdapter<T>` | `Logging/LoggerFactory.cs` | **Обязательный MEL-адаптер `ILogger<T>`.** MEL не даёт дефолтной реализации `ILogger<T>` поверх `ILogger` — нужен явный адаптер. Все 3 метода — форвард в `_inner`. | `// WHY: обязательный MEL-адаптер ILogger<T> поверх ILogger` |

Полные правила — [CODESTYLEGUIDE.md → Wrapper methods](../CODESTYLEGUIDE.md#wrapper-methods) и [CODESTYLEGUIDE.md → `// WHY:`-комментарии](../CODESTYLEGUIDE.md#why-комментарии-для-wrapper-методов-и-wrapper-классов).