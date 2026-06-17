# Contributing

Руководство для разработчиков, работающих с RevitBIMFusion.

---

## Требования

- Visual Studio 2022 (или Rider)
- .NET Framework 4.7 / 4.8 SDK
- .NET 8.0 SDK
- Autodesk Revit 2019–2026 (для отладки; R19 — .NET Framework 4.7, R23/R24 — .NET Framework 4.8, R25/R26 — .NET 8.0-windows)

---

## Сборка

```powershell
# Конкретная конфигурация
dotnet build -c "Debug.R25"

# Все конфигурации
dotnet build

# Очистка
dotnet clean
```

| Конфигурация | Framework | Версия Revit | Статус проверки |
|-------------|-----------|-------------|----------------|
| Debug/Release R19 | net47 | Revit 2019 | ✅ Обязательно перед каждым PR |
| Debug/Release R23 | net48 | Revit 2023 | ✅ Обязательно перед каждым PR |
| Debug/Release R24 | net48 | Revit 2024 | 🟢 Опционально (R23-совместимый) |
| Debug/Release R25 | net8.0-windows | Revit 2025 | 🟢 Опционально (R26-совместимый) |
| Debug/Release R26 | net8.0-windows | Revit 2026 | ✅ Обязательно перед каждым PR |

> **R19 (net47)**, **R23 (net48)**, **R26 (net8.0-windows)** — три платформы, обязательные к проверке. R24 и R25 проверять опционально (они используют те же рантаймы). Для `dotnet build` используется форма с точкой (`Debug.R25`); форма с пробелом (`Debug R25`) — имя конфигурации Visual Studio/MSBuild.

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
public sealed class MyDispatchedCommand : RevitCommand<MyHandler>;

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

### ⚠️ КРИТИЧЕСКОЕ ТРЕБОВАНИЕ: Универсальный код

**ВЕСЬ код ДОЛЖЕН быть совместим сО всеми тремя платформами: .NET Framework 4.7 (R19), .NET Framework 4.8 (R23), .NET 8.0-windows (R26)**

#### Правила написания кода:
1. ✅ Пишите код, который компилируется на всех трёх платформах без условной компиляции (когда это возможно)
2. ✅ Используйте `#if NET5_0_OR_GREATER` или `#if !NET5_0_OR_GREATER` ТОЛЬКО когда API платформ реально различаются
3. ✅ **Обязательно проверяйте сборку на всех 3 ключевых конфигурациях:** `Debug.R19` (net47), `Debug.R23` (net48), `Debug.R26` (net8.0-windows)
4. ❌ НИКОГДА не используйте API эксклюзивные для .NET 8.0 без защиты условной компиляцией
5. ❌ НИКОГДА не предполагайте, что код будет работать только на одной версии платформы

**Пример универсального кода:**
```csharp
// Универсальная инициализация с условной компиляцией
private static readonly Version _osVersion =
#if NET5_0_OR_GREATER
    Environment.OSVersion.Version;  // Для .NET 5+
#else
    GetOSVersionFromRegistry();     // Fallback для .NET Framework 4.8
#endif

#if !NET5_0_OR_GREATER
// Метод только для .NET Framework 4.8
private static Version GetOSVersionFromRegistry()
{
    // Реализация через реестр
}
#endif
```

После любых изменений **обязательно** проверять сборку на **всех 3 ключевых платформах**:
```powershell
dotnet build -c "Debug.R19"   # .NET Framework 4.7 (Revit 2019)
dotnet build -c "Debug.R23"   # .NET Framework 4.8 (Revit 2023)
dotnet build -c "Debug.R26"   # .NET 8.0-windows (Revit 2026)
```
Эти три конфигурации покрывают все используемые .NET runtime. Пропуск любой из них — блокер для PR.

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

## Анализ стабильности: что и как может сломаться

> **Перед каждым релизом или крупным рефакторингом** пройдите по чек-листу ниже.
> Это не «найти все баги» — это найти **слабые места, которые упадут в production с потерей данных или зависанием Revit**.

### Чек-лист слабых мест

#### 1. UI-поток (Revit — однопоточное приложение)

- [ ] **`Thread.Sleep()` на UI-потоке?** Revit зависает, Windows показывает «Программа не отвечает». Запрещено. Пример: `DwgExportProcessor.ExportSheetsToDwg` — `Thread.Sleep(100)` на каждый лист.
- [ ] **Долгий цикл без прогресса?** >5 секунд в одном `Execute()` без `TaskDialog`/`ProgressBar` — Revit может аварийно завершиться.
- [ ] **`SpinWait.SpinOnce()` без цикла?** Бесполезный код, вводит в заблуждение.

#### 2. Память и производительность

- [ ] **`get_Geometry()` на каждом элементе?** Revit вычисляет полную геометрию при каждом вызове. На проекте 100k+ элементов — минуты и гигабайты RAM. Пример: `NwcExportProcessor.CanExport()`.
- [ ] **Коллекции без фильтрации?** `FilteredElementCollector` без `OfClass`/`OfCategory`/`WherePasses` — материализует все элементы документа.
- [ ] **Многократный проход по одной коллекции?** Два `.ToList()` на одной и той же коллекции — двойная работа.

#### 3. Данные пользователя (необратимое изменение документа)

