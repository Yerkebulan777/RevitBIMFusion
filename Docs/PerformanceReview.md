# Обзор производительности (Revit API + .NET)

Дата анализа: 2026-07-17. Обновлено: 2026-07-17 (все пункты закрыты, кроме №6 — сознательно пропущен). Область: горячие
пути экспорта (PDF/NWC/DATA), хелперы Revit API, логирование. Приоритеты проекта (стабильность → простота →
производительность) учтены: реализованы только правки, не усложняющие код и без изменения публичного поведения
для вызывающего кода (сигнатуры Revit-команд, форматы вывода — без изменений).

## Сводка

| # | Приоритет | Файл | Проблема | Статус |
|---|-----------|------|----------|--------|
| 1 | Высокий | `RevitUtils/Models/SheetBrowserComparer.cs` | Чтение параметров из API при каждом сравнении в сортировке (O(n·log n) обращений к API) | ✅ исправлено |
| 2 | Высокий | `CommonUtils/Logging/AppLogger.cs` | Открытие/закрытие файла на каждую строку лога | ✅ исправлено |
| 3 | Высокий | `RevitUtils/Helpers/TitleBlockHelper.cs` | Дублирующие коллекторы и транзакции на каждый лист | ✅ исправлено |
| 4 | Средний | `ExportModule/Services/ElementDataExporter.cs` | `doc.GetElement(typeId)` на каждый элемент модели | ✅ исправлено (частично, см. п.4) |
| 5 | Средний | `RevitUtils/Helpers/TitleBlockHelper.cs` | `sheet.HideElements([id])` по одному элементу вместо пакетного вызова | ✅ исправлено |
| 6 | Низкий | `ExportModule/Services/NwcViewService.cs` | LINQ-фильтр по имени вместо нативного `FilterStringRule` | ⏭ сознательно пропущено |
| 7 | Низкий | `RevitUtils/Diagnostics/RevitProcessWatchdog.cs` | Поля, читаемые из другого потока, без `volatile` | ✅ исправлено (позже класс удалён — см. раздел 7) |
| 8 | Низкий | `ExportModule/Services/PdfFilesMerger.cs` | `PdfReader` создаётся до проверки существования файла | ✅ исправлено |

Сборка проверена на всех трёх обязательных конфигурациях (`Debug.R19`/net47, `Debug.R23`/net48, `Debug.R26`/net8.0-windows) —
0 ошибок, 0 предупреждений. `gitnexus detect_changes` подтвердил, что затронуты только ожидаемые вызывающие цепочки.

---

## 1. SheetBrowserComparer — чтение параметров при каждом Compare (высокий)

[SheetBrowserComparer.cs:86](RevitUtils/Models/SheetBrowserComparer.cs:86)

`Compare(x, y)` для каждой пары листов заново вызывает `GetParamValueString`, который идёт в Revit API:
`get_Parameter(...)`, а для shared-параметров — `FindParameterById`, перебирающий **все** параметры листа через
`GetOrderedParameters()` (само по себе дорогой вызов: он сортирует и маршалит весь набор параметров).
При сортировке N листов компаратор вызывается ~N·log N раз, то есть на 200 листах с 2 правилами группировки —
тысячи полных перечислений параметров через COM-interop.

**Реализовано — schema «decorate-sort-undecorate»:** конструктор `SheetBrowserComparer` теперь принимает полный список
листов и один раз строит `Dictionary<ElementId, string[]>` ключей сортировки (папки → параметр сортировки → номер → имя).
`Compare` больше не трогает Revit API — только `string.Compare` по закэшированным массивам. `SheetSortingService.GetOrderedSheets` —
единственный вызывающий код — обновлён (передаёт список листов в конструктор). Публичная сигнатура метода `GetOrderedSheets`
не изменилась.

## 2. AppLogger — File.AppendAllText на каждую запись (высокий)

[AppLogger.cs:98](CommonUtils/Logging/AppLogger.cs:98)

