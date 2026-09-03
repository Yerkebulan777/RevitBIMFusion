# RevitBIMFusion (Host) — AI Agent Guide

> [`STYLEGUIDE.md`](../STYLEGUIDE.md). Startup trace, composition, command pattern — [`Docs/Architecture.md`](../Docs/Architecture.md).

Entry point, composition root, ribbon, command dispatch.

## Structure

```
Application.cs              — startup, headless ExternalEvent, crash handlers
Commands/                   — ExportCommandHandler (PDF/DWG/NWC/IFC/DATA), AutoDimensionHandler, WallReinforcementHandler, ProjectParametersExportHandler
Infrastructure/AppServices.cs — composition root
Infrastructure/Ui/          — RibbonPanelBuilder, ExportAvailability
```

WorkerBridge: `Services/TaskExecutor.cs` — open RVT + export.

## Startup

`OnStartup` → `AssemblyResolver.Install()` → `AbortOnIncompleteDeploy()` → `AppServices.Initialize()` → ribbon → `REVITBIMFUSION_TASK_FILE`? → ExternalEvent headless run.

`AssemblyResolver` **before** logging init. Commands in `ToolkitResolveScope` (R23+). Резолвит DLL из папки add-in (в т.ч. `itextsharp` для PDF merge) — Revit LoadFrom иначе не находит зависимости.

`AbortOnIncompleteDeploy` — fail fast при неполной установке: `AssemblyResolver.FindMissingDependencies()` (LoadFrom ещё не загруженных неподписанных DLL, без повторной загрузки уже сидящих в домене), затем лог `Critical` и kill процесса. В интерактиве — `TaskDialog`, в headless — `ResultFile.Failed` в `task.ResultFilePath` (`WorkerCommandHandler` дотуда не доходит, а процесс без результата очередь видит как зависание). Иначе дыра в деплое всплывает через минуты работы (PDF merge падал на `itextsharp` после печати всех листов). Единственное исключение из «Revit не убивается в интерактиве» — см. контракт [`BimPluginContract.md` §Kill-семантика](../Docs/BimPluginContract.md).

### ExternalEvent (headless)

`Idling` cannot set `ActiveView` — PDF export fails. Pattern: `Idling` only raises `ExternalEvent`; `WorkerEventHandler.Execute` runs the worker. Full trace: [`WorkerBridge/AGENTS.md`](../WorkerBridge/AGENTS.md).

## Ribbon

- **Export** — pulldown «EXPORT» (лицо стабильно, формат — пункты списка PDF/DWG/NWC/IFC/DATA); активный документ → `ExportCommandHandler` → `ExportCoordinator` напрямую (без записи ResultFile). Пользователю — `ResultFileMapper`: успех — `TaskDialog` (`outputFiles` + `warningMessage`), сбой — `errorMessage` с префиксом пути к `.rvt`
- **Auto Dimension** — active Floor Plan (Architectural, Project North), диалог типов H/V размеров, `AutoDimensionModule`
- **Export Project Parameters** — активный документ, экспорт общих параметров в ФОП, `ProjectParametersExportModule`
- **Wall Reinforcement** — ровно одна выбранная несущая стена (не витраж), `VerticalReinforcementModule`

## Crash handling & headless

Global crash handlers in `Application`: log + flush; headless → `CloseRevitApplication` (в интерактиве — только flush, Revit жив). Контракт headless (`TaskExecutor`, ResultFile, порядок) — [`WorkerBridge/AGENTS.md`](../WorkerBridge/AGENTS.md) и [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md).

## Add Module

Процедура — [`Docs/Architecture.md` → Add a Module](../Docs/Architecture.md#add-a-module); wiring — `AppServices.Initialize()` → `ResolveHandlerType`, ribbon-кнопка только для интерактивных команд.

Auto-dimension: [`AutoDimensionModule/AGENTS.md`](../AutoDimensionModule/AGENTS.md). Wall reinforcement: [`VerticalReinforcementModule/AGENTS.md`](../VerticalReinforcementModule/AGENTS.md).
