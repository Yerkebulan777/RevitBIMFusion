# AutoDimensionModule

> Алгоритм — [`AutoDimension.md`](../Docs/AutoDimension.md), [`AutoDimension-Perimeter.md`](../Docs/AutoDimension-Perimeter.md), [`AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md), [`AutoDimension-TextLayout.md`](../Docs/AutoDimension-TextLayout.md). Геометрия: [`GeometryUtils/AGENTS.md`](../GeometryUtils/AGENTS.md). Стиль: [`STYLEGUIDE.md`](../STYLEGUIDE.md).

Лента: раскрывающаяся **AUTODIM** (иконка и вид как у EXPORT): **Run** — весь прогон (диалог H/V, размеры, снимки `01 DIM Contour`…`12 DIM Opposite` и `15 DIM Text`); **Settings** — `DimensionSettingsWindow` ([настройки](../Docs/AutoDimension.md#настройки-алгоритма-settings)). Снимки прогона сначала скрыты, размеры остаются на виде. Видимость слоёв, «Размеры» и «Помещения» — флажки Settings ([видимость](../Docs/AutoDimension.md#видимость-слоёв)). Правка ленты, `DimStyleToggle` или `DimLineJournal.HideStage` сохраняет этот абзац. Прошлые снимки снимаются, включая старые `11 DIM Holes`, `12 DIM Shared`, `13 DIM Cull`, `13 DIM Extra` и прежние `08 DIM Nested`…`12 DIM Extra`. Лог `Logs/DIM/{RevitFileName} DIM.log`: у каждой линии создание, изменение, поза оси (`H n=+Y along/perp`, оба знака оси схлопываются в `H`/`V`) и ElementId DetailLine. Старые `11 DIM Place/Proxy/Reject/Obstacle/Leader` снимаются.

| Зона | Точки входа |
|------|-------------|
| Оркестрация | `PlanDimensionCoordinator` (CutZ и диалог H/V на каждом прогоне; повтор из Settings — сохранённые типы без диалога) |
| Периметр | `PerimeterElementFinder` → `PerimeterFacadePack` → `PerimeterContour` → offset / outer face |
| Помещения | `RoomBoundaryPipeline`: finish → gap → room merge → offset → cross merge → drop short → nested 6.1 → extend → holes 6.2 → filter 6.3 / 6.4 → Id (порядок по умолчанию; `04`…`13` выключаются и переставляются в группе — `DimensionAlgorithmSettings`). Победителя пары в 6.2 / 6.3 / 6.4 выбирает `DimLineScore`. Манипуляции `DimLine` — таблица в [`AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md#жизненный-цикл-dimline); правка этого конвейера обновляет таблицу в той же правке |
| Размеры | `DimensionPlacement` + `PlanLineDimensioner.TryCreate` |
| Текст | `TextLayout/` (Classifier → Candidates → BatchLayout → Apply), `DimensionTextLayoutSession` |
| Политика | `ExistingLinearDimensionPolicy` (locked/Grid оставить) |
| Настройки | `DimensionSettingsCatalog` (параметры по шагам) → `DimensionAlgorithmSettings` (XML, `Apply` в начале прогона) → `Ui/DimensionSettingsWindow` |

IFC finish: `Nice3point.Revit.Api.RevitAPIIFC`. Новый параметр — через `PlanDimensionCoordinator.Execute`. Новый порог — свойство `DimensionThresholds` + строка `DimensionSettingsCatalog.Items` (тест `CatalogCoversEveryThresholdPropertyOnce`). Производное от порога — вычисляемое свойство, не `static readonly`: иначе значение из Settings не применится.
