# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

RevitBIMFusion is an Autodesk Revit add-in for BIM automation and design tools. It supports Revit 2019-2026 using a modular architecture with dependency injection and structured logging.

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
The application uses a modular architecture where each feature is a separate module:

1. **Module Registration**: Each module has a static `RegisterServices(IServiceCollection)` method
2. **Module Discovery**: Modules are registered in `ServiceCollectionBuilder.Build()`
3. **Service Lifetime**: Use appropriate lifetimes (Transient for stateless, Scoped for command handlers)

Example module structure:
```csharp
public static class YourModule
{
    public static void RegisterServices(IServiceCollection services)
    {
        services.AddScoped<YourCommandHandler>();
        services.AddTransient<YourService>();
    }
}
```

To add a new module:
1. Create project folder with `*Module.cs` containing `RegisterServices` method
2. Register module in `ServiceCollectionBuilder.Build()` in RevitBIMFusion project
3. Add project reference to RevitBIMFusion.csproj

### Command Pattern
Commands follow a dispatch pattern separating Revit API plumbing from business logic:

1. **Dispatched Command** (in `RevitBIMFusion/Commands/Dispatched/`):
   - Inherits `DispatchedRevitCommand<THandler>`
   - Decorated with `[CommandBehavior(TransactionMode, RegenerationOption)]` (replaces old `[Transaction]` + `[Regeneration]` pair)
   - Automatically resolves handler from DI via `GetRequiredService<THandler>()`

