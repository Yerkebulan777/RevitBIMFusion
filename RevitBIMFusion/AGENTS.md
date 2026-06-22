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

## Worker Contract and CLI Layout

The host's only command (`WorkerCommand`) is invoked by the external orchestrator as:

```text
Revit.exe /command "WORKER" "C:\Users\<user>\Documents\RevitBIMFusion\TaskDirectory\task_42_abc.json"
```

Exactly four argv positions, strictly positional. `args[2]` is the fixed dispatcher literal `"WORKER"` — it exists only to satisfy Revit API's external-command selection and is **not** the export type. The real command (PDF / DWG / NWC) lives in `TaskFile.commandText` and is read by `BimTaskExecutor._commandMap` from the JSON, not from argv. The dispatcher literal is exposed as `WorkerBridge.Services.TaskFilePathResolver.DispatcherLiteral` and must stay in sync with the orchestrator's `ArgumentsTemplate`.

Do not pass `task.FilePath` (the `.rvt`) as a Revit file-open argument; the add-in opens it itself with `Audit = true` and `DetachFromCentralOption.DetachAndPreserveWorksets` (see `BimTaskExecutor.CreateWorkerOpenOptions`). Do not insert extra flags (`/language`, `/nosplash`, etc.) between the dispatcher and `taskFilePath` — the layout is positional and rejects any deviation.

Full contract, error-message rules, and orchestrator-side processing live in `Docs/BimPluginContract.md`. The WorkerBridge self-check protocol (3-TFM build, schema parity, smoke test, cross-repo appsettings sync) is in `WorkerBridge/AGENTS.md → Self-Check Protocol` and is mandatory before any PR that touches `WorkerBridge/`.