- [ ] **`doc.Delete()` без backup/подтверждения?** Элементы удаляются навсегда, откатить нельзя. Пример: `NwcExportProcessor.PrepareDocumentForNwcExport` удаляет CAD-импорты.
- [ ] **Транзакция коммитится до основного действия?** Если экспорт упадёт после коммита — изменения уже в документе. Пример: создание `3DNavisView` до NWC-экспорта.
- [ ] **Молчаливое исключение листов/элементов?** Пример: `SheetModelHelper.IsValidSheet` — фильтр `sheetNumber is > 0 and < 500` без логирования.

#### 4. Обработка ошибок (что видит пользователь/Telegram)

- [ ] **Пустой `catch` без логирования?** Ошибка проглатывается, stack trace теряется. Пример: `NwcExportProcessor.Configure3DView` — `catch { _ = transaction.RollBack(); }`.
- [ ] **ResultFile не пишется при ошибке?** Telegram видит таймаут вместо внятного «Failed: ...». Пример: битый JSON, неожиданное исключение в `executor.Execute`.
- [ ] **`CanExport` молча возвращает `false`?** Оператор не знает, почему экспорт не запустился.

#### 5. Мёртвый код (ложное чувство безопасности)

- [ ] **Неиспользуемый параметр/флаг?** Создаёт иллюзию, что фича работает. Пример: `StopOnFirstError` в `ExportConfiguration`.
- [ ] **Неиспользуемый DI-сервис?** Регистрируется, но не резолвится никем.
- [ ] **Неиспользуемый NuGet-пакет?** Увеличивает размер сборки, может тянуть транзитивные зависимости.

### Как проверять

```powershell
# 1. Сборка — 0 errors на всех 3 платформах (обязательно!)
dotnet build -c "Debug.R19"   # .NET Framework 4.7 (Revit 2019)
dotnet build -c "Debug.R23"   # .NET Framework 4.8 (Revit 2023)
dotnet build -c "Debug.R26"   # .NET 8.0-windows (Revit 2026)

# 2. Опасные паттерны — поиск запрещённых API
grep -rn "get_Geometry\|Thread\.Sleep\|catch\s*\{" --include="*.cs"

# 3. Cross-TFM пути — File.Move с overwrite, UiApplication, #if-секции — проверить grep'ом на NET5_0_OR_GREATER
```

> ⚠️ RevitUtils — frozen zone. Не удаляйте существующие файлы даже если кажутся неиспользуемыми.

### Какие проблемы ловили раньше

| Проблема | Где была | Чем грозила | Статус |
|----------|----------|-------------|--------|
| `get_Geometry(new Options())` на каждом элементе | `NwcExportProcessor.CanExport()` | OOM на 100k+ проектах | 🔴 В M0 |
| `Thread.Sleep(100)` на UI-потоке | `DwgExportProcessor.ExportSheetsToDwg` | Фриз Revit на 10+ секунд | 🔴 В M0 |
| `doc.Delete(cadImportIds)` без backup | `NwcExportProcessor.PrepareDocumentForNwcExport` | Потеря CAD-импортов | 🔴 В M0 |
| Магический фильтр `sheetNumber < 500` | `SheetModelHelper.IsValidSheet` | Листы молча не экспортируются | 🔴 В M0 |
| `ToDictionary` без защиты от дубликатов | `ExportCoordinator` | Crash при дубле ExportType | 🔴 В M0 |
| `catch { }` без логирования | `SharedParamHelper` | Ошибки clean-up temp-файлов проглатываются | 🟡 M3.6 |
| `catch (Exception)` без логирования | `ScheduleHelper` | Ошибка удаления спецификации теряется | 🟡 M3.6 |
| `Debug.Fail` вместо `logger.LogError` | 5+ helper-классов | Silent failure в Release | 🔴 M3.6 |

### Чек-лист ревью по Error Handling (M3.6)

Эти правила **дополняют** общий чек-лист слабых мест выше. Каждый PR должен проверяться на:

1. **Никаких `Debug.Fail` / `Debug.WriteLine` в production-коде.** 
   - Исключение: только под `#if DEBUG` с явным комментарием WHY.
   - Вместо этого: `ILogger?` параметр со значением по умолчанию `null` (для static helpers).

2. **`catch` всегда логирует с контекстом или пробрасывает с логированием.**
   - ❌ `catch (Exception) { throw; }` — маскирует состояние транзакции.
   - ✅ `catch (Exception ex) { logger?.LogError(ex, "Context"); throw; }`
   - Пустой `catch { }` запрещён. Даже `/* best effort cleanup */` требует `catch (IOException ex) { logger?.LogDebug(ex, "..."); }`.

3. **`FilteredElementCollector` всегда через `using` или `Nice3point`-extension.**
   - `new FilteredElementCollector(...)` → `doc.CollectElements().OfClass<T>()` (Nice3point сам разруливает lifetime).
   - Если нужен двухпроходный коллектор с viewId: `doc.CollectElements(viewId).WhereElementIsNotElementType()`.

4. **Static helpers с потенциальными ошибками принимают `ILogger?`.**
   - Параметр по умолчанию `null` для обратной совместимости.
   - Вызывающий передаёт свой `ILogger<T>`.

5. **String concat в цикле запрещён.**
   - ❌ `output += line;` в foreach.
   - ✅ `StringBuilder` снаружи цикла: `StringBuilder sb = new(); foreach (...) { sb.AppendLine(line); }`.

