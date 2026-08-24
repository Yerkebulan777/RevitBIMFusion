# Architecture

## Solution

```
RevitBIMFusion.sln
├── RevitBIMFusion/               Host — entry, AppServices, ribbon
├── CommonUtils/                  Infra — logging, files
├── RevitUtils/                   Infra — Revit API helpers
├── DrawingExpor
if (Test-Path (Join-Path $root $old)) { Rename-Item (Join-Path $root $old) (Join-Path $root $new) }
tModule/                 Module — export processors
├── WorkerBridge/                 Bridge — TaskFile/ResultFile
├── AutoDimensionModule/          Module — auto-dimension (ribbon)
├── ColumnDimensionModule/        Module — column dimensioning (ribbon)
├── ProjectParametersExportModule/ Module — shared-parameter FOP export (ribbon)
```

| Category | Project | Role |
|----------|---------|------|
| Host | `RevitBIMFusion` | `IExternalApplication`, composition root |
| Module | `DrawingExpor
if (Test-Path (Join-Path $root $old)) { Rename-Item (Join-Path $root $old) (Join-Path $root $new) }
tModule`, `AutoDimensionModule`, `ColumnDimensionModule`, `ProjectParametersExportModule` | Feature logic: `DrawingExpor
if (Test-Path (Join-Path $root $old)) { Rename-Item (Join-Path $root $old) (Join-Path $root $new) }
 tModule` — интерактивная ribbon-команда + headless через Worker/TaskFile; `AutoDimensionModule`, `ColumnDimensionModule`, `ProjectParametersExportModule` — интерактивные ribbon-команды |
| Bridge | `WorkerBridge` | XML contract adapter |
| Infra | `CommonUtils`, `RevitUtils` | Stateless helpers |

## Composition

Explicit wiring in `AppServices.Initialize()` — no Scrutor/DI container. Handler per execution; coordinator/executor reused.

TFM/build: [`CLAUDE.md` → Cross-Platform](../CLAUDE.md#cross-platform-compatibility). Automatic CI builds `Debug.R23`, Qodana analyzes `Debug.R26`, and `/build-all-revit` runs the full matrix manually.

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

Handler implements `IApplicationCommandHandler.Execute(ExternalCommandData, out message)`. No `async/await`. Legacy `RevitCommand`/`CommandContext` removed.

## Logging

`~/Documents/RevitBIMFusion/` — startup `RevitBIMFusion.log`; task `Logs/{CommandText}/{RevitFileName} {CommandText}.log`. Conventions: [`STYLEGUIDE.md` → Logging](../STYLEGUIDE.md#logging).

## DrawingExpor
if (Test-Path (Join-Path $root $old)) { Rename-Item (Join-Path $root $old) (Join-Path $root $new) }
tModule

PDF/DWG/NWC/IFC/DATA — интерактивно через ribbon-кнопку Export (pulldown «EXPORT») или headless через Worker/TaskFile. `ExportCoordinator` + `IExportProcessor`. Add format: processor → `ExportType` → `AppServices` → `DirectoryLocator` + контракт. Details: [`DrawingExpor
if (Test-Path (Join-Path $root $old)) { Rename-Item (Join-Path $root $old) (Join-Path $root $new) }
tModule/AGENTS.md`](../DrawingExpor
if (Test-Path (Join-Path $root $old)) { Rename-Item (Join-Path $root $old) (Join-Path $root $new) }
tModule/AGENTS.md); алгоритм (контракт: пути, именование листов, инварианты) — [`Docs/Export.md`](Export.md).

## WorkerBridge

`TaskFile`/`ResultFile` XML. `TaskExecutor` in WorkerBridge → `ExportCoordinator`. Contract: [`Docs/BimPluginContract.md`](BimPluginContract.md). Details: [`WorkerBridge/AGENTS.md`](../WorkerBridge/AGENTS.md).

## AutoDimensionModule

Авто-образмеривание помещений и контура периметра. Интерактивная ribbon-команда `AutoDimensionCommand`. Details: [`AutoDimensionModule/AGENTS.md`](../AutoDimensionModule/AGENTS.md); алгоритмы — [`Docs/AutoDimension.md`](AutoDimension.md), [`Docs/AutoDimension-Rooms.md`](AutoDimension-Rooms.md), [`Docs/AutoDimension-Perimeter.md`](AutoDimension-Perimeter.md).

## ColumnDimensionModule

Образмеривание несущих колонн на активном плане. Интерактивная ribbon-команда `ColumnDimensionCommand`. Details: [`ColumnDimensionModule/AGENTS.md`](../ColumnDimensionModule/AGENTS.md); алгоритм — [`Docs/ColumnDimension.md`](ColumnDimension.md).

## ProjectParametersExportModule

Экспортирует только общие параметры активного проекта в стандартный ФОП Revit через ribbon-команду `ExportProjectParametersCommand`. Перед заменой выбранного файла временный ФОП открывается API активного Revit; нераспознанный файл не сохраняется. В Revit 2019 параметр `FAMILYTYPE` экспортируется только если его обязательный `DATACATEGORY` найден в подключённом исходном ФОП по GUID.

## Add a Module

1. Project + reference in `RevitBIMFusion.csproj`
2. Wire in `AppServices.Initialize()` + `ResolveHandlerType`
3. Ribbon command only if interactive (export formats — пункты pulldown «EXPORT» + через TaskFile `commandText` в headless)

Host wiring: [`RevitBIMFusion/AGENTS.md`](../RevitBIMFusion/AGENTS.md).
