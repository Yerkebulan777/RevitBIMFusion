# Аудит кодовой базы — RevitBIMFusion

> **Дата:** 2026-06-16  
> **Аудитор:** Senior C# / Revit API reviewer  
> **Метод:** Static analysis + cross-reference, без запуска кода  
> **Охват:** ~85 .cs файлов, 5 модулей, ~6 600 LOC, 3 целевые платформы (R19 / R23 / R26)  
> **Контекст:** Предыдущие аудиты — в [`Docs/Recommendations.md`](Recommendations.md) (best-practices score 76/100, 2026-06-15) и [`ExportModule/AGENTS.md`](../ExportModule/AGENTS.md) (M0–M1 закрыты, M2.6 in progress)
>
> **Исторический снапшот:** часть находок уже закрыта после аудита. Актуальный backlog ведётся в [`ROADMAP.md`](../ROADMAP.md), текущие рекомендации — в [`Docs/Recommendations.md`](Recommendations.md).

---

## 0. Сводка

| Severity | Кол-во | Что сделано с этим |
|----------|-------:|--------------------|
| **🔴 CRITICAL** | **8** | Требует фикса в течение 1–2 дней (блокер для production) |
| **🟠 HIGH** | **18** | Требует фикса в текущем milestone (M3.6 / M5) |
| **🟡 MEDIUM** | **22** | Backlog, приоритет по контексту |
| **🟢 LOW** | **15** | Косметика / DRY / code-style |
| **🔒 SECURITY** | **4** | Требует фикса до public release |
| **🌐 CROSS-PLAT** | **5** | Ломает сборку или рантайм на R19/R23/R26 |
| **📐 ARCH/DOC** | **6** | Рассинхронизация AGENTS.md ↔ код |
| **ИТОГО** | **78** | |

**Общее состояние:** Архитектура — дисциплинированная (нет async в `Execute`, нет пустых `catch {}`, immutable DTO, явная DI-регистрация, тонкие слои зависимостей). **Критические баги сосредоточены в обработчиках ошибок и transaction management**, не в основной логике экспорта.

**Top-3 действия прямо сейчас** (всего ~30 минут, эффект — критический):

1. `RevitUtils/Helpers/TransactionHelper.cs:40` — инвертирован `!doc.IsModifiable` (текущий код делает helper бесполезным).
2. `RevitBIMFusion/Commands/Dispatched/NwcCommand.cs:7-8` — `TransactionMode.ReadOnly` блокирует транзакции NWC-процессора.
3. `RevitBIMFusion/Infrastructure/Worker/MockBimTaskExecutor.cs:16` — `static Random` без lock (thread-safety) + 5-15 сек UI-freeze через `Thread.Sleep`.

---

## 1. 🔴 CRITICAL (8) — блокер для production

### C-1. `TransactionHelper.CanCreateTransaction` — инвертированная логика

**Файл:** `RevitUtils/Helpers/TransactionHelper.cs:40`

```csharp
public static bool CanCreateTransaction(Document doc) =>
    doc != null && doc.IsValidObject && !doc.IsReadOnly && !doc.IsModifiable;
```

В Revit API `IsModifiable == true` означает «документ можно менять, активной транзакции нет» — то есть **именно тогда, когда транзакцию можно создавать**. Текущий код требует `!IsModifiable`, поэтому helper **никогда не вернёт `true` для нормального документа**. Эффект: `TransactionHelper.CreateTransaction` — no-op, а `ViewHelper.CreatePlanView`, `GlobalParamHelper.GetOrCreateGlobalParameter` и т.д. **молча** пишут в документ вне транзакции (Revit бросит `InvalidOperationException` позже, либо изменения останутся незафиксированными).

**Фикс:** убрать `!` перед `IsModifiable`.

```csharp
public static bool CanCreateTransaction(Document doc) =>
    doc != null && doc.IsValidObject && !doc.IsReadOnly && doc.IsModifiable;
```

**Blast radius:** все callers `TransactionHelper.CreateTransaction` в `RevitUtils` (ViewHelper, GlobalParamHelper, LinkHelper, PerformanceAdviser).

### C-2. NWC-процессор пишет документ в ReadOnly-режиме команды

**Файлы:**
- `RevitBIMFusion/Commands/Dispatched/NwcCommand.cs:7-8` — `[CommandBehavior(TransactionMode.ReadOnly, ...)]`
- `ExportModule/Processors/NwcExportProcessor.cs:165-194, 236-249` — `new Transaction(doc, ...)` внутри processor-а

Команда помечена `ReadOnly`, но processor открывает собственные транзакции (создание 3D-вида + cleanup в `finally`). Revit бросит `InvalidOperationException("Document is read-only")`, который ловится в `catch (ApplicationException)` и **проглатывается как warning** — в `ResultFile` уходит «success», которого не было.

**Фикс:** переключить dispatched command на `TransactionMode.Manual` (NWC-экспорт действительно модифицирует документ — создаёт временный 3D-вид).

### C-3. `MockBimTaskExecutor` — `static Random` без lock + UI-freeze

**Файл:** `RevitBIMFusion/Infrastructure/Worker/MockBimTaskExecutor.cs:16, 44`

```csharp
private static readonly Random Rng = new();       // line 16
…
Thread.Sleep(delay * 1000);                       // line 44 — 5-15 сек UI
```

`System.Random` не thread-safe. Worker может вызывать `executor.Execute` параллельно (Telegram Bot multi-worker) — `Random.Next` вернёт 0 или `IndexOutOfRangeException`. Плюс `Thread.Sleep` на UI-потоке Revit = заморозка.

