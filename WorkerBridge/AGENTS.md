# WorkerBridge

> XML-контракт, kill / handoff / коды / поля — только в [`BimPluginContract.md`](../Docs/BimPluginContract.md). Экспорт — `ExportCoordinator`.

Headless-адаптер `TaskFile`/`ResultFile`; команда — `IWorkerCommand` по `commandText`. Лента XML не пишет.

```
Commands/WorkerCommandHandler.cs  резолв IWorkerCommand, ResultFile
Commands/ExportWorkerCommand.cs   fresh-skip → TEMP RVT → TaskExecutor
Commands/ResaveWorkerCommand.cs   RESAVE, без fresh-skip
Services/TaskExecutor.cs          detach, LinkHelper, SaveAs TEMP, ExportCoordinator
Services/DocumentResaver.cs       detach + RevitFileHelper.SaveAs
Services/ResultFileMapper.cs      ExportResult → ResultFile (и лента)
Services/TaskFilePathResolver.cs  REVITBIMFUSION_TASK_FILE
Core/Contracts.cs, IWorkerCommand.cs, XmlIo.cs
```

Поток: env → `OnStartup` → `Idling` → `ExternalEvent` → `Execute(isHeadless: true)` → ResultFile → удалить TaskFile → `ShutdownAndDiscardIfClean` → закрыть Revit. ExternalEvent — потому что `Idling` не меняет `ActiveView` ([хост](../RevitBIMFusion/AGENTS.md)). Папка лога — `CommandText` найденной команды (`UNSUPPORTED`, если неизвестна), не сырой XML.

- Не `Revit.exe /command "WORKER"`: Revit откроет это как файл.
- Worker-режим = задан `REVITBIMFUSION_TASK_FILE` процесса: абсолютный `.xml`, файл есть, `Path.GetFullPath` = вход.
- Авторазмеры — не через Worker.
- Новая команда: `IWorkerCommand` + `AppServices.Initialize()`; `WorkerCommandHandler` не править.
- `ExportWorkerCommand.Prepare`: fresh-skip по исходному `filePath`; `%TEMP%\RBF-{GUID}` — только после miss. `TaskExecutor` SaveAs — точное имя исходного RVT.
- `TemporaryDirectoryPath` — на успех и ошибку; нет при fresh-skip, RESAVE, ошибке до TEMP.
- `ResaveWorkerCommand`: `outputFiles` = исходный `.rvt`.
- Смена `Contracts.cs` / `XmlIo.cs` — синхронизировать [`TaskFile.schema.xsd`](../Docs/TaskFile.schema.xsd), [`ResultFile.schema.xsd`](../Docs/ResultFile.schema.xsd).
