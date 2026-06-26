# РђР»РіРѕСЂРёС‚Рј РІС‹РїРѕР»РЅРµРЅРёСЏ РєРѕРјР°РЅРґ

РЎРєРІРѕР·РЅР°СЏ С‚СЂР°СЃСЃР° РѕРґРЅРѕРіРѕ Р·Р°РїСѓСЃРєР°: РѕС‚ СЃС‚Р°СЂС‚Р° Revit РґРѕ Р·Р°РїРёСЃРё `ResultFile`. РљР°Р¶РґС‹Р№ С€Р°Рі вЂ” С‚РѕС‡РЅР°СЏ СЃСЃС‹Р»РєР° РЅР° РєР»Р°СЃСЃ/РјРµС‚РѕРґ РІ С‚РµРєСѓС‰РµРј РєРѕРґРµ (РїСЂРѕРІРµСЂРµРЅРѕ 2026-06-24). РђСЂС…РёС‚РµРєС‚СѓСЂРЅС‹Р№ РѕР±Р·РѕСЂ Рё РѕР±РѕСЃРЅРѕРІР°РЅРёСЏ СЂРµС€РµРЅРёР№ вЂ” РІ [`Architecture.md`](Architecture.md); РїРѕР»РЅС‹Р№ XML-РєРѕРЅС‚СЂР°РєС‚ вЂ” РІ [`BimPluginContract.md`](BimPluginContract.md). Р­С‚РѕС‚ С„Р°Р№Р» вЂ” Р°Р»РіРѕСЂРёС‚Рј, РЅРµ Р°СЂС…РёС‚РµРєС‚СѓСЂР°: С‡С‚Рѕ РІС‹Р·С‹РІР°РµС‚СЃСЏ, РІ РєР°РєРѕРј РїРѕСЂСЏРґРєРµ, С‡С‚Рѕ РїСЂРѕРёСЃС…РѕРґРёС‚ РЅР° РєР°Р¶РґРѕР№ РІРµС‚РєРµ (СѓСЃРїРµС…/РѕС‚РјРµРЅР°/РѕС€РёР±РєР°).

## РћР±С‰Р°СЏ СЃС…РµРјР°

```
Revit.exe Р·Р°РїСѓСЃРєР°РµС‚СЃСЏ (Worker-РѕСЂРєРµСЃС‚СЂР°С‚РѕСЂ РїРµСЂРµРґР°С‘С‚ РїСѓС‚СЊ Рє TaskFile РІ CLI)
  в””в”Ђ Application.OnStartup()                                    [RevitBIMFusion/Application.cs]
       в”њв”Ђ AssemblyResolver.Install()                             [RevitUtils/Hosting/AssemblyResolver.cs]
       в”њв”Ђ AppServices.Initialize()                                [RevitBIMFusion/Infrastructure/AppServices.cs]
       в”‚    в”њв”Ђ ConfigureLogging()
       в”‚    в”њв”Ђ СЃРѕР·РґР°РЅРёРµ SheetExportService, PrintSettingsManager,
       в”‚    в”‚  PaperSizeManager (СЃРёРЅРіР»С‚РѕРЅС‹; SheetFormatGrouper static;
       в”‚    в”‚  directory creation moved to CommonUtils.PathHelper.EnsureCreated)
       в”‚    в”њв”Ђ СЃРѕР·РґР°РЅРёРµ DwgExportProcessor, NwcExportProcessor, PrinterPdfProcessor
       в”‚    в”њв”Ђ ExportCoordinator(processors)
       в”‚    в”њв”Ђ _executor = new TaskExecutor(_exportCoordinator)   в†ђ РµРґРёРЅСЃС‚РІРµРЅРЅР°СЏ СЂРµР°Р»РёР·Р°С†РёСЏ
       в”‚    в””в”Ђ HandlerRegistry.SetResolver(ResolveHandlerType)
       в””в”Ђ RibbonPanelBuilder.Create(uiApp)
            в””в”Ђ РїР°РЅРµР»СЊ "Commands" РЅР° РІРєР»Р°РґРєРµ "RevitBIMFusion" в†’ РєРЅРѕРїРєР° " Worker "

РџРѕР»СЊР·РѕРІР°С‚РµР»СЊ Р¶РјС‘С‚ Worker (РёР»Рё Revit СЃС‚Р°СЂС‚СѓРµС‚ СЃ CLI-Р°СЂРіСѓРјРµРЅС‚РѕРј РѕС‚ РѕСЂРєРµСЃС‚СЂР°С‚РѕСЂР°)
  в””в”Ђ WorkerCommand : RevitApplicationCommand<WorkerCommandHandler>  [RevitBIMFusion/Commands/Dispatched/WorkerCommand.cs]
       в””в”Ђ RevitApplicationCommand<T>.Execute                         [RevitUtils/Commands/RevitApplicationCommand.cs]
            в”њв”Ђ ToolkitResolveScope.Enter(...)                         (no-op РЅР° R19, СЃРј. РЅРёР¶Рµ)
            в”њв”Ђ HandlerRegistry.Resolve<WorkerCommandHandler>()
            в””в”Ђ WorkerCommandHandler.Execute(commandData, out message) [WorkerBridge/Commands/WorkerCommandHandler.cs]
                 в”њв”Ђ TaskFilePathResolver.TryResolve()
                 в”њв”Ђ try
                 в”‚    в”њв”Ђ TaskFileParser.Parse(path)                   (inner try; parse failure в†’ Result.Cancelled, no ResultFile)
                 в”‚    в”њв”Ђ IBimTaskExecutor.Execute(app, task)           в†’ TaskExecutor
                 в”‚    в”‚    в”њв”Ђ РѕС‚РєСЂС‹С‚СЊ filePath Р±РµР·РѕРїР°СЃРЅРѕ
                 в”‚    в”‚    в”њв”Ђ РІС‹Р±СЂР°С‚СЊ РїСЂРѕС†РµСЃСЃРѕСЂ РїРѕ _commandMap[task.CommandText]
                 в”‚    в”‚    в””в”Ђ ExportCoordinator.Export(uidoc, type, request)
                 в”‚    в”‚         в”њв”Ђ IExportProcessor.CanExport(uidoc)
                 в”‚    в”‚         в”њв”Ђ IExportProcessor.Execute(uidoc, request) в†’ ExportResult
                 в”‚    в”‚         в””в”Ђ ExplorerService.OpenFolder(...) вЂ” РµСЃР»Рё РІРєР»СЋС‡РµРЅРѕ Рё export СѓСЃРїРµС€РµРЅ
                 в”‚    в”њв”Ђ catch в†’ WorkerErrorFormatter.FormatUserError(ex) в†’ ResultFile.Failed(...)
                 в”‚    в””в”Ђ ResultMapper.ToRevitResult(resultFile) в†’ (Result, message)
                 в””в”Ђ finally
                      в”њв”Ђ ResultFileWriter.WriteSafe(resultFilePath, resultFile)
                      в””в”Ђ if TaskFilePathResolver.IsHeadlessLaunch():
                           RevitFileHelper.CloseRevitApplication(app)  в†ђ РёРЅС‚РµСЂР°РєС‚РёРІРЅС‹Р№ Р·Р°РїСѓСЃРє РѕСЃС‚Р°РІР»СЏРµС‚ Revit РѕС‚РєСЂС‹С‚С‹Рј
```

