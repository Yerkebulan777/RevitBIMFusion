# TODO / Backlog

Список задач на реализацию, отсортированный по критичности (ущерб при отсутствии правки: порча данных > молчаливая потеря > производительность > UX > новые фичи). Нумерация задач сохранена исходной (#1–#17) ради перекрёстных ссылок внутри документа. Детали дополняются по ходу работы.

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

- **Таймаут захвата.** `_printerAcquireTimeout = TimeSpan.FromMinutes(5)` — короткий, чтобы быстро сигнализировать о занятом/недостаточном парке принтеров. Жёсткий лимит на истинно зависший процесс живёт в отдельном in-process watchdog `TaskExecutionWatchdog` (п. 1), а не здесь, поэтому два лимита не дублируются.
- **Причина отказа теряется.** `TryAcquire` возвращает `null` в двух разных случаях (строки 84–88: не установлен; 110–120: таймаут), а `ExportCore` (строка 39) печатает одно сообщение "No virtual PDF printer available". Править: заменить `TryAcquire` на вариант с out-параметром `out string failureReason` (или возвращать `(queue, reason)`), в `ExportCore` подставлять причину в `ExportResult.Failure(failureReason)`. Тексты: `"No supported virtual PDF printer installed (PDF24, PDF24-N, PDFCreator)"` и `"All N virtual printers busy after M min"`.
- **Оставить как есть (проверено, корректно):** обработка `AbandonedMutexException` (строки 105–108 — mutex захвачен, индекс из исключения); `ResetToDefaults` до освобождения mutex (порядок `finally` → `Dispose` в `ExportCore`); реестр HKCU каждого принтера меняется только под его mutex.
- **Документация:** в `ExportModule/AGENTS.md` зафиксировать инвариант «реестр принтера трогать только под его named mutex»; в `Docs/USER_GUIDE.md` — «число принтеров PDF24-N ≥ числу параллельных процессов Revit, иначе печать сериализуется».

### 1. ✅ Выполнено (2026-07-02): защита от простоя при мёртвом зависании

**Решение.** Добавлен in-process watchdog `RevitUtils/Diagnostics/TaskExecutionWatchdog.cs` на основе одного `System.Threading.Timer` (без `CancellationTokenSource`/фонового потока — задача выполняется автономно на сервере без участия пользователя, отдельный поток отмены/teardown не нужен). Watchdog подписан на `UIApplication.Idling` — событие, которое **не** откачивается во время синхронных блокирующих вызовов Revit API (`OpenAndActivateDocument`, `SubmitPrint`, экспорт) или при открытом неотклоняемом модальном диалоге. Поэтому отсутствие Idling дольше таймаута = надёжный сигнал зависания.

- **Таймаут: 15 минут** (`_defaultTimeout`, константа в классе; зафиксировано в контракте `BimPluginContract.md` §6.4). Зависший модальный диалог или истинно зависший вызов Revit API вообще не дают `Idling`, поэтому короткое окно надёжно их ловит; 15 минут дают запас для легитимно медленных промежуточных шагов (каждый завершённый шаг сбрасывает отсчёт через `Idling`).
- **Завершение: `Process.GetCurrentProcess().Kill()`** — повторяет прецедент `RevitFileHelper.CloseRevitApplication`. Отсутствие `ResultFile` + выход процесса — валидный сигнал сбоя для оркестратора (`BimPluginContract.md` §6.3), так что очередь разблокируется. Перед `Kill` пишется синхронная `LogCritical`-запись и отписывается от `Idling`.
- **Интеграция:** `using var watchdog = new TaskExecutionWatchdog(application, logger);` в `TaskExecutor.Execute` рядом с `RevitDialogMonitor` (связка: монитор закрывает отклоняемые диалоги, watchdog добивает неотклоняемые/истинные зависания API).

**Что НЕ сделано (намеренно):** `CancellationToken` не пробрасывается вглубь Revit API — он его не примет; единственный способ прервать истинное зависание = убить процесс. `Environment.FailFast` (с WER-dump для п. 7) оставлен как后续-опция.

---

## 🟠 ВЫСОКО — молчаливая потеря данных / серьёзный перф

### 12. ✅ Выполнено (2026-07-02): обработка ошибок → ExportResult

Сквозной catch уже есть — `ExportCoordinator.Export` (строки 46–50) превращает любое исключение в `ExportResult.Failure`. Значит `SecurityException` из `printer.Initialize()` НЕ теряется, а `ResetToDefaults` для ненастроенного принтера не вызывается (`SetupPrintManager` идёт до `try/finally`). Три реальных пробела закрыты:

1. **`PrinterPdfProcessor.TryPrintSingleSheet`**: ветка «элемент не `ViewSheet`» (лист удалён между построением списка и печатью) ранее возвращала `false` молча → в отчёте только «export returned false» без причины. Добавлен `LogWarning` с `SheetNumber`, `SheetName`, `ElementId` перед `return false`.

2. **`PdfMerger.Combine`**: `AppendSinglePage` глотает постраничное исключение, `AppendSheetPages` молча пропускала отсутствующий файл → `Combine` возвращал `true`, `ExportResult.Success`, а листов в PDF меньше. Правка: `Combine` получила `out int skipped` (проброс через `MergePages` → `AppendSheetPages`); счётчик инкрементируется, если temp-файл отсутствует либо лист не дал ни одной страницы (отслеживается через `ref int pagesAdded` в `AppendSinglePage`). При полном отказе merge (0 страниц / exception) `skipped = items.Count`. `MergeAndReturn` при `skipped > 0` возвращает `Failure` с текстом `"Merged {produced} of {printed.Count} printed sheets, {skipped} skipped during merge"` вместо `Success` — ветка вставлена до существующей проверки `errors.HasErrors`. Дополнительно: при `items == null/empty` и `FinalizeMerge == false` `skipped` тоже корректен.

3. **`VirtualPrinterQueue`**: причина отказа в `ExportResult` — уже выполнено в п. 10 (`TryAcquire(out string failureReason)` → `ExportResult.Failure(failureReason)` в `ExportCore`).

Дальше оборачивать нечего: `SheetExportService.TryExportSheet` уже ловит per-sheet исключения в `ErrorCollector`, `ExportCoordinator` — всё остальное. Двухуровневой защиты достаточно.

### 11. ✅ Выполнено (2026-07-02): Revit API: лучшие практики

- **Виртуальный принтер — целевое решение для всех версий Revit** (решение проекта): качество печати выше нативного `PDFExportOptions`, один код на R19–R26 без условной компиляции. Нативный экспорт НЕ внедрять; усилия направить на надёжность принтерного пути (пп. 9, 10, 12).
- **`FileValidator.VerifyFileWithRetry`** (`CommonUtils/FileSystem/FileValidator.cs`): удалён безусловный `Thread.Sleep(initialDelayMs)` перед циклом — фиксированная надбавка +1000 мс на КАЖДЫЙ лист до первой проверки (100 листов ≈ +100 с впустую). `maxAttempts` поднят со 100 до 110, поэтому общий потолок ожидания сохранён (~11 с: было `1000 + 100×100`, стало `0 + 110×100`); цикл и так спит `delayMs` между попытками. Impact-анализ: метод использован тремя процессорами (PDF/DWG/NWC) — все они только выигрывают от убранной задержки, сигнатура не менялась.
- **Оставлено:** проверку `FileShare.None` (строка 37) — корректный способ убедиться, что спулер дописал файл; `printManager.PrintToFileName` per-sheet перед каждым `SubmitPrint`.
- **`SetupPrintManager`** (`PrinterPdfProcessor.cs`): уже приведён к `void` в рамках п. 9 — неиспользуемое присваивание `PrintManager` в `ExportCore` убрано, отдельной правки не потребовалось.

### 15. Жизненный цикл логов: per-file + перезапись + автоочистка 7 дней

Текущее поведение (`CommonUtils/Logging/LogManager.cs:7` + `AppLogger.cs:16`): один общий файл `…\RevitBIMFusion\RevitBIMFusion.log` на весь процесс, причём конструктор `AppLogger` вызывается с `overwriteOnInit = true` по умолчанию и **удаляет весь журнал при каждом старте**. Для пакетной/автоматической обработки это молчаливая потеря диагностики: каждый следующий Revit-процесс затирает лог предыдущего, и разобрать падение невозможно.

Требования:

1. **Per-file лог.** На каждый входной файл + исполняемую команду — свой лог. Имя: `<RevitFileName>_<commandText>.log` (с санитаризацией через `PathNormalizer.GetAsciiSafeFileName`, как в `PrinterPdfProcessor.TryPrintSingleSheet`). Лежат там же, в `…\RevitBIMFusion\Logs\`.
2. **Перезапись.** Если лог с таким именем уже существует — он перезаписывается при старте команды (поведение `overwriteOnInit` сохраняется, но теперь на конкретный файл, а не на весь каталог).
3. **Автоочистка.** Логи старше 7 дней удаляются. Место реализации: на старте команды (в `WorkerCommandHandler.Execute` или при создании per-file логгера) — однократный обход каталога `Logs\` и удаление по `LastWriteTime < now − 7 дней`. Сбои удаления (файл занят, нет прав) логировать как warning и не прерывать выполнение.

Связанные точки правки: `LogManager._logPath` (сделать не константой, а вычисляться из RevitFileName/commandText, переданных из `WorkerCommandHandler`), `AppLogger` (оставить `overwriteOnInit`, но убрать неявное удаление чужих файлов), добавить хелпер очистки по возрасту в `CommonUtils/FileSystem` (переиспользовать `FileCleaner`).

---

## 🟡 СРЕДНЕ — корректность / оптимизация

### 16. Удаление TaskFile самим плагином после выполнения

Сейчас по контракту (`Docs/BimPluginContract.md` §4.1) очистку `TaskFile`/`ResultFile` ведёт **оркестратор** — add-in не удаляет файлы, которые читает/пишет. Перенести ответственность за удаление `TaskFile` на add-in: после записи `ResultFile` (или терминального отказа) плагин сам удаляет свой входной `task.xml`. `ResultFile` остаётся для оркестратора (он по нему определяет исход). Контракт (`Docs/BimPluginContract.md` §4.1, §6.2) уже обновлён под целевое поведение; осталась кодовая часть.

Что править:

1. **`WorkerCommandHandler.Execute`** (`WorkerBridge/Commands/WorkerCommandHandler.cs:54`): после успешного `ResultFileWriter.WriteSafe` добавить удаление `taskFilePath` — обёрнутое в try/catch, сбой удаления не должен портить уже записанный `ResultFile` (логировать как warning). Удалять только в случае, если путь получен из CLI/парсинга, а не из `OpenFileDialog` (debug-режим).
2. **Согласованность с п. 3** (skip завершённого задания): удаление `TaskFile` плагином не должно мешать идемпотентности — проверка актуальности результата в п. 3 идёт **до** запуска команды и до удаления `task.xml`.

### 17. ❓ Вопрос: лишний GUID в имени TaskFile / схема correlationId

Имя файла задачи сейчас — `task_{commandId}_{attemptToken}.xml` (`BimPluginContract.md` §2), где `attemptToken` — отдельный токен попытки. При этом в самом `TaskFile` уже есть уникальный `commandId` (`int`, `Contracts.cs:15`). Вопрос: зачем избыточный GUID-подобный `attemptToken` в имени, если `commandId` уже идентифицирует команду?

Предлагаемая альтернатива (обсудить, не реализовывать до решения):

- Имя файла = `task_{projectName}_{correlationId}.xml`, где `projectName` — наименование проекта (RevitFileName без расширения, санитаризованное), а `correlationId` — единый идентификатор корреляции на весь цикл «оркестратор → плагин → результат».
- Плюсы: имя читаемо в проводнике/журнале (`task_buildingA_42.xml` вместо `task_42_a1b2…guid…xml`); один и тот же `correlationId` связывает TaskFile, ResultFile и per-file лог из п. 15 → результат проще сравнивать и трассировать.
- Открытые подвопросы для решения (они же продублированы в `Docs/BimPluginContract.md` §11.1): (а) оставить ли `commandId` (`int`) в теле XML как внутренний идентификатор команды, а `correlationId` вынести в имя файла и/или поле `correlationId` в схеме; (б) источник `correlationId` — генерит оркестратор или плагин; (в) как согласовать с политикой из п. 3 (сравнение актуальности результата) — `correlationId` должен быть стабильным при перезапуске того же задания или меняться при каждой попытке.

Реализация возможна только после ответа на подвопросы; до этого оставить текущую схему.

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
