# ExportModule Algorithm

> **Поток команды, контракты, техдолг:** [`ExportModule/AGENTS.md`](AGENTS.md)

---

## 1. Что делает каждый процессор

### `PdfExportProcessor` (`#if !REVIT2019`)

- Папка выхода: `{BaseExportDirectory}\\03_PDF`.
- Листы: `SheetModelHelper.GetSortedSheetModels(doc, true, out _)` — фильтр `CanBePrinted && !IsPlaceholder`.
- Опции: `PDFExportOptions` (`Combine = true`, `ColorDepth` от `request.UseColorForPdf`, `HideScopeBoxes`, `HideReferencePlane`, `HideCropBoundaries`, `HideUnreferencedViewTags`, `ExportQuality = DPI300`, `ZoomType = Zoom`, `ZoomPercentage = 100`).
- `doc.Export(exportDirectory, sheetIds, pdfOptions)` — один общий PDF (Combine=true).
- `ILogger<PdfExportProcessor>` через DI.

### `DwgExportProcessor`

- Папка выхода: `{BaseExportDirectory}\\02_DWG`.
- Временная папка: `%TEMP%\\{RevitFileName}_DWG_{yyyyMMdd_HHmmss}`.
- На каждый лист: `doc.Export(tempFolder, safeSheetName, [sheetId], DefaultDwgOptions)` с
  `DWGExportOptions` (Millimeter, ACIS, ACAD 2007, TrueColorPerView, HideReferencePlane, HideScopeBox, HideUnreferenceViewTags, MergedViews, SharedCoords, PreserveCoincidentLines).
- ✅ `Thread.Sleep(100)` удалён (M1).
- ✅ `SpinWait` удалён (M1).
- `ZipFile.CreateFromDirectory(tempFolder, zipPath, CompressionLevel.Optimal, false)`.
- `try/finally` чистит временную папку.
- `ILogger<DwgExportProcessor>` через DI.

### `NwcExportProcessor`

- Папка выхода: `{BaseExportDirectory}\\05_NWC`.
- ✅ `PrepareDocumentForNwcExport` удалён — CAD-импорты больше не удаляются (M0).
- `GetOrCreate3DView(doc, "3DNavisView")` — ищет существующий 3D-вид, иначе `View3D.CreateIsometric`. ✅ При ошибке экспорта созданный вид автоматически удаляется (M0.4).
- `Configure3DView` — `DetailLevel = Fine`, `DisplayStyle = ShadingWithEdges`, скрывает `OST_MassForm`/`OST_Lines`, элементы с именем под `^#.*`. ✅ Пустые `catch` заменены на `logger.LogWarning` (M1).
- `NavisworksExportOptions` (`ExportScope = View`, `Coordinates = Shared`, `ConvertElementProperties`, `ExportRoomAsAttribute`, `DivideFileIntoLevels`, без `ExportRoomGeometry`/`ExportParts`/`ExportLinks`/`ExportUrls`).
- `ILogger<NwcExportProcessor>` через DI.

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

### `ExportRequest` (immutable)
- `RevitFilePath`, `RevitFileName`, `BaseExportDirectory`, `OpenFolderAfterExport` (default `true`), `UseColorForPdf` (default `true`).
- Только чтение — приватный конструктор, фабрика `static ExportRequest FromDocument(Document doc)`.

### `ExportResult` (immutable)
- `IsSuccess`, `Message`, `Duration`, `OutputPath`.
- Только чтение — приватный конструктор, фабрики `Success(outputPath, duration)`, `Failure(message)`.

---

## 3. Технические особенности

- **Универсальный код:** все три процессора компилируются на `net48` и `net8.0-windows`. Только `PdfExportProcessor` обёрнут в `#if !REVIT2019` (и соответствующий хендлер + dispatched command).
- **Транзакции:** NWC открывает свои; DWG/PDF — без транзакций (Revit сам управляет при `doc.Export`).
- **Идемпотентность:** повторный запуск перезапишет существующий PDF/ZIP.
- **Большие проекты:** `NwcExportProcessor.CanExport()` проверяет только `e.Category != null` (без вызова `get_Geometry`).
- **Иммутабельность:** `ExportRequest` и `ExportResult` — readonly после создания.
