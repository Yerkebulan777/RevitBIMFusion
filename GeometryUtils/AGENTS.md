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
| `PlanarMath.cs` | Общая 2D-математика: пересечение, расстояние до прямой, shoelace, полоса вдоль оси, near-endpoint, interior/near-interior on-segment, упорядочивание цепочки/`OrderContiguousComponents` по ближайшим торцам |
| `OutsideIntervalMerge.cs` | Дискретные наружные интервалы оси: cell-пробы flood → непрерывные [From, To] — режут ось стены на наружные участки (шаг 1) |
| `IParallelLineSegment.cs` | Контракт отрезка в канонической системе (Direction × Perpendicular) для `ParallelLineMerger` |
| `ParallelLineMerger.cs` | Объединение коллинеарных/почти параллельных отрезков в плоскости XY (union-find, пороги в единицах координат; фабрика `TLine`) |
| `SegmentMergePredicate.cs` | Общие предикаты merge коллинеарных/почти параллельных: `AreParallel`, `WithinPerpGap`, `AlongConnected`, `WeightedPerpOffset` (`Σ perp·len / Σ len` — итоговый perp-offset слитой группы) — единое место для `WallContourSegmentMerger` и `ParallelLineMerger` |

## Dependents

- `AutoDimensionModule` — контур периметра (валидные стороны — чёрный, висящие оси — красная
  диагностика): `WallContourCurveBoxer` → `WallContourSegmentMerger` → `WallContourRayCloser` →
  `WallContourTipStitcher`; `OutsideIntervalMerge` — наружные участки осей (шаг 1)
- `AutoDimensionModule` — merge room-линий (`RoomLine` : `IParallelLineSegment<RoomPayload>`): напрямую
  вызывает `GeometryUtils.ParallelLineMerger.CreateSegment`/`Merge` с `RoomLine.Create`
  (`RoomOffsetLineBuilder`, `RoomLineMerger`), минуя `RevitUtils`; конвертация `XYZ ↔ TopologyPoint` —
  `AutoDimensionModule.Services.TopologyXyz`
- `RevitUtils.Helpers.ParallelLineMerger` / `RevitUtils.Models.MergedLine<T>` — `[Obsolete]` shim на
  `XYZ`/`Line`, форвардит сюда через внутренний `IParallelLineSegment` (конвертация `XYZ↔TopologyPoint`
  и мм→фут внутри шима); код, зависящий только от Revit-типов и не мигрировавший на `TopologyPoint`,
  продолжает работать через него
- `RevitUtils.Helpers.GeometryHelper` — `PlanarMath.SignedArea` для площади полигона

## Add algorithm

Чистая математика без Revit-зависимостей → сюда. Если нужен Revit-адаптер (например `XYZ` → `TopologyPoint`) — тонкая обёртка в `RevitUtils/Helpers`, делегирующая сюда.
