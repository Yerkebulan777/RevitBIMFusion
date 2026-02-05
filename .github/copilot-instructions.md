# GitHub Copilot Instructions for RevitBIMFusion

## Architecture Overview

This is a **multi-version Revit add-in** for architectural BIM analysis, specifically apartment calculations and AI-assisted workflows. The solution uses a **modular architecture** with dependency injection and supports Revit 2023-2026 across different .NET frameworks.

### Key Components
- **RevitBIMFusion** (Core): Main add-in host with DI container
- **ApartmentCalculator**: Room analysis, grouping, and apartment boundary detection
- **AIAssistant/AIManager/AIFramework**: OpenAI integration for intelligent assistance
- **CommonUtils/RevitUtils**: Shared utilities and Revit API helpers
- **RespectUI**: Contains window ownership helper (`WindowManager`/`SetOwnerWindow`) for reuse across UI windows

## Multi-Version Build System

### **CRITICAL: Universal Code Requirement**
**ALL code MUST be compatible with BOTH .NET Framework 4.8 AND .NET 8.0-windows**

When writing code:
- ✅ **DO**: Write code that compiles on both frameworks without conditional compilation when possible
- ✅ **DO**: Use conditional compilation (`#if NET5_0_OR_GREATER` or `#if !NET5_0_OR_GREATER`) only when absolutely necessary
- ✅ **DO**: Test builds on both Debug.R23 (net48) and Debug.R25 (net8.0-windows) configurations
- ❌ **DON'T**: Use framework-specific APIs without conditional compilation guards
- ❌ **DON'T**: Assume code will only run on one framework version

**Example of universal code with conditional compilation:**
```csharp
// Universal field initialization
private static readonly Version _osVersion =
#if NET5_0_OR_GREATER
    Environment.OSVersion.Version;
#else
    GetOSVersionFromRegistry();  // Fallback for .NET Framework 4.8
#endif

#if !NET5_0_OR_GREATER
private static Version GetOSVersionFromRegistry()
{
    // Implementation for .NET Framework 4.8 only
}
#endif
```

### Target Framework Patterns
```xml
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

### Dependency Injection Setup// Host.cs pattern - all services registered in AddApplicationOptions()
```csharp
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

### Logging Pattern// Always use Microsoft.Extensions.Logging.ILogger<T> with dependency injection
```csharp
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

### Parameter Setting Convention// Use specific parameter names for BIM data
```csharp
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
- Prefer using Revit API classes (e.g., `XYZ` instead of custom types like `Point3D`)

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

## Unused Methods
- Remove any unused methods from the codebase to maintain clarity and efficiency.