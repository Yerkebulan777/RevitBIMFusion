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

- `AutoDimensionModule` (`TopologyBuilder`, `PlanarContourBuilder`) — периметр здания
- `RevitUtils.Helpers.GeometryHelper` (`ComputePolygonSignedArea`, `CalculatePolygonArea`) — делегируют в `PlanarMath.SignedArea` вместо собственной shoelace-реализации

## Known duplication (not yet consolidated)

`RevitUtils.Helpers.VectorHelper.SegmentsIntersect2D` (на `XYZ`) использует **другой алгоритм** (orientation/CCW + bounding-box), не параметрический cross-product-тест из `PlanarMath.SegmentsIntersect`. `RevitUtils.Helpers.GeometryHelper.IsPointInsidePolygon` (ray casting) не имеет аналога здесь. Оба — кандидаты на consolidation, но `RevitUtils` — стабилизационный слой без покрытия геометрическими тестами; замена алгоритма без regression-тестов рискованна, сделано намеренно отдельной задачей.

## Add algorithm

Чистая математика без Revit-зависимостей → сюда. Если нужен Revit-адаптер (например `XYZ` → `TopologyPoint`) — тонкая обёртка в `RevitUtils/Helpers`, делегирующая сюда.
