# PDF Export — Virtual Printer Spec

> **Статус:** Draft v3  
> **Дата:** 2026-06-16  
> **Приоритет:** 🔴 Срочно (минимальная реализация — неделя)

---

## 1. Проблема

Текущий `PdfExportProcessor` использует внутренний PDF-экспорт Revit API (`PDFExportOptions`, `doc.Export`). Это приводит к проблеме при параллельном экспорте из нескольких процессов Revit: листы из проекта A попадают в проект B (перекрестное загрязнение). Виртуальный принтер неправильно обрабатывает одновременные задания из разных процессов.

**Корневая причина:** Очередь виртуального принтера не изолирует задания от разных процессов Revit.

**Решение:** Полностью отказаться от `doc.Export` с `PDFExportOptions`. Вместо этого:
- Печать через `System.Drawing.Printing.PrintDocument` на любой виртуальный PDF-принтер
- Каждый лист → временный PDF-файл с уникальным именем (GUID) → склейка в итоговый PDF через **PDFsharp**
- **Группировка по форматам:** листы группируются по размеру (A4, A3, A2, A1, A0), каждая группа печатается с соответствующим форматом бумаги
- **Фоновая печать:** без диалоговых окон. Принтер должен быть настроен на Autosave/Print-to-file режим

---

## 2. Виртуальный PDF-принтер

### 2.1. Поддерживаемые принтеры

| Принтер | Доступность | Autosave | Примечание |
|---------|-------------|----------|------------|
| **Microsoft Print to PDF** | Встроен в Windows 10/11 | Всегда | Имя: `"Microsoft Print to PDF"`. Не требует установки. |
| **PDF24 Creator** | Бесплатно | Через Output Profiles | Имя: `"PDF24 Creator"`. Установка отдельно. |
| **PDFCreator (pdfforge)** | Бесплатно (AGPL) | ✅ COM API | Имя: `"PDFCreator"`. Установка отдельно. |
| **Adobe PDF** | Коммерческий | ⚠️ | Имя: `"Adobe PDF"`. Требует Acrobat. |
| **Foxit PDF Printer** | Коммерческий | ⚠️ | Имя: `"Foxit PDF Printer"`. |
| **Другие** | — | — | Любой принтер, доступный через `PrinterSettings.InstalledPrinters` |

**Настройка:** имя принтера задаётся в `appsettings.json` → `PdfExport.PrinterName` (default `"Microsoft Print to PDF"`).

### 2.2. Фоновая печать (критическое требование)

Вся печать выполняется полностью в фоне — ни одного диалогового окна, окна сохранения, прогресс-бара или интерактивного вмешательства:

- Пользователь нажимает кнопку PDF → экспорт начинается → через N секунд появляется результат
- **Ничего не показывается:** ни `PrintDialog`, ни `SaveFileDialog`, ни окно выбора принтера
- `TransactionMode.ReadOnly` — UI-поток не блокируется модальными окнами
- Для WorkerBridge: печать должна работать без графической сессии Windows

**Если принтер показывает хотя бы одно диалоговое окно — это баг.**

### 2.3. Проверка принтера (CanExport)

```csharp
public override bool CanExport(UIDocument uidoc)
{
    if (!base.CanExport(uidoc))
        return false;

    string printerName = _config.PrinterName;
    bool found = PrinterSettings.InstalledPrinters
        .Cast<string>()
        .Any(p => p.Equals(printerName, StringComparison.OrdinalIgnoreCase));

    if (!found)
    {
        logger.LogWarning("PDF printer '{PrinterName}' not found. Installed: {Printers}",
            printerName, string.Join(", ", PrinterSettings.InstalledPrinters.Cast<string>()));
        return false;
    }
    return true;
}
```

---

## 3. Форматы листов (CRITICAL — NEW)

### 3.1. Проблема

В Revit листы на одном проекте могут быть разных размеров: A4, A3, A2, A1, A0 и нестандартные. Старый `PdfExportProcessor` через `PDFExportOptions` с `PaperFormat = Default` делегировал выбор формата Revit API — каждый лист экспортировался со своим размером.

