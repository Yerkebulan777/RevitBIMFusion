# RevitUtils — AI Agent Guide

Хелперы Revit API. Все классы stateless — используются напрямую (static methods или через DI как singleton/transient).

> **Это Tier 2 в архитектуре проекта** (см. [CONTRIBUTING.md → Слои зависимостей](../../CONTRIBUTING.md#слои-зависимостей-revitutils--nice3pointrevitextensions)).
> - **Внутри `RevitUtils`:** используй `Nice3point.Revit.Extensions` (Tier 1). `ParameterHelper.GetInstanceOrTypeParameter` (28 строк) — это `element.FindParameter(name)` (1 строка). `ViewHelper` (10 ручных `FilteredElementCollector`) — это `doc.CollectElements().OfClass<T>()`. `UnitManager` (UnitUtils) — это `value.ToMillimeters()` / `.ToFeet()`. Quick Reference — [CONTRIBUTING.md → Libraries](../../CONTRIBUTING.md#libraries-предпочитайте-проектные-зависимости-ручному-коду).
> - **Снаружи (модули):** они должны звать нас, а не дублировать. Если в `ExportModule`/`RevitBIMFusion` нужен Revit API — добавь хелпер сюда, а не копируй паттерн.

## Геометрия

| Класс | Назначение |
|-------|-----------|
| `GeometryHelper` | Получение геометрии элементов, солиды, BoundingBox |
| `SolidHelper` | Операции с Solid: объём, пересечения, булевы операции |
| `VectorHelper` | Работа с XYZ-векторами: нормализация, углы, проекции |

## Параметры

| Класс | Назначение |
|-------|-----------|
| `ParameterHelper` | Get/Set параметров по имени или BuiltInParameter |
| `SharedParameterHelper` | Работа с общими параметрами (.txt файлы) |
| `GlobalParameterHelper` | Глобальные параметры проекта |

## Виды и листы

| Класс | Назначение |
|-------|-----------|
| `ViewHelper` | Поиск видов по типу, имени, уровню |
| `SheetModelHelper` | Построение `SheetModel` из листов |
| `ScheduleHelper` | Экспорт и работа с таблицами |
| `SheetModel` | DTO: лист + размещённые виды |

## Семейства и типы

| Класс | Назначение |
|-------|-----------|
| `FamilyHelper` | Загрузка, поиск, вставка семейств |
| `FamilyLoadOptions` | `IFamilyLoadOptions` — стратегия при загрузке |
| `ElementTypeHelper` | Поиск и дублирование типов элементов |

## Категории и коллекторы

| Класс | Назначение |
|-------|-----------|
| `CategoryHelper` | Получение категорий, проверка видимости |
| `CollectorHelper` | Shortcut-методы для `FilteredElementCollector` |

## Уровни, группы, массы

| Класс | Назначение |
|-------|-----------|
| `LevelHelper` | Поиск ближайшего уровня, создание |
| `GroupHelper` | Распуск и создание групп |
| `MassHelper` | Работа с концептуальными массами |
| `MassVisibilityHelper` | Управление видимостью масс |

## Связи и системы

| Класс | Назначение |
|-------|-----------|
| `LinkHelper` | Загрузка/перезагрузка/статус RVT-связей |
| `SystemsHelper` | MEP-системы: трубы, воздуховоды |
| `RevitWorksetHelper` | Рабочие наборы (worksharing) |

## Единицы

`UnitManager` — конвертация между внутренними единицами Revit и UI-единицами (ForgeTypeId vs DisplayUnitType для pre-2021).

## Сбои и диалоги

| Класс | Назначение |
|-------|-----------|
| `WarningSwallower` | `IFailuresPreprocessor` — подавляет предупреждения в транзакции |
| `FailureHandlingService` | Высокоуровневая обёртка над `FailuresAccessor` |
| `FailureHandlingCompatibility` | Кроссверсионные хелперы (pre/post Revit 2024 API) |
| `RevitDialogHandler` | `IFailuresPreprocessor` для автоответа на диалоги |

## Прочее

| Класс | Назначение |
|-------|-----------|
| `RevitFileHelper` | Работа с файлами Revit (path parsing, version check) |
| `FilePathHelper` | Пути экспортных файлов |
| `ClashHelper` | Определение геометрических коллизий |
| `PerformanceAdviser` | Запуск Revit Performance Adviser |
| `SharedParameterDescriptor` | DTO описания общего параметра |
