# ResaveGuard - Структура проекта

## Общее описание

ResaveGuard - это библиотека для работы со связями Revit файлов, предоставляющая оптимизированное управление загрузкой и выгрузкой связанных файлов.

## Структура папок

```
ResaveGuard/
??? Commands/               # Внешние команды для Revit
?   ??? OptimizedLinkCommand.cs    # Примеры внешних команд
??? Config/                 # Конфигурация
?   ??? SearchConfiguration.cs     # Настройки поиска связей
??? Documentation/          # Документация и примеры
?   ??? MigrationGuide.cs   # Руководство миграции
??? Helpers/                # Вспомогательные классы
?   ??? PathHelper.cs       # Работа с путями
?   ??? FileSystemHelper.cs # Операции с файловой системой
?   ??? StringSimilarityHelper.cs  # Алгоритмы сравнения строк
?   ??? OptimizedRevitFileHelper.cs # Операции с Revit файлами
??? Interfaces/             # Контракты для расширяемости
?   ??? IFileFinder.cs      # Интерфейс поиска файлов
?   ??? ILinkProcessor.cs   # Интерфейс обработки связей
?   ??? IRevitFileSaver.cs  # Интерфейс сохранения файлов
??? Models/                 # Модели данных
?   ??? LinkInfo.cs         # Информация о связи
??? Services/               # Основные сервисы
?   ??? FileFinder.cs       # Сервис поиска файлов
?   ??? LinkProcessor.cs    # Сервис обработки связей
?   ??? RevitFileSaver.cs   # Сервис сохранения файлов
?   ??? OptimizedRevitFileLinkManager.cs # Главный менеджер связей
??? GlobalNamespaces.cs     # Экспорт публичного API
```

## Ключевые компоненты

### Services (Основные сервисы)

#### OptimizedRevitFileLinkManager
- Главный менеджер для работы со связями Revit файлов
- Основной метод: `ProcessLinksAndSave(string revitFilePath)`
- Поддерживает логирование через callback `Action<string>`
- Функциональность:
  - Поиск незагруженных связей в иерархии проекта
  - Кэширование результатов поиска для производительности
  - Автоматическое определение и выгрузка дубликатов
  - Загрузка найденных связей
  - Пересохранение документа как центрального файла

#### FileFinder
- Специализированный сервис для поиска файлов
- Реализует интерфейс `IFileFinder`
- Использует строки подключения из `SearchConfiguration`

#### LinkProcessor
- Сервис обработки связей Revit
- Реализует интерфейс `ILinkProcessor`
- Обработка загруженных и незагруженных связей

#### RevitFileSaver
- Сервис сохранения Revit документов
- Реализует интерфейс `IRevitFileSaver`
- Управление многопользовательским редактированием (worksetting)

### Helpers (Вспомогательные классы)

#### StringSimilarityHelper
- Вычисление сходства строк с использованием алгоритма Ратклиффа-Оберхелпа
- Методы:
  - `CalculateSimilarity()` - коэффициент схожести [0.0, 1.0]
  - `CalculateDistance()` - инверсия схожести
  - `IsSimilarAboveThreshold()` - проверка порога

#### OptimizedRevitFileHelper
- Статические методы для работы с файлами Revit
- Методы:
  - `FindLinkedFilePath()` - нечеткий поиск файлов по имени
  - `ReSaveRevitFile()` - пересохранение документа как центрального

#### PathHelper
- Утилиты для работы с путями файлов
- Санитизация, нормализация путей

#### FileSystemHelper
- Операции с файловой системой
- Проверки прав доступа, блокировок файлов

### Models (Модели данных)

#### LinkInfo
- Информация о связи Revit
- Поля: ElementId, Name, FoundPath, IsLoaded
- Используется для отслеживания состояния связей

### Interfaces (Контракты)

#### IFileFinder
- Контракт для сервисов поиска файлов

#### ILinkProcessor
- Контракт для обработки связей

#### IRevitFileSaver
- Контракт для сохранения файлов

### Config (Конфигурация)

#### SearchConfiguration
- Параметры поиска связей
- Пороги схожести
- Директории для поиска

### Documentation (Документация)

#### MigrationGuide.cs
- Практические примеры использования
- Две версии:
  - `MinimalMigrationExample` - базовый пример
  - `AdvancedMigrationExample` - продвинутый с логированием

### Commands (Внешние команды)

#### OptimizedLinkCommand
- Базовая внешняя команда для Revit
- Использует `OptimizedRevitFileLinkManager`

#### OptimizedLinkCommandWithLog
- Расширенная команда с детальным логированием

## Паттерны проектирования

### Dependency Injection
Все основные сервисы принимают зависимости через конструктор.

### Strategy Pattern
Интерфейсы (IFileFinder, ILinkProcessor, IRevitFileSaver) позволяют подменять реализации.

### Callback Pattern
Логирование реализовано через `Action<string>` для гибкости.

### Caching
OptimizedRevitFileLinkManager кэширует результаты поиска для оптимизации производительности.

## Примеры использования

### Базовое использование

```csharp
Document doc = commandData.Application.ActiveUIDocument.Document;
var manager = new OptimizedRevitFileLinkManager(doc);
string result = manager.ProcessLinksAndSave(doc.PathName);
```

### С логированием

```csharp
string log = "";
void LogCallback(string msg) => log += msg + "\n";

var manager = new OptimizedRevitFileLinkManager(doc, LogCallback);
string result = manager.ProcessLinksAndSave(doc.PathName);
TaskDialog.Show("Log", log);
```

## Внешние зависимости

- **Revit API** - основная зависимость для работы с файлами Revit
- **F23.StringSimilarity** - NuGet пакет для алгоритмов сравнения строк
- **.NET 4.8 / .NET 8.0** - поддерживаемые версии в зависимости от версии Revit

## Расширяемость

Для добавления новой функциональности:

1. Реализуйте соответствующий интерфейс из `Interfaces/`
2. Поместите реализацию в `Services/`
3. Обновите конструктор потребляющего класса
4. Добавьте примеры в `Documentation/`

## Версионирование

Проект поддерживает множество версий Revit:
- R23 (.NET Framework 4.8)
- R24 (.NET Framework 4.8)
- R25 (.NET 8.0)
- R26 (.NET 8.0)

Конфигурация задана в `ResaveGuard.csproj`.
