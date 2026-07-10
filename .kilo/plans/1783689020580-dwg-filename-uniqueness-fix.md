# Fix review findings for commit `c0db509` (filename-sanitizer unification)

## Context

Review of `HEAD` commit `c0db509` ("unify methods into `StringHelper.GetSafeFileName`") found two issues. `c0db509` is already committed; this plan fixes the findings on top of it.

### Finding 1 — CRITICAL (already fixed; verify + commit only)

`CommonUtils/Logging/LogManager.cs`: `c0db509` dropped `using CommonUtils.FileSystem;` while the file still calls `FileCleaner.CleanupFilesByAge(...)` (≈line 48) → `CS0103`, the commit does not compile on any TFM.

**Status:** The fix is **already present in the working tree** (`LogManager.cs:1`):
```csharp
using CommonUtils.FileSystem;
using CommonUtils.Helpers;
using Microsoft.Extensions.Logging;
```
Direct build evidence from this session: building without that `using` failed exactly with `CS0103: Имя "FileCleaner" не существует` at `LogManager.cs(48,86)`; with it, all three TFMs pass.
**Action:** Confirm it is present, then commit it as a `fix:` on top of `c0db509`. Prefer a **new commit** (do not rewrite history) unless `c0db509` is confirmed unpushed and amend is explicitly desired.

### Finding 2 — WARNING (the only source edit)

`ExportModule/Processors/DwgExportProcessor.cs`: DWG filenames use `sheet.SheetName` alone, and the new stricter `GetSafeFileName()` strips `, ; = { } [ ] ~` + control chars + trailing dots/spaces. The DWG path has **no uniqueness guard**, so two sheets whose names sanitize to the same string silently overwrite each other's `{name}.dwg`.

## Root-cause analysis (why only DWG, why localized here)

- `SheetModel.SheetName` = `NormalizeSheetName(viewSheet.Name)` = `viewSheet.Name.GetSafeFileName().NormalizeLength()`. `ViewSheet.Name` is **not** enforced unique in Revit (only sheet *numbers* are), so duplicate sanitized `SheetModel.SheetName` values are reachable. (Note: DWG re-sanitizes an already-sanitized name — idempotent, harmless.)
- **PDF is not affected:** `PrinterPdfProcessor.TryPrintSingleSheet` builds `{sheetNumber}-{sheetName}` temp files; the unique sheet number disambiguates.
- **IFC / NWC / DATA are not affected:** they export whole-document/3D-view output, not per-sheet files.
- Therefore DWG is the only sheet-name-keyed consumer vulnerable to the collision, so the fix is correctly **scoped to `DwgExportProcessor`**. Making `SheetModel.SheetName` unique upstream would change semantics for all consumers and is intentionally out of scope.

## Resolved decisions

1. **Strategy = suffix on collision** (confirmed with user). Keep `{sheetName}.dwg`; append `_2`, `_3`, … only when a base name is already taken in this run. Non-colliding sheets keep their exact sanitized names — **common case unchanged**. (Rejected alternative: switch to `{sheetNumber}-{sheetName}.dwg` like PDF — would eliminate collisions but change every DWG filename and may break consumers expecting `{sheetName}.dwg`.)
2. **Dedup scope = within a single DWG export run only.** A fresh `HashSet<string>` local to `ExportCore`. This is deliberate: a legitimate re-export of the same sheet (new content) must still overwrite its stale `{name}.dwg` (that is the intended `IsFreshOutputAvailable` freshness behavior). Only a **same-run, different-sheet** collision gets a suffix.
3. **Case-insensitive comparison** (`StringComparer.OrdinalIgnoreCase`): the Windows filesystem is case-insensitive, so `"Plan.dwg"` and `"PLAN.dwg"` collide on disk and must be deduped. Consequence: two sheets differing only by case (e.g. `"Plan"`, `"PLAN"`) become `"Plan.dwg"` and `"PLAN_2.dwg"` — they cannot coexist on Windows anyway.
4. **Thread safety:** `SheetExportService.ExportSheets` is a sequential `foreach` that `break`s on the first error (`ExportModule/Services/SheetExportService.cs:22-42`). A plain `HashSet` captured in the closure is safe — no lock needed.
5. **Empty-name edge:** pass `fallback: "Sheet"` (consistent with the ASCII callers) so a name that sanitizes to empty never yields a base-name-less `.dwg`.

## Implementation tasks (single file)

File: **`ExportModule/Processors/DwgExportProcessor.cs`**. No other files change.

### Task 1 — `ExportCore`: add per-run dedup set

