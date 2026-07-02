# TODO / Backlog

Список задач на реализацию, отсортированный по критичности (ущерб при отсутствии правки: порча данных > молчаливая потеря > производительность > UX > новые фичи). Нумерация задач сохранена исходной (#1–#14) ради перекрёстных ссылок внутри документа. Детали дополняются по ходу работы.

---

## 🔴 КРИТИЧНО — порча данных / отказ системы

### 9. ✅ Выполнено (2026-07-02): изоляция temp-папки между процессами

**Проблема.** `ExportModule/Processors/PrinterPdfProcessor.cs`, метод `ExportCore`, строка 31:

```csharp
string tempPath = Path.GetTempPath();
```

Общий `%TEMP%` для всех процессов Revit. Сценарий кросс-загрязнения: два процесса экспортируют файл с одинаковым `RevitFileName` (повторный запуск задания, дубликат имени) → статический `_tempFileCounter` (строка 24) в обоих процессах стартует с 0 → пути temp-файлов в `TryPrintSingleSheet` (строка 126) совпадают → `FileCleaner.DeleteExistsFile` (строка 135) удаляет чужой файл, а `FileValidator.VerifyFileWithRetry` (строка 145) подтверждает чужой PDF → **лист чужого проекта попадает в итоговый PDF**. Дополнительно PDF24 настроен с `AutoSaveOverwriteFile=1` (`Pdf24VirtualPrinter.Initialize`, строка 29) — перезаписывает файлы других процессов в общей папке.

**Что править — 4 конкретных шага:**

1. `PrinterPdfProcessor.ExportCore`: заменить строку 31 на создание уникальной папки прогона:

   ```csharp
   string tempPath = Path.Combine(Path.GetTempPath(), "RevitBIMFusion",
       $"{request.RevitFileName}_{Guid.NewGuid():N}");
   Directory.CreateDirectory(tempPath);
   ```

   Один `Guid` на весь прогон (32 символа, формат `"N"` без дефисов) — а не GUID на каждый лист. Это и есть оптимум по памяти: 1 аллокация строки GUID на экспорт вместо N; уникальность каждого файла гарантирует сама папка.

2. `TryPrintSingleSheet`, строка 126: упростить имя файла — убрать `revitFileName` и счётчик (папка уже уникальна и содержит имя проекта):

   ```csharp
   string safeNumber = PathNormalizer.GetAsciiSafeFileName(sheet.SheetNumber);
   string safeName = PathNormalizer.GetAsciiSafeFileName(sheet.SheetName);
   string tempFile = Path.Combine(tempPath, $"{safeNumber}_{safeName}.pdf");
   ```

   Требование «номер + имя листа» выполняется; параметр `revitFileName` из сигнатуры `TryPrintSingleSheet` удалить.

3. Удалить целиком: поле `_tempFileCounter` (строка 24), вызов `FileCleaner.DeleteExistsFile(tempFile, logger)` и 6-строчный комментарий к нему (строки 130–135) — в свежесозданной папке файла существовать не может, «The files already exist!» невозможен.

4. `ExportCore`: обернуть печать + merge в `try/finally`, в `finally` удалять папку рекурсивно:

   ```csharp
   finally
   {
       printer.ResetToDefaults();
       try { Directory.Delete(tempPath, recursive: true); }
       catch (IOException ex) { logger.LogWarning(ex, "Temp dir not deleted: {Dir}", tempPath); }
   }
   ```

   Это заменяет `FileCleaner.CleanupFiles(...)` в `MergeAndReturn` (строка 171 — удалить) и дополнительно убирает: утечку temp-файлов при исключении до merge; мусор от листов, где `SubmitPrint` вернул false, но спулер позже создал файл.

**Проверка:** `printer.Initialize(tempPath)` в `SetupPrintManager` (строка 79) автоматически получит уникальную папку — `AutoSaveDir` (PDF24) и `TargetDirectory` (PDFCreator) будут изолированы по процессам. Отдельной правки не требует, но подтвердить логом `PDF export TempPath`.

### 10. ✅ Выполнено (2026-07-02): Межпроцессная очередь принтеров (`VirtualPrinterQueue.cs`)

- **Таймаут захвата.** Строка 15: `_printerAcquireTimeout = TimeSpan.FromMinutes(5)`. При 10 процессах и 2–3 принтерах большой проект печатается дольше 5 мин → ожидающие процессы падают. Править: поднять до 30 мин ИЛИ пробрасывать таймаут из `TaskExecutor` (у него свой watchdog — TODO п. 1, дублировать лимиты не надо).
- **Причина отказа теряется.** `TryAcquire` возвращает `null` в двух разных случаях (строки 84–88: не установлен; 110–120: таймаут), а `ExportCore` (строка 39) печатает одно сообщение "No virtual PDF printer available". Править: заменить `TryAcquire` на вариант с out-параметром `out string failureReason` (или возвращать `(queue, reason)`), в `ExportCore` подставлять причину в `ExportResult.Failure(failureReason)`. Тексты: `"No supported virtual PDF printer installed (PDF24, PDF24-N, PDFCreator)"` и `"All N virtual printers busy after M min"`.
- **Оставить как есть (проверено, корректно):** обработка `AbandonedMutexException` (строки 105–108 — mutex захвачен, индекс из исключения); `ResetToDefaults` до освобождения mutex (порядок `finally` → `Dispose` в `ExportCore`); реестр HKCU каждого принтера меняется только под его mutex.
- **Документация:** в `ExportModule/AGENTS.md` зафиксировать инвариант «реестр принтера трогать только под его named mutex»; в `Docs/USER_GUIDE.md` — «число принтеров PDF24-N ≥ числу параллельных процессов Revit, иначе печать сериализуется».

### 1. Защита от простоя при мёртвом зависании

Watchdog/timeout на `TaskExecutor`, чтобы зависший Revit-процесс не блокировал очередь заданий бесконечно.

---

## 🟠 ВЫСОКО — молчаливая потеря данных / серьёзный перф

### 12. Обработка ошибок → ExportResult

Сквозной catch уже есть — `ExportCoordinator.Export` (строки 46–50) превращает любое исключение в `ExportResult.Failure`. Значит `SecurityException` из `printer.Initialize()` НЕ теряется, а `ResetToDefaults` для ненастроенного принтера не вызывается (`SetupPrintManager` идёт до `try/finally`) — здесь править нечего. Закрыть три реальных пробела:

1. **`PrinterPdfProcessor.TryPrintSingleSheet`, строка 157:** ветка «элемент не `ViewSheet`» возвращает `false` молча → в отчёте только «export returned false» без причины. Добавить перед `return false`:

   ```csharp
   logger.LogWarning("Sheet {SheetNumber} ({SheetName}): ElementId {Id} is not a ViewSheet (deleted?)",
       sheet.SheetNumber, sheet.SheetName, sheet.ElementId);
   ```

2. **`PdfMerger`:** `AppendSinglePage` (строка 96) глотает исключение постранично, `AppendSheetPages` (строка 64) молча пропускает отсутствующий файл → `Combine` возвращает `true`, `ExportResult.Success`, а листов в PDF меньше. Править: `Combine` считает пропущенные листы (файл не найден / все страницы упали) и возвращает их число; `MergeAndReturn` при `skipped > 0` возвращает `Failure` с текстом `"Merged N of M sheets, skipped: <номера листов>"` вместо `Success`.

3. **`VirtualPrinterQueue`:** причина отказа в `ExportResult` — правка описана в п. 10.

Больше ничего не оборачивать: `SheetExportService.TryExportSheet` уже ловит per-sheet исключения в `ErrorCollector`, `ExportCoordinator` — всё остальное. Двухуровневой защиты достаточно.

### 11. Revit API: лучшие практики

- **Виртуальный принтер — целевое решение для всех версий Revit** (решение проекта): качество печати выше нативного `PDFExportOptions`, один код на R19–R26 без условной компиляции. Нативный экспорт НЕ внедрять; усилия направить на надёжность принтерного пути (пп. 9, 10, 12).
- **`FileValidator.VerifyFileWithRetry`** (`CommonUtils/FileSystem/FileValidator.cs`, строка 29): `Thread.Sleep(initialDelayMs)` = фиксированные +1000 мс на КАЖДЫЙ лист до первой проверки (100 листов = +100 с впустую). Править: удалить строку 29, цикл и так спит 100 мс между попытками; при необходимости поднять `maxAttempts` со 100 до 110 (тот же предел ~11 с).
- **Оставить:** проверку `FileShare.None` (строка 37) — корректный способ убедиться, что спулер дописал файл; `printManager.PrintToFileName` per-sheet перед каждым `SubmitPrint`.
- **`SetupPrintManager`** (`PrinterPdfProcessor.cs`, строка 71): возвращаемый `PrintManager` в `ExportCore` не используется (строка 49). Сменить тип возврата на `void`, убрать присваивание.

---

## 🟡 СРЕДНЕ — корректность / оптимизация

### 2. Исправление границ ViewSheet по штампу при печати листов

Печать листов должна обрезать/выравнивать границы по рамке штампа, а не по границам вида.

### 3. Не выполнять уже завершённое задание из `TaskFile`

Перед запуском команды проверить наличие результирующего файла. Если он создан позже последнего изменения исходного Revit-файла и не старше 9 дней, 
пропустить выполнение и отправить сообщение, что итоговый файл уже актуален.
Для экспорта в PDF / NWC  проверить итоговый файл. 
Для экспорта в DWG проверять каждый файл dwg в папке (так как там каждый лист печатается отдельно).

### 13. Лаконичность (следствия п. 9)

- Из п. 9 автоматически уходят: `_tempFileCounter`, `Interlocked.Increment`, `DeleteExistsFile` перед печатью, комментарий на 6 строк, параметр `revitFileName` в `TryPrintSingleSheet`, вызов `CleanupFiles` в `MergeAndReturn` — метод `TryPrintSingleSheet` сокращается с ~40 до ~25 строк без потери функций.
- Новых абстракций не вводить: `IExportProcessor` + `SheetProcessorBase` + `VirtualPrinterBase` покрывают текущие и будущие принтеры.

---

## 🟢 НИЗКО — UX / анализ / новые фичи

### 8. Убрать автооткрытие папки после экспорта при автоматизации

Избыточно и мешает UX при пакетном/автоматическом запуске; открывать только в ручном режиме (или не открывать вовсе).

### 4. Перепроверить корректность создания NWC

Валидировать экспорт NWC (геометрия, координаты, параметры) на реальных проектах.

### 5. Очистка папок экспорта от мусора + архивация старых вариантов

Настроить политику удаления временных файлов и архивирования прошлых версий экспортов.

### 6. Проанализировать прочие потенциальные проблемы экспорта из Revit

Собрать список рисков (память, блокировки файлов, сеть, права доступа и т.д.).

### 7. Продумать анализ критических багов при экспорте

Как детектировать и логировать критические сбои экспорта для последующего разбора.

### 14. Выгрузка информации по всем элементам для статистического анализа

Придумать механизм выгрузки данных по всем элементам модели Revit (параметры, типы, категории, геометрия, объёмы и т.д.) во внешнее хранилище (файл/БД) для последующей оптимальной пакетной обработки и статистического анализа вне Revit. Цель — не гонять тяжёлые запросы внутри Revit-процесса, а собрать «снимок» модели один раз и анализировать его отдельно (фильтрация, агрегации, поиск аномалий, отчёты). Определить: формат выгрузки (CSV/JSON/Parquet/SQLite), состав полей, способ инкрементального обновления и точку интеграции в пайплайн экспорта.
