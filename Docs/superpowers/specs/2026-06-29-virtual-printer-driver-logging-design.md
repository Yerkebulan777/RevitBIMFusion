# Дизайн: наблюдаемость выбора и настройки виртуального PDF-принтера

**Дата:** 2026-06-29
**Статус:** Approved (на утверждение пользователем)

## Контекст и проблема

Виртуальный принтер — критическая точка PDF-экспорта: если драйвер выбран не тот, не настроен на headless-режим, autosave отключён или папка вывода ведёт мимо temp — листы печатаются не туда или не печатаются вовсе. Сейчас лог не доказывает правильность настройки драйвера. Задача — общая наблюдаемость: чтобы лог **всегда** чётко показывал, что правильный драйвер выбран в системе и в Revit и правильно настроен.

## Текущее состояние логирования

| Место | Логируется сейчас | Уровень |
|---|---|---|
| `VirtualPrinterQueue.TryAcquire` — список установленных | `Installed virtual printers: ...` | INF |
| `VirtualPrinterQueue.TryAcquire` — выбор | `Selected virtual PDF printer: PDF24; Revit PID=12345` | INF |
| `VirtualPrinterQueue` — ни одного не установлено | `No supported virtual PDF printer installed` | ERR |
| `PrintSettingsManager.EnsureSelected` — смена драйвера | `Print driver switched to PDF24` | INF |
| `PrintSettingsManager.EnsureSelected` — уже выбран | **ранний `return`, тишина** | — |
| `PrinterPdfProcessor.SetupPrintManager` | `PrintManager ready: driver=PDF24, PrintToFile=True` | INF |
| `Pdf24/PdfCreator.Initialize` | **ничего** | — |
| `PrintSettingsManager.SetColorMode` | **ничего** | — |
| `PaperSizeManager` / `SetupPrintSetting` — формат бумаги | `Print setting: ...` | DBG |
| `VirtualPrinterBase.IsInstalled` | только bool | — |

Пробелы: настройка реестра драйвера вслепую, ранний `return` в `EnsureSelected`, цветность, отсутствие доказательства в `IsInstalled`.

## Решение

Уровень детализации: **доказательства на INF**, технические детали в DBG. Без обратной проверки состояния (read-back) — доверяем успеху записи `SetValue` / `SelectNewPrintDriver`; если они падают, исключение летит как раньше.

### Принципы

1. **Доказательство живёт рядом с конфигурацией.** Логируем там, где принимается решение / применяется настройка, а не в одном месте «сборщика».
2. **Логгер в базе принтеров.** `VirtualPrinterBase` получает `ILogger<VirtualPrinterBase>` через `LoggerFactory.CreateLogger<VirtualPrinterBase>()` — тот же паттерн, что в `VirtualPrinterQueue`. Наследники получают доступ к защищённому полю. Публичный контракт не меняется, DI не затрагивается.
3. **Специфика настройки — в наследниках.** Только `Pdf24`/`PdfCreator` знают, какие ключи реестра значимы для headless-экспорта (профиль, autosave, диалоги, шаблон имени). Поэтому INF-строку с деталями формирует каждый наследник.

## Изменения

### 1. `VirtualPrinterBase` — общий логгер

Добавить защищённое поле:

```csharp
protected readonly ILogger Logger =
    LoggerFactory.CreateLogger<VirtualPrinterBase>();
```

Категория одна (`VirtualPrinterBase`) — чтобы оба принтера писали в один раздел лога. Наследники используют его напрямую.

### 2. `Pdf24VirtualPrinter.Initialize` — лог настройки (новое INF)

Сразу после записи ключей реестра:

```csharp
Logger.LogInformation(
    "Configured {Printer} for headless export: outputDir={Dir}, autosave=on, " +
    "profile={Profile}, filenameTemplate={Tpl}, dialogs=off, overwrite=on",
    VirtualPrinterName, outputDirectory, "default/medium", "$fileName");
```