При печати через `PrintDocument` принтер применяет **один формат бумаги на всё задание печати**. Нельзя напечатать A4 и A3 в одном задании — принтер либо обрежет A3 до A4, либо растянет A4 до A3.

### 3.2. Решение: группировка по размеру листа

```
[Загрузка листов] → [Определение размера каждого листа] → [Группировка по формату] → [Печать по группам] → [Склейка]
```

**Алгоритм:**

```
1. Для каждого листа:
   a. Получить PrintManager: ViewSheet.GetPrintManager()
   b. Получить PaperSize: pm.PaperSize (в 0.01 дюйма)
   c. Конвертировать в мм: widthMm = ps.Width * 0.254, heightMm = ps.Height * 0.254
   d. Определить стандартный формат ISO (с допуском ±5 мм):
      - (210×297) → A4
      - (297×420) → A3
      - (420×594) → A2
      - (594×841) → A1
      - (841×1189) → A0
      - Другое → "Custom {widthMm}x{heightMm}"

2. Группировать листы по формату:
   - Все A4 → группа A4
   - Все A3 → группа A3
   - Все нестандартные → каждая в свою группу как пользовательский формат

3. Для каждой группы:
   a. Установить PrinterSettings.DefaultPageSettings.PaperSize под формат группы
   b. Напечатать все листы группы одним заданием PrintDocument
   c. Каждый лист → временный PDF с GUID

4. PdfMerger.Merge(все tempFiles) → один PDF с разными форматами страниц
   (PDFsharp сохраняет оригинальные размеры каждой страницы)
```

### 3.3. Определение формата листа

**Метод:** `ViewSheet.GetPrintManager().PaperSize`

```csharp
private static PaperSizeInfo GetSheetPaperSize(ViewSheet sheet)
{
    PrintManager pm = sheet.GetPrintManager();
    PaperSize ps = pm.PaperSize;
    
    double widthMm = ps.Width * 0.254;   // 1 unit = 0.01 inch; 1 inch = 25.4 mm
    double heightMm = ps.Height * 0.254;
    
    // Нормализация: width < height → portrait
    if (widthMm > heightMm)
    {
        (widthMm, heightMm) = (heightMm, widthMm); // swap to portrait
    }
    
    return new PaperSizeInfo(widthMm, heightMm, GetIsoFormat(widthMm, heightMm));
}

private static string GetIsoFormat(double widthMm, double heightMm, double tolerance = 5)
{
    var isoFormats = new[]
    {
        ("A0", 841, 1189),
        ("A1", 594, 841),
        ("A2", 420, 594),
        ("A3", 297, 420),
        ("A4", 210, 297),
    };
    
    foreach (var (name, w, h) in isoFormats)
    {
        if (Math.Abs(widthMm - w) <= tolerance && Math.Abs(heightMm - h) <= tolerance)
            return name;
    }
    
    // Нестандартный формат — вернуть размеры
    return $"Custom {widthMm:F0}x{heightMm:F0}";
}
```

**Стандартные форматы ISO:**

| Формат | Ширина (мм) | Высота (мм) | Допуск |
|--------|-------------|-------------|--------|
| A0     | 841         | 1189        | ±5 мм |
| A1     | 594         | 841         | ±5 мм |
| A2     | 420         | 594         | ±5 мм |
| A3     | 297         | 420         | ±5 мм |
| A4     | 210         | 297         | ±5 мм |

### 3.4. Печать по группам

```csharp
public void PrintSheetsByGroup(
    Dictionary<string, List<SheetPrintJob>> groups, 
    PrinterPdfConfig config)
{
    foreach (var (formatName, sheets) in groups)
    {
        using PrintDocument pd = new PrintDocument();
        pd.PrinterSettings.PrinterName = config.PrinterName;
        pd.PrinterSettings.PrintToFile = true;
        
        // Установка формата бумаги для группы
        PaperSize paperSize = FindPaperSize(formatName, pd.PrinterSettings.PaperSizes);
        if (paperSize != null)
            pd.DefaultPageSettings.PaperSize = paperSize;
        
        // Настройка цвета
        pd.DefaultPageSettings.Color = config.UseColor;
        
        // Печать всех листов группы
        foreach (var sheet in sheets)
        {
            string tempFile = Path.Combine(config.TempDirectory, $"{sheet.Guid}.pdf");
            pd.PrinterSettings.PrintFileName = tempFile;
            // ... печать листа
        }
    }
}

private static PaperSize? FindPaperSize(string formatName, PaperSize.KnownPaperSizeCollection sizes)
{
    // Маппинг ISO → KnownPaperSize
    return formatName switch
    {
        "A4" => GetPaperSize(sizes, KnownPaperSize.A4),
        "A3" => GetPaperSize(sizes, KnownPaperSize.A3),
        "A2" => GetPaperSize(sizes, KnownPaperSize.A2),
        "A1" => GetPaperSize(sizes, KnownPaperSize.A1),
        "A0" => GetPaperSize(sizes, KnownPaperSize.A0),
        _ => sizes.Cast<PaperSize>().FirstOrDefault() // Default = первый доступный
    };
}
```