**Фикс:** `Random.Shared` (net6+) или `new Random(Guid.NewGuid().GetHashCode())` per-call. Заменить `Thread.Sleep` на `await Task.Delay` (требует async-обёртку в `IBimTaskExecutor`) или вынести Mock за пределы production-пути через `#if DEBUG`.

### C-4. `WorkerCommandHandler.WriteSafe` — race в условии + удаление task-файла

**Файл:** `WorkerBridge/Commands/WorkerCommandHandler.cs:81-98`

```csharp
if (revitResult != Result.Cancelled || resultFilePath is not null)   // ❌ ||
```

Должно быть `&&` (только пишем при **не**-Cancelled **И** есть path). Текущая формулировка пишет result **всегда** когда path задан — даже при `Cancelled`, что нарушает documented contract из AGENTS.md. Плюс `PathHelper.CleanupFiles([taskFilePathForCleanup])` (line 96) удаляет **task-файл**, который Worker только что прочитал — если Worker не успел скопировать (async, distributed FS), **потеря task-файла** без возможности retry.

**Фикс:** `&&` + вынести cleanup task-файла в отдельный шаг (Worker сам удаляет по своему протоколу).

### C-5. `RevitCommand._logger` — кэшируется в mutable field

**Файл:** `CommonUtils/Commands/RevitCommand.cs:32, 96-114`

```csharp
private ILogger? _logger;     // line 32
…
catch { /* silently swallows */ }    // line 109-112
```

`RevitCommand` instance живёт долго (per dispatched type), `_logger` кэшируется при первом `Execute`. Для одного и того же command type при нескольких invocation-ах — `_logger` один и тот же, а `ILoggerFactory` с разных scope-ов может вернуть **разные** логгеры. Плюс пустой `catch` на line 109-112 полностью проглатывает исключение при resolve logger.

**Фикс:** `private readonly Lazy<ILogger> _logger;` или `volatile` + логировать fail через `ILogger<RevitCommand>` из service provider.

### C-6. `Application.OnStartup` — race + двойной close logger

**Файл:** `RevitBIMFusion/Application.cs:11-27, 35-40`

1. `lock (AssemblyResolveLock) { ... _assemblyResolveHooked = true; }` — non-volatile bool, race если `OnStartup` из background thread.
2. `TaskScheduler.UnobservedTaskException += OnUnobservedTaskException` (line 22) — handler срабатывает на GC background thread, `Log.Error(innerEx)` (line 48) может выполниться **после** `Log.CloseAndFlush()` в `OnShutdown` (line 38) → `NullReferenceException`.
3. `LoggingExtensions.OnUnhandledException` (line 173) **тоже** вызывает `Log.CloseAndFlush()` — после первого flush Serilog ставит `SilentLogger`, второй `CloseAndFlush` бросает.

**Фикс:** `Interlocked.CompareExchange(ref _assemblyResolveHooked, 1, 0) == 0` + try/catch в `OnUnobservedTaskException` (молча проглатывать после shutdown).

### C-7. `SheetProcessorBase.CanExport` — скрывает причину "no sheets"

**Файл:** `ExportModule/Processors/SheetProcessorBase.cs:17-18`

`uidoc?.Document is not null && SheetModelHelper.HasSheets(uidoc.Document)`. Если документ есть, но без листов — `CanExport` возвращает `false`, и `ExportCoordinator` (line 40) вернёт generic `"preconditions not met"` без указания причины. **Пользователь увидит непонятное сообщение** вместо конкретного "no sheets to export".

**Фикс:** различать "no document" и "no sheets" в CanExport (например, enum `CanExportResult { Ready, NoDocument, NoSheets }`).

### C-8. `LoggingExtensions.HookUnhandledExceptions` — двойной flush

**Файл:** `RevitBIMFusion/Infrastructure/DependencyInjection/LoggingExtensions.cs:159-174`

См. C-6 пункт 3. После `Log.CloseAndFlush()` (line 173) Serilog переходит в `SilentLogger`, последующие `Log.Error` теряются. `Application.OnShutdown` (line 38) вызывает `Log.CloseAndFlush()` повторно — Serilog throws `"Cannot flush closed logger"`.

**Фикс:** `if (!Log.Logger.GetType().Name.Contains("Silent")) Log.CloseAndFlush();` или использовать `try { Log.CloseAndFlush(); } catch { /* already closed */ }`.

---

## 2. 🟠 HIGH (18) — текущий milestone

### H-1. N+1 collectors в `NwcExportProcessor` (×4 за одну операцию)

**Файл:** `ExportModule/Processors/NwcExportProcessor.cs:105, 132, 155, 200`

За одну NWC-операцию создаётся 4 `FilteredElementCollector`-а: `CanExport` (105), `GetOrCreate3DView` (132), fallback в `catch` (155), `HideElementsWithNamePrefix` (200). На больших моделях каждый `OfClass<View3D>()` повторно фильтрует.

**Фикс:** кэшировать `List<View3D>` в `CanExport`, reuse в `GetOrCreate3DView`. Использовать `Document.GetElements()` Cached API.

### H-2. `SheetModelHelper.GetSheetModels` — пересоздание коллектора title-blocks per call

**Файл:** `RevitUtils/Helpers/SheetModelHelper.cs:150-170`

На каждый экспорт `SheetModelHelper.GetTitleBlocksBySheetId(doc)` пересоздаёт `new FilteredElementCollector` для всех title blocks проекта. **Линейное сканирование тысяч элементов** на каждую команду. Кэш `Document.GetElements()` от Nice3point помогает частично, но не полностью.

