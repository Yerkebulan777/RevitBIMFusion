# Unified Temporary Cleanup Policy Design

## Goal

One rule for every exporter and related export plumbing:

> Failure to delete temporary files or directories must never turn a successful main operation into Failure, and must never replace the original Failure with a cleanup exception.

All such cleanup goes through `CommonUtils.FileSystem.FileCleaner`.

## Scope

**In scope**

- Temp-directory cleanup after PDF/DWG export (`PrinterPdfProcessor`, `DwgExportProcessor`).
- Temp-file cleanup after FOP export (`ProjectParameterFopExporter`).
- Hardening `FileCleaner.TryDeleteDirectory` so no checked filesystem failure escapes.
- Documentation of the invariant (`Docs/Export.md`, `CommonUtils/AGENTS.md`; FOP note where cleanup is described).

**Out of scope**

- NWC `CleanupFailedExport` (Revit view element, not a filesystem temp).
- Age-based log cleanup (`CleanupFilesByAge`).
- Changing retry bounds/delays of `TryDeleteDirectory` (keep current 500 ms × 5).
- Precondition/rollback deletes of **final output** paths (`PdfFilesMerger`, `SheetPrintHelper`, `FileHelper` overwrite) — already non-throwing via `DeleteExistsFile`; default `LogLevel.Error` stays (failed clear of destination is a real write risk, not post-success temp cleanup).
- Test fixture teardown that uses `File.Delete` inside unit tests.

## Current behavior

| Call site | Today | Gap |
|-----------|--------|-----|
| PDF / DWG `finally` | `FileCleaner.TryDeleteDirectory` | Already best-effort for `IOException`; `UnauthorizedAccessException` can still escape |
| `ProjectParameterFopExporter` `finally` | Raw `File.Delete` after `File.Exists` | Exception can mask successful FOP write/copy |
| Worker TaskFile delete | `DeleteExistsFile(..., Warning)` | Compliant |
| Log discard / age cleanup | `FileCleaner` | Compliant for throw policy; not temp-export |
| Merge/print/move overwrite | `DeleteExistsFile` (default Error) | Not temp-after-success |

Related prior work: [`2026-09-03-dwg-temp-cleanup-design.md`](2026-09-03-dwg-temp-cleanup-design.md) introduced `TryDeleteDirectory` for DWG; this spec generalizes the same rule to all exporters.

## Chosen design

### Invariant

1. Temp cleanup runs in `finally` (or equivalent always-run path) after the main result is already decided.
2. Cleanup never rethrows. Callers do not wrap cleanup in try/catch that maps to `Failure`.
3. Cleanup failure logs **Warning** (technical), never flips Success → Failure and never replaces an existing Failure message.

### `FileCleaner`

1. **`TryDeleteDirectory`** — catch `UnauthorizedAccessException` the same way as `IOException` (retry loop, Warning each failed attempt, return `false` after exhaustion). Still no throw to the caller.
2. **`DeleteExistsFile`** — already non-throwing for `IOException` / `UnauthorizedAccessException`. For **temporary** files after a successful (or already-failed) main op, callers pass `LogLevel.Warning` (same pattern as TaskFile deletion). Do not add a second API unless a call site cannot express intent with the existing overload.
3. No raw `File.Delete` / `Directory.Delete` for product cleanup outside `FileCleaner` (tests excluded).

### Call-site changes

| Call site | Change |
|-----------|--------|
| `PrinterPdfProcessor` / `DwgExportProcessor` | Keep `TryDeleteDirectory`; benefit from UnauthorizedAccess catch |
| `ProjectParameterFopExporter` | Replace `File.Exists` + `File.Delete` with `FileCleaner.DeleteExistsFile(temporaryPath, logger, LogLevel.Warning)` |
| Worker / LogManager / XmlIo | No semantic change |
| PdfFilesMerger / SheetPrintHelper / FileHelper | No change (output precondition/rollback) |

### Docs

Same change set:

- `Docs/Export.md` — state the global temp-cleanup invariant once (sheet temp dirs already mention `FileCleaner`; make the Success/Failure rule explicit for all exporters).
- `CommonUtils/AGENTS.md` — one line under `FileCleaner`: temp cleanup is best-effort Warning; never fails the command.
- FOP: short note in `Docs/Architecture.md` (ProjectParametersExportModule) that `.tmp` cleanup uses `FileCleaner` and does not fail a successful export.

## Explicit non-goals

- New `CleanupTemp*` wrapper API or `IDisposable` TempWorkspace.
- Changing PDF printer `ResetToDefaults` handling (already Warning in `finally`).
- Changing ResultFile / Worker kill semantics.
- Deleting leftover `%TEMP%/RBF-*` from older runs (GUID uniqueness already isolates runs).

## Verification

- Existing `FileCleanerTests`: still pass; add coverage that `UnauthorizedAccessException` (or equivalent locked/denied path already used in tests) does not throw and returns `false` with Warning.
- FOP path: after successful write+copy, a locked/unreadable `.tmp` does not throw out of `Export` (unit test with a stubbed delete failure if practical; otherwise assert call site uses `DeleteExistsFile` and rely on `FileCleaner` tests).
- Manual: successful PDF/DWG still Success when temp dir is briefly locked; log shows Warning only.
