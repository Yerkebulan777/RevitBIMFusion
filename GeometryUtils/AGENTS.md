# GeometryUtils — AI Agent Guide

> [`STYLEGUIDE.md`](../STYLEGUIDE.md)

Планарная 2D-геометрия контуров и полигонов на `Autodesk.Revit.DB.XYZ` (Z = 0). Та же Revit API-библиотека, что и [`RevitUtils`](../RevitUtils/AGENTS.md): мульти-TFM 2019–2026, пакет `Nice3point.Revit.Api.RevitAPI`. На документ/вид/элемент не завязана — только `XYZ`. Тесты net8 линкуют исходники со stub `XYZ` (`Compile Include`), без ProjectReference на DLL.

## Structure

| File | Purpose |
|------|---------|
| `WallContourModels.cs` | Контурные модели: `WallContourSourceSegment`, `WallContourEdge` (+ `WallContourEdgeKind`: Wall / GapConnector), `WallContourStats`, `WallContourHangInfo` (+ `WallContourHangRejectKind`), `WallContourDroppedInfo`, `WallContourBuildResult` |
| `WallContourCurveBoxer.cs` | Дуга → описанные прямые: острый угол по касательным (поворот ≤ 90°), полупрямоугольник (апсида/эркер) либо хорда (выступ ≤ порога); до merge |
| `WallContourSegmentMerger.cs` | Слияние коллинеарных осей (Δperp + зазор проекций вдоль оси); направление/SourceId слоя — стена ≥ minGuideWidth |
| `WallContourThickGuide.cs` | Тонкая обшивка: направление оси к ближайшей стене ≥ minGuideWidth (sin параллели как у контура) |
| `WallContourRayCloser.cs` | Пайплайн: ориентация → отсев interior spur → сопряжение углов (все непараллельные пары, ближайшее пересечение к торцам, поворот [30°, 150°]) → hang↔hang bridge по торцам → рёбра (T-стыки и parallel-stub дуги отбрасываются) → переклассификация hang→spur |
| `WallContourTipStitcher.cs` | Fallback: facade-extend (чёрные прямые) + tip↔tip / пересечение в ±ray → кольцо |
| `PlanarMath.cs` | Общая 2D-математика: пересечение отрезков (`SegmentsProperlyIntersect` — строго внутренности; параллель/торец не пересечение), расстояние до прямой, shoelace, полоса вдоль оси, near-endpoint, interior/near-interior on-segment; 2D-cross — `CrossZ` |
| `LoopGapCloser.cs` | Разрывы ломаной петли: угол Г — всегда дотяг до пересечения; иначе > порога — вставка ребра, < порога — середина коллинеарных |
| `OutsideIntervalMerge.cs` | Дискретные наружные интервалы оси: cell-пробы flood → непрерывные [From, To]; пустой список = ось не выходит наружу (`HasLargeInteriorGap`) |
| `SegmentMergePredicate.cs` | Общие предикаты merge коллинеарных / почти параллельных: `AreParallel` (default `AlmostEqualTolerance` 1e-9), `ArePerpendicular`, `AreCoDirectional`, `WithinPerpGap`, `AlongConnected`, `WeightedPerpOffset`. Контур периметра передаёт sin(3°) явно. Revit-модуль для осей элементов зовёт `VectorHelper` (`XYZ`); tes-linked AutoDimension передаёт планарный `XYZ` (`TopologyXyz.ToPlanar`) |

## Dependents

- `AutoDimensionModule` — контур периметра (валидные стороны — чёрный, висящие оси — красная
  диагностика): `WallContourCurveBoxer` → `WallContourSegmentMerger` → `WallContourRayCloser` →
  `WallContourTipStitcher`; `OutsideIntervalMerge` — наружные участки осей (шаг 1)
- `AutoDimensionModule` — merge room-линий: `RoomLineMerger` использует `SegmentMergePredicate` на
  планарном `XYZ` (`TopologyXyz.ToPlanar`). Plan-геометрия AutoDimension — нативный `XYZ`.
- `RevitUtils.Helpers.GeometryHelper` — `PlanarMath.SignedArea` для площади полигона

## Add algorithm

Планарная математика на `XYZ` (без Document/View/Element) → сюда. Revit-адаптеры документа — в `RevitUtils/Helpers`.
