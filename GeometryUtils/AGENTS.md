# GeometryUtils — AI Agent Guide

> [`STYLEGUIDE.md`](../STYLEGUIDE.md)

Чистая 2D-геометрия для контуров и полигонов. **Без Revit API** (netstandard2.0).

## Structure

| File | Purpose |
|------|---------|
| `TopologyPoint.cs` | 2D-точка/вектор (Revit-free аналог `XYZ`) |
| `WallContourModels.cs` | Контурные модели: `WallContourSourceSegment`, `WallContourEdge` (+ `WallContourEdgeKind`: Wall / GapConnector), `WallContourStats`, `WallContourHangInfo` (+ `WallContourHangRejectKind`), `WallContourDroppedInfo`, `WallContourBuildResult` |
| `WallContourCurveBoxer.cs` | Дуга → описанные прямые: острый угол по касательным (поворот ≤ 90°), полупрямоугольник (апсида/эркер) либо хорда (выступ ≤ порога); до merge |
| `WallContourSegmentMerger.cs` | Слияние коллинеарных осей (Δperp + зазор проекций вдоль оси); направление/SourceId слоя — стена ≥ minGuideWidth |
| `WallContourThickGuide.cs` | Тонкая обшивка: направление оси к ближайшей стене ≥ minGuideWidth (sin параллели как у контура) |
| `WallContourRayCloser.cs` | Пайплайн: ориентация → отсев interior spur → сопряжение углов (все непараллельные пары, ближайшее пересечение к торцам, поворот [30°, 150°]) → hang↔hang bridge по торцам → рёбра (T-стыки и parallel-stub дуги отбрасываются) → переклассификация hang→spur |
| `WallContourTipStitcher.cs` | Fallback: facade-extend (чёрные прямые) + tip↔tip / пересечение в ±ray → кольцо |
| `PlanarMath.cs` | Общая 2D-математика: пересечение отрезков (`SegmentsProperlyIntersect` — строго внутренности; параллель/торец не пересечение), расстояние до прямой, shoelace, полоса вдоль оси, near-endpoint, interior/near-interior on-segment, упорядочивание цепочки/`OrderContiguousComponents` по ближайшим торцам |
| `LoopGapCloser.cs` | Разрывы ломаной петли: угол Г — всегда дотяг до пересечения; иначе > порога — вставка ребра, < порога — середина коллинеарных |
| `OutsideIntervalMerge.cs` | Дискретные наружные интервалы оси: cell-пробы flood → непрерывные [From, To]; пустой список = ось не выходит наружу (`HasLargeInteriorGap`) |
| `SegmentMergePredicate.cs` | Общие предикаты merge коллинеарных / почти параллельных: `AreParallel` (default `AlmostEqualTolerance` 1e-9), `ArePerpendicular`, `AreCoDirectional`, `WithinPerpGap`, `AlongConnected`, `WeightedPerpOffset`. Контур периметра передаёт sin(3°) явно. Модуль с Revit зовёт `VectorHelper` (`XYZ`); tes-linked AutoDimension конвертирует через `TopologyXyz.ToTopologyPoint` |

## Dependents

- `AutoDimensionModule` — контур периметра (валидные стороны — чёрный, висящие оси — красная
  диагностика): `WallContourCurveBoxer` → `WallContourSegmentMerger` → `WallContourRayCloser` →
  `WallContourTipStitcher`; `OutsideIntervalMerge` — наружные участки осей (шаг 1)
- `AutoDimensionModule` — merge room-линий: `RoomLineMerger` использует `SegmentMergePredicate`,
  конвертация `XYZ ↔ TopologyPoint` на границе — `AutoDimensionModule.Services.TopologyXyz` (`ToPlanar` / `ToTopologyPoint`). Plan-геометрия AutoDimension — нативный `XYZ`.
- `RevitUtils.Helpers.GeometryHelper` — `PlanarMath.SignedArea` для площади полигона

## Add algorithm

Чистая математика без Revit-зависимостей → сюда. Если нужен Revit-адаптер (например `XYZ` → `TopologyPoint`) — тонкая обёртка в `RevitUtils/Helpers`, делегирующая сюда.
