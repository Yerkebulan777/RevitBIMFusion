# CommonUtils — AI Agent Guide

Общая инфраструктура: хостинг, файловые утилиты. Используется всеми модулями.

> **Команды (`RevitCommand`, `ICommandHandler`, `CommandContext`, `CommandBehavior`) перенесены в [`RevitUtils.Commands`](../RevitUtils/AGENTS.md#commands).**
> CommonUtils теперь Revit-free и содержит только инфраструктурный код.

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
| `ExplorerService` | Открыть папку в Explorer |
| `FileUnlockHelper` | Разблокировка занятых файлов |

## Прочее

| Класс | Назначение |
|-------|-----------|
| `ArgumentGuard` | Проверки аргументов (`ThrowIfNull`, `ThrowIfEmpty`) |
| `StringHelper` | Утилиты строк (`NormalizeLength`, `ReplaceInvalidChars`) |
