# CommonUtils — AI Agent Guide

Общая инфраструктура: команды, хостинг, файловые утилиты. Используется всеми модулями.

## Команды (`Commands/`)

| Файл | Тип | Назначение |
|------|-----|-----------|
| `ICommandHandler.cs` | Interface | `Execute(CommandContext, out string message) → Result` |
| `DispatchedRevitCommand.cs` | Generic class | Revit `IExternalCommand` обёртка; создаёт DI scope, резолвит `THandler`, ловит исключения |
| `CommandContext.cs` | Record/class | Иммутабельный снапшот: `Document`, `UiDocument`, `ActiveView`, `Selection` |
| `CommandBehaviorAttribute.cs` | Attribute | Задаёт `TransactionMode` + `RegenerationOption`. Заменяет `[Transaction]` + `[Regeneration]`. |
| `CopyResultToClipboardAttribute.cs` | Attribute | Помечает диспетчер для автокопирования `message` в clipboard после `Execute`. |

### Паттерн использования

```csharp
[CommandBehavior(TransactionMode.Manual, RegenerationOption.Manual)]
[CopyResultToClipboard]
public sealed class MyDispatchedCommand : DispatchedRevitCommand<MyHandler>;

public sealed class MyHandler(ILogger<MyHandler> logger) : ICommandHandler
{
    public Result Execute(CommandContext context, out string message)
    {
        // context.Document, context.UiDocument, context.ActiveView, context.Selection
        message = "Done";
        return Result.Succeeded;
    }
}
```

## Хостинг (`Hosting/`)

`ServiceProviderHost.cs` — хранит корневой `IServiceProvider`.

```csharp
// Прямой доступ (когда DI недоступен):
var svc = ServiceProviderHost.GetRequiredService<MyService>();
```

Предпочитать constructor injection; `GetRequiredService` — только при отсутствии DI-контекста.

## Файловая система (`FileSystem/`)

| Класс | Назначение |
|-------|-----------|
| `PathHelper` | Нормализация путей, cross-platform разделители |
| `ExplorerWindowService` | Открыть папку в Explorer |
| `FileUnlockHelper` | Разблокировка занятых файлов |

## Прочее

| Класс | Назначение |
|-------|-----------|
| `ArgumentGuard` | Проверки аргументов (`ThrowIfNull`, `ThrowIfEmpty`) |
| `StringHelper` | Утилиты строк |
| `StingSimilarityHelper` | Fuzzy-сравнение строк |
| `ProcessTasks` | Запуск внешних процессов |
| `RegistryHelper` | Чтение реестра Windows (используется для OS version на net48) |
| `PrinterApiWrapper/Utility` | Работа с принтерами через Windows API |
| `ExplorerFolderManager` | Управление окнами Explorer |
| `GlobalConfig` | Глобальные пути и настройки add-in |
