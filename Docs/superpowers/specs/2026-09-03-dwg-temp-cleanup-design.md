# DWG Temporary Directory Cleanup Design

## Goal

Prevent a transient lock in the per-export temporary directory from replacing the real DWG export result.

## Current behavior

`DwgExportProcessor.ExportCore` creates a unique `%TEMP%/RBF-{GUID}` directory and deletes it in `finally`. A failed DWG validation returns an export failure from the `try` block, but a locked generated asset can make `Directory.Delete(..., recursive: true)` throw in `finally`. That thrown exception then masks the original export failure.

## Chosen design

Replace the direct cleanup call with a bounded, best-effort cleanup operation.

- Wait briefly and retry deletion a small, fixed number of times to allow Revit or another transient reader to release generated assets.
- If deletion succeeds, preserve the existing behavior.
- If every attempt fails because the directory or one of its files remains locked, write a technical warning containing the retained directory and the final exception.
- Do not rethrow the cleanup exception. It must not alter the export result, its user-facing message, or the Worker ResultFile status.
- After cleanup completes or is abandoned, return the pre-existing `ExportResult.Failure` unchanged. For this incident the Worker must report the DWG batch failure and `Sheet '9': export failed`, not the locked JPG cleanup failure.
- Leave the retained unique temporary directory for later inspection. It cannot collide with later exports because the existing GUID naming is per run.

Adjust the shared file-readiness check without changing its retry bounds:

- Read file metadata first on each attempt.
- If the file is missing or its length is zero, wait for the next attempt without opening it.
- Only when its length is nonzero, perform the existing read-access check before accepting the file as ready.
- Treat metadata races and access failures as retryable; do not show either as a user-facing error during the retry period.

## Explicit non-goals

- Do not modify or remove the raster image from the Revit model.
- Do not automatically rerun `Document.Export`; repeating a failed export can create extra artifacts and does not identify the locking process.
- Do not change the number of attempts or the retry interval for DWG file validation.

## Verification

Tests cover both a successful cleanup and a simulated locked-directory cleanup failure. In the failure case, the caller's export failure remains the result and no exception escapes cleanup. A manual DWG export confirms that a retained temporary directory is reported only in the technical log, not as the task's final error.