### 3.5. Производительность

- `ViewSheet.GetPrintManager()` вызывается для каждого листа — на 500 листов это ~500 вызовов
- Revit кэширует `PrintManager` для каждого листа, дополнительная загрузка незначительна
- Количество заданий печати = количество групп форматов (обычно 1-3 группы, редко >5)
- Склейка через PDFsharp — один проход по всем временным файлам

### 3.6. Нестандартные форматы

Если лист имеет нестандартный размер (не совпадает с ISO с допуском ±5 мм):

1. **Попробовать найти в PrinterSettings.PaperSizes** — если принтер поддерживает этот размер, использовать его
2. **Если нет** — использовать ближайший стандартный формат (с масштабированием содержимого) **ИЛИ** Default
3. **Default fallback** — `PrinterSettings.DefaultPageSettings.PaperSize` (то, что установлено в принтере по умолчанию)
4. **Логировать** — `logger.LogWarning("Sheet {Number}: non-standard size {W}x{H}mm, using nearest match", ...)`

---

## 4. Архитектура нового PDF-экспорта

### 4.1. Поток выполнения

```
[Кнопка PDF на риббоне]
  └─ PrinterPdfDispatchedCommand : DispatchedRevitCommand<PrinterPdfExportCommandHandler>
       └─ PrinterPdfExportCommandHandler.Execute()
            ├─ Проверка активного документа
            ├─ Загрузка листов через SheetLoader.LoadForExport(doc)
            ├─ Чтение конфига PrinterPdfConfig (appsettings.json)
            ├─ CanExport → проверка наличия принтера по имени
            ├─ Создание PrintManager
            └─ PrintManager.PrintSheets(sheets, config) → ExportResult

PrintManager.PrintSheets(sheets, config):
  ├─ Определение размера каждого листа (ViewSheet.GetPrintManager().PaperSize → мм)
  ├─ Группировка по формату ISO (A4, A3, A2, A1, A0, Custom)
  ├─ Для каждой группы форматов:
  │    ├─ Выбор PaperSize из PrinterSettings
  │    ├─ Создание PrintDocument с этим PaperSize
  │    ├─ Для каждого листа в группе:
  │    │    ├─ GUID = Guid.NewGuid()
  │    │    ├─ tempFile = Path.Combine(tempDir, $"{GUID}.pdf")
  │    │    ├─ PrintDocument.Print() → принтер → tempFile
  │    │    ├─ File.Exists(tempFile) — bounded retry (3×500ms)
  │    │    ├─ Fallback: поиск {GUID}*.pdf по маске
  │    │    └─ Сбор ошибок: если ошибка → продолжаем
  │    └─ Закрытие PrintDocument
  │
  ├─ Если все листы упали → ExportResult.Failure
  ├─ PdfMerger.Merge(tempFiles, outputPath, sheetNumbers)
  │    └─ PDFsharp: склейка + закладки "Лист {SheetNumber}"
  ├─ Удаление временных файлов
  ├─ File.Exists(outputPath) — финальная проверка
  └─ ExportResult.Success(outputPath)
```

### 4.2. Изоляция параллельных процессов

- Каждый лист печатается во **временную папку с уникальным GUID в имени файла**
- Разные процессы Revit пишут в разные временные файлы (разные GUID)
- Принтер обрабатывает задания последовательно, каждое — в свой файл
- **Риск:** принтер может добавить суффикс к имени (`{GUID} (1).pdf`). Fallback: поиск по маске `{guid}*.pdf`

