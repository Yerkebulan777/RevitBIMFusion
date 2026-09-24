# RevitBIMFusion (Host)

> Композиция и команды: [`Docs/Architecture.md`](../Docs/Architecture.md). Headless: [`WorkerBridge/AGENTS.md`](../WorkerBridge/AGENTS.md), [`BimPluginContract.md`](../Docs/BimPluginContract.md). Стиль: [`STYLEGUIDE.md`](../STYLEGUIDE.md).

```
Application.cs                 startup, ExternalEvent, crash handlers
Commands/                      ExportCommandHandler, AutoDimensionHandler, ElementInfoHandler
Infrastructure/AppServices.cs  composition root
Infrastructure/Ui/             RibbonPanelBuilder, ExportAvailability
```

`OnStartup`: `AssemblyResolver.Install()` → `AbortOnIncompleteDeploy()` → `AppServices.Initialize()` → ribbon → env? → ExternalEvent.

- `AssemblyResolver` до логов; Commands в `ToolkitResolveScope` (R23+). LoadFrom из папки add-in (`itextsharp` и др.).
- `AbortOnIncompleteDeploy`: недостающие неподписанные DLL → Critical + kill. Интерактив — `TaskDialog`; headless — `ResultFile.Failed` в `task.ResultFilePath` (иначе очередь висит). Единственный интерактивный kill — контракт §Kill-семантика.
- Headless: `Idling` только Raise ExternalEvent; работа в `WorkerEventHandler` (`ActiveView` иначе нельзя).
- Сбой: лог + flush; headless → `CloseRevitApplication`; интерактив — Revit жив.

## Ribbon

- **EXPORT** — активный документ → `ExportCoordinator` (без XML). Итог — `ResultFileMapper` / `TaskDialog`.
- **AUTODIM** — раскрывающаяся, как EXPORT: **Run** (Floor Plan, Architectural, Project North) и **Settings** (`AutoDimensionSettingsHandler`, окно настроек алгоритма); только лента. Алгоритм: [`AutoDimensionModule/AGENTS.md`](../AutoDimensionModule/AGENTS.md).
- **INFO** — выбранные геометрические элементы (или выбор на виде) → категория, тип, Id и основные параметры в буфер; у линий ещё стиль и длина. Окно в конце — число элементов и категории. Формат: [`ElementInfo.md`](../Docs/ElementInfo.md).

Новый модуль: [`Architecture.md`](../Docs/Architecture.md#добавление-нового-модуля) — `AppServices` + `ResolveHandlerType`; кнопка ленты только для интерактива.
