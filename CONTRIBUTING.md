# Contributing

Developer guide for RevitBIMFusion.

## Stability Review: What Can Break

Before every release or major refactor, review the checklist below. The goal is not to find every bug; the goal is to find weak points that can fail in production with data loss or a frozen Revit session.

### Weak-Point Checklist

#### 1. Revit UI Thread

- [ ] No `Thread.Sleep()` on the Revit UI thread. It freezes Revit and may show "Not responding".
- [ ] No long loops without progress or diagnostics. A command running more than 5 seconds without feedback is risky.
- [ ] No meaningless `SpinWait.SpinOnce()` calls.

#### 2. Memory and Performance

- [ ] No `get_Geometry()` on every element unless it is strictly required. On 100k+ element models this can take minutes and gigabytes of RAM.
- [ ] No unfiltered `FilteredElementCollector`. Use `OfClass`, `OfCategory`, or `WherePasses`.
- [ ] No repeated materialization of the same collection.

#### 3. User Data

- [ ] No `doc.Delete()` without backup or explicit confirmation.
- [ ] Do not commit a transaction before the main operation if a later export failure would leave unwanted document changes behind.
- [ ] Do not silently skip sheets or elements without logging enough context to diagnose the skip.

#### 4. Error Handling

- [ ] No empty `catch` blocks. Always log with context or rethrow with context.
- [ ] WorkerBridge must write `ResultFile` on expected errors so TelegramBot receives a structured failure instead of a timeout.
- [ ] `CanExport` failures must be diagnosable from logs.

#### 5. Dead Code

- [ ] No unused flags or parameters that suggest a feature works when it does not.
- [ ] No DI registrations that are never resolved.
- [ ] No unused NuGet packages.

## Verification Commands

```powershell
# Build all three key platforms.
dotnet build -c "Debug.R19"   # Revit 2019 / .NET Framework 4.7
dotnet build -c "Debug.R23"   # Revit 2023 / .NET Framework 4.8
dotnet build -c "Debug.R26"   # Revit 2026 / .NET 8.0-windows

# Search for dangerous patterns.
rg "Thread\.Sleep|SpinWait|Debug\.Fail|Debug\.WriteLine|catch\s*\{\s*\}" -g "*.cs"

# Check cross-target paths and conditional sections.
rg "File\.Move|Context\.UiApplication|NET5_0_OR_GREATER|REVIT20" -g "*.cs"
```

> `RevitUtils` is a frozen zone. Do not delete existing files even if they appear unused.

## Code Style

- Nullable Reference Types are enabled globally. Do not add `#nullable enable` to individual files.
- Implicit usings are enabled. Do not duplicate standard `using` directives.
- Comments should explain non-obvious WHY, not WHAT.
- Use `record` for immutable DTOs where appropriate.
- Use `sealed` for classes that are not designed for inheritance.
- Prefer constructor injection over service location.
- Keep code laconic: remove shallow wrappers, single-use pass-through variables, and repeated patterns.

## PR Rules

1. Branch from `master`.
2. Build all three key configurations: `Debug.R19`, `Debug.R23`, `Debug.R26`.
3. New modules require a module-level `AGENTS.md`.
4. WorkerBridge production changes must be checked against `Docs/BimPluginContract.md` and JSON Schema.
5. If `CHANGELOG.md` is added later, update `[Unreleased]` for user-facing changes.

## PR Review Checklist

### 1. Build and CI

- [ ] Three-platform build passes with 0 errors: `Debug.R19`, `Debug.R23`, `Debug.R26`.
- [ ] `dotnet format --verify-no-changes` passes if CI did not already check it.
- [ ] Qodana baseline does not grow. New violations need `#pragma warning disable` plus a WHY comment.

### 2. SOLID and Architecture

- [ ] Single Responsibility: each class/method has one job. Methods above roughly 80 lines are split candidates.
- [ ] Open/Closed: new export formats are added through `IExportProcessor`, not by modifying `ExportCoordinator` logic.
- [ ] Dependency Inversion: dependencies come through constructor injection, not `new` or statics.
- [ ] Dependency layers are preserved: feature modules -> `RevitUtils` -> `Nice3point`.
- [ ] `CommonUtils` must stay Revit-free. `WorkerBridge` must keep Revit API business logic outside the bridge and delegate through `IBimTaskExecutor`.

### 3. DRY, KISS, YAGNI

- [ ] No copy-paste: two or more identical fragments should usually be extracted.
- [ ] The solution is minimal for the current task.
- [ ] No dead code: unused parameters, methods, DI registrations, packages, or configs are removed.
- [ ] KISS wins with fewer than two copies; DRY wins when duplication is real.

### 4. .NET Conventions

- [ ] No file-level `#nullable enable`; nullable is enabled globally.
- [ ] `ILogger<T>` is injected into handlers and services.
- [ ] Logging is structured: `LogInformation("{Count} items", count)`, not string interpolation.
- [ ] Naming: PascalCase for classes/methods/properties, `_camelCase` for private fields, `I` prefix for interfaces.
- [ ] Comments explain WHY only.

