# TODO / Бэклог

Список задач на реализацию, отсортированный по критичности (ущерб при отсутствии правки: порча данных > молчаливая потеря > производительность > UX > новые фичи). Нумерация задач сохранена исходной (#1–#22) ради перекрёстных ссылок внутри документа. Детали дополняются по ходу работы.

> Последняя инвентаризация: 2026-07-04. Проверено: 5 проектов в .sln, 4 экспортных процессора, `_commandMap`, `_exportFolderNames`, `ExportType`, GitNexus execution flows.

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

### 10. ✅ Выполнено (2026-07-02): межпроцессная очередь принтеров (`VirtualPrinterQueue.cs`)

- **Таймаут захвата.** `_printerAcquireTimeout = TimeSpan.FromMinutes(5)` — короткий, чтобы быстро сигнализировать о занятом/недостаточном парке принтеров. Жёсткий лимит на истинно зависший процесс живёт в отдельном in-process `TaskExecutionWatch` (п. 1), а не здесь, поэтому два лимита не дублируются.
- **Причина отказа теряется.** `TryAcquire` возвращает `null` в двух разных случаях (строки 84–88: не установлен; 110–120: таймаут), а `ExportCore` (строка 39) печатает одно сообщение "No virtual PDF printer available". Править: заменить `TryAcquire` на вариант с out-параметром `out string failureReason` (или возвращать `(queue, reason)`), в `ExportCore` подставлять причину в `ExportResult.Failure(failureReason)`. Тексты: `"No supported virtual PDF printer installed (PDF24, PDF24-N, PDFCreator)"` и `"All N virtual printers busy after M min"`.
- **Оставить как есть (проверено, корректно):** обработка `AbandonedMutexException` (строки 105–108 — mutex захвачен, индекс из исключения); `ResetToDefaults` до освобождения mutex (порядок `finally` → `Dispose` в `ExportCore`); реестр HKCU каждого принтера меняется только под его mutex.
- **Документация:** в `ExportModule/AGENTS.md` зафиксировать инвариант «реестр принтера трогать только под его named mutex»; в `Docs/USER_GUIDE.md` — «число принтеров PDF24-N ≥ числу параллельных процессов Revit, иначе печать сериализуется».

### 1. ✅ Выполнено (2026-07-02): защита от простоя при мёртвом зависании

**Решение.** Добавлен in-process `RevitUtils/Diagnostics/TaskExecutionWatch.cs` на основе одного `System.Threading.Timer` (без `CancellationTokenSource`/фонового потока).

- **Таймаут: 30 минут** (`_timeout`, константа в классе; зафиксировано в контракте `BimPluginContract.md` §6.4).
- **Поведение:** таймер запускается только если `Process.GetCurrentProcess().Responding == false` в момент создания (`!` — отрицание). Если процесс отвечает — таймер не стартует, watchdog пассивен. Это означает, что защита срабатывает только если зависание уже наступило до открытия документа; зависание в процессе экспорта не будет перехвачено.
- **Завершение: `Process.GetCurrentProcess().Kill()`** — вызывается из `OnTimeout`. Перед `Kill` пишется `LogCritical`.
- **Интеграция:** `using var watchdog = new TaskExecutionWatch(logger);` в `TaskExecutor.Execute` рядом с `RevitDialogMonitor`.
- **Ограничение (известное):** watchdog не защищает от зависаний, наступающих после старта экспорта. Полноценная защита требует отдельного фонового потока/таймера, сбрасываемого на каждом heartbeat, или вызова `Environment.FailFast` (см. п. 7).

---

## 🔴 КРИТИЧНО — новые форматы экспорта без реализации

### 19. ✅ Выполнено (2026-07-04): IFC export processor

**Решение.** Реализован IFC экспорт на основе `IFCExportOptions`:

1. `ExportType.Ifc` добавлен в `IExportProcessor.cs`.
2. Создан `ExportModule/Processors/IfcExportProcessor.cs` — использует `IFCExportOptions` с `IFCVersion.IFC2x3CV`.
3. Зарегистрирован в `_commandMap` (TaskExecutor.cs) как `"IFC"`.
4. Зарегистрирован в `_exportFolderNames` (DirectoryLocator.cs) как `"07_IFC"`.
5. Сконструирован в `AppServices.Initialize()`.
6. `Docs/BimPluginContract.md` — IFC переведён в `supported`.

**Формат вывода:** `07_IFC/{RevitFileName}.ifc` — файл IFC 2x3 Coordination View.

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
- **`FileValidator.VerifyFileWithRetry`** (`CommonUtils/FileSystem/FileValidator.cs`): удалён безусловный `Thread.Sleep(initialDelayMs)` перед циклом — фиксированная надбавка +1000 мс на КАЖДЫЙ лист до первой проверки (100 листов ≈ +100 с впустую). В процессе доработок параметры увеличены: `maxAttempts` = 500, `delayMs` = 500 (~4 мин 10 с общего ожидания). Цикл спит `delayMs` между попытками. Impact-анализ: метод использован тремя процессорами (PDF/DWG/NWC) — все они только выигрывают от убранной задержки, сигнатура не менялась.
- **Оставлено:** проверку `FileShare.None` (строка 37) — корректный способ убедиться, что спулер дописал файл; `printManager.PrintToFileName` per-sheet перед каждым `SubmitPrint`.
- **`SetupPrintManager`** (`PrinterPdfProcessor.cs`): уже приведён к `void` в рамках п. 9 — неиспользуемое присваивание `PrintManager` в `ExportCore` убрано, отдельной правки не потребовалось.

### 15. ✅ Выполнено (2026-07-04): Жизненный цикл логов — per-file логи + автоочистка 7 дней

**Решение.** Реализовано в `CommonUtils/Logging/LogManager.cs`:

1. **Per-file лог.** Метод `InitializeForTask(revitFileName, commandText, commandId)` создаёт файл `Logs/{SafeName}_{commandText}_{commandId}.log` (санитаризация через `PathNormalizer.GetAsciiSafeFileName`). Вызывается из `WorkerCommandHandler.Execute` перед выполнением команды.

2. **Перезапись.** Конструктор `AppLogger` вызывается с `overwriteOnInit: true` — существующий лог с таким именем перезаписывается.

3. **Автоочистка.** Метод `CleanupOldLogs(maxAgeDays: 7)` удаляет `.log`-файлы старше 7 дней через `FileCleaner.CleanupFilesByAge`. Вызывается в `WorkerCommandHandler.Execute` на старте каждой команды. Сбои удаления логируются как warning, выполнение не прерывают.

---

## 🟡 СРЕДНЕ — корректность / оптимизация

### 16. ✅ Выполнено (2026-07-04): удаление TaskFile самим плагином после выполнения

**Решение.** Реализовано в `WorkerBridge/Commands/WorkerCommandHandler.cs`:

1. Метод `TryDeleteTaskFile(taskFilePath, logger)` — удаляет `task.xml` через `File.Delete`, ошибки логируются как warning, выполнение не прерывается.
2. Вызывается после успешной записи `ResultFile` и только в `isHeadless`-режиме (CLI/автоматизация, не debug-диалог).
3. `ResultFile` не удаляется — остаётся для оркестратора.

Контракт `Docs/BimPluginContract.md` §4.1, §6.2 уже обновлён под это поведение.

**Согласованность с п. 3:** удаление TaskFile происходит после записи ResultFile, а проверка свежести (CheckFreshResult) идёт до запуска команды — race-condition нет.

### 17. ❓ Вопрос: лишний GUID в имени TaskFile / схема correlationId

Имя файла задачи сейчас — `task_{commandId}_{attemptToken}.xml` (`BimPluginContract.md` §2), где `attemptToken` — отдельный токен попытки. При этом в самом `TaskFile` уже есть уникальный `commandId` (`int`, `Contracts.cs:15`). Вопрос: зачем избыточный GUID-подобный `attemptToken` в имени, если `commandId` уже идентифицирует команду?

Предлагаемая альтернатива (обсудить, не реализовывать до решения):

- Имя файла = `task_{projectName}_{correlationId}.xml`, где `projectName` — наименование проекта (RevitFileName без расширения, санитаризованное), а `correlationId` — единый идентификатор корреляции на весь цикл «оркестратор → плагин → результат».
- Плюсы: имя читаемо в проводнике/журнале (`task_buildingA_42.xml` вместо `task_42_a1b2…guid…xml`); один и тот же `correlationId` связывает TaskFile, ResultFile и per-file лог из п. 15 → результат проще сравнивать и трассировать.
- Открытые подвопросы для решения (они же продублированы в `Docs/BimPluginContract.md` §11.1): (а) оставить ли `commandId` (`int`) в теле XML как внутренний идентификатор команды, а `correlationId` вынести в имя файла и/или поле `correlationId` в схеме; (б) источник `correlationId` — генерит оркестратор или плагин; (в) как согласовать с политикой из п. 3 (сравнение актуальности результата) — `correlationId` должен быть стабильным при перезапуске того же задания или меняться при каждой попытке.

Реализация возможна только после ответа на подвопросы; до этого оставить текущую схему.

### 2. Исправление границ ViewSheet по штампу при печати листов

Печать листов должна обрезать/выравнивать границы по рамке штампа, а не по границам вида.

### 3. ✅ Выполнено (2026-07-04): не выполнять уже завершённое задание

**Решение.** Реализовано в `WorkerBridge/Commands/WorkerCommandHandler.cs` (метод `CheckFreshResult`):

1. Проверяет `LastWriteTimeUtc` выходного файла относительно исходного `.rvt`.
2. Если выходной файл свежее исходного и не старше 9 дней → возвращает `ResultFile.Done`, задание пропускается.
3. Для PDF/NWC — проверяется одиночный выходной файл.
4. Для DWG — проверяется каждый `.dwg` в целевой папке (все должны быть свежими).
5. DATA/IFC/BIMDOC/CLASHREP/AUTORES — не проверяются (пропускаются через executor).
6. Любая ошибка при проверке логируется как warning и не блокирует экспорт (fallback к нормальному выполнению).

### 21. Docs/Modules.md — файл не существует, но указан в .sln

**Проблема.** В `RevitBIMFusion.sln` (строка 31) `Docs/Modules.md` добавлен как Solution Item, но файл отсутствует на диске — `FileNotFound`.

**Что нужно:** создать `Docs/Modules.md` с кратким описанием модулей (`ExportModule`, `WorkerBridge`, `CommonUtils`, `RevitUtils`) и ссылками на их AGENTS.md, либо удалить запись из `.sln`.

---

### 13. Лаконичность (следствия п. 9)

- Из п. 9 автоматически уходят: `_tempFileCounter`, `Interlocked.Increment`, `DeleteExistsFile` перед печатью, комментарий на 6 строк, параметр `revitFileName` в `TryPrintSingleSheet`, вызов `CleanupFiles` в `MergeAndReturn` — метод `TryPrintSingleSheet` сокращается с ~40 до ~25 строк без потери функций.
- Новых абстракций не вводить: `IExportProcessor` + `SheetProcessorBase` + `VirtualPrinterBase` покрывают текущие и будущие принтеры.

---

## 🟢 НИЗКО — UX / анализ / новые фичи

### 8. Убрать автооткрытие папки после экспорта при автоматизации

Избыточно и мешает UX при пакетном/автоматическом запуске; открывать только в ручном режиме (или не открывать вовсе).

### 4. Перепроверить корректность создания NWC

Валидировать экспорт NWC (геометрия, координаты, параметры) на реальных проектах.

### 6. Проанализировать прочие потенциальные проблемы экспорта из Revit

Собрать список рисков (память, блокировки файлов, сеть, права доступа и т.д.).

### 7. Продумать анализ критических багов при экспорте

Как детектировать и логировать критические сбои экспорта для последующего разбора.

### 14. ✅ Выполнено (2026-07-03): DATA — Markdown-снимок элементов

**Решение:** экспорт агрегированного снимка элементов в Markdown — человекочитаемый формат, не требующий внешних зависимостей для просмотра.

**Что сделано:**
- `DataExportProcessor` — процессор данных, вызывается через `_commandMap["DATA"]`
- `ElementDataExporter` — сбор элементов через `ParameterFilterElement.GetAllFilterableCategories()` + `ElementMulticategoryFilter`
- `ElementDataAggregator` — группировка по категориям/типам, Markdown-генерация

**Формат вывода:** `06_DATA/{RevitFileName}.md` — Markdown-файл с группировкой элементов по категориям и типам.

### 18. ✅ Выполнено (2026-07-04): единая кодировка UTF-8 без BOM во всех .md файлах

**Решение.** BOM удалён из файлов:
- `ExportModule/AGENTS.md` — был BOM (подтверждено)
- `Docs/Architecture.md` — был BOM (не был учтён в исходной постановке)
- `RevitBIMFusion/AGENTS.md` — BOM не было (TODO был неточен)

Финальная проверка `find . -name '*.md'` — ни один .md файл не содержит UTF-8 BOM.

---

## 📊 Инвентаризация кодовой базы (2026-07-04)

Сводка «что не реализовано» по результатам аудита всех проектов, потоков и конфигураций:

| # | Задача | Тип | Приоритет | Статус |
|:-:|--------|:---:|:---------:|:------:|
| 15 | Per-file логи: изоляция + автоочистка 7 дней | Инфраструктура | ✅ | Реализовано |
| 3 | Пропуск уже выполненного задания | Оптимизация | ✅ | Реализовано |
| 16 | Самоудаление TaskFile плагином | Контракт | ✅ | Реализовано |
| 14 | DATA → Markdown-снимок элементов | Фича | ✅ | Реализовано |
| 2 | Обрезка границ листа по штампу | Исправление | 🟡 | Нет кода |
| 21 | Docs/Modules.md не существует | Документация | 🟡 | Файл не создан |
| 8 | Отключить автооткрытие папки в пакетном режиме | UX | 🟢 | Нет кода |
| 4 | Валидация NWC-экспорта на реальных проектах | Тестирование | 🟢 | Не начато |
| 6 | Анализ рисков экспорта из Revit | Анализ | 🟢 | Не начато |
| 7 | Детекция критических багов при экспорте | Анализ | 🟢 | Не начато |
| 17 | Схема correlationId в имени TaskFile | Проектирование | 🟢 | Открытый вопрос |
| 18 | UTF-8 BOM в .md файлах | Хозяйственное | ✅ | Реализовано |
