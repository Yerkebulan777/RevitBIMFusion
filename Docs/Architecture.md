# Architecture

## Solution

```
RevitBIMFusion.sln
├── RevitBIMFusion/               Host — entry, AppServices, ribbon
├── CommonUtils/                  Infra — logging, files
├── GeometryUtils/                Infra — planar 2D on XYZ (Revit API)
├── RevitUtils/                   Infra — Revit API helpers
├── DrawingExportModule/                 Module — export processors
├── WorkerBridge/                 Bridge — TaskFile/ResultFile
├── AutoDimensionModule/          Module — auto-dimension (ribbon)
├── ProjectParametersExportModule/ Module — shared-parameter FOP export (ribbon)
├── VerticalReinforcementModule/  Module — wall reinforcement (ribbon)
```

| Category | Project | Role |
|----------|---------|------|
| Host | `RevitBIMFusion` | `IExternalApplication`, composition root |
| Module | `DrawingExportModule`, `AutoDimensionModule`, `ProjectParametersExportModule`, `VerticalReinforcementModule` | Feature logic: `DrawingExportModule` — интерактивная ribbon-команда + headless через Worker/TaskFile; `AutoDimensionModule`, `ProjectParametersExportModule`, `VerticalReinforcementModule` — интерактивные ribbon-команды |
| Bridge | `WorkerBridge` | XML contract adapter |
| Infra | `CommonUtils`, `GeometryUtils`, `RevitUtils` | Stateless helpers |

## Composition

Explicit wiring in `AppServices.Initialize()` — no Scrutor/DI container. Handler per execution; coordinator/executor reused.

TFM/build: [`CLAUDE.md` → Cross-Platform](../CLAUDE.md#cross-platform-compatibility). CI собирает решение и гоняет тесты на матрице `Debug.R19` / `Debug.R23` / `Debug.R26` (`build.yml`, `-warnaserror`).

## Startup

```
Application.OnStartup()
  ├── AssemblyResolver.Install()      # before logging
  ├── AppServices.Initialize()
  ├── RibbonPanelBuilder.Create()
  └── env REVITBIMFUSION_TASK_FILE? → ExternalEvent headless run
```

Headless handoff через `ExternalEvent` (не из `Idling` — Revit блокирует `ActiveView`). Детали: [`WorkerBridge/AGENTS.md`](../WorkerBridge/AGENTS.md), [`RevitBIMFusion/AGENTS.md`](../RevitBIMFusion/AGENTS.md).

Commands run in `ToolkitResolveScope` (R23+ assembly resolve).

## Command Pattern

Единственный паттерн — handler открывает документ сам:

```csharp
public sealed class ExportPdfCommand : RevitApplicationCommand<ExportPdfHandler>;
```

Handler implements `IApplicationCommandHandler.Execute(ExternalCommandData, out message)`. No `async/await`.

## Logging

`~/Documents/RevitBIMFusion/` — startup `RevitBIMFusion.log`; task `Logs/{CommandText}/{RevitFileName} {CommandText}.log`. Conventions: [`STYLEGUIDE.md` → Logging](../STYLEGUIDE.md#logging).

## DrawingExportModule

PDF/DWG/NWC/IFC/DATA — интерактивно через ribbon-кнопку Export (pulldown «EXPORT») или headless через Worker/TaskFile. `ExportCoordinator` + `IExportProcessor`. Add format: processor → `ExportType` → `AppServices` → `DirectoryLocator` + контракт. Details: [`DrawingExportModule/AGENTS.md`](../DrawingExportModule/AGENTS.md); алгоритм (контракт: пути, именование листов, инварианты) — [`Docs/Export.md`](Export.md).

## WorkerBridge

`TaskFile`/`ResultFile` XML. `WorkerCommandHandler` резолвит `IWorkerCommand` по `commandText`: `ExportWorkerCommand` (PDF/DWG/NWC/IFC/DATA) → `TaskExecutor` → `ExportCoordinator`, `ResaveWorkerCommand` (RESAVE) → `DocumentResaver`. Contract: [`Docs/BimPluginContract.md`](BimPluginContract.md). Details: [`WorkerBridge/AGENTS.md`](../WorkerBridge/AGENTS.md).

## AutoDimensionModule

Авто-образмеривание помещений и контура периметра. Интерактивная ribbon-команда `AutoDimensionCommand`. Details: [`AutoDimensionModule/AGENTS.md`](../AutoDimensionModule/AGENTS.md); алгоритмы — [`Docs/AutoDimension.md`](AutoDimension.md), [`Docs/AutoDimension-Rooms.md`](AutoDimension-Rooms.md), [`Docs/AutoDimension-Perimeter.md`](AutoDimension-Perimeter.md).

## ProjectParametersExportModule

Экспортирует только общие параметры активного проекта в стандартный ФОП Revit через ribbon-команду `ExportProjectParametersCommand`. Перед заменой выбранного файла временный ФОП открывается API активного Revit; нераспознанный файл не сохраняется. В Revit 2019 параметр `FAMILYTYPE` экспортируется только если его обязательный `DATACATEGORY` найден в подключённом исходном ФОП по GUID. Временный `.tmp` рядом с целевым ФОП удаляется через `FileCleaner.DeleteExistsFile` (Warning); сбой очистки не отменяет уже записанный файл.

## VerticalReinforcementModule

Армирование выбранной несущей стены. Интерактивная ribbon-команда `WallReinforcementCommand`. Details: [`VerticalReinforcementModule/AGENTS.md`](../VerticalReinforcementModule/AGENTS.md).

## Add a Module

1. Project + reference in `RevitBIMFusion.csproj`
2. Wire in `AppServices.Initialize()` + `ResolveHandlerType`
3. Ribbon command only if interactive (export formats — пункты pulldown «EXPORT» + через TaskFile `commandText` в headless)

Host wiring: [`RevitBIMFusion/AGENTS.md`](../RevitBIMFusion/AGENTS.md).
