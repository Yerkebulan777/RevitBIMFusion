# WorkerBridge — Руководство по AI-агенту

> [`STYLEGUIDE.md`](../STYLEGUIDE.md). Контракт: [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md).

XML task adapter (`TaskFile`/`ResultFile`) + диспатч headless-команд. Команда резолвится по `commandText` через `IWorkerCommand`; логика экспорта — в `ExportCoordinator` (`DrawingExportModule`).

## Структура

```
Commands/WorkerCommandHandler.cs — orchestration (headless, contract), резолв IWorkerCommand
Commands/ExportWorkerCommand.cs  — fresh-skip + уникальный TEMP RVT + TaskExecutor
Commands/ResaveWorkerCommand.cs  — RESAVE: без fresh-skip
Services/TaskExecutor.cs         — open detached, LinkHelper, SaveAs TEMP, ExportCoordinator
Services/DocumentResaver.cs      — open detached + общий RevitFileHelper.SaveAs
Services/ResultFileMapper.cs     — ExportResult → ResultFile (Worker и ribbon)
Services/TaskFilePathResolver.cs — REVITBIMFUSION_TASK_FILE + file picker
Core/Contracts.cs, IWorkerCommand.cs, XmlIo.cs
```

## Поток выполнения

**Headless:** `REVITBIMFUSION_TASK_FILE` → `OnStartup` → one-shot `Idling` → `ExternalEvent` → `WorkerEventHandler` → `WorkerCommandHandler.Execute(..., isHeadless: true)`.

Интерактивный экспорт — ribbon pulldown «EXPORT» в `RevitBIMFusion` (`ExportCommandHandler` → `ExportCoordinator` напрямую, без записи TaskFile/ResultFile). Итог пользователю — `ResultFileMapper` (те же поля ResultFile), только для активного файла. WorkerBridge остаётся headless-only для XML.

**Core:** parse TaskFile → резолв `IWorkerCommand` по `commandText` → `Prepare` (имя модели, отложенный запуск, TEMP-путь) → `Run` → write ResultFile to `task.ResultFilePath` → headless: delete task file → `LogManager.ShutdownAndDiscardIfClean` (delete current per-task log if no ERR/FTL) → close Revit → внешний Worker удаляет TEMP-папку по контракту.

Папка лога — `CommandText` найденной команды (для неизвестного кода — `UNSUPPORTED`), не сырой `commandText` из XML: он не валидируется и как сегмент пути увёл бы очистку логов за пределы `Logs`.

**Kill-семантика, Startup Handoff, режимы запуска, коды команд** — эталон в [`BimPluginContract.md`](../Docs/BimPluginContract.md) (§Kill-семантика, §Revit Startup Handoff, §Команды); здесь не дублируется.

Зачем нужен `ExternalEvent`: Revit блокирует смену `ActiveView` внутри `Idling`, а для экспорта листов PDF требуется активация вида каждого листа. См. [`RevitBIMFusion/AGENTS.md`](../RevitBIMFusion/AGENTS.md).

## Критичные правила

Операционные инварианты; поля XML и коды команд — только в контракте.

- **No** `Revit.exe /command "WORKER"` — Revit открывает `"WORKER"` как имя файла
- Worker запускает `Revit.exe /language RUS` (русская локаль) — см. контракт §Revit Startup Handoff
- Путь к задаче передаётся **только** через `REVITBIMFUSION_TASK_FILE` (переменная среды процесса, не всей системы)
- Валидация переменной среды: абсолютный путь, расширение `.xml`, файл существует, `Path.GetFullPath` равен входу
- Worker-режим определяется только наличием переменной среды (`TaskFilePathResolver.TryResolve`); ribbon-команды процесс не закрывают
- Авторазмеры — только интерактивно через ленту, **не** через Worker / TaskFile
- После ResultFile: `LogManager.ShutdownAndDiscardIfClean` — удаляет текущий per-task лог, если в прогоне не было ERR/FTL (решение по уровням лога, не по `ResultStatus`)
- Новая headless-команда: реализовать `IWorkerCommand` и зарегистрировать в `AppServices.Initialize()` — `WorkerCommandHandler` не правится. Команда может жить в отдельном модуле: WorkerBridge её не знает
- `ExportWorkerCommand.Prepare` — `ExportRequest.FromRevitPath` + `IsFreshOutputAvailable` по исходному `filePath`; только после miss создаёт `%TEMP%\RBF-{GUID}` и `PreparedWorkerCommand.TemporaryDirectoryPath`
- `TaskExecutor` после Audit/Detach и управления связями вызывает общий `RevitFileHelper.SaveAs`; временный RVT получает точное имя исходного файла без `_отсоединено`
- `WorkerCommandHandler` добавляет `TemporaryDirectoryPath` и к успеху, и к ошибке; при fresh-skip, RESAVE и ошибке до выделения директории поле отсутствует
- Внешний Worker после чтения ResultFile и завершения Revit валидирует и удаляет TEMP-директорию; точный порядок и проверки — [`BimPluginContract.md`](../Docs/BimPluginContract.md)
- `ResaveWorkerCommand` — без fresh-skip, `outputFiles` = исходный `.rvt`; общий SaveAs использует `MaximumBackups = 25`, `SaveAsCentral` только при `document.IsWorkshared`

## Проверки перед коммитом (Worker)

1. `dotnet format --verify-no-changes`
2. Сборка `Debug.R19`, `Debug.R23`, `Debug.R26`
3. При изменении `Contracts.cs` или `XmlIo.cs` — синхронизировать XSD-схемы ([`Docs/TaskFile.schema.xsd`](../Docs/TaskFile.schema.xsd), [`Docs/ResultFile.schema.xsd`](../Docs/ResultFile.schema.xsd))