### 4.3. Настройки конфига (appsettings.json)

```json
{
  "PdfExport": {
    "PrinterName": "Microsoft Print to PDF",
    "UseColor": true,
    "PaperFormat": "Auto",
    "Orientation": "Auto",
    "Dpi": 300,
    "MergeToOnePdf": true,
    "AddBookmarks": true,
    "TempDirectory": "%TEMP%\\RevitBIMFusion\\PdfPrint",
    "OutputDirectory": "{RevitDir}\\Export\\03_PDF",
    "FileName": "{RevitFileName}.pdf",
    "SheetNumberFormat": "Лист {0}",
    "ContinueOnError": true,
    "AutoDetectSheetFormat": true,
    "SheetSizeToleranceMm": 5,
    "RetryCount": 3,
    "RetryDelayMs": 500
  }
}
```

**Поля конфига:**

| Поле | Тип | Default | Описание |
|------|-----|---------|----------|
| `PrinterName` | string | `"Microsoft Print to PDF"` | Имя виртуального PDF-принтера |
| `UseColor` | bool | `true` | Цветная (`true`) или ч/б (`false`) печать |
| `PaperFormat` | string | `"Auto"` | `Auto` = авто-определение по группе; или "A4", "A3" и т.д. для принудительного |
| `Orientation` | string | `"Auto"` | Ориентация (Auto, Portrait, Landscape) |
| `Dpi` | int | `300` | DPI печати |
| `MergeToOnePdf` | bool | `true` | Склеивать все листы в один PDF |
| `AddBookmarks` | bool | `true` | Добавлять закладки по номерам листов |
| `TempDirectory` | string | `%TEMP%\\RevitBIMFusion\\PdfPrint` | Папка для временных файлов |
| `OutputDirectory` | string | `{RevitDir}\\Export\\03_PDF` | Папка для итогового PDF |
| `FileName` | string | `{RevitFileName}.pdf` | Шаблон имени итогового файла |
| `ContinueOnError` | bool | `true` | Продолжать при ошибке на листе |
| `AutoDetectSheetFormat` | bool | `true` | Авто-определение формата бумаги по размеру листа |
| `SheetSizeToleranceMm` | int | `5` | Допуск при сравнении размеров с ISO (мм) |
| `RetryCount` | int | `3` | Попыток проверки File.Exists |
| `RetryDelayMs` | int | `500` | Задержка между попытками (ms) |

---

## 5. PDFsharp — склейка и закладки

### 5.1. Библиотека

**PDFsharp** (MIT license) — легковесная .NET библиотека для работы с PDF.

**NuGet:** `PdfSharp` или `PDFsharp`  
**Версия:** последняя стабильная (6.x+). **Проверить совместимость с net47.**

**Важно:** PDFsharp **сохраняет оригинальные размеры страниц** при импорте — каждая страница из временного PDF остаётся со своим MediaBox. Это позволяет склеивать A4 и A3 в один PDF корректно.

### 5.2. Алгоритм склейки

```
PdfMerger.Merge(tempFiles[], outputPath, sheetNumbers[]):
  1. Создать PdfDocument outputDocument
  2. Для каждого tempFile: 
     a. OpenDocument(tempFile) — открыть временный PDF
     b. Для каждой страницы:
        i.  ImportPage(page) → добавить в outputDocument
        ii. Если AddBookmarks:
            - Добавить закладку "Лист {sheetNumbers[i]}"
  3. outputDocument.Save(outputPath)
  4. outputDocument.Close()
```

### 5.3. Формат закладок

- Текст: `"Лист {SheetNumber}"` (где `SheetNumber` — номер листа из Revit, строка)
- Иерархия: плоская (все закладки одного уровня) — для первой итерации
- Ссылка: каждая закладка указывает на соответствующую страницу в объединённом PDF

---

## 6. Обработка ошибок

### 6.1. Error Collection (как сейчас)

- Все ошибки собираются через `StringBuilder`
- Если `ContinueOnError = true`:
  - Ошибка на листе → логируем, добавляем в список → продолжаем
