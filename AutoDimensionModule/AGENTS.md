# AutoDimensionModule

> Алгоритм — [`AutoDimension.md`](../Docs/AutoDimension.md) · [Perimeter](../Docs/AutoDimension-Perimeter.md) · [Rooms](../Docs/AutoDimension-Rooms.md) · [TextLayout](../Docs/AutoDimension-TextLayout.md) · [Analysis](../Docs/AutoDimension-Analysis.md). Геометрия — [`GeometryUtils`](../GeometryUtils/AGENTS.md). Хелперы Revit, которые зовёт этот модуль, правятся вместе с ним ([frozen zone](../RevitUtils/AGENTS.md#frozen-zone)).

Лента **AUTODIM** (pulldown, как EXPORT): **Run** — весь прогон (размеры, снимки `01`…`11`, `13 DIM Text`); **Settings** — `DimensionSettingsWindow` ([настройки](../Docs/AutoDimension.md#настройки-алгоритма-settings)). Снимки `01`…`11` после прогона скрыты; размеры и эталон `13 DIM Text` видны; видимость — флажки Settings, снятие старых слоёв — [видимость](../Docs/AutoDimension.md#видимость-слоёв). Правка ленты, `DimStyleToggle` или `DimLineJournal.HideStage` эти правила сохраняет. Лог — `Logs/DIM/{RevitFileName} DIM.log`.

| Зона | Точки входа |
|------|-------------|
| Оркестрация | `PlanDimensionCoordinator` (CutZ; типы H/V из `AutoDimensionAlgorithm.xml`, столбик под этапами в Settings) |
| Периметр | `PerimeterElementFinder` → `PerimeterFacadePack` → `PerimeterContour` → offset / outer face |
| Помещения | `RoomBoundaryPipeline`: 03 Сегменты помещений → 04 Отсев линий → 05 Склейка в помещение → 06 Сдвиг в помещение → 07 Грани стен → 08 Жадная склейка → 09 Выбор победителя → 10 Дотягивание концов → [Id](../Docs/AutoDimension-Rooms.md#привязка-id) → 11 Дубли граней; в группе переставляются `04`–`06` и `07`–`10`. Правка конвейера — в той же правке таблица [жизненного цикла `DimLine`](../Docs/AutoDimension-Rooms.md#жизненный-цикл-dimline) |
| Счёт и плотность | `DimLineScore` — сумма семи коэффициентов (вес, зазор `ScoreGapMm` — среднее двух сторон до грани стены, площадь, центр помещения, плотность граней, близость пары, помещения пары); `DimensionReferenceCounter.Scored` пишет его в `DimLine.Score`, пик плотности граней — в `DimLine.ReferencesPerMetre` (в логе `refs/m=`): `DimensionReferenceDensity.PeakPerMetre`, отрезки на метр в самом плотном окне `ReferenceDensityWindowMm` (1000 мм), не среднее по длине; линия короче окна — все отрезки на окно. Коэффициент плотности — 1 до `ReferenceBestSpacingMm` (1500 мм), 0 при плотности в 10 раз выше (шаг 150 мм). Близость пары — 1 при 0 мм, 0 при 1500 мм; помещения пары — 1 общее, 0,5 разные, 0 если у любой линии нет помещения; оба только у склейки пары. Читают 08 Жадная склейка (`RoomLineMerger.Merge`: очередь по плотности, плотные — шаг граней в самом плотном окне ≤ `ReferenceCriticalSpacingMm`, 150 мм — не склеиваются; склейка такой плотности — последнее правило `TryJoin`, в логе `dense`) и 09 Выбор победителя ([счёт](../Docs/AutoDimension-Rooms.md#счёт-dimlinescore)) |
| Размеры | `DimensionPlacement` + `PlanLineDimensioner.TryCreateDimension`; общая грань — у одной цепочки: `ReferenceLedger` ([отбор](../Docs/AutoDimension-Rooms.md#отбор-общей-грани)) |
| Текст | `TextLayout/` (Classifier → Candidates → BatchLayout → Apply), `DimensionTextLayoutSession` |
| Политика | `ExistingLinearDimensionPolicy` (locked/Grid оставить) |
| Анализ (14) | `DimensionAnalysisCollector` (Revit) → `DimensionAnalysis` (чистая логика) → `DimensionAnalysisReport` → `MarkdownDocument` (`CommonUtils`). Только читает; новая метрика — тест в `DimensionAnalysisTests` |
| Настройки | `DimensionSettingsCatalog` → `DimensionAlgorithmSettings` (XML, `Apply` в начале прогона) → `Ui/DimensionSettingsWindow` |

- IFC finish — `Nice3point.Revit.Api.RevitAPIIFC`. Новый параметр — через `PlanDimensionCoordinator.Execute`.
- Новый порог — свойство `DimensionThresholds` + строка `DimensionSettingsCatalog.Items` (тест `CatalogCoversEveryThresholdPropertyOnce`). Производное от порога — вычисляемое свойство, не `static readonly`, иначе Settings не применится.