## Р­С‚Р°Рї 1 вЂ” СЃС‚Р°СЂС‚ Revit

`Application.OnStartup()` ([`RevitBIMFusion/Application.cs`](../RevitBIMFusion/Application.cs)):

1. `AssemblyResolver.Install()` вЂ” **РґРѕР»Р¶РµРЅ** РІС‹РїРѕР»РЅРёС‚СЊСЃСЏ РїРµСЂРІС‹Рј. Р РµРіРёСЃС‚СЂРёСЂСѓРµС‚ `AppDomain.AssemblyResolve` Рё Р·Р°СЂР°РЅРµРµ РїРѕРґРіСЂСѓР¶Р°РµС‚ В«РїСЂРѕР±Р»РµРјРЅС‹РµВ» СЃР±РѕСЂРєРё (`Microsoft.Extensions.Logging*`, `System.Diagnostics.DiagnosticSource` Рё РґСЂ.), РєРѕС‚РѕСЂС‹Рµ РґСЂСѓРіРёРµ Revit-РїР»Р°РіРёРЅС‹ РјРѕРіСѓС‚ СѓСЃРїРµС‚СЊ Р·Р°РіСЂСѓР·РёС‚СЊ РІ РЅРµРїРѕРґС…РѕРґСЏС‰РµР№ РІРµСЂСЃРёРё СЂР°РЅСЊС€Рµ РЅР°СЃ. `AppServices.Initialize()` С‚СЂР°РЅР·РёС‚РёРІРЅРѕ С‚СЏРЅРµС‚ СЌС‚Рё Р¶Рµ СЃР±РѕСЂРєРё вЂ” Р±РµР· СЂРµР·РѕР»РІРµСЂР° Р»РѕРіРёСЂРѕРІР°РЅРёРµ/РєРѕРјРїРѕР·РёС†РёСЏ РјРѕРіСѓС‚ СѓРїР°СЃС‚СЊ.
2. РђС‚РѕРјР°СЂРЅС‹Р№ guard `Interlocked.CompareExchange` вЂ” РїРѕРІС‚РѕСЂРЅС‹Р№ `OnStartup` (РЅР°РїСЂРёРјРµСЂ, РїРѕСЃР»Рµ reload) РЅРµ РІС‹РїРѕР»РЅСЏРµС‚ РёРЅРёС†РёР°Р»РёР·Р°С†РёСЋ РґРІР°Р¶РґС‹.
3. `AppServices.Initialize()` вЂ” РµРґРёРЅСЃС‚РІРµРЅРЅС‹Р№ composition root, СЃРј. Р­С‚Р°Рї 1.1.
4. `RibbonPanelBuilder.Create(Application)` вЂ” СЃРѕР·РґР°С‘С‚ РїР°РЅРµР»СЊ `"Commands"` РЅР° РІРєР»Р°РґРєРµ `"RevitBIMFusion"` СЃ РѕРґРЅРѕР№ РєРЅРѕРїРєРѕР№ `" Worker "` ([`RevitBIMFusion/Infrastructure/Ui/RibbonPanelBuilder.cs`](../RevitBIMFusion/Infrastructure/Ui/RibbonPanelBuilder.cs)).

Р›СЋР±РѕРµ РёСЃРєР»СЋС‡РµРЅРёРµ РІ С€Р°РіР°С… 3вЂ“4 РѕС‚РєР°С‚С‹РІР°РµС‚ guard (`Interlocked.Exchange(ref _initialized, 0)`) Рё РїСЂРѕР±СЂР°СЃС‹РІР°РµС‚СЃСЏ РґР°Р»СЊС€Рµ РєР°Рє `InvalidOperationException` вЂ” РїРѕРІС‚РѕСЂРЅР°СЏ РїРѕРїС‹С‚РєР° СЃС‚Р°СЂС‚Р° РјРѕР¶РµС‚ РІРѕСЃСЃС‚Р°РЅРѕРІРёС‚СЊСЃСЏ.

### Р­С‚Р°Рї 1.1 вЂ” AppServices.Initialize()

Р СѓС‡РЅР°СЏ РєРѕРјРїРѕР·РёС†РёСЏ Р±РµР· DI-РєРѕРЅС‚РµР№РЅРµСЂР° ([`RevitBIMFusion/Infrastructure/AppServices.cs`](../RevitBIMFusion/Infrastructure/AppServices.cs)), РїРѕРґ `lock` + `Volatile`-С„Р»Р°РіРѕРј (РёРґРµРјРїРѕС‚РµРЅС‚РЅРѕ):