- Если `ContinueOnError = false`:
  - Ошибка на листе → немедленный return Failure
- После всех листов:
  - Если все листы упали → `Failure("Export failed: {N} sheets, all failed. {errorList}")`
  - Если часть листов упала → `Failure("Export partial: {N}/{M} sheets failed. {errorList}")`
  - Если ошибок нет → `Success(outputPath)`

### 6.2. File.Exists проверка

- После печати каждого листа:
  - `File.Exists(tempFile)` с bounded retry (`RetryCount` попыток по `RetryDelayMs`)
  - Если нет → поиск `{guid}*.pdf` по маске (принтер мог добавить суффикс `(1)`, `(2)`)
  - Если нет → поиск новых `.pdf` в `tempDir` по дате создания, взять последний
  - Если ничего → ошибка
- После склейки: `File.Exists(outputPath)` — финальная проверка

### 6.3. Ошибки по группам

| Ошибка | Причина | Обработка |
|--------|---------|-----------|
| Принтер не найден | `PrinterName` не совпадает с установленными | `CanExport = false`, `Failure("Printer not found")` |
| `GetPrintManager()` exception | Лист повреждён | Добавить в ошибки, продолжить со следующим |
| `PaperSize` не существует для формата | Принтер не поддерживает этот размер | Использовать DefaultPaperSize |
| `PrintDocument.Print()` exception | Принтер занят, нет прав, etc. | Retry 1 раз; ошибка → добавить в список |
| Файл не найден после печати | Принтер не создал файл | Fallback поиск + ошибка |
| Слишком много групп (>10) | Очень много нестандартных форматов | Предупреждение в лог |

---

## 7. Конфигурация (Configuration)

### 7.1. Механизм

Сейчас `appsettings.json` **не существует**. Нужно добавить:

- `RevitBIMFusion/appsettings.json` — `Copy to Output Directory` (для возможности редактирования пользователем)
- Загрузка через `Microsoft.Extensions.Configuration.Json`:
  ```csharp
  var config = new ConfigurationBuilder()
      .SetBasePath(AppDomain.CurrentDomain.BaseDirectory)
      .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
      .Build();
  ```
- При отсутствии файла — все настройки берутся по умолчанию (hardcoded defaults)

### 7.2. DI-регистрация

```csharp
var pdfConfig = config.GetSection("PdfExport").Get<PrinterPdfConfig>() 
    ?? new PrinterPdfConfig();
services.AddSingleton(pdfConfig);
```

---

## 8. Объём изменений

### 8.1. Удалить (полностью)

| Файл | Причина |
|------|---------|
| `ExportModule/Processors/PdfExportProcessor.cs` | Весь файл — использует `PDFExportOptions`, `doc.Export` |
| `ExportModule/Commands/PdfExportCommandHandler.cs` | Весь файл — обёртка над старым процессором |
| `RevitBIMFusion/Commands/Dispatched/PdfDispatchedCommand.cs` | Весь файл — dispatched command |
| `ExportRequest.UseColorForPdf` (свойство) | Заменяется `PdfExport.UseColor` в конфиге |
| `ExportRequest.StopOnFirstError` (свойство) | Заменяется `PdfExport.ContinueOnError` в конфиге |

### 8.2. Создать (новые файлы)

| Файл | Назначение |
|------|------------|
| `ExportModule/Processors/PrinterPdfExportProcessor.cs` | Новый процессор: группировка по форматам + печать + склейка |
| `ExportModule/Commands/PrinterPdfExportCommandHandler.cs` | Новый хендлер |
| `RevitBIMFusion/Commands/Dispatched/PrinterPdfDispatchedCommand.cs` | Новый dispatched command |
| `ExportModule/Infrastructure/PrintManager.cs` | Менеджер: PrintDocument, группировка, retry, File.Exists |
| `ExportModule/Infrastructure/SheetSizeDetector.cs` | Определение формата листа через GetPrintManager, маппинг ISO |
| `ExportModule/Infrastructure/PdfMerger.cs` | Склейка PDF через PDFsharp + закладки |
| `ExportModule/Infrastructure/PrinterPdfConfig.cs` | DTO настроек из конфига (все поля из таблицы выше) |
| `RevitBIMFusion/appsettings.json` | Файл конфигурации с секцией `PdfExport` |

