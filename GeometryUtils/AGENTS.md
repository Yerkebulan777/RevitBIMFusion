# GeometryUtils — AI Agent Guide

> [`STYLEGUIDE.md`](../STYLEGUIDE.md)

Планарная 2D-геометрия контуров и полигонов на `Autodesk.Revit.DB.XYZ`. Та же Revit API-библиотека, что и [`RevitUtils`](../RevitUtils/AGENTS.md): мульти-TFM 2019–2026, пакет `Nice3point.Revit.Api.RevitAPI`. На документ/вид/элемент не завязана — только `XYZ`: точки сохраняют Z операндов (в AutoDimension это Cut Plane), направления — XY (`Z = 0`). Тесты net8 линкуют исходники со stub `XYZ` (`Compile Include`), без ProjectReference на DLL; плоскость тестов — `Z = 0`.

## Structure

| File | Purpose |
|------|---------|
| `WallContourModels.cs` | Контурные модели: `WallContourSourceSegment`, `WallContourEdge` (+ `WallContourEdgeKind`: Wall / GapConnector), `WallContourStats`, `WallContourHangInfo` (+ `WallContourHangRejectKind`), `WallContourDroppedInfo`, `WallContourBuildResult` |
| `WallContourCurveBoxer.cs` | Дуга → описанные прямые: острый угол по касательным (поворот ≤ 90°), полупрямоугольник (апсида/эркер) либо хорда (выступ ≤ порога); до merge |
| `WallContourSegmentMerger.cs` | Слияние коллинеарных осей (Δperp + зазор проекций вдоль оси); направление/SourceId слоя — стена ≥ minGuideWidth |
| `WallContourThickGuide.cs` | Тонкая обшивка: направление оси к ближайшей стене ≥ minGuideWidth (sin параллели как у контура) |
| `WallContourRayCloser.cs` | Оркестратор `Close`: ориентация → SpurFilter → CornerConjugator → EdgeBuilder → SpurFilter (hang→spur) |
| `WallContourRayCloserTypes.cs` | Внутренние типы пайплайна: `OrientedSegment`, `CornerParams`, `EdgeBuildResult`, `InteriorTStub` |
| `WallContourSpurFilter.cs` | Cleanup шпор: `DropInteriorSpurs` до conjugacy + `ReclassifyInteriorHangSpurs` после рёбер; T-стык / L-сосед |
| `WallContourCornerConjugator.cs` | Сопряжение углов: все непараллельные пары (ближайшее пересечение к торцам, поворот [30°, 150°]) + hang↔hang bridge |
| `WallContourEdgeBuilder.cs` | Рёбра из параметров углов: T-стыки и parallel-stub дуги → Dropped; иначе сторона / hang |
| `WallContourTipStitcher.cs` | Fallback: facade-extend (чёрные прямые) + tip↔tip / пересечение в ±ray → кольцо |
| `PlanarMath.cs` | Общая 2D-математика: пересечение отрезков (`SegmentsProperlyIntersect` — строго внутренности; параллель/торец не пересечение), расстояние до прямой, shoelace, точка в полигоне (`IsPointInsidePolygon`, в т.ч. polygon-with-holes), полоса вдоль оси, near-endpoint, interior/near-interior on-segment; 2D-cross — `CrossZ` |
| `VectorHelper.cs` | Векторные предикаты на нативном `XYZ`: `IsParallel` (`CrossProduct.IsAlmostEqualTo`, в т.ч. встречные), `IsPerpendicular`, `AreCoDirectional` (`IsAlmostEqualTo`, без 180°), `CalculateCentroid`, `CanonicalGridDirection`. Room-конвейер и грани стен/колонн. Merge коллинеарных — `SegmentMergePredicate` |
| `LoopGapCloser.cs` | Разрывы ломаной петли: угол Г — всегда дотяг до пересечения; иначе > порога — вставка ребра, < порога — середина коллинеарных |
| `OutsideIntervalMerge.cs` | Дискретные наружные интервалы оси: cell-пробы flood → непрерывные [From, To]; пустой список = ось не выходит наружу (`HasLargeInteriorGap`) |
| `SegmentMergePredicate.cs` | Общие предикаты merge коллинеарных / почти параллельных: `AreParallel` (default `AlmostEqualTolerance`), `ArePerpendicular`, `AreCoDirectional`, `WithinPerpGap`, `AlongConnected`, `WeightedPerpOffset`. Контур периметра передаёт sin(3°) явно. Room-конвейер для осей элементов зовёт `VectorHelper`; tes-linked AutoDimension передаёт планарный `XYZ` |

## Dependents

- `AutoDimensionModule` — контур периметра (валидные стороны — чёрный, висящие оси — красная
  диагностика): `WallContourCurveBoxer` → `WallContourSegmentMerger` → `WallContourRayCloser` →
  `WallContourTipStitcher`; `OutsideIntervalMerge` — наружные участки осей (шаг 1)
- `AutoDimensionModule` — merge room-линий: `RoomLineMerger` использует `VectorHelper` (угол пары) и
  `SegmentMergePredicate` (`ProjectInto` / along-gap) на планарном `XYZ`;
  грани размера — `PlanLineDimensioner` + `VectorHelper.IsParallel`
- `RevitUtils.Helpers.GeometryHelper` — `PlanarMath.SignedArea` / `IsPointInsidePolygon`; inward-нормаль
  finish — Revit-адаптер (`Room`, `GetRoomAtPoint`), знак оси — `VectorHelper.CanonicalGridDirection`
- `RevitUtils.Helpers.WallFaceReferenceHelper` / `SolidHelper` — `VectorHelper`

## Add algorithm

Планарная математика на `XYZ` (без Document/View/Element) → сюда. Revit-адаптеры документа — в `RevitUtils/Helpers`.
