# AutoDimensionModule

> Алгоритм — [`AutoDimension.md`](../Docs/AutoDimension.md) · [Perimeter](../Docs/AutoDimension-Perimeter.md) · [Rooms](../Docs/AutoDimension-Rooms.md) · [TextLayout](../Docs/AutoDimension-TextLayout.md). Геометрия — [`GeometryUtils`](../GeometryUtils/AGENTS.md).

Лента **AUTODIM** (pulldown, как EXPORT): **Run** — весь прогон (диалог H/V, размеры, снимки `01`…`08`, `10`, `11`, `15 DIM Text`); **Settings** — `DimensionSettingsWindow` ([настройки](../Docs/AutoDimension.md#настройки-алгоритма-settings)). Снимки `01`…`11` после прогона скрыты; размеры и эталон `15 DIM Text` видны; видимость — флажки Settings, снятие старых слоёв — [видимость](../Docs/AutoDimension.md#видимость-слоёв). Правка ленты, `DimStyleToggle` или `DimLineJournal.HideStage` эти правила сохраняет. Лог — `Logs/DIM/{RevitFileName} DIM.log` ([формат](../Docs/AutoDimension-Rooms.md#поля)).

| Зона | Точки входа |
|------|-------------|
| Оркестрация | `PlanDimensionCoordinator` (CutZ и диалог H/V на каждом прогоне; повтор из Settings — сохранённые типы без диалога) |
| Периметр | `PerimeterElementFinder` → `PerimeterFacadePack` → `PerimeterContour` → offset / outer face |
| Помещения | `RoomBoundaryPipeline`: 03 Отделка → 04 Разрыв → 05 Склейка → 06 Сдвиг → 07 Слияние → 08 Отсев → 10 Дотяг → 11 Встречные → Id; в группе переставляются `04`–`05`, `06`–`08`, `10`–`11`. Правка конвейера — в той же правке таблица [жизненного цикла `DimLine`](../Docs/AutoDimension-Rooms.md#жизненный-цикл-dimline) |
| Размеры | `DimensionPlacement` + `PlanLineDimensioner.TryCreate` |
| Текст | `TextLayout/` (Classifier → Candidates → BatchLayout → Apply), `DimensionTextLayoutSession` |
| Политика | `ExistingLinearDimensionPolicy` (locked/Grid оставить) |
| Настройки | `DimensionSettingsCatalog` → `DimensionAlgorithmSettings` (XML, `Apply` в начале прогона) → `Ui/DimensionSettingsWindow` |

- IFC finish — `Nice3point.Revit.Api.RevitAPIIFC`. Новый параметр — через `PlanDimensionCoordinator.Execute`.
- Новый порог — свойство `DimensionThresholds` + строка `DimensionSettingsCatalog.Items` (тест `CatalogCoversEveryThresholdPropertyOnce`). Производное от порога — вычисляемое свойство, не `static readonly`, иначе Settings не применится.