1. `ConfigureLogging()` вЂ” РЅР°СЃС‚СЂР°РёРІР°РµС‚ `CommonUtils.Logging` (С„Р°Р№Р»С‹ РІ `Documents/RevitBIMFusion/`) Рё С…СѓРє РЅРµРѕР±СЂР°Р±РѕС‚Р°РЅРЅС‹С… РёСЃРєР»СЋС‡РµРЅРёР№.
2. РљРѕРЅСЃС‚СЂСѓРёСЂСѓРµС‚ stateless-СЃРёРЅРіР»С‚РѕРЅС‹: `SheetExportService`, `PrintSettingsManager`, `PaperSizeManager`; `SheetFormatGrouper` РёСЃРїРѕР»СЊР·СѓРµС‚СЃСЏ РєР°Рє static domain helper (directory creation moved to `CommonUtils.PathHelper.EnsureCreated`).
3. РљРѕРЅСЃС‚СЂСѓРёСЂСѓРµС‚ С‚СЂРё РїСЂРѕС†РµСЃСЃРѕСЂР° СЌРєСЃРїРѕСЂС‚Р° (`DwgExportProcessor`, `NwcExportProcessor`, `PrinterPdfProcessor`), РїРµСЂРµРґР°РІР°СЏ РёРј РЅСѓР¶РЅС‹Рµ СЃРёРЅРіР»С‚РѕРЅС‹.
4. РЎРѕР±РёСЂР°РµС‚ `ExportCoordinator` РёР· РјР°СЃСЃРёРІР° `IExportProcessor[]`.
5. `_executor = CreateExecutor()` в†’ **РІСЃРµРіРґР°** `new TaskExecutor(_exportCoordinator, ...)`. РќРµС‚ `appsettings.json`, РЅРµС‚ РїРµСЂРµРєР»СЋС‡Р°С‚РµР»СЏ Production/Mock, РЅРµС‚ mock-СЂРµР°Р»РёР·Р°С†РёРё РІ РєРѕРґРµ вЂ” `CreateExecutor()` Р±РµР· РїР°СЂР°РјРµС‚СЂРѕРІ.
6. `HandlerRegistry.SetResolver(ResolveHandlerType)` вЂ” РїСѓР±Р»РёРєСѓРµС‚СЃСЏ **РїРѕСЃР»РµРґРЅРёРј**, РєРѕРіРґР° РіСЂР°С„ РѕР±СЉРµРєС‚РѕРІ СѓР¶Рµ РіРѕС‚РѕРІ.

`ResolveHandlerType(Type type)` вЂ” РµРґРёРЅСЃС‚РІРµРЅРЅР°СЏ РІРµС‚РєР°: `WorkerCommandHandler` в†’ `new WorkerCommandHandler(_executor, logger)`. Р›СЋР±РѕР№ РґСЂСѓРіРѕР№ С‚РёРї Р±СЂРѕСЃР°РµС‚ `InvalidOperationException` (РЅРµС‚ РґСЂСѓРіРёС… С…РµРЅРґР»РµСЂРѕРІ вЂ” С‚СЂРё legacy-РєРЅРѕРїРєРё PDF/DWG/NWC СѓРґР°Р»РµРЅС‹).

## Р­С‚Р°Рї 2 вЂ” РґРёСЃРїРµС‚С‡РµСЂРёР·Р°С†РёСЏ РєРѕРјР°РЅРґС‹

`WorkerCommand : RevitApplicationCommand<WorkerCommandHandler>` ([`RevitBIMFusion/Commands/Dispatched/WorkerCommand.cs`](../RevitBIMFusion/Commands/Dispatched/WorkerCommand.cs)) вЂ” РµРґРёРЅСЃС‚РІРµРЅРЅР°СЏ Revit-РєРѕРјР°РЅРґР° С…РѕСЃС‚Р°, `[Transaction(Manual)]` + `[Regeneration(Manual)]` (РѕР±СЏР·Р°С‚РµР»СЊРЅС‹ РґР»СЏ Revit-СЂРµС„Р»РµРєСЃРёРё).

`WorkerCommand` РЅР°СЃР»РµРґСѓРµС‚ `RevitApplicationCommand<THandler>` ([`RevitUtils/Commands/RevitApplicationCommand.cs`](../RevitUtils/Commands/RevitApplicationCommand.cs)), Р° РЅРµ `RevitCommand<THandler>`, РїРѕС‚РѕРјСѓ С‡С‚Рѕ Worker СЃР°Рј РѕС‚РєСЂС‹РІР°РµС‚ С„Р°Р№Р» Рё РЅРµ С‚СЂРµР±СѓРµС‚ РѕС‚РєСЂС‹С‚РѕРіРѕ РїСЂРѕРµРєС‚Р° РІ Revit РЅР° РјРѕРјРµРЅС‚ РІС‹Р·РѕРІР°.

`RevitApplicationCommand<THandler>.Execute` ([`RevitUtils/Commands/RevitApplicationCommand.cs`](../RevitUtils/Commands/RevitApplicationCommand.cs)):

