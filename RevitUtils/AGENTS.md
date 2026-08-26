# RevitUtils — AI Agent Guide

> [`STYLEGUIDE.md`](../STYLEGUIDE.md)

Stateless Revit API helpers — **стабилизационный слой для Revit 2019–2026**. Зависит от `CommonUtils` и `GeometryUtils` (чистая 2D-математика без Revit API — `GeometryHelper.ComputePolygonSignedArea`/`CalculatePolygonArea` делегируют в `GeometryUtils.PlanarMath.SignedArea`).

## Do Not Delete — Files or Methods

**RevitUtils — frozen zone.** Даже если grep не находит вызовов, код здесь остаётся на месте: он может понадобиться другим проектам, старым веткам или будущим фичам.

| Запрещено | Разрешено |
|-----------|-----------|
| Удалять файлы в `Commands/`, `Helpers/`, `Failures/`, `Models/`, `Hosting/` | Редактировать тела методов (fix, refactor, null-checks, logging) |
| Удалять методы (public, internal, private) — «мёртвые» тоже | **Удалять только методы-дубликаты** — чистые делегаты, переэкспонирующие уже существующее API (Revit API или Nice3point), без вызовов вне RevitUtils |
| Переименовывать классы/методы без `[Obsolete]` + forwarding shim | Добавлять новые методы и `#if REVIT20xx`-ветки; помечать `[Obsolete]` + shim при необходимости обратной совместимости (`#if LEGACY_REVIT_UTILS_API`) |

> Ponytail-audit / «bloat review»: находки в `RevitUtils/` **не применять** (не удалять файлы и методы), **кроме** удаления методов-дубликатов по правилу выше. Чистить можно другие модули; здесь — только правки существующего кода.

**Методы-дубликаты (удалены 2026-08-20):**
- `FamilyHelper.GetHost` / `GetParentFamily` — один в один `FamilyInstance.Host` / `SuperComponent`.
- `ParameterHelper.GetParameterByName` — один в один `Element.FindParameter` (Nice3point).
- `SheetModel.SheetId` — дубль-алиас `SheetModel.ElementId` (вызов `DwgExportProcessor` переведён на `ElementId`).

Мёртвый, но **не** дублирующий код (`SolidHelper`, `ScheduleHelper`, …) остаётся на месте — frozen zone.

