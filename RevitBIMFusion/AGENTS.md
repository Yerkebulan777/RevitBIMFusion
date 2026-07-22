# RevitBIMFusion (Host) — AI Agent Guide

> Code conventions and priorities: [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md).

Add-in entry point, DI composition, Revit ribbon, and command dispatchers.

## Structure

```
RevitBIMFusion/
├── Application.cs                              # ExternalApplication: DI startup + ribbon
├── Commands/
│   ├── AutoDimensionCommandHandler.cs           # Auto-dimension: active-document handler (grids + walls)
│   └── Dispatched/
│       ├── WorkerCommand.cs                    # Worker Bridge — single ribbon button
│       └── AutoDimensionCommand.cs             # Auto Dimension — active-view ribbon button
├── Infrastructure/
│   ├── AppServices.cs                          # Manual composition root + logger setup
│   ├── Ui/
│   │   ├── RibbonPanelBuilder.cs               # Single-button ribbon (Worker only)
│   │   └── WorkerAvailability.cs               # IExternalCommandAvailability — always true
│   ├── Worker/
│   │   └── TaskExecutor.cs                      # Production IBimTaskExecutor implementation
│   └── Resources/
│       └── Icons/                              # Ribbon icon PNGs (16x16, 32x32)
```

## Startup Flow

```
Revit loads the add-in
  └── Application.OnStartup()
       ├── AssemblyResolver.Install()                # RevitUtils.Hosting — MUST run first, see note below
       ├── AppServices.Initialize()
       │    ├── ConfigureLogging()                   # CommonUtils.Logging files under Documents/RevitBIMFusion
       │    ├── construct export services/processors/coordinator
       │    ├── IBimTaskExecutor = new TaskExecutor(...)   # only implementation; no config switch
       │    └── HandlerRegistry.SetResolver(...)
       ├── RibbonPanelBuilder.Create(uiApp)
       │    └── panel.AddPushButton<WorkerCommand>(" Worker ")   # panel "Commands" on the "RevitBIMFusion" ribbon tab
       └── TaskFilePathResolver.TryResolveEnvTaskFile(out _)     # REVITBIMFUSION_TASK_FILE valid?
            └── true: ExternalEvent.Create(WorkerEventHandler) + Application.Idling += RaiseWorkerEvent
                 # one-shot headless auto-run, see WorkerBridge/AGENTS.md §Flow
  └── Application.OnShutdown()
       ├── Application.Idling -= RaiseWorkerEvent   # no-op if never subscribed
       └── TaskScheduler.UnobservedTaskException -= LogUnobservedTaskException
```

`AssemblyResolver.Install()` must run before `AppServices.Initialize()`: the composition root transitively pulls in `Microsoft.Extensions.Logging`, which can fail to resolve correctly if another add-in already loaded an incompatible version into the shared `AppDomain`. See [`RevitUtils/AGENTS.md` → Hosting](../RevitUtils/AGENTS.md).

