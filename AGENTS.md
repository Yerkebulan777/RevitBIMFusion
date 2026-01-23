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

Use conditional compilation when code differs between framework versions:
```csharp
#if REVIT2023 || REVIT2024
    // .NET Framework 4.8 specific
#elif REVIT2025 || REVIT2026
    // .NET 8.0 specific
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
        services.AddKeyedScoped<ICommandHandler, YourHandler>(nameof(YourHandler));
        services.AddTransient<YourService>();
    }
}
```

### Command Pattern
Commands use a dispatcher pattern:
1. `DispatchedRevitCommand` (Revit IExternalCommand wrapper) → references `CommandId`
2. `CommandDispatcher` → resolves keyed `ICommandHandler` from DI
3. `ICommandHandler.Execute(CommandContext)` → module business logic

To add a new command:
1. Create handler implementing `ICommandHandler` in your module
2. Register handler in module's `RegisterServices` with `AddKeyedScoped<ICommandHandler, YourHandler>(nameof(YourHandler))`
3. Create dispatched command in `RevitBIMFusion/Commands/Dispatched/` inheriting `DispatchedRevitCommand`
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

- **Nullable Reference Types**: Enabled globally in `Directory.Build.props` — do NOT add `#nullable enable` to individual files
- **ILRepack**: Excludes Revit assemblies (`RevitAPI*.dll`, `UIFramework.dll`, `AdWindows.dll`)
- **Revit Context**: External commands run on UI thread — no `async/await` in `Execute` methods
- **Transactions**: Always wrap Revit document modifications in `Transaction` blocks
- **String Comparison**: Room mapping uses `StringComparer.OrdinalIgnoreCase` for Russian text
