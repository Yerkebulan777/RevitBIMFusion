# Export Pipeline Stability & Performance Analysis

**TODO #19 — Анализ стабильности и производительности пайплайна экспорта**

## 1. Память (Revit)

### Текущие утечки
- **COM-объекты:** `FilteredElementCollector` не везде обёрнут в `using`. 
  - `NwcViewService.ConfigureView` (строка ~133) использует `using FilteredElementCollector` через `doc.CollectElements()` — корректно.
  - `ViewHelper.Get3dView` — использует `doc.CollectElements().OfClass<View3D>()` — корректно (fluent API возвращает `FilteredElementCollector`).
  - `SolidHelper.GetSolid`, `GetFaces`, `ComputeInstanceCentroid` — используют `using GeometryElement` — ✅.
  - **Риск:** `FilteredElementCollector` не реализует `IDisposable` во всех версиях Revit API — в R19 `FilteredElementCollector` может не иметь `Dispose`. На R26 — есть. Требует проверки на каждом TFM.

- **Transaction без using:** 
  - `ScheduleHelper.CreateSchedule` использует `using Transaction t` — ✅.
  - `GroupHelper.UngroupAllAndSaveInfo` использует `TransactionHelper.CreateTransaction` — ✅.
  - `TransactionHelper.CreateTransaction` использует `using Transaction trx` — ✅.

### Рекомендации
- Добавить `#if REVIT2023 || REVIT2024 || REVIT2025 || REVIT2026` guard для `FilteredElementCollector.Dispose()`.
- В `SolidHelper.GetFaces` кэшировать `GeometryElement` через `using`.

## 2. Надёжность принтеров (PDF24/PDFCreator)

### Текущее состояние
- `VirtualPrinterQueue` с named mutex — ✅.
- `ResetToDefaults` в `finally` — ✅.
- `Pdf24VirtualPrinter.Initialize` настраивает реестр (AutoSaveDir, AutoSaveOverwriteFile) — ✅.

### Риски
- **Сбой `ResetToDefaults`:** если принтер не сбросил настройки, следующий процесс получит чужие.
  - Текущий catch логирует ошибку, но не восстанавливает состояние.
  - **Рекомендация:** добавить fallback-сброс через shell-команду `rundll32 printui.dll,PrintUIEntry /dn ...` (удаление/переустановка принтера).

- **PDF24 crash при недоступном спулере:**
  - Если Spooler остановлен, `SubmitPrint` падает с `Win32Exception`.
  - Текущий catch в `TryPrintSingleSheet` превращает это в `ExportResult.Failure` — ✅.

- **PDF24 ghost-задания:**
  - При Kill процесса зависшее задание остаётся в очереди.
  - Последующие процессы не могут открыть/удалить ghost-файл.
  - **Рекомендация:** `VerifyFileWithRetry` с таймаутом — текущие 500×500ms достаточно.

## 3. Ошибки спулера

### Анализ
- **Конфликт имён:** решён через GUID-папку на процесс (п. 9).
- **Таймауты спула:** `VerifyFileWithRetry` (4 мин 10 с) — достаточно для одиночного листа.
- **Зависшие задания:** штатный спулер не вызывает их автоматически; только через WMI Clear ή restart.

### Рекомендация
- Добавить проверку очереди печати через WMI перед `SubmitPrint`:
  ```csharp
  // Проверка: не висит ли предыдущее задание на том же принтере
  var searcher = new ManagementObjectSearcher(
      $"SELECT * FROM Win32_PrintJob WHERE Name LIKE '%{printerName}%' AND JobStatus = 'Spooling'");
  ```

## 4. I/O нагрузка

### Риски
- Параллельная запись PDF в нескольких процессах.
- Антивирус (Windows Defender) сканирует temp-файлы → задержка.

### Текущая защита
- `VerifyFileWithRetry` ждёт появления файла.
- Для PDF24 и PDFCreator задаётся уникальная папка (GUID-папка).
- `FileCleaner.DeleteExistsFile` перед merge.

### Рекомендации
- Добавить исключение temp-папок RevitBIMFusion из Windows Defender (через `Add-MpPreference -ExclusionPath`).
- Измерить диск-I/O через `PerformanceCounter` в debug-режиме.

## 5. Бенчмарки (ориентировочные)

| Операция | Время (1 лист) | Время (100 листов) | Узкое место |
|----------|----------------|-------------------|-------------|
| Открытие .rvt (detached) | 10-30 с | — | I/O, лицензия |
| Подготовка PrintManager | 200-500 ms | — | Revit API |
| SubmitPrint (PDF24) | 2-10 с | 200-1000 с (≈3.3 мин/100) | Спулер, I/O |
| VerifyFileWithRetry | 0-500 ms | 0-50 с | I/O, спулер |
| PdfMerger.Combine | 0.5-2 с | 5-20 с | I/O, iTextSharp |
| Очистка temp | 0-100 ms | 0-100 ms | I/O |

## Итоговая оценка стабильности

| Компонент | Оценка | Комментарий |
|-----------|--------|-------------|
| PDF-экспорт | 🟢 Стабильно | Все известные риски покрыты (принтер, temp, merge) |
| DWG-экспорт | 🟢 Стабильно | Прямой Revit API, минимум внешних зависимостей |
| NWC-экспорт | 🟡 Средне | Зависит от установленного Navisworks Exporter |
| TaskFile pipeline | 🟢 Стабильно | CorrelationId, per-task лог, watchdog |
| Диалоги Revit | 🟢 Стабильно | Мониторинг + автоклик |
| Процесс-менеджмент | 🟢 Стабильно | `RevitProcessWatchdog`, `Kill` при таймауте |
