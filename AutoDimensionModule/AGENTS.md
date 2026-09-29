# AutoDimensionModule

> Алгоритм — [`AutoDimension.md`](../Docs/AutoDimension.md) · [Perimeter](../Docs/AutoDimension-Perimeter.md) · [Rooms](../Docs/AutoDimension-Rooms.md) · [TextLayout](../Docs/AutoDimension-TextLayout.md). Геометрия — [`GeometryUtils`](../GeometryUtils/AGENTS.md).

Лента **AUTODIM** (pulldown, как EXPORT): **Run** — весь прогон (диалог H/V, размеры, снимки `01`…`10`, `15 DIM Text`); **Settings** — `DimensionSettingsWindow` ([настройки](../Docs/AutoDimension.md#настройки-алгоритма-settings)). Снимки `01`…`10` после прогона скрыты; размеры и эталон `15 DIM Text` видны; видимость — флажки Settings, снятие старых слоёв — [видимость](../Docs/AutoDimension.md#видимость-слоёв). Правка ленты, `DimStyleToggle` или `DimLineJournal.HideStage` эти правила сохраняет. Лог — `Logs/DIM/{RevitFileName} DIM.log` ([формат](../Docs/AutoDimension-Rooms.md#поля)).

| Зона | Точки входа |
|------|-------------|
| Оркестрация | `PlanDimensionCoordinator` (CutZ и диалог H/V на каждом прогоне; повтор из Settings — сохранённые типы без диалога) |
| Периметр | `PerimeterElementFinder` → `PerimeterFacadePack` → `PerimeterContour` → offset / outer face |
| Помещения | `RoomBoundaryPipeline`: 03 Отделка → 04 Отсев → 05 Склейка → 06 Сдвиг → 07 Дотяг → 08 Слияние → 09 Встречные → Id → 10 Вложенные (опорный, перед размерами); в группе переставляются `04`–`06` и `07`–`09`. Правка конвейера — в той же правке таблица [жизненного цикла `DimLine`](../Docs/AutoDimension-Rooms.md#жизненный-цикл-dimline) |
| Плотность references | `DimensionReferenceDensity.PerMetre` (формула) + `DimensionReferenceCounter.Count` (число граней линии); сейчас счёт 09 Встречные и порядок в `DimensionPlacement`, для других этапов — тот же метод |
| Размеры | `DimensionPlacement` + `PlanLineDimensioner.TryCreateDimension` |
| Текст | `TextLayout/` (Classifier → Candidates → BatchLayout → Apply), `DimensionTextLayoutSession` |
| Политика | `ExistingLinearDimensionPolicy` (locked/Grid оставить) |
| Настройки | `DimensionSettingsCatalog` → `DimensionAlgorithmSettings` (XML, `Apply` в начале прогона) → `Ui/DimensionSettingsWindow` |

- IFC finish — `Nice3point.Revit.Api.RevitAPIIFC`. Новый параметр — через `PlanDimensionCoordinator.Execute`.
- Новый порог — свойство `DimensionThresholds` + строка `DimensionSettingsCatalog.Items` (тест `CatalogCoversEveryThresholdPropertyOnce`). Производное от порога — вычисляемое свойство, не `static readonly`, иначе Settings не применится.
