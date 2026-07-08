# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

RevitBIMFusion is an Autodesk Revit add-in for BIM automation and design tools. It supports Revit 2019-2026 using explicit host composition, command handlers, and structured logging.

## ⚠️ CRITICAL: Cross-Platform Compatibility

**ALL code MUST be compatible with all target platforms**

| Revit | Target Framework |
|-------|-----------------|
| 2019 | .NET Framework 4.7 |
| 2023, 2024 | .NET Framework 4.8 |
| 2025, 2026 | .NET 8.0-windows |

- Write platform-agnostic code whenever possible
- Use `#if NET5_0_OR_GREATER` or `#if !NET5_0_OR_GREATER` ONLY when framework APIs differ
- **ALWAYS test on ALL 3 key configurations:** `Debug.R19` (net47), `Debug.R23` (net48), `Debug.R26` (net8.0-windows)
- NEVER use .NET 8.0-exclusive APIs without conditional compilation guards
- NEVER assume only one framework will be used

### PolySharp — Single C# Syntax for All TFM

One codebase, no `#if` for language features. PolySharp 1.15.0 polyfills modern C# on net4x (net47, net48); net8.0 has these types in the BCL. Configured centrally in `Directory.Build.targets` and `Directory.Packages.props`.

Use modern syntax freely — it compiles everywhere:
- Range: `s[a..]`, `s[..b]`, `s[a..b]`
- Index-from-end: `arr[^1]`
- Records, `init` setters, nullable annotations, file-scoped namespaces, collection expressions `[..x]`

**Do NOT fix `CS0518`/`CS0656` (`System.Index`/`System.Range` not defined) by rewriting syntax.** The fix is in `Directory.Build.targets`: `PolySharpExcludeGeneratedTypes` must NOT list `System.Index`/`System.Range`. Never downgrade `arr[^1]` → `arr[arr.Count - 1]` or `s[a..]` → `s.Substring(a)` — that splits the codebase across TFM.

Only `OverloadResolutionPriorityAttribute` and `UnscopedRefAttribute` stay excluded (already in net8.0 BCL → avoid CS0436).

`#if NET5_0_OR_GREATER` is for framework API differences only (e.g. `System.Drawing.Printing` vs `System.Drawing.Common`, missing Revit API `Span<T>` overloads) — never for language syntax.

## Build Commands

### Building
```powershell
# Build for specific Revit version
dotnet build -c "Debug.R25"
dotnet build -c "Release.R26"

# Build all configurations
dotnet build

# Clean build artifacts
dotnet clean
```

### Build Configurations (dot form with `dotnet build`, space form in VS Configuration Manager)
- `Debug.R19`, `Release.R19` → Revit 2019, .NET Framework 4.7, `REVIT2019` defined
- `Debug.R23`, `Release.R23` → Revit 2023, .NET Framework 4.8, `REVIT2023` defined
- `Debug.R24`, `Release.R24` → Revit 2024, .NET Framework 4.8, `REVIT2024` defined
- `Debug.R25`, `Release.R25` → Revit 2025, .NET 8.0-windows, `REVIT2025` defined
- `Debug.R26`, `Release.R26` → Revit 2026, .NET 8.0-windows, `REVIT2026` defined

### ⚠️ Mandatory pre-commit verification
Build on **ALL 3 key platforms** before every commit:
```powershell
dotnet build -c "Debug.R19"   # .NET Framework 4.7 (Revit 2019)
dotnet build -c "Debug.R23"   # .NET Framework 4.8 (Revit 2023)
dotnet build -c "Debug.R26"   # .NET 8.0-windows (Revit 2026)
```
These three cover all used .NET runtimes. Skipping any blocks PR.

### Running/Debugging
- Revit launches automatically when starting debug (F5 in Visual Studio)
- Set `LaunchRevit` property to control this behavior
- The add-in deploys automatically to Revit's AddIns folder

## Architecture

### Module System
The application uses a modular project layout, but the host currently wires services manually:

1. **Composition Root**: `RevitBIMFusion.Infrastructure.AppServices.Initialize()` constructs long-lived services and processors.
2. **Handler Resolution**: `HandlerRegistry.SetResolver(...)` publishes the host resolver used by dispatched commands.
3. **Service Lifetime**: handlers are created per command execution; stateless services/processors are reused by `AppServices`.

To add a new module:
1. Create the module project and implementation classes.
2. Add a project reference to `RevitBIMFusion.csproj`.
3. Construct the module services/processors in `AppServices.Initialize()`.
4. Register handler creation in `AppServices.ResolveHandlerType(...)`.
5. Add a dispatched command and ribbon button in the host.### Command Pattern

