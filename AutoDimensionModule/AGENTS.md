# AutoDimensionModule

> Алгоритм — [`AutoDimension.md`](../Docs/AutoDimension.md) · [Perimeter](../Docs/AutoDimension-Perimeter.md) · [Rooms](../Docs/AutoDimension-Rooms.md) · [TextLayout](../Docs/AutoDimension-TextLayout.md) · [Analysis](../Docs/AutoDimension-Analysis.md). Геометрия — [`GeometryUtils`](../GeometryUtils/AGENTS.md). Хелперы Revit, которые зовёт модуль, правятся вместе с ним ([frozen zone](../RevitUtils/AGENTS.md#frozen-zone)).

Лента **AUTODIM** (pulldown, как EXPORT): **Run** — весь прогон; **Settings** — `DimensionSettingsWindow` ([настройки](../Docs/AutoDimension.md#настройки-алгоритма-settings)). Лог — `Logs/DIM/{RevitFileName} DIM.log`.

**Отладка и видимость.** Каждый этап `01`…`13` имеет свою галочку отладки (по умолчанию выключена): линии и журнал этапа независимо от видимости. Без отладки видимость этапа выключена и заблокирована; отладка разрешает видимость, но не включает её. `14` без слоя. Галочка «Помещения» заблокирована, пока не включена отладка хотя бы одного этапа. Правка ленты, `DimStyleToggle`, `DimLineJournal.HideStage` сохраняет [правила видимости](../Docs/AutoDimension.md#видимость-слоёв).

- Подробная раскладка текста — отладка `12`, контуры эталона — `13`; Warning/Error пишутся всегда.
- `05` рисует все оставшиеся линии, `03` — текущие линии периметра до сбора помещений, `11` — полные дубли исходного снимка. Удаление дублей выполняется и без отладки: при правке читать [правило шага 11](../Docs/AutoDimension-Rooms.md#11-отбор-размерных-линий).
- Скрытый снимок с отладкой участвует в базе сравнения; без отладки — нет.

| Зона             | Точки входа                                                                                                                                                                                                                                              |
| ---------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Оркестрация      | `PlanDimensionCoordinator` (`PlanViewRun`: CutZ, типы H/V из `AutoDimensionAlgorithm.xml`, `ShortCurveTolerance`). Пороги статичны — [ADR 0001](../Docs/adr/0001-dimension-thresholds-stay-static.md)                                                     |
| Периметр         | `PerimeterElementFinder` → `PerimeterFacadePack` → `PerimeterContour` → offset / outer face                                                                                                                                                              |
| Помещения        | `RoomBoundaryPipeline`: этапы `04`–`11` ([Rooms](../Docs/AutoDimension-Rooms.md)). 03 готовит грани до помещений; переставляются `05`–`09` (каждое помещение отдельно), 10 выполняется после них. Правка конвейера — в той же правке таблица [жизненного цикла `DimLine`](../Docs/AutoDimension-Rooms.md#жизненный-цикл-dimline) |
| Счёт и плотность | `DimLineScore`, `DimPairScore`, `DimLineContext` (один на прогон: `Fresh` / `Settle` / `EnsureScored`) — [счёт](../Docs/AutoDimension-Rooms.md#счёт-dimlinescore)                                                                                         |
| Оценка склейки   | `MergeFrame` + `RoomMergePair`, очередь `RoomLineMerger.Merge` (10), `PairTextPacking` — [Rooms](../Docs/AutoDimension-Rooms.md)                                                                                                                          |
| Размеры          | `DimensionPlacement` + `PlanLineDimensioner.TryCreateDimension`; общая грань — у одной цепочки: `ReferenceLedger` ([отбор](../Docs/AutoDimension-Rooms.md#отбор-общей-грани))                                                                              |
| Текст            | `TextLayout/` (Classifier → Candidates → BatchLayout → Apply), `DimensionTextLayoutSession`                                                                                                                                                              |
| Политика         | `ExistingLinearDimensionPolicy` (locked/Grid оставить)                                                                                                                                                                                                   |
| Анализ (14)      | `DimensionAnalysisCollector` (Revit) → `DimensionAnalysis` (чистая логика) → `DimensionAnalysisReport` → `MarkdownDocument` (`CommonUtils`). Только читает; новая метрика — тест в `DimensionAnalysisTests`                                              |
| Настройки        | `DimensionSettingsCatalog` → `DimensionAlgorithmSettings` (XML, `Apply` в начале прогона) → `Ui/DimensionSettingsWindow`                                                                                                                                 |

- IFC finish — `Nice3point.Revit.Api.RevitAPIIFC`. Новый параметр — через `PlanDimensionCoordinator.Execute`.
- Новый или перенумерованный этап — значение `DimStep`, строка `DimensionSettingsCatalog.Stages` (тест `StagesCoverEveryStepInEnumOrder`), слой и цвет в `DimLineStyles` (старое имя слоя — в `_former`), ветка запуска в `RoomBoundaryCollector.ApplyRoom` или `RoomBoundaryPipeline.Apply`.
- Новый порог — свойство `DimensionThresholds` + строка `DimensionSettingsCatalog.Items` (тест `CatalogCoversEveryThresholdPropertyOnce`). Производное от порога — вычисляемое свойство, не `static readonly`, иначе Settings не применится.
