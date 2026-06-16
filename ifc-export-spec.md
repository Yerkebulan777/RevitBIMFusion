# IFC Export — Specification

> **Статус:** Draft v1  
> **Дата:** 2026-06-16  
> **Приоритет:** 🟡 Средний (после M2.6 PDF printer migration)

---

## 1. Проблема / Мотивация

RevitBIMFusion поддерживает экспорт PDF, DWG и NWC. Отсутствует экспорт в **IFC** (Industry Foundation Classes) — открытый формат для обмена BIM-моделями. IFC требуется для интеграции с внешними BIM-системами через WorkerBridge (Telegram Bot).

**IFC-экспорт только через WorkerBridge** — UI-кнопка на риббоне не добавляется. Команда: `"IFC"` → `ExportType.Ifc`.

---

## 2. Требования

| Требование | Значение |
|------------|----------|
| **Формат** | IFC2x3 Coordination View 2.0 |
| **Запуск** | Только через WorkerBridge (`commandText: "IFC"`) |
| **UI-кнопка** | ❌ Нет |
| **Тип экспорта** | Весь документ (не по листам) — аналогично NWC |
| **IFC Exporter** | Проверять наличие в `CanExport` (Autodesk IFC Exporter — устанавливается отдельно) |
| **Установка IFC Exporter** | Пользователь устанавливает самостоятельно через Autodesk Desktop App |
| **Папка выхода** | `{BaseExportDirectory}\04_IFC` |
| **Файл** | `{RevitFileName}.ifc` |
| **Worker команда** | `["IFC"] = ExportType.Ifc` в `BimTaskExecutor.CommandMap` |

---

## 3. Архитектура

### 3.1. NWC как образец

IFC-экспорт следует тому же паттерну, что и NWC:
- Весь документ (не `BaseSheetExportProcessor`)
- Прямая реализация `IExportProcessor`
- `doc.Export(exportDir, fileName, options)` с `IFCExportOptions`

### 3.2. Поток выполнения

```
WorkerBridge:
  BimTaskExecutor.Execute(task):
    ├─ task.CommandText = "IFC"
    ├─ CommandMap["IFC"] = ExportType.Ifc
    └─ ExportCoordinator.Export(uidoc, ExportType.Ifc, request)
         └─ IfcExportProcessor.Execute(uidoc, request)

IfcExportProcessor.Execute(uidoc, request):
  ├─ CanExport(uidoc) — проверка документа + IFC модуля
  ├─ Создание IFCExportOptions
  │    ├─ AddOption("IFCVersion", "IFC2x3")
  │    ├─ AddOption("ExportBaseQuantities", "false")
  │    ├─ AddOption("WallAndColumnSplitting", "false")
  │    └─ (другие опции по умолчанию)
  ├─ exportDir = Path.Combine(request.BaseExportDirectory, "04_IFC")
  ├─ Directory.CreateDirectory(exportDir)
  ├─ doc.Export(exportDir, fileName, options)
  ├─ File.Exists(outputPath) — проверка
  └─ ExportResult.Success(outputPath) или Failure
```

### 3.3. Отличия от NWC

| Аспект | NWC | IFC |
|--------|-----|-----|
| **Класс опций** | `NavisworksExportOptions` | `IFCExportOptions` |
| **Namespace** | `Autodesk.Revit.DB` | `Autodesk.Revit.DB.IFC` |
| **Транзакция** | Нужна (создание/конфигурация 3D-вида) | **Не нужна** |
| **3D-вид** | Создаётся временный | **Не нужен** — экспорт всей модели |
| **CanExport** | Проверка элементов с категориями | Проверка документа + наличие IFC модуля |

---

## 4. Изменения в коде

### 4.1. Новые файлы

| Файл | Назначение |
|------|------------|
| `ExportModule/Processors/IfcExportProcessor.cs` | Процессор IFC-экспорта |

### 4.2. Изменяемые файлы

| Файл | Изменение |
|------|-----------|
| `ExportModule/Core/IExportProcessor.cs` | Добавить `ExportType.Ifc` в enum |
| `ExportModule/ExportModuleModule.cs` | Добавить `AddTransient<IExportProcessor, IfcExportProcessor>()` |
| `RevitBIMFusion/Infrastructure/Worker/BimTaskExecutor.cs` | Добавить `["IFC"] = ExportType.Ifc` в `CommandMap` |

### 4.3. НЕ изменяемые файлы

| Файл | Почему |
|------|--------|
| `ExportModule/Commands/*` | Нет UI-команды — IFC только через WorkerBridge |
| `RevitBIMFusion/Commands/Dispatched/*` | Нет dispatched command |
| `RevitBIMFusion/Infrastructure/Ui/RibbonPanelBuilder.cs` | Нет кнопки на риббоне |
| `ExportModule/Processors/BaseSheetExportProcessor.cs` | IFC — экспорт всего документа, не листов |

