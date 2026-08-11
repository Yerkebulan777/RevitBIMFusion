# RevitUtils — AI Agent Guide

> [`STYLEGUIDE.md`](../STYLEGUIDE.md)

Stateless Revit API helpers — **стабилизационный слой для Revit 2019–2026**. Зависит от `CommonUtils` и `GeometryUtils` (чистая 2D-математика без Revit API — `GeometryHelper.ComputePolygonSignedArea`/`CalculatePolygonArea` делегируют в `GeometryUtils.PlanarMath.SignedArea`).

## Do Not Delete — Files or Methods

**RevitUtils — frozen zone.** Даже если grep не находит вызовов, код здесь остаётся на месте: он может понадобиться другим проектам, старым веткам или будущим фичам.

| Запрещено | Разрешено |
|-----------|-----------|
| Удалять файлы в `Commands/`, `Helpers/`, `Failures/`, `Models/`, `Hosting/` | Редактировать тела методов (fix, refactor, null-checks, logging) |
| Удалять методы (public, internal, private) — «мёртвые» тоже | Добавлять новые методы и `#if REVIT20xx`-ветки |
| Переименовывать классы/методы без `[Obsolete]` + forwarding shim | Помечать `[Obsolete]` + shim при необходимости обратной совместимости; предпочтительно `#if LEGACY_REVIT_UTILS_API` |

> Ponytail-audit / «bloat review»: находки в `RevitUtils/` **не применять** (не удалять файлы и методы). Чистить можно другие модули; здесь — только правки существующего кода.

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
| Geometry | `GeometryHelper`, `SolidHelper`, `VectorHelper`, `ParallelLineMerger` (Obsolete → GeometryUtils), `WallFaceReferenceHelper` |
| Params | `ParameterHelper` |
| Views/Sheets | `ViewHelper`, `SheetPrintHelper`, `SheetModelHelper`, `ScheduleHelper`, `TitleBlockHelper` |
| Families | `FamilyHelper`, `FamilyLoadOptions`, `ElementTypeHelper` |
| Other | `CategoryHelper`, `LevelHelper`, `GroupHelper`, `LinkHelper`, `RevitWorksetHelper`, `TransactionHelper`, `CommandExecutionHelper`, `RevitFileHelper`, `FilePathHelper`, `UnitManager` |
| Failures/Dialogs | `FailureService`, `RevitDialogMonitor`, `RevitDialogHandler` (legacy) |
| Debug | `PlanDebugLineHelper` — DetailLine drawing (`TryDraw` помечает линию подкатегорией `RevitBIMFusion Debug`) + снятие линий прошлого запуска по этой метке (`RemovePreviousDebugLines`, нужна открытая транзакция) + различимые цвета помещений (`GetRoomColor`, golden-angle HSV) |
| Grid/Flood-fill | `GridFloodFill` — occupancy grid + BFS flood-fill, DDA-трассировка, голосование стороны стены (`VoteOutsideSide`) |
| Hosting | `AssemblyResolver` — **before** `AppServices.Initialize()`; резолвит DLL из папки add-in (itextsharp и пр.). `FindMissingDependencies()` — проверка целостности деплоя на старте; сканирует только неподписанные сборки (наши + Nice3point), внутрь сторонних пакетов не заходит |

> **`ParallelLineMerger` / `MergedLine<T>` — Obsolete shim** (forward to `GeometryUtils`). Новый код —
> `GeometryUtils.ParallelLineMerger` + `IParallelLineSegment<T>` на `TopologyPoint`; RevitUtils-обёртка
> конвертирует XYZ↔TopologyPoint и мм→фут для прежних public-сигнатур.
>
> `GeometryUtils.ParallelLineMerger.CreateSegment` требует **ортонормированную** пару `(Direction, Perpendicular)`:
> только тогда `(AlongMin, AlongMax, PerpOffset)` обратимы в точку XY, и предикат может пересчитать один
> сегмент в базис другого. `CreateSegment` это гарантирует — вызывающие берут именно её, а не строят пару
> вручную (см. `AutoDimensionModule.RoomOffsetLineBuilder`, где нормаль-«подсказку» знака для
> `CreateSegment` поставляет `ResolveRoomSideNormal`).
>
> Пороги и допуски merge — [`Docs/AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md), шаг 9.1.
>
> `GeometryHelper.ResolveRoomSideNormal` при отказе всех проб берёт знак по точке размещения помещения
> (WRN) и логирует ERR, только если помещение вообще без `LocationPoint`.

### PDF print pipeline

`SheetPrintHelper.TryPrintSheetToFile` → refresh viewport views → activate sheet → `TryPrepareSheetLayout` (hide) → один `Regenerate` → `TryZoomToRectangle` (bbox title block) или `TryZoomSheetNative` → delete target if exists → `PrintRange.Current` + `Zoom 100%` → `SubmitPrint`.

`ViewHelper.TryZoomToRectangle` — `ZoomAndCenterRectangle` по переданному bbox; `TryZoomSheetNative` — native `UIView.ZoomSheetSize`.

`TitleBlockHelper.TryPrepareSheetLayout` — одна транзакция на лист; hide элементов (в т.ч. viewport), у которых overlap AABB/`GetBoxOutline` с bbox title block < 50% площади (полностью вне или > половины вне). Без title block — успех без изменений.

`TitleBlockHelper.TryGetTitleBlockBoundingBox` — bbox title block на листе (zoom + hide).

`ViewHelper.LogSheetViewportDiagnostics` — Warning при пустом листе.
Печать: Inf на границах операции; важные детали из цикла — через `StringBuilder`, один `Log*` (см. [`STYLEGUIDE.md` → Logging](../STYLEGUIDE.md#logging)). Per-sheet Warning/Error при сбое (`Sheet {номер}: {причина}`).

### Dialogs

`RevitDialogMonitor`: 5 s visible, then safe auto-click. Reference: [RevitBatchProcessor scripts](https://github.com/bvn-architecture/RevitBatchProcessor/tree/master/BatchRvtUtil/Scripts). Ambiguous → leave open.

`LinkHelper.ManageDocumentLinks` — called by `TaskExecutor` after doc open (секция + невыгруженные связи). Дедуп связей: сначала снимок `ElementId` через `ToElementIds()`, потом `Delete` (нельзя удалять во время `FilteredElementIterator`). Невалидный `GetExternalFileReference` → удаление связи + warning в `ResultFile.warningMessage` (экспорт не падает).
