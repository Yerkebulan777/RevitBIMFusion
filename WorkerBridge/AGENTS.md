# WorkerBridge

> XML-контракт, kill / handoff / коды / поля — только в [`BimPluginContract.md`](../Docs/BimPluginContract.md). Экспорт — `ExportCoordinator`.

Headless-адаптер `TaskFile`/`ResultFile`; команда — `IWorkerCommand` по `commandText`. Лента XML не пишет.

- `WorkerCommandHandler` резолвит `IWorkerCommand` и пишет `ResultFile`.
- `ExportWorkerCommand`: fresh-skip по исходному `filePath` → `TaskExecutor` (detach, `LinkHelper`, `ExportCoordinator`; RVT не копируется и не сохраняется). `temporaryDirectoryPath` в схеме `ResultFile` устарел и не пишется.
- `ResaveWorkerCommand` (RESAVE): без fresh-skip, `DocumentResaver` = detach + `GroupHelper.CleanupUnusedGroupTypes` + `ImportCleanupHelper.DeleteImports` + `PurgeHelper.DeleteUnusedElements` + `RevitFileHelper.SaveAs`, `outputFiles` = исходный `.rvt`.
- `AutoDimensionWorkerCommand` (AUTODIM) регистрируется в хосте, чтобы WorkerBridge не зависел от AutoDimensionModule: `DimensionBatch` — все подходящие планы, rollback каждого вида, без Save RVT, логи и отчёт сохраняются ([контракт](../Docs/BimPluginContract.md#autodim)).
- `ResultFileMapper`: `ExportResult` → `ResultFile` (и лента). `TaskFilePathResolver`: `REVITBIMFUSION_TASK_FILE`.

Поток: env → `OnStartup` → `Idling` → `ExternalEvent` → `Execute(isHeadless: true)` → ResultFile → удалить TaskFile → закрыть Revit. Перед Kill `LogManager.Shutdown` не вызывается: task-лог живёт до смерти процесса и получает хвостовые записи (WRN закрытия документа), а `RevitBIMFusion pid-N.log` под стартовым именем не пересоздаётся. ExternalEvent — потому что `Idling` не меняет `ActiveView` ([хост](../RevitBIMFusion/AGENTS.md)). TaskFile пропал или ExternalEvent не принят за 30 с — ResultFile (если путь известен) и закрытие Revit: headless-процесс не остаётся открытым. Папка лога — `CommandText` найденной команды (`UNSUPPORTED`, если неизвестна), не сырой XML.

- Не `Revit.exe /command "WORKER"`: Revit откроет это как файл.
- Worker-режим = задан `REVITBIMFUSION_TASK_FILE` процесса: абсолютный `.xml`, файл есть, `Path.GetFullPath` = вход.
- Новая команда: `IWorkerCommand` + `AppServices.Initialize()`; `WorkerCommandHandler` не править.
- Смена `Contracts.cs` / `XmlIo.cs` — синхронизировать [`TaskFile.schema.xsd`](../Docs/TaskFile.schema.xsd), [`ResultFile.schema.xsd`](../Docs/ResultFile.schema.xsd).
