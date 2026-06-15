# AGENTS.md

This file provides guidance to WARP (warp.dev) when working with code in this repository.

## Project Overview

RevitBIMFusion is a multi-version Autodesk Revit add-in for BIM automation. It supports Revit 2023-2026 across different .NET frameworks using a modular architecture with dependency injection.

## Build Commands

```powershell
# Build specific Revit version
dotnet build -c "Debug R25"
dotnet build -c "Release R26"

# Build with MSBuild (alternative)
msbuild RevitBIMFusion.sln /p:Configuration="Debug R25" /p:Platform="Any CPU"

# Clean
dotnet clean
```

Build configurations: `Debug R19`, `Debug R23`, `Debug R24`, `Debug R25`, `Debug R26`, `Release R19`, `Release R23`, `Release R24`, `Release R25`, `Release R26`

## Target Framework Mapping

| Revit Version | Framework | Compiler Directive |
|---------------|-----------|-------------------|
| 2023, 2024 | net48 | `REVIT2023`, `REVIT2024` |
| 2025, 2026 | net8.0-windows | `REVIT2025`, `REVIT2026` |

### **⚠️ CRITICAL: Universal Code Requirement**

**ALL code MUST work on BOTH .NET Framework 4.8 AND .NET 8.0-windows**

**Rules for writing universal code:**
1. ✅ Write framework-agnostic code whenever possible (no conditional compilation needed)
2. ✅ Use `#if NET5_0_OR_GREATER` or `#if !NET5_0_OR_GREATER` only when framework APIs differ
3. ✅ Always test on both `Debug.R23` (net48) and `Debug.R25` (net8.0-windows)
4. ❌ Never use .NET 8.0-only APIs without conditional compilation guards
5. ❌ Never assume only one framework will be used

**Example of conditional compilation when needed:**
```csharp
#if REVIT2023 || REVIT2024
    // .NET Framework 4.8 specific code
#elif REVIT2025 || REVIT2026
    // .NET 8.0 specific code
#endif

// For framework-level differences (preferred):
#if NET5_0_OR_GREATER
    var version = Environment.OSVersion.Version;  // Works reliably on .NET 5+
#else
    var version = GetVersionFromRegistry();  // Fallback for .NET Framework 4.8
#endif
```

## Architecture

### Module System
Each feature module exposes a static `XxxModule.RegisterServices(IServiceCollection)` method. Modules are wired explicitly in `RevitBIMFusion/Infrastructure/Hosting/ServiceCollectionBuilder.Build()` — there is **no runtime auto-discovery** and no `IServiceModule` interface.

```csharp
public static class YourModule
{
    public static void RegisterServices(IServiceCollection services)
    {
        services.AddScoped<YourHandler>();
        services.AddTransient<YourService>();
    }
}
```

### Command Pattern
Commands use a generic dispatch pattern:
1. `DispatchedRevitCommand<THandler>` (Revit `IExternalCommand` wrapper, inherits `ExternalCommand` from `Nice3point.Revit.Toolkit`)
2. Handler resolved from DI by generic type parameter via `GetRequiredService<THandler>()`
3. `ICommandHandler.Execute(CommandContext, out string message)` executes business logic and returns a Revit `Result`
4. The dispatcher wraps `handler.Execute` in `try/catch` and converts exceptions into `Result.Failed` + `ErrorMessage`
5. Optional clipboard copy gated by `[CopyResultToClipboard]` attribute on the dispatched class

