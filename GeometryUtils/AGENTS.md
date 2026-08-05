# GeometryUtils — AI Agent Guide

> [`STYLEGUIDE.md`](../STYLEGUIDE.md)

Чистая 2D-геометрия для контуров и полигонов. **Без Revit API** (netstandard2.0).

## Structure

| File | Purpose |
|------|---------|
| `TopologyPoint.cs` | 2D-точка/вектор (Revit-free аналог `XYZ`) |
| `WallContourModels.cs` | Контурные модели: `WallContourSourceSegment`, `WallContourEdge`, `WallContourStats`, `WallContourHangInfo` (+ neighbor id / reject kind), `WallContourBuildResult` |
| `WallContourSegmentMerger.cs` | Слияние коллинеарных осей (Δperp + зазор проекций вдоль оси) |
| `WallContourRayCloser.cs` | Пайплайн: ориентация → сопряжение углов (L/Y у торцов; T-стыки, interior-stub и parallel-stub дуги отбрасываются) → валидные рёбра |
| `WallContourArrangementCloser.cs` | Fallback: пересечения удлинённых осей → планарный граф → внешний цикл |
| `PlanarMath.cs` | Общая 2D-математика: пересечение, расстояние до прямой, shoelace, полоса вдоль оси, near-endpoint, interior/near-interior on-segment, упорядочивание цепочки отрезков по ближайшим торцам |

## Dependents

- `AutoDimensionModule` — красный контур по валидным стеновым сторонам (`WallContourRayCloser`)
- `RevitUtils.Helpers.GeometryHelper` — `PlanarMath.SignedArea` для площади полигона

## Tests

`GeometryUtils.Tests` (соседний проект, `net8.0`, xUnit) — без Revit, бегает в CI.
Покрытие: `TopologyPoint`, `PlanarMath`, `WallContourSegmentMerger`, `WallContourRayCloser`, `WallContourArrangementCloser`.
Запуск: `dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj`. Боевые пороги контура
дублированы константами в `WallContourRayCloserTests` (мм, как в `DimensionThresholds`) —
при смене порога править оба места.

## Add algorithm

Чистая математика без Revit-зависимостей → сюда. Если нужен Revit-адаптер (например `XYZ` → `TopologyPoint`) — тонкая обёртка в `RevitUtils/Helpers`, делегирующая сюда.