**Фикс:** `static ConcurrentDictionary<Document, Dictionary<ElementId, FamilyInstance>> _cache` + invalidation через `DocumentChanged` event (или `DocumentReload`).

### H-3. `NwcExportProcessor.HideElementsWithNamePrefix` — нет `try/catch` вокруг `view.HideElements`

**Файл:** `ExportModule/Processors/NwcExportProcessor.cs:196-217`

`view.HideElements(elementsToHide)` (line 209) вызывается внутри транзакции. Если Revit бросит "cannot hide in view" — изменения частично применены, транзакция не откатывается.

**Фикс:** `try { view.HideElements(...); } catch (Autodesk.Revit.Exceptions.ApplicationException ex) { _logger.LogWarning(...); }`.

### H-4. `NwcExportProcessor` не должен требовать наличия sheets

**Файл:** `ExportModule/Processors/NwcExportProcessor.cs:97-117`

`CanExport` override-ит базовый, но **вызывает** `SheetModelHelper.HasSheets` через `base.CanExport` chain (через SheetProcessorBase). **NWC работает с 3D-видом, не с sheets** — NWC-документ без листов должен экспортироваться.

**Фикс:** NWC `CanExport` — `uidoc?.Document is not null` без `HasSheets`.

### H-5. `PathHelper.SanitizeForLog` — ломает UNC-пути

**Файл:** `CommonUtils/FileSystem/PathHelper.cs:127-157`

Для `\\server\share\Project\file.dwg` `directoryName.Split(DirectorySeparatorChar, AltDirectorySeparatorChar)` → `["", "", "server", "share", "Project"]` (5 элементов, на 2 больше чем ожидается). `parts.Length - 2 = 3` → skip 3 → `["share", "Project", "file.dwg"]` → join → `\\share\Project\file.dwg` — **теряем `\\server`**.

**Фикс:** специальная ветка для UNC: `if (path.StartsWith(@"\\")) { return path; }` для коротких путей, иначе сохранять префикс `\\server\share`.

### H-6. `PathHelper.GetUNCPath` — Windows-only Registry access

**Файл:** `CommonUtils/FileSystem/PathHelper.cs:162-176`

`Registry.CurrentUser.OpenSubKey("Network\\" + inputPath[0])` — `Microsoft.Win32.Registry` доступен только на Windows. На R25/R26 (net8.0-windows) работает, но архитектурно проект заявлен cross-platform. Race с network drive mapping.

**Фикс:** `#if WINDOWS` guard + `WindowsNetworkingHelper` через P/Invoke `WNetGetConnection` (надёжнее реестра).

### H-7. `ViewHelper.Create3DView` — `viewFamly.Dispose()` API misuse

**Файл:** `RevitUtils/Helpers/ViewHelper.cs:25-51`

`viewFamly.Dispose()` (line 48) в `finally`. `ViewFamilyType` в Revit — это `Element`, **не реализует `IDisposable`**. `Dispose()` вызовет `InvalidCastException` или будет no-op.

**Фикс:** убрать `viewFamly.Dispose()`. Element очищается GC.

### H-8. `ViewHelper.OpenView` — закрывает dependent views без сохранения state

**Файл:** `RevitUtils/Helpers/ViewHelper.cs:346-374`

`uv.Close()` + `uv.Dispose()` для всех views кроме текущего. На листе с dependent views — dependent views теряются без `uidoc.SaveState()`. `UIView` не реализует `IDisposable` явно (на pre-2024 API misuse).

**Фикс:** сохранять список views в локальной переменной до закрытия, использовать `uidoc.SaveAndClose()`.

### H-9. `ViewHelper.ActivateView` — misleading `lock (uidoc)`

**Файл:** `RevitUtils/Helpers/ViewHelper.cs:377-395`

`lock (uidoc)` — Revit API **не thread-safe**; lock не предотвращает вызов из non-UI thread, только сериализует в single thread (который уже должен быть UI). Misleading code.

**Фикс:** убрать `lock`, добавить проверку `Thread.CurrentThread == _uiThread` (ввести `RevitIsInUIThread` helper).

### H-10. `PathHelper.AwaitExistsFile` — `Thread.Sleep(1000)` блокирует UI

**Файл:** `CommonUtils/FileSystem/PathHelper.cs:315-334`

Comment "Thread.Sleep блокирует UI-поток Revit" (line 319) **прямо признаёт проблему**. Default `duration=300` = **5 минут блокировки** на каждую проверку.

**Фикс:** заменить на async `FileSystemWatcher` + `TaskCompletionSource`. Пометить текущий `[Obsolete]`.

### H-11. `FileValidator.VerifyFileWithRetry` — defaults не совпадают с callers

**Файл:** `ExportModule/Services/FileValidator.cs:23-28` vs `ExportModule/Processors/PrinterPdfProcessor.cs:80`

На момент аудита method defaults были `retries=3, delayMs=200`, а в `PrinterPdfProcessor` вызов был без параметров → defaults. **Историческое расхождение с AGENTS.md**. Текущее состояние после правок: `FileValidator` по умолчанию использует `5×100ms`.

**Фикс:** сделать defaults `5, 200` в методе.

### H-12. `RevitFileHelper.IsTimeOut` — параметр `timer = 100` интерпретируется как минуты

**Файл:** `RevitUtils/Helpers/RevitFileHelper.cs:26-33`

`TimeSpan.FromMinutes(timer)` — `timer = 100` минут = 1.6 часа. Без документации. Caller может думать "100 секунд".

**Фикс:** `TimeSpan.FromSeconds(timer)` или rename to `Minutes`.

### H-13. `SheetExportService.ExportSheets` — off-by-one в progress log