6. **Wrapper-методы без собственной логики запрещены (YAGNI).**
   - ❌ `private static void OpenFolder(string path) => ExplorerService.OpenFolder(path);`
   - ✅ Вызывать `ExplorerService.OpenFolder(path)` напрямую.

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
2. Сборка проходит на **всех 3 ключевых конфигурациях**: `Debug.R19`, `Debug.R23`, `Debug.R26`
3. Новый модуль — новый `ALGORITHM.md` в папке модуля
4. Для production-изменений WorkerBridge — проверить соответствие `BimPluginContract.md` и JSON Schema
5. Если `CHANGELOG.md` будет добавлен в проект — обновлять секцию `[Unreleased]`

---

## Code Review Checklist

> Сводный чек-лист для ревью PR. Объединяет правила из разделов выше и актуальный backlog [ROADMAP.md](ROADMAP.md).
> Проходить **перед каждым merge**.

### 1. Сборка и CI

- [ ] **Сборка на 3 платформах:** `Debug.R19` (net47), `Debug.R23` (net48), `Debug.R26` (net8.0-windows) — 0 errors
- [ ] `dotnet format --verify-no-changes` проходит (если CI не проверил)
- [ ] Qodana baseline не увеличился (новые violations — только с `#pragma warning disable` + WHY)

### 2. SOLID и архитектура

- [ ] **Single Responsibility:** каждый класс/метод решает одну задачу. Метод > 80 строк — кандидат на разбитие.
- [ ] **Open/Closed:** новые форматы экспорта — через `IExportProcessor`, не модификацией `ExportCoordinator`.
- [ ] **Dependency Inversion:** зависимости через constructor injection (DI), не через `new` или статику.
- [ ] **Слои зависимостей:** модули (Tier 3) → `RevitUtils` (Tier 2) → `Nice3point` (Tier 1). Никаких прыжков Tier 3 → Tier 1 без комментария WHY.
- [ ] `WorkerBridge` и `CommonUtils` НЕ должны импортировать `RevitUtils` (нарушение слоёв зависимостей — Tier 0-модули не видят Tier 2).

### 3. DRY / KISS / YAGNI

- [ ] **DRY:** нет копипаста (2+ одинаковых фрагмента → вынести).
- [ ] **KISS:** решение минимально для текущей задачи. Нет «на будущее», «гибче», «универсальнее».
- [ ] **YAGNI:** нет мёртвого кода (параметры, методы, DI-регистрации, NuGet-пакеты без потребителей). Проверить `grep`'ом.
- [ ] **Конфликты правил:** KISS побеждает при < 2 копий, DRY при ≥ 2 копиях.

### 4. .NET Conventions и стиль

- [ ] **Nullable Reference Types:** не добавлять `#nullable enable` — включено глобально.
- [ ] **`ILogger<T>`** через DI для handler'ов. Структурированные лаконичные сообщения: `LogInformation("{Count} items", count)`, не `LogInformation($"{count} items")`.
- [ ] **Именование:** PascalCase для классов/методов/свойств, `_camelCase` для private полей, `I`-префикс для интерфейсов.
- [ ] **`sealed`** для классов без наследования.
- [ ] **`record`** для иммутабельных DTO.
- [ ] **Комментарии** — только WHY, не WHAT.

### 5. Обработка ошибок 

- [ ] **Запрещено множественное `try/catch` в одном методе** — нечитаемо. Метод должен содержать максимум один `try/catch`.
- [ ] **`try/catch` заменять на guard clauses** (проверки с `if/return`) где возможно:
     - Вместо `try { obj = GetX() ?? throw; } catch { ... }` → `var x = GetX(); if (x is null) { log; return; }`
     - `GetRequiredService<T>()` → `GetService<T>()` + `if (handler is null) { log; return; }`
     - `try { Capture(...) }` → `if (!TryCapture(..., out context, out error)) { log; return; }`
- [ ] **Единственный допустимый `try/catch`** — вызов внешнего/непредсказуемого кода (например, `handler.Execute()`).
- [ ] **Нет `Debug.Fail` / `Debug.WriteLine`** в production-коде (только под `#if DEBUG` с WHY).
- [ ] **`catch` всегда логирует** с контекстом: `LogError(ex, "...")`. Пустой `catch { }` запрещён.
- [ ] **Static helpers** с потенциальными ошибками принимают `ILogger? = null`.
- [ ] **String concat в цикле** — только через `StringBuilder`.
- [ ] **Wrapper-методы без логики** запрещены — вызывать напрямую.

### 6. Revit API безопасность

- [ ] **Нет `Thread.Sleep()`** на UI-потоке Revit.
- [ ] **Нет `get_Geometry(new Options())`** на каждом элементе (OOM на 100k+).
- [ ] **`FilteredElementCollector`** — с `OfClass`/`OfCategory`, не материализовать всю коллекцию.
- [ ] **Изменения документа** — только внутри `Transaction`.
- [ ] **`doc.Delete()`** — с backup или подтверждением.
- [ ] **Нет async/await** в `Execute` методах — Revit UI thread.

### 7. Nice3point.Revit.Extensions (Libraries правило)

- [ ] **Нет ручного `LookupParameter`** — использовать `element.FindParameter(name)`.
- [ ] **Нет ручного `doc.GetElement(id) as T`** — использовать `id.ToElement<T>(doc)`.
- [ ] **Нет ручного `new FilteredElementCollector(...)`** — использовать `doc.CollectElements().OfClass<T>()`.
- [ ] **Нет ручного `UnitUtils.Convert*`** — использовать `.ToMillimeters()` / `.ToFeet()`.
- [ ] **Нет ручного `new PushButtonData`** — использовать `panel.AddPushButton<T>()`.

### 8. Документация

