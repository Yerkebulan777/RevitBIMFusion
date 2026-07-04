# CLAUDE.md

Guidance for Claude Code (claude.ai/code) working in this repo.

## Project Overview

RevitBIMFusion: Autodesk Revit add-in for BIM automation. Supports Revit 2019-2026 via explicit host composition, command handlers, structured logging.

## ⚠️ CRITICAL: Cross-Platform Compatibility

**ALL code MUST be compatible with all target platforms**

| Revit | Target Framework |
|-------|-----------------|
| 2019 | .NET Framework 4.7 |
| 2023, 2024 | .NET Framework 4.8 |
| 2025, 2026 | .NET 8.0-windows |

- Write platform-agnostic code when possible
- Use `#if NET5_0_OR_GREATER` or `#if !NET5_0_OR_GREATER` ONLY when framework APIs differ
- **ALWAYS test on ALL 3 key configs:** `Debug.R19` (net47), `Debug.R23` (net48), `Debug.R26` (net8.0-windows)
- NEVER use .NET 8.0-exclusive APIs without conditional compilation guards
- NEVER assume single framework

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
Covers all .NET runtimes. Skipping any blocks PR.

### Running/Debugging
- Revit launches on debug start (F5 in Visual Studio)
- `LaunchRevit` property controls this
- Add-in auto-deploys to Revit's AddIns folder

## Architecture

### Module System
Modular layout; host wires services manually:

1. **Composition Root**: `RevitBIMFusion.Infrastructure.AppServices.Initialize()` constructs long-lived services and processors.
2. **Handler Resolution**: `HandlerRegistry.SetResolver(...)` publishes host resolver for dispatched commands.
3. **Service Lifetime**: handlers created per command; stateless services/processors reused by `AppServices`.

To add new module:
1. Create module project + implementation classes.
2. Add project reference to `RevitBIMFusion.csproj`.
3. Construct module services/processors in `AppServices.Initialize()`.
4. Register handler creation in `AppServices.ResolveHandlerType(...)`.
5. Add dispatched command + ribbon button in host.

### Command Pattern
Commands use dispatch pattern — separates Revit API plumbing from business logic:

1. **Dispatched Command** (in `RevitBIMFusion/Commands/Dispatched/`):
   - Inherits `RevitCommand<THandler>`
   - Decorated with `[Transaction(TransactionMode)]` + `[Regeneration(RegenerationOption)]` from `Autodesk.Revit.Attributes` (Revit requires via reflection)
   - Resolves handler through `HandlerRegistry`, initialized by `AppServices`

