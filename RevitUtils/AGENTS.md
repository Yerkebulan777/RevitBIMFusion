# RevitUtils — Руководство по AI-агенту

> [`STYLEGUIDE.md`](../STYLEGUIDE.md)

Stateless Revit API helpers — **стабилизационный слой для Revit 2019–2026**. Зависит от `CommonUtils` и `GeometryUtils` (планарная 2D-математика и векторные предикаты на `XYZ` — `PlanarMath`, `VectorHelper`; `GeometryHelper` делегирует площадь и ray-casting в `PlanarMath`).

## Запрет удаления файлов и методов

**Политика очистки (решение владельца 2026-08-26):** неиспользуемые методы можно удалять в КЛАССАХ, которые используются (после проверки вызовов по всему решению — raw-name scan + qualified-call scan). КЛАССЫ без единого использования вне себя целиком не трогать — прибережём на будущее.

| Запрещено | Разрешено |
|-----------|-----------|
| Удалять файлы в `Commands/`, `Helpers/`, `Failures/`, `Models/`, `Hosting/` | Редактировать тела методов (fix, refactor, null-checks, logging) |
| Трогать классы без единого использования вне себя (frozen) | Удалять неиспользуемые методы используемых классов и методы-дубликаты (чистые делегаты поверх Revit API/Nice3point) |
| Переименовывать классы/методы без `[Obsolete]` + forwarding shim | Добавлять новые методы и `#if REVIT20xx`-ветки; помечать `[Obsolete]` + shim при необходимости обратной совместимости (`#if LEGACY_REVIT_UTILS_API`) |

> Ponytail-audit / «bloat review»: находки в полностью неиспользуемых классах (`CategoryHelper`, `ClashHelper`, `ElementTypeHelper`, `FamilyHelper`, `FamilyLoadOptions`, `GroupHelper`, `ParameterHelper`, `RevitWorksetHelper`, `ScheduleHelper`, `SolidHelper`, `WallFaceReferenceHelper`) **не применять**. В используемых классах мёртвые методы удаляются по политике выше.

Мёртвый, но **не** дублирующий код остаётся на месте только внутри неиспользуемых классов.