### 8.3. Изменить (существующие файлы)

| Файл | Изменение |
|------|-----------|
| `ExportModule/ExportModuleModule.cs` | Заменить регистрации: PdfExportProcessor → PrinterPdfExportProcessor; PdfExportCommandHandler → PrinterPdfExportCommandHandler |
| `RevitBIMFusion/Infrastructure/Ui/RibbonPanelBuilder.cs` | Ссылка на `PrinterPdfDispatchedCommand` (без `#if !REVIT2019`) |
| `RevitBIMFusion/Infrastructure/Hosting/ServiceCollectionBuilder.cs` | Добавить загрузку `appsettings.json` + регистрацию `PrinterPdfConfig` |
| `ExportModule/Core/ExportRequest.cs` | Удалить `UseColorForPdf`, `StopOnFirstError` |
| `Directory.Packages.props` | Добавить `PDFsharp` |
| `ExportModule/ExportModule.csproj` | Добавить ссылку на `System.Drawing.Common` (для net8.0) |

### 8.4. Изменить (документация)

| Файл | Изменение |
|------|-----------|
| `ExportModule/ALGORITHM.md` | Полностью переписать PDF-секцию |
| `ExportModule/AGENTS.md` | Обновить структуру, поток и соглашения |
| `ROADMAP.md` | Добавить M2.6 milestone |
| `Docs/Architecture.md` | Обновить диаграмму ExportModule |
| `RevitBIMFusion/AGENTS.md` | Обновить dispatched commands |

---

## 9. Зависимости

### 9.1. Новые NuGet пакеты

| Пакет | Версия | Лицензия | Назначение |
|-------|--------|----------|------------|
| `PDFsharp` | 6.x | MIT | Склейка PDF, закладки |
| `Microsoft.Extensions.Configuration.Json` | 9.0.3 | MIT | Чтение appsettings.json |
| `System.Drawing.Common` | — | — | Уже есть в net8.0-windows; на net47/net48 встроен |

### 9.2. Старый код (удаляется)

- `PdfExportProcessor.cs` — весь файл
- `PdfExportCommandHandler.cs` — весь файл
- `PdfDispatchedCommand.cs` — весь файл
- `ExportRequest.UseColorForPdf` — свойство
- `ExportRequest.StopOnFirstError` — свойство

---

## 10. Условная компиляция

- Новый `PrinterPdfExportProcessor` **не требует** `#if !REVIT2019` — `System.Drawing.Printing` доступен на всех платформах
- **Кнопка PDF будет доступна на Revit 2019** — это новое поведение
- Совместимость:
  - `net47` (.NET Framework 4.7) — `System.Drawing.Printing` встроен ✅
  - `net48` (.NET Framework 4.8) — встроен ✅
  - `net8.0-windows` — через `System.Drawing.Common` ✅

---

## 11. Этапы реализации (неделя → минимальная версия)

### Итерация 1 (дни 1–2): Базовая инфраструктура

| Задача | Описание |
|--------|----------|
| 1.1 | Создать `PrinterPdfConfig` DTO |
| 1.2 | Создать `appsettings.json` + загрузка конфига |
| 1.3 | Создать `SheetSizeDetector` — определение формата листа через `GetPrintManager` |
| 1.4 | Создать `PrintManager` — базовая печать одного листа через `PrintDocument` |
| 1.5 | Добавить PDFsharp NuGet |

### Итерация 2 (дни 3–4): Группировка и склейка

| Задача | Описание |
|--------|----------|
| 2.1 | Группировка листов по формату ISO в `PrintManager` |
| 2.2 | Печать по группам: каждая группа со своим `PaperSize` |
| 2.3 | Создать `PdfMerger` — склейка + закладки |
| 2.4 | File.Exists проверки с bounded retry и fallback |

### Итерация 3 (дни 5–6): Процессор, команда, clean up

