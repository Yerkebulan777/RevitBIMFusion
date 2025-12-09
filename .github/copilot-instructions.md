# GitHub Copilot Instructions for RevitBIMFusion

## Architecture Overview

This is a **multi-version Revit add-in** for architectural BIM analysis, specifically apartment calculations and AI-assisted workflows. The solution uses a **modular architecture** with dependency injection and supports Revit 2023-2026 across different .NET frameworks.

### Key Components
- **RevitBIMFusion** (Core): Main add-in host with DI container
- **ApartmentCalculator**: Room analysis, grouping, and apartment boundary detection
- **AIAssistant/AIManager/AIFramework**: OpenAI integration for intelligent assistance
- **CommonUtils/RevitUtils**: Shared utilities and Revit API helpers

## Multi-Version Build System

### Target Framework Patterns
```xml
<!-- Always use conditional compilation directives -->
#if REVIT2023 || REVIT2024
    // .NET Framework 4.8 code
#elif REVIT2025 || REVIT2026
    // .NET 8.0 code
#endif
```

### Build Configurations
- Debug/Release configurations for each Revit version: `Debug R23`, `Debug R24`, `Debug R25`, `Debug R26`
- Use `$(RevitVersion)` MSBuild property for version-specific logic
- ILRepack excludes Revit assemblies: `RevitAPI.dll`, `RevitAPIUI.dll`, `UIFramework.dll`

## Critical Development Patterns

### Dependency Injection Setup
```csharp
// Host.cs pattern - all services registered in AddApplicationOptions()
public static T GetService<T>() where T : class
{
    return _host!.Services.GetRequiredService<T>();
}
```

### Room Analysis Workflow
1. **BuildingAnalyzer.Analyze()** - Extract room data from Revit document
2. **RoomMappingManager.LoadMappingsFromXml()** - Load room type mappings
3. **ApartmentAreaCalculator.ProcessRooms()** - Group rooms into apartments
4. **Parameter assignment** via `ParameterHelper.SetParameterValue()`

### Logging Pattern
```csharp
// Always use Microsoft.Extensions.Logging.ILogger<T> with dependency injection
private readonly ILogger<YourClass> _logger;

public YourClass(ILogger<YourClass> logger)
{
    _logger = logger ?? throw new ArgumentNullException(nameof(logger));
}

// Use structured logging methods
_logger.LogInformation("Processing {Count} items", count);
_logger.LogWarning("Issue detected: {Issue}", issue);
_logger.LogError(ex, "Operation failed for {Entity}", entity);
```

### Parameter Setting Convention
```csharp
// Use specific parameter names for BIM data
ParameterHelper.SetParameterValue(room, "BI_Квартира", apartmentNumber, StorageType.Double);
ParameterHelper.SetParameterValue(room, "BI_Площадь_Квартиры_Общая", totalArea, StorageType.Double);
```

## Essential File Locations

### Configuration Files
- `Directory.Build.props` - Global MSBuild properties and Revit version targeting
- `Directory.Packages.props` - Centralized package version management
- `ApartmentCalculator/Data/RoomMappings.xml` - Room classification mappings

### Key Interfaces
- `ILogger<T>` - Standardized logging using Microsoft.Extensions.Logging
- `RoomInfo` - Core data model for room analysis
- `ApartmentInfo` - Apartment grouping results

## Build and Debug Commands

```bash
# Build specific Revit version
dotnet build -c "Debug R25"

# Clean all versions
dotnet clean

# Rebuild for all versions (use solution configurations)
msbuild RevitBIMFusion.sln /p:Configuration="Debug R25" /p:Platform="Any CPU"
```

## Integration Points

### Revit API Usage
- Always wrap Revit operations in `Transaction` blocks
- Use `Nice3point.Revit.Toolkit` extensions for modern C# patterns
- External command pattern: `IExternalCommand` with `[Transaction(TransactionMode.Manual)]`

### AI Integration
- OpenAI models configured via `AIFramework.Models.AIModel`
- Response caching and token tracking built-in
- Settings encrypted and stored via `SettingsManager`

### Data Flow
1. **Revit Document** → `BuildingAnalyzer` → `RoomInfo[]`
2. **RoomInfo[]** → `ApartmentAreaCalculator` → `ApartmentInfo[]` 
3. **ApartmentInfo[]** → Parameter assignment back to Revit elements

## Common Gotchas

- **Nullable Reference Types**: Enabled globally - don't add `#nullable enable` to individual files
- **Assembly Loading**: Use `AssemblyResolver.Instance` for proper dependency resolution
- **String Comparison**: Room mapping uses `StringComparer.OrdinalIgnoreCase` for Russian text
- **Revit Context**: External commands run on Revit UI thread - no async/await in Execute methods

## Testing Strategy

- Module tests should mock `ILogger<T>` and Revit document interactions
- Use dependency injection to isolate business logic from Revit API
- Test room grouping logic independently of Revit document structure