- [ ] `ROADMAP.md` обновлён, если задача закрывает или меняет backlog.
- [ ] `CHANGELOG.md` обновлён, если файл появится в проекте и изменение user-facing.
- [ ] Для нового модуля: `AGENTS.md`, `ALGORITHM.md`.
- [ ] Для изменения контракта: `Docs/BimPluginContract.md`.
- [ ] Для изменения архитектуры: `Docs/Architecture.md`.
- [ ] Для изменения публичного API: соответствующий `AGENTS.md`.

---

## Best Practices: Simplify & Optimize

> **Главный принцип проекта: кодовая база должна быть максимально простой и производительной.**
> Каждая строка кода, каждый файл, каждая зависимость — это обязательство. Если что-то не приносит пользы прямо сейчас — удаляйте.
>
> **Перед каждым коммитом задайте себе вопросы:**
> 1. Можно ли удалить этот файл/класс/метод без потери функциональности?
> 2. Можно ли написать это проще (меньше строк, меньше абстракций)?
> 3. Не замедлит ли этот код работу плагина на больших проектах?
> 4. Нужна ли эта зависимость (NuGet-пакет, using, проект)?
>
> Если хотя бы на один ответ «да» — упростите перед коммитом.

### Три практических правила

#### 1. Удаляйте мёртвый код сразу

Не оставляйте «на потом» неиспользуемые классы, методы, параметры, DI-регистрации, NuGet-пакеты. Если grep не находит вызывающих — файл удаляется. Исключение: только если код — часть публичного контракта (`IBimTaskExecutor`, `ICommandHandler`).

#### 2. Предпочитайте явное неявному

- Явная DI-регистрация вместо auto-scanning (Scrutor удалён — всё явно в `XxxModule.RegisterServices`)
- Явные параметры вместо конфигов «на все случаи»
- Прямые вызовы вместо цепочек абстракций

#### 3. Производительность — это часть архитектуры

- `get_Geometry(new Options())` на каждом элементе документа — **запрещено** (пример: старый `NwcExportProcessor.CanExport`)
- `Thread.Sleep` на UI-потоке Revit — **запрещено** (пример: старый `DwgExportProcessor.ExportSheetsToDwg`)
- `Any()` на коллекции, где достаточно `.Count > 0` или проверки на null — **предупреждение**
- Рукотворные `FilteredElementCollector` в модулях — заменять на вызовы `RevitUtils.Helpers.*`

---

## DRY / KISS / YAGNI

> Механически enforced через `.editorconfig`, `Directory.Build.props`, Roslyn-анализаторы и Qodana. Подробности — в актуальном backlog [ROADMAP.md](ROADMAP.md).

### DRY — Don't Repeat Yourself

**Один источник истины. Дублирование — это технический долг, даже если «работает».**

✅ **Хорошо:**
```csharp
// Один раз регистрируем процессоры
services.AddTransient<IExportProcessor, PrinterPdfProcessor>();
services.AddTransient<IExportProcessor, DwgExportProcessor>();
services.AddTransient<IExportProcessor, NwcExportProcessor>();
```

❌ **Плохо:**
```csharp
// Копипаст в каждом месте, где нужна зависимость
var coordinator = new ExportCoordinator(
    new PrinterPdfProcessor(),
    new DwgExportProcessor(),
    new NwcExportProcessor());
```

**Признаки нарушения:**
- Один и тот же `if` / `switch` / валидация повторяется в 2+ местах
- Список констант / маппинг форматов живёт и в коде, и в конфиге
- Два метода в разных классах делают одно и то же

**Когда НЕ выносить:** абстракция ради одной будущей точки использования — это YAGNI (см. ниже). Правило: **2+ копии → выносим; 1 копия → оставляем**.

---

### KISS — Keep It Simple, Stupid

**Минимальное решение для текущей задачи. Никаких «на будущее», «гибче», «универсальнее».**

✅ **Хорошо:**
```csharp
public Result Execute(CommandContext context, out string message)
{
    if (!exportConfig.ExportPdf && !exportConfig.ExportDwg && !exportConfig.ExportNwc)
    {
        message = "Выберите хотя бы один формат";
        return Result.Cancelled;
    }
    // ... простой цикл
}
```

❌ **Плохо:**
```csharp
// Параметр, который всегда передаётся с дефолтным значением
// + CanExport есть в интерфейсе, но никем не вызывается
// + диалог с кнопками, но выбор форматов невозможен
ExportConfiguration config = new()
{
    ExportPdf = true, ExportDwg = true, ExportNwc = true, // ← hardcoded
    ContinueOnError = true                                 // ← всегда true, нигде не меняется
};
```

**Признаки нарушения:**
- Метод / класс длиннее ~80 строк — разбить
- Условные флаги, которые ни на что не влияют
- Цепочки абстракций, где проще напрямую
- Преждевременная параметризация «на все случаи жизни»

**Когда НЕ упрощать:** сложность диктуется внешней системой (Revit API: `Transaction`, `RegenerationOption`, `UIApplication.Idling`). Тут упрощение невозможно — добавляйте комментарий WHY.

---

### YAGNI — You Aren't Gonna Need It

**Не добавляйте фичи, интерфейсы, конфиги, абстракции, пока нет конкретного требования.**

✅ **Хорошо:**
```csharp
// Метод, который реально вызывается и решает конкретную задачу
public bool CanExport(UIDocument uidoc)
{
    return uidoc?.Document is { IsModifiable: true };
}
```

