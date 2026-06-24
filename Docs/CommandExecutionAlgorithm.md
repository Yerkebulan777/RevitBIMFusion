# Алгоритм выполнения команд

Сквозная трасса одного запуска: от старта Revit до записи `ResultFile`. Каждый шаг — точная ссылка на класс/метод в текущем коде (проверено 2026-06-23). Архитектурный обзор и обоснования решений — в [`Architecture.md`](Architecture.md); полный JSON-контракт — в [`BimPluginContract.md`](BimPluginContract.md). Этот файл — алгоритм, не архитектура: что вызывается, в каком порядке, что происходит на каждой ветке (успех/отмена/ошибка).

## Общая схема

```
Revit.exe запускается (Worker-оркестратор передаёт путь к TaskFile в CLI)
  └─ Application.OnStartup()                                    [RevitBIMFusion/Application.cs]
       ├─ AssemblyResolver.Install()                             [RevitUtils/Hosting/AssemblyResolver.cs]
       ├─ AppServices.Initialize()                                [RevitBIMFusion/Infrastructure/AppServices.cs]
       │    ├─ ConfigureLogging()
       │    ├─ создание SheetExportService, PrintSettingsManager,
       │    │  PaperSizeManager (синглтоны; SheetFormatGrouper static;
       │    │  directory creation moved to CommonUtils.PathHelper.EnsureCreated)
       │    ├─ создание DwgExportProcessor, NwcExportProcessor, PrinterPdfProcessor
       │    ├─ ExportCoordinator(processors)
       │    ├─ _executor = new BimTaskExecutor(_exportCoordinator)   ← единственная реализация
       │    └─ HandlerRegistry.SetResolver(ResolveHandlerType)
       └─ RibbonPanelBuilder.Create(uiApp)
            └─ панель "Commands" на вкладке "RevitBIMFusion" → кнопка " Worker "

Пользователь жмёт Worker (или Revit стартует с CLI-аргументом от оркестратора)
  └─ WorkerCommand : RevitApplicationCommand<WorkerCommandHandler>  [RevitBIMFusion/Commands/Dispatched/WorkerCommand.cs]
       └─ RevitApplicationCommand<T>.Execute                         [RevitUtils/Commands/RevitApplicationCommand.cs]
            ├─ ToolkitResolveScope.Enter(...)                         (no-op на R19, см. ниже)
            ├─ HandlerRegistry.Resolve<WorkerCommandHandler>()
            └─ WorkerCommandHandler.Execute(commandData, out message) [WorkerBridge/Commands/WorkerCommandHandler.cs]
                 ├─ TaskFilePathResolver.Resolve()
                 ├─ try
                 │    ├─ TaskFileParser.Parse(path)                   (inner try; parse failure → Result.Cancelled, no ResultFile)
                 │    ├─ IBimTaskExecutor.Execute(app, task)           → BimTaskExecutor
                 │    │    ├─ открыть filePath безопасно
                 │    │    ├─ выбрать процессор по _commandMap[task.CommandText]
                 │    │    └─ ExportCoordinator.Export(uidoc, type, request)
                 │    │         ├─ IExportProcessor.CanExport(uidoc)
                 │    │         ├─ IExportProcessor.Execute(uidoc, request) → ExportResult
                 │    │         └─ ExplorerService.OpenFolder(...) — если включено и export успешен
                 │    ├─ catch → WorkerErrorFormatter.FormatUserError(ex) → ResultFile.Failed(...)
                 │    └─ ResultMapper.ToRevitResult(resultFile) → (Result, message)
                 └─ finally
                      ├─ ResultFileWriter.WriteSafe(resultFilePath, resultFile)
                      └─ if TaskFilePathResolver.IsHeadlessLaunch():
                           RevitFileHelper.CloseRevitApplication(app)  ← интерактивный запуск оставляет Revit открытым
```

## Этап 1 — старт Revit

`Application.OnStartup()` ([`RevitBIMFusion/Application.cs`](../RevitBIMFusion/Application.cs)):