### 5. Error Handling

- [ ] At most one `try/catch` per method unless there is a strong reason.
- [ ] Prefer guard clauses over exception-driven control flow.
- [ ] Use `try/catch` only around external or unpredictable code such as `handler.Execute()`, Revit API calls, file I/O, and printer drivers.
- [ ] No `Debug.Fail` / `Debug.WriteLine` in production code except under `#if DEBUG` with a WHY comment.
- [ ] `catch` blocks log with context or rethrow. Empty `catch { }` is forbidden.
- [ ] Static helpers that can fail should accept `ILogger? = null`.
- [ ] String concatenation in loops uses `StringBuilder`.
- [ ] Wrapper methods without logic are forbidden.

### 6. Revit API Safety

- [ ] No `Thread.Sleep()` on the Revit UI thread.
- [ ] No `get_Geometry(new Options())` on every element.
- [ ] `FilteredElementCollector` uses filtering before materialization.
- [ ] Document changes occur only inside `Transaction`.
- [ ] `doc.Delete()` requires backup or confirmation.
- [ ] No `async/await` inside `Execute` methods.

### 7. Libraries: Prefer Project Dependencies to Manual Code

- [ ] No manual `LookupParameter`; use `element.FindParameter(name)`.
- [ ] No manual `doc.GetElement(id) as T`; use `id.ToElement<T>(doc)`.
- [ ] No manual `new FilteredElementCollector(...)` where `doc.CollectElements().OfClass<T>()` works.
- [ ] No manual `UnitUtils.Convert*`; use `.ToMillimeters()` / `.ToFeet()` where compatible.
- [ ] No manual `new PushButtonData`; use `panel.AddPushButton<T>()`.

### 8. Documentation

- [ ] `ROADMAP.md` is updated when a task closes or changes backlog.
- [ ] `CHANGELOG.md` is updated if the file exists and the change is user-facing.
- [ ] New modules include `AGENTS.md`.
- [ ] Contract changes update `Docs/BimPluginContract.md`.
- [ ] Architecture changes update `Docs/Architecture.md`.
- [ ] Public API changes update the corresponding `AGENTS.md`.

## Project Principle

The codebase must stay as simple and performant as possible. Every line, file, abstraction, and dependency is a maintenance commitment. If something does not provide value now, remove it.

Before every commit, ask:

1. Can this file/class/method be removed without losing functionality?
2. Can this be written more simply?
3. Will this slow the add-in on large models?
4. Is this dependency required?

If the answer is yes, simplify before committing.

## Practical Rules

### 1. Remove Dead Code Immediately

Do not keep unused classes, methods, parameters, DI registrations, or NuGet packages "for later". If the code is not part of a public contract such as `IBimTaskExecutor` or `ICommandHandler` and has no callers, remove it.

### 2. Prefer Explicit Over Implicit

- Explicit DI registration instead of auto-scanning.
- Explicit parameters instead of broad configuration surfaces.
- Direct calls instead of abstraction chains.

### 3. Performance Is Architecture

- `get_Geometry(new Options())` on every document element is forbidden.
- `Thread.Sleep` on the Revit UI thread is forbidden.
- `Any()` on collections with a cheap `Count` property is a performance warning.
- Manual `FilteredElementCollector` patterns in modules should move to `RevitUtils.Helpers.*`.

## DRY

One source of truth. Duplication is technical debt even when it works.

Good:

```csharp
services.AddSingleton<IExportProcessor, PrinterPdfProcessor>();
services.AddSingleton<IExportProcessor, DwgExportProcessor>();
services.AddSingleton<IExportProcessor, NwcExportProcessor>();
```

Bad:

```csharp
// Copy-pasted processor lists in several places.
```

Signs of violation:

- the same `if` / `switch` / validation appears in two or more places
- constants or format mappings live both in code and config
- two methods in different classes differ only by names

## Cross-Target Compatibility

All code must support:

| Revit | Target Framework |
|-------|------------------|
| 2019 | .NET Framework 4.7 |
| 2023, 2024 | .NET Framework 4.8 |
| 2025, 2026 | .NET 8.0-windows |

Rules:

- Use `#if NET5_0_OR_GREATER` only when framework APIs differ.
- Use `#if REVIT20XX` only when Revit APIs differ.
- Do not use .NET 8-only APIs without guards.
- Test `Debug.R19`, `Debug.R23`, and `Debug.R26` before PR.

## Transactions

Use one transaction around a coherent document change:

```csharp
using var tx = new Transaction(doc, "Update parameters");
tx.Start();

foreach (var element in elements)
{
    element.FindParameter("Mark")?.Set("A");
}

tx.Commit();
```

Do not create a transaction per element unless Revit API behavior requires it.

## FilteredElementCollector

Filter before materializing:

```csharp
var sheets = doc.CollectElements()
    .OfClass<ViewSheet>()
    .WhereElementIsNotElementType()
    .Cast<ViewSheet>()
    .Where(sheet => sheet.CanBePrinted);
```

Avoid unfiltered document-wide collectors in feature modules.