1. `ToolkitResolveScope.Enter(GetType())` вЂ” СЂРµС„Р»РµРєС‚РёРІРЅС‹Р№ РјРѕСЃС‚ Рє `Nice3point.Revit.Toolkit.Helpers.ResolveHelper.BeginAssemblyResolveScope`. РќР° R23+ СЂРµР·РѕР»РІРёС‚ СЃР±РѕСЂРєРё РёР· РїР°РїРєРё РїР»Р°РіРёРЅР°; РЅР° R19 РјРµС‚РѕРґ РІ С‚СѓР»РєРёС‚Рµ РѕС‚СЃСѓС‚СЃС‚РІСѓРµС‚ в†’ `NoOpDisposable`, С€Р°Рі С‚РёС…Рѕ РїСЂРѕРїСѓСЃРєР°РµС‚СЃСЏ.
2. `THandler handler = HandlerRegistry.Resolve<THandler>()`.
3. `handler.Execute(commandData, out message)` вЂ” `ExternalCommandData` РїРµСЂРµРґР°С‘С‚СЃСЏ РЅР°РїСЂСЏРјСѓСЋ; `CommandContext.Create()` **РЅРµ РІС‹Р·С‹РІР°РµС‚СЃСЏ** (РЅРµС‚ С‚СЂРµР±РѕРІР°РЅРёСЏ Рє РѕС‚РєСЂС‹С‚РѕРјСѓ РґРѕРєСѓРјРµРЅС‚Сѓ).
4. Р›СЋР±РѕРµ РёСЃРєР»СЋС‡РµРЅРёРµ (РєСЂРѕРјРµ `OutOfMemoryException`/`StackOverflowException`) вЂ” Р»РѕРі РІ `BimLogManager`, `message = ex.Message`, РІРѕР·РІСЂР°С‚ `Result.Failed`.

## Р­С‚Р°Рї 3 вЂ” WorkerCommandHandler.Execute

[`WorkerBridge/Commands/WorkerCommandHandler.cs`](../WorkerBridge/Commands/WorkerCommandHandler.cs):

РҐРµРЅРґР»РµСЂ СЂРµР°Р»РёР·СѓРµС‚ `IApplicationCommandHandler` Рё РїСЂРёРЅРёРјР°РµС‚ `ExternalCommandData` РЅР°РїСЂСЏРјСѓСЋ (РЅРµ `CommandContext`).

1. `TaskFilePathResolver.TryResolve()` вЂ” СЃРј. Р­С‚Р°Рї 3.1. `false` в†’ `message = "Cancelled..."`, Р»РѕРі, **`return Result.Cancelled` Р±РµР· Р·Р°РїРёСЃРё `ResultFile`** (РЅРѕСЂРјР°Р»СЊРЅРѕ РґР»СЏ РёРЅС‚РµСЂР°РєС‚РёРІРЅРѕР№ РѕС‚РјРµРЅС‹ РґРёР°Р»РѕРіР°; РїСЂРѕРґР°РєС€РµРЅ РІСЃРµРіРґР° РїРµСЂРµРґР°С‘С‚ task-С„Р°Р№Р»).
2. `try` (РІРЅРµС€РЅРёР№):
   - Р’РЅСѓС‚СЂРµРЅРЅРёР№ `try`: `TaskFileParser.Parse(taskFilePath)` вЂ” РґРµСЃРµСЂРёР°Р»РёР·Р°С†РёСЏ + РІР°Р»РёРґР°С†РёСЏ РѕР±СЏР·Р°С‚РµР»СЊРЅС‹С… РїРѕР»РµР№. РћС€РёР±РєР° РїР°СЂСЃРёРЅРіР° РїРµСЂРµС…РІР°С‚С‹РІР°РµС‚СЃСЏ РІРЅСѓС‚СЂРµРЅРЅРёРј `catch` в†’ `return Result.Cancelled`, `ResultFile` **РЅРµ РїРёС€РµС‚СЃСЏ** (РїСѓС‚СЊ РµС‰С‘ РЅРµ РёР·РІРµСЃС‚РµРЅ).
   - `executor.Execute(commandData.Application, task)` в†’ `TaskExecutor` (Р­С‚Р°Рї 4).
   - `catch (Exception ex) when (РЅРµ OOM/StackOverflow)`: РµСЃР»Рё `ex is TypeInitializationException` СЃ `InnerException`, Р±РµСЂС‘С‚СЃСЏ `InnerException` РєР°Рє РїРµСЂРІРѕРїСЂРёС‡РёРЅР°; `WorkerErrorFormatter.FormatUserError(rootCause)` СЃС‚СЂРѕРёС‚ РєРѕСЂРѕС‚РєРѕРµ СЃРѕРѕР±С‰РµРЅРёРµ; `resultFile = ResultFile.Failed(errorMessage, ex.ToString())`.
   - `ResultMapper.ToRevitResult(resultFile)` в†’ `(Result revitResult, string message)`.
3. `finally`:
   - `ResultFileWriter.WriteSafe(resultFilePath, resultFile, logger)` вЂ” Р°С‚РѕРјР°СЂРЅР°СЏ Р·Р°РїРёСЃСЊ, СЃРј. Р­С‚Р°Рї 5.
   - `if (TaskFilePathResolver.IsHeadlessLaunch())` в†’ `RevitFileHelper.CloseRevitApplication(commandData.Application)`. РџСЂРё РёРЅС‚РµСЂР°РєС‚РёРІРЅРѕРј РЅР°Р¶Р°С‚РёРё РєРЅРѕРїРєРё Revit РѕСЃС‚Р°С‘С‚СЃСЏ РѕС‚РєСЂС‹С‚С‹Рј.

### Р­С‚Р°Рї 3.1 вЂ” TaskFilePathResolver.TryResolve()

[`WorkerBridge/Services/TaskFilePathResolver.cs`](../WorkerBridge/Services/TaskFilePathResolver.cs):

