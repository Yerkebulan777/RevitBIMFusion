# Contributing

Dev guide for RevitBIMFusion.

## Stability Review: What Can Break

Before every release or major refactor, review checklist below. Goal: find weak points that fail in production with data loss or frozen Revit session.

### Weak-Point Checklist

#### 1. Revit UI Thread

- [ ] No `Thread.Sleep()` on Revit UI thread. Freezes Revit, may show "Not responding".
- [ ] No long loops without progress or diagnostics. Command running 5+ seconds without feedback is risky.
- [ ] No meaningless `SpinWait.SpinOnce()` calls.

#### 2. Memory and Performance

- [ ] No `get_Geometry()` on every element unless strictly required. On 100k+ element models: minutes, gigabytes RAM.
- [ ] No unfiltered `FilteredElementCollector`. Use `OfClass`, `OfCategory`, or `WherePasses`.
- [ ] No repeated materialization of same collection.

#### 3. User Data

- [ ] No `doc.Delete()` without backup or explicit confirmation.
- [ ] Don't commit transaction before main operation if later export failure leaves unwanted document changes.
- [ ] Don't silently skip sheets or elements without logging enough context to diagnose skip.

#### 4. Error Handling

- [ ] No empty `catch` blocks. Always log with context or rethrow with context.
- [ ] WorkerBridge must write `ResultFile` on expected errors so TelegramBot gets structured failure, not timeout.
- [ ] `CanExport` failures must be diagnosable from logs.

#### 5. Dead Code

- [ ] No unused flags or parameters suggesting feature works when it doesn't.
- [ ] No DI registrations never resolved.
- [ ] No unused NuGet packages.

## Verification Commands

Build commands and platform targets: see [`CLAUDE.md → Build Commands`](CLAUDE.md).

```powershell
# Search for dangerous patterns.
rg "Thread\.Sleep|SpinWait|Debug\.Fail|Debug\.WriteLine|catch\s*\{\s*\}" -g "*.cs"

# Check cross-target paths and conditional sections.
rg "File\.Move|Context\.UiApplication|NET5_0_OR_GREATER|REVIT20" -g "*.cs"
```

> `RevitUtils` is frozen zone. Don't delete existing files even if they appear unused.

## Code Style

See [`CODESTYLEGUIDE.md`](CODESTYLEGUIDE.md) for coding conventions.

## PR Rules

1. Branch from `master`.
2. Build all three key configs: `Debug.R19`, `Debug.R23`, `Debug.R26`.
3. New modules require module-level `AGENTS.md`.
4. WorkerBridge production changes must be checked against `Docs/BimPluginContract.md` and XML Schema.
5. If `CHANGELOG.md` added later, update `[Unreleased]` for user-facing changes.

## PR Review Checklist

### 1. Build and CI

- [ ] Three-platform build passes 0 errors: `Debug.R19`, `Debug.R23`, `Debug.R26`.
- [ ] `dotnet format --verify-no-changes` passes if CI didn't already check.
- [ ] Qodana baseline doesn't grow. New violations need `#pragma warning disable` + WHY comment.

### 2. SOLID and Architecture

- [ ] Single Responsibility: one job per class/method. Methods above ~80 lines are split candidates.
- [ ] Open/Closed: new export formats added through `IExportProcessor`, not by modifying `ExportCoordinator` logic.
- [ ] Dependency Inversion: dependencies via constructor injection, not `new` or statics.
- [ ] Dependency layers preserved: feature modules -> `RevitUtils` -> `Nice3point`.
- [ ] `CommonUtils` must stay Revit-free. `WorkerBridge` must keep Revit API business logic outside bridge, delegate through `IBimTaskExecutor`.

### 3. DRY, KISS, YAGNI

- [ ] No copy-paste: two+ identical fragments should be extracted.
- [ ] Solution minimal for current task.
- [ ] No dead code: unused parameters, methods, DI registrations, packages, configs removed.
- [ ] KISS wins with fewer than two copies; DRY wins when duplication real.

### 4. .NET Conventions

