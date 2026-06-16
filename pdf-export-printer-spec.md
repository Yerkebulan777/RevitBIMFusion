# PDF Export — Virtual Printer Spec

> **Статус:** Draft v2  
> **Дата:** 2026-06-16  
> **Приоритет:** 🔴 Срочно (минимальная реализация — неделя)

---

## 1. Проблема

Текущий `PdfExportProcessor` использует внутренний PDF-экспорт Revit API (`PDFExportOptions`, `doc.Export`). Это приводит к проблеме при параллельном экспорте из нескольких процессов Revit: листы из проекта A попадают в проект B (перекрестное загрязнение). Виртуальный принтер неправильно обрабатывает одновременные задания из разных процессов.

**Корневая причина:** Очередь виртуального принтера не изолирует задания от разных процессов Revit.

**Решение:** Полностью отказаться от `doc.Export` с `PDFExportOptions`. Вместо этого:
- Каждый лист печатать отдельно через Windows Print API (`System.Drawing.Printing.PrintDocument`) на **PDFCreator (pdfforge)** — виртуальный PDF-принтер с программным управлением через COM/.NET API
- Каждый лист → временный PDF-файл с уникальным именем (GUID) → склейка в итоговый PDF через PDFsharp
- **Печать полностью фоновая** — ни одного диалога или окна, пользователь не видит процесса печати

---

## 2. Виртуальный PDF-принтер: PDFCreator

### 2.1. Почему PDFCreator

| Критерий | PDFCreator | PDF24 Creator | BullZip | MS Print to PDF |
|----------|-----------|---------------|---------|-----------------|
| **COM/.NET API** | ✅ Богатый COM-интерфейс | ⚠️ Только Registry + DocTool CLI | ✅ COM/.NET API | ❌ Нет |
| **Autosave (без диалогов)** | ✅ Профиль Autosave | ⚠️ Через Output Profiles | — | ❌ Всегда диалог |
| **Качество настройки** | ✅ DPI, цвет, сжатие, имя файла | ⚠️ Через профили | ✅ | ❌ |
| **Лицензия** | ✅ Бесплатно (open source, AGPL) | ✅ Бесплатно | ⚠️ До 10 пользователей | ✅ Встроен |
| **Тихая установка** | ✅ `/VERYSILENT /NORESTART` | ✅ | ✅ | Не требуется |

**PDFCreator** — единственный бесплатный виртуальный PDF-принтер с полноценным COM/.NET API, позволяющий **программно** задавать все параметры печати (имя файла, качество, цвет, DPI) без диалогов с пользователем.

### 1.1. Фоновая печать (критическое требование)

**Вся печать выполняется ПОЛНОСТЬЮ В ФОНЕ** — ни одного диалогового окна, окна сохранения, окна прогресса или интерактивного вмешательства пользователя.

- Пользователь нажимает кнопку PDF → экспорт начинается → через N секунд появляется результат (успех/ошибка)
- В процессе печати **ничего не показывается**: ни `PrintDialog`, ни `SaveFileDialog`, ни окно выбора принтера, ни прогресс-бар PDFCreator
- Для Revit это означает: `TransactionMode.ReadOnly`, UI-поток не блокируется модальными окнами
- Для PDFCreator: обязателен режим **Autosave** + отключение всех всплывающих окон (`SuppressDialogs`, `HideProgressWindow`)
- Для WorkerBridge (Telegram Bot): печать должна работать без графической сессии Windows (Session 0 isolation)

**Если принтер показывает хотя бы одно диалоговое окно — это баг.**

### 2.2. Установка

PDFCreator **не встраивается** в инсталлятор плагина. Пользователь устанавливает его самостоятельно. Плагин:
- Проверяет наличие PDFCreator через `CanExport()` (поиск принтера по имени)
- Если принтер не найден — предупреждает в логе и возвращает `CanExport = false`
- `PrinterName` настраивается в `appsettings.json` (по умолчанию `"PDFCreator"`)

