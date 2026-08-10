# CommonUtils — AI Agent Guide

> [`STYLEGUIDE.md`](../STYLEGUIDE.md)

Revit-free infra: logging, filesystem, diagnostics. `HandlerRegistry` here (no Revit dep).

## Commands

| Class | Purpose |
|-------|---------|
| `HandlerRegistry` | `SetResolver` / `Resolve<T>` — host resolver, no DI container |

## FileSystem

| Class | Purpose |
|-------|---------|
| `PathValidator` | Path validity |
| `PathNormalizer` | `SanitizeForLog` |
| `DirectoryLocator` | Export section paths (`PDF`/`DWG`/`NWC`/`IFC`/`DATA`), dir creation |
| `FileCleaner` | Delete + age-based cleanup |
| `FileValidator` | `VerifyFileWithRetry` — exists, non-empty, unlocked |
| `FileHelper` | Move temp file → destination dir (overwrite) |

## Diagnostics / Helpers

| Class | Purpose |
|-------|---------|
| `ErrorCollector` | StringBuilder error accumulator |
| `StringHelper` | `GetSafeFileName`, `NormalizeLength` |
| `ErrorFormatter` | `FormatUserError` — exception → `{полный путь}: {категория} — {причина}`; `WithFilePath` — префикс пути к `.rvt` |

## Logging

| Type | Purpose |
|------|---------|
| `LogManager` | `Initialize(revitFileName, commandText)` → `Logs/{CommandText}/{RevitFileName} {CommandText}.log`; `Shutdown()` |
| `AppLogger` | Sync append-per-record file writer |
| `AppLoggerAdapter` | `ILogger` → `AppLogger` |
| `LoggerFactory` | `CreateLogger<T>()` cached per type |

Wired in `AppServices`. Startup log: `RevitBIMFusion.log`.

## Wrapper exception

`LoggerFactory.LoggerAdapter<T>` — обязательный MEL-адаптер `ILogger<T>`. `// WHY:` required. See [`STYLEGUIDE.md`](../STYLEGUIDE.md).
