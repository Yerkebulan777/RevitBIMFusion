# RevitBIMFusion (Host) вЂ” AI Agent Guide

> Code conventions and priorities: [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md).

Add-in entry point, DI composition, Revit ribbon, and command dispatchers.

## Structure

```
RevitBIMFusion/
в”њв”Ђв”Ђ Application.cs                              # ExternalApplication: DI startup + ribbon
в”њв”Ђв”Ђ Commands/
в”‚   в””в”Ђв”Ђ Dispatched/
в”‚       в””в”Ђв”Ђ WorkerCommand.cs                    # Worker Bridge вЂ” single ribbon button
в””в”Ђв”Ђ Infrastructure/
    в”њв”Ђв”Ђ AppServices.cs                          # Manual composition root + logger setup
    в”њв”Ђв”Ђ Ui/
    в”‚   в””в”Ђв”Ђ RibbonPanelBuilder.cs               # Single-button ribbon (Worker only)
    в””в”Ђв”Ђ Worker/
        в””в”Ђв”Ђ TaskExecutor.cs                  # Production IBimTaskExecutor implementation
```

## Startup Flow

```
Revit loads the add-in
  в””в”Ђ Application.OnStartup()
       в”њв”Ђ AssemblyResolver.Install()                # RevitUtils.Hosting вЂ” MUST run first, see note below
       в”њв”Ђ AppServices.Initialize()
       в”‚    в”њв”Ђ ConfigureLogging()                  # CommonUtils.Logging files under Documents/RevitBIMFusion
       в”‚    в”њв”Ђ construct export services/processors/coordinator
       в”‚    в”њв”Ђ IBimTaskExecutor = new TaskExecutor(...)   # only implementation; no config switch
       в”‚    в””в”Ђ HandlerRegistry.SetResolver(...)
       в””в”Ђ RibbonPanelBuilder.Create(uiApp)
            в””в”Ђ panel.AddPushButton<WorkerCommand>(" Worker ")   # panel "Commands" on the "RevitBIMFusion" ribbon tab
```

`AssemblyResolver.Install()` must run before `AppServices.Initialize()`: the composition root transitively pulls in `Microsoft.Extensions.Logging`, which can fail to resolve correctly if another add-in already loaded an incompatible version into the shared `AppDomain`. See [`RevitUtils/AGENTS.md в†’ Hosting`](../RevitUtils/AGENTS.md).

> Each dispatched command runs inside a `ToolkitResolveScope` (see `RevitUtils/AGENTS.md в†’ Commands`) so assemblies living in the add-in folder resolve automatically on R23+ via `Nice3point.Revit.Toolkit.ResolveHelper`. On R19 the scope is a no-op because the API is not present in the 2019.x toolkit.

## Add a New Module

1. Add a `ProjectReference` to the new module in `RevitBIMFusion.csproj`.
2. Construct the module services/processors in `AppServices.Initialize()`.
3. Add handler creation to `AppServices.ResolveHandlerType(...)`.
4. Create `YourDispatchedCommand : RevitCommand<YourHandler>` in `Commands/Dispatched/`.
5. Add the button in `RibbonPanelBuilder.Create()`.

## Availability Controllers

Removed. The legacy `ViewAvailability` controller (PDF/DWG/NWC buttons) was deleted when the three export buttons were removed; the Worker button has no availability guard вЂ” it is always enabled.

## Execution Paths

The host has exactly one execution path: the WorkerBridge. The three legacy format buttons
(PDF, DWG, NWC) were removed. PDF, DWG, and NWC are still exportable вЂ” but only when the
external Worker drives them through a `TaskFile` (see `WorkerBridge/AGENTS.md`).

## Worker Contract and CLI Layout

The host's only command (`WorkerCommand`) is invoked by the external orchestrator as:

```text
Revit.exe /command "WORKER" "C:\Users\<user>\Documents\RevitBIMFusion\TaskDirectory\task_42_abc.xml"
```

Exactly four argv positions, strictly positional. `args[2]` is the fixed dispatcher literal `"WORKER"` вЂ” it exists only to satisfy Revit API's external-command selection and is **not** the export type. The real command (PDF / DWG / NWC) lives in `TaskFile.commandText` and is read by `TaskExecutor._commandMap` from the XML task, not from argv. The dispatcher literal is exposed as `WorkerBridge.Services.TaskFilePathResolver.DispatcherLiteral` and must stay in sync with the orchestrator's `ArgumentsTemplate`.

Do not pass `task.FilePath` (the `.rvt`) as a Revit file-open argument; the add-in opens it itself with `Audit = true` and `DetachFromCentralOption.DetachAndPreserveWorksets` (see `TaskExecutor.CreateWorkerOpenOptions`). Do not insert extra flags (`/language`, `/nosplash`, etc.) between the dispatcher and `taskFilePath` вЂ” the layout is positional and rejects any deviation.

Full contract, error-message rules, and orchestrator-side processing live in `Docs/BimPluginContract.md`. The WorkerBridge self-check protocol (3-TFM build, XSD parity, smoke test, cross-repo appsettings sync) is in `WorkerBridge/AGENTS.md в†’ Self-Check Protocol` and is mandatory before any PR that touches `WorkerBridge/`.

## TaskExecutor - Headless Safety Net

`TaskExecutor.Execute` runs unattended, so open+export has a small safety net:

- Wraps `OpenAndActivateDocument` + export in `RevitDialogMonitor`. The monitor records `DialogId`, kind, message, window title, static text, and every real button (text, control ID, handle, enabled/visible state).
- Leaves each real dialog visible for five seconds. A manual click wins; otherwise the monitor clicks the known TaskDialog control ID, the native default button, or an unambiguous single button.
- Leaves an ambiguous dialog open and logs a warning instead of guessing. Reference behavior and upstream source links are documented in `RevitUtils/AGENTS.md → Dialog handling reference`.
- Guards the `UIDocument?` returned by `OpenAndActivateDocument` - `null` returns `ResultFile.Failed(...)` instead of throwing `NullReferenceException`.
- Calls `RevitUtils.Helpers.LinkHelper.CheckAndRemoveUnloadedLinks(uidoc.Document, logger)` right after opening the document, before export - drops unloaded overlay links and reloads unloaded attachments so export does not run against stale link state.
- Samples Revit CPU load every ten seconds and terminates only after 30 continuous minutes below 10% of one core; active work resets the idle timeout.

No transaction is opened in the export pipeline, so `FailureService`/`WarningSwallower` are not wired here.
