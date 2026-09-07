# Unified Temporary Cleanup Policy Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make every exporter’s temporary filesystem cleanup best-effort through `FileCleaner`, so cleanup failures never change Success/Failure of the main operation.

**Architecture:** Harden `FileCleaner.TryDeleteDirectory` to swallow `UnauthorizedAccessException` like `IOException`. Switch FOP’s raw `File.Delete` to `DeleteExistsFile(..., Warning)`. Document the invariant; PDF/DWG already call `TryDeleteDirectory` and need no call-site logic change.

**Tech Stack:** C#; CommonUtils (net47/net48/net8); xUnit `AutoDimensionModule.Tests` (net8.0); Microsoft.Extensions.Logging.

**Spec:** `Docs/superpowers/specs/2026-09-07-unified-temp-cleanup-policy-design.md`

## Global Constraints

- Temp cleanup never rethrows and never flips Success → Failure or masks an existing Failure.
- Temp cleanup failure logs **Warning**, not Error.
- Do not change `TryDeleteDirectory` retry bounds: initial `Thread.Sleep(500)`, then up to **5** `Directory.Delete` attempts with **500 ms** between failures.
- Do not change PdfFilesMerger / SheetPrintHelper / FileHelper output precondition/rollback deletes (keep default `LogLevel.Error`).
- Do not change NWC `CleanupFailedExport`, age-based log cleanup, or Worker ResultFile semantics.
- No new `CleanupTemp*` API and no TempWorkspace/`IDisposable` wrapper.
- Cross-version: build `Debug.R23` locally for verification; R19/R26 when touching shared `FileCleaner`.

## File map

| File | Role |
|------|------|
| `CommonUtils/FileSystem/FileCleaner.cs` | Shared best-effort delete (file + directory) |
| `AutoDimensionModule.Tests/FileCleanerTests.cs` | net8 tests for directory cleanup |
| `ProjectParametersExportModule/Services/ProjectParameterFopExporter.cs` | FOP write via `.tmp` then copy |
| `Docs/Export.md` | Export algorithm / temp invariant |
| `CommonUtils/AGENTS.md` | FileCleaner one-liner |
| `Docs/Architecture.md` | FOP module note |

PDF/DWG processors already call `TryDeleteDirectory` — no edits unless a compile break appears.

---

### Task 1: Harden `TryDeleteDirectory` + tests

**Files:**
- Modify: `AutoDimensionModule.Tests/FileCleanerTests.cs`
- Modify: `CommonUtils/FileSystem/FileCleaner.cs`

**Interfaces:**
- Preserves: `public static bool TryDeleteDirectory(string directory, ILogger logger)`
- Consumes: existing `TestLogger` (`AutoDimensionModule.Tests/TestLogger.cs`)
- Behavior change: `UnauthorizedAccessException` is retried/logged like `IOException`; still returns `false` and never throws

- [x] **Step 1: Add failing test for read-only child (UnauthorizedAccess path)**

Append to `FileCleanerTests.cs`:

```csharp
[Fact]
public void TryDeleteDirectoryDoesNotThrowWhenChildIsReadOnly()
{
    string directory = CreateTemporaryDirectory();
    string filePath = Path.Combine(directory, "readonly.tmp");
    File.WriteAllText(filePath, "x");
    File.SetAttributes(filePath, FileAttributes.ReadOnly);
    var logger = new TestLogger();

    try
    {
        bool deleted = FileCleaner.TryDeleteDirectory(directory, logger);

        Assert.False(deleted);
        Assert.True(Directory.Exists(directory));
        Assert.Contains(LogLevel.Warning, logger.Levels);
    }
    finally
    {
        File.SetAttributes(filePath, FileAttributes.Normal);
        Directory.Delete(directory, recursive: true);
    }
}
```

If on the agent’s OS `Directory.Delete` succeeds despite `ReadOnly` (rare), skip asserting `deleted == false` and instead assert the call completed without exception and either deleted or logged Warning — but prefer the assertions above; on Windows they match current BCL behavior.

