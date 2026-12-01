# RevitBIMFusion (Host)

> Композиция и команды — [`Architecture.md`](../Docs/Architecture.md). Headless — [`WorkerBridge`](../WorkerBridge/AGENTS.md), [контракт](../Docs/BimPluginContract.md).

`Application.cs` (startup, ExternalEvent, crash handlers) · `Commands/` (`ExportCommandHandler`, `AutoDimensionHandler`, `ElementInfoHandler`) · `Infrastructure/AppServices.cs` (composition root) · `Infrastructure/Ui/` (`RibbonPanelBuilder`, `ExportAvailability`).

`OnStartup`: `AssemblyResolver.Install()` → `AbortOnIncompleteDeploy()` → `AppServices.Initialize()` → ribbon → env? → ExternalEvent.

- `AssemblyResolver` — до логов; LoadFrom из папки add-in (`itextsharp` и др.). Commands идут в `ResolveHelper.BeginAssemblyResolveScope` ([`RevitUtils`](../RevitUtils/AGENTS.md#нюансы)).
- `AbortOnIncompleteDeploy`: нет неподписанных DLL → Critical + kill. Интерактив — `TaskDialog`; headless — `ResultFile.Failed` в `task.ResultFilePath` (иначе очередь висит). Единственный интерактивный kill — контракт §Kill-семантика.
- Headless: `Idling` только Raise ExternalEvent, работа — в `WorkerEventHandler` (иначе `ActiveView` нельзя).
- Сбой: лог + flush; headless → `CloseRevitApplication`, интерактив — Revit жив.

Лента:

- **EXPORT** — активный документ → `ExportCoordinator` (без XML); итог — `ResultFileMapper` / `TaskDialog`.
- **AUTODIM** — pulldown: **Run** (Floor Plan, Architectural, Project North), **Settings** (`AutoDimensionSettingsHandler`), **Copy to Floors** (`AutoDimensionCopyHandler`: выбор этажей → preflight → строгое создание новыми привязками). Для агента — Worker-команда AUTODIM и [run-autodim](../.agents/skills/run-autodim/SKILL.md) ([`AutoDimensionModule`](../AutoDimensionModule/AGENTS.md)).
- **COPY ID** — класс и Id элементов → буфер ([`ElementInfoModule`](../ElementInfoModule/AGENTS.md)).
- **ClashWorks** открывает панель проверки коллизий из HTML-отчётов Navisworks. Хост регистрирует панель при интерактивном запуске и освобождает её `ExternalEvent` при завершении ([`ClashWorksModule`](../ClashWorksModule/AGENTS.md)).

Новый модуль — [`Architecture.md`](../Docs/Architecture.md#добавление-нового-модуля): `AppServices` + `ResolveHandlerType`; кнопка ленты только для интерактива.
