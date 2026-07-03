# TODO / Backlog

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

### 10. ✅ Выполнено (2026-07-02): Межпроцессная очередь принтеров (`VirtualPrinterQueue.cs`)

- **Таймаут захвата.** `_printerAcquireTimeout = TimeSpan.FromMinutes(5)` — короткий, чтобы быстро сигнализировать о занятом/недостаточном парке принтеров. Жёсткий лимит на истинно зависший процесс живёт в отдельном in-process `TaskExecutionWatch` (п. 1), а не здесь, поэтому два лимита не дублируются.
- **Причина отказа теряется.** `TryAcquire` возвращает `null` в двух разных случаях (строки 84–88: не установлен; 110–120: таймаут), а `ExportCore` (строка 39) печатает одно сообщение "No virtual PDF printer available". Править: заменить `TryAcquire` на вариант с out-параметром `out string failureReason` (или возвращать `(queue, reason)`), в `ExportCore` подставлять причину в `ExportResult.Failure(failureReason)`. Тексты: `"No supported virtual PDF printer installed (PDF24, PDF24-N, PDFCreator)"` и `"All N virtual printers busy after M min"`.
- **Оставить как есть (проверено, корректно):** обработка `AbandonedMutexException` (строки 105–108 — mutex захвачен, индекс из исключения); `ResetToDefaults` до освобождения mutex (порядок `finally` → `Dispose` в `ExportCore`); реестр HKCU каждого принтера меняется только под его mutex.
- **Документация:** в `ExportModule/AGENTS.md` зафиксировать инвариант «реестр принтера трогать только под его named mutex»; в `Docs/USER_GUIDE.md` — «число принтеров PDF24-N ≥ числу параллельных процессов Revit, иначе печать сериализуется».

### 1. ✅ Выполнено (2026-07-02): защита от простоя при мёртвом зависании

**Решение.** Добавлен in-process `RevitUtils/Diagnostics/TaskExecutionWatch.cs` на основе одного `System.Threading.Timer` (без `CancellationTokenSource`/фонового потока — задача выполняется автономно на сервере без участия пользователя, отдельный поток отмены/teardown не нужен).

- **Таймаут: 30 минут** (`_timeout`, константа в классе; зафиксировано в контракте `BimPluginContract.md` §6.4).
- **Завершение: `Process.GetCurrentProcess().Kill()`** — повторяет прецедент `RevitFileHelper.CloseRevitApplication`. Отсутствие `ResultFile` + выход процесса — валидный сигнал сбоя для оркестратора (`BimPluginContract.md` §6.3), так что очередь разблокируется. Перед `Kill` пишется `LogCritical`.
- **Интеграция:** `using var watchdog = new TaskExecutionWatch(logger);` в `TaskExecutor.Execute` рядом с `RevitDialogMonitor`.

**Что НЕ сделано (намеренно):** `CancellationToken` не пробрасывается вглубь Revit API — он его не примет; единственный способ прервать истинное зависание = убить процесс. `Environment.FailFast` (с WER-dump для п. 7) оставлен как后续-опция.

---

## 🔴 КРИТИЧНО — новые форматы экспорта без реализации

### 19. Новые форматы экспорта: IFC, BIMDOC, CLASHREP, AUTORES — кода нет

**Проблема.** Контракт `Docs/BimPluginContract.md` (строки 212–221) описывает 4 команды как `planned`, но ни одна из них не имеет даже stub-класса. Три независимые точки маппинга пусты для этих форматов:

| Команда | `ExportType` enum | `IExportProcessor` | `_commandMap` (TaskExecutor) | `_exportFolderNames` (DirectoryLocator) |
|---------|:-----------------:|:------------------:|:----------------------------:|:--------------------------------------:|
| `IFC` | ❌ | ❌ | ❌ | ❌ |
| `BIMDOC` | ❌ | ❌ | ❌ | ❌ |
| `CLASHREP` | ❌ | ❌ | ❌ | ❌ |
| `AUTORES` | ❌ | ❌ | ❌ | ❌ |

