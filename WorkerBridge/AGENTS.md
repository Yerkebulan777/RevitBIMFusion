# WorkerBridge

> XML-контракт, kill / handoff / коды / поля — только в [`BimPluginContract.md`](../Docs/BimPluginContract.md). Экспорт — `ExportCoordinator`.

Headless-адаптер `TaskFile`/`ResultFile`; команда — `IWorkerCommand` по `commandText`. Лента XML не пишет.

- `WorkerCommandHandler` резолвит `IWorkerCommand` и пишет `ResultFile`. `ExportWorkerCommand`: fresh-skip → TEMP RVT → `TaskExecutor` (detach, `LinkHelper`, SaveAs TEMP, `ExportCoordinator`). `ResaveWorkerCommand` (RESAVE): без fresh-skip, `DocumentResaver` = detach + `RevitFileHelper.SaveAs`, `outputFiles` = исходный `.rvt`. `AutoDimensionWorkerCommand` (AUTODIM) зарегистрирован в хосте, чтобы WorkerBridge не зависел от AutoDimensionModule: `DimensionBatch` — все подходящие планы, rollback каждого вида, без Save RVT, логи/отчёт сохраняются; контракт, runner, exit codes — [BimPluginContract.md#autodim](../Docs/BimPluginContract.md#autodim). `ResultFileMapper`: `ExportResult` → `ResultFile` (и лента). `TaskFilePathResolver`: `REVITBIMFUSION_TASK_FILE`.

Поток: env → `OnStartup` → `Idling` → `ExternalEvent` → `Execute(isHeadless: true)` → ResultFile → удалить TaskFile → закрыть лог → закрыть Revit. Логи всех команд сохраняются — см. [контракт](../Docs/BimPluginContract.md). ExternalEvent — потому что `Idling` не меняет `ActiveView` ([хост](../RevitBIMFusion/AGENTS.md)). Если TaskFile пропал или ExternalEvent не принят за 30 с — ResultFile (когда путь известен) и закрытие Revit: headless-процесс не остаётся открытым. Папка лога — `CommandText` найденной команды (`UNSUPPORTED`, если неизвестна), не сырой XML.

- Не `Revit.exe /command "WORKER"`: Revit откроет это как файл.
- Worker-режим = задан `REVITBIMFUSION_TASK_FILE` процесса: абсолютный `.xml`, файл есть, `Path.GetFullPath` = вход.
- Новая команда: `IWorkerCommand` + `AppServices.Initialize()`; `WorkerCommandHandler` не править.
- `ExportWorkerCommand.Prepare`: fresh-skip по исходному `filePath`; `%TEMP%\RBF-{GUID}` — только после miss. `TaskExecutor` SaveAs — точное имя исходного RVT.
- `TemporaryDirectoryPath` — на успех и ошибку; нет при fresh-skip, RESAVE, ошибке до TEMP.
- Смена `Contracts.cs` / `XmlIo.cs` — синхронизировать [`TaskFile.schema.xsd`](../Docs/TaskFile.schema.xsd), [`ResultFile.schema.xsd`](../Docs/ResultFile.schema.xsd).
