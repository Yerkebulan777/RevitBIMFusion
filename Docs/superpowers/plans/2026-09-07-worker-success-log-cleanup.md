# Worker Success Log Cleanup Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** After each headless Worker task, delete the entire current per-task log file when it contains no WRN/ERR/FTL; keep it otherwise for diagnosis.

**Architecture:** `AppLogger` sets a sticky `HadWarningOrError` flag on Warning/Error/Critical writes. `LogManager.ShutdownAndDiscardIfClean` disposes the logger and deletes the file only when the flag is false and the path is under `LogsDirectory`. `WorkerCommandHandler` calls that API after writing ResultFile; crash/`OnShutdown` paths keep plain `Shutdown()` (flush, no delete).

**Tech Stack:** C#; CommonUtils logging; xUnit (`AutoDimensionModule.Tests`, net8.0, Compile Include); WorkerBridge.

**Spec:** `Docs/superpowers/specs/2026-09-07-worker-success-log-cleanup-design.md`

## Global Constraints

- Headless Worker only — do not change ribbon Export / Auto Dimension / Wall Reinforcing / FOP.
- Keep/delete decision uses log levels only (not `ResultStatus` / `warningMessage`).
- Delete the entire current per-task `.log` file; never truncate; never delete `RevitBIMFusion.log` or other files in the folder.
- Age-based cleanup (`maxAgeDays = 3`) unchanged.
- Failed discard must not change ResultFile or process exit.
- Commits only when the user explicitly asks (do not auto-commit).

## File map

| File | Responsibility |
|------|----------------|
| `CommonUtils/Logging/AppLogger.cs` | `FilePath`, `HadWarningOrError`; set flag on WRN/ERR/FTL |
| `CommonUtils/Logging/LogManager.cs` | `ShutdownAndDiscardIfClean()` + guard path under `LogsDirectory` |
| `WorkerBridge/Commands/WorkerCommandHandler.cs` | Call discard after ResultFile, before close Revit |
| `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj` | Link `AppLogger.cs`, `LogManager.cs` |
| `AutoDimensionModule.Tests/AppLoggerTests.cs` | Flag behavior |
| `AutoDimensionModule.Tests/LogManagerDiscardTests.cs` | Delete vs keep end-to-end on `LogsDirectory` |
| `Docs/Export.md` | Per-task log row |
| `WorkerBridge/AGENTS.md` | One Critical Rule / Flow line |
| `CommonUtils/AGENTS.md` | `LogManager` row — discard on Worker clean run |

---

### Task 1: `AppLogger` severity flag + tests

**Files:**
- Modify: `CommonUtils/Logging/AppLogger.cs`
- Modify: `AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj`
- Create: `AutoDimensionModule.Tests/AppLoggerTests.cs`

**Interfaces:**
- Produces: `AppLogger.FilePath` (`string`, read-only), `AppLogger.HadWarningOrError` (`bool`, sticky)
- Consumes: existing `Write(DateTime, LogLevel, string, string, Exception?)`

- [ ] **Step 1: Link sources in the test project**

Add to `AutoDimensionModule.Tests.csproj` ItemGroup:

```xml
<Compile Include="..\CommonUtils\Logging\AppLogger.cs" Link="CommonUtils\AppLogger.cs" />
<Compile Include="..\CommonUtils\Logging\LogManager.cs" Link="CommonUtils\LogManager.cs" />
```

(`StringHelper`, `FileCleaner`, `DirectoryLocator` are already linked.)

- [ ] **Step 2: Write failing tests**

```csharp
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AutoDimensionModule.Tests;

public class AppLoggerTests
{
    [Fact]
    public void HadWarningOrError_False_AfterInformationOnly()
    {
        string path = TempLogPath();
        using var logger = new AppLogger(path);
        logger.Write(DateTime.UtcNow, LogLevel.Information, "T", "ok", null);
        Assert.False(logger.HadWarningOrError);
    }

    [Theory]
    [InlineData(LogLevel.Warning)]
    [InlineData(LogLevel.Error)]
    [InlineData(LogLevel.Critical)]
    public void HadWarningOrError_True_AfterSevereLevel(LogLevel level)
    {
        string path = TempLogPath();
        using var logger = new AppLogger(path);
        logger.Write(DateTime.UtcNow, level, "T", "diag", null);
        Assert.True(logger.HadWarningOrError);
    }

    [Fact]
    public void FilePath_MatchesConstructorArgument()
    {
        string path = TempLogPath();
        using var logger = new AppLogger(path);
        Assert.Equal(path, logger.FilePath);
    }

    private static string TempLogPath()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"RBF-LogTests-{Guid.NewGuid():N}");
        _ = Directory.CreateDirectory(dir);
        return Path.Combine(dir, "task.log");
    }
}
```