`File.AppendAllText` открывает и закрывает файловый дескриптор на каждую строку. При пакетном экспорте
логируется каждый лист (`SheetExportService` пишет `LogDebug` на лист, плюс warn/info по ходу печати) —
это сотни open/write/close системных вызовов, каждый ~0.1–1 мс на HDD/сетевых профилях, под тем же `lock`,
на UI-потоке Revit.

**Реализовано:** `AppLogger` теперь `IDisposable` и держит открытый `StreamWriter` (append-режим, `AutoFlush = true`)
на время жизни логгера — открывается лениво при первой записи, закрывается в `Dispose()`. `AutoFlush = true` сохраняет
текущую гарантию «запись видна сразу» (важно для post-mortem после kill от watchdog), но убирает open/close на каждую
строку. `LogManager.Initialize` и `LogManager.Shutdown` вызывают `Dispose()` на заменяемом/останавливаемом логгере —
дескриптор файла освобождается сразу, а не по GC. Публичная сигнатура `Write(...)` не изменилась.

## 3. TitleBlockHelper — дублирующая работа на каждый лист (высокий)

[TitleBlockHelper.cs:14](RevitUtils/Helpers/TitleBlockHelper.cs:14), [TitleBlockHelper.cs:146](RevitUtils/Helpers/TitleBlockHelper.cs:146)

Для каждого листа в `PrinterPdfProcessor.TryPrintSingleSheet` выполнялись подряд
`CropViewportsToTitleblock` и `HideElementsOutsideTitleblock`, и каждый:

1. заново искал штамп отдельным `FilteredElementCollector(doc, sheet.Id)` (`FindTitleBlock`) и заново брал
   `get_BoundingBox(sheet)` — 2 коллектора и 2 bounding box на лист;
2. открывал собственную транзакцию — 2 транзакции (и 2 регенерации на Commit) на лист вместо одной.

**Реализовано:** оба метода объединены в один — `TitleBlockHelper.CropAndHideOutsideTitleblock(doc, sheet, logger)`.
Штамп и его bounding box ищутся один раз, обрезка viewport'ов и скрытие элементов идут в одной транзакции
(`"Crop viewports and hide elements outside titleblock"`). Скрытие элементов обёрнуто в собственный `try/catch`
*внутри* этой транзакции — если оно упадёт, ошибка логируется, но не откатывает уже выполненную обрезку
(сохранена исходная семантика «hide — best-effort, crop — обязателен»). `PrinterPdfProcessor.TryPrintSingleSheet` —
единственный вызывающий код — обновлён на новый метод.

Оставлено без изменений намеренно: `doc.Regenerate()` после обрезки перед `trx.Commit()`
([TitleBlockHelper.cs:47](RevitUtils/Helpers/TitleBlockHelper.cs:47)) — при первом прогоне показалось избыточным
(Commit сам регенерирует модель), но `HideElementsOutsideTitleblock`-часть читает актуальные `BoundingBoxXYZ`
элементов той же транзакции сразу после обрезки, поэтому regenerate здесь может быть значимым; убирать его без
тестов на реальной модели рискованно для стабильности печати — сознательно не трогали.

## 4. ElementDataExporter — параметры и типы на каждый элемент (средний)

[ElementDataExporter.cs:42](ExportModule/Services/ElementDataExporter.cs:42)

Проход по всем не-типовым элементам модели, и на каждый — `doc.GetElement(typeId)` + `type.Name`: на модели
в 100k элементов это 100k резолвов, хотя различных типов на порядки меньше.

**Реализовано:** `Dictionary<ElementId, string?>` «typeId → имя типа», построенный на время одного вызова
`Export(...)`, сводит число резолвов типа к числу различных типов в модели.

**Пересмотрено при реализации:** первоначальная рекомендация «заменить `GetOrderedParameters()` на
`element.Parameters` — дешевле, без сортировки» **оказалась неверной** и не применена. Проверка по документации
Revit API показала обратное: `Element.Parameters` не быстрее и может возвращать дубликаты и «необычные»
параметры, тогда как `GetOrderedParameters()` — рекомендуемый Autodesk способ получения чистого набора видимых
параметров и в ряде замеров быстрее. Менять на `element.Parameters` значило бы разменять корректность вывода
(другой, менее предсказуемый набор параметров в отчёте) на недоказанный выигрыш — не сделано.

