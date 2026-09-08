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
| `DirectoryLocator` | Export section paths (`PDF`/`DWG`/`NWC`/`IFC`/`DATA`), `GetBaseDirectory` (+ `subfolder`), dir creation |
| `FileCleaner` | Delete + age-based cleanup; temp cleanup best-effort (`DeleteExistsFile`/`TryDeleteDirectory`, Warning) — never fails the command |
| `FileValidator` | `VerifyFileWithRetry` — exists, non-empty, unlocked |
| `OutputFreshness` | Output newer than source and within max age; directory skip — all files matching a pattern |
| `FileHelper` | Move temp file → destination dir (overwrite) |

## Diagnostics / Helpers

| Class | Purpose |
|-------|---------|
| `ErrorCollector` | StringBuilder error accumulator |
| `StringHelper` | `BuildSheetExportName` (`Лист-{секция}-{№} - {Имя}`), `GetSafeFileName`, `NormalizeLength` |
| `ErrorFormatter` | `FormatUserError` — exception → `{full path}: {category} — {reason}`; `WithFilePath` — `.rvt` path prefix |

## Logging

| Type | Purpose |
|------|---------|
| `LogManager` | `Initialize(revitFileName, commandText)` → `Logs/{CommandText}/{RevitFileName} {CommandText}.log`; `Shutdown()`; `ShutdownAndDiscardIfClean()` — Worker: deletes current per-task log if there were no ERR/FTL |
| `AppLogger` | Sync append-per-record file writer |
| `LoggerFactory` | `CreateLogger<T>()` and category loggers without DI |

Wired in `AppServices`. Startup log: `RevitBIMFusion.log`.