- [x] **Step 2: Run the new test (expect fail or incomplete catch)**

Run:

```powershell
dotnet test AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj --filter "FullyQualifiedName~FileCleanerTests.TryDeleteDirectoryDoesNotThrowWhenChildIsReadOnly"
```

Expected before the catch fix: either an **unhandled `UnauthorizedAccessException`** escaping the test, or (if only `IOException` is thrown on this machine) the locked-file test already covers the policy — still implement the catch so both exception types are handled.

- [x] **Step 3: Catch `UnauthorizedAccessException` in `TryDeleteDirectory`**

Replace the loop body in `CommonUtils/FileSystem/FileCleaner.cs` so both exceptions share one handler:

```csharp
public static bool TryDeleteDirectory(string directory, ILogger logger)
{
    const int delayMs = 500;
    const int maxAttempts = 5;

    Thread.Sleep(delayMs);

    for (int attempt = 0; attempt < maxAttempts; attempt++)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Temporary directory cleanup failed: {Directory}", directory);
            Thread.Sleep(delayMs);
        }
    }

    return false;
}
```

Do not change delays, attempt count, or log message template.

- [x] **Step 4: Re-run FileCleaner tests**

Run:

```powershell
dotnet test AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj --filter "FullyQualifiedName~FileCleanerTests"
```

Expected: all `FileCleanerTests` **PASS** (existing unlocked + locked + new read-only).

- [ ] **Step 5: Commit** (only if the user asked to commit)

```powershell
git add CommonUtils/FileSystem/FileCleaner.cs AutoDimensionModule.Tests/FileCleanerTests.cs
git commit -m "fix(filesystem): не пробрасывать UnauthorizedAccess из TryDeleteDirectory"
```

---

### Task 2: FOP temp cleanup via `FileCleaner`

**Files:**
- Modify: `ProjectParametersExportModule/Services/ProjectParameterFopExporter.cs`
- Modify: `ProjectParametersExportModule/ProjectParametersExportModule.csproj` (add `ProjectReference` to `CommonUtils` — module had no FileCleaner dependency)

**Interfaces:**
- Consumes: `FileCleaner.DeleteExistsFile(string filePath, ILogger? logger = null, LogLevel failureLevel = LogLevel.Error)`
- Call: `FileCleaner.DeleteExistsFile(temporaryPath, logger, LogLevel.Warning)` in `finally`
- Produces: successful `Export` no longer throws if `.tmp` delete fails

- [x] **Step 1: Replace raw delete in `finally`**

In `ProjectParameterFopExporter.cs`:

1. Add `using CommonUtils.FileSystem;`
2. Replace the `finally` block:

```csharp
finally
{
    FileCleaner.DeleteExistsFile(temporaryPath, logger, LogLevel.Warning);
}
```

Remove the `File.Exists` guard — `File.Delete` / `DeleteExistsFile` already no-op on missing files.

Full `Export` try/finally should look like:

```csharp
try
{
    File.WriteAllText(temporaryPath, FopSerializer.Serialize(definitions), FopSerializer.FileEncoding);
    FopFileValidator.EnsureReadable(application, temporaryPath);
    File.Copy(temporaryPath, filePath, overwrite: true);
}
finally
{
    FileCleaner.DeleteExistsFile(temporaryPath, logger, LogLevel.Warning);
}
```

No new unit test for the Revit-bound exporter (not linked in net8 tests). Rely on `FileCleaner` tests for non-throwing delete.

- [x] **Step 2: Build host / module for working Revit config**

Run:

```powershell
dotnet build RevitBIMFusion/RevitBIMFusion.csproj -c "Debug.R23" --no-restore
```

If restore is needed, drop `--no-restore`. Expected: **0 errors**.

- [ ] **Step 3: Commit** (only if the user asked to commit)

```powershell
git add ProjectParametersExportModule/Services/ProjectParameterFopExporter.cs
git commit -m "fix(fop): чистить .tmp через FileCleaner без срыва успеха"
```

---

### Task 3: Document the invariant