## 5. HideElements по одному элементу (средний)

[TitleBlockHelper.cs](RevitUtils/Helpers/TitleBlockHelper.cs)

Было:
```csharp
foreach (ElementId id in toHide)
    if (elem?.CanBeHidden(sheet) == true)
        sheet.HideElements([id]);   // вызов API на каждый элемент
```

`HideElements` принимает коллекцию — API рассчитан на пакетный вызов, каждый отдельный вызов дороже
(проверки, инвалидация).

**Реализовано** (в рамках того же изменения, что и п. 3): собирается `List<ElementId>` из прошедших
`CanBeHidden`, `HideElements` вызывается один раз на лист — см. `TryHideElementsOutsideTitleblock`.

## 6. NwcViewService — фильтр по имени через LINQ (низкий) — сознательно пропущено

[NwcViewService.cs:118](ExportModule/Services/NwcViewService.cs:118)

`.Where(e => e.Name.StartsWith("#"))` маршалит каждый элемент вида в managed-код ради чтения имени.
Нативная альтернатива обсуждалась (`ParameterFilterRuleFactory.CreateBeginsWithRule` по
`ALL_MODEL_INSTANCE_NAME`), но **не применена**: `Element.Name` не гарантированно совпадает с
`ALL_MODEL_INSTANCE_NAME` для всех категорий элементов, и подмена фильтра без проверки на реальной модели
рискует незаметно перестать скрывать часть служебной геометрии на 3D-виде для NWC — при низкой цене (вызывается
один раз за экспорт, на одном виде) риск не оправдан. Оставлено как есть.

## 7. RevitProcessWatchdog — межпоточная видимость полей (низкий)

`RevitUtils/Diagnostics/RevitProcessWatchdog.cs:18` (файл удалён).

`_lastIdleTickUtc` писался UI-потоком (Idling), читался потоком таймера; `_suspended` — аналогично.
Без `volatile`/`Interlocked` JIT вправе кэшировать значение в регистре, а запись `DateTime` (8 байт) на x86
не атомарна.

**Реализовано:** `_lastIdleTickUtc` заменён на `long _lastIdleTickUtcTicks`, запись/чтение — через
`Interlocked.Exchange`/`Interlocked.Read`; `_suspended` помечен `volatile`.

**Класс удалён (2026-07):** дальнейший аудит показал, что kill-таймер по `Idling` неуниверсален — подписка
на `Idling` изнутри `Idling`-обработчика запрещена Revit API (`InvalidOperationException`), что блокировало
headless-режим, где на тот момент команда запускалась именно из `Idling`-обработчика (`Application.RunWorkerCommand`).
`RevitProcessWatchdog` полностью удалён вместе с `Suspend()`/`Resume()` в `TaskExecutor`. Функция
«при ошибке → запись сообщения → kill процесса» сохранена через глобальные обработчики в `Application`
(`AppDomain.CurrentDomain.UnhandledException`, `TaskScheduler.UnobservedTaskException`), вызывая
`RevitFileHelper.CloseRevitApplication` только в headless. Интерактивный Revit этими обработчиками не
роняется. См. [`Docs/BimPluginContract.md` → Crash-handling](BimPluginContract.md).

**Обновление (2026-07-22):** headless-команда больше не выполняется прямо из `Idling` — `Idling`
только поднимает `ExternalEvent`, а сам `WorkerCommandHandler.Execute` теперь вызывается из
`WorkerEventHandler.Execute` (полноценный API-контекст). Причина: `Idling` запрещает менять
`ActiveView`, что валило PDF-печать на каждом листе (`Setting active view is temporarily disabled`).
См. [`RevitBIMFusion/AGENTS.md` → Startup Flow](../RevitBIMFusion/AGENTS.md).

## 8. PdfFilesMerger — PdfReader до проверки файла (низкий, корректность)

