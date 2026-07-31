# GeometryUtils — AI Agent Guide

> [`STYLEGUIDE.md`](../STYLEGUIDE.md)

Чистая 2D-топология и геометрия: планарный граф, поиск внешнего контура, построение контура по сторонам. **Без Revit API** (netstandard2.0) — тестируется без запуска Revit.

## Structure

| File | Purpose |
|------|---------|
| `TopologyPoint.cs` | 2D-точка/вектор (Revit-free аналог `XYZ`) |
| `PlanarMath.cs` | Общая математика на `TopologyPoint`: пересечение отрезков, расстояние до прямой, площадь по Shoelace — единственная реализация, переиспользуется внутри проекта и из `RevitUtils` |
| `PlanarGraph.cs` / `PlanarGraphBuilder.cs` | Планарный граф: noding пересечений и контактных продолжений отрезков |
| `TopologyFaceFinder.cs` (internal) | Gap bridges, prune degree-1/graph bridges, поиск граней, выбор внешней half-edge грани |
| `TopologyBuilder.cs` | Orchestration: граф → поиск внешнего контура |
| `PlanarContourBuilder.cs` | Строит и проверяет замкнутый контур по упорядоченным сторонам (merge, corners, self-intersection) |
| `TopologyBuildOptions.cs` / `TopologyBuildResult.cs` / `TopologyCycle.cs` / `TopologyInputSegment.cs` / `TopologyOrientedEdge.cs` / `TopologyOutsideProbe.cs` / `TopologySegment.cs` / `TopologyStats.cs` | Data-типы конвейера |
| `PlanarContourSide.cs` | Data-тип для `PlanarContourBuilder` |

## Dependents

- `AutoDimensionModule` — периметр (`TopologyBuilder`, `PlanarContourBuilder`)
- `RevitUtils.Helpers.GeometryHelper` — `PlanarMath.SignedArea` для площади полигона

## Add algorithm

Чистая математика без Revit-зависимостей → сюда. Если нужен Revit-адаптер (например `XYZ` → `TopologyPoint`) — тонкая обёртка в `RevitUtils/Helpers`, делегирующая сюда.