1. `AssemblyResolver.Install()` — **должен** выполниться первым. Регистрирует `AppDomain.AssemblyResolve` и заранее подгружает «проблемные» сборки (`System.Text.Json`, `Microsoft.Extensions.Logging*`, `System.Diagnostics.DiagnosticSource` и др.), которые другие Revit-плагины могут успеть загрузить в неподходящей версии раньше нас. `AppServices.Initialize()` транзитивно тянет эти же сборки — без резолвера логирование/композиция могут упасть.
2. Атомарный guard `Interlocked.CompareExchange` — повторный `OnStartup` (например, после reload) не выполняет инициализацию дважды.
3. `AppServices.Initialize()` — единственный composition root, см. Этап 1.1.
4. `RibbonPanelBuilder.Create(Application)` — создаёт панель `"Commands"` на вкладке `"RevitBIMFusion"` с одной кнопкой `" Worker "` ([`RevitBIMFusion/Infrastructure/Ui/RibbonPanelBuilder.cs`](../RevitBIMFusion/Infrastructure/Ui/RibbonPanelBuilder.cs)).

Любое исключение в шагах 3–4 откатывает guard (`Interlocked.Exchange(ref _initialized, 0)`) и пробрасывается дальше как `InvalidOperationException` — повторная попытка старта может восстановиться.

### Этап 1.1 — AppServices.Initialize()

Ручная композиция без DI-контейнера ([`RevitBIMFusion/Infrastructure/AppServices.cs`](../RevitBIMFusion/Infrastructure/AppServices.cs)), под `lock` + `Volatile`-флагом (идемпотентно):

1. `ConfigureLogging()` — настраивает `CommonUtils.Logging` (файлы в `Documents/RevitBIMFusion/`) и хук необработанных исключений.
2. Конструирует stateless-синглтоны: `SheetExportService`, `PrintSettingsManager`, `PaperSizeManager`; `SheetFormatGrouper` используется как static domain helper (directory creation moved to `CommonUtils.PathHelper.EnsureCreated`).
3. Конструирует три процессора экспорта (`DwgExportProcessor`, `NwcExportProcessor`, `PrinterPdfProcessor`), передавая им нужные синглтоны.
4. Собирает `ExportCoordinator` из массива `IExportProcessor[]`.
5. `_executor = CreateExecutor()` → **всегда** `new BimTaskExecutor(_exportCoordinator, ...)`. Нет `appsettings.json`, нет переключателя Production/Mock, нет mock-реализации в коде — `CreateExecutor()` без параметров.
6. `HandlerRegistry.SetResolver(ResolveHandlerType)` — публикуется **последним**, когда граф объектов уже готов.

`ResolveHandlerType(Type type)` — единственная ветка: `WorkerCommandHandler` → `new WorkerCommandHandler(_executor, logger)`. Любой другой тип бросает `InvalidOperationException` (нет других хендлеров — три legacy-кнопки PDF/DWG/NWC удалены).

## Этап 2 — диспетчеризация команды

`WorkerCommand : RevitApplicationCommand<WorkerCommandHandler>` ([`RevitBIMFusion/Commands/Dispatched/WorkerCommand.cs`](../RevitBIMFusion/Commands/Dispatched/WorkerCommand.cs)) — единственная Revit-команда хоста, `[Transaction(Manual)]` + `[Regeneration(Manual)]` (обязательны для Revit-рефлексии).

`WorkerCommand` наследует `RevitApplicationCommand<THandler>` ([`RevitUtils/Commands/RevitApplicationCommand.cs`](../RevitUtils/Commands/RevitApplicationCommand.cs)), а не `RevitCommand<THandler>`, потому что Worker сам открывает файл и не требует открытого проекта в Revit на момент вызова.

`RevitApplicationCommand<THandler>.Execute` ([`RevitUtils/Commands/RevitApplicationCommand.cs`](../RevitUtils/Commands/RevitApplicationCommand.cs)):

1. `ToolkitResolveScope.Enter(GetType())` — рефлективный мост к `Nice3point.Revit.Toolkit.Helpers.ResolveHelper.BeginAssemblyResolveScope`. На R23+ резолвит сборки из папки плагина; на R19 метод в тулките отсутствует → `NoOpDisposable`, шаг тихо пропускается.
2. `THandler handler = HandlerRegistry.Resolve<THandler>()`.
3. `handler.Execute(commandData, out message)` — `ExternalCommandData` передаётся напрямую; `CommandContext.Create()` **не вызывается** (нет требования к открытому документу).
4. Любое исключение (кроме `OutOfMemoryException`/`StackOverflowException`) — лог в `BimLogManager`, `message = ex.Message`, возврат `Result.Failed`.

