# WorkerBridge — AI Agent Guide

Принимает BIM-задачи через JSON-контракт (TaskFile/ResultFile).  
Полный контракт: [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md)

> **Зависимости:** `WorkerBridge` зависит от `RevitUtils` (для `RevitUtils.Commands` — `ICommandHandler`, `CommandContext`) и от `CommonUtils` (для `PathHelper`). Revit API доступен транзитивно через `Nice3point.Revit.Api.RevitAPIUI` (`PrivateAssets="All"`).
>
> **Архитектурная граница:** любая новая бизнес-логика с Revit API внутри `WorkerBridge` — **архитектурная ошибка**. Выносите её в `RevitBIMFusion/Infrastructure/Worker/` (через `IBimTaskExecutor`) и вызывайте из host-кода. Правило — в [CONTRIBUTING.md → Слои зависимостей](../../CONTRIBUTING.md#слои-зависимостей-revitutils--nice3pointrevitextensions).

## Структура

```
WorkerBridge/
├── WorkerBridgeModule.cs           # DI-регистрация (только WorkerCommandHandler)
├── Commands/
│   └── WorkerCommandHandler.cs     # ICommandHandler — основной поток
└── Core/
    ├── Contracts.cs                # TaskFile, ResultFile DTO
    ├── IBimTaskExecutor.cs         # Интерфейс исполнителя BIM-команд
    └── JsonIo.cs                   # TaskFileParser, ResultFileWriter

Host (регистрирует IBimTaskExecutor):
  RevitBIMFusion/Infrastructure/Worker/
  ├── BimTaskExecutor.cs            # Production-исполнитель → ExportCoordinator
  └── MockBimTaskExecutor.cs        # Mock-исполнитель для отладки bridge-сценариев
```

Реальный исполнитель (`BimTaskExecutor`) живёт в `RevitBIMFusion/Infrastructure/Worker/`,  
т.к. он зависит от `ExportCoordinator` из `ExportModule`, которого нет в ссылках `WorkerBridge`.  
Исполнитель выбирается хостом через `RevitBIMFusion/appsettings.json`:

```json
{
  "WorkerBridge": {
    "ExecutorType": "Production"
  }
}
```

Допустимые значения: `Production` и `Mock`. `MockBimTaskExecutor` имитирует задержку и случайные сбои для отладки WorkerBridge без реального экспорта.

## Поток

```
WorkerCommand (RevitBIMFusion/Commands/Dispatched/)
  └─ WorkerCommandHandler.Execute(CommandContext, out message)
       ├─ ResolveTaskFilePath()            → сканирует CLI args, fallback OpenFileDialog
       ├─ TaskFileParser.Parse()           → TaskFile (валидация обязательных полей)
       ├─ IBimTaskExecutor.Execute(uidoc)  → выполнение (BimTaskExecutor → ExportCoordinator или Mock)
       └─ ResultFileWriter.Write(task.ResultFilePath, resultFile)  ← ОБЯЗАТЕЛЬНО этот путь!
```

## Критические правила

- **`task.ResultFilePath` — источник истины.** AddIn обязан писать result именно туда. Никогда не вычислять путь самостоятельно.
- **Атомарная запись:** `result.tmp` → rename. `ResultFileWriter` делает это автоматически.
- `File.Move(src, dst, overwrite: true)` доступен только на .NET 5+; для net48 используется `Delete + Move` под `#if NET5_0_OR_GREATER`.
- `WorkerCommandHandler` принимает `IBimTaskExecutor` через constructor injection — резолвится из DI-контейнера хоста.
- **`ResultFile.Status` — enum `ResultStatus`** (`Done`, `Failed`, `Cancelled`), сериализуется в JSON как `"done"`/`"failed"`/`"cancelled"` через `JsonStringEnumConverter(JsonNamingPolicy.CamelCase)`. Не сравнивать со строками напрямую.
- **`task.ContractVersion`** — если указан, поддерживается major version `0.x`. Валидируется в `BimTaskExecutor.Execute` (не в `TaskFileParser.Parse`, т.к. это domain-логика исполнителя).
- **`task.FilePath`** валидируется в `BimTaskExecutor.Execute`: должен иметь расширение `.rvt` и существовать на диске.
- **`task.Options`** читает только whitelist: `continueOnError`, `openFolder`, PDF-related ключи (`addBookmarks`, `paperFormat`, `orientation`, `dpi`) логируются как follow-up. Неизвестные ключи игнорируются.

## DI Lifetimes

```csharp
// WorkerBridgeModule (только handler):
services.AddScoped<WorkerCommandHandler>();

// ServiceCollectionBuilder (host — регистрирует cross-module зависимость):
// WorkerBridge.ExecutorType = "Production"
services.AddSingleton<IBimTaskExecutor, BimTaskExecutor>();

// WorkerBridge.ExecutorType = "Mock"
services.AddSingleton<IBimTaskExecutor, MockBimTaskExecutor>();
```

`IBimTaskExecutor` регистрируется в `ServiceCollectionBuilder.Build()`, а **не** в `WorkerBridgeModule`, т.к. конфигурация исполнителя — ответственность хоста.

## Добавить новую команду

Расширить `BimTaskExecutor.CommandMap` (`RevitBIMFusion/Infrastructure/Worker/`):
```csharp
["IFC"] = ExportType.Ifc,
```
И добавить соответствующий `IExportProcessor` в `ExportModule`.

## Алгоритм

[`WorkerBridge/ALGORITHM.md`](ALGORITHM.md) — детальный поток, обработка ошибок, технические особенности.