**Before new code:** check [Nice3point.RevitExtensions](https://github.com/Nice3point/RevitExtensions) (`FindParameter`, `CollectElements`, `ToMillimeters`, …). Modules call RevitUtils, not raw Revit patterns.

Wrapper methods: only per [`STYLEGUIDE.md → Wrapper methods`](../STYLEGUIDE.md#wrapper-methods), mark `// WHY:`.

## Commands

| File | Purpose |
|------|---------|
| `RevitApplicationCommand<THandler>` | Dispatched command base (no active doc required) |
| `IApplicationCommandHandler` | `Execute(ExternalCommandData, out message)` |

Legacy `RevitCommand`/`CommandContext` removed.

## Helpers (by area)

| Area | Classes |
|------|---------|
| Geometry | `GeometryHelper`, `SolidHelper`, `VectorHelper` (`IsParallel` / `IsPerpendicular` / `AreCoDirectional` — XYZ и `TopologyPoint`, допуск `IsAlmostEqualTo` 1e-9; `IsParallel` принимает встречные; вызывающий передаёт ось элемента, не размерную линию), `WallFaceReferenceHelper` |
| Params | `ParameterHelper` |
| Views/Sheets | `ViewHelper`, `SheetPrintHelper`, `SheetModelHelper`, `ScheduleHelper`, `TitleBlockHelper` |
| Families | `FamilyHelper`, `FamilyLoadOptions`, `ElementTypeHelper` |
| Other | `CategoryHelper`, `LevelHelper`, `GroupHelper`, `LinkHelper`, `RevitWorksetHelper`, `TransactionHelper`, `CommandExecutionHelper`, `RevitFileHelper`, `FilePathHelper`, `UnitManager` |
| Dimensions | `DimensionHelper` — создание размеров и размерных цепочек по геометрии (колонны, стены, сетки) + кросс-версионное пересечение кривых; `GetWallFaceReferences` / `GetWallCutEdgeReferences` / `GetWallCutEdgeWitnesses` принимают `clipTo` (отсев ссылок за пределами отрезка, проекция на ось); `DimensionTextShiftHelper` — концевые переполненные подписи только вдоль `dimension.Curve` наружу, внутренние — от референсов; без стороны референсов середина сдвигается вдоль с чередованием; замер ширины — `Func` снаружи; транзакцию открывает сам, если документ ещё не в tx; полное диагностическое логирование условий сдвига и пропуска |
| Failures/Dialogs | `FailureService`, `RevitDialogMonitor`, `RevitDialogHandler` (legacy) |
| Debug | `PlanDebugLineHelper` — DetailLine (`TryDraw` помечает подкатегорией линии) + снятие линий прошлого запуска (`RemovePreviousDebugLines`) |
| Grid/Flood-fill | `GridFloodFill` — occupancy grid + BFS flood-fill, DDA-трассировка, голосование стороны стены (`VoteOutsideSide`) |
| Hosting | `AssemblyResolver` — **before** `AppServices.Initialize()`; резолвит DLL из папки add-in (itextsharp и пр.). `FindMissingDependencies()` — проверка целостности деплоя на старте; LoadFrom неподписанных, которых ещё нет в домене (наши + Nice3point); уже загруженные и подписанные пакеты не трогает |

**Критично (`DimensionTextShiftHelper`):** линейный `dimension.Curve` обычно unbound — использовать `Line.Origin`/`Direction`, не отключать перпендикуляр по `IsBound == false`. Перед записью `TextPosition` вне кривой включить `DIM_LEADER = 1` и `HasLeader = true` (в API 2019 свойства `HasLeader` нет — только `DIM_LEADER`; если и он не выставился, ERR в лог). Иначе Revit вернёт текст на `dimension.Curve`, перпендикуляр от референсов пропадёт. Не пропускать, не переставлять после позиции.

Сторона «от референсов» — `TryReferencePoint`: только `PlanarFace.Origin`. Хватает боковых граней стен на плане; не-`PlanarFace` → сторона неизвестна, только сдвиг вдоль. Спека: [`Docs/superpowers/specs/2026-08-25-dimension-text-shift-design.md`](../Docs/superpowers/specs/2026-08-25-dimension-text-shift-design.md).

> Merge параллельных линий — `GeometryUtils.ParallelLineMerger` + `CanonicalLine<T>` (не в RevitUtils).
> `CreateSegment` требует **ортонормированную** пару `(Direction, Perpendicular)`; callers не строят пару
> вручную (см. `AutoDimensionModule.RoomOffsetLineBuilder` + `ResolveRoomSideNormal`).
> Пороги — [`Docs/AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md), шаг 9.1.
>
> `GeometryHelper.ResolveRoomSideNormal` при отказе всех проб берёт знак по точке размещения помещения
> (WRN) и логирует ERR, только если помещение вообще без `LocationPoint`.

### PDF print pipeline

`SheetPrintHelper.TryPrintSheetToFile` → refresh viewport views → `ViewHelper.TryOpenZoomAndRefreshSheet` (`TryPrepareSheetLayout` + OpenView + `ZoomSheetSize` + `RefreshActiveView` + settle UI) → delete target if exists → `PrintRange.Current` + `Zoom 100%` → `SubmitPrint`.

`ViewHelper.TryOpenZoomAndRefreshSheet` — hide за рамкой штампа (`TitleBlockHelper.TryPrepareSheetLayout`), затем один `GetOpenUIViews`: закрыть чужие вкладки, native `UIView.ZoomSheetSize`, `RefreshActiveView` и settle UI: `PumpNativeUi` по `UIApplication.MainWindowHandle` (`RedrawWindow(RDW_UPDATENOW)` + 100 мс; при неуспехе — до 100 циклов, ~10 с на вызов). Тот же метод — `ActivateAndRefresh` и `OpenView`. На живом HWND обычный путь — один цикл; длинный — только если прорисовка не принимается. WPF `Dispatcher` не используется: canvas листа — Win32/DirectX.

`ViewHelper.TryZoomToRectangle` — `ZoomAndCenterRectangle` по переданному bbox (печать листа больше не вызывает: fit даёт native `ZoomSheetSize`). `TryZoomSheetNative` — native `UIView.ZoomSheetSize` отдельно.

`TitleBlockHelper.TryPrepareSheetLayout` — одна транзакция на лист; hide элементов (в т.ч. viewport), у которых overlap AABB/`GetBoxOutline` с bbox title block < 50% площади (полностью вне или > половины вне). Без title block — успех без изменений. `Transaction.Commit` уже регенерирует документ — отдельный `Regenerate` перед печатью не нужен.

`TitleBlockHelper.TryGetTitleBlockBoundingBox` — bbox title block на листе.

`ViewHelper.LogSheetViewportDiagnostics` — Warning при пустом листе.
Печать: Inf на границах операции; важные детали из цикла — через `StringBuilder`, один `Log*` (см. [`STYLEGUIDE.md` → Logging](../STYLEGUIDE.md#logging)). Per-sheet Warning/Error при сбое (`Sheet {номер}: {причина}`).

### Dialogs

`RevitDialogMonitor`: 5 s visible, then safe auto-click. Reference: [RevitBatchProcessor scripts](https://github.com/bvn-architecture/RevitBatchProcessor/tree/master/BatchRvtUtil/Scripts). Ambiguous → leave open.

`LinkHelper.ManageDocumentLinks` — called by `TaskExecutor` after doc open (секция + невыгруженные связи). Дедуп связей: сначала снимок `ElementId` через `ToElementIds()`, потом `Delete` (нельзя удалять во время `FilteredElementIterator`). Невалидный `GetExternalFileReference` → удаление связи + warning в `ResultFile.warningMessage` (экспорт не падает).