### 3. `PdfCreatorVirtualPrinter.Initialize` — лог настройки (новое INF)

```csharp
Logger.LogInformation(
    "Configured {Printer} for headless export: outputDir={Dir}, autosave=on, " +
    "filenameTemplate={Tpl}, dialogs=off, openViewer=off, overwrite=on",
    VirtualPrinterName, outputDirectory, "<InputFilename>");
```

### 4. `PrintSettingsManager.EnsureSelected` — ранний `return` (исправление тишины)

Сейчас, если драйвер уже выбран, метод молча выходит. Добавить INF, чтобы отличить от «не проверяли»:

```csharp
if (printManager.PrinterName.Equals(printerName, StringComparison.OrdinalIgnoreCase))
{
    _logger.LogInformation("Print driver already selected: {Printer}", printerName);
    return;
}
```

### 5. `PrintSettingsManager.SetColorMode` — цветность (новое INF)

```csharp
ColorDepthType depth = isColorEnabled ? ColorDepthType.Color : ColorDepthType.BlackLine;
printSetting.PrintParameters.ColorDepth = depth;
...
_logger.LogInformation("Color mode set: {Mode}", depth);
```

## Что НЕ меняется

- **Read-back не добавляется.** Решение пользователя — доверять записи. Если `SetValue` проходит без исключения, логируем успех.
- **`IsInstalled()` не получает INF-логирования.** Список установленных принтеров уже логируется в `VirtualPrinterQueue` — дублировать на INF нет смысла. (Опционально: DBG для трассировки проверки конкретного принтера — на усмотрение при реализации, в границы дизайна не входит.)
- **Формат бумаги** остаётся на DBG — это групповая настройка, не драйвер.
- **Исключения** летят как раньше; новых типов ошибок не появляется.

## Охват файлов

| Файл | Изменение |
|---|---|
| `ExportModule/Infrastructure/Printers/VirtualPrinterBase.cs` | + общий `ILogger` |
| `ExportModule/Infrastructure/Printers/Pdf24VirtualPrinter.cs` | + INF в `Initialize` |
| `ExportModule/Infrastructure/Printers/PdfCreatorVirtualPrinter.cs` | + INF в `Initialize` |
| `ExportModule/Infrastructure/PrintSettingsManager.cs` | + INF в `EnsureSelected` (early-return), `SetColorMode` |

## Ожидаемый фрагмент лога (INF-уровень)

```
INF VirtualPrinterQueue: Installed virtual printers: PDF24, PDFCreator
INF VirtualPrinterQueue: Selected virtual PDF printer: PDF24; Revit PID=12345
INF VirtualPrinterBase: Configured PDF24 for headless export: outputDir=.../temp, autosave=on, profile=default/medium, filenameTemplate=$fileName, dialogs=off, overwrite=on
INF PrintSettingsManager: Print driver switched to PDF24
INF PrinterPdfProcessor: PrintManager ready: driver=PDF24, PrintToFile=True
INF PrintSettingsManager: Color mode set: BlackLine
```

Если драйвер уже был выбран — вместо `Print driver switched` появится `Print driver already selected: PDF24`. Если ни один не установлен — как раньше, ERR в очереди.

## Тестирование

Изменения чисто логирующие — не меняют поведение. Проверка:
1. Сборка проходит для всех трёх целевых фреймворков (`net47`, `net48`, `net8.0-windows7.0`).
2. Ручной прогон PDF-экспорта: в `RevitBIMFusion.log` присутствуют все новые INF-строки в ожидаемом порядке.
3. Случай «драйвер уже выбран» (повторный экспорт без перезапуска Revit): логируем `already selected`, а не молчание.

## Риски

- **Низкие.** Добавляются только лог-вызовы; потока выполнения, исключений и публичного контракта это не касается.
- Импакт-анализ GitNexus будет проведён перед каждым изменением символа согласно AGENTS.md.