❌ **Плохо:**
```csharp
// Метод-«заглушка» в интерфейсе, который никто не вызывает
public interface IExportProcessor
{
    bool CanExport(UIDocument uidoc);   // ← ни один вызывающий не проверяет
    string GetExpectedOutputPath(UIDocument uidoc, ExportRequest req); // ← unused
    Task<ExportResult> ExecuteAsync(...);  // ← Revit API не async
    void OnExportProgress(double pct);   // ← без подписчиков
}
```

**Признаки нарушения:**
- Метод / свойство есть в публичном API, но нет вызывающих (проверяется `grep`)
- `virtual` метод, который никто не переопределяет
- Параметр / опция, которая всегда передаётся с дефолтным значением
- DI-регистрация, которую нельзя удалить, не сломав ничего

**Правило «трёх П»:** прежде чем добавить публичный член — найдите **3 конкретных места использования** (текущих или в спринте). Не нашли — не добавляйте.

---

### Конфликты между правилами

| Ситуация | Решение |
|---|---|
| DRY говорит «вынеси», KISS говорит «оставь» | KISS побеждает, пока копий < 2 |
| YAGNI говорит «не добавляй», DRY говорит «уже 2 копии» | DRY побеждает, выносим |
| Новое требование добавляет параметр | Добавляем параметр (не конфиг-файл, не стратегию) |
| «А может, пригодится в другом модуле» | Не учитывается. Когда понадобится — вынесем |

---

## Где правила механически проверяются

- **IDE (Rider / VS 2022):** подхватывает `.editorconfig` автоматически. Видите жёлтую лампочку — исправьте.
- **CI (после M5):** `dotnet build` падает на warning-as-error, если в PR нарушены правила severity `warning`+.
- **PR review:** чек-лист ревьюера начинается с `.editorconfig` violations, потом — содержание.

**Если правило мешает** в конкретном месте — подавите точечно через `#pragma warning disable CA1822 // ← reason` с обязательным комментарием WHY. Глобальные `#pragma` без причины запрещены.

---

## Libraries: предпочитайте проектные зависимости ручному коду

> **Правило:** если в уже подключённой зависимости есть метод/extension для вашего сценария — **используйте его**, а не пишите ручную обвязку. Это DRY (один источник истины для каждого API-паттерна) и KISS (библиотечный метод протестирован сообществом на всех поддерживаемых версиях Revit).
>
> **Самый частый случай в этом проекте — `Nice3point.Revit.Extensions`.** Он уже подключён (`Directory.Packages.props` → `Nice3point.Revit.Extensions`), проект от него зависит, но фактически использует **только** `Nice3point.Revit.Extensions.UI` для риббона (`RibbonPanelBuilder.cs`). Всё остальное — `ElementExtensions`, `ParameterExtensions`, `FilteredElementCollectorExtensions`, `ImperialExtensions` и т.д. — игнорируется. Это технический долг: `RevitUtils/Helpers/*.cs` содержит ручную обвязку, которую библиотека даёт из коробки.

### `Nice3point.Revit.Extensions` — Quick Reference