**Файл:** `ExportModule/Services/SheetExportService.cs:103-112`

`if (processed >= nextProgressThreshold)` — на error-сценариях (success=0, errors растёт) counter считает `processed = errors.Count` как threshold-event → **слишком частые логи** при mass-failure.

**Фикс:** использовать `(int)Math.Floor((processed - 1) / progressInterval) * progressInterval + 1`.

### H-14. `DwgExportProcessor` — return value `doc.Export` полностью игнорируется

**Файл:** `ExportModule/Processors/DwgExportProcessor.cs:50-52`

```csharp
_ = doc.Export(exportDir, safeSheetName, sheetIds, DefaultDwgOptions);
return true;
```

`doc.Export` возвращает `bool` (true = success) — **выбрасывается**. При неуспехе (нет прав, диск full, Revit internal error) `ExportSheets` запишет "success", но файл не создан. Потом `PathHelper.EstimateDirectorySize` (line 56) вернёт 0 или предыдущий размер.

**Фикс:** `if (!doc.Export(...)) { _errors.AddError(...); return false; }` + `File.Exists`.

### H-15. `SheetProcessorBase.Execute` — несоответствующий catch-стиль

**Файл:** `ExportModule/Processors/SheetProcessorBase.cs:29-33`

```csharp
catch (Exception ex)        // ❌ ловит ВСЁ
```

`ExportCoordinator.cs:59` использует `when (ex is not OutOfMemoryException and not StackOverflowException)`. **Стиль не консистентен** по проекту.

**Фикс:** привести к `when` pattern везде.

### H-16. `SheetModelHelper.GetTitleBlocksBySheetId` — redundant `WhereElementIsNotElementType`

**Файл:** `RevitUtils/Helpers/SheetModelHelper.cs:154-157`

`OfCategory(OST_TitleBlocks).OfClass(FamilyInstance).WhereElementIsNotElementType()` — `OfClass(FamilyInstance)` уже исключает ElementType. `WhereElementIsNotElementType()` избыточен.

**Фикс:** убрать.

### H-17. `BimTaskExecutor.Execute` — игнорирует `task.Options` (contract violation)

**Файл:** `RevitBIMFusion/Infrastructure/Worker/BimTaskExecutor.cs:18-62`

`task.Options` (`JsonElement?`) — per-command параметры по контракту `BimPluginContract.md` (paper size, DWG version, output folder, addBookmarks). **Полностью игнорируется**. Все параметры жёстко зашиты в `ExportRequest.FromDocument(doc, openFolderAfterExport: false)`.

**Фикс:** десериализовать `task.Options` → DTO `ExportOptions` и передавать в `ExportRequest`.

### H-18. `WorkerCommandHandler.PromptForTaskFile` — OpenFileDialog в headless

**Файл:** `WorkerBridge/Commands/WorkerCommandHandler.cs:194-206`

`OpenFileDialog.ShowDialog()` в headless server (Telegram Bot worker без GUI) — **hangs** или возвращает false. Никакого `try/catch` или detection headless mode.

**Фикс:** `if (!Environment.UserInteractive) { _logger.LogError("Task file not provided via CLI in headless mode"); return null; }`.

---

## 3. 🟡 MEDIUM (22) — backlog

