# Architecture

## Solution Structure

```
RevitBIMFusion.sln
в”њв”Ђв”Ђ RevitBIMFusion/          # Host: entry point, AppServices, ribbon, dispatched commands
в”њв”Ђв”Ђ CommonUtils/             # Infrastructure: logging and file utilities
в”њв”Ђв”Ђ RevitUtils/              # Infrastructure: commands + Revit API helpers
в”њв”Ђв”Ђ ExportModule/            # Feature module: PDF/DWG/NWC export
в””в”Ђв”Ђ WorkerBridge/            # Bridge adapter: XML contract tasks (TaskFile/ResultFile)
```

The structure is intentionally flat: all five projects are at the solution root. Host / Module / Bridge / Infrastructure are conceptual categories, not folder names. If the project later gains another bridge or several feature modules, introduce `Bridges/` and `Modules/` folders.

## Project Categories

| Category | Project | Purpose | Identifiers |
|----------|---------|---------|-------------|
| Host | `RevitBIMFusion/` | Add-in entry point, manual composition root, single `Worker` ribbon button | Implements `IExternalApplication`; contains `AppServices.Initialize()` |
| Module | `ExportModule/` | Feature library: PDF/DWG/NWC export processors reachable through `ExportCoordinator` | No ribbon buttons of its own; reached only through the Worker |
| Bridge | `WorkerBridge/` | Adapter to an external system through `TaskFile`/`ResultFile` | Implements a transport/protocol boundary, not a Revit operation itself |
| Infrastructure | `CommonUtils/`, `RevitUtils/` | Stateless helpers and primitives | No own dispatched commands or ribbon buttons |

Module projects are conceptual boundaries. Runtime wiring is centralized in the host composition root instead of distributed registration methods.

## Explicit Composition

Services are wired explicitly in the host composition root. Scrutor is not used.

- `AppServices.Initialize()`: configures logging, constructs export services/processors/coordinator, selects `IBimTaskExecutor`, and publishes the `HandlerRegistry` resolver.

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
  в””в”Ђ Application.OnStartup()
       в”њв”Ђ AssemblyResolver.Install()         -> RevitUtils.Hosting; MUST run first
       в”њв”Ђ AppServices.Initialize()           -> services + HandlerRegistry resolver
       в””в”Ђ RibbonPanelBuilder.Create()        -> single Worker ribbon button
```

> `AssemblyResolver.Install()` runs before `AppServices.Initialize()` вЂ” the composition root pulls in `Microsoft.Extensions.Logging`, which another add-in may have already loaded at an incompatible version. Details: [`RevitUtils/AGENTS.md в†’ Hosting`](../RevitUtils/AGENTS.md).
>
> The dispatched command (`WorkerCommand`) runs inside a `ToolkitResolveScope` (see [`RevitUtils/AGENTS.md в†’ Commands`](../RevitUtils/AGENTS.md#commands)).

## Command Pattern

Each command has two classes.

Two dispatched command base classes exist depending on whether the command needs an open document.

### 1a. Dispatched Command вЂ” requires active document

Located in `RevitBIMFusion/Commands/Dispatched/`:

```csharp
[Transaction(TransactionMode.ReadOnly)]
[Regeneration(RegenerationOption.Manual)]
public sealed class MyDispatchedCommand : RevitCommand<MyHandler>;
```

- `RevitCommand<THandler>` calls `CommandContext.Create()` вЂ” throws `InvalidOperationException` if no project is open.
- Passes `CommandContext` (snapshot of `Document`, `UiDocument`, `ActiveView`, `Selection`) to the handler.

### 1b. Dispatched Command вЂ” opens its own document

Use when the command must run without a pre-opened project (e.g. `WorkerCommand`):

```csharp
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class WorkerCommand : RevitApplicationCommand<WorkerCommandHandler>;
```

- `RevitApplicationCommand<THandler>` skips `CommandContext.Create()` entirely.
- Passes `ExternalCommandData` directly; the handler opens documents itself via `application.OpenAndActivateDocument`.

### 2. Command Handler

Located in the module. Handler interface depends on the base class:

```csharp
// For RevitCommand<T> вЂ” requires active document
public sealed class MyHandler(ILogger<MyHandler> logger) : ICommandHandler
{
    public Result Execute(CommandContext context, out string message)
    {
        message = "Success";
        return Result.Succeeded;
    }
}

