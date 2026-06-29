# Utility and Export Cleanup Design

## Goal

Simplify the production `Worker → Export` path and its shared utilities without changing export behavior or breaking the stable `RevitUtils` API.

## Baseline

- The repository contains 83 C# files and 7,301 lines.
- `Debug.R26` builds successfully with four nullable warnings.
- Repository-wide `dotnet format --verify-no-changes` currently fails because of pre-existing line-ending and whitespace drift.
- `RevitUtils` is a compatibility layer for Revit 2019–2026; its public files and APIs must remain available.

## Approach

Apply small changes by responsibility and validate every changed symbol with GitNexus before editing. Reuse the current module boundaries:

- Revit-free reusable mechanics stay in `CommonUtils`.
- Revit API compatibility helpers stay in `RevitUtils`.
- Export orchestration stays in `ExportModule.Processors`.
- Reusable export mechanics stay in `ExportModule.Services`.

No new dependency, utility facade, factory, interface, or configuration option will be added.

## First Implementation Cycle

### CommonUtils

- Remove the unused logger-category parameter from `LogManager.ResolveLogger` and its delegate chain.
- Make `BimLogger`'s validated file path non-nullable.
- Fix the nullable filename projection in `FileValidator`.
- Simplify `DirectoryLocator.EnsureCreated` by relying on idempotent `Directory.CreateDirectory`.

### ExportModule

- Compute each sheet export directory once in `SheetProcessorBase.Execute`.
- Pass that directory to `ExportCore`; `DwgExportProcessor` and `PrinterPdfProcessor` must not recompute it.
- Keep `SheetExportService` stateless by storing `ErrorCollector` inside `ExportSheets` and passing it to the private per-sheet operation.

### Host and RevitUtils

- Inline the single-use `AppServices.HookUnhandledExceptions` forwarding method.
- Remove the unused private `IsKnown` value from `RevitDialogHandler`'s dialog decision.
- Fix the existing nullable warning in `SheetModelHelper` without changing its public API.

## Explicitly Preserved

- `WorkerAvailability`: required by the Revit external-command contract.
- `LoggerFactory.LoggerAdapter<T>`: required by the MEL `ILogger<T>` contract.
- `IBimTaskExecutor`: required as the cross-project dependency seam between WorkerBridge and the host.
- Public `RevitUtils` helpers, including currently unused compatibility APIs.
- Existing output paths, XML contracts, export results, logging destinations, and Revit command behavior.

## Deferred Cycles

Large `RevitUtils` helper files, long PDF-processing parameter lists, and historical formatting drift will be handled separately. Combining them with the first cycle would make regression attribution harder and would create a large non-functional diff.

## Validation

1. Run GitNexus upstream impact analysis before every symbol change.
2. Warn before editing any HIGH or CRITICAL-risk symbol.
3. Format only changed files.
4. Build `Debug.R19`, `Debug.R23`, and `Debug.R26`.
5. Run GitNexus `detect_changes` against `master`.
6. Confirm the final diff contains only the approved cleanup and required documentation updates.