1. `Environment.GetCommandLineArgs()`.
2. РџСЂРѕРІРµСЂРєР° С‡РµСЂРµР· `HasWorkerCliArgs(args)`: `args.Length == 4 && args[1] == "/command" && args[2] == "WORKER"`. Р•СЃР»Рё РЅРµ СЃРѕРІРїР°РґР°РµС‚ вЂ” РїРµСЂРµС…РѕРґРёС‚ Рє С€Р°РіСѓ 3 (РёРЅС‚РµСЂР°РєС‚РёРІРЅС‹Р№ СЂРµР¶РёРј).
3. Headless-РїСѓС‚СЊ (CLI): РїСЂРѕРІРµСЂСЏРµС‚ `args[3]` вЂ” РґРѕР»Р¶РµРЅ Р·Р°РєР°РЅС‡РёРІР°С‚СЊСЃСЏ РЅР° `.xml`, Р±С‹С‚СЊ РІР°Р»РёРґРЅС‹Рј РїСѓС‚С‘Рј Рё СЃСѓС‰РµСЃС‚РІРѕРІР°С‚СЊ РЅР° РґРёСЃРєРµ. РџСЂРё РЅРµСЃРѕРѕС‚РІРµС‚СЃС‚РІРёРё вЂ” РїРµСЂРµС…РѕРґРёС‚ Рє С€Р°РіСѓ 4.
4. `PromptForTaskFile()`: РЅР° headless-С…РѕСЃС‚Рµ (`Environment.UserInteractive == false` вЂ” СЃРµСЂРІРµСЂ/CI/Telegram-Worker) СЃСЂР°Р·Сѓ РІРѕР·РІСЂР°С‰Р°РµС‚ `null`, С‡С‚РѕР±С‹ РЅРµ Р·Р°РІРёСЃРЅСѓС‚СЊ РЅР° СЃРєСЂС‹С‚РѕРј РґРёР°Р»РѕРіРµ. РРЅР°С‡Рµ РїРѕРєР°Р·С‹РІР°РµС‚ `OpenFileDialog`; `Cancel` в†’ `false` РёР· `TryResolve()`.

`IsHeadlessLaunch()` РІС‹Р·С‹РІР°РµС‚ `HasWorkerCliArgs(args)` РїРѕРІС‚РѕСЂРЅРѕ РІ `finally` вЂ” РѕРїСЂРµРґРµР»СЏРµС‚, РЅСѓР¶РЅРѕ Р»Рё Р·Р°РІРµСЂС€Р°С‚СЊ Revit РїРѕСЃР»Рµ СЌРєСЃРїРѕСЂС‚Р°.

### Р­С‚Р°Рї 4 вЂ” TaskExecutor.Execute

[`RevitBIMFusion/Infrastructure/Worker/TaskExecutor.cs`](../RevitBIMFusion/Infrastructure/Worker/TaskExecutor.cs):

1. `File.Exists(task.FilePath)` Рё СЂР°СЃС€РёСЂРµРЅРёРµ `.rvt` вЂ” РёРЅР°С‡Рµ `ResultFile.Failed(...)` Р±РµР· РѕС‚РєСЂС‹С‚РёСЏ Revit-С„Р°Р№Р»Р°.
2. `_commandMap[task.CommandText]` (`PDF`/`DWG`/`NWC`, Р±РµР· СѓС‡С‘С‚Р° СЂРµРіРёСЃС‚СЂР°) в†’ `ExportType`. РќРµ РЅР°Р№РґРµРЅРѕ в†’ `ResultFile.Failed("NotImplemented: {CommandText}.")`.
3. `GetContinueOnError(task)` вЂ” РµРґРёРЅСЃС‚РІРµРЅРЅС‹Р№ РїРѕРґРґРµСЂР¶РёРІР°РµРјС‹Р№ РєР»СЋС‡ `TaskFile.options`; РёРЅРІРµСЂС‚РёСЂСѓРµС‚СЃСЏ РІ `stopOnFirstError`.
4. `ModelPathUtils.ConvertUserVisiblePathToModelPath(task.FilePath)` + `OpenOptions { Audit = true, DetachFromCentralOption = DetachAndPreserveWorksets }` СЃ `WorksetConfiguration(OpenAllWorksets)`.
5. `application.DialogBoxShowing += OnDialogShowing` (`TaskExecutor.OnDialogShowing` в†’ `RevitDialogHandler.HandleDialogShowingEvent`) вЂ” headless run has no user to dismiss modal dialogs, so they must be auto-answered or the Worker hangs.
6. `try`:
   - `application.OpenAndActivateDocument(modelPath, openOptions, true)` вЂ” РѕС‚РєСЂС‹РІР°РµС‚ РґРѕРєСѓРјРµРЅС‚ Р±РµР·РѕРїР°СЃРЅРѕ (РЅРµ С‚СЂРѕРіР°РµС‚ central/local РЅР°РїСЂСЏРјСѓСЋ).
   - `uidoc is null` в†’ `ResultFile.Failed(...)` (Revit returned no document; guards the previously-unchecked `UIDocument?`).
   - `LinkHelper.CheckAndRemoveUnloadedLinks(uidoc.Document, logger)` вЂ” drops unloaded overlay links, reloads unloaded attachments, before export runs.
   - `ExecuteExport(uidoc, exportType, options, stopOnFirstError)` в†’ СЃС‚СЂРѕРёС‚ `ExportRequest.FromDocument(...)`, РІС‹Р·С‹РІР°РµС‚ `exportCoordinator.Export(uidoc, exportType, request)`, РјР°РїРёС‚ `ExportResult` РІ `ResultFile.Done(result.OutputPath)` / `ResultFile.Failed(result.Message)`.
7. `finally`: `application.DialogBoxShowing -= OnDialogShowing`. The document itself is **not** closed here вЂ” `RevitFileHelper.CloseRevitApplication(app)` in Р­С‚Р°Рї 3's outer `finally` closes the whole Revit process for headless launches.

### Р­С‚Р°Рї 4.1 вЂ” ExportCoordinator.Export

[`ExportModule/Core/ExportCoordinator.cs`](../ExportModule/Core/ExportCoordinator.cs):