2. **Command Handler** (in module's `Commands/` folder):
   - Implements `ICommandHandler`
   - Receives dependencies via constructor injection
   - Contains business logic in `Execute(CommandContext, out string)` method
   - Returns `Result.Succeeded`, `Result.Failed`, or `Result.Cancelled`

Example:
```csharp
// In RevitBIMFusion/Commands/Dispatched/
[CommandBehavior(TransactionMode.ReadOnly, RegenerationOption.Manual)]
public sealed class MyDispatchedCommand : DispatchedRevitCommand<MyHandler>;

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

### Dependency Injection
- Services registered in module's `RegisterServices` method (static, no interface)
- Constructor injection in handlers and services
- Global service access via `ServiceProviderHost.GetRequiredService<T>()` from `CommonUtils.Hosting`
- No convention-based registration; lifetimes are explicit (typically `AddScoped` for handlers, `AddSingleton` for stateless executors, `AddTransient` for short-lived services)

### Logging
- Use `Microsoft.Extensions.Logging.ILogger<T>` via constructor injection
- Log directory: `~/Documents/RevitBIMFusion/`
- Each module (`ExportModule`, `WorkerBridge`) — separate `{Module}.log` file
- Host, CommonUtils, RevitUtils — shared `RevitBIMFusion.log`
- Serilog: Debug sink + File sink, daily rolling interval
- Use structured logging: `_logger.LogInformation("Processing {Count} items", count)`

### MVVM Pattern
- **Not used.** The current architecture is handler-based (`ICommandHandler` in `CommonUtils.Commands` invoked by `DispatchedRevitCommand<THandler>`). No `ViewModels/`, no XAML `Views/`, no `CommunityToolkit.Mvvm` dependency. If a future module needs WPF UI, follow the standard WPF `UserControl` + code-behind pattern and inject services via constructor.

## Project Structure

### Core Projects
- **RevitBIMFusion**: Main add-in entry point, DI setup, ribbon UI, command dispatchers
- **CommonUtils**: Shared utilities, command infrastructure (`ICommandHandler`, `DispatchedRevitCommand<THandler>`, `CommandContext`, `CommandBehaviorAttribute`), hosting (`ServiceProviderHost`)
- **RevitUtils**: Revit API helpers and extension methods

### Feature Modules
- **ExportModule**: Export to various formats (PDF, DWG, NWC) via `ExportCoordinator` + `IExportProcessor` implementations
- **WorkerBridge**: BIM Worker contract implementation (`TaskFile` / `ResultFile` JSON; см. [`Docs/BimPluginContract.md`](Docs/BimPluginContract.md)); production executor `BimTaskExecutor` in host (`RevitBIMFusion/Infrastructure/Worker/`)

## Key Configuration Files

- **Directory.Build.props**: Global MSBuild properties including Revit version mapping, target frameworks, nullable reference types configuration
- **Directory.Packages.props**: Centralized NuGet package version management
- **Directory.Build.targets**: Common build targets
- **RevitBIMFusion.addin**: Revit add-in manifest

## Development Guidelines

### Revit API Constraints
- Commands execute on UI thread - **NO async/await in Execute methods**
- Wrap document modifications in `Transaction` blocks
- Use appropriate transaction modes via `[CommandBehavior(TransactionMode, ...)]` attribute
- Access Revit context via the `CommandContext` parameter passed to `Execute` — use `context.Document`, `context.UiDocument`, `context.ActiveView`, `context.Selection`. Do **not** use static `Context.UiApplication` from Nice3point.Revit.Toolkit (the old static surface on `CommandContext` was removed in favor of the immutable snapshot)

### Code Standards
- **Nullable Reference Types**: Enabled globally in Directory.Build.props - DO NOT add `#nullable enable` to individual files
- Use implicit usings (enabled globally)
- Use latest C# language features compatible with both target frameworks
- Follow constructor injection pattern for dependencies
- Use records for immutable data structures where appropriate

### Documentation Standards
- **ALWAYS read the relevant `AGENTS.md` and any `ALGORITHM.md` before touching a module** — they contain constraints not obvious from the code.
- **ALWAYS update documentation when making changes**: if you add/remove/rename a class, method, public API, or configuration, update the corresponding `AGENTS.md`, `ALGORITHM.md`, or `Docs/*.md` file in the same commit.
- When adding a new module, create its `AGENTS.md` following the structure of existing ones.
- When changing contract formats (e.g. `TaskFile`/`ResultFile` JSON), update [`Docs/BimPluginContract.md`](Docs/BimPluginContract.md).
- When changing the architecture, startup flow, or command pattern, update [`Docs/Architecture.md`](Docs/Architecture.md).
- Stale documentation is treated as a bug — a PR that changes behaviour without updating docs will be rejected.

### Performance Considerations
- Avoid creating many temporary objects in loops when processing large element collections
- Use `IEnumerable<T>` instead of `List<T>` where possible
- Consider caching frequently accessed Revit data
- Be mindful of GC pressure when working with large models
- Minimize transaction count by batching modifications

### Testing Cross-Platform Code
When making changes that could have platform-specific behavior, **always build on ALL 3 key configurations**:
1. `Debug.R19` — .NET Framework 4.7 (Revit 2019)
2. `Debug.R23` — .NET Framework 4.8 (Revit 2023)
3. `Debug.R26` — .NET 8.0-windows (Revit 2026)

These three cover all used .NET runtimes. Do NOT skip any.

### Common Patterns

**Creating a transaction:**
```csharp
using Transaction trans = new(doc, "Transaction Name");
trans.Start();
// Modify document
trans.Commit();
```

**Filtering elements:**
```csharp
var rooms = new FilteredElementCollector(doc)
    .OfClass(typeof(SpatialElement))
    .OfCategory(BuiltInCategory.OST_Rooms)
    .Cast<Room>()
    .Where(r => r.Area > 0);
```

**Conditional compilation for framework differences:**
```csharp
#if NET5_0_OR_GREATER
    var version = Environment.OSVersion.Version;
#else
    var version = GetOSVersionFromRegistry();
#endif
```

## Module-Specific Documentation

Each module has its own `AGENTS.md` — load only what's relevant to the task to keep context lean:

| Module | AGENTS.md | Содержимое |
|--------|-----------|-----------|
| RevitBIMFusion (host) | [`RevitBIMFusion/AGENTS.md`](RevitBIMFusion/AGENTS.md) | DI setup, ribbon, dispatched commands, availability controllers |
| ExportModule | [`ExportModule/AGENTS.md`](ExportModule/AGENTS.md) | Export flow, IExportProcessor, adding new formats |
| WorkerBridge | [`WorkerBridge/AGENTS.md`](WorkerBridge/AGENTS.md) | TaskFile/ResultFile contract, atomic write, BimTaskExecutor |
| CommonUtils | [`CommonUtils/AGENTS.md`](CommonUtils/AGENTS.md) | ICommandHandler, CommandContext, ServiceProviderHost, file system utilities |
| RevitUtils | [`RevitUtils/AGENTS.md`](RevitUtils/AGENTS.md) | Revit API helpers by category (geometry, params, views, etc.) |

Modules may also contain:
- `ModuleName/ALGORITHM.md`: Detailed algorithm documentation

## Documentation

- [`Docs/Architecture.md`](Docs/Architecture.md) — solution structure, startup flow, command pattern
- [`Docs/BimPluginContract.md`](Docs/BimPluginContract.md) — TaskFile/ResultFile JSON contract (WorkerBridge)
- [`Docs/Performance.md`](Docs/Performance.md) — performance patterns for large Revit models
- [`Docs/Modules.md`](Docs/Modules.md) — full module index with file tables
- [`Docs/Recommendations.md`](Docs/Recommendations.md) — strategic recommendations, risk assessment, best practices audit

<!-- gitnexus:start -->
# GitNexus — Code Intelligence

This project is indexed by GitNexus as **RevitBIMFusion** (1048 symbols, 1831 relationships, 77 execution flows). Use the GitNexus MCP tools to understand code, assess impact, and navigate safely.

> Index stale? Run `node .gitnexus/run.cjs analyze` from the project root — it auto-selects an available runner. No `.gitnexus/run.cjs` yet? `npx gitnexus analyze` (npm 11 crash → `npm i -g gitnexus`; #1939).

## Always Do

- **MUST run impact analysis before editing any symbol.** Before modifying a function, class, or method, run `impact({target: "symbolName", direction: "upstream"})` and report the blast radius (direct callers, affected processes, risk level) to the user.
- **MUST run `detect_changes()` before committing** to verify your changes only affect expected symbols and execution flows. For regression review, compare against the default branch: `detect_changes({scope: "compare", base_ref: "master"})`.
- **MUST warn the user** if impact analysis returns HIGH or CRITICAL risk before proceeding with edits.
- When exploring unfamiliar code, use `query({query: "concept"})` to find execution flows instead of grepping. It returns process-grouped results ranked by relevance.
- When you need full context on a specific symbol — callers, callees, which execution flows it participates in — use `context({name: "symbolName"})`.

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
