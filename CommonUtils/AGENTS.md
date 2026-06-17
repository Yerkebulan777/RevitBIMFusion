# CommonUtils — AI Agent Guide

Shared infrastructure: hosting and file utilities. Used by all modules.

> **Commands (`RevitCommand`, `ICommandHandler`, `CommandContext`, `CommandBehavior`) were moved to [`RevitUtils.Commands`](../RevitUtils/AGENTS.md#commands).**
> CommonUtils is now Revit-free and contains only infrastructure code.

## Hosting (`Hosting/`)

`ServiceProviderHost.cs` stores the root `IServiceProvider`.

```csharp
// Direct access when DI is unavailable:
var svc = ServiceProviderHost.GetRequiredService<MyService>();
```

Prefer constructor injection. Use `GetRequiredService` only when there is no DI context.

## File System (`FileSystem/`)

| Class | Purpose |
|-------|---------|
| `PathHelper` | Path normalization and cross-platform separators |
| `ExplorerService` | Opens a folder in Explorer |
| `FileUnlockHelper` | Unlocks files that are currently in use |

## Miscellaneous

| Class | Purpose |
|-------|---------|
| `ArgumentGuard` | Argument validation (`ThrowIfNull`, `ThrowIfEmpty`) |
| `StringHelper` | String utilities (`NormalizeLength`, `ReplaceInvalidChars`) |
