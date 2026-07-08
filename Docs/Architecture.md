# Architecture

## Solution Structure

```
RevitBIMFusion.sln
в”њв”Ђв”Ђ RevitBIMFusion/          # Host: entry point, AppServices, ribbon, dispatched commands
в”њв”Ђв”Ђ CommonUtils/             # Infrastructure: logging and file utilities
в”њв”Ђв”Ђ RevitUtils/              # Infrastructure: commands + Revit API helpers
в”њв”Ђв”Ђ ExportModule/            # Feature module: PDF/DWG/NWC/IFC/DATA export
в””в”Ђв”Ђ WorkerBridge/            # Bridge adapter: XML contract tasks (TaskFile/ResultFile)
```

The structure is intentionally flat: all five projects are at the solution root. Host / Module / Bridge / Infrastructure are conceptual categories, not folder names. If the project later gains another bridge or several feature modules, introduce `Bridges/` and `Modules/` folders.

## Project Categories

| Category | Project | Purpose | Identifiers |
|----------|---------|---------|-------------|
| Host | `RevitBIMFusion/` | Add-in entry point, manual composition root, single `Worker` ribbon button | Implements `IExternalApplication`; contains `AppServices.Initialize()` |
| Module | `ExportModule/` | PDF/DWG/NWC/IFC/DATA processors reachable through `ExportCoordinator` | No ribbon buttons of its own; reached only through the Worker |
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

All code must compile on the three key platforms: .NET Framework 4.7 (R19), .NET Framework 4.8 (R23), and .NET 8.0-windows (R26). Use `#if NET5_0_OR_GREATER` only when platform APIs actually differ.Build commands, configurations, and cross-target coding rules: [`CLAUDE.md`](../CLAUDE.md).

CI/CD: `.github/workflows/build.yml` — matrix build on `Debug.R19`, `Debug.R23`, `Debug.R26`.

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

Each command has two classes. The sole active pattern in this codebase is the variant that opens its own document.

### Dispatched Command вЂ” opens its own document (only current pattern)

Use when the command must run without a pre-opened project (e.g. `WorkerCommand`):

```csharp
[Transaction(TransactionMode.Manual)]
[Regeneration(RegenerationOption.Manual)]
public sealed class WorkerCommand : RevitApplicationCommand<WorkerCommandHandler>;
```

- `RevitApplicationCommand<THandler>` passes `ExternalCommandData` directly; the handler opens documents itself via `application.OpenAndActivateDocument`.
- Wraps every command body in `ToolkitResolveScope` for assembly resolution.

### Command Handler

Located in the module:

```csharp
public sealed class WorkerCommandHandler(
    IBimTaskExecutor executor,
    ILogger<WorkerCommandHandler> logger) : IApplicationCommandHandler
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
- Dependencies received through constructor injection.
- Do not use `async/await`; Revit commands run on the UI thread.

> **Note:** The document-dependent variants (`RevitCommand<THandler>`, `ICommandHandler`, `CommandContext`) were previously used but have been removed from the codebase.

## Module System

Each module is a separate C# project. Modules are wired in `AppServices.Initialize()` in the `RevitBIMFusion` project.

Typical effective lifetimes:

| Type | Lifetime |
|------|----------|
| Command handler | Created per command execution |
| Stateless executor / coordinator | Reused for the host lifetime |
| Short-lived service | Constructed explicitly by `AppServices` |

## CommandContext (legacy)

`CommandContext` (`Document`, `UiDocument`, `ActiveView`, `Selection`) and the related `RevitCommand<THandler>` / `ICommandHandler` types were removed from the codebase. The sole remaining command pattern uses `RevitApplicationCommand<THandler>` / `IApplicationCommandHandler.Execute(ExternalCommandData, ...)`.

Do not use static `Context.UiApplication` from Nice3point.Revit.Toolkit.

## Logging

- Directory: `~/Documents/RevitBIMFusion/`.
- Startup records use `RevitBIMFusion.log`; a parsed task switches every category to `Logs/{RevitFileName}_{CommandText}_{CommandId}.log`.
- `CommonUtils.Logging` backend: `AppLogger` appends each record synchronously through `BimMelLogger` (`ILogger` adapter).

Logging conventions (structured placeholders, levels, rules): [`CLAUDE.md в†’ Logging`](../CLAUDE.md).

## Feature Modules

### ExportModule

Exports PDF, DWG, NWC, IFC, and aggregated DATA Markdown. Reachable only through WorkerBridge. PDF printer availability comes from the Windows Spooler list: `PDF24`, positive-numbered `PDF24-N` clones, and optional `PDFCreator` are acquired through separate global mutexes.

- **Processors:** one `IExportProcessor` implementation per supported format.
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

`TaskExecutor` lives in `RevitBIMFusion/Infrastructure/Worker/` and delegates to `ExportCoordinator`. `AppServices.Initialize()` constructs it directly; production has no configuration switch or alternate executor.

WorkerBridge is a bridge, not a feature module. It adapts an external system to the add-in.

## Add a New Module

1. Create a C# project `YourModule`.
2. Add `<ProjectReference>` in `RevitBIMFusion.csproj`.
3. Construct required services/processors in `AppServices.Initialize()`.
4. Add handler creation to `AppServices.ResolveHandlerType(...)`.
5. If the module needs its own UI surface, create a dispatched command in `RevitBIMFusion/Commands/Dispatched/` and a button in `RibbonPanelBuilder`. **The host no longer ships per-format ribbon buttons** вЂ” formats are added by extending `TaskExecutor._commandMap` and `ExportType`, not by adding new buttons.

The single current dispatched command, ribbon button, and host wiring are documented in [`RevitBIMFusion/AGENTS.md`](../RevitBIMFusion/AGENTS.md).
