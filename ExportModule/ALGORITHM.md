# ExportModule Algorithm

## ⚠️ CRITICAL: Universal Code Requirement

**ВЕСЬ код в этом модуле ДОЛЖЕН быть совместим с ОБЕИМИ платформами: .NET Framework 4.8 И .NET 8.0-windows**

- ✅ Используйте условную компиляцию (`#if NET5_0_OR_GREATER`, `#if REVIT2019`, `#if !REVIT2019`) **только** когда API платформ различаются.
- ✅ Тестируйте на `Debug.R23` (net48) и `Debug.R25` (net8.0-windows). R19 покрывается только путями DWG/NWC.
- ❌ НИКОГДА не используйте API эксклюзивные для .NET 8.0 без защиты условной компиляцией.

---

## 1. Поток команды (что реально выполняется сегодня)

```
ExportModuleDispatchedCommand (Ribbon → Commands/Dispatched/)
  └─ DispatchedRevitCommand<ExportModuleCommandHandler> (CommonUtils)
       ├─ Создаёт DI-scope, резолвит ExportModuleCommandHandler
       ├─ Захватывает CommandContext
       └─ handler.Execute(context, out message)
            ├─ Проверка uidoc != null и (!doc.IsModified || doc.PathName != "")
            ├─ TaskDialog подтверждения (Ok/Cancel)
            ├─ exportConfig = { Pdf=true, Dwg=true, Nwc=true, StopOnFirstError=false }  ⚠
            ├─ new ExportCoordinator(loggerFactory.CreateLogger<ExportCoordinator>())  ⚠
            ├─ ExportRequest.FromDocument(doc)
            │     ├─ RevitFilePath = PathHelper.GetRevitFilePath(doc)
            │     ├─ RevitFileName = Path.GetFileNameWithoutExtension(...)
            │     └─ BaseExportDirectory = "{revitFolder}\Export"
            └─ Для каждого формата: coordinator.Export(uidoc, type, request)
                 └─ processor.Execute(uidoc, request) → ExportResult
```

⚠ — захардкожено; см. «Известные ограничения» в `AGENTS.md`.

## 2. Что делает каждый процессор

### `PdfExportProcessor` (`#if !REVIT2019`)

- Папка выхода: `{BaseExportDirectory}\03_PDF`.
- `SheetModelHelper.GetSortedSheetModels(doc, true, out _)` → отфильтрованный список листов (`CanBePrinted && !IsPlaceholder`, валидный номер).
- Создаёт `PDFExportOptions` (`Combine = true`, `ColorDepth` от `request.UseColorForPdf`, `HideScopeBoxes`, `HideReferencePlane`, `HideCropBoundaries`, `HideUnreferencedViewTags`, `ExportQuality = DPI300`, `ZoomType = Zoom`, `ZoomPercentage = 100`).
- `doc.Export(exportDirectory, sheetIds, pdfOptions)` — один общий PDF, потому что `Combine = true`.
- При `IsSuccess && OpenFolderAfterExport && File.Exists(outputFilePath)` открывает папку через `ExplorerWindowService.OpenFolder`.

### `DwgExportProcessor`

- Папка выхода: `{BaseExportDirectory}\02_DWG`.
- Снова `SheetModelHelper.GetSortedSheetModels` — те же правила фильтрации.
- Временная папка: `%TEMP%\{RevitFileName}_DWG_{yyyyMMdd_HHmmss}`.
- На каждый лист: `doc.Export(tempFolder, safeSheetName, [sheetId], DefaultDwgOptions)` с
  `DWGExportOptions` (Millimeter, ACIS, ACAD 2007, TrueColorPerView, HideReferencePlane, HideScopeBox, HideUnreferenceViewTags, MergedViews, SharedCoords, PreserveCoincidentLines).
- `Thread.Sleep(100)` между листами — см. техдолг.
- `ZipFile.CreateFromDirectory(tempFolder, zipPath, CompressionLevel.Optimal, false)`.
- `try/finally` чистит временную папку.

### `NwcExportProcessor`

