# Contributing

Руководство для разработчиков, работающих с RevitBIMFusion.

---

## Требования

- Visual Studio 2022 (или Rider)
- .NET Framework 4.7 / 4.8 SDK
- .NET 8.0 SDK
- Autodesk Revit 2023–2026 (для отладки)

---

## Сборка

```powershell
# Конкретная конфигурация
dotnet build -c "Debug R25"

# Все конфигурации
dotnet build

# Очистка
dotnet clean
```

| Конфигурация | Framework | Версия Revit |
|-------------|-----------|-------------|
| Debug/Release R19 | net47 | Revit 2019 |
| Debug/Release R23 | net48 | Revit 2023 |
| Debug/Release R24 | net48 | Revit 2024 |
| Debug/Release R25 | net8.0-windows | Revit 2025 |
| Debug/Release R26 | net8.0-windows | Revit 2026 |

---

## Добавление нового модуля

1. Создать проект (`YourModule/YourModule.csproj`) с SDK `Microsoft.NET.Sdk`
2. Добавить `YourModule/YourModuleModule.cs` со статическим методом:
   ```csharp
   public static class YourModuleModule
   {
       public static void RegisterServices(IServiceCollection services)
       {
           services.AddScoped<YourCommandHandler>();
           services.AddTransient<YourService>();
       }
   }
   ```
3. Зарегистрировать в `RevitBIMFusion/Infrastructure/Hosting/ServiceCollectionBuilder.cs`
4. Добавить `ProjectReference` в `RevitBIMFusion/RevitBIMFusion.csproj`
5. Создать `YourModule/ALGORITHM.md` с описанием алгоритма

### Добавление команды

```csharp
// RevitBIMFusion/Commands/Dispatched/
[CommandBehavior(TransactionMode.ReadOnly, RegenerationOption.Manual)]
public sealed class MyDispatchedCommand : DispatchedRevitCommand<MyHandler>;

// YourModule/Commands/
public sealed class MyHandler(ILogger<MyHandler> logger, MyService service) : ICommandHandler
{
    public Result Execute(CommandContext context, out string message)
    {
        // context.Document, context.UiDocument, context.ActiveView, context.Selection
        message = "Done";
        return Result.Succeeded;
    }
}
```

Зарегистрировать кнопку в `RibbonPanelBuilder.cs`.

---

## Критические правила

### Кроссплатформенность (.NET Framework 4.8 + .NET 8.0)

**Весь код должен компилироваться на обеих платформах.** Условную компиляцию использовать только при реальном различии API:

```csharp
#if NET5_0_OR_GREATER
    var version = Environment.OSVersion.Version;
#else
    var version = GetOSVersionFromRegistry();
#endif
```

После любых изменений проверять сборку:
```powershell
dotnet build -c "Debug R23"   # net48
dotnet build -c "Debug R25"   # net8.0-windows
```

### Revit API

- **NO async/await** в `Execute` методах — Revit UI thread
- Изменения документа — только внутри `Transaction`
- Режим транзакции задавать через `[CommandBehavior(TransactionMode, ...)]`

```csharp
using Transaction trans = new(context.Document, "Name");
trans.Start();
// ...modify document...
trans.Commit();
```

### DI и логирование

- Зависимости только через constructor injection
- `ILogger<T>` — обязательно для handler'ов
- Структурированные сообщения: `_logger.LogInformation("Processing {Count} items", count)`
- Lifetime: `AddScoped` для handler'ов, `AddSingleton` для stateless-сервисов

---

## Производительность

### Работа с элементами Revit

```csharp
// Prefer IEnumerable over List for large collections
var rooms = new FilteredElementCollector(doc)
    .OfClass(typeof(SpatialElement))
    .OfCategory(BuiltInCategory.OST_Rooms)
    .Cast<Room>()
    .Where(r => r.Area > 0);   // deferred — не материализуется без ToList/foreach
```

- Минимизировать число транзакций — батчить изменения
- Не создавать лишних временных объектов в циклах при больших коллекциях
- Кэшировать часто запрашиваемые данные Revit (геометрия, параметры) в рамках команды
- `Span<T>` / `Memory<T>` для временных вычислений над строками и массивами

### Профилирование

- dotTrace / dotMemory для production-профилирования
- Visual Studio Diagnostic Tools для быстрого анализа
- BenchmarkDotNet (уже в `Directory.Packages.props`) для микробенчмарков критических путей

---

## Стиль кода

- Nullable Reference Types включены глобально — не добавлять `#nullable enable` в файлы
- Implicit usings включены — не дублировать стандартные `using`
- Комментарии только для неочевидного WHY, не для WHAT
- Записи (`record`) для иммутабельных DTO
- `sealed` для классов, которые не планируется наследовать

---

## Pull Request

1. Ветка от `master`
2. Сборка проходит на `Debug R23` и `Debug R25`
3. Новый модуль — новый `ALGORITHM.md` в папке модуля
4. Обновить `CHANGELOG.md` в секции `[Unreleased]`
5. Для production-изменений WorkerBridge — проверить соответствие `BimPluginContract.md`
