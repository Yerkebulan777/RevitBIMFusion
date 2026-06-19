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
    ├── AppServices.cs                          # Manual composition root + logger setup
    ├── Ui/
    │   └── RibbonPanelBuilder.cs               # Ribbon panel and button creation
    ├── Availability/                           # Availability controller
    │   └── ViewAvailability.cs
    ├── Worker/
    │   ├── BimTaskExecutor.cs                  # Production IBimTaskExecutor implementation
    │   └── MockBimTaskExecutor.cs              # Mock executor for WorkerBridge debugging
```

## Startup Flow

```
Revit loads the add-in
  └─ Application.OnStartup(UIControlledApplication)
       ├─ AppServices.Initialize()
       │    ├─ ConfigureLogging()                  # CommonUtils.Logging files under Documents/RevitBIMFusion
       │    ├─ construct export services/processors/coordinator
       │    ├─ appsettings.json → WorkerBridge.ExecutorType
       │    ├─ IBimTaskExecutor = BimTaskExecutor | MockBimTaskExecutor
       │    └─ HandlerRegistry.SetResolver(...)
       └─ RibbonPanelBuilder.Create(uiApp)
            ├─ panel.AddPushButton<DwgCommand>(...)
            ├─ panel.AddPushButton<NwcCommand>(...)
            ├─ panel.AddPushButton<PrinterPdfCommand>(...)
            └─ panel.AddPushButton<WorkerCommand>(...)
```

> Each dispatched command runs inside a `ToolkitResolveScope` (see `RevitUtils/AGENTS.md → Commands`) so assemblies living in the add-in folder resolve automatically on R23+ via `Nice3point.Revit.Toolkit.ResolveHelper`. On R19 the scope is a no-op because the API is not present in the 2019.x toolkit.

## Add a New Module

1. Add a `ProjectReference` to the new module in `RevitBIMFusion.csproj`.
2. Construct the module services/processors in `AppServices.Initialize()`.
3. Add handler creation to `AppServices.ResolveHandlerType(...)`.
4. Create `YourDispatchedCommand : RevitCommand<YourHandler>` in `Commands/Dispatched/`.
5. Add the button in `RibbonPanelBuilder.Create()`.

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
