# ExportModule Algorithm

> **Поток команды, контракты, техдолг:** [`ExportModule/AGENTS.md`](AGENTS.md)

---

## 1. Что делает каждый процессор

### `PdfExportProcessor` (`#if !REVIT2019`)

- Папка выхода: `{BaseExportDirectory}\03_PDF`.
- Листы: `SheetModelHelper.GetSortedSheetModels(doc, true, out _)` — фильтр `CanBePrinted && !IsPlaceholder`, валидный номер.
- Опции: `PDFExportOptions` (`Combine = true`, `ColorDepth` от `request.UseColorForPdf`, `HideScopeBoxes`, `HideReferencePlane`, `HideCropBoundaries`, `HideUnreferencedViewTags`, `ExportQuality = DPI300`, `ZoomType = Zoom`, `ZoomPercentage = 100`).
- `doc.Export(exportDirectory, sheetIds, pdfOptions)` — один общий PDF (Combine=true).

### `DwgExportProcessor`

- Папка выхода: `{BaseExportDirectory}\02_DWG`.
- Временная папка: `%TEMP%\{RevitFileName}_DWG_{yyyyMMdd_HHmmss}`.
- На каждый лист: `doc.Export(tempFolder, safeSheetName, [sheetId], DefaultDwgOptions)` с
  `DWGExportOptions` (Millimeter, ACIS, ACAD 2007, TrueColorPerView, HideReferencePlane, HideScopeBox, HideUnreferenceViewTags, MergedViews, SharedCoords, PreserveCoincidentLines).
- `Thread.Sleep(100)` между листами — см. техдолг.
- `ZipFile.CreateFromDirectory(tempFolder, zipPath, CompressionLevel.Optimal, false)`.
- `try/finally` чистит временную папку.

### `NwcExportProcessor`

- Папка выхода: `{BaseExportDirectory}\05_NWC`.
- `PrepareDocumentForNwcExport` — удаляет CAD-связи (`CADLinkType` + `ImportInstance`) в транзакции. ⚠ **Деструктивно:** если экспорт упадёт, CAD-импорты потеряны навсегда.
- `GetOrCreate3DView(doc, "3DNavisView")` — ищет существующий 3D-вид, иначе `View3D.CreateIsometric` и коммитит транзакцию. ⚠ **Техдолг:** при сбое экспорта вид остаётся в проекте навсегда.
- `Configure3DView` — `DetailLevel = Fine`, `DisplayStyle = ShadingWithEdges`, скрывает `OST_MassForm`/`OST_Lines`, элементы с именем под `^#.*`. ⚠ Пустой `catch` — ошибки конфигурации проглатываются.
- `NavisworksExportOptions` (`ExportScope = View`, `Coordinates = Shared`, `ConvertElementProperties`, `ExportRoomAsAttribute`, `DivideFileIntoLevels`, без `ExportRoomGeometry`/`ExportParts`/`ExportLinks`/`ExportUrls`).

---

## 2. Контракты DTO

### `IExportProcessor` (`Core/IExportProcessor.cs`)
```csharp
public interface IExportProcessor
{
    ExportType  Type          { get; }   // Pdf | Dwg | Nwc
    string      FileExtension { get; }
    string      FolderName    { get; }
    ExportResult Execute(UIDocument uidoc, ExportRequest request);
    bool        CanExport(UIDocument uidoc);
}
```

### `ExportRequest`
- `RevitFilePath`, `RevitFileName`, `BaseExportDirectory`, `OpenFolderAfterExport` (default `true`, **не используется** — удалён из handler при переходе в безголовый режим), `UseColorForPdf` (default `true`).
- `static ExportRequest FromDocument(Document doc)` — фабрика.

### `ExportResult`
- `IsSuccess`, `Message`, `Duration`, `OutputPath`.
- Фабрики: `Success(outputPath, duration)`, `Failure(message)`.

### `ExportConfiguration`
```csharp
public bool ExportPdf { get; set; } = true;
public bool ExportDwg { get; set; } = true;
public bool ExportNwc { get; set; } = true;
public bool StopOnFirstError { get; set; } = false;
```
Флаги захардкожены, `StopOnFirstError` не уважается — см. техдолг в `AGENTS.md`.

---

## 3. Технические особенности

- **Универсальный код:** все три процессора компилируются на `net48` и `net8.0-windows`. Только `PdfExportProcessor` обёрнут в `#if !REVIT2019`.
- **UI-поток:** `Thread.Sleep(100)` в DWG — единственная блокировка UI; вызывает фриз на больших моделях (см. техдолг в `AGENTS.md`).
- **Транзакции:** NWC открывает свои; DWG/PDF — без транзакций (Revit сам управляет при `doc.Export`).
- **Идемпотентность:** повторный запуск перезапишет существующий PDF/ZIP.
- **Большие проекты:** `SheetModelHelper` исключает placeholder-листы и листы с номером 0 или >= 500 (магический фильтр, см. техдолг).

### 3.1 Известные проблемы производительности

- **`NwcExportProcessor.CanExport()`** вызывает `get_Geometry(new Options())` на каждом элементе документа, что на проектах с 100k+ элементов приводит к минутам вычислений и гигабайтам потребления RAM. **Рекомендуемый фикс:** заменить на проверку `e.Category != null`.
- **`DwgExportProcessor.ExportSheetsToDwg`** вызывает `Thread.Sleep(100)` на UI-потоке для каждого листа. `SpinWait` объявлен, но не используется — бесполезный код.
