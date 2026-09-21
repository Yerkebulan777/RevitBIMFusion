# GeometryUtils

> Контур периметра: [`Docs/AutoDimension-Perimeter.md`](../Docs/AutoDimension-Perimeter.md). Стиль: [`STYLEGUIDE.md`](../STYLEGUIDE.md).

Планарная 2D-геометрия на `XYZ` (тот же Revit API-пакет, что у RevitUtils). Без Document/View/Element. Точки сохраняют Z (Cut Plane), направления XY (`Z = 0`). Тесты net8 линкуют исходники со stub `XYZ`; плоскость тестов — `Z = 0`.

| Слой | Файлы |
|------|------|
| Контур | `WallContourCurveBoxer` → `ThickGuide` → `SegmentMerger` → `RayCloser` (Spur / Corner / Edge) → `TipStitcher` |
| Математика | `PlanarMath`, `VectorHelper`, `SegmentMergePredicate`, `LoopGapCloser`, `OutsideIntervalMerge` |
| Модели | `WallContourModels.cs` |

Новое на `XYZ` без документа — сюда. Адаптеры документа — `RevitUtils/Helpers`.