| # | Файл:линия | Проблема | Фикс |
|---|------------|----------|------|
| M-1 | `ExportModule/ExportModuleModule.cs:24-29` | Docstring "Singleton to avoid captive-dependency" misleading | Переписать doc |
| M-2 | `ExportModule/Core/ExportCoordinator.cs:51-53` | `Path.GetDirectoryName(path) ?? path` → открывает файл как папку | Явная проверка `Directory.Exists` |
| M-3 | `ExportModule/Core/ExportCoordinator.cs:17-27` | Duplicate processor → silent first-wins | Throw на Debug, log+throw на Release |
| M-4 | `RevitBIMFusion/Infrastructure/Worker/BimTaskExecutor.cs:20-28` | `task.ContractVersion.Split('.')[0]` для `"1.0.0-beta"` → "1" (OK, но неинтуитивно) | `task.ContractVersion.Split('.', 2)[0]` |
| M-5 | `WorkerBridge/Core/JsonIo.cs:32` | `File.ReadAllText` без Encoding | `File.ReadAllText(path, Encoding.UTF8)` |
| M-6 | `WorkerBridge/Core/JsonIo.cs:83-96` | `.tmp` остаётся при rename failure | `try { Move; } catch { Delete(tmp); throw; }` |
| M-7 | `WorkerBridge/Core/JsonIo.cs:20-43` | `JsonSerializer.Deserialize` без schema validation | `JsonRequired` (net7+) или custom |
| M-8 | `ExportModule/Services/ErrorCollector.cs:22-27` | `AppendFormat` использует current culture | `AppendFormat(CultureInfo.InvariantCulture, ...)` |
| M-9 | `ExportModule/Services/SheetExportService.cs:73-95` | Двойное логирование: ErrorCollector + LogWarning (×250 на 500 sheets) | Логировать только при stopOnFirstError |
| M-10 | `ExportModule/Processors/NwcExportProcessor.cs:105-108` | `WhereElementIsNotElementType` + `Any` (full filter + short-circuit) | `Any(e => e.Category != null)` напрямую |
| M-11 | `RevitUtils/Helpers/ViewHelper.cs:194-234` | `_ = trx.RollBack()` return ignored | Проверять `== TransactionStatus.RolledBack` |
| M-12 | `RevitUtils/Helpers/ViewHelper.cs:428-464` | `elements.Where(e => e.CanBeHidden(activeView))` — N+1 Revit API calls | Кэш или `CanBeHiddenFilter` |
| M-13 | `RevitUtils/Helpers/ParameterHelper.cs:32-44` | `parameter.IsReadOnly` не учитывает `parameter.Definition.IsReadOnly` (built-in params) | `if (param.IsReadOnly \|\| param.Definition?.IsReadOnly == true) return false;` |
| M-14 | `RevitUtils/Helpers/SharedParamHelper.cs:28-62` | Глобальный `app.SharedParametersFilename` в `finally` конфликтует с concurrent operations | Локальный стек вместо `finally` |
| M-15 | `RevitUtils/Helpers/SharedParamHelper.cs:86-89` | `IsBindingCorrect` early return без логирования | Добавить `LogDebug` |
| M-16 | `RevitBIMFusion/Infrastructure/DependencyInjection/LoggingExtensions.cs:116-150` | `IsModuleEvent` prefix-match: `"CommonUtils.Extensions"` будет классифицирован как "CommonUtils", но "CommonUtilsModule" — нет | Использовать `==` или более строгое `StartsWith("Module.")` |
| M-17 | `RevitBIMFusion/Infrastructure/Hosting/ServiceCollectionBuilder.cs:55-81` | `LoadWorkerBridgeConfig` ловит ВСЁ в `Console.Error` (не Serilog) | Использовать `ILogger` после `CreateLogger` |
| M-18 | `RevitUtils/Helpers/RevitFileHelper.cs:74-88` | `Process.GetCurrentProcess().Kill()` + `Thread.Sleep(1000)` в `finally` | `[Obsolete("Kills Revit")]` + `#if DEBUG` |
| M-19 | `RevitUtils/Helpers/RevitFileHelper.cs:10-23` | `GetRevitVersion` для R19 возвращает 0 (нет `#elif REVIT2019`) | Добавить `#elif REVIT2019 → return 2019` |
| M-20 | `RevitUtils/Models/SheetModel.cs` | `DigitalSheetNumber` field объявлен, но нигде не используется (dead code) | Удалить или пометить `[Obsolete]` |
| M-21 | `CommonUtils/Commands/CommandContext.cs:38-40` | `sel.ToList()` — лишняя материализация | `sel.ToArray() ?? Array.Empty<ElementId>()` |
| M-22 | `RevitBIMFusion/Infrastructure/Ui/RibbonPanelBuilder.cs` | 4 кнопки (PDF/DWG/NWC/Worker) могут делить одну иконку (проверить по `Resources/Icons/`) | Уникализировать 16/32 PNG |

---

## 4. 🟢 LOW (15) — косметика / DRY

| # | Файл:линия | Замечание |
|---|------------|-----------|
| L-1 | `CommonUtils/Helpers/StringHelper.cs` | `NormalizeLength` (предположительно) — опечатка в названии (lenght) |
| L-2 | `RevitUtils/Models/SheetBrowserSorter.cs:30` | `sortedItems.Select(...).ToList()` — лишний ToList |
| L-3 | `RevitUtils/Helpers/GeometryHelper.cs:452-487` | `GetMaxHorizontalDownFaceArea` — recursion без кэширования |
| L-4 | `RevitUtils/Helpers/GeometryHelper.cs:678 LOC` | God class risk — выделить `CurveHelper`, `VolumeHelper` |
| L-5 | `CommonUtils/Commands/RevitCommand.cs:109-112` | Пустой catch без логирования |
| L-6 | `RevitBIMFusion/Infrastructure/Worker/BimTaskExecutor.cs:49` | `openFolderAfterExport: false` — magic literal |
| L-7 | `RevitBIMFusion/Application.cs:11` | `static bool _assemblyResolveHooked` — non-volatile, race-prone |
| L-8 | `RevitBIMFusion/Commands/General/StartupCommand.cs` | (файл не прочитан) — проверить наличие логики |
| L-9 | `ExportModule/Processors/PrinterPdfProcessor.cs:107-109` | `PathHelper.SanitizeForLog(finalPath)` после merge — лишний string-build |
| L-10 | `ExportModule/Processors/PrinterPdfProcessor.cs:66` | `List<(...)> printed = [];` — default capacity, resize на больших проектах | 
| L-11 | `ExportModule/Commands/ExportSingleHandler.cs` | Не проверяет `uidoc/document != null` явно (только через CanExport) |
| L-12 | `RevitUtils/Models/SheetModelHelper.cs:8` | `SectionAcronyms` — массив литералов, не конфигурируется |
| L-13 | `RevitUtils/Helpers/GeometryHelper.cs:105-106` | `defaultJoinToleranceMm = 5.0` / `maxJoinToleranceMm = 30.0` — magic numbers, вынести в Configuration |
| L-14 | `RevitBIMFusion/Commands/Dispatched/*.cs` | 4 dispatched commands — повторяющийся pattern, можно генерировать |
| L-15 | Тесты | Только 2 test файла (RevitUtils.Tests). Нет тестов для ExportModule, WorkerBridge, CommonUtils, RevitBIMFusion host |

---

## 5. 🔒 SECURITY (4)

### S-1. `WorkerCommandHandler.IsValidFilePath` — нет защиты от path traversal
**Файл:** `WorkerBridge/Commands/WorkerCommandHandler.cs` (вероятно ~line 60-80)

Не отвергает `..\..\..\windows\system32\config`. Если Worker передаст task с путём, плагин выполнит операции вне проектной директории.

**Фикс:** `if (path.Contains("..") || Path.GetFullPath(path) != path) { _logger.LogError("Suspicious path: {Path}", path); return Result.Cancelled; }`.

