# DWG Temporary Cleanup Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Preserve the original DWG export failure when cleanup of its unique temporary directory is delayed by a locked generated file.

**Architecture:** `FileValidator` will inspect file length before requesting exclusive read access, so a zero-byte output is only retried. `FileCleaner` will provide a bounded, non-throwing directory cleanup operation used by the DWG processor's `finally` block.

**Tech Stack:** C#, .NET Framework 4.7/4.8 and .NET 8; xUnit; Microsoft.Extensions.Logging abstractions.

**Spec:** `Docs/superpowers/specs/2026-09-03-dwg-temp-cleanup-design.md`

## Global Constraints

- Preserve the existing 500 attempts and 500 ms retry interval for file readiness.
- Wait 1 second before temporary-directory cleanup; use three bounded deletion attempts.
- A cleanup failure is a technical warning only and must not change `ExportResult` or the Worker ResultFile.
- Do not change the Revit model, rerun `Document.Export`, or alter the unique `RBF-{GUID}` temporary path convention.

---

### Task 1: File readiness checks

**Files:**
- Modify: `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj`
- Create: `AutoDimensionModule.Tests/FileValidatorTests.cs`
- Modify: `CommonUtils/FileSystem/FileValidator.cs`

**Interfaces:**
- Produces: `FileValidator.IsFileReady(string filePath, ILogger logger)` for one-attempt readiness evaluation.
- Preserves: `FileValidator.VerifyFileWithRetry(string filePath, ILogger logger)` public API and retry bounds.

- [x] Write tests proving a zero-byte file is not ready without an access-warning log and a nonzero locked file is not ready with an access-warning log.
- [x] Run `dotnet test AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj --no-restore`; confirmed compilation failure because `IsFileReady` does not exist.
- [x] Add the smallest `IsFileReady` helper: inspect `FileInfo.Length` first; open only nonzero files with the existing exclusive-read check; keep `IOException` retryable.
- [x] Make `VerifyFileWithRetry` call the helper without altering its 500 × 500 ms limit.
- [x] Re-run the focused tests; 2 passing validator tests.

### Task 2: Best-effort DWG temporary cleanup

**Files:**
- Create: `AutoDimensionModule.Tests/FileCleanerTests.cs`
- Modify: `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj`
- Modify: `CommonUtils/FileSystem/FileCleaner.cs`
- Modify: `DrawingExportModule/Processors/DwgExportProcessor.cs`

**Interfaces:**
- Produces: `FileCleaner.TryDeleteDirectory(string directory, ILogger logger)` returning `true` only when the directory is deleted.
- Consumes: `DwgExportProcessor.ExportCore` `finally` cleanup boundary.

- [x] Write tests proving an unlocked directory is deleted and a locked child file produces `false` and a warning instead of an exception.
- [x] Run focused cleanup tests; confirmed compilation failure because `TryDeleteDirectory` does not exist.
- [x] Implement one-second initial wait and at most three `Directory.Delete(directory, recursive: true)` attempts. Catch only `IOException`, log one warning after the final failure, and return `false`.
- [x] Replace the direct `Directory.Delete` call in DWG `finally` with `FileCleaner.TryDeleteDirectory(tempDir, logger)`.
- [x] Run focused tests; 4 passing tests. The full project has four reproducible, unrelated `TextLayoutShortGroups` failures; no changed file participates in that test path.

### Task 3: Cross-target verification

**Files:**
- Modify: none.

- [x] Build the affected projects for `Debug.R19`, `Debug.R23`, and `Debug.R26`.
- [x] Run `git diff --check` and GitNexus `detect_changes` before committing; the staged scope is FileSystem, DWG export, tests, and this plan.
- [ ] Commit source and test changes only after the checks show the expected FileSystem and DWG-export scope.
