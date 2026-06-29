# Анализ дублирования логики определения директорий экспорта

> **Статус: решено (2026-06-29).** `SheetProcessorBase.Execute` вычисляет директорию один раз через `GetExportDirectory` + `DirectoryLocator.EnsureCreated` и передаёт её в `ExportCore` параметром. `DwgExportProcessor` и `PrinterPdfProcessor` больше не пересчитывают путь внутри `ExportCore`.

## Проблема

В модуле экспорта сохраняется **несогласованность** логики определения выходных директорий для разных форматов. Это не столько дублирование кода, сколько отсутствие единого контракта на структуру папок.

## Текущее состояние (проверено 2026-06-23)

### 1. SheetProcessorBase (базовый класс)

```csharp
public virtual ExportResult Execute(UIDocument uidoc, ExportRequest request)
{
    string exportDirectory = GetExportDirectory(request);
    _ = DirectoryLocator.EnsureCreated(exportDirectory);
    // ... загрузка листов
    return ExportCore(uidoc.Document, sheets, request, exportDirectory);
}

protected abstract string GetExportDirectory(ExportRequest request);
protected abstract ExportResult ExportCore(Document doc, IReadOnlyCollection<SheetModel> sheets, ExportRequest request, string exportDirectory);
```

**Исправлено:** `Execute` вычисляет директорию один раз и передаёт её в `ExportCore` параметром — процессоры не пересчитывают и не дублируют `GetExportDirectory`/`DirectoryLocator.EnsureCreated`.

### 2. DwgExportProcessor (наследует SheetProcessorBase)

```csharp
private const string FolderName = "02_DWG";

protected override string GetExportDirectory(ExportRequest request) =>
    Path.Combine(request.BaseExportDirectory, FolderName, request.RevitFileName);

protected override ExportResult ExportCore(Document doc, IReadOnlyCollection<SheetModel> sheets, ExportRequest request, string exportDir)
{
    // exportDir передан из Execute, не пересчитывается
}
```

- Создаёт `BaseExportDirectory/02_DWG/{FileName}/{SheetNumber}.dwg`
- Добавляет подпапку с именем файла — оправдано: один `.dwg` на лист

### 3. PrinterPdfProcessor (наследует SheetProcessorBase)

```csharp
private const string FolderName = "03_PDF";

protected override string GetExportDirectory(ExportRequest request) =>
    Path.Combine(request.BaseExportDirectory, FolderName);

protected override ExportResult ExportCore(Document doc, IReadOnlyCollection<SheetModel> sheets, ExportRequest request, string exportDir)
{
    // exportDir передан из Execute, не пересчитывается
}
```

- Создаёт `BaseExportDirectory/03_PDF/{FileName}.pdf`

### 4. NwcExportProcessor (реализует IExportProcessor напрямую)

```csharp
private const string FolderName = "05_NWC";

public ExportResult Execute(UIDocument uidoc, ExportRequest request)
{
    string exportDir = DirectoryLocator.EnsureCreated(Path.Combine(request.BaseExportDirectory, FolderName));
    // ... экспорт
}
```

- Не наследует `SheetProcessorBase` — NWC не работает с листами
- `DirectoryLocator.EnsureCreated` вызывается локально, дублируя логику базового класса. Это осмысленно, так как `SheetProcessorBase` неприменим

## Проблемы текущего подхода

| Проблема | Описание | Влияние |
|----------|----------|---------|
| **Несогласованность** | DWG добавляет подпапку `{FileName}`, PDF и NWC — нет | Пользователи могут путаться в структуре выходных файлов |
| ~~**NotImplementedException**~~ | ~~`PrinterPdfProcessor.GetExportDirectory` бросал исключение~~ | ~~Базовый `SheetProcessorBase.Execute` вызывает `GetExportDirectory` до `ExportCore` — экспорт PDF падал~~ ✅ Исправлено |
| **Разная архитектура** | DWG/PDF наследуют `SheetProcessorBase`, NWC — нет | Усложняет унификацию; каждое изменение в базовом классе нужно сверять с NWC |

## Обоснованные различия

Намеренные отличия, которые не стоит «исправлять» ради единообразия:

| Формат | Почему путь отличается |
|--------|----------------------|
| **DWG** | Один `.dwg` на лист → нужна подпапка `{FileName}` для группировки файлов листов |
| **PDF** | Все листы сливаются в один PDF → файл кладётся прямо в `03_PDF/` |
| **NWC** | Не использует листы → полностью независимый процессор |

## Рекомендации

### Приоритет: низкий (дизайн-решение)

После исправления `PrinterPdfProcessor.GetExportDirectory` все процессоры корректно определяют свои пути. Различия между форматами обоснованы бизнес-логикой:

| Формат | Почему путь отличается |
|--------|----------------------|
| **DWG** | Один `.dwg` на лист → нужна подпапка `{FileName}` для группировки |
| **PDF** | Все листы сливаются в один PDF → файл прямо в `03_PDF/` |
| **NWC** | Не использует листы, не наследует `SheetProcessorBase` |

### Что дальше не требуется

- Унифицировать все процессоры под один путь — различия обоснованы
- Выносить структуру папок в конфигурацию — YAGNI
- Вводить `IExportPathStrategy` — избыточная абстракция для трёх процессоров

## Ссылки

- Код: `ExportModule/Processors/SheetProcessorBase.cs`
- Код: `ExportModule/Processors/DwgExportProcessor.cs`
- Код: `ExportModule/Processors/PrinterPdfProcessor.cs`
- Код: `ExportModule/Processors/NwcExportProcessor.cs`