Replace:
```csharp
        logger.LogInformation("DWG start: {File}, {Count} sheets", request.RevitFileName, sheets.Count);

        SheetExportBatchResult batch = sheetExportService.ExportSheets(sheets, sheet => TryExportSingleSheet(doc, sheet, request.ExportDirectory));
```
With:
```csharp
        logger.LogInformation("DWG start: {File}, {Count} sheets", request.RevitFileName, sheets.Count);

        // DWG-имя строится из имени листа после санитизации. Два листа, имена которых различаются
        // только вырезаемыми символами (`,`, `;`, `=`, завершающие точки, регистр), дают одно имя —
        // без дедупа второй молча перезапишет первый. Регистронезависимо: ФС Windows тоже такая.
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        SheetExportBatchResult batch = sheetExportService.ExportSheets(sheets, sheet => TryExportSingleSheet(doc, sheet, request.ExportDirectory, usedNames));
```

### Task 2 — `TryExportSingleSheet` + new `EnsureUniqueDwgName` helper

Replace the whole current method:
```csharp
    /// <summary>Экспортирует лист в DWG.</summary>
    private bool TryExportSingleSheet(Document doc, SheetModel sheet, string exportDir)
    {
        List<ElementId> sheetIds = [sheet.SheetId];
        string safeSheetName = sheet.SheetName.GetSafeFileName();
        string expectedFile = Path.Combine(exportDir, $"{safeSheetName}.dwg");

        // Revit пишет DWG не сразу.
        return FileValidator.Verify(() => doc.Export(exportDir, safeSheetName, sheetIds, _defaultDwgOptions), expectedFile, logger);
    }
```
With:
```csharp
    /// <summary>Экспортирует лист в DWG.</summary>
    private bool TryExportSingleSheet(Document doc, SheetModel sheet, string exportDir, HashSet<string> usedNames)
    {
        List<ElementId> sheetIds = [sheet.SheetId];

        // fallback "Sheet" исключает файл ".dwg" без имени, если имя листа целиком вырезалось.
        string baseName = sheet.SheetName.GetSafeFileName(fallback: "Sheet");
        string safeSheetName = EnsureUniqueDwgName(baseName, usedNames);

        string expectedFile = Path.Combine(exportDir, $"{safeSheetName}.dwg");

        // Revit пишет DWG не сразу.
        return FileValidator.Verify(() => doc.Export(exportDir, safeSheetName, sheetIds, _defaultDwgOptions), expectedFile, logger);
    }

    /// <summary>Гарантирует уникальность DWG-имени в пределах прогона: при коллизии добавляет _2, _3, … .</summary>
    private static string EnsureUniqueDwgName(string baseName, HashSet<string> usedNames)
    {
        if (usedNames.Add(baseName))
        {
            return baseName;
        }

        int suffix = 2;
        string candidate;
        do
        {
            candidate = $"{baseName}_{suffix++}";
        }
        while (!usedNames.Add(candidate));

        return candidate;
    }
```

## Behavioral change (flag in commit message)

Only the rare collision case changes output: two sheets sanitizing to the same name now produce `A B.dwg` + `A B_2.dwg` instead of one silently overwriting the other. Sheets with fully-stripped names now yield `Sheet.dwg` instead of `.dwg`. Non-colliding sheets are byte-for-byte unchanged. Consumers keying on exact DWG filenames (`ExportRequest.IsFreshOutputAvailable`) will see suffixed names as fresh once; this only happens when a real collision occurs.

## Validation

- No unit-test project; verification is compile + reasoning.
- Build all three configs (`/build-all-revit`: `Debug.R19` net47 → `Debug.R23` net48 → `Debug.R26` net8.0-windows7.0). Note: `TargetFramework` is conditional on `$(Configuration)`, so a single `dotnet restore` only populates one TFM — build each config **without** `--no-restore` (or `dotnet restore --configuration Debug.RXX` per config) to avoid `NETSDK1005`.
- Sanity-reason the inputs:
  - `"A, B"` and `"A; B"` in one run → `A B.dwg` + `A B_2.dwg` (no overwrite).
  - `"Plan"` and `"PLAN"` in one run → `Plan.dwg` + `PLAN_2.dwg` (case-insensitive dedup).
  - name `",;="` → base `"Sheet"` → `Sheet.dwg` (not `.dwg`).
  - single normal sheet `"Floor Plan"` → `Floor Plan.dwg` (unchanged).
- Confirm `LogManager.cs:1` still has `using CommonUtils.FileSystem;` (Finding 1) and the build is green.

## Out of scope

- Changing `StringHelper.GetSafeFileName` (correct as-is).
- Making `SheetModel.SheetName` unique upstream (would affect all consumers).
- PDF / log / sheet-display-name paths (already correct: PDF uses sheet number; others accept empty results).
- Adding a test project (none exists).
- Deciding amend-vs-new-commit for Finding 1 (git workflow at implementation time; default = new `fix:` commit).
