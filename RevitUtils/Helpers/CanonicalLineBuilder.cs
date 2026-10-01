using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

/// <summary>
/// Сборка Revit Line из канонических координат оси (direction + нормаль сдвига + along-проекции).
/// Единственное место формулы (direction × along) + (shiftNormal × perpOffset) + (BasisZ × elevation)
/// и защиты от нулевой длины.
/// </summary>
public static class CanonicalLineBuilder
{
    /// <summary>
    /// Строит Line по каноническим координатам плоскости XY.
    /// Точки: direction × along + shiftNormal × perpOffset + BasisZ × elevation.
    /// Если start ≈ end (нулевая длина), возвращается вырожденный отрезок длиной в direction,
    /// чтобы пройти валидаторы Revit (ShortCurveTolerance и т.п.).
    /// direction — единичный вектор вдоль оси (XY); shiftNormal — нормаль сдвига DimLine,
    /// единичный вектор от грани к размерной линии (XY); alongMin/alongMax — проекции начала/конца на direction;
    /// perpOffset — координата вдоль shiftNormal (мм → футы у вызывающего); elevation — Z-отметка (план).
    /// </summary>
    public static Line Build(XYZ direction, XYZ shiftNormal, double alongMin, double alongMax, double perpOffset, double elevation = 0)
    {
        XYZ basisZ = XYZ.BasisZ * elevation;
        XYZ start = (direction * alongMin) + (shiftNormal * perpOffset) + basisZ;
        XYZ end = (direction * alongMax) + (shiftNormal * perpOffset) + basisZ;

        return start.IsAlmostEqualTo(end) ? Line.CreateBound(start, start + direction) : Line.CreateBound(start, end);
    }
}
