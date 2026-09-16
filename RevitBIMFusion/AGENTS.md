# RevitBIMFusion (Host) — Руководство по AI-агенту

> [`STYLEGUIDE.md`](../STYLEGUIDE.md). Инициализация, композиция, паттерн команд — [`Docs/Architecture.md`](../Docs/Architecture.md).

Точка входа, Composition Root, лента UI, диспетчеризация команд.

## Структура

```
Application.cs              — startup, headless ExternalEvent, crash handlers
Commands/                   — ExportCommandHandler (PDF/DWG/NWC/IFC/DATA), AutoDimensionHandler, WallReinforcementHandler, ProjectParametersExportHandler
Infrastructure/AppServices.cs — composition root
Infrastructure/Ui/          — RibbonPanelBuilder, ExportAvailability
```

WorkerBridge: `Services/TaskExecutor.cs` — open RVT + export.

## Запуск

`OnStartup` → `AssemblyResolver.Install()` → `AbortOnIncompleteDeploy()` → `AppServices.Initialize()` → ribbon → `REVITBIMFUSION_TASK_FILE`? → ExternalEvent headless run.

`AssemblyResolver` до инициализации логов. Commands в `ToolkitResolveScope` (R23+). Резолвит DLL из папки add-in (в т.ч. `itextsharp` для PDF merge) — Revit LoadFrom иначе не находит зависимости.

`AbortOnIncompleteDeploy` — fail fast при неполной установке: `AssemblyResolver.FindMissingDependencies()` (LoadFrom ещё не загруженных неподписанных DLL, без повторной загрузки уже сидящих в домене), затем лог `Critical` и kill процесса. В интерактиве — `TaskDialog`, в headless — `ResultFile.Failed` в `task.ResultFilePath` (`WorkerCommandHandler` дотуда не доходит, а процесс без результата очередь видит как зависание). Иначе дыра в деплое всплывает через минуты работы (PDF merge падал на `itextsharp` после печати всех листов). Единственное исключение из «Revit не убивается в интерактиве» — см. контракт [`BimPluginContract.md` §Kill-семантика](../Docs/BimPluginContract.md).

### ExternalEvent (headless)

Метод `Idling` не может переключать `ActiveView` — экспорт PDF завершается ошибкой. Шаблон: `Idling` только вызывает `ExternalEvent`; `WorkerEventHandler.Execute` выполняет команду. Полная трассировка: [`WorkerBridge/AGENTS.md`](../WorkerBridge/AGENTS.md).

## Лента UI (Ribbon)

- **Export** — pulldown «EXPORT» (лицо стабильно, формат — пункты списка PDF/DWG/NWC/IFC/DATA); активный документ → `ExportCommandHandler` → `ExportCoordinator` напрямую (без записи ResultFile). Пользователю — `ResultFileMapper`: успех — `TaskDialog` (`outputFiles` + `warningMessage`), сбой — `errorMessage` с префиксом пути к `.rvt`
- **Auto Dimension** — active Floor Plan (Architectural, Project North), диалог типов H/V размеров, `AutoDimensionModule`. Только лента, не Worker.
- **Export Project Parameters** — активный документ, экспорт общих параметров в ФОП, `ProjectParametersExportModule`
- **Wall Reinforcement** — ровно одна выбранная несущая стена (не витраж), `VerticalReinforcementModule`

## Обработка сбоев и headless-режим

Глобальные обработчики сбоев в `Application`: логирование + flush; в headless → `CloseRevitApplication` (в интерактиве — только flush, Revit остаётся активным). Контракт headless (`TaskExecutor`, ResultFile, порядок): [`WorkerBridge/AGENTS.md`](../WorkerBridge/AGENTS.md) и [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md).

## Добавление модуля

Процедура — [`Docs/Architecture.md` → Добавление нового модуля](../Docs/Architecture.md#добавление-нового-модуля); регистрация — `AppServices.Initialize()` → `ResolveHandlerType`, кнопка ленты только для интерактивных команд.

Авторазмеры: [`AutoDimensionModule/AGENTS.md`](../AutoDimensionModule/AGENTS.md). Армирование стен: [`VerticalReinforcementModule/AGENTS.md`](../VerticalReinforcementModule/AGENTS.md).