**Files:**
- Modify: `Docs/Export.md`
- Modify: `CommonUtils/AGENTS.md`
- Modify: `Docs/Architecture.md`

**Interfaces:** none (docs only).

- [x] **Step 1: `Docs/Export.md` — global temp rule**

In section `### Temp-каталоги (листовые форматы)`, keep the existing PDF/DWG paragraph and **prepend** one invariant sentence (Russian, same tone as the doc):

```markdown
### Temp-каталоги (листовые форматы)

Инвариант: ошибка удаления временных файлов/каталогов никогда не превращает успешный экспорт в Failure и не подменяет исходный Failure (cleanup — best-effort через `FileCleaner`, лог Warning).

`SheetProcessorBase.CreateTempDirectory` → …
```

(Keep the rest of the existing paragraph unchanged.)

Also in `## Инварианты (листовые форматы)` item 4, ensure wording matches (already mentions best-effort); if it only says DWG/PDF, leave as-is after the global sentence above.

- [x] **Step 2: `CommonUtils/AGENTS.md` — FileCleaner row**

Change the FileSystem table row from:

```markdown
| `FileCleaner` | Delete + age-based cleanup |
```

to:

```markdown
| `FileCleaner` | Delete + age-based cleanup; temp cleanup best-effort (`DeleteExistsFile`/`TryDeleteDirectory`, Warning) — never fails the command |
```

- [x] **Step 3: `Docs/Architecture.md` — FOP note**

Extend the ProjectParametersExportModule paragraph (after the existing sentences) with:

```markdown
Временный `.tmp` рядом с целевым ФОП удаляется через `FileCleaner.DeleteExistsFile` (Warning); сбой очистки не отменяет уже записанный файл.
```

- [ ] **Step 4: Commit docs** (only if the user asked to commit)

```powershell
git add Docs/Export.md CommonUtils/AGENTS.md Docs/Architecture.md Docs/superpowers/specs/2026-09-07-unified-temp-cleanup-policy-design.md
git commit -m "docs: единая best-effort политика очистки temp"
```

Include the design spec in this commit if it is still untracked.

---

### Task 4: Cross-check

**Files:** none.

- [x] **Step 1: Grep for product raw deletes**

Run from repo root:

```powershell
rg "File\.Delete|Directory\.Delete" -g "*.cs" -g "!**/AutoDimensionModule.Tests/**"
```

Expected product hits only inside `CommonUtils/FileSystem/FileCleaner.cs` (and any unrelated non-cleanup code already accepted by the spec). `ProjectParameterFopExporter` must **not** appear.

- [x] **Step 2: Tests + builds**

```powershell
dotnet test AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj --filter "FullyQualifiedName~FileCleanerTests"
dotnet build CommonUtils/CommonUtils.csproj -c "Debug.R19"
dotnet build CommonUtils/CommonUtils.csproj -c "Debug.R23"
dotnet build CommonUtils/CommonUtils.csproj -c "Debug.R26"
```

Expected: FileCleaner tests PASS; all three CommonUtils builds succeed.

- [ ] **Step 3: Optional GitNexus** (if MCP available)

```text
detect_changes({scope: "compare", base_ref: "master"})
```

Expected affected area: FileCleaner, FOP exporter, docs — not unrelated modules.

---

## Spec coverage (self-review)

| Spec requirement | Task |
|------------------|------|
| Invariant: cleanup never flips Success/Failure | Tasks 1–2 + docs Task 3 |
| All temp cleanup via `FileCleaner` | Task 2 (FOP); PDF/DWG already compliant |
| `TryDeleteDirectory` catches `UnauthorizedAccessException` | Task 1 |
| Temp file delete uses `LogLevel.Warning` | Task 2 |
| Docs Export + CommonUtils AGENTS + Architecture FOP | Task 3 |
| No new CleanupTemp API / TempWorkspace | Honored (not added) |
| Out of scope: NWC view cleanup, output precondition deletes, age logs | Honored |
| Verification: FileCleaner tests + FOP uses DeleteExistsFile | Tasks 1, 2, 4 |