**Инструкция для пользователя:** скачать и установить PDFCreator с [официального сайта](https://www.pdfforge.org/pdfcreator/download) (бесплатно).

### 2.3. PDFCreator COM API — ключевые возможности

PDFCreator предоставляет COM-интерфейс, доступный из C# через `PDFCreator.ComWrapper.dll`:

```csharp
// Инициализация PDFCreator
dynamic pdfCreator = Activator.CreateInstance(Type.GetTypeFromProgID("PDFCreator.JobQueue"));
pdfCreator.Initialize();

// Настройка профиля Autosave (без диалогов)
pdfCreator.SetProfileSetting("UseAutosave", "1");
pdfCreator.SetProfileSetting("TargetDirectory", @"C:\temp\pdf");
pdfCreator.SetProfileSetting("FileNameTemplate", "<Guid>");

// Настройки качества
pdfCreator.SetProfileSetting("PdfSettings.CompressColorAndGray.Compression", "JpegHigh");
pdfCreator.SetProfileSetting("PdfSettings.CompressColorAndGray.JpegCompressionFactor", "85");
pdfCreator.SetProfileSetting("PdfSettings.CompressColorAndGray.Resample", "1");
pdfCreator.SetProfileSetting("PdfSettings.CompressColorAndGray.Dpi", "300");
pdfCreator.SetProfileSetting("PdfSettings.CompressColorAndGray.ImageResolution", "300");

// Цветность
pdfCreator.SetProfileSetting("PdfSettings.OutputFormat", "Pdf"); // или "PdfX"
pdfCreator.SetProfileSetting("PdfSettings.ColorModel", "rgb"); // или "cmyk", "gray"

// Запуск ожидания задания
pdfCreator.WaitForJob(30); // таймаут 30 секунд
```

**Параметры, доступные через COM API:**

| Параметр | Значения | Описание |
|----------|----------|----------|
| `UseAutosave` | `"0"` / `"1"` | Режим автосохранения (без диалогов) |
| `TargetDirectory` | путь | Папка для выходных PDF |
| `FileNameTemplate` | шаблон | Шаблон имени файла (`<Guid>`, `<Title>`, `<DateTime:yyyyMMdd>`) |
| `PdfSettings.OutputFormat` | `"Pdf"`, `"PdfA"`, `"PdfX"` | Формат PDF |
| `PdfSettings.ColorModel` | `"rgb"`, `"cmyk"`, `"gray"` | Цветовая модель |
| `PdfSettings.CompressColorAndGray.Compression` | `"JpegHigh"`, `"JpegMedium"`, `"JpegLow"`, `"Zip"` | Тип сжатия |
| `PdfSettings.CompressColorAndGray.Dpi` | число (e.g. `"300"`) | DPI |
| `PdfSettings.CompressColorAndGray.ImageResolution` | число | Разрешение изображений |
| `PdfSettings.PageOrientation` | `"portrait"`, `"landscape"`, `"auto"` | Ориентация |
| `PdfSettings.PageSize` | `"A4"`, `"A3"`, `"Letter"`, `"Default"` | Формат бумаги |

> **Важно:** COM-интерфейс требует .NET Desktop Runtime. На `net8.0-windows` — доступен, на `net47`/`net48` — доступен. Регистрация COM: `SetupHelper.exe /ComInterface=Register` (выполняется при установке PDFCreator).

---

## 3. Объём изменений

### 3.1. Удалить (полностью)

| Файл | Причина |
|------|---------|
| `ExportModule/Processors/PdfExportProcessor.cs` | Весь файл — использует `PDFExportOptions`, `doc.Export` |
| `ExportModule/Commands/PdfExportCommandHandler.cs` | Весь файл — обёртка над старым процессором |
| `RevitBIMFusion/Commands/Dispatched/PdfDispatchedCommand.cs` | Весь файл — dispatched command для старого хендлера |
| `ExportRequest.UseColorForPdf` (свойство) | Старое поле, заменяется конфигом |
| `ExportRequest.StopOnFirstError` (свойство) | Старое поле, больше не нужно |
| `ExportType.Pdf` (удалить из enum) | Если не используется больше нигде, кроме удаляемого кода |

### 3.2. Создать (новые файлы)

| Файл | Назначение |
|------|------------|
| `ExportModule/Processors/PrinterPdfExportProcessor.cs` | Новый процессор: печать через PDFCreator + склейка |
| `ExportModule/Commands/PrinterPdfExportCommandHandler.cs` | Новый хендлер |
| `ExportModule/Infrastructure/PrintManager.cs` | Менеджер печати: отправка листа на PDFCreator через PrintDocument, настройка параметров через COM API |
| `ExportModule/Infrastructure/PdfMerger.cs` | Склейка PDF через PDFsharp, добавление закладок |
| `ExportModule/Infrastructure/PrinterPdfConfig.cs` | DTO для настроек принтера из конфига |
| `ExportModule/Infrastructure/PdfCreatorComWrapper.cs` | Обёртка над COM-интерфейсом PDFCreator: инициализация, настройка профиля, ожидание задания |

### 3.3. Изменить (существующие файлы)

| Файл | Изменение |
|------|-----------|
| `ExportModule/ExportModuleModule.cs` | Заменить регистрацию `PdfExportProcessor` → `PrinterPdfExportProcessor`; убрать `PdfExportCommandHandler` → добавить `PrinterPdfExportCommandHandler` |
| `RevitBIMFusion/Infrastructure/Ui/RibbonPanelBuilder.cs` | Ссылка на `PdfDispatchedCommand` → `PrinterPdfDispatchedCommand` |
| `RevitBIMFusion/Infrastructure/Hosting/ServiceCollectionBuilder.cs` | Загружать `appsettings.json` |
| `ExportModule/Core/ExportRequest.cs` | Удалить `UseColorForPdf`, `StopOnFirstError` |
| `ExportModule/Core/IExportProcessor.cs` | Удалить `ExportType.Pdf` из enum (проверить, используется ли в BimTaskExecutor) |
| `Directory.Packages.props` | Добавить `PDFsharp` NuGet |
| `ExportModule/ExportModule.csproj` | Добавить `Reference` к `PDFCreator.ComWrapper.dll` (или COM interop) |

### 3.4. Создать (конфигурация)

| Файл | Назначение |
|------|------------|
| `RevitBIMFusion/appsettings.json` | Файл конфигурации с секцией `PdfExport` |
| `RevitBIMFusion/appsettings.Development.json` | (Опционально) dev-переопределения |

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
            ├─ Создание PrintManager
            └─ PrintManager.PrintSheets(sheets, config) → ExportResult

PrintManager.PrintSheets(sheets, config):
  ├─ Инициализация PdfCreatorComWrapper (COM-соединение)
  ├─ Настройка профиля Autosave через COM API:
  │    ├─ UseAutosave = 1
  │    ├─ TargetDirectory = tempDir
  │    ├─ FileNameTemplate = <Guid>
  │    ├─ ColorModel = rgb/gray (из конфига)
  │    └─ Dpi = из конфига
  │
  ├─ Для каждого листа:
  │    ├─ GUID = Guid.NewGuid()
  │    ├─ tempFile = Path.Combine(tempDir, $"{GUID}.pdf")
  │    ├─ Настройка PrintDocument: printerName = "PDFCreator"
  │    ├─ Печать листа через PrintDocument.Print()
  │    │    └─ PDFCreator перехватывает задание → Autosave → tempDir/{GUID}.pdf
  │    ├─ File.Exists(tempFile) — bounded retry (3×500ms)
  │    ├─ Fallback: поиск {GUID}*.pdf по маске
  │    └─ Сбор ошибок: если ошибка → продолжаем со следующим
  │
  ├─ Закрытие PdfCreatorComWrapper
  ├─ Если все листы упали → ExportResult.Failure
  ├─ Создание PdfMerger
  ├─ PdfMerger.Merge(tempFiles, outputPath, sheetNumbers) → итоговый PDF
  │    └─ PDFsharp: склейка + закладки "Лист {SheetNumber}"
  ├─ Удаление временных файлов
  ├─ File.Exists(outputPath) — финальная проверка
  └─ ExportResult.Success(outputPath)
```

### 4.2. PdfCreatorComWrapper — управление PDFCreator через COM

```csharp
public class PdfCreatorComWrapper : IDisposable
{
    private dynamic? _jobQueue;

    public void Initialize()
    {
        // Создание COM-объекта PDFCreator.JobQueue
        Type? type = Type.GetTypeFromProgID("PDFCreator.JobQueue");
        if (type == null)
            throw new InvalidOperationException("PDFCreator not installed. COM interface not found.");
        
        _jobQueue = Activator.CreateInstance(type);
        _jobQueue.Initialize();
        _jobQueue.Clear();
    }

    public void ConfigureAutosave(AutosaveSettings settings)
    {
        _jobQueue.SetProfileSetting("UseAutosave", "1");
        _jobQueue.SetProfileSetting("TargetDirectory", settings.TempDirectory);
        _jobQueue.SetProfileSetting("FileNameTemplate", settings.FileNameTemplate);
        _jobQueue.SetProfileSetting("PdfSettings.ColorModel", settings.ColorModel);
        _jobQueue.SetProfileSetting("PdfSettings.CompressColorAndGray.Dpi", settings.Dpi.ToString());
        _jobQueue.SetProfileSetting("PdfSettings.CompressColorAndGray.ImageResolution", settings.Dpi.ToString());
        _jobQueue.SetProfileSetting("PdfSettings.PageOrientation", settings.PageOrientation);
        _jobQueue.SetProfileSetting("PdfSettings.PageSize", settings.PageSize);
    }

    public void WaitForJob(int timeoutSeconds)
    {
        _jobQueue?.WaitForJob(timeoutSeconds);
    }

    public void Dispose()
    {
        _jobQueue?.ReleaseComObject();
    }
}
```

### 4.3. Изоляция параллельных процессов

- Каждый лист печатается во **временную папку с уникальным GUID в имени файла**
- Разные процессы Revit пишут в разные временные файлы (разные GUID)
- PDFCreator обрабатывает задания последовательно, каждое — в свой файл (GUID)
- **Риск:** PDFCreator может добавить суффикс к имени (`{GUID} (1).pdf`). Fallback: поиск по маске `{guid}*.pdf`

### 4.4. Настройки конфига (appsettings.json)

```json
{
  "PdfExport": {
    "PrinterName": "PDFCreator",
    "AutosaveDirectory": "%TEMP%\\RevitBIMFusion\\PdfPrint",
    "OutputDirectory": "{RevitDir}\\Export\\03_PDF",
    "FileName": "{RevitFileName}.pdf",
    "UseColor": true,
    "PaperFormat": "A4",
    "Orientation": "Auto",
    "Dpi": 300,
    "Compression": "JpegHigh",
    "MergeToOnePdf": true,
    "AddBookmarks": true,
    "TempDirectory": "%TEMP%\\RevitBIMFusion\\PdfPrint",
    "SheetNumberFormat": "Лист {0}",
    "ContinueOnError": true,
    "ComTimeoutSeconds": 60,
    "AvailablePrinters": ["PDFCreator", "PDF24 Creator", "Microsoft Print to PDF"]
  }
}
```

**Поля конфига:**

| Поле | Тип | Default | Описание |
|------|-----|---------|----------|
| `PrinterName` | string | `"PDFCreator"` | Имя виртуального PDF-принтера |
| `UseColor` | bool | `true` | Цветная (`true`) или ч/б (`"gray"`) |
| `PaperFormat` | string | `"A4"` | Формат бумаги (A4, A3, Letter, Default) |
| `Orientation` | string | `"Auto"` | Ориентация (Auto, Portrait, Landscape) |
| `Dpi` | int | `300` | DPI |
| `Compression` | string | `"JpegHigh"` | Сжатие (JpegHigh, JpegMedium, JpegLow, Zip) |
| `MergeToOnePdf` | bool | `true` | Склеивать все листы в один PDF |
| `AddBookmarks` | bool | `true` | Добавлять закладки по номерам листов |
| `TempDirectory` | string | `%TEMP%\\RevitBIMFusion\\PdfPrint` | Папка для временных файлов |
| `ContinueOnError` | bool | `true` | Продолжать при ошибке |
| `ComTimeoutSeconds` | int | `60` | Таймаут ожидания COM-задания PDFCreator |
| `AvailablePrinters` | string[] | `["PDFCreator"]` | Список допустимых принтеров для CanExport |

---

## 5. PDFsharp — склейка и закладки

### 5.1. Библиотека

**PDFsharp** (MIT license) — легковесная .NET библиотека для работы с PDF.

**NuGet:** `PdfSharp` или `PDFsharp`  
**Версия:** последняя стабильная (6.x+). **Проверить совместимость с net47.**

### 5.2. Алгоритм склейки

```
PdfMerger.Merge(tempFiles[], outputPath, sheetNumbers[]):
  1. Создать PdfDocument outputDocument
  2. Для каждого tempFile: 
     a. OpenDocument(tempFile) — открыть временный PDF
     b. Для каждой страницы:
        i.  CopyPage(page) → в outputDocument
        ii. Если AddBookmarks:
            - Добавить закладку с текстом "Лист {sheetNumbers[i]}"
  3. outputDocument.Save(outputPath)
  4. outputDocument.Close()
```

### 5.3. Формат закладок

- Текст: `"Лист {SheetNumber}"` (где `SheetNumber` — номер листа из Revit)
- Иерархия: плоская (все закладки одного уровня) — для первой итерации
- Ссылка: каждая закладка указывает на соответствующую страницу в объединённом PDF

---

## 6. Обработка ошибок

### 6.1. Error Collection

- Все ошибки собираются через `StringBuilder`
- Если `ContinueOnError = true`:
  - Ошибка на листе → логируем, добавляем в список → продолжаем
- Если `ContinueOnError = false`:
  - Ошибка на листе → немедленный return Failure
- После всех листов:
  - Все упали → `Failure("Export failed: {N} sheets, all failed. {errorList}")`
  - Часть упала → `Failure("Export partial: {N}/{M} sheets failed. {errorList}")`
  - Без ошибок → `Success(outputPath)`

### 6.2. File.Exists проверка

- После печати каждого листа: `File.Exists(tempFile)` с bounded retry (3 попытки по 500ms)
- Fallback: поиск `{guid}*.pdf` по маске (суффиксы `(1)`, `(2)`)
- Если найден не тот файл — поиск новых `.pdf` в `tempDir` по дате
- После склейки: `File.Exists(outputPath)` — финальная проверка

### 6.3. PDFCreator-specific ошибки

| Ошибка | Причина | Обработка |
|--------|---------|-----------|
| `Type.GetTypeFromProgID("PDFCreator.JobQueue") == null` | PDFCreator не установлен | `CanExport = false`, `Failure("PDFCreator not installed")` |
| COM Exception при `Initialize()` | PDFCreator не запущен или битая установка | Лог + Failure |
| `WaitForJob` timeout | Задание не обработано за `ComTimeoutSeconds` | Retry 1 раз; если снова → ошибка |
| Файл не найден после печати | Принтер не создал файл | Fallback поиск + ошибка |
| COM `ReleaseComObject` не вызывается | Утечка COM-объекта | `try/finally` в `Dispose()` |

---

## 7. PDFCreator: установка и проверка

### 7.1. CanExport — проверка наличия PDFCreator

```csharp
public override bool CanExport(UIDocument uidoc)
{
    if (!base.CanExport(uidoc))
        return false;

    try
    {
        Type? type = Type.GetTypeFromProgID("PDFCreator.JobQueue", throwOnError: false);
        if (type == null)
        {
            logger.LogWarning("PDFCreator not found - COM interface PDFCreator.JobQueue not registered");
            return false;
        }
        return true;
    }
    catch (Exception ex)
    {
        logger.LogWarning(ex, "Failed to check PDFCreator availability");
        return false;
    }
}
```

### 7.2. Инструкция для пользователя

1. Скачать PDFCreator с [pdfforge.org](https://www.pdfforge.org/pdfcreator/download)
2. Установить (бесплатно, для личного и коммерческого использования)
3. Убедиться, что принтер `"PDFCreator"` появился в списке принтеров Windows
4. Запустить Revit — кнопка PDF станет активной

---

## 8. Конфигурация (Configuration)

### 8.1. Механизм

Сейчас `appsettings.json` **не существует**. Нужно добавить:

- `RevitBIMFusion/appsettings.json` — `Copy to Output Directory` или `EmbeddedResource`
- Загрузка через `Microsoft.Extensions.Configuration.Json`:
  ```csharp
  var config = new ConfigurationBuilder()
      .SetBasePath(AppDomain.CurrentDomain.BaseDirectory)
      .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
      .Build();
  ```
- При отсутствии файла — все настройки берутся по умолчанию (hardcoded defaults)

### 8.2. DI-регистрация

```csharp
var pdfConfig = config.GetSection("PdfExport").Get<PrinterPdfConfig>() 
    ?? new PrinterPdfConfig();
services.AddSingleton(pdfConfig);
```

---

## 9. Зависимости

### 9.1. Новые NuGet пакеты

| Пакет | Версия | Лицензия | Назначение |
|-------|--------|----------|------------|
| `PDFsharp` | 6.x | MIT | Склейка PDF, закладки |
| `Microsoft.Extensions.Configuration.Json` | 9.0.3 | MIT | Чтение appsettings.json |

### 9.2. Внешние зависимости (не NuGet)

| Зависимость | Версия | Лицензия | Назначение |
|-------------|--------|----------|------------|
| **PDFCreator** от pdfforge | 5.x+ | AGPL (бесплатно) | Виртуальный PDF-принтер с COM API |
| `PDFCreator.ComWrapper.dll` | из установки PDFCreator | — | .NET обёртка COM-интерфейса (опционально — можно через `dynamic`) |
| `System.Drawing.Common` (net8.0) | встроен | — | PrintDocument на net8.0-windows |

### 9.3. Удаляемые зависимости (из старого кода)

- Ничего не удаляется — `PDFExportOptions` это часть Revit API, а не NuGet

---

## 10. Условная компиляция

- Новый `PrinterPdfExportProcessor` **не требует** `#if !REVIT2019` — печать через `PrintDocument` и COM доступны на всех .NET версиях, включая net47 (Revit 2019)
- **Кнопка PDF будет доступна на Revit 2019** — это новое поведение (раньше не было)
- Совместимость:
  - `net47` (.NET Framework 4.7) — `System.Drawing.Printing` + COM встроены ✅
  - `net48` (.NET Framework 4.8) — встроены ✅
  - `net8.0-windows` — через `System.Drawing.Common` (Windows-only) ✅

---

## 11. Этапы реализации (неделя → минимальная версия)

### Итерация 1A (дни 1–2): PDFCreator COM-интеграция

| Задача | Описание |
|--------|----------|
| 1.1 | Создать `PrinterPdfConfig` DTO с полями (PrinterName, UseColor, Dpi, Compression и т.д.) |
| 1.2 | Создать `PdfCreatorComWrapper` — обёртка COM-интерфейса PDFCreator |
| 1.3 | Создать `appsettings.json` с секцией `PdfExport` |
| 1.4 | Загружать конфиг в `ServiceCollectionBuilder.Build()` |
| 1.5 | Создать `PrintManager` — интеграция: PrintDocument → PDFCreator → Autosave |

### Итерация 1B (дни 3–4): Процессор и команда

| Задача | Описание |
|--------|----------|
| 2.1 | Создать `PrinterPdfExportProcessor` — IExportProcessor: печать, error collection, File.Exists |
| 2.2 | Создать `PrinterPdfExportCommandHandler` + `PrinterPdfDispatchedCommand` |
| 2.3 | Обновить `ExportModuleModule.RegisterServices` и `RibbonPanelBuilder` |
| 2.4 | Удалить старый код (`PdfExportProcessor`, `PdfExportCommandHandler`, `PdfDispatchedCommand`) |
| 2.5 | Проверить `CanExport` — обнаружение PDFCreator через COM |

### Итерация 2 (дни 5–6): Склейка, закладки, ошибки

| Задача | Описание |
|--------|----------|
| 3.1 | Добавить PDFsharp NuGet |
| 3.2 | Создать `PdfMerger` — склейка + закладки |
| 3.3 | Интегрировать `PdfMerger` в `PrinterPdfExportProcessor` |
| 3.4 | Error collection + Fallback для имени файла (поиск по маске) |
| 3.5 | File.Exists проверки с bounded retry |

### Итерация 3 (день 7): Чистка и сборка

| Задача | Описание |
|--------|----------|
| 4.1 | Удалить `UseColorForPdf`, `StopOnFirstError` из `ExportRequest` |
| 4.2 | Проверить `ExportType.Pdf` — удалить из enum если безопасно |
| 4.3 | Сборка на R19/R23/R26 — проверить совместимость COM + PrintDocument |
| 4.4 | Удаление временных файлов после склейки |

---

## 12. Риски и компромиссы

| Риск | Вероятность | Влияние | Митигация |
|------|------------|---------|-----------|
| PDFCreator не установлен | Medium | Medium | CanExport проверяет COM-интерфейс; инструкция пользователю |
| PDFCreator COM не зарегистрирован | Medium | Medium | `SetupHelper.exe /ComInterface=Register` |
| COM на net47/net48 — утечки | Medium | Medium | `try/finally` + `Marshal.ReleaseComObject` |
| PDFCreator Autosave не отрабатывает | Low | Medium | WaitForJob с таймаутом; fallback поиск файла |
| PDFsharp несовместим с net47 | Medium | High | Проверить версию; альтернатива — `PdfPig` (Apache 2.0) |
| Производительность: 500 листов → 500 COM-вызовов | Low | Medium | Временные файлы в `%TEMP%`; склейка после всех листов |
| WorkerBridge — COM в headless-режиме | Low | Low | PDFCreator работает без UI в Autosave режиме |
| Принтер создаёт файл под другим именем | Medium | Medium | Fallback-поиск `guid*.pdf` + поиск новых файлов в папке |

---

## 13. Acceptance Criteria

1. ✅ Кнопка PDF на риббоне запускает печать через PDFCreator
2. ✅ Каждый лист печатается во временный файл с уникальным GUID
3. ✅ Все листы склеиваются в один PDF (если `MergeToOnePdf = true`)
4. ✅ В итоговом PDF есть закладки по номерам листов (если `AddBookmarks = true`)
5. ✅ `File.Exists` проверяется после печати каждого листа и после склейки
6. ✅ При ошибке на одном листе экспорт продолжается (если `ContinueOnError = true`)
7. ✅ Собирается список всех ошибок → `ExportResult.Failure(errors)`
8. ✅ Старый код `PdfExportProcessor` удалён
9. ✅ Сборка проходит на R19 + R23 + R26
10. ✅ Экспорт работает через WorkerBridge (headless)
11. ✅ `UseColorForPdf` и `StopOnFirstError` удалены из `ExportRequest`
12. ✅ PDFCreator обнаружен → CanExport = true; не обнаружен → false + лог
13. ✅ PDF доступен на Revit 2019 (без `#if !REVIT2019`)
14. ✅ PDFCreator COM-объект корректно освобождается (нет утечки)

---

## 14. Глоссарий

| Термин | Описание |
|--------|----------|
| `PDFCreator (pdfforge)` | Бесплатный виртуальный PDF-принтер с COM-API для программного управления |
| `PDFCreator.ComWrapper.dll` | .NET обёртка COM-интерфейса PDFCreator (из установки) |
| `PdfCreatorComWrapper` | C# класс-обёртка для работы с PDFCreator через COM |
| `PrintManager` | Класс для управления печатью: вызов PdfCreatorComWrapper, контроль имени файла, retry |
| `PdfMerger` | Класс для склейки временных PDF и добавления закладок через PDFsharp |
| `PrinterPdfConfig` | DTO с настройками принтера из appsettings.json |
| `PrinterPdfExportProcessor` | Новый IExportProcessor — замена старому PdfExportProcessor |
| `Autosave` | Режим PDFCreator: печать в файл без диалогов, по настроенному шаблону имени |
| GUID-изоляция | Каждый временный PDF имеет уникальный GUID в имени, чтобы параллельные процессы не пересекались |
