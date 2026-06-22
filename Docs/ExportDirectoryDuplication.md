# Анализ дублирования логики определения директорий экспорта

> **Статус: открытая рекомендация, не реализована.** Описание текущего кода (`DwgExportProcessor`, `PrinterPdfProcessor`, `NwcExportProcessor`, `SheetProcessorBase`) актуально на 2026-06-22 — дублирование, описанное ниже, всё ещё присутствует.

## Проблема

В модуле экспорта наблюдается **дублирование и несогласованность** логики определения выходных директорий для разных форматов файлов.

## Текущее состояние

### 1. DwgExportProcessor
```csharp
protected override string GetExportDirectory(ExportRequest request) => 
    Path.Combine(request.BaseExportDirectory, FolderName);
// где FolderName = "02_DWG"
// Дополнительно создаёт подпапку: {FileName}/{SheetNumber}.dwg
```

**Особенности:**
- Создаёт структуру `BaseExportDirectory/02_DWG/{FileName}/{SheetNumber}.dwg`
- Использует имя файла как промежуточную папку

### 2. PrinterPdfProcessor
```csharp
protected override string GetExportDirectory(ExportRequest request) => 
    Path.Combine(request.BaseExportDirectory, FolderName);
// где FolderName = "03_PDF"
```

**Особенности:**
- Создаёт структуру `BaseExportDirectory/03_PDF/{FileName}.pdf`
- Все листы сливаются в один файл
- Нет промежуточной папки с именем файла

### 3. NwcExportProcessor
```csharp
public override ExportResult Execute(UIDocument uidoc, ExportRequest request)
{
    string exportDir = _directoryService.EnsureCreated(
        Path.Combine(request.BaseExportDirectory, FolderName));
    // где FolderName = "05_NWC"
}
```

**Особенности:**
- Полностью переопределяет базовый метод `Execute`
- Дублирует логику создания директории из базового класса
- Создаёт структуру `BaseExportDirectory/05_NWC/{FileName}.nwc`

### 4. SheetProcessorBase (базовый класс)
```csharp
protected abstract string GetExportDirectory(ExportRequest request);

protected ExportResult ExportCore(Document doc, List<SheetModel> sheets, ExportRequest request)
{
    string exportDir = GetExportDirectory(request);
    // ...
}
```

## Проблемы текущего подхода

| Проблема | Описание | Влияние |
|----------|----------|---------|
| **Несогласованность** | Dwg создаёт подпапку с именем файла, PDF и NWC — нет | Пользователи путаются в структуре выходных файлов |
| **Дублирование кода** | NwcExportProcessor дублирует логику создания директории | Усложнение поддержки, риск рассинхронизации |
| **Отсутствие конфигурируемости** | Пути жёстко закодированы в свойствах `FolderName` | Невозможность настроить структуру без изменения кода |
| **Разная ответственность** | Некоторые процессоры создают папки, некоторые — нет | Нарушение принципа единой ответственности |

## Рекомендации

### Вариант 1: Унификация через базовый класс (рекомендуется)

Создать единую реализацию в `SheetProcessorBase`:

```csharp
protected virtual string GetExportDirectory(ExportRequest request) => 
    Path.Combine(request.BaseExportDirectory, FolderName);

protected virtual string GetFinalFilePath(ExportRequest request, string fileName) => 
    Path.Combine(GetExportDirectory(request), fileName);
```

Все процессоры используют базовую логику, при необходимости переопределяя `GetFinalFilePath`.

### Вариант 2: Конфигурация через настройки

Вынести структуру папок в конфигурационный файл:

```json
{
  "Export": {
    "DirectoryStructure": {
      "Dwg": "{Base}/{FolderName}/{FileName}/{SheetNumber}{Extension}",
      "Pdf": "{Base}/{FolderName}/{FileName}{Extension}",
      "Nwc": "{Base}/{FolderName}/{FileName}{Extension}"
    }
  }
}
```

### Вариант 3: Стратегия именования

Ввести интерфейс `IExportPathStrategy`:

```csharp
public interface IExportPathStrategy
{
    string GetDirectory(ExportRequest request);
    string GetFileName(ExportRequest request, SheetModel? sheet);
}
```

Реализации для каждого типа экспорта регистрируются в DI-контейнере.

## Приоритет исправления

**Средний приоритет** — текущая работающая система, но технический долг накапливается.

## Примечание

Намеренное различие между DWG (отдельные файлы на лист) и PDF/NWC (единый файл) может быть обосновано бизнес-логикой. В этом случае необходимо:
1. Задокументировать причину различий
2. Добавить XML-комментарии в код
3. Рассмотреть возможность явного указания стратегии в имени свойства (например, `CreatesPerSheetFiles`)