### S-2. `JsonIo` — JSON deserialization без schema validation
**Файл:** `WorkerBridge/Core/JsonIo.cs:33`

`JsonSerializer.Deserialize<TaskFile>(json, Options)` без strict schema. Worker-оркестратор потенциально compromised может подсунуть `{"FilePath": "../../../sensitive"}` и плагин выполнит.

**Фикс:** валидация `FilePath` против whitelist директорий + `JsonRequired` (net7+).

### S-3. `PathHelper.GetUNCPath` — `Registry.CurrentUser` без sandbox
**Файл:** `CommonUtils/FileSystem/PathHelper.cs:162-176`

Чтение `HKCU\Network\X` в плагине. **Не критично** (только чтение), но расширяет attack surface.

**Фикс:** `#if WINDOWS` guard + `SecurityException` при отказе в доступе.

### S-4. `RevitBIMFusion/Infrastructure/Hosting/ServiceCollectionBuilder.cs:55-81`
**Файл:** там же

`appsettings.json` десериализуется с default options — нет защиты от path injection в `WorkerBridgeConfig.ExecutorType` (хотя тип string и не используется как path).

**Фикс:** валидация `ExecutorType in ["Production", "Mock"]`, throw на unknown.

---

## 6. 🌐 CROSS-PLATFORM (5)

### CP-1. `RevitFileHelper.GetRevitVersion` — нет `#elif REVIT2019` ветки
**Файл:** `RevitUtils/Helpers/RevitFileHelper.cs:10-23`

`#if REVIT2023` / `REVIT2024` / `REVIT2025` / `REVIT2026` — для R19 fallback на `0`. **R19 ломает любую логику, использующую результат** (например, `if (RevitVersion >= 2023)`).

**Фикс:** `#elif REVIT2019` → `return 2019`.

### CP-2. `MockBimTaskExecutor.Random` — net47 не имеет `Random.Shared`
**Файл:** `RevitBIMFusion/Infrastructure/Worker/MockBimTaskExecutor.cs:16`

`Random.Shared` доступен с net6. На R19 (net47) — compile error, если раскомментировать. **Текущий `static Random` собирается, но thread-unsafe** (см. C-3).

**Фикс:** `#if NET5_0_OR_GREATER` + `Random.Shared`, иначе lock-обёртка.

### CP-3. `WorkerCommandHandler` — `Microsoft.Win32.OpenFileDialog` неявно Windows-only
**Файл:** `WorkerBridge/Commands/WorkerCommandHandler.cs:3, 198-206`

Зависимость от `Microsoft.Win32` (Windows-only). Revit — Windows-only, проект собирается, **но** WorkerBridge заявлен в AGENTS.md как "Tier 0-only module (JSON-файлы, сериализация)" — расхождение.

**Фикс:** переместить `OpenFileDialog` в host-проект (RevitBIMFusion), WorkerBridge оставить pure.

### CP-4. `PathHelper.GetUNCPath` — Registry + Windows-only
См. H-6.

### CP-5. `MockBimTaskExecutor.Thread.Sleep` — net47 `Thread.Sleep(int)` есть, но `Task.Delay` без CancellationToken — другое
**Файл:** `RevitBIMFusion/Infrastructure/Worker/MockBimTaskExecutor.cs:44`

Миграция на async потребует `CancellationToken` propagation — на net47 нет `Task.Delay(int, CancellationToken)` (есть с .NET 5+). **Нужно учитывать при миграции.**

---

## 7. 📐 АРХИТЕКТУРНЫЕ / ДОКУМЕНТАЦИОННЫЕ (6)

### AD-1. `WorkerBridge/AGENTS.md` врёт: "MockBimTaskExecutor не существует"
**Файл:** `WorkerBridge/AGENTS.md:27`

`MockBimTaskExecutor` **существует** в `RevitBIMFusion/Infrastructure/Worker/MockBimTaskExecutor.cs:14`, зарегистрирован в DI в `ServiceCollectionBuilder.cs:87`. Документация **устарела** — вводит в заблуждение.

**Фикс:** обновить AGENTS.md, упомянуть MockBimTaskExecutor + appsettings switch.

### AD-2. `CommonUtils/AGENTS.md` ссылается на несуществующие файлы
**Файл:** `CommonUtils/AGENTS.md:50-55`

Упоминает `ArgumentGuard` (CommonUtils/Guards/) и `FileUnlockHelper` (CommonUtils/FileSystem/) — **ни одного из них не существует**. Папка `CommonUtils/Guards/` отсутствует.

**Фикс:** удалить из AGENTS.md, либо создать файлы.

### AD-3. `RevitBIMFusion/AGENTS.md` ссылается на несуществующие файлы
**Файл:** `RevitBIMFusion/AGENTS.md:28-30`

`Infrastructure.cs` и `ServiceCollectionExtensions.cs` помечены "Зарезервировано для cross-module registrations" / "future extension points" — **ни одного не существует**.

**Фикс:** удалить упоминания или создать пустые классы.

### AD-4. `RevitBIMFusion/AGENTS.md` describes wrong CLI args structure for WorkerBridge
**Файл:** `WorkerBridge/AGENTS.md:36-37` vs `WorkerBridge/Commands/WorkerCommandHandler.cs:121-128`

AGENTS.md: `WorkerCommandHandler.ResolveTaskFilePath() → сканирует CLI args, fallback OpenFileDialog`. Реально: `args[1]` = путь к .rvt, `args[2]` = task.json path (в коде), не наоборот.

**Фикс:** сверить с реализацией и обновить AGENTS.md.