**Перед написанием нового кода:** проверь [Nice3point.RevitExtensions](https://github.com/Nice3point/RevitExtensions) (`FindParameter`, `CollectElements`, `ToMillimeters`, …). Модули вызывают RevitUtils, а не сырые паттерны Revit API.

Методы-обёртки: только согласно [`STYLEGUIDE.md → Wrapper methods`](../STYLEGUIDE.md#wrapper-methods), с пометкой `// WHY:`.

## Команды

| Файл | Назначение |
|------|------------|
| `RevitApplicationCommand<THandler>` | Базовый класс команды диспетчеризации (активный документ не требуется) |
| `IApplicationCommandHandler` | `Execute(ExternalCommandData, out message)` |

## Хелперы по областям

| Область | Классы |
|------|---------|
| Geometry | `GeometryHelper` (Revit-адаптер: кэш полигона комнаты, `ResolveRoomSideNormal`, тесселяция `Curve`), `SolidHelper`, `WallFaceReferenceHelper`. Векторные предикаты и точка-в-полигоне — [`GeometryUtils`](../GeometryUtils/AGENTS.md) (`VectorHelper`, `PlanarMath`) |
| Params | `ParameterHelper` |
| Views/Sheets | `ViewHelper` (`CollectInView`, `CollectVisibleElements`), `SheetPrintHelper`, `SheetModelHelper` (`GetBrowserVisibleSheets`, `GetSheetModels`), `SheetBrowserSorter` (tes-linked: папки `GetFolderItems` + отсев `#`/`?`/не буквы-цифры-пробелы / нет букв + `NaturalStringComparer` / `StrCmpLogicalW` + `SortingOrder`), `ScheduleHelper`, `TitleBlockHelper` |
| Families | `FamilyHelper`, `FamilyLoadOptions`, `ElementTypeHelper` |
| Dimensions | `DimensionHelper` — создание размеров (`CreateDimension`) и список линейных типов (`GetLinearDimensionTypes`); сбор ссылок по геометрии стен/колонн переехал в `AutoDimensionModule`; `TextShiftHelper` — `TryEnableTypeLeader` (подготовка `DIM_LEADER` до snapshot), запись/сброс `TextPosition` (`TrySetTextPosition` / `TryResetTextPosition`); раскладку считает `AutoDimensionModule` |
| Other | `CategoryHelper`, `LevelHelper` (`GetCutPlaneElevation` — отметка секущей Cut Plane плана), `GroupHelper`, `LinkHelper`, `RevitWorksetHelper`, `TransactionHelper` (`CreateTransaction`, `TryTransactionGroup` — Create/Apply как один undo с откатом группы), `CommandExecutionHelper`, `RevitFileHelper`, `FilePathHelper` (`TryGetWorksharingCentralPath`), `UnitManager`, `ElementIdHelper` (`GetRaw` / `Create` — REVIT2019 `int` / REVIT2024+ `long`) |
| Failures/Dialogs | `FailureService`, `RevitDialogMonitor`, `RevitDialogHandler` (legacy) |
| Debug | `DebugLineHelper` — DetailLine: `CreateAppearance` (подкатегория + цвет + толщина, один раз на прогон; стиль включается на виде и в шаблоне) → `TryDraw` (без `GetElement` на каждую линию) + снятие линий прошлого запуска по переданным именам стилей (`RemovePreviousDebugLines`) |
| Grid/Flood-fill | `GridFloodFill` — occupancy grid + BFS flood-fill (`Build`/`MarkRectOccupied`/`MarkFilledRect`/`RunFloodFill`), пробы наружной стороны (`MeasureOutsideLength`, `OutsideIntervals`) |
| Hosting | `AssemblyResolver` — **before** `AppServices.Initialize()`; резолвит DLL из папки add-in (itextsharp и пр.). `FindMissingDependencies()` — проверка целостности деплоя на старте; LoadFrom неподписанных, которых ещё нет в домене (наши + Nice3point); уже загруженные и подписанные пакеты не трогает |

**Критично (`TextShiftHelper`, Revit API):** подготовка — `TryEnableTypeLeader` на выбранных типах H/V до snapshot (только `DIM_LEADER = 1`, без `TextPosition`). Off-line запись: идемпотентный `DIM_LEADER = 1`, затем `HasLeader = true` только если `NumberOfSegments ≤ 1` (`#if !REVIT2019`; у цепочки setter бросает; в R19 свойства нет). Не кешировать и не переставлять после позиции — иначе Revit вернёт текст на `dimension.Curve`. Create и Apply раскладки — отдельные TX в `TransactionHelper.TryTransactionGroup`; явный `Document.Regenerate` не вызывается. Полный контракт — [`Docs/AutoDimension.md` → «Критично: Revit API раскладки текста»](../Docs/AutoDimension.md#критично-revit-api-раскладки-текста).

> Каноническая линия размера — `CanonicalLineBuilder` (RevitUtils/Helpers; `Build` — along-пределы,
> длина, защита от нулевой длины). `Build` требует единичные `direction`/`perpendicular` (ортонормированная
> пара); callers не строят пару вручную (см. `AutoDimensionModule.RoomOffsetLineBuilder` + `ResolveRoomSideNormal`).
> Пороги — таблицы констант в [`Docs/AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md) и [`Docs/AutoDimension-Perimeter.md`](../Docs/AutoDimension-Perimeter.md).
>
> `GeometryHelper.ResolveRoomSideNormal` при отказе всех проб берёт знак по точке размещения помещения
> (WRN) и логирует ERR, только если помещение вообще без `LocationPoint`.

### Конвейер печати PDF

`SheetPrintHelper.TryPrintSheetToFile` → refresh viewport views → `ViewHelper.TryOpenZoomAndRefreshSheet` (`TryPrepareSheetLayout` + активация вида + `ZoomSheetSize` + `RefreshActiveView` + settle UI) → delete target if exists → `PrintRange.Current` + `Zoom 100%` → `SubmitPrint`.

`ViewHelper.TryOpenZoomAndRefreshSheet` — hide за рамкой штампа (`TitleBlockHelper.TryPrepareSheetLayout`), затем один `GetOpenUIViews`: закрыть чужие вкладки, native `UIView.ZoomSheetSize`, `RefreshActiveView` и settle UI: `PumpNativeUi` по `UIApplication.MainWindowHandle` (`RedrawWindow(RDW_UPDATENOW)` + 100 мс; при неуспехе — до 100 циклов, ~10 с на вызов). `ActivateAndRefresh` использует тот же механизм. На живом HWND обычный путь — один цикл; длинный — только если прорисовка не принимается. WPF `Dispatcher` не используется: canvas листа — Win32/DirectX.

`TitleBlockHelper.TryPrepareSheetLayout` — одна транзакция на лист; hide элементов (в т.ч. viewport), у которых overlap AABB/`GetBoxOutline` с bbox title block < 50% площади (полностью вне или > половины вне). Без title block — успех без изменений. `Transaction.Commit` уже регенерирует документ — отдельный `Regenerate` перед печатью не нужен.


`ViewHelper.LogSheetViewportDiagnostics` — Warning при пустом листе.
Печать: Inf на границах операции; важные детали из цикла — через `StringBuilder`, один `Log*` (см. [`STYLEGUIDE.md` → Logging](../STYLEGUIDE.md#logging)). Per-sheet Warning/Error при сбое (`Sheet {номер}: {причина}`).

### Диалоговые окна

`RevitDialogMonitor`: 3 s visible, then safe auto-click. Caption, класс окна, тело и все кнопки в лог (`Class={WindowClass}`, `Revit dialog text` / `Revit dialog buttons`). Тело: Win32, затем `DialogBoxShowing.Message`, затем MSAA по диалогу и `DirectUIHWND` (`DISP_E_MEMBERNOTFOUND` на корне не обрывает обход). Reference: [RevitBatchProcessor scripts](https://github.com/bvn-architecture/RevitBatchProcessor/tree/master/BatchRvtUtil/Scripts). Ambiguous → leave open.

`LinkHelper.ManageDocumentLinks` — вызывается из `TaskExecutor` после открытия модели (секция + невыгруженные связи). Дедуп связей: сначала снимок `ElementId` через `ToElementIds()`, потом `Delete` (нельзя удалять во время `FilteredElementIterator`). Невалидный `GetExternalFileReference` → удаление связи + warning в `ResultFile.warningMessage` (экспорт не падает).