Полная справка: [wiki](https://github.com/Nice3point/RevitExtensions/wiki) · [исходники](https://github.com/Nice3point/RevitExtensions) (коммит `052612a4` — то, что собрано в `2026.1.1`; API для нашего использования одинаков на R25/R26).
**Версия:** `$(RevitVersion).*` из `Directory.Packages.props` → R25 = `2025.2.1`, R26 = `2026.1.1`. Кросс-TFM идентичны в нашем сценарии.

**Два namespace:**
- `Nice3point.Revit.Extensions` — DB / элементы / параметры
- `Nice3point.Revit.Extensions.UI` — риббон, контекстные меню, WPF-окна (мы уже используем)

### Когда что использовать

#### `ElementExtensions` / `ElementIdExtensions` / `ParameterExtensions`

| ❌ Hand-rolled (сейчас в коде) | ✅ Из библиотеки |
|---|---|
| `element.LookupParameter(name)` + проверка `null` + для `FamilyInstance` повтор на типе | `element.FindParameter(name)` — ищет на instance И на type, без `null`-проверки в вызывающем коде |
| `familyInstance.GetTypeId()` → `doc.GetElement(typeId) as FamilySymbol` → `.LookupParameter(name)` (см. `ParameterHelper.GetInstanceOrTypeParameter` в `RevitUtils/Helpers/ParameterHelper.cs:8-35`) | Заменяется одним `element.FindParameter(name)` |
| `doc.GetElement(id) as T` (или `(T)doc.GetElement(id)`) | `id.ToElement<T>(doc)` — generic, возвращает `null` без cast |
| `new ElementId((int)BuiltInParameter.X)` | `((BuiltInParameter)X).ToElementId()` |
| `category.Id.IntegerValue == (int)BuiltInCategory.OST_Walls` | `category.Id.IsCategory(BuiltInCategory.OST_Walls)` |
| `param.AsInteger() == 1` | `param.AsBool()` |
| `new Color((byte)r, (byte)g, (byte)b)` через bit-packing | `param.AsColor()` |
| `param.AsElementId().IntegerValue` → сравнение с константой | `param.AsElement()` / `param.AsElement<T>()` |
| `param.Set(true ? 1 : 0)` | `param.Set(bool)` |
| `param.Set(new Color(...))` через ARGB-packing | `param.Set(Color)` |

#### `FilteredElementCollectorExtensions` (R25+)

| ❌ Hand-rolled | ✅ Из библиотеки |
|---|---|
| `new FilteredElementCollector(doc).OfCategory(bic).OfClass(typeof(T)).Cast<T>()` | `doc.CollectElements().OfClass<T>().OfCategory(bic)` (chaining через `CollectElements()`) |
| `new FilteredElementCollector(doc, viewId).WhereElementIsNotElementType()` | `doc.CollectElements(viewId).WhereElementIsNotElementType()` |
| `new FilteredElementCollector(doc).OfCategory(bic).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(q => q.ViewFamily == ViewFamily.ThreeDimensional)` (см. `ViewHelper.Create3DView` в `RevitUtils/Helpers/ViewHelper.cs:19-21`) | `doc.CollectElements().OfClass<ViewFamilyType>().First(vft => vft.ViewFamily == ViewFamily.ThreeDimensional)` |
| `new FilteredElementCollector(doc).OfClass(typeof(Family))` для итерации | `doc.CollectElements().OfClass<Family>()` |
| Ручные `WherePasses(new XxxFilter(...))` | `OfCategories(...)`, `OnLevel(level)`, `InDesignOption(opt)`, `OwnedByView(view)`, `VisibleInView(view)`, `ExcludingCategory(bic)`, `FamilySymbols(family)`, `FamilyInstances(symbol)`, `Rooms()`, `Areas()` |

#### `ImperialExtensions` / `BoundingBoxXyzExtensions` / `SchemaExtensions`

| ❌ Hand-rolled | ✅ Из библиотеки |
|---|---|
| `UnitUtils.ConvertFromInternalUnits(value, UnitTypeId.Millimeters)` | `value.ToMillimeters()` |
| `UnitUtils.ConvertToInternalUnits(mm, UnitTypeId.Millimeters)` | `mm.ToFeet()` |
| AABB intersection / contains: ручные min/max loops | `box.Contains(point)`, `box.Overlaps(other)`, `box.ComputeCentroid()`, `box.ComputeVertices()` |
| `entity.Set(schemaGuid, fieldName, value)` (stringly-typed) | `entity.SaveEntity(schema, value, field)` |

#### `Nice3point.Revit.Extensions.UI` — риббон (мы уже используем частично)

`RibbonPanelBuilder.cs` уже применяет `CreatePanel()`, `AddPushButton<T>()`, `SetImage()`, `SetLargeImage()`, `SetToolTip()`. Эти вызовы — **образец**, по которому стоит рефакторить любое новое создание кнопок. Дополнительно доступны:

| Метод | Что даёт |
|---|---|
| `panel.AddPullDownButton(text)`, `AddSplitButton(text)`, `AddRadioButtonGroup()`, `AddComboBox()`, `AddTextBox()`, `AddStackPanel()` | Полный набор риббон-контролов без ручного `PushButtonData` |
| `button.AddShortcuts("RE", "NP")` / `button.TryAddShortcuts(...)` | Регистрация горячих клавиш |
| `panel.SetBackground("Red" \| "#FF0000" \| Colors.X)` | Цвет фона панели (через internal reflection — стандартный Revit API не даёт) |
| `button.SetLongDescription(html)` | HTML-описание в тултипе |
| `application.ConfigureContextMenu(action)` (R2025+) | Контекстные меню: `menu.AddMenuItem<TCommand>(name)`, `AddSeparator()`, `AddSubMenu(name, sub)` |
| `window.Show(IntPtr handle)` | WPF-окно с правильным owner (через `WindowInteropHelper` — избегаем утечки handle) |

### ❌ Чего в библиотеке НЕТ (не ищите)

- `ElementExtensions.GetParameterValue<T>(name)` / `TryGetParameterValue<T>(name)` — нет. Используйте `element.FindParameter(name)?.AsBool() / .AsString() / .AsDouble()`.
- `DocumentExtensions.AsTransaction(name, action)` — нет. Используйте `using var t = new Transaction(doc, name); t.Start(); ...; t.Commit();` (мы это и так делаем).
- `DocumentExtensions.IsExistsInModel(...)` — нет. Используйте `id.ToElement<T>(doc) is { }` (возвращает `null` для невалидных id).
- `UIDocumentExtensions` / `UIApplicationExtensions` (заглавная `I`) — нет. Класс называется `UiApplicationExtensions` (строчная `i`).
- `FamilySymbolExtensions`, `ViewExtensions` — нет. Семейства и виды — через `FilteredElementCollectorExtensions`.
- Статический хелпер `Nice3point.Revit.Extensions.Revit()` — нет. «Fluent» в wiki — это просто цепочка `id.ToElement<T>()` → `element.FindParameter(...)` → `.AsDouble()` → `.ToMillimeters().Round()`.

### Как это правило применяется в ревью

**Checklist ревьюера (дополнение к основному):**
1. Появился `LookupParameter` / `GetElement` / `new ElementId((int)...)` / `new FilteredElementCollector(...)` вручную? → спросить: «Есть ли это в `Nice3point.Revit.Extensions`? Покажи ссылку на wiki.»
2. Появился `UnitUtils.Convert*`? → заменить на `ToMillimeters()` / `ToFeet()`.
3. Появился ручной `PushButtonData` / `panel.AddItem`? → спросить, почему не `RibbonExtensions`.
4. Появился ручной bit-packing для `Color` / `bool`? → `AsColor()` / `AsBool()` / `Set(bool)` / `Set(Color)`.

**Исключение (KISS):** если библиотечный метод ведёт себя иначе, чем задокументировано, на конкретной версии Revit — оставить ручной код **с комментарием WHY** и ссылкой на issue/PR в `Nice3point/RevitExtensions`.

### Roadmap для правила

Сейчас в проекте ноль использований `FindParameter` / `ToElement` / `AsBool` / `CreatePanel`-стиля из этой библиотеки (только риббон). Это значит, что `RevitUtils/Helpers/{Parameter,Collector,View,Link,Geometry,Category}Helper.cs` — **готовый вход для рефакторинга по этому правилу**. Не делать всё в одном PR — по одному helper-файлу за PR, чтобы ревью оставалось обозримым.

---

## Слои зависимостей: `RevitUtils` ↔ `Nice3point.Revit.Extensions`

> **Правило двух уровней** — касается того, **где** писать код и **какие** зависимости использовать:
>
> 1. **Внутри `RevitUtils`** (Tier 1 → Tier 0): используй `Nice3point.Revit.Extensions`. Если обёртка нужна поверх — оборачивай, но не дублируй то, что библиотека уже даёт.
> 2. **В модулях** (`ExportModule`, `WorkerBridge`, хост `RevitBIMFusion`) — **Tier 2 → Tier 1**: используй `RevitUtils`. Никакого прямого `FilteredElementCollector`/`Transaction`/`UnitUtils`/`LookupParameter` в модулях, если соответствующий helper существует в `RevitUtils`.

### Зачем

`RevitUtils` — это **наша** общая библиотека, задуманная как раз для того, чтобы инкапсулировать Revit API. Если модули обходят её и пишут свои `FilteredElementCollector`/`Transaction` — `RevitUtils` протухает: хелперы не покрывают реальные сценарии, и у каждого модуля свой «полудубликат» (DRY нарушен). А `Nice3point.Revit.Extensions` внутри `RevitUtils` не используется — значит, мы платим за библиотеку и не используем её преимущества (KISS нарушен).

### Текущее состояние (аудит, до введения правила)

| Метрика | Значение | Где видно |
|---|---|---|
| Файлов в `RevitUtils` с `using Nice3point.Revit.Extensions` | **0 / 34** (0%) | `grep "using Nice3point" RevitUtils/` → пусто |
| `new FilteredElementCollector(...)` в `RevitUtils` руками | **38 раз в 13 файлах** | `ViewHelper` (10), `CollectorHelper` (5), `SolidHelper` (4), `VectorHelper` (3), `SystemsHelper` (3) — все кандидаты на `CollectElements().OfClass<T>()` |
| `using RevitUtils` в модулях (вне `RevitUtils/`) | Проверять актуальным `rg "using RevitUtils" ExportModule WorkerBridge RevitBIMFusion` | Число меняется по мере рефакторинга |
| `new FilteredElementCollector(...)` в `ExportModule` руками | Проверять актуальным `rg "new FilteredElementCollector" ExportModule` | Старый `PdfExportProcessor` удалён; текущие нарушения фиксировать по фактическому grep |
| `using RevitUtils` в хосте `RevitBIMFusion/` | **0 файлов** | `Application.cs`, `RibbonPanelBuilder.cs`, `ServiceCollectionBuilder.cs` — ни одного импорта |

### Слоистая диаграмма

```
┌──────────────────────────────────────────────────────────────┐
│ Tier 3: модули проекта (ExportModule, WorkerBridge, host)    │
│         ↓ ДОЛЖНЫ использовать ↓                              │
│ Tier 2: RevitUtils (этот проект, CommonUtils косвенно)       │
│         ↓ ДОЛЖЕН использовать ↓                              │
│ Tier 1: Nice3point.Revit.Extensions (NuGet)                   │
│         ↓ уже зависит от ↓                                   │
│ Tier 0: Autodesk.Revit.* (DLL, не код)                       │
└──────────────────────────────────────────────────────────────┘

Недопустимые «прыжки»:
  ✗ Tier 3 → Tier 1 (модуль тащит Nice3point напрямую)
  ✗ Tier 3 → Tier 0 (модуль использует Revit API напрямую)
  ✗ Tier 2 → Tier 0 (RevitUtils дублирует то, что есть в Nice3point)
```

### Конкретные нарушения и их исправления (из текущего кода)

#### В `ExportModule` (Tier 3) — нарушения

```csharp
// Исторический пример из удалённого PdfExportProcessor:
// ручной FilteredElementCollector в feature module.
// Текущий PDF-процессор должен идти через SheetLoader/ViewHelper.
```

```csharp
// ExportModule/Processors/NwcExportProcessor.cs:86, 119, 122, 134, 150, 168, 213
// — 7 ручных new FilteredElementCollector(...)
```

```csharp
// ExportModule/Processors/NwcExportProcessor.cs:100, 147, 179
using Transaction transaction = new(doc, "...");  // без логирования, без Rollback
```

**Должно быть:** вызов `RevitUtils.Helpers.*` (если уже есть — использовать, если нет — добавить helper в `RevitUtils`, а не дублировать в процессоре). Пример: проверка «есть ли хоть один лист» должна идти через `ViewHelper.HasSheets(doc)` или аналогичный helper.

#### В `RevitUtils` (Tier 2) — нарушения

```csharp
// RevitUtils/Helpers/ParameterHelper.cs:8-35 — GetInstanceOrTypeParameter
// 28 строк ручной работы, которую делает element.FindParameter(name)
public static Parameter? GetInstanceOrTypeParameter(Element element, string parameterName)
{
    Parameter? parameter = element.LookupParameter(parameterName);
    if (parameter is null)
    {
        if (element is FamilyInstance familyInstance)
        {
            ElementId typeId = familyInstance.GetTypeId();
            if (typeId != ElementId.InvalidElementId)
            {
                Element? elementType = familyInstance.Document.GetElement(typeId);
                if (elementType is ElementType familyType)
                    return familyType.LookupParameter(parameterName);
            }
        }
        ...
    }
    return parameter;
}
```

**Должно быть:** одна строка `element.FindParameter(parameterName)` (см. Quick Reference выше). Хелпер `GetInstanceOrTypeParameter` — кандидат на удаление или превращение в тонкую обёртку над `FindParameter` с дополнительной логикой (если такая есть).

```csharp
// RevitUtils/Helpers/ViewHelper.cs:19-21 (и далее) — 10 ручных new FilteredElementCollector
ViewFamilyType viewFamly = new FilteredElementCollector(doc)
    .OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
    .First(q => q.ViewFamily == ViewFamily.ThreeDimensional);
```

**Должно быть:** `doc.CollectElements().OfClass<ViewFamilyType>().First(vft => vft.ViewFamily == ViewFamily.ThreeDimensional)`.

#### В хосте `RevitBIMFusion/` (Tier 3) — нарушения

`Application.cs`, `RibbonPanelBuilder.cs`, `ServiceCollectionBuilder.cs` — ни одного `using RevitUtils`. Если в будущем потребуется работа с документом/видами из host-кода (например, в `ServiceCollectionBuilder.Build` — `provider.GetService<ILoggerFactory>().CreateLogger(...)` — это нормально, **это не Revit API**), то весь Revit-touching код должен идти через `RevitUtils`.

### Где `WorkerBridge` остаётся Tier 0-only

`WorkerBridge` **корректно** не зависит от `RevitUtils` — это работа с JSON-файлами (TaskFile/ResultFile), а не с Revit. Зависимость `WorkerBridge → RevitUtils` не нужна, и вводить её — **YAGNI**. Правило выше это явно допускает: Tier 3-модуль использует Tier 2 **только если** модулю нужен Revit API.

### Где `CommonUtils` остаётся Tier 0-only

`CommonUtils` — это утилиты вне Revit (хостинг, JSON, guards, file system, строки). Он **не должен** зависеть от `RevitUtils` или `Nice3point.Revit.Extensions`. Зависимость `CommonUtils → RevitUtils` — **архитектурная ошибка** (нарушает направление зависимостей, ведёт к циклам в перспективе).

### Как это правило применяется в ревью

**Checklist ревьюера (дополнение):**

1. **В модуле (Tier 3):** появился `using Autodesk.Revit.DB` (и `using RevitUtils` отсутствует) — спросить: «Почему helper не вынесен в `RevitUtils`?» Если helper нужен один раз — оставить в модуле, но с комментарием WHY. Если 2+ модуля — вынести.
2. **В `RevitUtils` (Tier 2):** появился `new FilteredElementCollector` / `new ElementId((int)...)` / `UnitUtils.*` / `LookupParameter` — спросить: «Это есть в `Nice3point.Revit.Extensions`? Покажи ссылку на wiki.»
3. **В `WorkerBridge` / `CommonUtils`:** появился `using RevitUtils` или `using Nice3point.Revit.Extensions` — это **красный флаг архитектуры**. Остановить PR, выяснить, нет ли цикла.
4. **В `RevitUtils`:** появился `using Autodesk.Revit.UI` (UI-часть Revit API) — допустимо только для UI-хелперов. Чистая DB-логика не должна тянуть UI.
5. **`RevitUtils` → `RevitBIMFusion` или обратно?** — **запрещено** в обе стороны. `RevitUtils` не знает про host.

### Roadmap для правила

**Tier 3 → Tier 2 (модули → RevitUtils):**
- `ExportModule/Processors/*.cs` — 9 ручных `FilteredElementCollector` → `CollectorHelper.*` (добавить недостающие методы в `CollectorHelper` если их нет).
- Хост `RevitBIMFusion/` — пока не нужен Revit API напрямую, но **когда** понадобится — обязательно через `RevitUtils`.

**Tier 2 → Tier 1 (RevitUtils → Nice3point):**
- `RevitUtils/Helpers/ParameterHelper.cs` — `GetInstanceOrTypeParameter` → `FindParameter` (1 строка вместо 28).
- `RevitUtils/Helpers/CollectorHelper.cs` — 5 ручных `new FilteredElementCollector` → `doc.CollectElements().OfClass<T>()`.
- `RevitUtils/Helpers/ViewHelper.cs` — 10 ручных `new FilteredElementCollector` → `CollectElements()`.
- `RevitUtils/Helpers/UnitManager.cs` — `UnitUtils.*` → `ImperialExtensions.ToMillimeters()` / `.ToFeet()`.
- `RevitUtils/Helpers/GeometryHelper.cs` / `SolidHelper.cs` / `VectorHelper.cs` — `BoundingBoxXYZ.*` / `XYZ.*` → `BoundingBoxXyzExtensions` / `ImperialExtensions` / `SchemaExtensions` где применимо.

**Не делать** всё в одном PR — по одному файлу/правилу за PR. Минимум:
- PR1: `ParameterHelper.GetInstanceOrTypeParameter` → `FindParameter`
- PR2: `CollectorHelper` → `CollectElements`
- PR3: `ViewHelper` (часть 1 — `Create3DView`)
- PR4: `ViewHelper` (часть 2 — остальное)
- PR5: `UnitManager` → `ImperialExtensions`
- PR6+: оставшиеся ручные `FilteredElementCollector` в `ExportModule` → `RevitUtils.Helpers.*`