---

## 5. IfcExportProcessor — детальная реализация

### 5.1. Код

```csharp
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.IFC;
using Autodesk.Revit.UI;
using ExportModule.Core;
using Microsoft.Extensions.Logging;
using System.IO;

namespace ExportModule.Processors;

public class IfcExportProcessor(ILogger<IfcExportProcessor> logger) : IExportProcessor
{
    public ExportType Type => ExportType.Ifc;
    public string FileExtension => ".ifc";
    public string FolderName => "04_IFC";

    public bool CanExport(UIDocument uidoc)
    {
        if (uidoc?.Document == null)
        {
            logger.LogWarning("IFC export skipped: no active document");
            return false;
        }

        // Проверка, что IFC Exporter установлен (попытка создать IFCExportOptions)
        try
        {
            _ = new IFCExportOptions();
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "IFC export skipped: IFCExportOptions not available (IFC Exporter not installed?)");
            return false;
        }
    }

    public ExportResult Execute(UIDocument uidoc, ExportRequest request)
    {
        try
        {
            string exportDir = Path.Combine(request.BaseExportDirectory, FolderName);
            _ = Directory.CreateDirectory(exportDir);

            string outputPath = Path.Combine(exportDir, $"{request.RevitFileName}{FileExtension}");

            logger.LogInformation(
                "Starting IFC export for {FileName}, output: {OutputPath}",
                request.RevitFileName, outputPath);

            IFCExportOptions options = CreateIfcOptions();

            // IFC экспорт не требует транзакции
            uidoc.Document.Export(exportDir, request.RevitFileName, options);

            if (File.Exists(outputPath))
            {
                logger.LogInformation("IFC export completed: {OutputPath}", outputPath);
                return ExportResult.Success(outputPath, TimeSpan.Zero);
            }

            logger.LogError("IFC export failed: file not created at {Path}", outputPath);
            return ExportResult.Failure($"IFC export failed: file not created at {outputPath}.");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "IFC export failed");
            return ExportResult.Failure($"IFC export failed: {ex.Message}");
        }
    }

    private static IFCExportOptions CreateIfcOptions()
    {
        return new IFCExportOptions
        {
            // Базовые настройки
            ExportBaseQuantities = false,
            WallAndColumnSplitting = false,
            SpaceBoundaries = SpaceBoundaryType.None,
            
            // Версия IFC
            // IFCVersion можно задать через AddOption
        };
    }
}
```

### 5.2. IFC версия

IFC2x3 Coordination View 2.0 задаётся через `IFCExportOptions.AddOption`:

```csharp
options.AddOption("IFCVersion", "IFC2x3CV20");
```

Другие возможные значения:
- `"IFC2x3"` — IFC2x3 Coordination View 1.0
- `"IFC2x3CV20"` — IFC2x3 Coordination View 2.0 (целевая)
- `"IFC4RV"` — IFC4 Reference View
- `"IFC4DTV"` — IFC4 Design Transfer View

> **Примечание:** точное имя параметра `IFCVersion` зависит от установленной версии IFC Exporter. Необходимо проверить на целевых версиях Revit. Альтернатива — использовать `IFCExportOptions.FileVersion` если доступен.

### 5.3. IFCExportOptions — ключевые параметры

| Параметр | Тип | Default | Описание |
|----------|-----|---------|----------|
| `ExportBaseQuantities` | bool | `false` | Экспорт базовых количеств |
| `WallAndColumnSplitting` | bool | `false` | Разделение стен/колонн по уровням |
| `SpaceBoundaries` | enum | `None` | Экспорт границ помещений |
| `FilterViewId` | ElementId | `null` | Фильтр по виду (null = весь документ) |
| `ActiveViewId` | ElementId | — | ID активного вида |
| `AddOption(name, value)` | — | — | Дополнительные опции (IFCVersion и т.д.) |

---

## 6. IFC Exporter — установка и проверка

### 6.1. Зависимость