## Этап 3 — WorkerCommandHandler.Execute

[`WorkerBridge/Commands/WorkerCommandHandler.cs`](../WorkerBridge/Commands/WorkerCommandHandler.cs):

Хендлер реализует `IApplicationCommandHandler` и принимает `ExternalCommandData` напрямую (не `CommandContext`).

1. `TaskFilePathResolver.Resolve()` — см. Этап 3.1. `null` → `message = "Cancelled..."`, лог, **`return Result.Cancelled` без записи `ResultFile`** (нормально для интерактивной отмены диалога; продакшен всегда передаёт task-файл).
2. `try` (внешний):
   - Внутренний `try`: `TaskFileParser.Parse(taskFilePath)` — десериализация + валидация обязательных полей. Ошибка парсинга перехватывается внутренним `catch` → `return Result.Cancelled`, `ResultFile` **не пишется** (путь ещё не известен).
   - `executor.Execute(commandData.Application, task)` → `BimTaskExecutor` (Этап 4).
   - `catch (Exception ex) when (не OOM/StackOverflow)`: если `ex is TypeInitializationException` с `InnerException`, берётся `InnerException` как первопричина; `WorkerErrorFormatter.FormatUserError(rootCause)` строит короткое сообщение; `resultFile = ResultFile.Failed(errorMessage, ex.ToString())`.
   - `ResultMapper.ToRevitResult(resultFile)` → `(Result revitResult, string message)`.
3. `finally`:
   - `ResultFileWriter.WriteSafe(resultFilePath, resultFile, logger)` — атомарная запись, см. Этап 5.
   - `if (TaskFilePathResolver.IsHeadlessLaunch())` → `RevitFileHelper.CloseRevitApplication(commandData.Application)`. При интерактивном нажатии кнопки Revit остаётся открытым.

### Этап 3.1 — TaskFilePathResolver.Resolve()

[`WorkerBridge/Services/TaskFilePathResolver.cs`](../WorkerBridge/Services/TaskFilePathResolver.cs):

1. `Environment.GetCommandLineArgs()`.
2. Проверка через `HasWorkerCliArgs(args)`: `args.Length >= 4 && args[1] == "/command" && args[2] == "WORKER"`. Если не совпадает — переходит к шагу 3 (интерактивный режим).
3. Headless-путь (CLI): проверяет `args[3]` — должен заканчиваться на `.json`, быть валидным путём и существовать на диске. При несоответствии — переходит к шагу 4.
4. `PromptForTaskFile()`: на headless-хосте (`Environment.UserInteractive == false` — сервер/CI/Telegram-Worker) сразу возвращает `null`, чтобы не зависнуть на скрытом диалоге. Иначе показывает `OpenFileDialog`; `Cancel` → `null`.

`IsHeadlessLaunch()` вызывает `HasWorkerCliArgs(args)` повторно в `finally` — определяет, нужно ли завершать Revit после экспорта.

### Этап 4 — BimTaskExecutor.Execute

[`RevitBIMFusion/Infrastructure/Worker/BimTaskExecutor.cs`](../RevitBIMFusion/Infrastructure/Worker/BimTaskExecutor.cs):

