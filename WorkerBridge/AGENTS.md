# WorkerBridge

Выполняет задания без интерфейса. Протокол, команды и поля — [контракт](../Docs/BimPluginContract.md).

`REVITBIMFUSION_TASK_FILE` → `OnStartup` → `Idling` → `ExternalEvent` → `WorkerCommandHandler` находит `IWorkerCommand` → ResultFile → закрытие Revit.

- **Команды:** `ExportWorkerCommand` (`TaskExecutor`), `ResaveWorkerCommand` (`DocumentResaver`). AUTODIM и FAMVAL зарегистрированы в хосте, чтобы WorkerBridge не зависел от их модулей.
- **Новая команда** — `IWorkerCommand` + `AppServices.Initialize()`; `WorkerCommandHandler` не меняется.
- **Headless-процесс всегда завершается:** если задание пропало или `ExternalEvent` не принят, пишется ResultFile и Revit закрывается. Перед закрытием не вызывайте `LogManager.Shutdown`: журнал получает последние записи.
- Передавайте задание через переменную, а не `Revit.exe /command`: Revit откроет аргумент как файл.
- Меняете `Contracts.cs` или `XmlIo.cs` — обновите [`TaskFile.schema.xsd`](../Docs/TaskFile.schema.xsd) и [`ResultFile.schema.xsd`](../Docs/ResultFile.schema.xsd).
