# AutoDimensionModule

Алгоритм, настройки и журнал — [обзор AutoDIM](../Docs/AutoDimension.md), в нём таблица «Где искать». Здесь — вход в код и правила изменений. Хелперы Revit, которые зовёт модуль, правятся вместе с ним ([frozen zone](../RevitUtils/AGENTS.md#frozen-zone)).

## Точки входа

Код лежит в папках по темам, namespace повторяет папку: `Pipeline` (прогон), `Settings`, `Journal`, `Lines` (`DimLine` и счёт), `Perimeter`, `Walls`, `Rooms`, `Merging`, `Selection` (отбор граней), `Planning`, `Dimensions` (размеры Revit), `TextLayout`, `Copy`, `Ui`.

- **Прогон:** `PlanDimensionCoordinator.DimensionPlanView` — фазы над `DimensionRunState`. Транзакции и чтение Revit остаются в координаторе, исход разбирает `RunCompletion.Resolve`. Параметры вида собраны в `PlanViewRun`.
- **Периметр:** `PerimeterElementFinder` → `PerimeterFacadePack` → `PerimeterContour` → `PerimeterEdgeOuterFace`.
- **Помещения и план:** `RoomBoundaryPipeline`, [точки по этапам](../Docs/AutoDimension-Rooms.md#жизненный-цикл-dimline).
- **Счёт:** `DimLineScore`, `DimPairScore`, `DimLineCrowding`. `DimLineContext` — один на прогон: `Score` считает свежий набор, `Rescore` — после склеек и обрезок, оба сами обновляют тесноту всего набора. `RefreshCrowding` зовите только сразу после изменения набора; после склейки передайте снятые линии и объединённую (`removed`, `merged`) — контекст сам обновит тесноту точечно, результат тот же, что у полного обновления. Замер Revit — за `IDimLineMeasurer`.
- **Склейка:** [где менять правила](../Docs/AutoDimension-Merging.md#где-менять-правила).
- **Отбор граней:** `UnifiedDuplicateMerge`, `DuplicateSegmentRemoval`, `FaceKeepRules`; запросы цепочек — `DimensionChainRequests`.
- **Размещение:** `DimensionPlan`, `PlanEvaluation`, `PlanSearch`, `PlanVerification`.
- **Размеры:** `DimensionPlacement` + `PlanLineDimensioner.TryCreateDimension`. Судьбу существующих размеров решает `ExistingLinearDimensionPolicy` (`ExistingDimensionRule.IsKept`).
- **Текст:** `TextLayout/`, `DimensionTextLayoutSession`.
- **Копирование на этажи:** `DimensionCopyCoordinator` → `DimensionCopySourceReader` → `DimensionCopyTargetIndex` + `DimensionCopyFaceMatcher` → `DimensionCopyPreflight` → `DimensionCopyCreator` + `DimensionCopyText`. Новые правила — чистыми функциями в `DimensionCopyGeometry` с тестами.
- **Настройки:** `DimensionSettingsCatalog` → `DimensionAlgorithmSettings` → `Ui/DimensionSettingsWindow`.
- **Пакет:** `DimensionBatch` откатывает каждый вид ([контракт](../Docs/BimPluginContract.md#autodim)). Экспортный `LinkHelper` сюда не переносить.

## Как менять

- **Решения — без Revit.** Чтение и запись API держите в сессиях и координаторе, правила — в чистых классах, чтобы их проверял `AutoDimensionModule.Tests`.
- **Новый порог:** свойство `DimensionThresholds` + строка `DimensionSettingsCatalog.Items`. Производное от порога — вычисляемое свойство, не `static readonly`, иначе Settings не применится. Пороги статичны ([ADR 0001](../Docs/adr/0001-dimension-thresholds-stay-static.md)).
- **Новый этап:** значение `DimStep`; строка `DimensionSettingsCatalog.Stages` (номер, слой, раздел, `Optional`); имя слоя в `DimLineStyleNames.cs`, прежнее — в `RenumberedLayers`; цвет в `DimLineStyles.GetColor`; запуск в `RoomBoundaryCollector.BuildRoomLines` или `RoomBoundaryPipeline`; для отключаемого — `IsEnabled`/`SetOptionalStageEnabled`. Затем обновите [таблицу этапов](../Docs/AutoDimension.md#этапы).
- **Строка настроек без этапа** (как «Видимость размеров», `DimensionCategoryRow`): наследник `StageRow` и свой `DataTemplate` в `DimensionSettingsWindow.xaml`.
- IFC-контур отделки — через `Nice3point.Revit.Api.RevitAPIIFC`.
