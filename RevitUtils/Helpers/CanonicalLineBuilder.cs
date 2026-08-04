using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

/// <summary>
/// Сборка Revit <see cref="Line"/> из канонических координат оси (direction + перпендикуляр + along-проекции).
/// Единственное место формулы <c>(direction × along) + (perpendicular × perpOffset) + (BasisZ × elevation)</c>
/// и защиты от нулевой длины. Ранее дублировалась в <c>ParallelLineMerger.BuildSegment</c>,
/// <c>RoomOffsetLineBuilder.BuildOffsetLine</c>, <c>RoomDimensionService.TryBuildDimensionLine</c>.
/// </summary>
public static class CanonicalLineBuilder
{
    /// <summary>
    /// Строит <see cref="Line"/> по каноническим координатам плоскости XY.
    /// Точки: <c>direction × along + perpendicular × perpOffset + BasisZ × elevation</c>.
    /// Если start ≈ end (нулевая длина), возвращается вырожденный отрезок длиной в direction,
    /// чтобы пройти валидаторы Revit (ShortCurveTolerance и т.п.).
    /// </summary>
    /// <param name="direction">Единичный вектор вдоль оси (XY).</param>
    /// <param name="perpendicular">Единичный вектор поперёк оси (XY), знак = сторона смещения.</param>
    /// <param name="alongMin">Проекция начала на direction.</param>
    /// <param name="alongMax">Проекция конца на direction.</param>
    /// <param name="perpOffset">Смещение по perpendicular (мм → футы у вызывающего).</param>
    /// <param name="elevation">Z-отметка (план); по умолчанию 0.</param>
    public static Line Build(XYZ direction, XYZ perpendicular, double alongMin, double alongMax, double perpOffset, double elevation = 0)
    {
        XYZ basisZ = XYZ.BasisZ * elevation;
        XYZ start = (direction * alongMin) + (perpendicular * perpOffset) + basisZ;
        XYZ end = (direction * alongMax) + (perpendicular * perpOffset) + basisZ;

        return start.IsAlmostEqualTo(end) ? Line.CreateBound(start, start + direction) : Line.CreateBound(start, end);
    }
}
