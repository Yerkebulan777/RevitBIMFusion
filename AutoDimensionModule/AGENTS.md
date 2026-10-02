# AutoDimensionModule

> Алгоритм — [`AutoDimension.md`](../Docs/AutoDimension.md) · [Perimeter](../Docs/AutoDimension-Perimeter.md) · [Rooms](../Docs/AutoDimension-Rooms.md) · [TextLayout](../Docs/AutoDimension-TextLayout.md) · [Analysis](../Docs/AutoDimension-Analysis.md). Геометрия — [`GeometryUtils`](../GeometryUtils/AGENTS.md). Хелперы Revit, которые зовёт этот модуль, правятся вместе с ним ([frozen zone](../RevitUtils/AGENTS.md#frozen-zone)).

Лента **AUTODIM** (pulldown, как EXPORT): **Run** — весь прогон (размеры, снимки `01`…`12`, `15 DIM Text`); **Settings** — `DimensionSettingsWindow` ([настройки](../Docs/AutoDimension.md#настройки-алгоритма-settings)). Снимки `01`…`12` после прогона скрыты; размеры и эталон `15 DIM Text` видны; видимость — флажки Settings, снятие старых слоёв — [видимость](../Docs/AutoDimension.md#видимость-слоёв). Правка ленты, `DimStyleToggle` или `DimLineJournal.HideStage` эти правила сохраняет. Лог — `Logs/DIM/{RevitFileName} DIM.log` ([формат](../Docs/AutoDimension-Rooms.md#поля)).

| Зона | Точки входа |
|------|-------------|
| Оркестрация | `PlanDimensionCoordinator` (CutZ; типы H/V из `AutoDimension.xml`, столбик под этапами в Settings) |
| Периметр | `PerimeterElementFinder` → `PerimeterFacadePack` → `PerimeterContour` → offset / outer face |
| Помещения | `RoomBoundaryPipeline`: 03 Отделка → 04 Отсев линий → 05 Склейка линий → 06 Сдвиг по нормали → 07 Слияние попутных → 08 Попутные вложенные → 09 Встречные вложенные → 10 Продолжение вдоль → 11 Дотягивание концов → Id → 12 Дубли граней; в группе переставляются `04`–`06` и `07`–`11`. Правка конвейера — в той же правке таблица [жизненного цикла `DimLine`](../Docs/AutoDimension-Rooms.md#жизненный-цикл-dimline) |
| Плотность references | `DimensionReferenceDensity.PerMetre` (формула) + `DimensionReferenceCounter.Count` (число граней линии); сейчас счёт 09 Встречные вложенные и порядок в `DimensionPlacement`, для других этапов — тот же метод |
| Размеры | `DimensionPlacement` + `PlanLineDimensioner.TryCreateDimension`; общая грань — у одной цепочки: `ReferenceLedger` (правила дублей шага 16, торцы остаются, владелец — где тексту больше места) |
| Текст | `TextLayout/` (Classifier → Candidates → BatchLayout → Apply), `DimensionTextLayoutSession` |
| Политика | `ExistingLinearDimensionPolicy` (locked/Grid оставить) |
| Анализ (16) | `DimensionAnalysisCollector` (Revit) → `DimensionAnalysis` (чистая логика) → `DimensionAnalysisReport` → `MarkdownDocument` (`CommonUtils`). Только читает; новая метрика — тест в `DimensionAnalysisTests` |
| Настройки | `DimensionSettingsCatalog` → `DimensionAlgorithmSettings` (XML, `Apply` в начале прогона) → `Ui/DimensionSettingsWindow` |

- IFC finish — `Nice3point.Revit.Api.RevitAPIIFC`. Новый параметр — через `PlanDimensionCoordinator.Execute`.
- Новый порог — свойство `DimensionThresholds` + строка `DimensionSettingsCatalog.Items` (тест `CatalogCoversEveryThresholdPropertyOnce`). Производное от порога — вычисляемое свойство, не `static readonly`, иначе Settings не применится.