- [ ] **Step 3: Run tests — expect compile fail**

```powershell
dotnet test AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj --filter "FullyQualifiedName~AppLoggerTests"
```

Expected: CS1061 — `HadWarningOrError` / `FilePath` missing.

- [ ] **Step 4: Implement minimal `AppLogger` changes**

- Expose `public string FilePath => _filePath;`
- Add `public bool HadWarningOrError { get; private set; }`
- At start of `Write` (before format/write), set the flag:

```csharp
if (level is LogLevel.Warning or LogLevel.Error or LogLevel.Critical)
{
    HadWarningOrError = true;
}
```

Do **not** use `level >= LogLevel.Warning` (`LogLevel.None` is higher than Warning).

- [ ] **Step 5: Re-run tests — expect PASS**

```powershell
dotnet test AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj --filter "FullyQualifiedName~AppLoggerTests"
```

---

### Task 2: `LogManager.ShutdownAndDiscardIfClean` + tests

**Files:**
- Modify: `CommonUtils/Logging/LogManager.cs`
- Create: `AutoDimensionModule.Tests/LogManagerDiscardTests.cs`

**Interfaces:**
- Consumes: `AppLogger.FilePath`, `AppLogger.HadWarningOrError`, `FileCleaner.DeleteExistsFile`, `LogsDirectory`
- Produces: `LogManager.ShutdownAndDiscardIfClean()` — dispose current logger; if clean and path under `LogsDirectory`, delete entire file
- Preserves: `Shutdown()` — dispose only, no delete (crash / `OnShutdown`)

- [ ] **Step 1: Write failing tests**

Use a unique command folder under the real `LogManager.LogsDirectory` (same path Worker uses). Serialize this class — static `_logger` is shared:

```csharp
using CommonUtils.Helpers;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("LogManager")]
public class LogManagerDiscardTests
{
    [Fact]
    public void ShutdownAndDiscardIfClean_DeletesFile_WhenOnlyInformation()
    {
        string model = Guid.NewGuid().ToString("N");
        const string command = "TESTDISCARD";
        string expected = ExpectedPath(model, command);

        try
        {
            LogManager.Initialize(model, command);
            LogManager.ResolveLogger().Write(DateTime.UtcNow, LogLevel.Information, "T", "ok", null);
            LogManager.ShutdownAndDiscardIfClean();
            Assert.False(File.Exists(expected));
        }
        finally
        {
            LogManager.Shutdown();
            if (File.Exists(expected))
            {
                File.Delete(expected);
            }
        }
    }

    [Fact]
    public void ShutdownAndDiscardIfClean_KeepsFile_WhenWarningLogged()
    {
        string model = Guid.NewGuid().ToString("N");
        const string command = "TESTDISCARD";
        string expected = ExpectedPath(model, command);

        try
        {
            LogManager.Initialize(model, command);
            LogManager.ResolveLogger().Write(DateTime.UtcNow, LogLevel.Warning, "T", "link", null);
            LogManager.ShutdownAndDiscardIfClean();
            Assert.True(File.Exists(expected));
        }
        finally
        {
            LogManager.Shutdown();
            if (File.Exists(expected))
            {
                File.Delete(expected);
            }
        }
    }

    [Fact]
    public void Shutdown_DoesNotDelete_EvenWhenClean()
    {
        string model = Guid.NewGuid().ToString("N");
        const string command = "TESTDISCARD";
        string expected = ExpectedPath(model, command);

        try
        {
            LogManager.Initialize(model, command);
            LogManager.ResolveLogger().Write(DateTime.UtcNow, LogLevel.Information, "T", "ok", null);
            LogManager.Shutdown();
            Assert.True(File.Exists(expected));
        }
        finally
        {
            if (File.Exists(expected))
            {
                File.Delete(expected);
            }
        }
    }

    private static string ExpectedPath(string model, string command)
    {
        string folder = Path.Combine(LogManager.LogsDirectory, command.ToUpperInvariant());
        string safeName = $"{model} {command}".GetSafeFileName();
        return Path.Combine(folder, safeName + ".log");
    }
}

// Empty marker so only one LogManager test class runs at a time if more are added later.
[CollectionDefinition("LogManager", DisableParallelization = true)]
public class LogManagerCollection
{
}
```