- [ ] No file-level `#nullable enable`; nullable enabled globally.
- [ ] `ILogger<T>` injected into handlers and services.
- [ ] Logging structured: `LogInformation("{Count} items", count)`, not string interpolation.
- [ ] Naming: PascalCase for classes/methods/properties, `_camelCase` for private fields, `I` prefix for interfaces.
- [ ] Comments explain WHY only.

### 5. Error Handling

- [ ] At most one `try/catch` per method unless strong reason.
- [ ] Prefer guard clauses over exception-driven control flow.
- [ ] Use `try/catch` only around external or unpredictable code: `handler.Execute()`, Revit API calls, file I/O, printer drivers.
- [ ] No `Debug.Fail` / `Debug.WriteLine` in production code except under `#if DEBUG` with WHY comment.
- [ ] `catch` blocks log with context or rethrow. Empty `catch { }` forbidden.
- [ ] Static helpers that can fail should accept `ILogger? = null`.
- [ ] String concatenation in loops uses `StringBuilder`.
- [ ] Wrapper methods without logic forbidden.

### 6. Revit API Safety

- [ ] No `Thread.Sleep()` on Revit UI thread.
- [ ] No `get_Geometry(new Options())` on every element.
- [ ] `FilteredElementCollector` uses filtering before materialization.
- [ ] Document changes only inside `Transaction`.
- [ ] `doc.Delete()` requires backup or confirmation.
- [ ] No `async/await` inside `Execute` methods.

### 7. Libraries: Prefer Project Dependencies to Manual Code

- [ ] No manual `LookupParameter`; use `element.FindParameter(name)`.
- [ ] No manual `doc.GetElement(id) as T`; use `id.ToElement<T>(doc)`.
- [ ] No manual `new FilteredElementCollector(...)` where `doc.CollectElements().OfClass<T>()` works.
- [ ] No manual `UnitUtils.Convert*`; use `.ToMillimeters()` / `.ToFeet()` where compatible.
- [ ] No manual `new PushButtonData`; use `panel.AddPushButton<T>()`.

### 8. Documentation

- [ ] `CHANGELOG.md` updated if file exists and change is user-facing.
- [ ] New modules include `AGENTS.md`.
- [ ] Contract changes update `Docs/BimPluginContract.md`.
- [ ] Architecture changes update `Docs/Architecture.md`.
- [ ] Public API changes update corresponding `AGENTS.md`.

## Project Principle

Codebase must stay simple and performant. Every line, file, abstraction, dependency is maintenance commitment. If no value now, remove.

Before every commit:

1. Can this file/class/method be removed without losing functionality?
2. Can this be simpler?
3. Will this slow add-in on large models?
4. Is this dependency required?

If yes, simplify before committing.

## Practical Rules

### 1. Remove Dead Code Immediately

Don't keep unused classes, methods, parameters, DI registrations, or NuGet packages "for later". If not part of public contract like `IBimTaskExecutor` or `ICommandHandler` and no callers, remove it.

### 2. Prefer Explicit Over Implicit

- Explicit DI registration over auto-scanning.
- Explicit parameters over broad config surfaces.
- Direct calls over abstraction chains.

### 3. Performance Is Architecture

- `get_Geometry(new Options())` on every document element forbidden.
- `Thread.Sleep` on Revit UI thread forbidden.
- `Any()` on collections with cheap `Count` property is performance warning.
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

- same `if` / `switch` / validation in two+ places
- constants or format mappings live in both code and config
- two methods in different classes differ only by names

## Cross-Target Compatibility

See [`CLAUDE.md → ⚠️ CRITICAL: Cross-Platform Compatibility`](CLAUDE.md) for platform targets, framework mapping, coding rules.

## Transactions

One transaction around coherent document change:

```csharp
using var tx = new Transaction(doc, "Update parameters");
tx.Start();

foreach (var element in elements)
{
    element.FindParameter("Mark")?.Set("A");
}

tx.Commit();
```

Don't create transaction per element unless Revit API behavior requires it.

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