1. `File.Exists(task.FilePath)` и расширение `.rvt` — иначе `ResultFile.Failed(...)` без открытия Revit-файла.
2. `_commandMap[task.CommandText]` (`PDF`/`DWG`/`NWC`, без учёта регистра) → `ExportType`. Не найдено → `ResultFile.Failed("NotImplemented: {CommandText}.")`.
3. `GetBoolOption(task.Options, "continueOnError")` — единственный поддерживаемый ключ `TaskFile.options`; инвертируется в `stopOnFirstError`.
4. `ModelPathUtils.ConvertUserVisiblePathToModelPath(task.FilePath)` + `OpenOptions { Audit = true, DetachFromCentralOption = DetachAndPreserveWorksets }` с `WorksetConfiguration(OpenAllWorksets)`.
5. `application.OpenAndActivateDocument(modelPath, openOptions, true)` — открывает документ безопасно (не трогает central/local напрямую).
6. `ExecuteExport(uidoc, exportType, options, stopOnFirstError)` → строит `ExportRequest.FromDocument(...)`, вызывает `exportCoordinator.Export(uidoc, exportType, request)`, мапит `ExportResult` в `ResultFile.Done(result.OutputPath)` / `ResultFile.Failed(result.Message)`.
7. `finally`: `uidoc.Document.Close(false)` — закрывает без сохранения. Не удаётся закрыть → `LogWarning`, не бросает.

### Этап 4.1 — ExportCoordinator.Export

[`ExportModule/Core/ExportCoordinator.cs`](../ExportModule/Core/ExportCoordinator.cs):

1. Процессор не зарегистрирован для `type` → `ExportResult.Failure(...)`.
2. `processor.CanExport(uidoc)` — `false` → `ExportResult.Failure("... preconditions not met")` (например, для PDF — ни один виртуальный принтер не установлен).
3. `processor.Execute(uidoc, request)` — основная работа, см. Этап 4.2 ниже по форматам.
4. Исключение из `Execute` **не перехватывается** здесь — логируется и пробрасывается (`throw;`) дальше, в catch Этапа 3. Это намеренно: setup-ошибки (принтер, реестр) должны быть видны как полный stack trace в `ResultFile.ErrorDetails`, а не превращаться в обезличенный `ExportResult.Failure`.
5. Успех + `request.OpenFolderAfterExport` + непустой `OutputPath` → `ExplorerService.OpenFolder(...)`. Если `OutputPath` — каталог (DWG), открывает его; если файл (PDF/NWC), открывает родительский каталог.

### Этап 4.2 — процессоры по форматам

Все три реализуют `IExportProcessor` ([`ExportModule/Core/IExportProcessor.cs`](../ExportModule/Core/IExportProcessor.cs)) и (кроме NWC) наследуют `SheetProcessorBase` ([`ExportModule/Processors/SheetProcessorBase.cs`](../ExportModule/Processors/SheetProcessorBase.cs)):

```
SheetProcessorBase.Execute(uidoc, request)
  ├─ PathHelper.EnsureCreated(GetExportDirectory(request))
  ├─ SheetLoader.LoadForExport(doc) → список SheetModel или ошибка
  ├─ request.IsColorEnabled = sheets.Any(sheet => sheet.IsColorEnabled)
  └─ ExportCore(doc, sheets, request)   ← абстрактный, реализуется в каждом процессоре
```

**PDF** (`PrinterPdfProcessor`, папка `03_PDF`, файл `{RevitFileName}.pdf`):

1. `VirtualPrinterQueue.TryAcquire()` (таймаут 5 мин по умолчанию) — блокирует один из установленных виртуальных принтеров (PDF24/PDFCreator) через именованный `Mutex`. Нет свободного — `ExportResult.Failure("No virtual PDF printer available")`.
2. `PrintSettingsManager.EnsureSelected` + `printManager.PrintToFile = true` + `printer.Initialize(tempPath)`.
3. `printSettingsManager.SetColorMode(doc, request.IsColorEnabled)` — один раз на весь экспорт. `SheetModelHelper` определяет раздел листа через `SectionColorResolver`: AR/AS/APT и MEP (`OV`, `VK`, `EOM`, `EM`, `PS`, `SS`, `OViK`) печатаются цветом, KJ/KR/KG — ч/б. Если в одном наборе есть хотя бы один цветной раздел, весь PDF export печатается цветом, потому что Revit printer color mode общий на export.
4. `sheetFormatGrouper.Group(sheets)` — группировка по формату (ISO A0–A4 или `Custom W×H`) и ориентации.
5. На каждую группу: `PaperSizeManager.GetOrCreatePaperSize` → `PrintSettingsManager.SetupPrintSetting` → `SheetExportService.ExportSheets(...)`, печатает каждый лист во временный PDF с GUID в имени, проверяет создание файла через `FileValidator.VerifyFileWithRetry` (5 попыток, 100 мс, синхронный `Thread.Sleep`).
6. `finally`: `printer.Restore()` + `PrintSettingsManager.RestoreDefaultSettings`.
7. Сортировка напечатанных листов по порядку Project Browser (`SheetBrowserSorter`), `PdfMerger.Combine(...)` через iTextSharp с закладками, удаление temp-файлов, возврат `ExportResultBuilder.FromSingleFile(finalPath, ...)`.