// For RevitApplicationCommand<T> вЂ” opens own document
public sealed class WorkerCommandHandler(IBimTaskExecutor executor) : IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message)
    {
        // commandData.Application.OpenAndActivateDocument(...)
        message = "Success";
        return Result.Succeeded;
    }
}
```

- Business logic lives here.
- Dependencies are received through constructor injection.
- Do not use `async/await`; Revit commands run on the UI thread.

## Module System

Each module is a separate C# project. Modules are wired in `AppServices.Initialize()` in the `RevitBIMFusion` project.

Typical effective lifetimes:

| Type | Lifetime |
|------|----------|
| Command handler | Created per command execution |
| Stateless executor / coordinator | Reused for the host lifetime |
| Short-lived service | Constructed explicitly by `AppServices` |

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
- `CommonUtils.Logging` writes synchronously and flushes each record immediately; DEBUG builds also mirror records to `System.Diagnostics.Debug`.

Logging conventions (structured placeholders, levels, rules): [`CLAUDE.md в†’ Logging`](../CLAUDE.md).

## Feature Modules

### ExportModule

Exports documents to PDF (virtual printer + iTextSharp merge), DWG (per-sheet `.dwg` files), and NWC (Navisworks 3D view export). Reachable only through the WorkerBridge вЂ” no ribbon buttons of its own. PDF printer availability comes from the Windows Spooler list: `PDF24`, positive-numbered `PDF24-N` clones, and the optional `PDFCreator` fallback are acquired through separate global mutexes.

- **Processors:** `PrinterPdfProcessor`, `DwgExportProcessor`, `NwcExportProcessor` вЂ” all implement `IExportProcessor`.
- **Orchestration:** `ExportCoordinator` selects the processor by `ExportType`.
- **Adding a format:** Implement `IExportProcessor` в†’ add `ExportType` value в†’ register in `AppServices.Initialize()` в†’ add to `TaskExecutor._commandMap`. No ribbon button needed.

> Detailed structure, print pipeline, and per-group flow: [`ExportModule/AGENTS.md`](../ExportModule/AGENTS.md).

## Bridges

### WorkerBridge

Accepts tasks through the XML contract (`TaskFile` / `ResultFile`). Full specification: [`Docs/BimPluginContract.md`](BimPluginContract.md).

```
WorkerCommand
  в””в”Ђ WorkerCommandHandler
       в”њв”Ђ TaskFileParser
       в”њв”Ђ IBimTaskExecutor
       в””в”Ђ ResultFileWriter
```

`TaskExecutor` lives in `RevitBIMFusion/Infrastructure/Worker/` and delegates to `ExportCoordinator` from `ExportModule`. `AppServices.CreateExecutor()` always constructs `TaskExecutor` вЂ” there is no `appsettings.json` and no alternate/mock executor in the current code.

WorkerBridge is a bridge, not a feature module. It adapts an external system to the add-in.

## Add a New Module

1. Create a C# project `YourModule`.
2. Add `<ProjectReference>` in `RevitBIMFusion.csproj`.
3. Construct required services/processors in `AppServices.Initialize()`.
4. Add handler creation to `AppServices.ResolveHandlerType(...)`.
5. If the module needs its own UI surface, create a dispatched command in `RevitBIMFusion/Commands/Dispatched/` and a button in `RibbonPanelBuilder`. **The host no longer ships per-format ribbon buttons** вЂ” formats are added by extending `TaskExecutor._commandMap` and `ExportType`, not by adding new buttons.

The single current dispatched command, ribbon button, and host wiring are documented in [`RevitBIMFusion/AGENTS.md`](../RevitBIMFusion/AGENTS.md).
