# RevitBIMFusion (Host) — AI Agent Guide

> Code conventions and priorities: [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md).

Add-in entry point, DI composition, Revit ribbon, and command dispatchers.

## Structure

```
RevitBIMFusion/
├── Application.cs                              # ExternalApplication: DI startup + ribbon
├── Commands/
│   └── Dispatched/
│       └── WorkerCommand.cs                    # Worker Bridge — single ribbon button
└── Infrastructure/
    ├── AppServices.cs                          # Manual composition root + logger setup
    ├── Ui/
    │   └── RibbonPanelBuilder.cs               # Single-button ribbon (Worker only)
    └── Worker/
        └── BimTaskExecutor.cs                  # Production IBimTaskExecutor implementation
```

## Startup Flow

```
Revit loads the add-in
  └─ Application.OnStartup()
       ├─ AssemblyResolver.Install()                # RevitUtils.Hosting — MUST run first, see note below
       ├─ AppServices.Initialize()
       │    ├─ ConfigureLogging()                  # CommonUtils.Logging files under Documents/RevitBIMFusion
       │    ├─ construct export services/processors/coordinator
       │    ├─ IBimTaskExecutor = new BimTaskExecutor(...)   # only implementation; no config switch
       │    └─ HandlerRegistry.SetResolver(...)
       └─ RibbonPanelBuilder.Create(uiApp)
            └─ panel.AddPushButton<WorkerCommand>(" Worker ")   # panel "Commands" on the "RevitBIMFusion" ribbon tab
```

`AssemblyResolver.Install()` must run before `AppServices.Initialize()`: the composition root transitively pulls in `Microsoft.Extensions.Logging`/`System.Text.Json`, which fail to resolve correctly if another add-in already loaded an incompatible version into the shared `AppDomain`. See [`RevitUtils/AGENTS.md → Hosting`](../RevitUtils/AGENTS.md).

> Each dispatched command runs inside a `ToolkitResolveScope` (see `RevitUtils/AGENTS.md → Commands`) so assemblies living in the add-in folder resolve automatically on R23+ via `Nice3point.Revit.Toolkit.ResolveHelper`. On R19 the scope is a no-op because the API is not present in the 2019.x toolkit.

## Add a New Module

1. Add a `ProjectReference` to the new module in `RevitBIMFusion.csproj`.
2. Construct the module services/processors in `AppServices.Initialize()`.
3. Add handler creation to `AppServices.ResolveHandlerType(...)`.
4. Create `YourDispatchedCommand : RevitCommand<YourHandler>` in `Commands/Dispatched/`.
5. Add the button in `RibbonPanelBuilder.Create()`.

## Availability Controllers

Removed. The legacy `ViewAvailability` controller (PDF/DWG/NWC buttons) was deleted when the three export buttons were removed; the Worker button has no availability guard — it is always enabled.

## Execution Paths

The host has exactly one execution path: the WorkerBridge. The three legacy format buttons
(PDF, DWG, NWC) were removed. PDF, DWG, and NWC are still exportable — but only when the
external Worker drives them through a `TaskFile` (see `WorkerBridge/AGENTS.md`).