Текущий `ExportType` (`ExportModule/Core/IExportProcessor.cs`, строка 18) содержит только `Pdf, Dwg, Nwc, Data`. `_commandMap` (`TaskExecutor.cs`, строка 14) знает только `"PDF"`, `"DWG"`, `"NWC"`, `"DATA"`. `_exportFolderNames` (`DirectoryLocator.cs`, строка 13) — то же самое.

При попытке выполнить любую из этих команд пользователь получит `"Unsupported command: IFC."` — permanent failure без retry.

**Что нужно для каждого формата:**
1. Добавить значение в `ExportType` enum.
2. Создать `Processors/{Fmt}ExportProcessor.cs`, реализующий `IExportProcessor`.
3. Зарегистрировать в `_commandMap` + `_exportFolderNames`.
4. Сконструировать процессор в `AppServices.Initialize()`.
5. Обновить `Docs/BimPluginContract.md` → `supported`.
6. IFC: использовать `IFCExportOptions` из Revit API.
7. BIMDOC/CLASHREP/AUTORES: концепция не определена (требует архитектурного решения — см. п. 6, 7).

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

### 5. Приведение в порядок папок экспорта — удаление дублей и архивация

**Решение (2026-07-03, уточнено):**

- **Место:** `WorkerCommandHandler.Execute()`, перед `CheckFreshResult`.
- **Защита от нагрузки:** реестр `HKCU\SOFTWARE\RevitBIMFusion\Cleanup\LastCleanupDate` (строка `yyyy-MM-dd`). Если дата совпадает с сегодняшней — cleanup не выполняется. Реестр надёжнее файлового маркера — пользователь случайно не удалит.
- **Папки:** подпапки экспорта — `03_PDF`, `02_DWG` (рекурсивно). `05_NWC` и `06_DATA` исключены — не чистим.
- **Фильтр по формату:** в каждой папке обрабатываются только файлы соответствующего расширения:
  - `03_PDF` → только `*.pdf`
  - `02_DWG` → только `*.dwg`
- **Старый файл** = `LastWriteTimeUtc` старше 100 дней.

**Посторонние файлы:** любые файлы не соответствующего формата (не `*.pdf` в `03_PDF`, не `*.dwg` в `02_DWG`) — удалять безусловно. Не архивировать.

**Политика для профильных файлов (соответствующего формата):**

Для НЕ старых (≤ 100 дней):

| Сценарий | Действие |
|----------|----------|
| Дубли (≥2 файлов с одним именем) | Самый новый из дублей → в `#_АРХИВ` |
| Уникальный файл (нет дублей) | → в `#_АРХИВ` |
| Остальные дубли (не самый новый) | Удалить |

Для СТАРЫХ (> 100 дней):

| Сценарий | Действие |
|----------|----------|
| Уникальный файл (нет дублей) | Не трогать |
| Дубли (≥2 файлов с одним именем) | Оставить 3 самых свежих. Остальные: `< 30 МБ` → удалить, `>= 30 МБ` → в `#_АРХИВ` |

**Алгоритм (per подпапка, рекурсивно):**
1. Прочитать реестр: `HKCU\SOFTWARE\RevitBIMFusion\Cleanup\LastCleanupDate` → если совпадает с сегодня — return.
2. Рекурсивно обойти **все** файлы в подпапке.
3. Разделить на профильные (соответствуют формату папки) и посторонние.
4. Посторонние файлы → удалить (безусловно, без архивации).
5. Профильные файлы → сгруппировать по `Path.GetFileName()`. Для каждой группы:
   - Отсортировать по `LastWriteTimeUtc` (сначала новые).
   - Разделить на старые (> 100 дней) и не старые (≤ 100 дней):
     - **Не старые:** самый новый файл в группе → в архив. Остальные дубли → удалить.
     - **Старые:** если уникальный → не трогать. Если дублей ≥2 → оставить 3 самых свежих; остальные: `< 30 МБ` удалить, `>= 30 МБ` в архив.
6. Записать в реестр `LastCleanupDate` = сегодня.

