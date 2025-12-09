# Простая Logging Infrastructure

Минималистичная обертка над Microsoft.Extensions.Logging + NLog.

## 📦 Что в комплекте

| Файл | Зачем нужен |
|------|-------------|
| **LoggingExtensions.cs** | Настройка NLog через DI (один метод `AddNLogLogging()`) |
| **UsageExamples.cs** | 6 примеров использования |
| **LoggingTests.cs** | Unit-тесты для проверки |
| **YourNamespace.Logging.csproj** | Файл проекта с NuGet-зависимостями |

Всё. Больше ничего не нужно.

---

## 🚀 Быстрый старт

### 1. Установите NuGet пакеты

```bash
dotnet add package Microsoft.Extensions.Logging
dotnet add package Microsoft.Extensions.DependencyInjection
dotnet add package NLog
dotnet add package NLog.Extensions.Logging
```

### 2. Настройте DI

```csharp
var services = new ServiceCollection();

// Логи будут в {BaseDirectory}/Logs/{ИмяКласса}.log
services.AddNLogLogging();

// Или укажите свою директорию
services.AddNLogLogging(@"C:\MyLogs");

services.AddTransient<MyCommand>();
var provider = services.BuildServiceProvider();
```

### 3. Используйте

```csharp
public class MyCommand
{
    private readonly ILogger<MyCommand> _logger;

    public MyCommand(ILogger<MyCommand> logger)
    {
        _logger = logger;
    }

    public void Execute()
    {
        _logger.LogInformation("Started");
        
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();
        _logger.LogInformation("Start: Processing");
        
        // Ваш код
        
        stopwatch.Stop();
        _logger.LogInformation("End: Processing (Duration: {Duration}ms)", stopwatch.ElapsedMilliseconds);
        
        _logger.LogInformation("Completed");
    }
}
```

---

## 📝 Основные методы

### Логирование

```csharp
_logger.LogDebug("Debug info");
_logger.LogInformation("Normal message");
_logger.LogWarning("Warning");
_logger.LogError("Error");
_logger.LogCritical("Fatal error");
```

### С параметрами (structured logging)

```csharp
// ✅ Правильно
_logger.LogInformation("User {UserId} created {ElementId}", userId, elementId);

// ❌ Неправильно
_logger.LogInformation($"User {userId} created {elementId}");
```

### Замер времени

```csharp
var stopwatch = System.Diagnostics.Stopwatch.StartNew();
_logger.LogInformation("Start: Operation name");

// Ваш код

stopwatch.Stop();
_logger.LogInformation("End: Operation name (Duration: {Duration}ms)", stopwatch.ElapsedMilliseconds);
// Автоматически залогируется длительность
```

### Исключения

```csharp
try 
{
    // Ваш код
}
catch (Exception ex)
{
    _logger.LogError(ex, "Failed to process element {Id}", elementId);
}
```

---

## 🎯 Что было убрано

❌ IRevitContext - не нужен, передавайте данные через параметры логов  
❌ IFileSystemOperations - не нужен, NLog сам работает с файлами  
❌ ModuleLogger.Create<T>() - не нужен, используйте DI  
❌ Сложное кеширование - не нужно, Microsoft.Extensions.Logging сам кеширует  
❌ Revit-специфичные методы - не нужны, это обычный логгер  

---

## ⚙️ Кастомная конфигурация NLog

```csharp
services.AddNLogLogging(config =>
{
    // Файл
    var fileTarget = new FileTarget("file")
    {
        FileName = @"C:\Logs\app.log"
    };
    config.AddTarget(fileTarget);
    config.AddRule(NLog.LogLevel.Info, NLog.LogLevel.Fatal, fileTarget);

    // Консоль
    var consoleTarget = new ConsoleTarget("console");
    config.AddTarget(consoleTarget);
    config.AddRule(NLog.LogLevel.Debug, NLog.LogLevel.Fatal, consoleTarget);
});
```

---

## 🧪 Тестирование

```csharp
[Fact]
public void MyTest()
{
    // Mock logger
    var mockLogger = new Mock<ILogger<MyCommand>>();
    var command = new MyCommand(mockLogger.Object);
    
    // Test
    command.Execute();
    
    // Verify
    mockLogger.Verify(
        x => x.Log(
            LogLevel.Information,
            It.IsAny<EventId>(),
            It.Is<It.IsAnyType>((v, t) => v.ToString().Contains("Started")),
            null,
            It.IsAny<Func<It.IsAnyType, Exception, string>>()),
        Times.Once);
}
```

---

## 📖 Примеры

Смотрите `UsageExamples.cs` - там 6 примеров на все случаи.

---

## ❓ FAQ

**Q: Где будут логи?**  
A: По умолчанию в `{BaseDirectory}/Logs/{ИмяКласса}.log`

**Q: Как изменить формат логов?**  
A: Используйте кастомную конфигурацию (см. выше)

**Q: Как логировать в консоль?**  
A: Добавьте ConsoleTarget в конфигурацию

**Q: Как добавить логирование в БД?**  
A: Добавьте DatabaseTarget в конфигурацию NLog

---

**Версия:** 2.0 (минималистичная)  
**Совместимость:** .NET Framework 4.8 + .NET 8.0
