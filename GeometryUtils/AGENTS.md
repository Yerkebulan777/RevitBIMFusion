# GeometryUtils — AI Agent Guide

> [`STYLEGUIDE.md`](../STYLEGUIDE.md)

Чистая 2D-геометрия для контуров и полигонов. **Без Revit API** (netstandard2.0).

## Structure

| File | Purpose |
|------|---------|
| `TopologyPoint.cs` | 2D-точка/вектор (Revit-free аналог `XYZ`) |
| `WallContourModels.cs` | Контурные модели: `WallContourSourceSegment`, `WallContourEdge` (+ `WallContourEdgeKind`: Wall / GapConnector), `WallContourStats`, `WallContourHangInfo` (+ `WallContourHangRejectKind`), `WallContourDroppedInfo`, `WallContourBuildResult` |
| `WallContourCurveBoxer.cs` | Дуга → описанные прямые: острый угол по касательным (поворот ≤ 90°), полупрямоугольник (апсида/эркер) либо хорда (выступ ≤ порога); до merge |
| `WallContourSegmentMerger.cs` | Слияние коллинеарных осей (Δperp + зазор проекций вдоль оси) |
| `WallContourRayCloser.cs` | Пайплайн: ориентация → отсев interior spur → сопряжение углов (все непараллельные пары, ближайшее пересечение к торцам, поворот [30°, 150°]) → hang↔hang bridge по торцам → рёбра (T-стыки и parallel-stub дуги отбрасываются) → переклассификация hang→spur |
| `WallContourTipStitcher.cs` | Fallback: facade-extend (чёрные прямые) + tip↔tip / пересечение в ±ray → кольцо |
| `PlanarMath.cs` | Общая 2D-математика: пересечение, расстояние до прямой, shoelace, полоса вдоль оси, near-endpoint, interior/near-interior on-segment, `RayHitDistance` (луч → ближайший отрезок), упорядочивание цепочки/`OrderContiguousComponents` по ближайшим торцам |
| `OutsideIntervalMerge.cs` | Дискретные наружные интервалы оси: cell-пробы flood → непрерывные [From, To] — режут ось стены на наружные участки (шаг 1) |
| `SegmentMergePredicate.cs` | Общие предикаты merge коллинеарных/почти параллельных: `AreParallel`, `WithinPerpGap`, `AlongConnected` — единое место для `WallContourSegmentMerger` и `ParallelLineMerger` (RevitUtils) |

## Dependents

- `AutoDimensionModule` — контур периметра (валидные стороны — чёрный, висящие оси — красная
  диагностика): `WallContourCurveBoxer` → `WallContourSegmentMerger` → `WallContourRayCloser` →
  `WallContourTipStitcher`; `OutsideIntervalMerge` — наружные участки осей (шаг 1);
  `PlanarMath.RayHitDistance` — удлинение room-линий до перпендикулярной стены (`RoomLineWallExtender`, 2c.6)
- `RevitUtils.Helpers.ParallelLineMerger` — общие предикаты слияния через `SegmentMergePredicate`
- `RevitUtils.Helpers.GeometryHelper` — `PlanarMath.SignedArea` для площади полигона

## Tests

`GeometryUtils.Tests` (соседний проект, `net8.0`, xUnit) — без Revit, бегает в CI.
Покрытие: `TopologyPoint`, `PlanarMath` (+ `RayHitDistanceTests`), `OutsideIntervalMerge`, `SegmentMergePredicate`, `WallContourCurveBoxer`, `WallContourSegmentMerger`, `WallContourRayCloser`, `WallContourTipStitcher`.
Запуск: `dotnet test GeometryUtils.Tests/GeometryUtils.Tests.csproj`. Боевые пороги контура
дублированы константами в `WallContourRayCloserTests` (мм, как в `DimensionThresholds`) —
при смене порога править оба места.

## Add algorithm

Чистая математика без Revit-зависимостей → сюда. Если нужен Revit-адаптер (например `XYZ` → `TopologyPoint`) — тонкая обёртка в `RevitUtils/Helpers`, делегирующая сюда.