### AD-5. `ExportModule/AGENTS.md:138` — M2.6 promises → проверить реализацию
**Файл:** `ExportModule/AGENTS.md:155-162`

На момент аудита AGENTS обещал "bounded retry 5×200ms", а реализация в `FileValidator.cs` была `3×200ms` (см. H-11). **Историческое расхождение документации и кода**. Текущее состояние после правок: документация и код указывают `5×100ms`.

### AD-6. `ServiceProviderHost` — Service Locator антипаттерн
**Файл:** `CommonUtils/Hosting/ServiceProviderHost.cs:5-34`

`static IServiceProvider Services` + `GetRequiredService<T>()` — global state, anti-pattern. Используется в `RevitCommand.cs:35`, но `IServiceProvider` уже доступен через `Execute` параметр.

**Фикс:** удалить `GetRequiredService<T>()` static helper, оставить только `Initialize`/`Stop` для startup.

---

## 8. 🏗️ Структурные рекомендации (architecture-level)

### 8.1. Производительность — top-10 bottlenecks

| # | Файл:линия | Bottleneck | Severity | Quick fix |
|---|------------|-----------|----------|-----------|
| P-1 | `CommonUtils/FileSystem/PathHelper.cs:315-334` | `Thread.Sleep(1000)` до 5 мин UI-freeze | **CRITICAL** | async FileSystemWatcher + TCS |
| P-2 | `RevitUtils/Helpers/RevitFileHelper.cs:64, 80` | `Thread.Sleep(1000)` + `Process.Kill()` на UI | **CRITICAL** | Убрать sleep, ID экстernal event |
| P-3 | `RevitUtils/Helpers/SheetModelHelper.cs:150-170` | Per-call TitleBlock collector (×500 sheets) | HIGH | Кэш `DocumentChanged` |
| P-4 | `RevitUtils/Helpers/SheetModelHelper.cs:142-148` | `GetBrowserVisibleSheets` — full load + Where | HIGH | BrowserFilter на сервере |
| P-5 | `ExportModule/Processors/NwcExportProcessor.cs:105-108` | `.Any(e => e.Category != null)` после full filter | HIGH | `.GetElementCount() > 0` (×10-100) |
| P-6 | `ExportModule/Processors/NwcExportProcessor.cs:200-205` | `.ToList()` всех элементов 3D-вида в RAM | HIGH | Lazy enumerable, без ToList |
| P-7 | `CommonUtils/FileSystem/PathHelper.cs:352-368` | `new FileInfo(file).Length` per file (N syscall) | MEDIUM | `File.GetSize` или `OpenRead.Length` |
| P-8 | `ExportModule/Services/ErrorCollector.cs:22-27` | `AppendFormat` boxing value-types per sheet | MEDIUM | typed overloads без params |
| P-9 | `CommonUtils/Commands/CommandContext.cs:38-40` | `sel.ToList()` — лишняя материализация | LOW | `.ToArray() ?? Array.Empty<>()` |
| P-10 | `RevitUtils/Helpers/GeometryHelper.cs:452-487` | `GetMaxHorizontalDownFaceArea` recursion без кэша | HIGH (если per-element) | Кэш `GeometryElement` |

### 8.2. Allocation hot-paths

- **`StringBuilder` boxing** в `ErrorCollector.AddError(string, params object?[])` — на каждый error-sheet (×100 на 500 sheets) лишние аллокации. Решение: typed overloads или `StringBuilder.Append(quoted)` без `params`.
- **`logger.LogInformation` с string interpolation** в hot loops — уже исправлено (structured), проверить `ExportCoordinator.cs:43`, `SheetExportService.cs:69-72` — OK.
- **List<T> default capacity** в `PrinterPdfProcessor.cs:66` — `new List<(SheetModel, string)>(sheets.Count)`.
- **`new FilteredElementCollector` per call** — см. P-3, P-4.

### 8.3. DI / Lifetime issues

| # | Файл | Проблема | Фикс |
|---|------|----------|------|
| DL-1 | `ExportModule/ExportModuleModule.cs:24-29` | `ExportCoordinator` зарегистрирован Singleton, но AGENTS.md говорит Transient ("per-command state в словаре процессоров") | Разрешить противоречие: либо AGENTS.md обновить (Coordinator stateless, Singleton OK), либо код сделать Transient |
| DL-2 | `RevitBIMFusion/Infrastructure/Hosting/ServiceCollectionBuilder.cs:30-53` | Все 3 модуля регистрируются в `Build()` — порядок важен (ExportModule должен быть до WorkerBridge, иначе зависимости) | Задокументировать порядок |
| DL-3 | `RevitBIMFusion/Application.cs:22` | `TaskScheduler.UnobservedTaskException +=` — никогда не отписывается, потенциальная утечка | `-=` в `OnShutdown` (уже есть line 37, но не в lock) |

### 8.4. Async / Concurrency

**Хорошие новости:** нет `async/await` в `Execute` (правильно для Revit UI-thread), нет `Task.Result` / `Task.Wait`, нет `Parallel.ForEach` (тоже правильно).

**Плохие новости:**

- `MockBimTaskExecutor.Thread.Sleep(5-15s)` — pure sync UI-block (см. C-3).
- `PathHelper.AwaitExistsFile` — blocking poll 5 мин (см. P-1).
- `RevitFileHelper.ClosePreviousDocument` / `CloseRevitApplication` — `Thread.Sleep(1000)` на UI (см. P-2).

**Рекомендация:** ввести `IFileWaiter` interface с async-реализацией через `FileSystemWatcher`; в callers — `await IFileWaiter.WaitAsync(path, timeout)`.

