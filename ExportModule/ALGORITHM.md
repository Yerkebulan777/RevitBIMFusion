# ExportModule Algorithm

> **Поток команды, контракты, техдолг:** [`ExportModule/AGENTS.md`](AGENTS.md)

---

## 1. Что делает каждый процессор

### `PdfExportProcessor` (`#if !REVIT2019`)

- Папка выхода: `{BaseExportDirectory}\\03_PDF`.
- Листы: `SheetModelHelper.GetSortedSheetModels(doc, true, out _, out sheetErrors)` — фильтр `CanBePrinted && !IsPlaceholder`.
- Если `SheetName` отсутствует или пустой, это сразу ошибка экспорта листа. Ошибки листов собираются через `StringBuilder` и возвращаются в `ExportResult.Failure(...)`.
- Опции: `PDFExportOptions` (`Combine = true`, `ColorDepth` от `request.UseColorForPdf`, `HideScopeBoxes`, `HideReferencePlane`, `HideCropBoundaries`, `HideUnreferencedViewTags`, `ExportQuality = DPI300`, `ZoomType = Zoom`, `ZoomPercentage = 100`).
- `doc.Export(exportDirectory, sheetIds, pdfOptions)` — один общий PDF (Combine=true).
- `ILogger<PdfExportProcessor>` через DI.

### `DwgExportProcessor`

- Папка выхода: `{BaseExportDirectory}\\02_DWG\\{RevitFileName}`.
- Листы: `SheetModelHelper.GetSortedSheetModels(doc, true, out _, out sheetErrors)`.
- Если `SheetName` отсутствует или пустой, это сразу ошибка экспорта листа. Ошибки листов собираются через `StringBuilder` и возвращаются в `ExportResult.Failure(...)`.
- На каждый лист: `doc.Export(exportDirectory, safeSheetName, [sheetId], DefaultDwgOptions)` с
  `DWGExportOptions` (Millimeter, ACIS, ACAD 2007, TrueColorPerView, HideReferencePlane, HideScopeBox, HideUnreferenceViewTags, MergedViews, SharedCoords, PreserveCoincidentLines).
- Ошибки per-sheet экспорта (`doc.Export == false` или exception) добавляются в общий `StringBuilder`. При наличии ошибок DWG возвращает `Failure` с количеством успешно выгруженных листов и полным списком ошибок.
- ✅ `Thread.Sleep(100)` удалён (M1).
- ✅ `SpinWait` удалён (M1).
- Архивирование удалено: DWG-файлы остаются в папке результата.
- `ILogger<DwgExportProcessor>` через DI.

### `NwcExportProcessor`

- Папка выхода: `{BaseExportDirectory}\\05_NWC`.
- ✅ `PrepareDocumentForNwcExport` удалён — CAD-импорты больше не удаляются (M0).
- `GetOrCreate3DView(doc, "3DNavisView")` — ищет существующий 3D-вид, иначе `View3D.CreateIsometric`. ✅ При ошибке экспорта созданный вид автоматически удаляется (M0.4).
- `Configure3DView` — `DetailLevel = Fine`, `DisplayStyle = ShadingWithEdges`, скрывает `OST_MassForm`/`OST_Lines`, элементы с именем, начинающимся с `#`. ✅ Пустые `catch` заменены на `logger.LogWarning` (M1).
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
- `RevitFilePath`, `RevitFileName`, `BaseExportDirectory`, `OpenFolderAfterExport` (default `true`), `UseColorForPdf` (default `true`), `StopOnFirstError` (default `true`).
- Только чтение — приватный конструктор, фабрика `static ExportRequest FromDocument(Document doc)`.

### `ExportResult` (immutable)
- `IsSuccess`, `Message`, `Duration`, `OutputPath`.
- Только чтение — приватный конструктор, фабрики `Success(outputPath, duration)`, `Failure(message)`.

---

## 3. Технические особенности

- **Универсальный код:** все три процессора компилируются на `net48` и `net8.0-windows`. Только `PdfExportProcessor` обёрнут в `#if !REVIT2019` (и соответствующий хендлер + dispatched command).
- **Транзакции:** NWC открывает свои; DWG/PDF — без транзакций (Revit сам управляет при `doc.Export`).
- **Идемпотентность:** повторный запуск перезапишет существующий PDF/DWG/NWC результат.
- **Большие проекты:** `NwcExportProcessor.CanExport()` проверяет только `e.Category != null` (без вызова `get_Geometry`).
- **Иммутабельность:** `ExportRequest` и `ExportResult` — readonly после создания.
- **Ошибки для Telegram:** процессоры агрегируют ошибки в `StringBuilder` и передают их через `ExportResult.Failure(message)`. `BimTaskExecutor` уже конвертирует `result.Message` в `ResultFile.Failed(...)`, поэтому Telegram Bot получает тот же текст. Полный поток — [`WorkerBridge/ALGORITHM.md → Ошибки экспорта для Telegram`](../WorkerBridge/ALGORITHM.md).

### Правило накопления ошибок экспорта

- `SheetName == null`, пустая строка или строка из пробелов — блокирующая ошибка для экспорта листов. Такой лист не должен попадать в PDF/DWG export set.
- Ошибка по `SheetName` добавляется в общий `StringBuilder` с контекстом листа, минимум `SheetNumber`, чтобы Telegram Bot мог показать пользователю, какой лист нужно исправить.
- Нельзя возвращать только первую ошибку, если можно собрать остальные ошибки той же операции. Процессор должен накопить сообщения в `StringBuilder`, затем вернуть один `ExportResult.Failure(errors.ToString())`.
- Для DWG per-sheet ошибки `doc.Export == false` и исключения по отдельным листам добавляются в тот же `StringBuilder`. Итоговое сообщение должно содержать количество успешно выгруженных листов и полный список ошибок.
- Для PDF пустой `SheetName` считается ошибкой до вызова `Document.Export(...)`, потому что объединённый PDF строится из общего набора листов.

## 4. На рассмотрение: проверка PDF-файла после `doc.Export`

Сейчас `PdfExportProcessor` считает экспорт успешным, если `Document.Export(...)` вернул `true`. Стоит рассмотреть дополнительную проверку `File.Exists({RevitFileName}.pdf)` перед `ExportResult.Success`.

**Почему это полезно:** Revit API может завершить вызов без исключения, но итоговый файл может не появиться из-за прав доступа, блокировки файла, вмешательства PDF-драйвера или особенностей имени/пути. Без проверки UI и WorkerBridge получают ложный success и путь к отсутствующему файлу.

**Риск изменения:** если Revit создаёт PDF под альтернативным именем или с задержкой файловой системы, немедленный `File.Exists` может дать false negative. Перед внедрением нужно проверить реальные R23/R24/R25/R26 сценарии и, при необходимости, искать файл по ожидаемому имени с коротким bounded retry без `Thread.Sleep` на UI-потоке.