| Задача | Описание |
|--------|----------|
| 3.1 | Создать `PrinterPdfExportProcessor` — полная интеграция |
| 3.2 | Создать `PrinterPdfExportCommandHandler` + `PrinterPdfDispatchedCommand` |
| 3.3 | Обновить `ExportModuleModule.RegisterServices` |
| 3.4 | Обновить `RibbonPanelBuilder` (убрать `#if !REVIT2019`) |
| 3.5 | Удалить старый код (`PdfExportProcessor`, `PdfExportCommandHandler`, `PdfDispatchedCommand`) |
| 3.6 | Error collection — сбор ошибок per-sheet |

### Итерация 4 (день 7): Чистка и сборка

| Задача | Описание |
|--------|----------|
| 4.1 | CanExport — проверка наличия принтера |
| 4.2 | Удалить `UseColorForPdf`, `StopOnFirstError` из `ExportRequest` |
| 4.3 | Сборка на R19/R23/R26 — проверить совместимость |
| 4.4 | Обновить документацию (ALGORITHM.md, AGENTS.md, ROADMAP.md) |
| 4.5 | Удаление временных файлов после склейки |

---

## 12. Риски и компромиссы

| Риск | Вероятность | Влияние | Митигация |
|------|------------|---------|-----------|
| `GetPrintManager()` медленный на 500+ листов | Low | Low | Revit кэширует. Тест на реальном проекте. |
| Принтер не поддерживает смену PaperSize между группами | Low | Medium | Группы печатаются отдельными заданиями, а не в одном |
| PDFsharp несовместим с net47 | Medium | High | Проверить версию; альтернатива — `PdfPig` (Apache 2.0) |
| Принтер добавляет суффикс к имени файла | Medium | Medium | Fallback-поиск по маске `guid*.pdf` |
| Производительность: 500 листов → 500 вызовов GetPrintManager | Low | Low | ~500ms на 500 вызовов — приемлемо |
| WorkerBridge — печать в headless-режиме | Low | Low | `PrintDocument` работает без UI; `PrintToFile = true` |
| `System.Drawing.Common` конфликты на net8.0 | Low | Medium | `net8.0-windows` — поддерживается ✅ |

---

## 13. Acceptance Criteria

1. ✅ Кнопка PDF на риббоне запускает печать через виртуальный PDF-принтер
2. ✅ Каждый лист печатается во временный файл с уникальным GUID
3. ✅ Листы группируются по размеру (A4, A3, A2, A1, A0) — каждая группа со своим PaperSize
4. ✅ Все листы склеиваются в один PDF с сохранением разных форматов страниц
5. ✅ В итоговом PDF есть закладки по номерам листов (если `AddBookmarks = true`)
6. ✅ `File.Exists` проверяется после печати каждого листа (retry + fallback)
7. ✅ При ошибке на одном листе экспорт продолжается (если `ContinueOnError = true`)
8. ✅ Собирается список всех ошибок → `ExportResult.Failure(errors)`
9. ✅ Старый `PdfExportProcessor`, `PdfExportCommandHandler`, `PdfDispatchedCommand` удалены
10. ✅ Сборка проходит на R19 + R23 + R26
11. ✅ PDF доступен на Revit 2019 (без `#if !REVIT2019`)
12. ✅ CanExport проверяет наличие принтера по имени из конфига
13. ✅ `UseColorForPdf` и `StopOnFirstError` удалены из `ExportRequest`
14. ✅ `appsettings.json` создан и загружается через `ConfigurationBuilder`
15. ✅ Временные файлы удаляются после склейки

---

## 14. Глоссарий

| Термин | Описание |
|--------|----------|
| `PaperSize` | Формат бумаги (A4, A3, A2, A1, A0, Letter, Custom) |
| `ViewSheet.GetPrintManager()` | Revit API: получение PrintManager для определения размера листа |
| `SheetSizeDetector` | Класс: определение ISO формата листа через GetPrintManager + конвертация в мм |
| `Группировка по формату` | Листы группируются по размеру; каждая группа печатается с соответствующим PaperSize |
| `PrintManager` | Класс управления печатью: PrintDocument, группы, retry, File.Exists |
| `PdfMerger` | Класс склейки временных PDF через PDFsharp + закладки |
| `PrinterPdfConfig` | DTO настроек из appsettings.json |
| `PrinterPdfExportProcessor` | IExportProcessor — замена старому PdfExportProcessor |
| GUID-изоляция | Каждый временный PDF имеет уникальный GUID в имени |