1. РџСЂРѕС†РµСЃСЃРѕСЂ РЅРµ Р·Р°СЂРµРіРёСЃС‚СЂРёСЂРѕРІР°РЅ РґР»СЏ `type` в†’ `ExportResult.Failure(...)`.
2. `processor.CanExport(uidoc)` вЂ” `false` в†’ `ExportResult.Failure("... preconditions not met")` (РЅР°РїСЂРёРјРµСЂ, РґР»СЏ PDF вЂ” РЅРё РѕРґРёРЅ РІРёСЂС‚СѓР°Р»СЊРЅС‹Р№ РїСЂРёРЅС‚РµСЂ РЅРµ СѓСЃС‚Р°РЅРѕРІР»РµРЅ).
3. `processor.Execute(uidoc, request)` вЂ” РѕСЃРЅРѕРІРЅР°СЏ СЂР°Р±РѕС‚Р°, СЃРј. Р­С‚Р°Рї 4.2 РЅРёР¶Рµ РїРѕ С„РѕСЂРјР°С‚Р°Рј.
4. РСЃРєР»СЋС‡РµРЅРёРµ РёР· `Execute` **РЅРµ РїРµСЂРµС…РІР°С‚С‹РІР°РµС‚СЃСЏ** Р·РґРµСЃСЊ вЂ” Р»РѕРіРёСЂСѓРµС‚СЃСЏ Рё РїСЂРѕР±СЂР°СЃС‹РІР°РµС‚СЃСЏ (`throw;`) РґР°Р»СЊС€Рµ, РІ catch Р­С‚Р°РїР° 3. Р­С‚Рѕ РЅР°РјРµСЂРµРЅРЅРѕ: setup-РѕС€РёР±РєРё (РїСЂРёРЅС‚РµСЂ, СЂРµРµСЃС‚СЂ) РґРѕР»Р¶РЅС‹ Р±С‹С‚СЊ РІРёРґРЅС‹ РєР°Рє РїРѕР»РЅС‹Р№ stack trace РІ `ResultFile.ErrorDetails`, Р° РЅРµ РїСЂРµРІСЂР°С‰Р°С‚СЊСЃСЏ РІ РѕР±РµР·Р»РёС‡РµРЅРЅС‹Р№ `ExportResult.Failure`.
5. РЈСЃРїРµС… + `request.OpenFolderAfterExport` + РЅРµРїСѓСЃС‚РѕР№ `OutputPath` в†’ `ExplorerService.OpenFolder(...)`. Р•СЃР»Рё `OutputPath` вЂ” РєР°С‚Р°Р»РѕРі (DWG), РѕС‚РєСЂС‹РІР°РµС‚ РµРіРѕ; РµСЃР»Рё С„Р°Р№Р» (PDF/NWC), РѕС‚РєСЂС‹РІР°РµС‚ СЂРѕРґРёС‚РµР»СЊСЃРєРёР№ РєР°С‚Р°Р»РѕРі.

### Р­С‚Р°Рї 4.2 вЂ” РїСЂРѕС†РµСЃСЃРѕСЂС‹ РїРѕ С„РѕСЂРјР°С‚Р°Рј

Р’СЃРµ С‚СЂРё СЂРµР°Р»РёР·СѓСЋС‚ `IExportProcessor` ([`ExportModule/Core/IExportProcessor.cs`](../ExportModule/Core/IExportProcessor.cs)) Рё (РєСЂРѕРјРµ NWC) РЅР°СЃР»РµРґСѓСЋС‚ `SheetProcessorBase` ([`ExportModule/Processors/SheetProcessorBase.cs`](../ExportModule/Processors/SheetProcessorBase.cs)):

```
SheetProcessorBase.Execute(uidoc, request)
  в”њв”Ђ PathHelper.EnsureCreated(GetExportDirectory(request))
  в”њв”Ђ SheetModelHelper.GetSheetModels(doc) в†’ СЃРїРёСЃРѕРє SheetModel РёР»Рё РѕС€РёР±РєР°
  в”њв”Ђ request = request with { IsColorEnabled = SectionColorResolver.IsColorEnabled(exportDirectory) }
  в””в”Ђ ExportCore(doc, sheets, request)   в†ђ Р°Р±СЃС‚СЂР°РєС‚РЅС‹Р№, СЂРµР°Р»РёР·СѓРµС‚СЃСЏ РІ РєР°Р¶РґРѕРј РїСЂРѕС†РµСЃСЃРѕСЂРµ
```

**PDF** (`PrinterPdfProcessor`, РїР°РїРєР° `03_PDF`, С„Р°Р№Р» `{RevitFileName}.pdf`):

