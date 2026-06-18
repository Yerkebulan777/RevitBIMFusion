# Architecture

## Solution Structure

```
RevitBIMFusion.sln
├── RevitBIMFusion/          # Host: entry point, DI, ribbon, dispatched commands
├── CommonUtils/             # Infrastructure: hosting and file utilities
├── RevitUtils/              # Infrastructure: commands + Revit API helpers
├── ExportModule/            # Feature module: PDF/DWG/NWC export
└── WorkerBridge/            # Bridge adapter: JSON contract tasks (TaskFile/ResultFile)
```

The structure is intentionally flat: all five projects are at the solution root. Host / Module / Bridge / Infrastructure are conceptual categories, not folder names. If the project later gains another bridge or several feature modules, introduce `Bridges/` and `Modules/` folders.

## Project Categories

| Category | Project | Purpose | Identifiers |
|----------|---------|---------|-------------|
| Host | `RevitBIMFusion/` | Add-in entry point, DI root, ribbon, dispatched commands | Implements `IExternalApplication`; contains `ServiceCollectionBuilder.Build()` |
| Module | `ExportModule/` | User-facing feature that does useful work in Revit | Has ribbon buttons and handlers implementing `ICommandHandler` |
| Bridge | `WorkerBridge/` | Adapter to an external system through `TaskFile`/`ResultFile` | Implements a transport/protocol boundary, not a Revit operation itself |
| Infrastructure | `CommonUtils/`, `RevitUtils/` | Stateless helpers and primitives | No own dispatched commands or ribbon buttons |

`XxxModule.RegisterServices(IServiceCollection)` refers to DI registration, not necessarily the feature-module category. For example, `WorkerBridgeModule` is a DI registration class inside a bridge project.

## Explicit DI Registration

All services are registered explicitly in static `XxxModule.RegisterServices(IServiceCollection)` methods. Scrutor is not used.

- `ExportModuleModule.RegisterServices`: processors (`IExportProcessor`), coordinator, handlers, services
- `WorkerBridgeModule.RegisterServices`: `WorkerCommandHandler`
- `ServiceCollectionBuilder.Build()`: `IBimTaskExecutor`, executor selection, Serilog, base services

## Target Frameworks

| Revit | Framework | Configuration | Define |
|-------|-----------|---------------|--------|
| 2019 | .NET Framework 4.7 | R19 | `REVIT2019` |
| 2023 | .NET Framework 4.8 | R23 | `REVIT2023` |
| 2024 | .NET Framework 4.8 | R24 | `REVIT2024` |
| 2025 | .NET 8.0-windows | R25 | `REVIT2025` |
| 2026 | .NET 8.0-windows | R26 | `REVIT2026` |

All code must compile on the three key platforms: .NET Framework 4.7 (R19), .NET Framework 4.8 (R23), and .NET 8.0-windows (R26). Use `#if NET5_0_OR_GREATER` only when platform APIs actually differ.

Build commands, configurations, and cross-target coding rules: [`CLAUDE.md`](../CLAUDE.md).

## CI/CD

GitHub Actions workflow: `.github/workflows/build.yml`

- Trigger: `push` / `pull_request` on `main` and `master`
- Matrix: `Debug.R19`, `Debug.R23`, `Debug.R26` on `windows-latest`
- Restore: `dotnet restore -p:Configuration=<cfg>`
- Build: `dotnet build -c <cfg> --no-restore -p:LaunchRevit=false -p:DeployAddin=false -p:DeployRevitAddin=false`
- NuGet cache is per configuration; the cache key includes `${{ matrix.configuration }}`

`--locked-mode` is intentionally not used because each `packages.lock.json` currently contains the TFM section from the last restore. Matrix restore cannot satisfy strict locked mode without separate lock files per configuration.

## Startup Flow

```
Revit loads the add-in
  └─ Application.OnStartup()
       ├─ ServiceCollectionBuilder.Build()   -> IServiceProvider -> ServiceProviderHost.Services
       └─ RibbonPanelBuilder.Create()        -> ribbon buttons + availability controllers
```

> Every dispatched command (`DwgCommand`, `NwcCommand`, `PrinterPdfCommand`, `WorkerCommand`) is wrapped in a `ToolkitResolveScope` (see `RevitUtils/AGENTS.md → Commands`). On R23+ the scope delegates to `Nice3point.Revit.Toolkit.Helpers.ResolveHelper.BeginAssemblyResolveScope` for plugin-folder assembly resolution; on R19 the scope is a no-op because the API is absent in the 2019.x toolkit.

## Command Pattern

Each command has two classes.

### 1. Dispatched Command

Located in `RevitBIMFusion/Commands/Dispatched/`:

