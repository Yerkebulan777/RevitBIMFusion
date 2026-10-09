# AutoDimensionModule

> Алгоритм — [`AutoDimension.md`](../Docs/AutoDimension.md) · [Perimeter](../Docs/AutoDimension-Perimeter.md) · [Rooms](../Docs/AutoDimension-Rooms.md) · [TextLayout](../Docs/AutoDimension-TextLayout.md) · [Analysis](../Docs/AutoDimension-Analysis.md). Геометрия — [`GeometryUtils`](../GeometryUtils/AGENTS.md). Хелперы Revit, которые зовёт модуль, правятся вместе с ним ([frozen zone](../RevitUtils/AGENTS.md#frozen-zone)).

Лента **AUTODIM** (pulldown, как EXPORT): **Run** — весь прогон (размеры; снимки `01`…`13` и `15 DIM Text` — только при «Режим отладки»; `03` без линий); **Settings** — `DimensionSettingsWindow` ([настройки](../Docs/AutoDimension.md#настройки-алгоритма-settings)). «Режим отладки» выключен по умолчанию: линии этапов и эталона не создаются. Видимость линий, размеров и категории «Помещения» (этап 03) — галочки этапов. После прогона с отладкой снимки `01`…`13` скрыты, размеры и эталон `15 DIM Text` видны; снятие старых слоёв — [видимость](../Docs/AutoDimension.md#видимость-слоёв). Скрытый этап — без DetailLine и без строк в логе; подробная раскладка текста — с этапом 14 (Warning/Error раскладки — всегда). Правка ленты, `DimStyleToggle`, `DimLineJournal.HideStage` это сохраняет. Лог — `Logs/DIM/{RevitFileName} DIM.log`.

| Зона | Точки входа |
|------|-------------|
| Оркестрация | `PlanDimensionCoordinator` (CutZ; типы H/V из `AutoDimensionAlgorithm.xml`, столбик под этапами в Settings) |
| Периметр | `PerimeterElementFinder` → `PerimeterFacadePack` → `PerimeterContour` → offset / outer face |
| Помещения | `RoomBoundaryPipeline`: 03 Границы помещений → 04 Отсев линий по весу → 05 Сдвиг в помещение → 06 Склейка в помещение → 07 Проход пар в помещении (`ApplySmallRoom`: пары, затем торцы, до 9 м², \|Δperp\| ≤ `SmallRoomCollinearPerpMm`) → 08 Грани стен → 09 Коллинеарная склейка → 10 Комбинированная склейка → 11 Дотягивание концов → 12 Выбор победителя → [Id](../Docs/AutoDimension-Rooms.md#привязка-id) → 13 Дубли граней. Переставляются `04`–`07` (каждое помещение отдельно: периметр и линии других комнат не входят) и `08`–`12`. Правка конвейера — в той же правке таблица [жизненного цикла `DimLine`](../Docs/AutoDimension-Rooms.md#жизненный-цикл-dimline) |
| Счёт и плотность | [`DimLineScore`](../Docs/AutoDimension-Rooms.md#счёт-dimlinescore) — счёт линии (`w g a c d o`). `DimensionReferenceCounter.Scored` записывает его в `DimLine.Score`, а проекции выбранных граней — в `ReferenceAlongFt`. `WithFresh` обновляет счёт после изменений на 07, 11 и 12. `DimPairScore` — добавка пары (`p r b s l t f`) только на 09/10; на линию не записывается. |
| Оценка склейки | `RoomLineMerger.MergeLong` (09): очередь по площади, затем по шагу плотности; длина и порог счёта не ограничивают склейку. `Merge` (10): счёт итоговой линии + счёт пары должен быть ≥ `MergeMinScore`. Плотные линии участвуют в обоих этапах. `PairTextPacking` один раз оценивает ряды (`t`), затем запас до границ (`f`) только в полосах текста со стороны сдвига (`+ShiftNormal`); для нескольких помещений берётся минимальный `f`. |
| Размеры | `DimensionPlacement` + `PlanLineDimensioner.TryCreateDimension`; общая грань — у одной цепочки: `ReferenceLedger` ([отбор](../Docs/AutoDimension-Rooms.md#отбор-общей-грани)) |
| Текст | `TextLayout/` (Classifier → Candidates → BatchLayout → Apply), `DimensionTextLayoutSession` |
| Политика | `ExistingLinearDimensionPolicy` (locked/Grid оставить) |
| Анализ (16) | `DimensionAnalysisCollector` (Revit) → `DimensionAnalysis` (чистая логика) → `DimensionAnalysisReport` → `MarkdownDocument` (`CommonUtils`). Только читает; новая метрика — тест в `DimensionAnalysisTests` |
| Настройки | `DimensionSettingsCatalog` → `DimensionAlgorithmSettings` (XML, `Apply` в начале прогона) → `Ui/DimensionSettingsWindow` |

- IFC finish — `Nice3point.Revit.Api.RevitAPIIFC`. Новый параметр — через `PlanDimensionCoordinator.Execute`.
- Новый порог — свойство `DimensionThresholds` + строка `DimensionSettingsCatalog.Items` (тест `CatalogCoversEveryThresholdPropertyOnce`). Производное от порога — вычисляемое свойство, не `static readonly`, иначе Settings не применится.