### 8.5. Cross-cutting

1. **31 ручной `FilteredElementCollector`** (упомянуто в `Recommendations.md:30-39`) — задокументированный техдолг, **не регрессировал** за последний sprint.
2. **`Nice3point.Revit.Extensions` используется в 0 из 34 файлов `RevitUtils`** (см. `Recommendations.md:34-37`) — M0.5 не начат.
3. **`SheetModel` DTO через record/class** — используется `class` (см. `RevitUtils/Models/SheetModel.cs`), не `record`. Минорная стилистика, не bug.
4. **Captive dependency risk** — в ExportModule processor-ы Singleton держат ссылку на per-request `request` через closure в `Func<SheetModel, bool>` (см. C-1). **State-pollution при re-entry** в Singleton processor.

---

## 9. Action Plan — приоритезированный

### Неделя 1 (блокер для production)
1. **C-1** Инвертировать `!IsModifiable` → `IsModifiable` (5 мин, файл `TransactionHelper.cs:40`)
2. **C-2** NWC command: `TransactionMode.ReadOnly` → `Manual` (5 мин)
3. **C-3** MockBimTaskExecutor: `Random.Shared` + убрать `Thread.Sleep` (30 мин)
4. **C-4** WorkerCommandHandler: `&&` вместо `||` + вынести cleanup task-файла (30 мин)
5. **C-5, C-6, C-7, C-8** (остальные CRITICAL) — 2-3 часа

### Неделя 2 (текущий milestone — M3.6)
6. **H-1, H-2, H-3, H-4** — NWC refactor + кэш SheetModelHelper (1 день)
7. **H-5, H-6** — PathHelper UNC + Registry guard (3 часа)
8. **H-7, H-8, H-9** — ViewHelper fix-ы (3 часа)
9. **H-10** — PathHelper.AwaitExistsFile → async (2 часа)
10. **H-11 — H-18** — мелкие HIGH (1 день)

### Неделя 3-4 (backlog)
11. Все MEDIUM (M-1 — M-22) — 3-4 дня
12. Все LOW — 1 день (в рамках code review PR)
13. **S-1, S-2, S-3, S-4** — security audit (1 день)
14. **AD-1 — AD-6** — синхронизировать AGENTS.md с реальностью (2-3 часа)

### Долгосрочно (M0.5, M3, M4)
15. Перевод 31 ручного `FilteredElementCollector` на `Nice3point.Revit.Extensions` (M3.5, 1-2 спринта)
16. Удаление dead NuGet deps (`Nice3point.Revit.Toolkit`, `RevitAPIMacros`, `PolySharp` на net8.0) — M0.5 (1 день)
17. Assembly resolve leak fix — M0.6 (1 день)
18. CI/CD hardening + warning-as-error — M3 (после M3.5)

---

## 10. Что не было найдено (анти-находки)

✅ **Нет** `async void` (нуль)  
✅ **Нет** `Task.Result` / `Task.Wait` (sync-over-async)  
✅ **Нет** `Parallel.ForEach` (правильно для Revit single-threaded)  
✅ **Нет** `string interpolation` в hot logging — везде structured  
✅ **Нет** circular project references (проверено все 5 csproj)  
✅ **Нет** `get_Geometry()` в ExportModule (M0.1 закрыт)  
✅ **Нет** mutable `ExportRequest`/`ExportResult` (M1.2 закрыт)  
✅ **Нет** CAD-импортов удаляемых без спроса (M0.3 закрыт)  
✅ **Нет** мусорных 3D-видов после NWC (M0.4 закрыт)  
✅ **Нет** duplicate key crash в ExportCoordinator (M0.2 закрыт)  
✅ **Нет** Revit internal PDF export (`doc.Export` + `PDFExportOptions`) — заменён на принтер (M2.6)  
✅ **Нет** service layer duplication — вынесено в `SheetExportService`  
✅ **Все FileStream используют `using`** (нет не-disposed файлов)  
✅ **Все dispatched commands используют `ReadOnly` mode** (хотя для NWC это баг — см. C-2)  
✅ **Нет empty `catch {}`** в ExportModule (M1.3 закрыт)  
✅ **Сборка** `Debug.R19` / `Debug.R23` / `Debug.R26` — `0 errors` (per `ExportModule/AGENTS.md:202-203`)

---

## 11. Метрики

| Метрика | Значение | Источник |
|---------|---------:|----------|
| Всего .cs файлов | 85 | grep `*.cs` |
| Всего LOC | ~6 600 | wc -l |
| Median LOC/файл | 78 | stats |
| Largest file | GeometryHelper.cs (678 LOC) | ls -laS |
| Project references | 4 edges, без циклов | csproj analysis |
| Cross-platform `#if` | 5 sites (consistent) | grep `#if` |
| `try/catch` блоков | 39 | grep `catch` |
| `.ToList()` calls | 17 | grep |
| `.Any()` calls | 3 (pre-existing CA1860) | grep |
| `Thread.Sleep` calls | 6 (4 prod + 1 mock + 1 file validator) | grep |
| `new FilteredElementCollector` calls | 31 (documented tech debt) | grep |
| `async` keywords | 0 | grep `async ` |
| `Parallel.*` calls | 0 | grep `Parallel` |

**Best-practices score: 76/100** (per `Docs/Recommendations.md`) — после фикса C-1..C-8 и H-1..H-18 ожидаемо поднимется до ~85/100.

---

## 12. История документа

| Дата | Изменение |
|------|-----------|
| 2026-06-16 | Создан. Полный аудит 78 находок, action plan на 4 недели. |
