# RevitUtils

Stateless Revit API helpers, 2019–2026. Планарная математика — [`GeometryUtils`](../GeometryUtils/AGENTS.md). Модули зовут RevitUtils, не сырой Revit API. Перед новым кодом — [Nice3point.RevitExtensions](https://github.com/Nice3point/RevitExtensions). Обёртки — [`STYLEGUIDE.md → Wrapper methods`](../STYLEGUIDE.md#wrapper-methods) + `// WHY:`.

## Frozen zone

Неиспользуемые **методы** используемых классов можно удалять (raw-name + qualified-call scan). **Классы** без внешних вызовов не трогать.

Запрещено: удалять файлы в `Commands/`, `Helpers/`, `Failures/`, `Models/`, `Hosting/`; трогать unused-классы; переименовывать без `[Obsolete]` + shim.

Unused (bloat-review не применять): `CategoryHelper`, `ClashHelper`, `ElementTypeHelper`, `FamilyHelper`, `FamilyLoadOptions`, `GroupHelper`, `ParameterHelper`, `RevitWorksetHelper`, `ScheduleHelper`, `SolidHelper`, `WallFaceReferenceHelper`.

## Карта

- Команды: `RevitApplicationCommand<THandler>`, `IApplicationCommandHandler`
- Геометрия: `GeometryHelper` (адаптер комнаты, `ResolveRoomSideNormal`), `SolidHelper`, `WallFaceReferenceHelper`, `CanonicalLineBuilder` (`direction`/`perpendicular` единичные — пару не строить вручную)
- Виды/листы: `ViewHelper`, `SheetPrintHelper`, `SheetModelHelper`, `SheetBrowserSorter`, `TitleBlockHelper`
- Размеры: `DimensionHelper`, `TextShiftHelper` — контракт [`AutoDimension.md`](../Docs/AutoDimension.md#критично-revit-api-раскладки-текста)
- Прочее: `LevelHelper.GetCutPlaneElevation`, `LinkHelper`, `TransactionHelper.TryTransactionGroup`, `RevitFileHelper`, `ElementIdHelper` (`int` R19 / `long` R24+)
- Диалоги: `FailureService`, `RevitDialogMonitor` (3 с → safe click; ambiguous → оставить)
- Debug: `DebugLineHelper` (`CreateAppearance` раз на прогон → `TryDraw`)
- Grid: `GridFloodFill`
- Hosting: `AssemblyResolver` **до** `AppServices.Initialize()`. Чужой `AssemblyResolve` сверяет имя со снимком DLL и не ходит на диск. `FindMissingDependencies(requiredAssemblies)` — LoadFrom неподписанных; переданные имена только по файлу, без загрузки. PDF: `TryLoadBundled` перед печатью, не на старте Revit

`ResolveRoomSideNormal`: все пробы отказали — знак по `LocationPoint` (WRN); ERR только если нет `LocationPoint`.

## Печать PDF

`SheetPrintHelper.TryPrintSheetToFile` → `ViewHelper.TryOpenZoomAndRefreshSheet` (hide за штампом, закрыть чужие вкладки, `ZoomSheetSize`, `PumpNativeUi` на HWND — не WPF Dispatcher) → `PrintRange.Current` + Zoom 100% → `SubmitPrint`.

`TitleBlockHelper.TryPrepareSheetLayout` — одна TX; hide overlap с title block < 50% площади. Без штампа — no-op. `Commit` уже регенерирует.

Лист в логе — `Sheet {номер}`.

## Связи

`LinkHelper.ManageDocumentLinks`: снимок Id → `Delete` (не во время iterator). Битый `GetExternalFileReference` → удалить связь + warning, экспорт не падает.
