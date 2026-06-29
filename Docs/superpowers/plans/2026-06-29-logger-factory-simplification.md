# LoggerFactory Simplification Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Оставить один стабильный способ получения логгера и создавать один типизированный логгер на тип.

**Architecture:** `LoggerFactory` владеет одним неизменным `LogProvider`. Вложенный generic-тип хранит один `ILogger<T>`; строковая перегрузка и явная настройка удаляются. Все записи по-прежнему направляются в единственный файловый `BimLogger`.

**Tech Stack:** C#, Microsoft.Extensions.Logging.Abstractions, xUnit, .NET 8 test host, net47/net48/net8 production targets.

---

### Task 1: Зафиксировать повторное использование логгера

**Files:**
- Create: `CommonUtils.Tests/CommonUtils.Tests.csproj`
- Create: `CommonUtils.Tests/Logging/LoggerFactoryTests.cs`

- [x] **Step 1: Создать минимальный test-проект**

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <IsPackable>false</IsPackable>
    <IsTestProject>true</IsTestProject>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Microsoft.NET.Test.Sdk" />
    <PackageReference Include="xunit" />
    <PackageReference Include="xunit.runner.visualstudio" />
    <ProjectReference Include="..\CommonUtils\CommonUtils.csproj" />
  </ItemGroup>
</Project>
```

- [x] **Step 2: Написать падающий тест**

```csharp
using CommonUtils.Logging;
using Xunit;

namespace CommonUtils.Tests.Logging;

public sealed class LoggerFactoryTests
{
    [Fact]
    public void CreateLogger_ReusesLoggerForType()
    {
        Assert.Same(
            LoggerFactory.CreateLogger<LoggerFactoryTests>(),
            LoggerFactory.CreateLogger<LoggerFactoryTests>());
    }
}
```

- [x] **Step 3: Подтвердить ожидаемое падение**

Run: `dotnet test CommonUtils.Tests/CommonUtils.Tests.csproj -c Debug.R26`

Expected: FAIL, потому что текущий `CreateLogger<T>()` создаёт новый `LoggerAdapter<T>`.

### Task 2: Оставить единственный путь LoggerFactory

**Files:**
- Modify: `CommonUtils/Logging/LoggerFactory.cs`
- Modify: `RevitBIMFusion/Infrastructure/AppServices.cs`
- Modify: `ExportModule/Infrastructure/PrintSettingsManager.cs`
- Modify: `ExportModule/Infrastructure/VirtualPrinterQueue.cs`
- Modify: `ExportModule/Infrastructure/Printers/VirtualPrinterBase.cs`

- [x] **Step 1: Сделать provider неизменным и кэшировать logger на тип**

```csharp
private static readonly LogProvider Provider =
    new(BimLogManager.ResolveLogger, writeToDebug: false);

public static ILogger<T> CreateLogger<T>() where T : class => Logger<T>.Instance;

private static class Logger<T> where T : class
{
    internal static readonly ILogger<T> Instance =
        new LoggerAdapter<T>(Provider.CreateLogger(typeof(T).FullName ?? typeof(T).Name));
}
```

Удалить `_provider`, `Initialize`, строковый `CreateLogger`, `GetOrCreateInner`
и лишнюю null-проверку внутри `LoggerAdapter`.

- [x] **Step 2: Перевести строковые категории**

Использовать `CreateLogger<PrintSettingsManager>()`,
`CreateLogger<VirtualPrinterQueue>()` и
`CreateLogger<VirtualPrinterBase>()`. В обработчике необработанных исключений
использовать существующий `BimLogManager.GetLogger(nameof(AppServices))`;
вызов `LoggerFactory.Initialize(...)` удалить.

- [x] **Step 3: Подтвердить прохождение теста**

Run: `dotnet test CommonUtils.Tests/CommonUtils.Tests.csproj -c Debug.R26`

Expected: PASS, 1 test.

### Task 3: Обновить контракт и проверить все платформы

**Files:**
- Modify: `CommonUtils/AGENTS.md`
- Modify: `Docs/superpowers/specs/2026-06-29-logger-factory-simplification-design.md`
- Create: `CommonUtils.Tests/packages.lock.json`

- [x] **Step 1: Обновить описание LoggerFactory**

Зафиксировать один `CreateLogger<T>()`, один provider и один logger на тип;
удалить устаревшие ссылки на `AppLoggerFactory` и строковый API.

- [x] **Step 2: Проверить область изменения**

Run: `detect_changes({scope: "all"})`

Expected: только logging initialization, logger call sites и новый тест.

- [x] **Step 3: Собрать обязательные конфигурации**

Run:

```powershell
dotnet build -c "Debug.R19"
dotnet build -c "Debug.R23"
dotnet build -c "Debug.R26"
```

Expected: каждая команда завершается с exit code 0.
