# Экспорт — алгоритм

Ribbon «EXPORT» (PDF/DWG/NWC/IFC/DATA) или Worker TaskFile → `ExportCoordinator.Export` → `IExportProcessor`.
Результат — файлы в папках секций рядом с проектом. Инвариант: **нет частичного успеха** (первая ошибка → `failure`, частичный результат наружу не попадает).

> **Алгоритм — контракт.** Пути, имена файлов, инварианты и шаги ниже — эталон. Менять их самовольно нельзя (см. «Запрет отката реализованного» в корневом `AGENTS.md`); изменение требует явного подтверждения пользователя и обновления этого документа в том же коммите.

| | |
|---|---|
| Лог | `%USERPROFILE%\Documents\RevitBIMFusion\Logs\{PDF\|DWG\|NWC\|IFC\|DATA}\{RevitFileName} {Команда}.log` (команда — из `ExportType`, регистр как в enum, напр. `Dwg`) |
| Контракт | [`BimPluginContract.md`](BimPluginContract.md) |
| Модуль | [`DrawingExportModule/AGENTS.md`](../DrawingExportModule/AGENTS.md) |
| Имя листа | `StringHelper.BuildSheetExportName` (`CommonUtils/Helpers/StringHelper.cs`) + тесты `AutoDimensionModule.Tests/StringHelperTests.cs` |

## Входные точки

| Точка | Путь |
|---|---|
| Интерактив | Ribbon pulldown «EXPORT» → `ExportCommandHandler` (без записи ResultFile): `LogManager.Initialize` → `ExportRequest.FromDocument` → `LinkHelper.ManageDocumentLinks` (секция + невыгруженные связи) → `ExportCoordinator.Export` → `ResultFileMapper.FromExport` → `ShutdownAndDiscardIfClean`. Итог пользователю для активного файла: успех — `TaskDialog` с `outputFiles` и при наличии `warningMessage`; сбой — `errorMessage` (`{путь к .rvt}: {причина}`) |
| Headless | Worker → `TaskFile` (`commandText` = `PDF`/`DWG`/`NWC`/`IFC`/`DATA`) → `WorkerCommandHandler` → `TaskExecutor`: `OpenAndActivateDocument` (Audit, DetachAndPreserveWorksets, все worksets) → `ManageDocumentLinks` → `ExportCoordinator.Export` |
| Fresh skip (только Worker) | `IsFreshOutputAvailable`: output новее RVT и ≤ 30 дней → `done` без повторного экспорта |

## Preflight (`CannotExport`)

1. Активный документ: `uidoc` не null, `IsValidObject`.
2. В документе есть элементы (`WhereElementIsNotElementType().GetElementCount() > 0`).
3. PDF/DWG — есть листы (`SheetModelHelper.GetBrowserVisibleSheets`).

Ошибка до процессора → `ExportResult.Failure` с текстом причины.

## Конвейер

```
ExportCoordinator.Export(uidoc, request)
  ├─ выбор процессора по ExportType (нет → Failure "Processor not found")
  ├─ CannotExport (да → Failure, экспорт пропущен)
  ├─ processor.Execute(uidoc, request)
  └─ catch (кроме OOM/StackOverflow) → Failure "{Type} export failed: {Message}"
```

**Листовые (PDF/DWG)** — `SheetProcessorBase.Execute`:

1. `DirectoryLocator.EnsureCreated(request.ExportDirectory)` — выходная папка создаётся до экспорта.
2. `SheetModelHelper.GetSheetModels` — валидные листы: видимы в текущей Browser Organization, `CanBePrinted`, не placeholder, есть title block. Отсев **до сортировки**, в одном проходе: номер < 1000 (цифры/`.`/`,`) сразу; имя любой папки `GetFolderItems` с символами кроме букв/цифр/пробелов (`#`, `?`, `.`) **или** без букв (`01`) — лист выбрасывается в том же обходе (штамп и ключ сортировки не считаются); `\p{L}` (в т.ч. кириллица `АР`) — папка валидна, цифры и пробелы в имени не мешают. Затем штамп. Имя листа нормализуется (`GetSafeFileName` + `NormalizeLength`). Порядок — Project Browser (tes-linked `SheetBrowserSorter`): **имена папок** `GetFolderItems` (как в браузере, любая схема группировки) → значение параметра сортировки (`AsValueString`) → `SortingOrder`. Сравнение строк — `NaturalStringComparer` (`StrCmpLogicalW`, как Проводник / браузер Revit: `АР-2` перед `АР-10`). Fallback без организации — `SheetNumber` тем же comparer. Регрессия — `AutoDimensionModule.Tests/SheetBrowserSorterTests.cs`.
3. Нет валидных листов → `Failure("No valid sheets found")`.
4. `ExportCore` (шаги формата ниже).

