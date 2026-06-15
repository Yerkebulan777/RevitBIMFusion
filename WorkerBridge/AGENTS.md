# WorkerBridge — AI Agent Guide

Мост между Revit AddIn и внешним BIM Worker-оркестратором.  
Полный контракт: [`Docs/BimPluginContract.md`](../Docs/BimPluginContract.md)

## Структура

```
WorkerBridge/
├── WorkerBridgeModule.cs           # DI-регистрация
├── Commands/
│   └── WorkerCommandHandler.cs     # ICommandHandler — основной поток
└── Core/
    ├── Contracts.cs                # TaskFile, ResultFile DTO
    ├── IBimTaskExecutor.cs         # Интерфейс исполнителя BIM-команд
    └── JsonIo.cs                   # TaskFileParser, ResultFileWriter
```

Реальный исполнитель (`BimTaskExecutor`) живёт в `RevitBIMFusion/Infrastructure/Worker/`,  
т.к. он зависит от `ExportCoordinator` из `ExportModule`, которого нет в ссылках `WorkerBridge`.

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

## DI Lifetimes

```csharp
// WorkerBridgeModule (только handler):
services.AddScoped<WorkerCommandHandler>();

// ServiceCollectionBuilder (host — регистрирует cross-module зависимость):
services.AddSingleton<IBimTaskExecutor, BimTaskExecutor>();
```

## Добавить новую команду

Расширить `BimTaskExecutor.CommandMap` (`RevitBIMFusion/Infrastructure/Worker/`):
```csharp
["IFC"] = ExportType.Ifc,
```
И добавить соответствующий `IExportProcessor` в `ExportModule`.

## Алгоритм

[`WorkerBridge/ALGORITHM.md`](ALGORITHM.md)