**Архив:** папка `#_АРХИВ` в **корневой папке экспорта** (уровень рядом с `03_PDF/`, `02_DWG/` и т.д.). Создаётся при первом перемещении. Внутри архива файлы раскладываются по подпапкам с датой их `LastWriteTimeUtc` (формат `yyyy-MM-dd`):

```
#_АРХИВ/
  2026-07-01/
    BuildingB.pdf
  2025-12-01/
    BuildingB.pdf
```

При совпадении имён внутри одной даты — перезаписывать (старый в архиве не нужен).

**Реализация:** новый файл `CommonUtils/FileSystem/ExportFolderCleaner.cs` (метод `CleanupExportDirs(baseExportDir, logger)`). Для работы с реестром используются существующие паттерны из проекта (`Microsoft.Win32`, `Registry.CurrentUser`).

### 6. Проанализировать прочие потенциальные проблемы экспорта из Revit

Собрать список рисков (память, блокировки файлов, сеть, права доступа и т.д.).

### 7. Продумать анализ критических багов при экспорте

Как детектировать и логировать критические сбои экспорта для последующего разбора.

### 14. ✅ Выполнено (2026-07-03): DATA export — агрегированный Markdown-снимок элементов

**Решение:** экспорт агрегированного снимка элементов в Markdown — человекочитаемый формат, не требующий внешних зависимостей для просмотра.

**Что сделано:**
- `DataExportProcessor` — процессор данных, вызывается через `_commandMap["DATA"]`
- `ElementDataExporter` — сбор элементов через `ParameterFilterElement.GetAllFilterableCategories()` + `ElementMulticategoryFilter`
- `ElementDataAggregator` — группировка по категориям/типам, Markdown-генерация

**Формат вывода:** `06_DATA/{RevitFileName}.md` — Markdown-файл с группировкой элементов по категориям и типам.

Комментарий в `IExportProcessor.cs` (строка 23) — устарел, обновлён.


### 18. Единая кодировка UTF-8 без BOM во всех .md файлах проекта

**Статус:** не сделано.
2 файла (ExportModule/AGENTS.md, RevitBIMFusion/AGENTS.md) имеют UTF-8 BOM (\xef\xbb\xbf) в начале, остальные .md файлы — без BOM.
**Решение:** убрать BOM из этих двух файлов для единообразия.

---

## 📊 Инвентаризация кодовой базы (2026-07-04)

Сводка «что не реализовано» по результатам аудита всех проектов, потоков и конфигураций:

| # | Задача | Тип | Приоритет | Статус |
|:-:|--------|:---:|:---------:|:------:|
| 19 | IFC export processor | New feature | 🔴 | Нет кода |
| 19 | BIMDOC export processor | New feature | 🔴 | Нет кода |
| 19 | CLASHREP export processor | New feature | 🔴 | Нет кода |
| 19 | AUTORES export processor | New feature | 🔴 | Нет кода |
| 14 | DATA → Markdown снимок элементов | Feature | ✅ | Реализовано |
| 15 | Per-file logging lifecycle | Infrastructure | 🟠 | Нет кода |
| 3 | Skip completed tasks | Optimisation | 🟡 | Нет кода |
| 5 | Export folder cleanup | Maintenance | 🟡 | Нет кода |
| 16 | TaskFile self-deletion | Contract | 🟡 | Частично (docs обновлены, кода нет) |
| 2 | ViewSheet boundary clipping | Fix | 🟡 | Нет кода |
| 21 | Docs/Modules.md отсутствует | Docs | 🟡 | Файл не создан |
| 8 | Disable auto-open folder | UX | 🟢 | Нет кода |
| 4 | NWC export validation | Testing | 🟢 | Not started |
| 6 | Risk analysis | Analysis | 🟢 | Not started |
| 7 | Critical bug detection | Analysis | 🟢 | Not started |
| 17 | correlationId schema | Design | 🟢 | Open question |
| 18 | UTF-8 BOM cleanup | Chore | 🟢 | Не сделано |