**DWG** (`DwgExportProcessor`, папка `02_DWG/{RevitFileName}/`, один `.dwg` на лист):

1. `SheetExportService.ExportSheets(sheets, TryExportSingleSheet, request.StopOnFirstError)`.
2. На лист: `doc.Export(exportDir, safeSheetName, [sheetId], DefaultDwgOptions)`, затем проверка `File.Exists` на ожидаемом пути (защита от случаев, когда `doc.Export` вернул `true`, но файла нет).
3. `ExportResultBuilder.FromBatch(batch, exportDir, ...)` — `OutputPath` результата — **каталог**, не список файлов листов.

**NWC** (`NwcExportProcessor`, папка `05_NWC`, файл `{RevitFileName}.nwc`):

Полностью переопределяет `Execute` (не использует листы/`SheetLoader`/`ExportCore`):

1. `PathHelper.EnsureCreated(...)` — дублирует вычисление пути, которое также доступно через `GetExportDirectory` (см. [`Docs/ExportDirectoryDuplication.md`](ExportDirectoryDuplication.md) — открытая рекомендация, не исправлено).
2. `Prepare3DView` — находит существующий вид `"3DNavisView"` (similarity > 0.5) или создаёт новый; настраивает `DetailLevel.Fine`, `DisplayStyle.ShadingWithEdges`, скрывает `OST_MassForm`/`OST_Lines` и элементы с именем на `#`.
3. `doc.Export(dir, name, NavisworksExportOptions { ExportScope = View, Coordinates = Shared, ... })`.
4. Если вид был создан временно и экспорт не удался — вид удаляется (`CleanupTemporaryView`).

## Этап 5 — запись ResultFile

`ResultFileWriter` ([`WorkerBridge/Core/JsonIo.cs`](../WorkerBridge/Core/JsonIo.cs)):

- **`Write`**: сериализует в `{resultFilePath}.tmp`, затем `PathHelper.DeleteExistsFile(resultFilePath)` + `File.Move(tmp, resultFilePath)`. Одна и та же последовательность на всех целевых платформах — нет ветвления `#if NET5_0_OR_GREATER` (`overwrite: true` у `File.Move` доступен только на .NET 5+, поэтому код намеренно использует `Delete + Move` везде).
- **`WriteSafe`** — три попытки: основной путь → `{resultFilePath}.error.json` → (если путь изначально пуст и статус не `Done`) `result_error.json` в текущей рабочей директории. Никогда не бросает наружу.
- `null`-поля (`errorMessage`, `errorDetails`, `outputFiles`) опускаются из JSON целиком (`JsonIgnoreCondition.WhenWritingNull`), а не пишутся как `null`.

`ResultFile.Status` — enum `Done`/`Failed`/`Cancelled`, сериализуется в `"done"`/`"failed"`/`"cancelled"` через `JsonStringEnumConverter(CamelCase)`.

## Известные ограничения (актуально на 2026-06-24)

Зафиксированы при сверке документации с кодом — не исправлены, только задокументированы:

1. **`ResultFile.OutputFiles` — это `string?`, не массив**, хотя имя поля во множественном числе. Вся цепочка (`ExportResult.OutputPath` → `BimTaskExecutor` → `ResultFile`) несёт ровно один путь. Для DWG (по файлу на лист) это путь к **каталогу**, а не список файлов листов — контракт сейчас не умеет сообщать пути отдельных DWG-файлов.
2. **Нет mock/тестового `IBimTaskExecutor` и `appsettings.json`.** `AppServices.CreateExecutor()` всегда создаёт `BimTaskExecutor` — конфигурация Production/Mock, которая раньше упоминалась в документации, в коде отсутствует.
