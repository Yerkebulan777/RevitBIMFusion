# AutoDimensionModule

> Алгоритм — [`AutoDimension.md`](../Docs/AutoDimension.md), [`AutoDimension-Perimeter.md`](../Docs/AutoDimension-Perimeter.md), [`AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md), [`AutoDimension-TextLayout.md`](../Docs/AutoDimension-TextLayout.md). Геометрия: [`GeometryUtils/AGENTS.md`](../GeometryUtils/AGENTS.md). Стиль: [`STYLEGUIDE.md`](../STYLEGUIDE.md).

Лента: **AUTODIM** — весь прогон (диалог H/V, размеры, снимки `01 DIM Contour`…`13 DIM Cull` и `15 DIM Text`). Снимки прогона сначала скрыты, размеры остаются на виде. Кнопки слоёв только переключают видимость: нажатие показывает, следующее скрывает. **14 Dims** так же переключает категорию «Размеры» на виде; AUTODIM включает её до создания размеров, контур **15 Text** рисуется после них. Прошлые снимки снимаются. Лог `Logs/DIM/{RevitFileName} DIM.log`: у каждой линии создание, изменение, поза оси (`H n=+Y along/perp`, оба знака оси схлопываются в `H`/`V`) и ElementId DetailLine. Старые `11 DIM Place/Proxy/Reject/Obstacle/Leader` снимаются.

| Зона | Точки входа |
|------|-------------|
| Оркестрация | `PlanDimensionCoordinator` (CutZ и диалог H/V на каждом прогоне) |
| Периметр | `PerimeterElementFinder` → `PerimeterFacadePack` → `PerimeterContour` → offset / outer face |
| Помещения | `RoomBoundaryPipeline`: finish → gap → room merge → offset → extend → cross merge → nested 5.3 → holes 5.1 → filter 5.2 / 5.4 / 5.5 → Id. Победителя пары в 5.1 / 5.2 / 5.4 выбирает `DimLineScore`. Манипуляции `DimLine` — таблица в [`AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md#жизненный-цикл-dimline); правка этого конвейера обновляет таблицу в той же правке |
| Размеры | `DimensionPlacement` + `PlanLineDimensioner.TryCreate` |
| Текст | `TextLayout/` (Classifier → Candidates → BatchLayout → Apply), `DimensionTextLayoutSession` |
| Политика | `ExistingLinearDimensionPolicy` (locked/Grid оставить) |

IFC finish: `Nice3point.Revit.Api.RevitAPIIFC`. Новый параметр — через `PlanDimensionCoordinator.Execute`.
