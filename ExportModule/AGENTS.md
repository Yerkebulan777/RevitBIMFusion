# ExportModule — AI Agent Guide

Экспорт документов Revit в PDF, DWG, NWC.

## Структура

```
ExportModule/
├── ExportModuleModule.cs           # DI-регистрация
├── Commands/
│   └── ExportModuleCommandHandler.cs   # ICommandHandler
├── Core/
│   ├── ExportCoordinator.cs        # Координатор: перебирает IExportProcessor
│   ├── IExportProcessor.cs         # Интерфейс процессора формата
│   ├── ExportRequest.cs            # Входной DTO
│   └── ExportResult.cs             # Выходной DTO
└── Processors/
    ├── PdfExportProcessor.cs
    ├── DwgExportProcessor.cs
    └── NwcExportProcessor.cs
```

## Поток команды

```
ExportModuleDispatchedCommand (RevitBIMFusion/Commands/Dispatched/)
  └─ ExportModuleCommandHandler.Execute(CommandContext, out message)
       └─ ExportCoordinator.Run(ExportRequest)
            ├─ PdfExportProcessor.Process(doc, request) → ExportResult
            ├─ DwgExportProcessor.Process(doc, request) → ExportResult
            └─ NwcExportProcessor.Process(doc, request) → ExportResult
```

## Как добавить новый формат

1. Реализовать `IExportProcessor` в `Processors/`
2. Зарегистрировать в `ExportModuleModule.RegisterServices`:
   ```csharp
   services.AddTransient<IExportProcessor, YourFormatProcessor>();
   ```
   `ExportCoordinator` получает все реализации через `IEnumerable<IExportProcessor>`.

## Ключевые правила

- `TransactionMode.Manual` — процессоры сами управляют транзакциями если нужно
- NO async/await в `Execute` — UI thread Revit
- `context.Document` — активный документ; проверять что документ сохранён перед экспортом
- Детали ошибок копировать в clipboard через `[CopyResultToClipboard]`

## Алгоритм

[`ExportModule/ALGORITHM.md`](ALGORITHM.md)
