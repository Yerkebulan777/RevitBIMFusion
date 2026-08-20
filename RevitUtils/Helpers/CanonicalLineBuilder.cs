using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

/// <summary>
/// Сборка Revit Line из канонических координат оси (direction + перпендикуляр + along-проекции).
/// Единственное место формулы (direction × along) + (perpendicular × perpOffset) + (BasisZ × elevation)
/// и защиты от нулевой длины. Ранее дублировалась в ParallelLineMerger.CreateSegment,
/// RoomOffsetLineBuilder.BuildOffsetLine, PlanDimensionCoordinator.TryBuildDimensionLine.
/// </summary>
public static class CanonicalLineBuilder
{
    /// <summary>
    /// Строит Line по каноническим координатам плоскости XY.
    /// Точки: direction × along + perpendicular × perpOffset + BasisZ × elevation.
    /// Если start ≈ end (нулевая длина), возвращается вырожденный отрезок длиной в direction,
    /// чтобы пройти валидаторы Revit (ShortCurveTolerance и т.п.).
    /// direction — единичный вектор вдоль оси (XY); perpendicular — единичный вектор поперёк оси (XY),
    /// знак = сторона смещения; alongMin/alongMax — проекции начала/конца на direction;
    /// perpOffset — смещение по perpendicular (мм → футы у вызывающего); elevation — Z-отметка (план).
    /// </summary>
    public static Line Build(XYZ direction, XYZ perpendicular, double alongMin, double alongMax, double perpOffset, double elevation = 0)
    {
        XYZ basisZ = XYZ.BasisZ * elevation;
        XYZ start = (direction * alongMin) + (perpendicular * perpOffset) + basisZ;
        XYZ end = (direction * alongMax) + (perpendicular * perpOffset) + basisZ;

        return start.IsAlmostEqualTo(end) ? Line.CreateBound(start, start + direction) : Line.CreateBound(start, end);
    }
}