[PdfFilesMerger.cs](ExportModule/Services/PdfFilesMerger.cs)

Было:
```csharp
using PdfReader reader = new(tempPath);            // бросит исключение при tempPath == null / нет файла
if (!string.IsNullOrWhiteSpace(tempPath) && File.Exists(tempPath))
```

Конструктор `PdfReader` читал файл **до** проверки, которая должна была его защищать: при отсутствующем
temp-файле вместо аккуратного пропуска листа получалось исключение.

**Реализовано:** проверка `IsNullOrWhiteSpace`/`File.Exists` перенесена перед созданием `PdfReader`, с ранним
`return false` для этого листа.

---

## Что уже сделано правильно (не трогать)

- `GetElementCount()` вместо LINQ `Count()` в `ExportCoordinator.CanExport` — нативный подсчёт.
- Быстрые фильтры (`OfClass`, `OfCategory`, `ElementMulticategoryFilter`) стоят до медленных LINQ-фильтров.
- `SheetModelHelper.GetTitleBlocksBySheetId` — один коллектор + словарь вместо поиска штампа на каждый лист
  (используется при сборе `SheetModel`; `TitleBlockHelper.CropAndHideOutsideTitleblock` ищет штамп отдельно —
  специфично для конкретного листа при печати, объединение с этим словарём не делалось, см. п. 3).
- `ElementDataAggregator` — чистая группировка через `Dictionary.TryGetValue`, без LINQ `GroupBy`-аллокаций.
- `StringBuilder` в форматировании логов и Markdown; структурированное логирование без ручной конкатенации.
- Одна `doc.Regenerate()` на лист после всех crop'ов, а не после каждого viewport'а.
- `VirtualPrinterQueue` — `WaitHandle.WaitAny` по мьютексам вместо polling-цикла.

## Замечания вне кода (методика)

- **Транзакции:** держать правило «одна транзакция на логическую операцию с листом». Каждый `Commit` — регенерация;
  на пакетной печати транзакции — главный множитель времени после самого драйвера печати.
- **`FileValidator.VerifyFileWithRetry`** (500 × 500 мс на UI-потоке) — по дизайну ждёт драйвер принтера,
  но интервал стоит сделать нарастающим (100 → 250 → 500 мс): типичный файл появляется за доли секунды,
  и сейчас минимальная цена ожидания — 500 мс на каждый лист. Не реализовано в этом проходе (не входило
  в исходный список из 8 пунктов) — кандидат для отдельной задачи.
- П. 6 (нативный фильтр в `NwcViewService`) сознательно не реализован — риск смены семантики фильтрации
  перевешивает пользу от одного вызова на экспорт; см. раздел 6.

## Как проверялось

- Перед правкой каждого символа — `gitnexus impact` (upstream) для оценки блаcт-радиуса.
- После всех правок — `gitnexus detect_changes(scope: "all")`: список затронутых символов совпал с ожидаемым
  (файлы из таблицы выше + их единственные вызывающие цепочки), новых незапланированных зависимостей не появилось.
- Сборка: `dotnet build -c Debug.R19` (net47/Revit 2019), `Debug.R23` (net48/Revit 2023), `Debug.R26`
  (net8.0-windows/Revit 2026) — все три прошли без ошибок и предупреждений.
- Публичные сигнатуры, видимые за пределами затронутых файлов, не менялись, кроме внутреннего API
  `TitleBlockHelper` (слияние `CropViewportsToTitleblock` + `HideElementsOutsideTitleblock` →
  `CropAndHideOutsideTitleblock`) и конструктора `SheetBrowserComparer` (добавлен параметр `sheets`) —
  оба заранее проверены: единственный вызывающий код в каждом случае найден и обновлён.
- Ручного прогона в Revit (печать реальной модели, генерация DATA-отчёта) в рамках этой сессии не делалось —
  агент работает без доступа к запущенному Revit. Рекомендуется прогнать `Debug.R25`/`Debug.R26` с реальным
  проектом перед релизом, особенно сценарий печати PDF (изменена транзакционная семантика в п. 3).
