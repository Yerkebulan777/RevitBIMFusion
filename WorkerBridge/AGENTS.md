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
    ├── JsonIo.cs                   # TaskFileParser, ResultFileWriter
    └── MockBimTaskExecutor.cs      # Dev-mock (НЕ для production)
```

## Поток

```
WorkerDispatchedCommand (RevitBIMFusion/Commands/Dispatched/)
  └─ WorkerCommandHandler.Execute(CommandContext, out message)
       ├─ ResolveTaskFilePath()          → сканирует CLI args, fallback OpenFileDialog
       ├─ TaskFileParser.Parse()         → TaskFile (валидация обязательных полей)
       ├─ MockBimTaskExecutor.Execute()  → выполнение (заменить на production)
       └─ ResultFileWriter.Write(task.ResultFilePath, resultFile)  ← ОБЯЗАТЕЛЬНО этот путь!
```

## Критические правила

- **`task.ResultFilePath` — источник истины.** AddIn обязан писать result именно туда. Никогда не вычислять путь самостоятельно.
- **Атомарная запись:** `result.tmp` → rename. `ResultFileWriter` делает это автоматически.
- `MockBimTaskExecutor` блокирует UI-поток Revit на 30–300 с — только для отладки.
- `File.Move(src, dst, overwrite: true)` доступен только на .NET 5+; для net48 используется `Delete + Move` под `#if NET5_0_OR_GREATER`.

## DI Lifetimes

```csharp
services.AddSingleton<MockBimTaskExecutor>();   // stateless
services.AddScoped<WorkerCommandHandler>();     // живёт в рамках одной команды
```

## Заменить Mock на production

В `WorkerBridgeModule.RegisterServices`:
```csharp
// Сейчас:
services.AddSingleton<MockBimTaskExecutor>();
// После ввода IBimTaskExecutor:
services.AddSingleton<IBimTaskExecutor, RevitExportBimTaskExecutor>();
```

Контракт `TaskFile`/`ResultFile` при замене не меняется.

## Алгоритм

[`WorkerBridge/ALGORITHM.md`](ALGORITHM.md)
