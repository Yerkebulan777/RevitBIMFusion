# WorkerBridge

> XML-контракт: [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md). Экспорт — `ExportCoordinator`. Стиль: [`STYLEGUIDE.md`](../STYLEGUIDE.md).

Headless-адаптер `TaskFile`/`ResultFile`. Команда — `IWorkerCommand` по `commandText`. На ленте XML не пишется.

```
Commands/WorkerCommandHandler.cs  резолв IWorkerCommand, ResultFile
Commands/ExportWorkerCommand.cs   fresh-skip → TEMP RVT → TaskExecutor
Commands/ResaveWorkerCommand.cs   RESAVE, без fresh-skip
Services/TaskExecutor.cs          detach, LinkHelper, SaveAs TEMP, ExportCoordinator
Services/DocumentResaver.cs       detach + RevitFileHelper.SaveAs
Services/ResultFileMapper.cs      ExportResult → ResultFile (и ribbon)
Services/TaskFilePathResolver.cs  REVITBIMFUSION_TASK_FILE
Core/Contracts.cs, IWorkerCommand.cs, XmlIo.cs
```

Поток: env → `OnStartup` → `Idling` → `ExternalEvent` → `Execute(isHeadless: true)` → ResultFile → удалить TaskFile → `ShutdownAndDiscardIfClean` → закрыть Revit. `Idling` не меняет `ActiveView` — поэтому ExternalEvent ([хост](../RevitBIMFusion/AGENTS.md)). Папка лога — `CommandText` найденной команды (`UNSUPPORTED`, если неизвестна), не сырой XML.

Kill / handoff / коды / поля XML — только в контракте.

- Не `Revit.exe /command "WORKER"`: Revit откроет это как файл.
- Задача — только `REVITBIMFUSION_TASK_FILE` процесса: абсолютный `.xml`, файл есть, `Path.GetFullPath` = вход. Worker-режим = переменная задана.
- Авторазмеры не через Worker.
- Новая команда: `IWorkerCommand` + `AppServices.Initialize()`; `WorkerCommandHandler` не править.
- `ExportWorkerCommand.Prepare`: fresh-skip по исходному `filePath`; `%TEMP%\RBF-{GUID}` только после miss. `TaskExecutor` SaveAs — точное имя исходного RVT.
- `TemporaryDirectoryPath` на успех и ошибку; нет при fresh-skip, RESAVE, ошибке до TEMP.
- `ResaveWorkerCommand`: `outputFiles` = исходный `.rvt`.
- Смена `Contracts.cs` / `XmlIo.cs` — синхронизировать [`TaskFile.schema.xsd`](../Docs/TaskFile.schema.xsd), [`ResultFile.schema.xsd`](../Docs/ResultFile.schema.xsd).
