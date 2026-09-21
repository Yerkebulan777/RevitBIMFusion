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
- [ ] `CannotExport` failures must be diagnosable from logs.

#### 5. Dead Code

- [ ] No unused flags or parameters suggesting feature works when it doesn't.
- [ ] No DI registrations never resolved.
- [ ] No unused NuGet packages.
- [ ] `RevitUtils` frozen classes exempt — see note under Verification Commands.

## Verification Commands

Build commands and platform targets: see [`AGENTS.md → Build`](AGENTS.md#build).

```powershell
# Search for dangerous patterns.
rg "Thread\.Sleep|SpinWait|Debug\.Fail|Debug\.WriteLine|catch\s*\{\s*\}" -g "*.cs"

# Check cross-target paths and conditional sections.
rg "File\.Move|Context\.UiApplication|NET5_0_OR_GREATER|REVIT20" -g "*.cs"
```

> `RevitUtils` is a partially frozen zone (owner decision 2026-08-26). Don't delete files in `Commands/`, `Helpers/`, `Failures/`, `Models/`, `Hosting/` and don't touch classes without a single outside usage (frozen — full list in `RevitUtils/AGENTS.md`: `CategoryHelper`, `ClashHelper`, `ElementTypeHelper`, `FamilyHelper`, `FamilyLoadOptions`, `GroupHelper`, `ParameterHelper`, `RevitWorksetHelper`, `ScheduleHelper`, `SolidHelper`, `WallFaceReferenceHelper`). Unused methods and duplicate delegates **in used classes** may be deleted, but only after raw-name + qualified-call scan across the whole solution. Don't rename or remove symbols without `[Obsolete]` + forwarding shim. Details: [`RevitUtils/AGENTS.md`](RevitUtils/AGENTS.md).

## Code Style

See [`STYLEGUIDE.md`](STYLEGUIDE.md) for coding conventions.

## PR Rules

1. Branch from `master`.
2. Build `Debug.R23` locally; CI covers `Debug.R19` / `Debug.R23` / `Debug.R26`.
3. New modules require module-level `AGENTS.md`.
4. WorkerBridge production changes must be checked against `Docs/BimPluginContract.md` and XML Schema.
5. User-facing changes must update [`CHANGELOG.md`](CHANGELOG.md) under the `[Unreleased]` section.

## Release Versioning & Process

RevitBIMFusion follows [Semantic Versioning (SemVer 2.0.0)](https://semver.org/):
`MAJOR.MINOR.PATCH[-SUFFIX]` (e.g. `0.4.0-beta`, `1.0.0`).

### 1. Centralized Version Definition

Version numbers are defined centrally in [`Directory.Version.props`](Directory.Version.props) (imported by `Directory.Build.props`) and propagated to all projects:

```xml
<PropertyGroup>
    <VersionPrefix>0.4.0</VersionPrefix>
    <VersionSuffix>beta</VersionSuffix>
    <AssemblyVersion>0.4.0.0</AssemblyVersion>
    <FileVersion>0.4.0.0</FileVersion>
</PropertyGroup>
```

- **`VersionPrefix`**: `X.Y.Z` SemVer release number.
- **`VersionSuffix`**: pre-release tag (e.g., `beta`, `rc1`) or empty for stable releases.
- **`AssemblyVersion` / `FileVersion`**: `X.Y.Z.0` standard assembly versioning.

### 2. Release Checklist

When cutting a new release:
1. **Update `Directory.Version.props`**: set the new `VersionPrefix`, `VersionSuffix` (or clear it for stable), `AssemblyVersion`, and `FileVersion`.
2. **Update `CHANGELOG.md`**: move completed items from `## [Unreleased]` to a new version header `## [X.Y.Z] - YYYY-MM-DD`.
3. **Verify Build and Tests**:
   ```powershell
   dotnet test RevitBIMFusion.sln -c "Debug.R23"
   dotnet build RevitBIMFusion.sln -c "Debug.R19"
   dotnet build RevitBIMFusion.sln -c "Debug.R23"
   dotnet build RevitBIMFusion.sln -c "Debug.R26"
   ```
4. **Build the signed MSI** for each shipped Revit year (see [`Installer/AGENTS.md`](Installer/AGENTS.md)):
   ```powershell
   foreach ($c in 'Release.R19','Release.R23','Release.R24','Release.R25','Release.R26') {
     dotnet build RevitBIMFusion.sln -c $c -p:SignThumbprint=<thumbprint>
   }
   ```
5. **Commit & Tag**:
   ```powershell
   git commit -am "chore(release): vX.Y.Z"
   git tag -a vX.Y.Z -m "Release vX.Y.Z"
   ```
6. **Push to Remote**:
   ```powershell
   git push origin master --tags
   ```

## PR Review Checklist

### 1. Build and CI

- [ ] CI matrix (`Debug.R19` / `Debug.R23` / `Debug.R26`, `-warnaserror`) passes with 0 errors.
- [ ] `dotnet format --verify-no-changes` passes if CI didn't already check.

### 2. SOLID and Architecture

- [ ] Single Responsibility: one job per class/method. Methods above ~80 lines are split candidates.
- [ ] Open/Closed: new export formats added through `IExportProcessor`, not by modifying `ExportCoordinator` logic.
- [ ] Dependency Inversion: dependencies via constructor injection, not `new` or statics.
- [ ] Dependency layers preserved: feature modules -> `RevitUtils` -> `Nice3point`.
- [ ] `CommonUtils` must stay Revit-free. `WorkerBridge` delegates export through `TaskExecutor`.

### 3. DRY, KISS, YAGNI

- [ ] No copy-paste: two+ identical fragments should be extracted.
- [ ] Solution minimal for current task.
- [ ] No dead code: unused parameters, methods, DI registrations, packages, configs removed (except frozen `RevitUtils` classes — see note under Verification Commands).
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
- [ ] No manual `new FilteredElementCollector(...).OfClass(typeof(T))` where `doc.CollectElements().OfClass<T>()` works.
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

Don't keep unused classes, methods, parameters, DI registrations, or NuGet packages "for later". If not part of public contract like `IApplicationCommandHandler` and no callers, remove it. Exception: frozen `RevitUtils` classes — don't touch classes without outside usage even if unused (see note under Verification Commands).

### 2. Prefer Explicit Over Implicit

- Explicit DI registration over auto-scanning.
- Explicit parameters over broad config surfaces.
- Direct calls over abstraction chains.

### 3. Performance Is Architecture

- `get_Geometry(new Options())` on every document element forbidden.
- `Thread.Sleep` on Revit UI thread forbidden.
- `Any()` on collections with cheap `Count` property is performance warning.
- Manual `FilteredElementCollector` patterns in modules should move to `RevitUtils.Helpers.*`.

## Cross-Target Compatibility

See [`AGENTS.md → Cross-Platform Compatibility`](AGENTS.md#cross-platform-compatibility) for platform targets, framework mapping, coding rules.
