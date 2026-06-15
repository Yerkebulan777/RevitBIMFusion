# Architecture

## Структура решения

```
RevitBIMFusion.sln
├── RevitBIMFusion/          # Точка входа, DI, риббон, диспетчеры команд
├── CommonUtils/             # Инфраструктура команд, хостинг
├── RevitUtils/              # Хелперы Revit API
├── ExportModule/            # Модуль экспорта PDF/DWG/NWC
└── WorkerBridge/            # Мост к внешнему BIM Worker-оркестратору
```

---

## Целевые фреймворки

| Revit | Framework | Конфигурация | Define |
|-------|-----------|-------------|--------|
| 2019 | .NET Framework 4.7 | R19 | `REVIT2019` |
| 2023 | .NET Framework 4.8 | R23 | `REVIT2023` |
| 2024 | .NET Framework 4.8 | R24 | `REVIT2024` |
| 2025 | .NET 8.0-windows | R25 | `REVIT2025` |
| 2026 | .NET 8.0-windows | R26 | `REVIT2026` |

Весь код обязан компилироваться на обеих платформах. `#if NET5_0_OR_GREATER` — только когда API платформ реально различаются.

---

## Поток запуска

```
Revit загружает AddIn
  └─ Application.OnStartup()
       ├─ ServiceCollectionBuilder.Build()   → IServiceProvider → ServiceProviderHost.Services
       └─ RibbonPanelBuilder.Create()        → кнопки риббона + AvailabilityController
```

---

## Паттерн команды

Каждая команда состоит из двух классов:

### 1. Dispatched Command (в `RevitBIMFusion/Commands/Dispatched/`)
```csharp
[CommandBehavior(TransactionMode.ReadOnly, RegenerationOption.Manual)]
public sealed class MyDispatchedCommand : DispatchedRevitCommand<MyHandler>;
```
- Это точка входа Revit API
- Декоратор `[CommandBehavior]` задаёт Transaction + Regeneration режимы
- `DispatchedRevitCommand<THandler>` создаёт DI scope, резолвит хендлер, передаёт `CommandContext`
- Опционально `[CopyResultToClipboard]` копирует result message в буфер обмена

### 2. Command Handler (в папке модуля)
```csharp
public sealed class MyHandler(ILogger<MyHandler> logger, MyService service) : ICommandHandler
{
    public Result Execute(CommandContext context, out string message)
    {
        // context.Document, context.UiDocument, context.ActiveView, context.Selection
        message = "Success";
        return Result.Succeeded;
    }
}
```
- Вся бизнес-логика здесь
- Зависимости через constructor injection
- НЕТ async/await — команды выполняются на UI-потоке Revit

---

## Модульная система

Каждый модуль — отдельный C# проект:

```csharp
public static class YourModule
{
    public static void RegisterServices(IServiceCollection services)
    {
        services.AddScoped<YourHandler>();
        services.AddTransient<YourService>();
    }
}
```

Модули регистрируются в `ServiceCollectionBuilder.Build()` в проекте `RevitBIMFusion`.

### Типичные lifetimes
| Тип | Lifetime |
|-----|---------|
| Command Handler | `Scoped` (живёт в рамках одной команды) |
| Stateless executor / coordinator | `Singleton` |
| Short-lived service | `Transient` |

---

## CommandContext

Снимок состояния Revit на момент вызова команды. Передаётся диспетчером в `handler.Execute`:

| Свойство | Тип | Описание |
|---------|-----|---------|
| `Document` | `Document` | Активный документ Revit |
| `UiDocument` | `UIDocument` | UI-обёртка документа |
| `ActiveView` | `View` | Текущий активный вид |
| `Selection` | `Selection` | Текущее выделение |

> Не используйте статический `Context.UiApplication` из Nice3point.Revit.Toolkit — используйте `CommandContext`.

---

## Логирование

- `ILogger<T>` через constructor injection
- Один файл лога: `~/Documents/RevitBIMFusion/RevitBIMFusion.log`
- Serilog: Debug sink + File sink, ежедневная ротация
- Структурированное: `_logger.LogInformation("Processing {Count} items", count)`

---

## Модули

### ExportModule
Экспорт документов в PDF, DWG, NWC.

```
ExportDispatchedCommand
  └─ ExportModuleHandler (ICommandHandler)
       └─ ExportCoordinator
            ├─ PdfExportProcessor  (IExportProcessor)
            ├─ DwgExportProcessor
            └─ NwcExportProcessor
```

Добавить новый формат = реализовать `IExportProcessor` и зарегистрировать в `ExportModule.RegisterServices`.

### WorkerBridge
Интеграция с внешним BIM Worker-оркестратором. Контракт: `TaskFile` / `ResultFile` JSON.  
Полная спецификация: [BimPluginContract.md](BimPluginContract.md)

```
WorkerDispatchedCommand
  └─ WorkerCommandHandler (ICommandHandler)
       ├─ TaskFileParser      (читает task.json из CLI-аргументов или OpenFileDialog)
       ├─ MockBimTaskExecutor (dev-mock; заменить на реальный в production)
       └─ ResultFileWriter    (атомарная запись result.json)
```

---

## Добавить новый модуль

1. Создать C# проект `YourModule`
2. Добавить `YourModule.cs` с методом `static RegisterServices(IServiceCollection)`
3. Добавить `<ProjectReference>` в `RevitBIMFusion.csproj`
4. Вызвать `YourModule.RegisterServices(services)` в `ServiceCollectionBuilder.Build()`
5. Создать диспетчер в `RevitBIMFusion/Commands/Dispatched/`
6. Добавить кнопку в `RibbonPanelBuilder`