1. `VirtualPrinterQueue.TryAcquire()` (С‚Р°Р№РјР°СѓС‚ 5 РјРёРЅ РїРѕ СѓРјРѕР»С‡Р°РЅРёСЋ) вЂ” Р±Р»РѕРєРёСЂСѓРµС‚ РѕРґРёРЅ РёР· СѓСЃС‚Р°РЅРѕРІР»РµРЅРЅС‹С… РІРёСЂС‚СѓР°Р»СЊРЅС‹С… РїСЂРёРЅС‚РµСЂРѕРІ (PDF24/PDFCreator) С‡РµСЂРµР· РёРјРµРЅРѕРІР°РЅРЅС‹Р№ `Mutex`. РќРµС‚ СЃРІРѕР±РѕРґРЅРѕРіРѕ вЂ” `ExportResult.Failure("No virtual PDF printer available")`.
2. `PrintSettingsManager.EnsureSelected` + `printManager.PrintToFile = true` + `printer.Initialize(tempPath)`.
3. `printSettingsManager.SetColorMode(doc, request.IsColorEnabled)` вЂ” РѕРґРёРЅ СЂР°Р· РЅР° РІРµСЃСЊ СЌРєСЃРїРѕСЂС‚. `SheetModelHelper` РѕРїСЂРµРґРµР»СЏРµС‚ СЂР°Р·РґРµР» Р»РёСЃС‚Р° С‡РµСЂРµР· `SectionColorResolver`: AR/AS/APT Рё MEP (`OV`, `VK`, `EOM`, `EM`, `PS`, `SS`, `OViK`) РїРµС‡Р°С‚Р°СЋС‚СЃСЏ С†РІРµС‚РѕРј, KJ/KR/KG вЂ” С‡/Р±. Р•СЃР»Рё РІ РѕРґРЅРѕРј РЅР°Р±РѕСЂРµ РµСЃС‚СЊ С…РѕС‚СЏ Р±С‹ РѕРґРёРЅ С†РІРµС‚РЅРѕР№ СЂР°Р·РґРµР», РІРµСЃСЊ PDF export РїРµС‡Р°С‚Р°РµС‚СЃСЏ С†РІРµС‚РѕРј, РїРѕС‚РѕРјСѓ С‡С‚Рѕ Revit printer color mode РѕР±С‰РёР№ РЅР° export.
4. `sheetFormatGrouper.Group(sheets)` вЂ” РіСЂСѓРїРїРёСЂРѕРІРєР° РїРѕ С„РѕСЂРјР°С‚Сѓ (ISO A0вЂ“A4 РёР»Рё `Custom WГ—H`) Рё РѕСЂРёРµРЅС‚Р°С†РёРё.
5. РќР° РєР°Р¶РґСѓСЋ РіСЂСѓРїРїСѓ: `PaperSizeManager.GetOrCreatePaperSize` в†’ `PrintSettingsManager.SetupPrintSetting` в†’ `SheetExportService.ExportSheets(...)`, РїРµС‡Р°С‚Р°РµС‚ РєР°Р¶РґС‹Р№ Р»РёСЃС‚ РІРѕ РІСЂРµРјРµРЅРЅС‹Р№ PDF СЃ GUID РІ РёРјРµРЅРё, РїСЂРѕРІРµСЂСЏРµС‚ СЃРѕР·РґР°РЅРёРµ С„Р°Р№Р»Р° С‡РµСЂРµР· `FileValidator.VerifyFileWithRetry` (5 РїРѕРїС‹С‚РѕРє, 100 РјСЃ, СЃРёРЅС…СЂРѕРЅРЅС‹Р№ `Thread.Sleep`).
6. `finally`: `printer.Restore()` + `PrintSettingsManager.RestoreDefaultSettings`.
7. РЎРѕСЂС‚РёСЂРѕРІРєР° РЅР°РїРµС‡Р°С‚Р°РЅРЅС‹С… Р»РёСЃС‚РѕРІ РїРѕ РїРѕСЂСЏРґРєСѓ Project Browser (`SheetSortingService.GetOrderedSheets` С‡РµСЂРµР· `SheetBrowserComparer`), `PdfMerger.Combine(...)` С‡РµСЂРµР· iTextSharp СЃ Р·Р°РєР»Р°РґРєР°РјРё, СѓРґР°Р»РµРЅРёРµ temp-С„Р°Р№Р»РѕРІ, РІРѕР·РІСЂР°С‚ `ExportResultBuilder.FromSingleFile(finalPath, ...)`.

**DWG** (`DwgExportProcessor`, РїР°РїРєР° `02_DWG/{RevitFileName}/`, РѕРґРёРЅ `.dwg` РЅР° Р»РёСЃС‚):

1. `SheetExportService.ExportSheets(sheets, TryExportSingleSheet, request.StopOnFirstError)`.
2. РќР° Р»РёСЃС‚: `doc.Export(exportDir, safeSheetName, [sheetId], DefaultDwgOptions)`, Р·Р°С‚РµРј РїСЂРѕРІРµСЂРєР° `File.Exists` РЅР° РѕР¶РёРґР°РµРјРѕРј РїСѓС‚Рё (Р·Р°С‰РёС‚Р° РѕС‚ СЃР»СѓС‡Р°РµРІ, РєРѕРіРґР° `doc.Export` РІРµСЂРЅСѓР» `true`, РЅРѕ С„Р°Р№Р»Р° РЅРµС‚).
3. `ExportResultBuilder.FromBatch(batch, exportDir, ...)` вЂ” `OutputPath` СЂРµР·СѓР»СЊС‚Р°С‚Р° вЂ” **РєР°С‚Р°Р»РѕРі**, РЅРµ СЃРїРёСЃРѕРє С„Р°Р№Р»РѕРІ Р»РёСЃС‚РѕРІ.

**NWC** (`NwcExportProcessor`, РїР°РїРєР° `05_NWC`, С„Р°Р№Р» `{RevitFileName}.nwc`):

РџРѕР»РЅРѕСЃС‚СЊСЋ РїРµСЂРµРѕРїСЂРµРґРµР»СЏРµС‚ `Execute` (РЅРµ РёСЃРїРѕР»СЊР·СѓРµС‚ Р»РёСЃС‚С‹/`SheetModelHelper`/`ExportCore`):

1. `PathHelper.EnsureCreated(...)` вЂ” РґСѓР±Р»РёСЂСѓРµС‚ РІС‹С‡РёСЃР»РµРЅРёРµ РїСѓС‚Рё, РєРѕС‚РѕСЂРѕРµ С‚Р°РєР¶Рµ РґРѕСЃС‚СѓРїРЅРѕ С‡РµСЂРµР· `GetExportDirectory` (СЃРј. [`Docs/ExportDirectoryDuplication.md`](ExportDirectoryDuplication.md) вЂ” РѕС‚РєСЂС‹С‚Р°СЏ СЂРµРєРѕРјРµРЅРґР°С†РёСЏ, РЅРµ РёСЃРїСЂР°РІР»РµРЅРѕ).
2. `Prepare3DView` вЂ” РЅР°С…РѕРґРёС‚ СЃСѓС‰РµСЃС‚РІСѓСЋС‰РёР№ РІРёРґ `"3DNavisView"` (similarity > 0.5) РёР»Рё СЃРѕР·РґР°С‘С‚ РЅРѕРІС‹Р№; РЅР°СЃС‚СЂР°РёРІР°РµС‚ `DetailLevel.Fine`, `DisplayStyle.ShadingWithEdges`, СЃРєСЂС‹РІР°РµС‚ `OST_MassForm`/`OST_Lines` Рё СЌР»РµРјРµРЅС‚С‹ СЃ РёРјРµРЅРµРј РЅР° `#`.
3. `doc.Export(dir, name, NavisworksExportOptions { ExportScope = View, Coordinates = Shared, ... })`.
4. Р•СЃР»Рё РІРёРґ Р±С‹Р» СЃРѕР·РґР°РЅ РІСЂРµРјРµРЅРЅРѕ Рё СЌРєСЃРїРѕСЂС‚ РЅРµ СѓРґР°Р»СЃСЏ вЂ” РІРёРґ СѓРґР°Р»СЏРµС‚СЃСЏ (`CleanupTemporaryView`).