**Не-листовые (NWC/IFC)** — `Execute` переопределён полностью, листы не участвуют. DATA — снимок элементов **плюс** таблица валидных листов из того же `GetSheetModels` (отсев и порядок как у PDF/DWG).

## Стандарт имени листа (`BuildSheetExportName`)

Формат: `Лист-{секция}-{№} - {Имя}` → через `GetSafeFileName(100)`:

- Секция — ISO-код раздела из пути RVT (`ExportRequest.SectionName`: ARC/MEP/STR/ELE/ELV/BIM).
- Имя Revit-файла не входит в имя экспортируемого листа.
- Потолок **100 символов**: обрезка по последнему пробелу + `...`; нет пробела — жёстко 97 символов + `...`.
- Санитайзер (`GetSafeFileName`): Windows-недопустимые символы, Autodesk-DWG-недопустимые (`,`, `;`, `=`), управляющие, Unicode `Format`/`Surrogate` (рассинхрон с драйвером принтера); trim и удаление завершающих точек. Пустой результат — `ArgumentException`.
- Идентификация листа в логах/ошибках/ResultFile — **только `SheetNumber`** (`Sheet {номер}: {причина}`). `ExportName` — только имя файла и закладка PDF.
- Примеры и крайние случаи — `AutoDimensionModule.Tests/StringHelperTests.cs` (`BuildSheetExportNameIncludesSectionNumberAndName`, `…LimitsResultTo100Characters`, `…PreservesCyrillicAndRemovesUnsafeCharacters`).

## Все пути

### База и секции (`DirectoryLocator`, CommonUtils)

`GetBaseDirectory(revitFilePath)` — поиск ключа секции **вверх по родителям** пути RVT (первое совпадение по `EndsWith`, без учёта регистра); не найдено → папка самого RVT. `out subfolder` — только первая папка **внутри** контейнера `*_RVT` (`01_RVT` и т.п.): `…/01_RVT/Пятно_1/file.rvt` → `Пятно_1`. Само `*_RVT`, папка не под `*_RVT`, файл прямо в `*_RVT` или ключ секции не найден → `null` (экспорт в корень папки формата). `IsColorEnabled = SectionName != "STR"`.

Источник пути для базы и имени: интерактив — путь **центральной модели** (`FilePathHelper.TryGetWorksharingCentralPath`, в том числе после Detach); недоступен — `doc.PathName`. Headless — `filePath` TaskFile. `RevitFileName` — стем того же пути без `_{пользователь}`. После Detach `PathName` часто пуст до Save: EXPORT опирается на центральный путь.

| Ключи секции (порядок поиска) | ISO-код |
|---|---|
| `_AR`, `_AS`, `_APT` | ARC |
| `_OV`, `_VK`, `_OViK`, `_OVIK` | MEP |
| `_KJ`, `_KR`, `_KG` | STR |
| `_EOM`, `_EM` | ELE |
| `_PS`, `_SS` | ELV |
| `_BIM` / не найдено | BIM |

### Папки экспорта (`TryGetExportFolderName`) и итоговые файлы

`ExportDirectory`: DWG — `{Base}/02_DWG/{relative}/{RevitFileName}` (подпапка проекта), остальные — `{Base}/{папка}/{relative}`. `{relative}` — `out subfolder`; сегмент опускается, если `null`. `OutputFilePath = {ExportDirectory}/{RevitFileName}.{ext}` (создаёт папку).

| Формат | Папка | Итог |
|---|---|---|
| PDF | `03_PDF` | `{Base}/03_PDF/{relative}/{RevitFileName}.pdf` — merge всех листов |
| DWG | `02_DWG` | `{Base}/02_DWG/{relative}/{RevitFileName}/` — по одному `*.dwg` на лист |
| NWC | `05_NWC` | `{Base}/05_NWC/{relative}/{RevitFileName}.nwc` |
| IFC | `07_IFC` | `{Base}/07_IFC/{relative}/{RevitFileName}.ifc` |
| DATA | `08_DATA` | `{Base}/08_DATA/{relative}/{RevitFileName}.md` |

### Temp-каталоги (листовые форматы)

Инвариант: ошибка удаления временных файлов/каталогов никогда не превращает успешный экспорт в Failure и не подменяет исходный Failure (cleanup — best-effort через `FileCleaner`, лог Warning).