**Why the headless handoff goes through `ExternalEvent`, not straight from `Idling`:** Revit disables setting `UIDocument.ActiveView` directly for the entire duration of an `Idling` event handler (`Autodesk.Revit.Exceptions.InvalidOperationException: "Setting active view is temporarily disabled"`). PDF export (`ExportModule/Processors/PrinterPdfProcessor.cs` → `RevitUtils/Helpers/ViewHelper.cs`) activates a view per sheet before printing, so running the export directly inside `Idling` fails on every sheet, not just the first — the restriction never clears until the handler returns, and the old code never returned until the whole export was done. The fix: `Application.OnStartup` creates the `ExternalEvent` once, and the one-shot `Idling` handler (`RaiseWorkerEvent`) only unsubscribes and calls `_workerEvent.Raise()`. Revit then invokes `WorkerEventHandler.Execute(UIApplication)` — a `file`-scoped `IExternalEventHandler` at the bottom of `Application.cs` — in a full, unrestricted API context, where `WorkerCommandHandler.Execute(...)` (and everything under it, unchanged) runs exactly as it does from the manual button-click path. See [`WorkerBridge/AGENTS.md §Flow`](../WorkerBridge/AGENTS.md#flow) for the full trace.

> Each dispatched command runs inside a `ToolkitResolveScope` (see [`RevitUtils/AGENTS.md` → Commands](../RevitUtils/AGENTS.md#commands)) so assemblies living in the add-in folder resolve automatically on R23+ via `Nice3point.Revit.Toolkit.ResolveHelper`. On R19 the scope is a no-op because the API is not present in the 2019.x toolkit.

## Add a New Module

1. Add a `ProjectReference` to the new module in `RevitBIMFusion.csproj`.
2. Construct the module services/processors in `AppServices.Initialize()`.
3. Add handler creation to `AppServices.ResolveHandlerType(...)`.
4. Create `YourDispatchedCommand : RevitApplicationCommand<YourHandler>` in `Commands/Dispatched/`.
5. Add the button in `RibbonPanelBuilder.Create()`.

## Availability

`WorkerAvailability` implements Revit's `IExternalCommandAvailability` contract and always returns `true`, so the Worker button remains enabled without an active document. It is referenced by `PushButtonData.AvailabilityClassName`; do not treat it as dead code.

## Auto Dimension

`AutoDimensionCommandHandler` is the first handler in this host that requires an active document/view — unlike `WorkerCommandHandler`, it does not open its own document. It reads `commandData.Application.ActiveUIDocument` directly inside `Execute`; `RevitApplicationCommand<THandler>` does not forbid this, its doc comment ("no active UI document required") describes what it *doesn't need*, not a restriction on what a handler may use. See `DimensionModule/AGENTS.md` for the dimensioning algorithm.

## Execution Paths

The host has one execution path: WorkerBridge. Every supported format is driven through a
`TaskFile` (see [`WorkerBridge/AGENTS.md`](../WorkerBridge/AGENTS.md)).

## Worker Contract and Startup Handoff

Revit does not support triggering an `IExternalCommand` via CLI arguments — `/command "WORKER" "task.xml"` is a contract violation (Revit treats `"WORKER"` as a file to open). The orchestrator launches `Revit.exe` with **no** contractual CLI arguments and instead sets the task path in the child process environment:

```text
REVITBIMFUSION_TASK_FILE=C:\Users\<user>\Documents\RevitBIMFusion\TaskDirectory\task_42_abc.xml
```

`Application.OnStartup` reads and validates this env var (`TaskFilePathResolver.TryResolveEnvTaskFile`) and, if valid, subscribes a one-shot `UIControlledApplication.Idling` handler that runs `WorkerCommandHandler.Execute(UIApplication, taskFilePath, isHeadless: true, out message)` directly on first Idling — see [`WorkerBridge/AGENTS.md §Flow`](../WorkerBridge/AGENTS.md#flow) for the full trace. The real command lives in `TaskFile.commandText` and is read by `TaskExecutor._commandMap`, not from the environment. The env var name is exposed as `WorkerBridge.Services.TaskFilePathResolver.TaskFileEnvVar` and must stay in sync with the orchestrator.

Do not pass `task.FilePath` (the `.rvt`) as a Revit file-open argument; the add-in opens it itself with `Audit = true` and `DetachFromCentralOption.DetachAndPreserveWorksets` (see `TaskExecutor.CreateWorkerOpenOptions`). Revit command arguments remain empty; the TaskFile path travels only through the process environment.

Full contract, error-message rules, and orchestrator-side processing live in [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md). The WorkerBridge self-check protocol (3-TFM build, XSD parity, smoke test, cross-repo appsettings sync) is in [`WorkerBridge/AGENTS.md` → Self-Check Protocol](../WorkerBridge/AGENTS.md#self-check-protocol-worker-pre-commit-gate) and is mandatory before any PR that touches `WorkerBridge/`.

## TaskExecutor — Headless Safety Net

`TaskExecutor.Execute` runs unattended, so open+export has a small safety net:

- Wraps `OpenAndActivateDocument` + export in `RevitDialogMonitor`. The monitor records `DialogId`, kind, message, window title, static text, and every real button (text, control ID, handle, enabled/visible state).
- Leaves each real dialog visible for five seconds. A manual click wins; otherwise the monitor clicks the known TaskDialog control ID, the native default button, or an unambiguous single button.
- Leaves an ambiguous dialog open and logs a warning instead of guessing. Reference behavior and upstream source links are documented in [`RevitUtils/AGENTS.md` → Dialog handling reference](../RevitUtils/AGENTS.md#dialog-handling-reference).
- Guards the `UIDocument?` returned by `OpenAndActivateDocument` — `null` returns `ResultFile.Failed(...)` instead of throwing `NullReferenceException`.
- Calls `RevitUtils.Helpers.LinkHelper.CheckAndRemoveUnloadedLinks(uidoc.Document, logger)` right after opening the document, before export — drops unloaded overlay links and reloads unloaded attachments so export does not run against stale link state.
- Crash-handling is global, in `Application` (not `TaskExecutor`): `AppDomain.CurrentDomain.UnhandledException` and `TaskScheduler.UnobservedTaskException` log the exception, flush via `LogManager.Shutdown()`, and in headless call `RevitFileHelper.CloseRevitApplication(null)` (ends in `Process.Kill`). Interactive Revit is not killed by these handlers. The previous `RevitProcessWatchdog` kill-timer (5-min no-`Idling`-tick → kill) and its `Suspend()`/`Resume()` calls in `TaskExecutor` were removed: subscribing to `Idling` is illegal from inside an `Idling` handler (`InvalidOperationException`). At the time this was removed, the headless command ran directly inside the `Idling` handler; it now runs inside `WorkerEventHandler.Execute` via `ExternalEvent` instead (see above), specifically to get out from under `Idling`'s API restrictions — this does not resurrect the watchdog question, since nothing here re-subscribes to `Idling`.

No transaction is opened in the export pipeline, so `FailureService`/`WarningSwallower` are not wired here.
