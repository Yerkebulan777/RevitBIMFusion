# AutoDimensionModule

> Алгоритм — [`AutoDimension.md`](../Docs/AutoDimension.md), [`AutoDimension-Perimeter.md`](../Docs/AutoDimension-Perimeter.md), [`AutoDimension-Rooms.md`](../Docs/AutoDimension-Rooms.md), [`AutoDimension-TextLayout.md`](../Docs/AutoDimension-TextLayout.md). Геометрия: [`GeometryUtils/AGENTS.md`](../GeometryUtils/AGENTS.md). Стиль: [`STYLEGUIDE.md`](../STYLEGUIDE.md).

Лента **AutoDIM 1–5** (`AutoDimensionStop`); не Worker. 1–4 — `DetailLine` `11 DIM Stage`; 5 — размеры + диалог H/V (Debug: `11 DIM Proxy`). Прошлые `11 DIM *` снимаются. Лог: `Logs/DIM/{RevitFileName} DIM.log`.

| Зона | Точки входа |
|------|-------------|
| Оркестрация | `PlanDimensionCoordinator` (CutZ всегда; диалог H/V только Full) |
| Периметр | `PerimeterElementFinder` → `PerimeterFacadePack` → `PerimeterContour` → offset / outer face |
| Помещения | `RoomBoundaryPipeline`: finish → offset → merge → hole / filter / Id |
| Размеры | `DimensionPlacement` + `PlanLineDimensioner.TryCreate` |
| Текст | `TextLayout/` (Classifier → Candidates → BatchLayout → Apply), `DimensionTextLayoutSession` |
| Политика | `ExistingLinearDimensionPolicy` (locked/Grid оставить) |

IFC finish: `Nice3point.Revit.Api.RevitAPIIFC`. Новый параметр — через `PlanDimensionCoordinator.Execute`.
