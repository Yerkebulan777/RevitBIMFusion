# RevitBIMFusion (Host) — AI Agent Guide

Add-in entry point, DI composition, Revit ribbon, and command dispatchers.

## Structure

```
RevitBIMFusion/
├── Application.cs                              # ExternalApplication: DI startup + ribbon
├── Commands/
│   ├── Dispatched/                             # RevitCommand<THandler> wrappers
│   │   ├── PrinterPdfCommand.cs                # PDF through virtual printer, all Revit versions
│   │   ├── DwgCommand.cs                       # DWG
│   │   ├── NwcCommand.cs                       # NWC
│   │   └── WorkerCommand.cs                    # Worker Bridge
│   └── General/
│       └── StartupCommand.cs
└── Infrastructure/
    ├── Hosting/
    │   └── ServiceCollectionBuilder.cs         # IServiceProvider composition, module registration
    ├── Ui/
    │   └── RibbonPanelBuilder.cs               # Ribbon panel and button creation
    ├── Availability/                           # Availability controller
    │   └── ViewAvailability.cs
    ├── Worker/
    │   ├── BimTaskExecutor.cs                  # Production IBimTaskExecutor implementation
    │   └── MockBimTaskExecutor.cs              # Mock executor for WorkerBridge debugging
    └── DependencyInjection/
        ├── Infrastructure.cs                   # Reserved for cross-module registrations
        ├── LoggingExtensions.cs                # Serilog: file + Debug sink
        └── ServiceCollectionExtensions.cs      # Reserved for future extension points
```

## Startup Flow

```
Revit loads the add-in
  └─ Application.OnStartup(UIControlledApplication)
       ├─ ServiceCollectionBuilder.Build()
       │    ├─ Infrastructure.RegisterServices()   # Serilog, base services
       │    ├─ ExportModuleModule.RegisterServices()
       │    ├─ WorkerBridgeModule.RegisterServices()
       │    ├─ appsettings.json → WorkerBridge.ExecutorType
       │    ├─ IBimTaskExecutor = BimTaskExecutor | MockBimTaskExecutor
       │    └─ ServiceProviderHost.Services = provider
       └─ RibbonPanelBuilder.Create(uiApp)
            ├─ panel.AddPushButton<DwgCommand>(...)
            ├─ panel.AddPushButton<NwcCommand>(...)
            ├─ panel.AddPushButton<PrinterPdfCommand>(...)
            └─ panel.AddPushButton<WorkerCommand>(...)
```

## Add a New Module

1. Add a `ProjectReference` to the new module in `RevitBIMFusion.csproj`.
2. Call `YourModule.RegisterServices(services)` in `ServiceCollectionBuilder.Build()`.
3. Create `YourDispatchedCommand : RevitCommand<YourHandler>` in `Commands/Dispatched/`.
4. Add the button in `RibbonPanelBuilder.Create()`.

## WorkerBridge Executor Config

`RevitBIMFusion/appsettings.json`:

```json
{
  "WorkerBridge": {
    "ExecutorType": "Production"
  }
}
```

| Value | Executor | Purpose |
|-------|----------|---------|
| `Production` | `BimTaskExecutor` | Real export through `ExportCoordinator` |
| `Mock` | `MockBimTaskExecutor` | WorkerBridge debugging without a real export |

## Availability Controllers

Each controller implements `IExternalCommandAvailability.IsCommandAvailable()`.

| Controller | Condition | Used By |
|------------|-----------|---------|
| `ViewAvailability` | Active graphical view | PDF, DWG, NWC buttons |

All three export buttons use the same controller. Export is available while any graphical view is open.
