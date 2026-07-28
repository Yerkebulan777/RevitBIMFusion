# RevitBIMFusion (Host) — AI Agent Guide

> [`CODESTYLEGUIDE.md`](../CODESTYLEGUIDE.md)

Entry point, composition root, ribbon, command dispatch.

## Structure

```
Application.cs              — startup, headless ExternalEvent, crash handlers
Commands/                   — AutoDimensiondHandler; Dispatched/ (Worker, AutoDimension, TestExport)
Infrastructure/AppServices.cs — composition root
Infrastructure/Worker/TaskExecutor.cs — IBimTaskExecutor
Infrastructure/Ui/          — RibbonPanelBuilder, WorkerAvailability
```

## Startup

```
OnStartup → AssemblyResolver.Install() → AppServices.Initialize() → ribbon
         → REVITBIMFUSION_TASK_FILE? → ExternalEvent + one-shot Idling
```

`AssemblyResolver` **before** logging init. Commands in `ToolkitResolveScope` (R23+).

### ExternalEvent (headless)

`Idling` cannot set `ActiveView` — PDF export fails. Pattern: `Idling` only raises `ExternalEvent`; `WorkerEventHandler.Execute` runs the worker. Full trace: [`WorkerBridge/AGENTS.md`](../WorkerBridge/AGENTS.md).

## Ribbon

- **Worker** — always enabled (`WorkerAvailability`), TaskFile pipeline
- **Auto Dimension** — active view, `AutoDimensionModule`
- **Test Export** — always enabled (`WorkerAvailability`); format + RVT pickers → temp TaskFile → `WorkerCommandHandler` (`isHeadless:false`, Revit stays open). Тестовый обход Worker/`ExternalEvent`, не production-кнопка.

Export formats — Worker only, not separate ribbon buttons (Test Export — тестовый обход, не отдельный формат).

## TaskExecutor (headless)

- `OpenAndActivateDocument` + export under `RevitDialogMonitor`
- Null `UIDocument` → failed ResultFile, no NRE
- `LinkHelper.CheckAndRemoveUnloadedLinks` after open
- Global crash handlers in `Application`: log + flush; headless → `CloseRevitApplication`

Contract/orchestrator: [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md).

## Add Module

1. ProjectReference → `AppServices.Initialize()` → `ResolveHandlerType`
2. Dispatched command + ribbon button if interactive

Auto-dimension: [`AutoDimensionModule/AGENTS.md`](../AutoDimensionModule/AGENTS.md).
