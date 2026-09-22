# AutoDimensionModule

> Алгоритм — [`AutoDimension.md`](../Docs/AutoDimension.md), [`AutoDimension-Perimeter.md`](../Docs/AutoDimension-Perimeter.md), [`AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md), [`AutoDimension-TextLayout.md`](../Docs/AutoDimension-TextLayout.md). Геометрия: [`GeometryUtils/AGENTS.md`](../GeometryUtils/AGENTS.md). Стиль: [`STYLEGUIDE.md`](../STYLEGUIDE.md).

Лента: **AUTODIM** — весь прогон (диалог H/V, размеры, снимки `01 DIM Contour`…`13 DIM Cull`). Снимки и размеры прогона сначала скрыты. Остальные кнопки только переключают видимость: нажатие показывает, следующее скрывает. Прошлые снимки снимаются. Лог `Logs/DIM/{RevitFileName} DIM.log`: у каждой линии создание, изменение и ElementId DetailLine. Debug: `11 DIM Proxy`.

| Зона | Точки входа |
|------|-------------|
| Оркестрация | `PlanDimensionCoordinator` (CutZ всегда; диалог H/V только Full) |
| Периметр | `PerimeterElementFinder` → `PerimeterFacadePack` → `PerimeterContour` → offset / outer face |
| Помещения | `RoomBoundaryPipeline`: finish → gap → room merge → offset → extend → cross merge → holes → filter 5.2–5.5 → Id. Манипуляции `DimLine` — таблица в [`AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md#жизненный-цикл-dimline); правка этого конвейера обновляет таблицу в той же правке |
| Размеры | `DimensionPlacement` + `PlanLineDimensioner.TryCreate` |
| Текст | `TextLayout/` (Classifier → Candidates → BatchLayout → Apply), `DimensionTextLayoutSession` |
| Политика | `ExistingLinearDimensionPolicy` (locked/Grid оставить) |

IFC finish: `Nice3point.Revit.Api.RevitAPIIFC`. Новый параметр — через `PlanDimensionCoordinator.Execute`.