IFC-экспорт в Revit требует установки **Autodesk IFC Exporter** (отдельный пакет). Поставляется:
- Через Autodesk Desktop App (рекомендуется)
- Через установщик Revit (опциональный компонент)
- Отдельный инсталлятор с [sites.google.com/a/autodesk.com/ifc](https://sites.google.com/a/autodesk.com/ifc/)

**Плагин не устанавливает IFC Exporter.** Пользователь устанавливает самостоятельно.

### 6.2. CanExport — проверка

`CanExport` проверяет доступность `IFCExportOptions`:
- Если `new IFCExportOptions()` успешен → IFC доступен
- Если `TypeLoadException` или другой → IFC не установлен → `CanExport = false` + лог

### 6.3. Инструкция для пользователя

1. Открыть Autodesk Desktop App
2. Найти "Autodesk IFC Exporter" для вашей версии Revit
3. Установить
4. Перезапустить Revit

---

## 7. Условная компиляция

`IFCExportOptions` находится в `Autodesk.Revit.DB.IFC` namespace. Доступность:
- `net47` (Revit 2019) — IFC Exporter **недоступен** (IFC встроен в Revit 2019)
- `net48` (Revit 2023-2024) — IFC через внешний Exporter
- `net8.0-windows` (Revit 2025-2026) — IFC через внешний Exporter

**Отличие от NWC:** IFCExportOptions находится в отдельной DLL (`IFCExporterUI.dll` или `RevitIFCExporter.dll`), которая может отсутствовать. Это отличается от NWC/Navisworks, где `NavisworksExportOptions` встроен в `RevitAPI.dll`.

**Рекомендация:** использовать `try/catch` при создании `IFCExportOptions`, не полагаться на `#if` директивы.

> **Важно:** на Revit 2019 IFC поддерживается нативно (встроенный экспорт). На Revit 2023+ требуется отдельный IFC Exporter. `CanExport` должен проверять оба случая.

---

## 8. Этапы реализации

### Итерация 1 (день 1): Базовый процессор

| Задача | Описание |
|--------|----------|
| 1.1 | Добавить `ExportType.Ifc` в enum `IExportProcessor.cs` |
| 1.2 | Создать `IfcExportProcessor` — реализация `IExportProcessor` |
| 1.3 | Добавить `IFCVersion` опцию через `AddOption` |
| 1.4 | `CanExport` — проверка доступности `IFCExportOptions` |
| 1.5 | `File.Exists` проверка после `doc.Export` |

### Итерация 2 (день 1-2): Регистрация и интеграция

| Задача | Описание |
|--------|----------|
| 2.1 | Зарегистрировать `IfcExportProcessor` в `ExportModuleModule` |
| 2.2 | Добавить `["IFC"] = ExportType.Ifc` в `BimTaskExecutor.CommandMap` |
| 2.3 | Сборка на R25 — проверить, что IFCExportOptions резолвится |
| 2.4 | Сборка на R19 — проверить совместимость |

### Итерация 3 (день 2): Тестирование и документация

| Задача | Описание |
|--------|----------|
| 3.1 | Проверить `CanExport` без IFC Exporter — ожидаемый false |
| 3.2 | Проверить `CanExport` с IFC Exporter — ожидаемый true |
| 3.3 | Обновить `ExportModule/ALGORITHM.md` — добавить IFC секцию |
| 3.4 | Обновить `ExportModule/AGENTS.md` — структура + IFC |
| 3.5 | Обновить `ROADMAP.md` — отметить выполненным |

---

## 9. Риски

| Риск | Вероятность | Влияние | Митигация |
|------|------------|---------|-----------|
| `IFCExportOptions` недоступен без IFC Exporter | Medium | High | `CanExport` с try/catch; инструкция пользователю |
| Разные версии IFC Exporter на разных Revit | Medium | Medium | Проверить параметры на R23/R25/R26 |
| IFC Exporter не установлен на машине пользователя | High | High | `CanExport` вернёт false; WorkerBridge получит Failure |
| IFC2x3 параметр отличается между версиями Exporter | Low | Medium | Тестировать на целевых версиях |
| `Autodesk.Revit.DB.IFC` namespace не резолвится на net47 | Low | Medium | `#if !REVIT2019` если нужно |

---

## 10. Acceptance Criteria

1. ✅ `ExportType.Ifc` добавлен в enum
2. ✅ `IfcExportProcessor` реализует `IExportProcessor` (экспорт через `IFCExportOptions` + `doc.Export`)
3. ✅ `CanExport` проверяет доступность IFC модуля
4. ✅ `ExportModuleModule` регистрирует `IfcExportProcessor`
5. ✅ `BimTaskExecutor.CommandMap` содержит `["IFC"] = ExportType.Ifc`
6. ✅ Папка выхода: `{BaseExportDirectory}\04_IFC`
7. ✅ Файл: `{RevitFileName}.ifc`
8. ✅ `File.Exists` проверяется после экспорта
9. ✅ Сборка проходит на R19 + R23 + R26
10. ✅ IFC экспорт работает через WorkerBridge

---

## 11. Глоссарий

| Термин | Описание |
|--------|----------|
| `IFC` | Industry Foundation Classes — открытый формат для BIM |
| `IFC2x3 CV 2.0` | IFC2x3 Coordination View 2.0 — целевая версия экспорта |
| `IFCExportOptions` | Класс Revit API для настройки IFC экспорта |
| `Autodesk.Revit.DB.IFC` | Namespace с классами IFC экспорта |
| `IFC Exporter` | Отдельный плагин Autodesk для IFC экспорта (Revit 2023+) |
