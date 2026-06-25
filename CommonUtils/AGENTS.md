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
| `PathHelper` | Path normalization, cross-platform separators, section-name resolution, and directory operations (`EnsureDirectory`, `EnsureCreated`) |
| `ExplorerService` | Opens a folder in Explorer |
| `FileValidator` | `VerifyFileWithRetry(filePath, logger)` — bounded-retry check that a file was created on disk and is non-empty (waits for virtual-printer output). Rejects Windows device paths (`CON`, `PRN`, `COM1`, etc.). |
| `SectionColorResolver` | Resolves BIM section names/codes to export color mode: AR/AS/APT and MEP sections print in color; KJ/KR/KG print black-line. Handles Latin and Cyrillic section codes. |

## Diagnostics (`Diagnostics/`)

| Class | Purpose |
|-------|---------|
| `ErrorCollector` | Generic StringBuilder-based error accumulator. `AddError(msg)` / `AddError(format, args)` (InvariantCulture), `HasErrors`, `Count`, `ToStringWithSummary(summary)`. No Revit dependencies — usable from any module. |

## Miscellaneous

| Class | Purpose |
|-------|---------|
| `StringHelper` | String utilities (`NormalizeLength`, `ReplaceInvalidChars`, `SimilarityTo`, `FuzzyFirstOrDefault`) |

## Logging (`Logging/`)

In-house file logger that replaces the previous NLog dependency. Works on
`net47`, `net48`, and `net8.0-windows7.0` from a single source tree.

| Type | Purpose |
|------|---------|
| `BimLogManager` | Static facade. `Configure(dir, modules)` sets up per-module `BimLogger` instances; `GetLogger(name)` returns an NLog-style logger; `Shutdown()` disposes every logger. |
| `BimLogger` | Simple synchronous, thread-safe file writer. Each record is appended and flushed immediately so logs are visible during a running Revit session. Uses NLog-compatible layout (`{longdate} [{LEVEL}] {logger}: {message}{exception?newline+exception}`). |
| `BimLogProvider` | MEL `ILoggerProvider`; routes records to the per-module `BimLogger` selected from the category name. |
| `AppLoggerFactory` | Static facade over `ILoggerFactory`. `Initialize(writeToDebug, minLevel)` wires `BimLogProvider`; `CreateLogger<T>()` is what `AppServices` and handlers call to get an `ILogger<T>`. |
| `IBimLegacyLogger` | Minimal NLog-style logger surface used by the `Application` unhandled-exception hook (so we don't need to inject `ILogger` there). |

> The host wires everything up in `RevitBIMFusion.Infrastructure.AppServices.ConfigureLogging`.
> Records written from `ILogger<T>` (the standard MEL abstraction) keep
> working unchanged: `AppLoggerFactory` creates loggers backed by `BimLogProvider`,
> and category names like `ExportModule.*` / `WorkerBridge.*` are routed to their
> own files; everything else goes to `RevitBIMFusion.log`.

## Wrapper-классы (обоснованные исключения)

В этом модуле есть два класса, формально подпадающих под запрет wrapper-классов ([CODESTYLEGUIDE.md → Code Quality](../CODESTYLEGUIDE.md#code-quality)), но оставленных по уважительной причине. **Не удалять, не «упрощать», не сливать** без отдельного решения.

| Класс | Файл | Причина | Помечать методы `// WHY:` |
|---|---|---|---|
| `BimLogManager.BimLegacyLogger` | `Logging/BimLogManager.cs:136-186` | **Контракт `IBimLegacyLogger`.** Класс реализует 9-методный NLog-style интерфейс, чтобы хук необработанных исключений в `Application` и `AppServices` мог вызывать `logger.Error(ex, "...")` без зависимости от MEL (MEL не работает на `AppDomain.UnhandledException` без явной регистрации). Каждый из 9 методов — форвард в `Write(level, message, args, exception)`. | `// WHY: контракт IBimLegacyLogger (NLog-совместимая поверхность для хука необработанных исключений)` |
| `AppLoggerFactory.LoggerAdapter<T>` | `Logging/AppLoggerFactory.cs:45-61` | **Обязательный MEL-адаптер `ILogger<T>`.** MEL не предоставляет дефолтной реализации `ILogger<T>` поверх `ILogger`, поэтому нужен явный адаптер. Все 3 метода — форвард в `_inner`. | `// WHY: обязательный MEL-адаптер ILogger<T> поверх ILogger (BimLogProvider не отдаёт generic)` |

Полные правила — в [CODESTYLEGUIDE.md → Wrapper methods](../CODESTYLEGUIDE.md#wrapper-methods) и [CODESTYLEGUIDE.md → `// WHY:`-комментарии](../CODESTYLEGUIDE.md#why-комментарии-для-wrapper-методов-и-wrapper-классов).