`SheetProcessorBase.CreateTempDirectory` → `%TEMP%/RBF-{GUID}` — **уникален на запуск** (GUID), создаётся `EnsureCreated`, удаляется в `finally` через `FileCleaner.TryDeleteDirectory` (best-effort: retry при lock, Warning при сбое — не срывает уже успешный экспорт). PDF дополнительно: `printer.ResetToDefaults` в том же `finally` (ошибка реестра — Warning, не Failure). Короткое имя ограничивает длину пути для Windows-принтеров; GUID исключает leftover от прошлого сбоя (PDF: Revit «The files already exist!», лог S9 ОРС04). Внутри файлы уникальны по номеру листа: `{ExportName}.pdf` / `{ExportName}.dwg`.

### Логи (`CommonUtils.Logging.LogManager`)

| Файл | Путь |
|---|---|
| Стартовый | `%USERPROFILE%\Documents\RevitBIMFusion\RevitBIMFusion.log` |
| Per-task | `%USERPROFILE%\Documents\RevitBIMFusion\Logs\{КОМАНДА}\{RevitFileName} {Команда}.log` — папка `commandText.ToUpperInvariant()`, имя — `"{имя RVT} {commandText}" через `GetSafeFileName`; автоочистка по возрасту (3 дня, `FileCleaner`). `RevitFileName` — имя файла экспорта (без суффикса `_{имя пользователя}`), как в выходных файлах. Worker после ResultFile, а Ribbon после показа итога вызывают `ShutdownAndDiscardIfClean`: весь текущий файл удаляется, если в прогоне не было WRN/ERR/FTL; иначе файл остаётся. |

### TaskFile / ResultFile (Worker)

- TaskFile — путь и результат **передаёт Worker**: `filePath` (абс. путь к RVT), `resultFilePath` (AddIn не вычисляет). Передача — env `REVITBIMFUSION_TASK_FILE`, не аргументы CLI.
- ResultFile `outputFiles` — **одна строка**: файл (PDF/NWC/IFC/DATA) или папка (DWG). Атомарная запись `{path}.tmp` → rename; после успеха AddIn удаляет TaskFile, headless — закрывает Revit.

## PDF (`PrinterPdfProcessor`)

1. `VirtualPrinterQueue.TryAcquire`: установленные принтеры `PDF24` (0), `PDF24-N`, опционально `PDFCreator`; мьютекс `Global\VirtualPrinter{Имя}`; случайный старт сканирования; ожидание ≤ 5 мин; `AbandonedMutexException` обрабатывается. Нет принтеров → `failure`.
2. `SetupPrintManager`: `PrintSettingsManager.EnsureSelected` (всегда `SelectNewPrintDriver`, даже если принтер уже выбран — иначе stale-сессия драйвера, PDF24 не пишет файл) → `PrintToFile = true` → `printer.Initialize(tempDir)` (настройка реестра драйвера).
3. `SheetFormatGrouper.Group`: ГОСТ/ISO A0–A4 + удлинённые (A1x3…A4x9), допуск 3 мм; неизвестный формат — `Custom {W} x {H}`; группы по (формат, ориентация). Размер бумаги — `PaperSizeManager.GetOrCreatePaperSize`; настройки печати — `PrintSettingsManager.SetupPrintSetting` (ориентация/размер/цвет).
4. Группы по очереди; **первая ошибка группы — конец выполнения** (остальные не печатаются, merge не вызывается).
5. Лист: `GetElement → ViewSheet` → `ViewportCount` → `ExportName` → печать `SheetPrintHelper.TryPrintSheetToFile` (refresh viewport views → `ViewHelper.TryOpenZoomAndRefreshSheet` (`TryPrepareSheetLayout` hide overlap < 50% → activate + native `ZoomSheetSize` + `RefreshActiveView` + `PumpNativeUi` (`RedrawWindow(RDW_UPDATENOW)` + 100 мс, до 100 циклов при неуспехе)) → `SubmitPrint`) → `FileValidator.VerifyFileWithRetry` (существует, не пуст, разблокирован; ≤ 4 мин 10 с, 500 × 500 мс) → `TempFilePath`.
6. Инвариант: `printed.Count != sheets.Count` → `Failure` («Сбой печати PDF — напечатано X из Y валидных листов (merge не выполняется)» + «Не напечатаны: …» до 30 + «и ещё N» + причины).
7. Merge `PdfFilesMerger.TryCombine` (iTextSharp): порядок — тот же список, что `GetSheetModels` (`SheetBrowserSorter` / Project Browser); печать группами формата его не переставляет (`printed` = фильтр `sheets`); закладка — `ExportName` на первой странице листа; raster `Medium`; перед merge один лог `PDF merge order…` (`[i/n] Sheet {номер}`); удаление существующего output до записи; неполный/упавший merge → удалить output + `Failure` (про `itextsharp` — отдельный текст про `AssemblyResolver`).
8. Успех → `Success(finalPath)`; `finally` (best-effort): `ResetToDefaults` (ошибка → Warning) + `FileCleaner.TryDeleteDirectory` (не пробрасывает).

## DWG (`DwgExportProcessor`)

1. Опции фиксированы (`_defaultDwgOptions`): R2007, `TargetUnit` mm, ACIS, `TrueColorPerView`, `MergedViews`, `HideReferencePlane`, `SharedCoords` и др.
2. Лист: `doc.Export(tempDir, sheetExportName, [SheetId], options)` → `FileValidator.Verify` (файл создан) → нет → Warning `Sheet {№}: DWG file not created: {File}` → false.
3. `SheetExportService.ExportSheets`: **стоп на первой ошибке листа**; `SuccessCount != TotalCount` → `Failure` («Сбой экспорта DWG — экспортировано X из Y валидных листов (перенос файлов не выполняется)» + причины).
4. Полный набор → `FileHelper.MoveFiles(tempDir, ExportDirectory, "*.dwg")` (перезапись существующих) → `Success(ExportDirectory)`; `finally` — `FileCleaner.TryDeleteDirectory`.

## NWC (`NwcExportProcessor` + `NwcViewService`)

1. 3D-вид `3DNavisView`: переиспользуется при точном совпадении имени или создаётся; конфигурация `Fine` + `ShadingWithEdges`; скрытие категорий Mass/Lines и элементов с префиксом `#`. Созданный при неудаче вид удаляется (`CleanupFailedExport`).
2. Опции: `ExportScope.View`, `Coordinates.Shared`, `ConvertElementProperties`, `ExportRoomAsAttribute`, `DivideFileIntoLevels` (Room/Links/Urls/Parts — off).
3. `FileValidator.Verify` → `Success(outputPath)` / `Failure`.

