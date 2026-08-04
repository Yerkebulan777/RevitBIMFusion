# GeometryUtils — AI Agent Guide

> [`STYLEGUIDE.md`](../STYLEGUIDE.md)

Чистая 2D-геометрия для контуров и полигонов. **Без Revit API** (netstandard2.0).

## Structure

| File | Purpose |
|------|---------|
| `TopologyPoint.cs` | 2D-точка/вектор (Revit-free аналог `XYZ`) |
| `WallContourModels.cs` | Контурные модели: `WallContourSourceSegment`, `WallContourEdge`, `WallContourStats`, `WallContourHangInfo`, `WallContourBuildResult` |
| `WallContourSegmentMerger.cs` | Слияние коллинеарных осевых участков (Δperp + касание проекций) |
| `WallContourRayCloser.cs` | Валидные стороны контура: продление осей до углов; висящие не включаются |
| `PlanarMath.cs` | Общая математика на `TopologyPoint`: пересечение отрезков/прямых, расстояние до прямой, площадь по Shoelace — единственная реализация, переиспользуется внутри проекта и из `RevitUtils` |

## Dependents

- `AutoDimensionModule` — красный контур по валидным стеновым сторонам (`WallContourRayCloser`)
- `RevitUtils.Helpers.GeometryHelper` — `PlanarMath.SignedArea` для площади полигона

## Add algorithm

Чистая математика без Revit-зависимостей → сюда. Если нужен Revit-адаптер (например `XYZ` → `TopologyPoint`) — тонкая обёртка в `RevitUtils/Helpers`, делегирующая сюда.
