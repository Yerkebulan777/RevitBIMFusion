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
       в”њв”Ђ RibbonPanelBuilder.Create(uiApp)
       в”‚    в””в”Ђ panel.AddPushButton<WorkerCommand>(" Worker ")   # panel "Commands" on the "RevitBIMFusion" ribbon tab
       в””в”Ђ TaskFilePathResolver.TryResolveEnvTaskFile(out _)   # REVITBIMFUSION_TASK_FILE valid?
            в””в”Ђ true: Application.Idling += RunWorkerCommandOnce   # one-shot headless auto-run, see WorkerBridge/AGENTS.md В§Flow
  в””в”Ђ Application.OnShutdown()
       в”њв”Ђ Application.Idling -= RunWorkerCommandOnce   # no-op if never subscribed
       в””в”Ђ TaskScheduler.UnobservedTaskException -= LogUnobservedTaskException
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

## Worker Contract and Startup Handoff

Revit does not support triggering an `IExternalCommand` via CLI arguments вЂ” `/command "WORKER" "task.xml"` is a contract violation (Revit treats `"WORKER"` as a file to open). The orchestrator launches `Revit.exe` with **no** contractual CLI arguments and instead sets the task path in the child process environment:

```text
REVITBIMFUSION_TASK_FILE=C:\Users\<user>\Documents\RevitBIMFusion\TaskDirectory\task_42_abc.xml
```

`Application.OnStartup` reads and validates this env var (`TaskFilePathResolver.TryResolveEnvTaskFile`) and, if valid, subscribes a one-shot `UIControlledApplication.Idling` handler that runs `WorkerCommandHandler.Execute(UIApplication, taskFilePath, isHeadless: true, out message)` directly on first Idling вЂ” see `WorkerBridge/AGENTS.md В§Flow` for the full trace. The real command (PDF / DWG / NWC / DATA) lives in `TaskFile.commandText` and is read by `TaskExecutor._commandMap` from the XML task, not from the environment. The env var name is exposed as `WorkerBridge.Services.TaskFilePathResolver.TaskFileEnvVar` and must stay in sync with the orchestrator.

Do not pass `task.FilePath` (the `.rvt`) as a Revit file-open argument; the add-in opens it itself with `Audit = true` and `DetachFromCentralOption.DetachAndPreserveWorksets` (see `TaskExecutor.CreateWorkerOpenOptions`). Revit command arguments remain empty; the TaskFile path travels only through the process environment.

Full contract, error-message rules, and orchestrator-side processing live in `Docs/BimPluginContract.md`. The WorkerBridge self-check protocol (3-TFM build, XSD parity, smoke test, cross-repo appsettings sync) is in `WorkerBridge/AGENTS.md в†’ Self-Check Protocol` and is mandatory before any PR that touches `WorkerBridge/`.

## TaskExecutor - Headless Safety Net

`TaskExecutor.Execute` runs unattended, so open+export has a small safety net:

- Wraps `OpenAndActivateDocument` + export in `RevitDialogMonitor`. The monitor records `DialogId`, kind, message, window title, static text, and every real button (text, control ID, handle, enabled/visible state).
- Leaves each real dialog visible for five seconds. A manual click wins; otherwise the monitor clicks the known TaskDialog control ID, the native default button, or an unambiguous single button.
- Leaves an ambiguous dialog open and logs a warning instead of guessing. Reference behavior and upstream source links are documented in `RevitUtils/AGENTS.md → Dialog handling reference`.
- Guards the `UIDocument?` returned by `OpenAndActivateDocument` - `null` returns `ResultFile.Failed(...)` instead of throwing `NullReferenceException`.
- Calls `RevitUtils.Helpers.LinkHelper.CheckAndRemoveUnloadedLinks(uidoc.Document, logger)` right after opening the document, before export - drops unloaded overlay links and reloads unloaded attachments so export does not run against stale link state.
- Starts one fixed 30-minute timer only when the Revit process is responding; a non-responding process is not timed.

No transaction is opened in the export pipeline, so `FailureService`/`WarningSwallower` are not wired here.