## IFC (`IfcExportProcessor`)

- `IFC2x3` (максимальная совместимость R19–R26), `ExportBaseQuantities = false`, `WallAndColumnSplitting = false`.
- **Требует открытой транзакции** — иначе `ModificationOutsideTransactionException` (в отличие от DWG/NWC/PDF): `Transaction Start → Export → Commit`.
- `FileValidator.Verify` → `Success` / `Failure`.

## DATA (`DataExportProcessor` + `ElementDataExporter`)

1. `GetSheetModels` — тот же отсев и порядок Project Browser, что PDF/DWG (`#`/`?`/прочая пунктуация в папке, номер < 1000). Пустой список листов не срывает DATA (остаётся снимок элементов).
2. Markdown: `# Element Data Export` + `export_time` (UTC) + `sheets: N`; секция `## Sheets (Project Browser)` — таблица `# | number | name | group` в порядке `GetSheetModels`; затем снимок элементов (категория → тип → параметры). `ViewSheet` в агрегат не входят — только таблица листов (отсеянные `#`/`?` / ≥ 1000 в файл не попадают).
3. `File.WriteAllText` → размер файла и число листов — в лог.

## Инварианты (листовые форматы)

1. **Нет частичного успеха:** `printed/exported != valid` → `failed` **до** merge/переноса. Текст «X из Y валидных» + причины — `SheetExportService.BuildIncompleteBatchMessage` (общий для PDF/DWG; PDF добавляет список ненапечатанных листов).
2. `SheetExportService.ExportSheets` — стоп на первой ошибке листа; ошибка листа (false) и исключение фиксируются в `Errors` + лог.
3. `TempFilePath` выставляется только после успешного `FileValidator.VerifyFileWithRetry`.
4. Temp-каталог уникален на запуск (GUID в имени); очистка в `finally` — `FileCleaner.TryDeleteDirectory` (best-effort, не срывает результат).
5. PDF: `ResetToDefaults` в `finally` best-effort (ошибка → Warning); первая ошибка группы форматов — конец.

## Форматы-потомки

Добавление формата — см. `DrawingExportModule/AGENTS.md` («Добавить формат»): `ExportType` + процессор → `AppServices` → `DirectoryLocator` (папка `NN_XXX`) → ribbon/контракт → этот документ.
