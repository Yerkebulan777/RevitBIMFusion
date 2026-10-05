# GeometryUtils

> Контур периметра — [`AutoDimension-Perimeter.md`](../Docs/AutoDimension-Perimeter.md).

Планарная 2D-геометрия на `XYZ` (пакет Revit API, как у RevitUtils), без Document/View/Element. Точки хранят Z (Cut Plane), направления — XY (`Z = 0`). Тесты net8 линкуют исходники со stub `XYZ` в плоскости `Z = 0`.

Контур: `WallContourCurveBoxer` → `ThickGuide` → `SegmentMerger` → `RayCloser` (Spur / Corner / Edge) → `TipStitcher`. Остальное (`PlanarMath`, `VectorHelper`, `SegmentMergePredicate`, `LoopGapCloser`, `OutsideIntervalMerge`, `WallContourModels.cs`) — математика и модели.

Новое на `XYZ` без документа — сюда; адаптеры документа — `RevitUtils/Helpers`.
