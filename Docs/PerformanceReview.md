# Обзор производительности (Revit API + .NET)

Дата анализа: 2026-07-17. Область: горячие пути экспорта (PDF/NWC/DATA), хелперы Revit API, логирование.
Приоритеты проекта (стабильность → простота → производительность) учтены: рекомендуются только правки,
не усложняющие код, с реальным эффектом на пакетном экспорте больших моделей.

## Сводка

| # | Приоритет | Файл | Проблема |
|---|-----------|------|----------|
| 1 | Высокий | `RevitUtils/Models/SheetBrowserComparer.cs` | Чтение параметров из API при каждом сравнении в сортировке (O(n·log n) обращений к API) |
| 2 | Высокий | `CommonUtils/Logging/AppLogger.cs` | Открытие/закрытие файла на каждую строку лога |
| 3 | Высокий | `RevitUtils/Helpers/TitleBlockHelper.cs` | Дублирующие коллекторы и транзакции на каждый лист |
| 4 | Средний | `ExportModule/Services/ElementDataExporter.cs` | `GetOrderedParameters()` и `doc.GetElement(typeId)` на каждый элемент модели |
| 5 | Средний | `RevitUtils/Helpers/TitleBlockHelper.cs` | `sheet.HideElements([id])` по одному элементу вместо пакетного вызова |
| 6 | Низкий | `ExportModule/Services/NwcViewService.cs` | LINQ-фильтр по имени вместо нативного `FilterStringRule` |
| 7 | Низкий | `RevitUtils/Diagnostics/RevitProcessWatchdog.cs` | Поля, читаемые из другого потока, без `volatile` |
| 8 | Низкий | `ExportModule/Services/PdfFilesMerger.cs` | `PdfReader` создаётся до проверки существования файла |

---

## 1. SheetBrowserComparer — чтение параметров при каждом Compare (высокий)

[SheetBrowserComparer.cs:86](RevitUtils/Models/SheetBrowserComparer.cs:86)

`Compare(x, y)` для каждой пары листов заново вызывает `GetParamValueString`, который идёт в Revit API:
`get_Parameter(...)`, а для shared-параметров — `FindParameterById`, перебирающий **все** параметры листа через
`GetOrderedParameters()` (само по себе дорогой вызов: он сортирует и маршалит весь набор параметров).
При сортировке N листов компаратор вызывается ~N·log N раз, то есть на 200 листах с 2 правилами группировки —
тысячи полных перечислений параметров через COM-interop.

**Рекомендация — schema «decorate-sort-undecorate»:** один проход по листам, для каждого построить массив
строковых ключей (значения по каждому `FolderOptions` + сортировочный параметр + номер + имя), затем сортировать
кортежи ключей чисто в памяти без обращений к API:

```csharp
var keyed = sheets.Select(s => (Sheet: s, Keys: BuildSortKeys(s))).ToList();
keyed.Sort((a, b) => CompareKeys(a.Keys, b.Keys));
```

Это убирает и повторный `GetOrderedParameters()` в `FindParameterById` — параметры каждого листа читаются ровно один раз.

## 2. AppLogger — File.AppendAllText на каждую запись (высокий)

[AppLogger.cs:98](CommonUtils/Logging/AppLogger.cs:98)

`File.AppendAllText` открывает и закрывает файловый дескриптор на каждую строку. При пакетном экспорте
логируется каждый лист (`SheetExportService` пишет `LogDebug` на лист, плюс warn/info по ходу печати) —
это сотни open/write/close системных вызовов, каждый ~0.1–1 мс на HDD/сетевых профилях, под тем же `lock`,
на UI-потоке Revit.

**Рекомендация:** держать открытый `StreamWriter` (`FileShare.Read`, `AutoFlush = true`) на время жизни
логгера и закрывать его в `LogManager.Shutdown()`. `AutoFlush = true` сохраняет текущую гарантию
«запись видна сразу» (важно для post-mortem после kill от watchdog), но убирает open/close на каждую строку.

Попутно: `try/catch` продублирован в `Write` и `WriteLine` — достаточно одного.

## 3. TitleBlockHelper — дублирующая работа на каждый лист (высокий)

[TitleBlockHelper.cs:14](RevitUtils/Helpers/TitleBlockHelper.cs:14), [TitleBlockHelper.cs:146](RevitUtils/Helpers/TitleBlockHelper.cs:146)

Для каждого листа в `PrinterPdfProcessor.TryPrintSingleSheet` выполняются подряд
`CropViewportsToTitleblock` и `HideElementsOutsideTitleblock`, и каждый:

1. заново ищет штамп отдельным `FilteredElementCollector(doc, sheet.Id)` (`FindTitleBlock`) и заново берёт
   `get_BoundingBox(sheet)` — 2 коллектора и 2 bounding box на лист, хотя `SheetModelHelper.GetTitleBlocksBySheetId`
   **уже построил** словарь «лист → штамп» на этапе сбора `SheetModel`;
2. открывает собственную транзакцию — 2 транзакции (и 2 регенерации на Commit) на лист вместо одной.

**Рекомендации:**
- Пробросить `ElementId` штампа (или сам bounding box) через `SheetModel` и убрать оба вызова `FindTitleBlock`.
- Объединить crop и hide в одну транзакцию на лист: одна регенерация вместо двух.
- `doc.Regenerate()` перед `trx.Commit()` в [TitleBlockHelper.cs:48](RevitUtils/Helpers/TitleBlockHelper.cs:48)
  избыточен — Commit сам регенерирует модель; вызов нужен только если результаты читаются до Commit (здесь — нет).

