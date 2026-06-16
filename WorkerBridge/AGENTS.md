# WorkerBridge — AI Agent Guide

Мост между Revit AddIn и внешним BIM Worker-оркестратором.  
Полный контракт: [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md)

> **Зависимости:** `WorkerBridge` намеренно **НЕ зависит** от `RevitUtils` и `Nice3point.Revit.Extensions`. Это Tier 0-only модуль (JSON-файлы `TaskFile`/`ResultFile`, сериализация). Если вам понадобилось что-то из Revit API внутри `WorkerBridge` — это **архитектурная ошибка**: вынесите в отдельный helper-адаптер (например, в `RevitBIMFusion/Infrastructure/Worker/`) и вызывайте его из host-кода, а не из `WorkerBridge`. Правило — в [CONTRIBUTING.md → Слои зависимостей](../../CONTRIBUTING.md#слои-зависимостей-revitutils--nice3pointrevitextensions).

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
  └── BimTaskExecutor.cs            # Production-исполнитель → ExportCoordinator
```

Реальный исполнитель (`BimTaskExecutor`) живёт в `RevitBIMFusion/Infrastructure/Worker/`,  
т.к. он зависит от `ExportCoordinator` из `ExportModule`, которого нет в ссылках `WorkerBridge`.  
`MockBimTaskExecutor` **не существует** — исполнитель сразу production-ready.

## Поток

```
WorkerDispatchedCommand (RevitBIMFusion/Commands/Dispatched/)
  └─ WorkerCommandHandler.Execute(CommandContext, out message)
       ├─ ResolveTaskFilePath()            → сканирует CLI args, fallback OpenFileDialog
       ├─ TaskFileParser.Parse()           → TaskFile (валидация обязательных полей)
       ├─ IBimTaskExecutor.Execute(uidoc)  → выполнение (BimTaskExecutor → ExportCoordinator)
       └─ ResultFileWriter.Write(task.ResultFilePath, resultFile)  ← ОБЯЗАТЕЛЬНО этот путь!
```

## Критические правила

- **`task.ResultFilePath` — источник истины.** AddIn обязан писать result именно туда. Никогда не вычислять путь самостоятельно.
- **Атомарная запись:** `result.tmp` → rename. `ResultFileWriter` делает это автоматически.
- `File.Move(src, dst, overwrite: true)` доступен только на .NET 5+; для net48 используется `Delete + Move` под `#if NET5_0_OR_GREATER`.
- `WorkerCommandHandler` принимает `IBimTaskExecutor` через constructor injection — резолвится из DI-контейнера хоста.
- **`ResultFile.Status` — enum `ResultStatus`** (`Done`, `Failed`, `Cancelled`), сериализуется в JSON как `"done"`/`"failed"`/`"cancelled"` через `JsonStringEnumConverter(JsonNamingPolicy.CamelCase)`. Не сравнивать со строками напрямую.
- **`task.ContractVersion`** — если указан, обязан быть `"0.1"`. Валидируется в `BimTaskExecutor.Execute` (не в `TaskFileParser.Parse`, т.к. это domain-логика исполнителя).
- **`task.FilePath`** валидируется в `BimTaskExecutor.Execute`: должен иметь расширение `.rvt` и существовать на диске.

## DI Lifetimes

```csharp
// WorkerBridgeModule (только handler):
services.AddScoped<WorkerCommandHandler>();

// ServiceCollectionBuilder (host — регистрирует cross-module зависимость):
services.AddSingleton<IBimTaskExecutor, BimTaskExecutor>();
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
