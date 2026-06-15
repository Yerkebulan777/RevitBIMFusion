# RevitBIMFusion Algorithm

## ⚠️ CRITICAL: Universal Code Requirement

**ALL code in this module MUST be compatible with BOTH .NET Framework 4.8 AND .NET 8.0-windows**

- ✅ Use conditional compilation (`#if NET5_0_OR_GREATER`) only when APIs differ
- ✅ Test on both `Debug.R23` (net48) and `Debug.R25` (net8.0-windows)
- ❌ Never use .NET 8.0-exclusive APIs without guards

---


## Command flow
- On startup, `Application` (Nice3point `ExternalApplication`) calls `ServiceCollectionBuilder.Build()` which constructs the `IServiceProvider` and stores it in `ServiceProviderHost.Services`.
- `RibbonPanelBuilder.Create(UIControlledApplication)` creates the ribbon panel and registers dispatched commands with availability controllers.
- On user click, `DispatchedRevitCommand<THandler>.Execute` runs.
- Dispatcher creates a DI scope, resolves `THandler` via `GetRequiredService<THandler>()`, captures a `CommandContext` snapshot, and invokes `handler.Execute(context, out message)`.
- Dispatcher logs `Command {Command} started` / `completed with {Result}` / `threw`, and (if the dispatched class is marked with `[CopyResultToClipboard]`) copies the result message to the clipboard.
- The Revit `Result` is reported to the host.

## Module Structure
The main application uses a modular architecture where:
- **Application.cs** - Entry point that triggers DI setup and ribbon creation
- **Commands.Dispatched** - Contains dispatched commands (`DispatchedRevitCommand<THandler>` subclasses) that are resolved through DI
- **Infrastructure/Hosting** - DI configuration (`ServiceCollectionBuilder`)
- **Infrastructure/Ui** - Ribbon panel construction (`RibbonPanelBuilder`)
- **Infrastructure/Availability** - Command availability controllers (graphical view, view 3D, etc.)
- **Infrastructure/DependencyInjection** - Logging and infrastructure service registration
- **Feature modules** - `ExportModule` (PDF/DWG/NWC export via `ExportCoordinator` + `IExportProcessor`) and `WorkerBridge` (BIM Worker contract: `TaskFile` / `ResultFile` JSON + mock executor; см. [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md))