## 4. ElementDataExporter — параметры и типы на каждый элемент (средний)

[ElementDataExporter.cs:42](ExportModule/Services/ElementDataExporter.cs:42)

Проход по всем не-типовым элементам модели, и на каждый:

- `GetOrderedParameters()` — сортирует и маршалит полный набор параметров, хотя нужны только имена.
  `element.Parameters` (или `element.ParametersMap`) дешевле: без сортировки, тот же результат для `HashSet`.
- `doc.GetElement(typeId)` + `type.Name` — на модели в 100k элементов это 100k резолвов, хотя различных
  типов на порядки меньше. Кэш `Dictionary<ElementId, string>` «typeId → имя типа» сводит это к числу типов.
- Имена параметров у элементов одного типа почти всегда совпадают — кэш набора имён по `typeId`
  (по крайней мере для типовых параметров) сокращает объём маршалинга ещё на порядок. Это опционально:
  сначала измерить, хватит ли первых двух пунктов.

## 5. HideElements по одному элементу (средний)

[TitleBlockHelper.cs:237](RevitUtils/Helpers/TitleBlockHelper.cs:237)

```csharp
foreach (ElementId id in toHide)
    if (elem?.CanBeHidden(sheet) == true)
        sheet.HideElements([id]);   // вызов API на каждый элемент
```

`HideElements` принимает коллекцию — API рассчитан на пакетный вызов, каждый отдельный вызов дороже
(проверки, инвалидация). Собрать `List<ElementId>` из прошедших `CanBeHidden` и вызвать `HideElements` один раз.

## 6. NwcViewService — фильтр по имени через LINQ (низкий)

[NwcViewService.cs:118](ExportModule/Services/NwcViewService.cs:118)

`.Where(e => e.Name.StartsWith("#"))` маршалит каждый элемент вида в managed-код ради чтения имени.
Нативная альтернатива, выполняющаяся внутри Revit:

```csharp
var rule = ParameterFilterRuleFactory.CreateBeginsWithRule(
    new ElementId(BuiltInParameter.ALL_MODEL_INSTANCE_NAME), "#", false);
collector.WherePasses(new ElementParameterFilter(rule));
```

Оговорка: `Element.Name` не всегда совпадает с `ALL_MODEL_INSTANCE_NAME` для всех категорий — при переходе
проверить на реальной модели. Если семантика важнее — оставить как есть и пометить `ponytail:`-комментарием.
Приоритет низкий: вызывается один раз на экспорт, на одном виде.

## 7. RevitProcessWatchdog — межпоточная видимость полей (низкий)

[RevitProcessWatchdog.cs:18](RevitUtils/Diagnostics/RevitProcessWatchdog.cs:18)

`_lastIdleTickUtc` пишется UI-потоком (Idling), читается потоком таймера; `_suspended` — аналогично.
Без `volatile`/`Interlocked` JIT вправе кэшировать значение в регистре, а запись `DateTime` (8 байт) на x86
не атомарна. Практический риск невелик (тик каждые 30 с), но исправление — одна строка: хранить
`long _lastIdleTicks` и работать через `Interlocked.Exchange`/`Interlocked.Read`, `_suspended` пометить `volatile`.

## 8. PdfFilesMerger — PdfReader до проверки файла (низкий, корректность)

[PdfFilesMerger.cs:59](ExportModule/Services/PdfFilesMerger.cs:59)

```csharp
using PdfReader reader = new(tempPath);            // бросит исключение при tempPath == null / нет файла
if (!string.IsNullOrWhiteSpace(tempPath) && File.Exists(tempPath))
```

Конструктор `PdfReader` читает файл **до** проверки, которая должна его защищать: при отсутствующем temp-файле
вместо аккуратного пропуска листа получится исключение на весь merge (перехватится выше, но упадёт весь файл,
а не один лист). Перенести проверку выше конструктора.

---

## Что уже сделано правильно (не трогать)

- `GetElementCount()` вместо LINQ `Count()` в `ExportCoordinator.CanExport` — нативный подсчёт.
- Быстрые фильтры (`OfClass`, `OfCategory`, `ElementMulticategoryFilter`) стоят до медленных LINQ-фильтров.
- `SheetModelHelper.GetTitleBlocksBySheetId` — один коллектор + словарь вместо поиска штампа на каждый лист
  (осталось переиспользовать его в `TitleBlockHelper`, см. п. 3).
- `ElementDataAggregator` — чистая группировка через `Dictionary.TryGetValue`, без LINQ `GroupBy`-аллокаций.
- `StringBuilder` в форматировании логов и Markdown; структурированное логирование без ручной конкатенации.
- Одна `doc.Regenerate()` на лист после всех crop'ов, а не после каждого viewport'а.
- `VirtualPrinterQueue` — `WaitHandle.WaitAny` по мьютексам вместо polling-цикла.

## Замечания вне кода (методика)

- **Транзакции:** держать правило «одна транзакция на логическую операцию с листом». Каждый `Commit` — регенерация;
  на пакетной печати транзакции — главный множитель времени после самого драйвера печати.
- **`FileValidator.VerifyFileWithRetry`** (500 × 500 мс на UI-потоке) — по дизайну ждёт драйвер принтера,
  но интервал стоит сделать нарастающим (100 → 250 → 500 мс): типичный файл появляется за доли секунды,
  и сейчас минимальная цена ожидания — 500 мс на каждый лист.
- Прежде чем внедрять пп. 4/6, замерить на реальной модели (простой `Stopwatch` вокруг экспорта DATA/NWC):
  оптимизации interop-путей оправданы только при подтверждённой доле в общем времени.
