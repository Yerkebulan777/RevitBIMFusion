# GeometryUtils — AI Agent Guide

> [`STYLEGUIDE.md`](../STYLEGUIDE.md)

Чистая 2D-геометрия для контуров и полигонов. **Без Revit API** (netstandard2.0).

## Structure

| File | Purpose |
|------|---------|
| `TopologyPoint.cs` | 2D-точка/вектор (Revit-free аналог `XYZ`) |
| `WallContourModels.cs` / `WallContourBuilder.cs` | Контур по готовым наружным участкам стен: natural → gap 1500 мм → nearest fallback |
| `PlanarMath.cs` | Общая математика на `TopologyPoint`: пересечение отрезков, расстояние до прямой, площадь по Shoelace — единственная реализация, переиспользуется внутри проекта и из `RevitUtils` |

## Dependents

- `AutoDimensionModule` — один замкнутый контур только по найденным стенам (`WallContourBuilder`)
- `RevitUtils.Helpers.GeometryHelper` — `PlanarMath.SignedArea` для площади полигона

## Add algorithm

Чистая математика без Revit-зависимостей → сюда. Если нужен Revit-адаптер (например `XYZ` → `TopologyPoint`) — тонкая обёртка в `RevitUtils/Helpers`, делегирующая сюда.