```csharp
[Transaction(TransactionMode.ReadOnly)]
[Regeneration(RegenerationOption.Manual)]
public sealed class MyDispatchedCommand : RevitCommand<MyHandler>;
```

- Revit API entry point.
- `[Transaction]` + `[Regeneration]` set transaction and regeneration modes (Revit requires these exact types via reflection).
- `RevitCommand<THandler>` creates a DI scope, resolves the handler, and passes `CommandContext`.

### 2. Command Handler

Located in the module:

```csharp
public sealed class MyHandler(ILogger<MyHandler> logger, MyService service) : ICommandHandler
{
    public Result Execute(CommandContext context, out string message)
    {
        message = "Success";
        return Result.Succeeded;
    }
}
```

- Business logic lives here.
- Dependencies are received through constructor injection.
- Do not use `async/await`; Revit commands run on the UI thread.

## Module System

Each module is a separate C# project:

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

Modules are registered in `ServiceCollectionBuilder.Build()` in the `RevitBIMFusion` project.

Typical lifetimes:

| Type | Lifetime |
|------|----------|
| Command handler | `Scoped`, one command execution |
| Stateless executor / coordinator | `Singleton` |
| Short-lived service | `Transient` |

`ExportCoordinator` is `Transient` because it holds per-command processor dictionary state.

## CommandContext

Snapshot of Revit state at command invocation time:

| Property | Type | Description |
|----------|------|-------------|
| `Document` | `Document` | Active Revit document |
| `UiDocument` | `UIDocument` | UI wrapper for the document |
| `ActiveView` | `View` | Current active view |
| `Selection` | `Selection` | Current selection |

Do not use static `Context.UiApplication` from Nice3point.Revit.Toolkit. Use `CommandContext`. Implementation details are documented in [`RevitUtils/AGENTS.md`](../RevitUtils/AGENTS.md).

## Logging

- Directory: `~/Documents/RevitBIMFusion/`.
- Each module (`ExportModule`, `WorkerBridge`) writes a separate `{Module}.log`.
- Host, CommonUtils, and RevitUtils write to shared `RevitBIMFusion.log`.
- Serilog sinks: Debug + File, daily rolling interval.

Logging conventions (structured placeholders, levels, rules): [`CLAUDE.md → Logging`](../CLAUDE.md).

## Feature Modules

### ExportModule

Exports documents to PDF through virtual printers, DWG, and NWC. The ribbon has three separate buttons: PDF, DWG, and NWC.

```
PrinterPdfCommand   DwgCommand   NwcCommand
  └─ PrinterPdfHandler
       └─ ExportSingleHandler
            └─ ExportCoordinator [DI: IEnumerable<IExportProcessor>]
                 ├─ PrinterPdfProcessor
                 ├─ DwgExportProcessor
                 └─ NwcExportProcessor
```

The old internal Revit PDF exporter (`PDFExportOptions`, `doc.Export`) has been removed. `PrinterPdfProcessor` prints each sheet to a temporary PDF through a virtual printer and merges results through iTextSharp. PDF export is available on all supported Revit versions, including 2019.

Adding a new format means implementing `IExportProcessor`, adding a handler, adding a dispatched command, registering services, and adding a ribbon button.

## Bridges

### WorkerBridge

Accepts tasks through the JSON contract (`TaskFile` / `ResultFile`). Full specification: [`Docs/BimPluginContract.md`](BimPluginContract.md).

```
WorkerCommand
  └─ WorkerCommandHandler
       ├─ TaskFileParser
       ├─ IBimTaskExecutor
       └─ ResultFileWriter
```

`BimTaskExecutor` lives in `RevitBIMFusion/Infrastructure/Worker/` and delegates to `ExportCoordinator` from `ExportModule`. The executor is selected in `ServiceCollectionBuilder` through `RevitBIMFusion/appsettings.json`: `WorkerBridge.ExecutorType = "Production"` registers `BimTaskExecutor`; `"Mock"` registers `MockBimTaskExecutor`.

WorkerBridge is a bridge, not a feature module. It adapts an external system to the add-in.

## Add a New Module

1. Create a C# project `YourModule`.
2. Add `YourModule.cs` with `static RegisterServices(IServiceCollection)`.
3. Add `<ProjectReference>` in `RevitBIMFusion.csproj`.
4. Call `YourModule.RegisterServices(services)` in `ServiceCollectionBuilder.Build()`.
5. Create a dispatched command in `RevitBIMFusion/Commands/Dispatched/`.
6. Add a button in `RibbonPanelBuilder`.

Existing dispatched commands, ribbon buttons, and availability controllers are documented in [`RevitBIMFusion/AGENTS.md`](../RevitBIMFusion/AGENTS.md).