2. **Command Handler** (in module's `Commands/` folder):
   - Implements `ICommandHandler`
   - Dependencies via constructor injection
   - Business logic in `Execute(CommandContext, out string)`
   - Returns `Result.Succeeded`, `Result.Failed`, or `Result.Cancelled`

Example:
```csharp
// In RevitBIMFusion/Commands/Dispatched/
[Transaction(TransactionMode.ReadOnly)]
[Regeneration(RegenerationOption.Manual)]
public sealed class MyDispatchedCommand : RevitCommand<MyHandler>;

// In YourModule/Commands/
public sealed class MyHandler(ILogger<MyHandler> logger, MyService service) : ICommandHandler
{
    public Result Execute(CommandContext context, out string message)
    {
        // Business logic here — use context.Document, context.UiDocument, context.ActiveView, context.Selection
        message = "Success";
        return Result.Succeeded;
    }
}
```

### Composition
- Services wired explicitly in `AppServices`; no active `Microsoft.Extensions.DependencyInjection` container.
- Constructor injection used for handlers and services; `AppServices` supplies dependencies directly.
- No convention-based registration; adding dependency requires explicit composition root update.

### Logging
- Use `Microsoft.Extensions.Logging.ILogger<T>` via constructor injection
- Log directory: `~/Documents/RevitBIMFusion/`
- Startup records: `~/Documents/RevitBIMFusion/RevitBIMFusion.log`
- Per-task: `Logs/{RevitFileName}_{CommandText}_{CommandId}.log`
- In-house `CommonUtils.Logging` backend: synchronous append-per-record file output
- Structured logging: `_logger.LogInformation("Processing {Count} items", count)`

### MVVM Pattern
**Not used.** Architecture is handler-based (`ICommandHandler` in `CommonUtils.Commands` invoked by `RevitCommand<THandler>`). No `ViewModels/`, no XAML `Views/`, no `CommunityToolkit.Mvvm`. Future WPF module: use standard WPF `UserControl` + code-behind + constructor-injected services.

## Project Structure

### Core Projects
- **RevitBIMFusion**: Main add-in entry, `AppServices` composition root, ribbon UI, command dispatchers
- **CommonUtils**: Shared utilities, logging, file helpers
- **RevitUtils**: Revit API helpers and extension methods

### Feature Modules
- **ExportModule**: Export to PDF, DWG, NWC via `ExportCoordinator` + `IExportProcessor` implementations
- **WorkerBridge**: BIM Worker contract (`TaskFile` / `ResultFile` XML; see [`Docs/BimPluginContract.md`](Docs/BimPluginContract.md)); production executor `TaskExecutor` in host (`RevitBIMFusion/Infrastructure/Worker/`)

## Key Configuration Files

- **Directory.Build.props**: Global MSBuild properties — Revit version mapping, target frameworks, nullable reference types
- **Directory.Packages.props**: Centralized NuGet package versions
- **Directory.Build.targets**: Common build targets
- **RevitBIMFusion.addin**: Revit add-in manifest

## Development Guidelines

### Code Style and Priorities

See [CODESTYLEGUIDE.md](CODESTYLEGUIDE.md) — priorities (stability → simplicity → performance) and C# + Revit API conventions.

### Documentation Standards
- **ALWAYS read relevant `AGENTS.md` before touching a module** — contains constraints not obvious from code.
- **ALWAYS update docs when making changes**: add/remove/rename class, method, public API, or config → update `AGENTS.md` or `Docs/*.md` in same commit.
- New module → create `AGENTS.md` matching existing structure.
- Contract format changes (e.g. `TaskFile`/`ResultFile` XML) → update [`Docs/BimPluginContract.md`](Docs/BimPluginContract.md).
- Architecture/startup/command pattern changes → update [`Docs/Architecture.md`](Docs/Architecture.md).
- Stale docs = bug. PR changing behavior without updating docs gets rejected.

### Common Patterns

Transactions, `FilteredElementCollector`, conditional compilation examples in [`CONTRIBUTING.md`](CONTRIBUTING.md).

## Module-Specific Documentation

Load only what's relevant — keeps context lean:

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

Project indexed by GitNexus as **RevitBIMFusion** (1254 symbols, 2553 relationships, 102 execution flows). Use GitNexus MCP tools to understand code, assess impact, navigate safely.

> Index stale? Run `node .gitnexus/run.cjs analyze` from project root — auto-selects available runner. No `.gitnexus/run.cjs`? `npx gitnexus analyze` (npm 11 crash → `npm i -g gitnexus`; #1939).

## Always Do

- **MUST run impact analysis before editing any symbol.** Before modifying function/class/method, run `impact({target: "symbolName", direction: "upstream"})` and report blast radius (direct callers, affected processes, risk level) to user.
- **MUST run `detect_changes()` before committing** — verifies changes only affect expected symbols and flows. Regression review: `detect_changes({scope: "compare", base_ref: "master"})`.
- **MUST warn user** if impact analysis returns HIGH or CRITICAL risk before proceeding.
- Exploring unfamiliar code: use `query({search_query: "concept"})` to find execution flows instead of grepping. Returns process-grouped results ranked by relevance.
- Full context on symbol (callers, callees, flows): use `context({name: "symbolName"})`.
- Security review: `explain({target: "fileOrSymbol"})` lists taint findings (source→sink flows; needs `analyze --pdg`).

## Never Do

- NEVER edit function/class/method without first running `impact`.
- NEVER ignore HIGH or CRITICAL risk warnings.
- NEVER rename symbols with find-and-replace — use `rename` (understands call graph).
- NEVER commit without `detect_changes()`.

## Resources

| Resource | Use for |
|----------|---------|
| `gitnexus://repo/RevitBIMFusion/context` | Codebase overview, index freshness |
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