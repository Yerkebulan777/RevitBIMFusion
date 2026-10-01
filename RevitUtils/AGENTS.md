# RevitUtils

Stateless Revit API helpers 2019–2026; модули зовут их, не сырой Revit API. Планарная математика — [`GeometryUtils`](../GeometryUtils/AGENTS.md). Перед новым кодом — [Nice3point.RevitExtensions](https://github.com/Nice3point/RevitExtensions). Обёртки — [`STYLEGUIDE.md → Wrapper methods`](../STYLEGUIDE.md#wrapper-methods) + `// WHY:`.

## Frozen zone

Хелпер, который вызывает авторазмер (`AutoDimensionModule`), правится на месте: имя, параметр и формулировка меняются вместе с вызывающим кодом, без `[Obsolete]`. Имя совпадает со словарём в [`AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md#жизненный-цикл-dimline): нормаль сдвига — `ShiftNormal`, не «перпендикуляр» и не «грань».

Остальное заморожено:

- Неиспользуемые **методы** используемых классов удалять можно (raw-name + qualified-call scan).
- Запрещено: удалять файлы в `Commands/`, `Helpers/`, `Failures/`, `Models/`, `Hosting/`; трогать классы без внешних вызовов; переименовывать хелпер, который авторазмер не вызывает, без `[Obsolete]` + shim.
- Unused (bloat-review не применять): `CategoryHelper`, `ClashHelper`, `ElementTypeHelper`, `FamilyHelper`, `FamilyLoadOptions`, `GroupHelper`, `ParameterHelper`, `RevitWorksetHelper`, `ScheduleHelper`, `SolidHelper`, `WallFaceReferenceHelper`.

## Карта

- Команды: `RevitApplicationCommand<THandler>`, `IApplicationCommandHandler`
- Геометрия: `GeometryHelper` (адаптер комнаты), `SolidHelper`, `WallFaceReferenceHelper`, `CanonicalLineBuilder` (`direction`/`shiftNormal` единичные — пару вручную не строить; `shiftNormal` — нормаль сдвига `DimLine`). `ResolveRoomSideNormal` возвращает нормаль сдвига в комнату: все пробы отказали — знак по `LocationPoint` (WRN); ERR — только без `LocationPoint`
- Виды/листы: `ViewHelper`, `SheetPrintHelper`, `SheetModelHelper`, `SheetBrowserSorter`, `TitleBlockHelper`
- Размеры: `DimensionHelper`, `TextShiftHelper` — [контракт](../Docs/AutoDimension.md#критично-revit-api-раскладки-текста)
- Прочее: `LevelHelper.GetCutPlaneElevation`, `LinkHelper`, `TransactionHelper.TryTransactionGroup`, `RevitFileHelper`, `ElementIdHelper` (`int` R19 / `long` R24+), `GridFloodFill`
- Диалоги: `FailureService`, `RevitDialogMonitor` (3 с → safe click; ambiguous — оставить)
- Debug: `DebugLineHelper` (`CreateAppearance` раз на прогон → `TryDraw`)
- Hosting: `AssemblyResolver` **до** `AppServices.Initialize()`; чужой `AssemblyResolve` сверяет имя со снимком DLL, на диск не ходит. `FindMissingDependencies(requiredAssemblies)` — LoadFrom неподписанных; переданные имена — только по файлу, без загрузки. PDF: `TryLoadBundled` перед печатью, не на старте Revit

## Печать PDF

`SheetPrintHelper.TryPrintSheetToFile` → `ViewHelper.TryOpenZoomAndRefreshSheet` (hide за штампом, закрыть чужие вкладки, `ZoomSheetSize`, `PumpNativeUi` на HWND — не WPF Dispatcher) → `PrintRange.Current` + Zoom 100% → `SubmitPrint`. `TitleBlockHelper.TryPrepareSheetLayout` — одна TX, hide при перекрытии штампа < 50% площади; без штампа — no-op; `Commit` уже регенерирует. Лист в логе — `Sheet {номер}`.

## Связи

`LinkHelper.ManageDocumentLinks`: снимок Id → `Delete` (не во время iterator). Битый `GetExternalFileReference` → удалить связь + warning, экспорт не падает.