Put `LogManagerCollection` in the same file or `LogManagerCollection.cs`.

- [ ] **Step 2: Run tests — expect fail** (`ShutdownAndDiscardIfClean` missing)

```powershell
dotnet test AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj --filter "FullyQualifiedName~LogManagerDiscardTests"
```

- [ ] **Step 3: Implement `LogManager.ShutdownAndDiscardIfClean`**

```csharp
public static void ShutdownAndDiscardIfClean()
{
    AppLogger? previous = Interlocked.Exchange(ref _logger, null);
    if (previous is null)
    {
        return;
    }

    string path = previous.FilePath;
    bool discard = !previous.HadWarningOrError && IsUnderLogsDirectory(path);
    previous.Dispose();

    if (discard)
    {
        FileCleaner.DeleteExistsFile(path);
    }
}

private static bool IsUnderLogsDirectory(string path)
{
    string root = Path.GetFullPath(LogsDirectory)
        .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    string full = Path.GetFullPath(path);
    return full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
        || full.StartsWith(root + Path.AltDirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
```

Leave `Shutdown()` unchanged (exchange + Dispose only).

- [ ] **Step 4: Re-run LogManager + AppLogger tests — all PASS**

```powershell
dotnet test AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj --filter "FullyQualifiedName~AppLoggerTests|FullyQualifiedName~LogManagerDiscardTests"
```

---

### Task 3: Wire Worker + docs

**Files:**
- Modify: `WorkerBridge/Commands/WorkerCommandHandler.cs`
- Modify: `Docs/Export.md` (per-task log row)
- Modify: `WorkerBridge/AGENTS.md`
- Modify: `CommonUtils/AGENTS.md` (`LogManager` row)

**Interfaces:**
- Consumes: `LogManager.ShutdownAndDiscardIfClean()`
- Before: `CloseRevitApplication`; after: `WriteResultAndGetOutcome`

- [ ] **Step 1: GitNexus impact (required by repo AGENTS)**

```text
impact({target: "WorkerCommandHandler.Execute", direction: "upstream"})
impact({target: "LogManager.Shutdown", direction: "upstream"})
```

Report blast radius; stop if HIGH/CRITICAL without user go-ahead. Expect callers of `Execute` = headless worker path; `Shutdown` remains for crash/`OnShutdown`.

- [ ] **Step 2: Call discard in `WorkerCommandHandler.Execute`**

After `(revitResult, message) = WriteResultAndGetOutcome(...)`, before `CloseRevitApplication`:

```csharp
LogManager.ShutdownAndDiscardIfClean();

RevitFileHelper.CloseRevitApplication(application);
```

Do not branch on `resultFile.Status`.

- [ ] **Step 3: Docs**

`Docs/Export.md` — append to the Per-task cell: Worker после ResultFile вызывает `ShutdownAndDiscardIfClean`: весь текущий файл удаляется, если в прогоне не было WRN/ERR/FTL; иначе файл остаётся. Ribbon не применяет.

`WorkerBridge/AGENTS.md` — in Flow after ResultFile / delete task: `LogManager.ShutdownAndDiscardIfClean` (delete current per-task log if no WRN/ERR/FTL). Critical Rules one-liner: same.

`CommonUtils/AGENTS.md` — `LogManager` row: mention `ShutdownAndDiscardIfClean` for Worker clean runs.

- [ ] **Step 4: Build working config + full test suite**

```powershell
dotnet build RevitBIMFusion/RevitBIMFusion.csproj -c "Debug.R23"
dotnet test AutoDimensionModule.Tests/AutoDimensionModule.Tests.csproj
```

Expected: build OK; all tests PASS.

- [ ] **Step 5: Commit only if the user asks**

Suggested message (when asked):

```
feat(worker): delete clean per-task logs after Export/Resave

Keep Logs/{CMD}/*.log only when WRN/ERR/FTL was written so batch runs stay diagnosable without clutter.
```

---

## Spec coverage (self-review)

| Spec requirement | Task |
|------------------|------|
| Flag on WRN/ERR/FTL | Task 1 |
| Dispose then delete whole file if clean under `Logs/` | Task 2 |
| Worker hook after ResultFile | Task 3 |
| Plain `Shutdown` on crash / no ribbon | Task 2 preserve + Task 3 scope |
| Docs Export + WorkerBridge | Task 3 |
| Unit tests clean delete / warning keep | Task 1–2 |

No placeholders; method names consistent: `ShutdownAndDiscardIfClean`, `HadWarningOrError`, `FilePath`.