## Р­С‚Р°Рї 5 вЂ” Р·Р°РїРёСЃСЊ ResultFile

`ResultFileWriter` ([`WorkerBridge/Core/XmlIo.cs`](../WorkerBridge/Core/XmlIo.cs)):

- **`Write`**: СЃРµСЂРёР°Р»РёР·СѓРµС‚ РІ `{resultFilePath}.tmp`, Р·Р°С‚РµРј `PathHelper.DeleteExistsFile(resultFilePath)` + `File.Move(tmp, resultFilePath)`. РћРґРЅР° Рё С‚Р° Р¶Рµ РїРѕСЃР»РµРґРѕРІР°С‚РµР»СЊРЅРѕСЃС‚СЊ РЅР° РІСЃРµС… С†РµР»РµРІС‹С… РїР»Р°С‚С„РѕСЂРјР°С… вЂ” РЅРµС‚ РІРµС‚РІР»РµРЅРёСЏ `#if NET5_0_OR_GREATER` (`overwrite: true` Сѓ `File.Move` РґРѕСЃС‚СѓРїРµРЅ С‚РѕР»СЊРєРѕ РЅР° .NET 5+, РїРѕСЌС‚РѕРјСѓ РєРѕРґ РЅР°РјРµСЂРµРЅРЅРѕ РёСЃРїРѕР»СЊР·СѓРµС‚ `Delete + Move` РІРµР·РґРµ).
- **`WriteSafe`** вЂ” РґРІРµ РїРѕРїС‹С‚РєРё: РѕСЃРЅРѕРІРЅРѕР№ РїСѓС‚СЊ в†’ `{resultFilePath}.error.xml` СЂСЏРґРѕРј СЃ РѕСЃРЅРѕРІРЅС‹Рј РїСѓС‚С‘Рј. РќРёРєРѕРіРґР° РЅРµ Р±СЂРѕСЃР°РµС‚ РЅР°СЂСѓР¶Сѓ.
- РџСѓСЃС‚С‹Рµ optional-РїРѕР»СЏ (`errorMessage`, `errorDetails`, `outputFiles`) РЅРµ Р·Р°РїРёСЃС‹РІР°СЋС‚СЃСЏ РІ XML.

`ResultFile.Status` вЂ” enum `Done`/`Failed`/`Cancelled`, СЃРµСЂРёР°Р»РёР·СѓРµС‚СЃСЏ РІ `done`/`failed`/`cancelled`.

## РР·РІРµСЃС‚РЅС‹Рµ РѕРіСЂР°РЅРёС‡РµРЅРёСЏ (Р°РєС‚СѓР°Р»СЊРЅРѕ РЅР° 2026-06-24)

Р—Р°С„РёРєСЃРёСЂРѕРІР°РЅС‹ РїСЂРё СЃРІРµСЂРєРµ РґРѕРєСѓРјРµРЅС‚Р°С†РёРё СЃ РєРѕРґРѕРј вЂ” РЅРµ РёСЃРїСЂР°РІР»РµРЅС‹, С‚РѕР»СЊРєРѕ Р·Р°РґРѕРєСѓРјРµРЅС‚РёСЂРѕРІР°РЅС‹:

1. **`ResultFile.OutputFiles` вЂ” СЌС‚Рѕ `string?`, РЅРµ РјР°СЃСЃРёРІ**, С…РѕС‚СЏ РёРјСЏ РїРѕР»СЏ РІРѕ РјРЅРѕР¶РµСЃС‚РІРµРЅРЅРѕРј С‡РёСЃР»Рµ. Р’СЃСЏ С†РµРїРѕС‡РєР° (`ExportResult.OutputPath` в†’ `TaskExecutor` в†’ `ResultFile`) РЅРµСЃС‘С‚ СЂРѕРІРЅРѕ РѕРґРёРЅ РїСѓС‚СЊ. Р”Р»СЏ DWG (РїРѕ С„Р°Р№Р»Сѓ РЅР° Р»РёСЃС‚) СЌС‚Рѕ РїСѓС‚СЊ Рє **РєР°С‚Р°Р»РѕРіСѓ**, Р° РЅРµ СЃРїРёСЃРѕРє С„Р°Р№Р»РѕРІ Р»РёСЃС‚РѕРІ вЂ” РєРѕРЅС‚СЂР°РєС‚ СЃРµР№С‡Р°СЃ РЅРµ СѓРјРµРµС‚ СЃРѕРѕР±С‰Р°С‚СЊ РїСѓС‚Рё РѕС‚РґРµР»СЊРЅС‹С… DWG-С„Р°Р№Р»РѕРІ.
2. **РќРµС‚ mock/С‚РµСЃС‚РѕРІРѕРіРѕ `IBimTaskExecutor` Рё `appsettings.json`.** `AppServices.CreateExecutor()` РІСЃРµРіРґР° СЃРѕР·РґР°С‘С‚ `TaskExecutor` вЂ” РєРѕРЅС„РёРіСѓСЂР°С†РёСЏ Production/Mock, РєРѕС‚РѕСЂР°СЏ СЂР°РЅСЊС€Рµ СѓРїРѕРјРёРЅР°Р»Р°СЃСЊ РІ РґРѕРєСѓРјРµРЅС‚Р°С†РёРё, РІ РєРѕРґРµ РѕС‚СЃСѓС‚СЃС‚РІСѓРµС‚.
