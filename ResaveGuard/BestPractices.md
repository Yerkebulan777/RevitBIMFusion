# ResaveGuard - Best Practices & Design Guidelines

## Архитектурные принципы

### 1. Разделение ответственности (Single Responsibility Principle)

Каждый класс отвечает за одну задачу:

```
LinkProcessor          ? Обработка связей
FileFinder            ? Поиск файлов
StringSimilarityHelper ? Сравнение строк
OptimizedRevitFileHelper ? Операции с файлами Revit
PathHelper            ? Работа с путями
FileSystemHelper      ? Файловая система
```

### 2. Зависимость от абстракций

Используйте интерфейсы для основных сервисов:
- `IFileFinder` для поиска
- `ILinkProcessor` для обработки
- `IRevitFileSaver` для сохранения

### 3. Composition over Inheritance

Вместо наследования используйте композицию:
```csharp
public class OptimizedRevitFileLinkManager
{
    private readonly IFileFinder _fileFinder;
    private readonly ILinkProcessor _linkProcessor;
    private readonly IRevitFileSaver _fileSaver;
}
```

## Рекомендации по разработке

### Добавление новой функциональности

1. **Создайте интерфейс в `Interfaces/`**
   ```csharp
   public interface INewFeature
   {
       void DoSomething();
   }
   ```

2. **Реализуйте в соответствующей папке**
   - Services ? основная логика
   - Helpers ? вспомогательные утилиты
   - Models ? классы данных

3. **Добавьте примеры в `Documentation/`**

4. **Обновите `GlobalNamespaces.cs`**

### Работа с логированием

Используйте callback pattern для гибкости:

```csharp
public MyService(Action<string> outputCallback = null)
{
    _outputCallback = outputCallback ?? (_ => { });
}

private void Log(string message)
{
    _outputCallback(message);
    System.Diagnostics.Debug.WriteLine(message);
}
```

### Обработка ошибок

Всегда оборачивайте критичные операции в try-catch:

```csharp
try
{
    // Критичная операция
}
catch (IOException ex)
{
    Log($"Error: {ex.Message}");
    return false;
}
```

### Валидация входных данных

```csharp
public void ProcessFile(string filePath)
{
    if (string.IsNullOrEmpty(filePath))
        throw new ArgumentNullException(nameof(filePath));
    
    if (!File.Exists(filePath))
        throw new FileNotFoundException($"File not found: {filePath}");
}
```

## Performance Optimization

### Кэширование

OptimizedRevitFileLinkManager использует кэш для результатов поиска:

```csharp
Dictionary<string, string> searchCache = new();
if (searchCache.ContainsKey(linkName))
{
    linkPath = searchCache[linkName]; // Hit
}
else
{
    linkPath = FindLinkedFilePath(...);
    searchCache[linkName] = linkPath; // Store
}
```

### Ранний выход

Прерывайте обработку при отличных результатах:

```csharp
if (matchValue > EARLY_EXIT_THRESHOLD) // 0.95
{
    return bestMatch; // Excellent match found
}
```

### Ограничение длины строк

```csharp
if (searchSuffix.Length > MAX_STRING_LENGTH) // 500
{
    searchSuffix = searchSuffix.Substring(0, MAX_STRING_LENGTH);
}
```

## Naming Conventions

### Классы
- PascalCase: `OptimizedRevitFileLinkManager`
- Содержательные имена: показывают назначение

### Методы
- PascalCase: `ProcessLinksAndSave`
- Глаголы в начале: `Find`, `Process`, `Save`

### Переменные
- camelCase: `_outputCallback`, `linkPath`
- Private поля префикс `_`

### Constants
- UPPER_SNAKE_CASE: `MAX_STRING_LENGTH`
- Группируйте по логике

## Code Style

### Документация

```csharp
/// <summary>
/// Кратко описывает назначение
/// </summary>
/// <param name="param1">Описание параметра</param>
/// <returns>Описание возвращаемого значения</returns>
public string MethodName(string param1)
{
}
```

### Комментарии

Используйте для объяснения «почему», не «что»:

```csharp
// ? Плохо - очевидно из кода
int count = files.Length; // count files

// ? Хорошо - объясняет логику
// Ограничиваем количество файлов для производительности
if (filesChecked > MAX_FILES_TO_CHECK)
    break;
```

### Форматирование

```csharp
// Логические блоки отделены пустыми строками
string directory = Path.GetDirectoryName(revitFilePath);
if (string.IsNullOrEmpty(directory))
    return "Invalid file path";

// Новый логический блок
string projectPath = GetProjectPath(directory);
```

## Testing Strategy

### Модульное тестирование

```csharp
[TestClass]
public class StringSimilarityHelperTests
{
    [TestMethod]
    public void CalculateSimilarity_IdenticalStrings_ReturnsOne()
    {
        var result = StringSimilarityHelper.CalculateSimilarity("test", "test");
        Assert.AreEqual(1.0, result);
    }
}
```

### Интеграционное тестирование

Тестируйте через внешние команды в среде Revit.

## Migration & Backward Compatibility

### При изменении публичного API

1. Сохраняйте старые методы как Obsolete
   ```csharp
   [Obsolete("Use ProcessLinksAndSave instead", false)]
   public string OldMethodName() { }
   ```

2. Обновляйте документацию
3. Укажите путь миграции в `Documentation/`

## Configuration Management

Поместите конфигурируемые значения в `Config/SearchConfiguration.cs`:

```csharp
public class SearchConfiguration
{
    public double SimilarityThreshold { get; set; } = 0.7;
    public int MaxStringLength { get; set; } = 500;
    public string SearchPattern { get; set; } = "*.rvt";
}
```

## Dependencies

### NuGet Packages

Перед добавлением нового пакета:
1. Проверьте, нет ли аналога в стандартной библиотеке
2. Убедитесь в совместимости со всеми целевыми платформами
3. Задокументируйте причину использования
4. Обновите этот файл

### Текущие зависимости

- `Revit_All_Main_Versions_API_x64` - основная API Revit
- `F23.StringSimilarity` - алгоритмы сравнения строк

## Version Support

Проект поддерживает:
- Revit 2023-2026
- .NET Framework 4.8 (R23, R24)
- .NET 8.0 (R25, R26)

При добавлении новой функциональности учитывайте совместимость со всеми версиями.

## Documentation Standards

1. README.md - общее описание
2. STRUCTURE_IMPROVED.md - архитектура
3. BestPractices.md - этот файл
4. GlobalNamespaces.cs - экспорт API
5. Inline XML comments - для каждого публичного члена

## Continuous Improvement

1. Регулярно проверяйте производительность
2. Используйте профилирование для критичных путей
3. Обновляйте зависимости
4. Собирайте обратную связь от пользователей