- Папка выхода: `{BaseExportDirectory}\05_NWC`.
- `PrepareDocumentForNwcExport` ⚠ — собирает `CADLinkType` + `ImportInstance` и **удаляет их** в транзакции. Деструктивно — см. техдолг.
- `GetOrCreate3DView(doc, "3DNavisView")` — ищет существующий 3D-вид с этим именем, иначе создаёт изометрический `View3D.CreateIsometric`.
- `Configure3DView` — `DetailLevel = Fine`, `DisplayStyle = ShadingWithEdges`, скрывает `OST_MassForm` и `OST_Lines`, скрывает элементы с именем под `^#.*`.
- `NavisworksExportOptions` (`ExportScope = View`, `Coordinates = Shared`, `ViewId = exportView.Id`, `ConvertElementProperties`, `ExportRoomAsAttribute`, `DivideFileIntoLevels`, без `ExportRoomGeometry`/`ExportParts`/`ExportLinks`/`ExportUrls`).
- `doc.Export(dir, fileName, nwcOptions)` — пишет `{RevitFileName}.nwc`.

## 3. Контракты

### `IExportProcessor` (см. `Core/IExportProcessor.cs`)

```csharp
public interface IExportProcessor
{
    ExportType  Type          { get; }
    string      FileExtension { get; }
    string      FolderName    { get; }
    ExportResult Execute(UIDocument uidoc, ExportRequest request);
    bool        CanExport(UIDocument uidoc);
}

public enum ExportType { Pdf, Dwg, Nwc }
```

### `ExportRequest`

- `RevitFilePath : string`
- `RevitFileName : string`
- `BaseExportDirectory : string`
- `OpenFolderAfterExport : bool` (default `true`)
- `UseColorForPdf : bool` (default `true`)
- `static ExportRequest FromDocument(Document doc)` — фабрика.

### `ExportResult`

- `IsSuccess : bool`
- `Message : string`
- `Duration : TimeSpan`
- `OutputPath : string`
- `static Success(string outputPath, TimeSpan duration)`
- `static Failure(string message)`

### `ExportConfiguration` (рядом с `ExportRequest`)

```csharp
public bool ExportPdf { get; set; } = true;
public bool ExportDwg { get; set; } = true;
public bool ExportNwc { get; set; } = true;
public bool StopOnFirstError { get; set; } = false;
```

Создаётся в `ExportModuleCommandHandler`, но флаги сейчас захардкожены, а `StopOnFirstError` не уважается.

## 4. Обработка ошибок

- Процессоры ловят `Exception` и возвращают `ExportResult.Failure($"{type} export exception: {ex.Message}")` — без стектрейса.
- `ExportCoordinator.Export` логирует в `ILogger<ExportCoordinator>` (но процессоры — нет, см. техдолг).
- `ExportModuleCommandHandler` показывает итог в `TaskDialog` с перечислением ошибок. При `successCount > 0 && OpenFolderAfterExport` — открывает папку результата.
- `[CopyResultToClipboard]` на `ExportModuleDispatchedCommand` отсутствует — длинный stack пользователь не получит в clipboard.

## 5. Логирование

- Только в `ExportCoordinator.Export` (start/finish/error + elapsed).
- Процессоры не получают `ILogger<T>` через конструктор — нужно добавить (см. техдолг).

## 6. Тестирование

- Unit-тестов нет (см. `ROADMAP.md` → «Тесты»).
- Покрытие, к которому нужно стремиться: `ExportCoordinator` с мок-процессорами, `PdfExportProcessor` с изолированной `doc.Export` (через интерфейс), сериализация `ExportRequest`/`ExportResult`.

## 7. Технические особенности

- **Универсальный код:** все три процессора компилируются на `net48` и `net8.0-windows` без `#if NET5_0_OR_GREATER`. Только `PdfExportProcessor` обёрнут в `#if !REVIT2019`.
- **UI-поток:** `Thread.Sleep(100)` в DWG — единственное место, где мы блокируем UI больше чем на миллисекунды.
- **Транзакции:** NWC открывает свои; DWG и PDF работают без транзакций (Revit сам управляет при `doc.Export`).
- **Идемпотентность:** запуск дважды перезапишет существующий PDF и ZIP (`File.Delete` перед созданием ZIP; PDF — через `Combine = true` и стандартный `doc.Export`).
- **Большие проекты:** фильтрация в `SheetModelHelper` уже исключает placeholder-листы и листы без номера, что спасает от попыток экспортировать тысячи пустых видов.