Commands follow a dispatch pattern separating Revit API plumbing from business logic.

Two base classes exist depending on whether the command needs an open document.

#### 1a. Dispatched Command — opens its own document

The only current pattern in this codebase (used by `WorkerCommand`). Requires **no** active UI document:

1. **Dispatched Command** (in `RevitBIMFusion/Commands/Dispatched/`):
   - Inherits `RevitApplicationCommand<THandler>`
   - Decorated with `[Transaction(TransactionMode)]` + `[Regeneration(RegenerationOption)]` from `Autodesk.Revit.Attributes` (Revit requires these exact types via reflection)
   - Resolves the handler through `HandlerRegistry`, which is initialized by `AppServices`

2. **Command Handler** (in module's `Commands/` folder):
   - Implements `IApplicationCommandHandler`
   - Receives dependencies via constructor injection
   - Contains business logic in `Execute(ExternalCommandData, out string)` method
   - Returns `Result.Succeeded`, `Result.Failed`, or `Result.Cancelled`

Example:
```csharp
// In RevitBIMFusion/Commands/Dispatched/
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class WorkerCommand : RevitApplicationCommand<WorkerCommandHandler>;

// In YourModule/Commands/
public sealed class MyHandler(ILogger<MyHandler> logger) : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        // commandData.Application — open documents yourself via OpenAndActivateDocument
        message = "Success";
        return Result.Succeeded;
    }
}
```

#### 1b. Document-dependent command (legacy, currently absent)

Currently absent. See [`Docs/Architecture.md`](Docs/Architecture.md) for context.

### Composition
- Services are wired explicitly in `AppServices`; there is no active `Microsoft.Extensions.DependencyInjection` container.
- Constructor injection is still used for handlers and services; `AppServices` supplies the dependencies directly.
- No convention-based registration; when adding a dependency, update the composition root explicitly.

### Logging
- Use `Microsoft.Extensions.Logging.ILogger<T>` via constructor injection
- Log directory: `~/Documents/RevitBIMFusion/`
- Startup records use `~/Documents/RevitBIMFusion/RevitBIMFusion.log`
- Each task switches all categories to `Logs/{RevitFileName}_{CommandText}_{CommandId}.log`
- In-house `CommonUtils.Logging` backend: `AppLogger` synchronous append-per-record file output
- Use structured logging: `_logger.LogInformation("Processing {Count} items", count)`

### MVVM Pattern
- **Not used.** The current architecture is handler-based (`IApplicationCommandHandler` in `RevitUtils.Commands` invoked by `RevitApplicationCommand<THandler>`). No `ViewModels/`, no XAML `Views/`, no `CommunityToolkit.Mvvm` dependency. If a future module needs WPF UI, follow the standard WPF `UserControl` + code-behind pattern and inject services via constructor.

## Project Structure

### Core Projects
- **RevitBIMFusion**: Main add-in entry point, `AppServices` composition root, ribbon UI, command dispatchers
- **CommonUtils**: Shared utilities, logging, file helpers
- **RevitUtils**: Revit API helpers and extension methods

### Feature Modules
- **ExportModule**: Export to various formats (PDF, DWG, NWC) via `ExportCoordinator` + `IExportProcessor` implementations
- **WorkerBridge**: BIM Worker contract implementation (`TaskFile` / `ResultFile` XML; see [`Docs/BimPluginContract.md`](Docs/BimPluginContract.md)); production executor `TaskExecutor` in host (`RevitBIMFusion/Infrastructure/Worker/`)

## Key Configuration Files

- **Directory.Build.props**: Global MSBuild properties including Revit version mapping, target frameworks, nullable reference types configuration
- **Directory.Packages.props**: Centralized NuGet package version management
- **Directory.Build.targets**: Common build targets
- **RevitBIMFusion.addin**: Revit add-in manifest

## Development Guidelines

### Code Style and Priorities

See [CODESTYLEGUIDE.md](CODESTYLEGUIDE.md) — programming priorities (stability → simplicity → performance) and all C# and Revit API coding conventions.

### Documentation Standards
- **ALWAYS read the relevant `AGENTS.md` before touching a module** — it contains constraints not obvious from the code.
- **ALWAYS update documentation when making changes**: if you add/remove/rename a class, method, public API, or configuration, update the corresponding `AGENTS.md` or `Docs/*.md` file in the same commit.
- When adding a new module, create its `AGENTS.md` following the structure of existing ones.
- When changing contract formats (e.g. `TaskFile`/`ResultFile` XML), update [`Docs/BimPluginContract.md`](Docs/BimPluginContract.md).
- When changing the architecture, startup flow, or command pattern, update [`Docs/Architecture.md`](Docs/Architecture.md).
- Stale documentation is treated as a bug — a PR that changes behaviour without updating docs will be rejected.

## Module-Specific Documentation

Each module has its own `AGENTS.md` — load only what's relevant to the task to keep context lean:

| Module | AGENTS.md | Contents |
|--------|-----------|-----------|
| RevitBIMFusion (host) | [`RevitBIMFusion/AGENTS.md`](RevitBIMFusion/AGENTS.md) | `AppServices` composition, ribbon (single `Worker` button), `WorkerCommand` |
| ExportModule | [`ExportModule/AGENTS.md`](ExportModule/AGENTS.md) | Export flow, IExportProcessor, adding new formats |
| WorkerBridge | [`WorkerBridge/AGENTS.md`](WorkerBridge/AGENTS.md) | TaskFile/ResultFile contract, atomic write, TaskExecutor |
| CommonUtils | [`CommonUtils/AGENTS.md`](CommonUtils/AGENTS.md) | logging, file system utilities |
| RevitUtils | [`RevitUtils/AGENTS.md`](RevitUtils/AGENTS.md) | Revit API helpers by category (geometry, params, views, etc.) |

## Documentation

- [`Docs/Architecture.md`](Docs/Architecture.md) — solution structure, startup flow, command pattern
- [`Docs/BimPluginContract.md`](Docs/BimPluginContract.md) — TaskFile/ResultFile XML contract (WorkerBridge)

<!-- gitnexus:start -->
# GitNexus — Code Intelligence

This project is indexed by GitNexus as **RevitBIMFusion** (1254 symbols, 2553 relationships, 102 execution flows). Use the GitNexus MCP tools to understand code, assess impact, and navigate safely.

> Index stale? Run `node .gitnexus/run.cjs analyze` from the project root — it auto-selects an available runner. No `.gitnexus/run.cjs` yet? `npx gitnexus analyze` (npm 11 crash → `npm i -g gitnexus`; #1939).

## Always Do

- **MUST run impact analysis before editing any symbol.** Before modifying a function, class, or method, run `impact({target: "symbolName", direction: "upstream"})` and report the blast radius (direct callers, affected processes, risk level) to the user.
- **MUST run `detect_changes()` before committing** to verify your changes only affect expected symbols and execution flows. For regression review, compare against the default branch: `detect_changes({scope: "compare", base_ref: "master"})`.
- **MUST warn the user** if impact analysis returns HIGH or CRITICAL risk before proceeding with edits.
- When exploring unfamiliar code, use `query({search_query: "concept"})` to find execution flows instead of grepping. It returns process-grouped results ranked by relevance.
- When you need full context on a specific symbol — callers, callees, which execution flows it participates in — use `context({name: "symbolName"})`.
- For security review, `explain({target: "fileOrSymbol"})` lists taint findings (source→sink flows; needs `analyze --pdg`).

## Never Do

- NEVER edit a function, class, or method without first running `impact` on it.
- NEVER ignore HIGH or CRITICAL risk warnings from impact analysis.
- NEVER rename symbols with find-and-replace — use `rename` which understands the call graph.
- NEVER commit changes without running `detect_changes()` to check affected scope.

## Resources

| Resource | Use for |
|----------|---------|
| `gitnexus://repo/RevitBIMFusion/context` | Codebase overview, check index freshness |
| `gitnexus://repo/RevitBIMFusion/clusters` | All functional areas |
| `gitnexus://repo/RevitBIMFusion/processes` | All execution flows |
| `gitnexus://repo/RevitBIMFusion/process/{name}` | Step-by-step execution trace |

## CLI

| Task | Read this skill file |
|------|---------------------|
| Understand architecture / "How does X work?" | `.claude/skills/gitnexus/gitnexus-exploring/SKILL.md` |
| Blast radius / "What breaks if I change X?" | `.claude/skills/gitnexus/gitnexus-impact-analysis/SKILL.md` |
| Trace bugs / "Why is X failing?" | `.claude/skills/gitnexus/gitnexus-debugging/SKILL.md` |
| Rename / extract / split / refactor | `.claude/skills/gitnexus/gitnexus-refactoring/SKILL.md` |
| Tools, resources, schema reference | `.claude/skills/gitnexus/gitnexus-guide/SKILL.md` |
| Index, status, clean, wiki CLI commands | `.claude/skills/gitnexus/gitnexus-cli/SKILL.md` |

<!-- gitnexus:end -->