To add a new command:
1. Create handler implementing `ICommandHandler` in your module (and register it in your module's `RegisterServices` with `services.AddScoped<YourHandler>()`)
2. Wire the module's `RegisterServices` call in `RevitBIMFusion/Infrastructure/Hosting/ServiceCollectionBuilder.Build()` (and add `<ProjectReference>` in `RevitBIMFusion.csproj`)
3. Create dispatched command in `RevitBIMFusion/Commands/Dispatched/` inheriting `DispatchedRevitCommand<YourHandler>`, decorate with `[CommandBehavior(TransactionMode, RegenerationOption)]`
4. Add a ribbon button in `RevitBIMFusion/Infrastructure/Ui/RibbonPanelBuilder.cs` via `panel.AddPushButton<YourDispatchedCommand>(...)`

### Dependency Injection
Services accessed via `ServiceProviderHost.GetRequiredService<T>()` or constructor injection in handlers. `ServiceProviderHost.Services` is the single root provider.

### Logging
Use `Microsoft.Extensions.Logging.ILogger<T>` via DI:
```csharp
private readonly ILogger<YourClass> _logger;
public YourClass(ILogger<YourClass> logger) => _logger = logger;
_logger.LogInformation("Processing {Count} items", count);
```
Logs stored in `~/Documents/RevitBIMFusion/RevitBIMFusion.log` (Serilog file sink).

## Key Modules

- **RevitBIMFusion**: Host add-in, DI setup, ribbon UI, command dispatchers
- **ExportModule**: Export to PDF / DWG / NWC via `ExportCoordinator` and `IExportProcessor` implementations
- **WorkerBridge**: BIM Worker contract implementation — `TaskFile` / `ResultFile` JSON (см. [`Docs/BimPluginContract.md`](Docs/BimPluginContract.md)); `MockBimTaskExecutor` (30-300s delay, 20% failure) / `WorkerCommandHandler`
- **CommonUtils**: Shared utilities, command infrastructure (`ICommandHandler`, `DispatchedRevitCommand<THandler>`, `CommandContext`, `CommandBehaviorAttribute`, `CopyResultToClipboardAttribute`), hosting (`ServiceProviderHost`), file system helpers
- **RevitUtils**: Revit API helpers and extensions (CategoryHelper, GeometryHelper, ParameterHelper, etc.)

## Configuration Files

- `Directory.Build.props`: Global MSBuild properties, Revit version targeting, nullable settings
- `Directory.Packages.props`: Centralized NuGet package versions
- `RevitBIMFusion.addin`: Revit add-in manifest

## Critical Gotchas

- **Nullable Reference Types**: Enabled globally in `Directory.Build.props` — do NOT add `#nullable enable` to individual files
- **ILRepack**: Excludes Revit assemblies (`RevitAPI*.dll`, `UIFramework.dll`, `AdWindows.dll`)
- **Revit Context**: External commands run on UI thread — no `async/await` in `Execute` methods
- **Transactions**: Always wrap Revit document modifications in `Transaction` blocks
- **Universal Code**: All code must compile on `net47` (R19), `net48` (R23/R24) and `net8.0-windows` (R25/R26). Use `#if NET5_0_OR_GREATER` (or `#if NET48_OR_GREATER` / `#if NET47_OR_GREATER` if needed) when framework APIs differ.
- **Build configurations**: Use the **dot** form — `Debug.R25`, `Release.R26` — when running `dotnet build` (the space form `Debug R25` is the VS Configuration Manager display name).

## Functional Algorithms (AI guidance)

### Project flow (high level)
- Revit loads add-in → `Application` (Nice3point `ExternalApplication`) starts → `ServiceCollectionBuilder.Build()` constructs the DI provider → ribbon panel is created via `RibbonPanelBuilder.Create()` → user clicks a button → `DispatchedRevitCommand<THandler>.Execute` runs → dispatcher resolves handler from DI scope → handler runs business logic → `Result` is reported to Revit.
- Handler orchestrates services; all Revit modifications happen inside transactions.
- Dispatcher logs `Command {Command} started` / `completed with {Result}` / `threw` and (optionally) copies the result message to the clipboard.

### Module-specific notes
- `ExportModule` and `WorkerBridge` both ship their own `ALGORITHM.md`. New modules are encouraged to follow the same pattern.

## Module AGENTS.md

Load the relevant file to get module-specific context without loading everything:

| Module | File | Содержимое |
|--------|------|-----------|
| RevitBIMFusion (host) | [`RevitBIMFusion/AGENTS.md`](RevitBIMFusion/AGENTS.md) | DI setup, ribbon, dispatched commands, availability controllers |
| ExportModule | [`ExportModule/AGENTS.md`](ExportModule/AGENTS.md) | Export flow, IExportProcessor, adding new formats |
| WorkerBridge | [`WorkerBridge/AGENTS.md`](WorkerBridge/AGENTS.md) | TaskFile/ResultFile contract, atomic write, mock executor |
| CommonUtils | [`CommonUtils/AGENTS.md`](CommonUtils/AGENTS.md) | ICommandHandler, CommandContext, ServiceProviderHost, utilities |
| RevitUtils | [`RevitUtils/AGENTS.md`](RevitUtils/AGENTS.md) | Revit API helpers by category (geometry, params, views, etc.) |

## Documentation

- [`Docs/Architecture.md`](Docs/Architecture.md) — solution structure, startup flow, command pattern, module system
- [`Docs/BimPluginContract.md`](Docs/BimPluginContract.md) — TaskFile/ResultFile JSON contract for WorkerBridge
- [`Docs/Performance.md`](Docs/Performance.md) — performance patterns for Revit element processing
- [`Docs/Modules.md`](Docs/Modules.md) — full module index with file tables

<!-- gitnexus:start -->
# GitNexus — Code Intelligence

This project is indexed by GitNexus as **RevitBIMFusion** (965 symbols, 1605 relationships, 61 execution flows). Use the GitNexus MCP tools to understand code, assess impact, and navigate safely.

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
