# RevitUtils

Stateless Revit API helpers 2019–2026; модули зовут их, не сырой Revit API. Планарная математика — [`GeometryUtils`](../GeometryUtils/AGENTS.md). Перед новым кодом — `RevitUtils.Helpers.RevitExtensions` (замена Nice3point.Revit.Extensions, пакет удалён). Обёртки — [`STYLEGUIDE.md → Wrapper methods`](../STYLEGUIDE.md#wrapper-methods).

Код без вызовов в `RevitUtils` сохраняется, он нужен на будущее: метод или класс удаляется только по прямой просьбе пользователя, даже если ревью называет его мёртвым.

## Frozen zone

Хелпер, который вызывает авторазмер (`AutoDimensionModule`), правится на месте: имя, параметр и формулировка меняются вместе с вызывающим кодом, без `[Obsolete]`. Имя совпадает со словарём [`AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md#жизненный-цикл-dimline): нормаль сдвига — `ShiftNormal`, не «перпендикуляр» и не «грань».

Остальное заморожено:

- Нельзя: удалять файлы в `Commands/`, `Helpers/`, `Failures/`, `Models/`, `Hosting/`; трогать классы без внешних вызовов; переименовывать хелпер, который авторазмер не вызывает, без `[Obsolete]` + shim.
- Unused (bloat-review не применять): `CategoryHelper`, `ClashHelper`, `ElementTypeHelper`, `FamilyLoadOptions`, `ParameterHelper`, `RevitWorksetHelper`, `ScheduleHelper`, `SolidHelper`, `WallFaceReferenceHelper`.

## Нюансы

- `RevitApplicationCommand<THandler>` — Revit 2023+: `ResolveHelper.BeginAssemblyResolveScope`; R19: подписка на `ResolveHelper.ResolveAssembly` на время команды (`#if REVIT2019`).
- `CanonicalLineBuilder`: `direction`/`shiftNormal` единичные, пару вручную не строить; `shiftNormal` — нормаль сдвига `DimLine`. `GeometryHelper.ResolveRoomSideNormal` возвращает нормаль сдвига в комнату: все пробы отказали — знак по `LocationPoint` (WRN); ERR — только без `LocationPoint`.
- `DimensionHelper`, `TextShiftHelper` — [контракт](../Docs/AutoDimension.md#критично-revit-api-раскладки-текста).
- `ElementIdHelper` использует `int` в R19/R23 и `long` начиная с R24. Для Id из внешнего файла используйте `TryCreate` с проверкой диапазона.
- `ViewHelper.Find3DView` ищет обычный 3D-вид по точному имени или делегату отбора; `ZoomToFit` подгоняет открытый `UIView`. Открытые окна берите через `using` с `OpenViewWindows`: он освобождает все хендлы `UIView`. `ZoomToBox` вписывает `BoundingBoxXYZ` (с его `Transform`) через `ZoomAndCenterRectangle` (`false`, если у вида нет открытого окна) и не зависит от устаревших габаритов вида после смены секущей рамки. `CreateIsometric3DView` создаёт вид в открытой вызывающим кодом транзакции и ставит ему уровень детализации «Высокий» (`ViewDetailLevel.Fine`). `GetOrCreateNavisworksView` находит или строит в транзакции вызывающего общий вид `3DNavisView` для ClashWorks и 3D-экспорта.
- `ViewGraphicsHelper` инкапсулирует переопределения графики элементов и фильтров вида (`OverrideGraphicSettings`, `ParameterFilterElement`, сплошную заливку и кросс-версионные правила R19–R26). `SetModelCategoryTransparency` ставит прозрачность всем модельным категориям вида и не бросает при отказе вида или шаблона.
- `FilePathHelper.TryGetCentralModelPath` безопасно возвращает центральный путь для моделей с совместной работой.
- `RevitDialogMonitor`: 3 с → safe click; ambiguous — оставить.
- `DebugLineHelper`: `CreateAppearance` раз на прогон → `TryDraw`.
- `AssemblyResolver` **до** `AppServices.Initialize()`; чужой `AssemblyResolve` сверяет имя со снимком DLL, на диск не ходит. `FindMissingDependencies(requiredAssemblies, lazyAssemblies)` — LoadFrom неподписанных, кроме `lazy`; переданные имена — только по файлу, без загрузки. PDF: `TryLoadBundled` перед печатью, не на старте Revit.
- `LinkHelper.EnumerateLoadedLinks` перечисляет пары «экземпляр связи и загруженный документ» в текущем контексте Revit API. `LinkHelper.GetLoadedLinkDocuments` возвращает снимок документов без дублей, `LinkHelper.GetLoadedLinkInstances` — снимок всех размещений. `LinkHelper.ManageDocumentLinks` — только воркер, на отсоединённом открытии исходного файла; в открытой модели пользователя не звать: там `LinkHelper.RemoveDetachedAndDuplicateLinks` удаляет только дубли по имени, повторные размещения в той же точке (только загруженные связи) и копии с именем на «отсоединено» (`LinkFileRules.IsDetachedCopy`), а `AddLink` такие копии не подключает. Этап дублей и отсоединённых копий не берёт вложенные связи; правила STR/ELE и незагруженных в `ManageDocumentLinks` их по-прежнему проверяют. Снимок Id → `Delete`, не во время iterator. `LinkRules` выбирает keeper с учётом фактического результата удаления и применяет STR/ELE-правила; API/TX/logging остаются в `LinkHelper`. Связи грузит Revit, add-in их не перезагружает. Незагруженные удаляются без пользовательского warning, с записью имени/пути в журнал; в STR сохраняются только загруженные связи STR (КЖ, КР, КГ) и ELE, прочие разделы удаляются всегда. В STR invalid external reference даёт удаление и прежний warning об успехе/отказе; null reference сохраняется. Контракт — [WorkerBridge](../Docs/BimPluginContract.md).
- `LinkFileSearch.Find` ищет RVT на диске по точному пути или по имени в структуре `01_PROJECT/<раздел>/<папка с RVT>` и её подпапках. Использует обход каталогов из `CommonUtils.FileSystem.DirectoryLocator` и пропускает папки с `#`. Возвращает до двух совпадений для проверки однозначности. Revit API для поиска не требуется.

## Печать PDF

`SheetPrintHelper.TryPrintSheetToFile` / `PrintSheetToFile` → `ViewHelper.TryOpenZoomAndRefreshSheet` (hide за штампом, закрыть чужие вкладки, `ZoomSheetSize`, `PumpNativeUi` на HWND — не WPF Dispatcher) → `PrintRange.Current` + Zoom 100% → `SubmitPrint`. `TitleBlockHelper.TryPrepareSheetLayout` — одна TX, hide при перекрытии штампа < 50% площади; без штампа — no-op; `Commit` уже регенерирует. Второй проход цветного штампа: `SheetPrintHelper.PrintPreparedTitleBlockToFile` на активном листе сразу после первого прохода → `TitleBlockHelper.TryRunWithTitleBlocksOnly`. Метод в одной транзакции удаляет всё, кроме `OST_TitleBlocks` с вложенными через `SuperComponent` семействами и `IsTitleblockRevisionSchedule`, вызывает `SubmitPrint` и откатывает транзакцию. Первый проход штамп не трогает: закладки и сдвиг наложения считаются от угла штампа. Вьюпорт на листе не скрывается (`CanBeHidden`), поэтому прежний `TryIsolateTitleBlocks` оставлял виды в цветном проходе; сейчас он не вызывается. Оба метода возвращают `SheetPrintOutcome` с `sheet.Outline.Min` для компенсации сдвига при наложении и снимают скрытие через `RestoreHiddenElements`. Лист в логе — `Sheet {номер}`.
