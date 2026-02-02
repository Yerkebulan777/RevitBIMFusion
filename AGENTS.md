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

Build configurations: `Debug R23`, `Debug R24`, `Debug R25`, `Debug R26`, `Release R23`, `Release R24`, `Release R25`, `Release R26`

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
Each feature module implements `IServiceModule` from `CommonUtils.Modularity`. Modules are auto-discovered at startup by `ServiceProviderHost` scanning assemblies in the output directory.

```csharp
public class YourModule : IServiceModule
{
    public void RegisterServices(IServiceCollection services)
    {
        services.AddScoped<YourHandler>();
        services.AddTransient<YourService>();
    }
}
```

### Command Pattern
Commands use a generic dispatch pattern:
1. `DispatchedRevitCommand<THandler>` (Revit IExternalCommand wrapper)
2. Handler resolved directly from DI by generic type parameter
3. `ICommandHandler.Execute(CommandContext, out string message)` executes business logic and returns a Revit `Result`

To add a new command:
1. Create handler implementing `ICommandHandler` in your module
2. Register handler in module's `RegisterServices` with `services.AddScoped<YourHandler>()`
3. Create dispatched command in `RevitBIMFusion/Commands/Dispatched/` inheriting `DispatchedRevitCommand<YourHandler>`
4. Add ribbon button in `Application.CreateRibbon()`

### Dependency Injection
Services accessed via `ServiceProviderHost.GetRequiredService<T>()` or constructor injection in handlers.

### Logging
Use `Microsoft.Extensions.Logging.ILogger<T>` via DI:
```csharp
private readonly ILogger<YourClass> _logger;
public YourClass(ILogger<YourClass> logger) => _logger = logger;
_logger.LogInformation("Processing {Count} items", count);
```
Logs stored in `~/Documents/RevitBIMFusion/RevitBIMFusion.log`

## Key Modules

- **RevitBIMFusion**: Host add-in, DI setup, ribbon UI
- **Apartography**: Room analysis, apartment boundary detection, area calculation
- **CommonUtils**: Shared utilities, modularity interfaces, command infrastructure
- **RevitUtils**: Revit API helpers and extensions

## Configuration Files

- `Directory.Build.props`: Global MSBuild properties, Revit version targeting, nullable settings
- `Directory.Packages.props`: Centralized NuGet package versions
- `Apartography/Data/RoomMappings.xml`: Room classification mappings for apartment analysis

## Critical Gotchas

- **Nullable Reference Types**: Enabled globally in `Directory.Build.props` вЂ” do NOT add `#nullable enable` to individual files
- **ILRepack**: Excludes Revit assemblies (`RevitAPI*.dll`, `UIFramework.dll`, `AdWindows.dll`)
- **Revit Context**: External commands run on UI thread вЂ” no `async/await` in `Execute` methods
- **Transactions**: Always wrap Revit document modifications in `Transaction` blocks
- **String Comparison**: Room mapping uses `StringComparer.OrdinalIgnoreCase` for Russian text

## Functional Algorithms (AI guidance)

### Project flow (high level)
- Revit loads add-in -> DI container builds -> modules auto-register services.
- Commands run via `DispatchedRevitCommand<THandler>` -> handler resolved from DI.
- Handler orchestrates services; all Revit modifications happen inside transactions.
- Load last parameters -> allow user changes -> save parameters on success.
- Log key steps and errors; do not use `async/await` in `Execute`.

### Module algorithms
- Each module stores its own algorithm in `ModuleName/ALGORITHM.md`.
- Example: `SiteLayout/ALGORITHM.md`.



