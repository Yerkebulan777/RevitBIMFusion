# RevitUtils — AI Agent Guide

## 🔒 RevitUtils — не удалять существующие файлы

**Существующие файлы в `RevitUtils/` (`Helpers/`, `Failures/`, `Models/`) НЕ УДАЛЯТЬ.**

Даже если код выглядит мёртвым (нет внешних вызывающих) — он остаётся как есть.
Причина: это стабильный слой хелперов, работающий на всех версиях Revit (2019–2026).
Файлы могут быть нужны для совместимости со старыми проектами.

> ✅ **Что разрешено:**
> - Добавлять **новые** хелперы, если нужного API нет в `Nice3point.RevitExtensions`
> - Рефакторить существующие хелперы (улучшать читаемость, убирать дубли, добавлять null-проверки)
> - Добавлять `ILogger` в хелперы для диагностики
> - Обновлять код под новые версии Revit (добавлять `#if`-секции, менять устаревшие API)
>
> ❌ **Что запрещено:**
> - Удалять файлы целиком (даже если кажутся неиспользуемыми)
> - Переименовывать классы/методы без сохранения обратной совместимости (Obsolete-атрибут + forwarding)

---

Хелперы Revit API. Все классы stateless — используются напрямую (static methods или через DI как singleton/transient).

> ## ⚠️ RevitUtils ОБЯЗАН использовать Nice3point.RevitExtensions
>
> **Жёсткое правило:** любой код в `RevitUtils` сначала проверяется на наличие в [Nice3point.RevitExtensions](https://github.com/Nice3point/RevitExtensions).
> Если библиотека предоставляет API — используем его, а не пишем ручную обвязку.
>
> ### Что это значит на практике
>
> | Вместо этого (ручной код) | Используй это (библиотека) |
> |---|---|
> | `element.LookupParameter(name)` + проверка `null` + поиск на типе | `element.FindParameter(name)` — ищет сразу и на instance, и на type |
> | `doc.GetElement(id) as T` | `id.ToElement<T>(doc)` — generic, без cast |
> | `new ElementId((int)BuiltInParameter.X)` | `((BuiltInParameter)X).ToElementId()` |
> | `new FilteredElementCollector(doc).OfClass(typeof(T))` | `doc.CollectElements().OfClass<T>()` |
> | `UnitUtils.ConvertFromInternalUnits(v, UnitTypeId.Millimeters)` | `v.ToMillimeters()` |
> | `param.AsInteger() == 1` | `param.AsBool()` |
> | `param.Set(true ? 1 : 0)` | `param.Set(bool)` или `param.Set(Color)` |
>
> Полный Quick Reference — [CONTRIBUTING.md → Libraries](../../CONTRIBUTING.md#libraries-предпочитайте-проектные-зависимости-ручному-коду).
>
> Ссылка на репозиторий: [github.com/Nice3point/RevitExtensions](https://github.com/Nice3point/RevitExtensions)
>
> **Снаружи (модули):** они должны звать нас, а не дублировать. Если в `ExportModule`/`RevitBIMFusion` нужен Revit API — добавь хелпер сюда, а не копируй паттерн.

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
