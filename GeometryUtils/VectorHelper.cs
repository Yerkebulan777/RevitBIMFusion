using Autodesk.Revit.DB;

namespace GeometryUtils;

public static class VectorHelper
{
    public static XYZ CalculateCentroid(IEnumerable<XYZ> points)
    {
        double sumX = 0, sumY = 0, sumZ = 0;
        int count = 0;

        foreach (XYZ p in points)
        {
            sumX += p.X;
            sumY += p.Y;
            sumZ += p.Z;
            count++;
        }

        return count > 0 ? new XYZ(sumX / count, sumY / count, sumZ / count) : XYZ.Zero;
    }

    // Application.AngleTolerance, 0.1°. Не настройка: ближе этого Revit считает углы одним.
    public const double ParallelAngle = Math.PI / 1800.0;

    // |sin| < sin(ParallelAngle). Встречные тоже параллельны. Направления нормализованы.
    public static bool IsParallel(XYZ vectorA, XYZ vectorB) =>
        Math.Abs(PlanarMath.CrossZ(vectorA, vectorB)) < Math.Sin(ParallelAngle);

    // |угол − 90°| < ParallelAngle. Направления нормализованы.
    public static bool IsPerpendicular(XYZ vectorA, XYZ vectorB) =>
        Math.Abs(vectorA.DotProduct(vectorB)) < Math.Sin(ParallelAngle);

    // Биссектриса. Встречное направление разворачивается к left, иначе сумма гасится.
    public static XYZ MeanDirection(XYZ left, XYZ right)
    {
        XYZ aligned = right.DotProduct(left) < 0 ? right.Negate() : right;
        XYZ sum = left + aligned;
        return sum.IsZeroLength() ? left : sum.Normalize();
    }

    // Нормаль сдвига в плоскости: Z × direction, знак в сторону toward.
    // toward = 0 оставляет формальный Z × direction. Комната передаёт нормаль в помещение, периметр — наружу здания.
    public static XYZ ShiftToward(XYZ direction, XYZ toward)
    {
        XYZ perpendicular = XYZ.BasisZ.CrossProduct(direction);
        return perpendicular.DotProduct(toward) < 0 ? perpendicular.Negate() : perpendicular;
    }

    /// <summary>Каноническая форма направления оси в XY: (x,y,0) с x≥0; при x≈0 — y≥0. Оси двунаправленные.</summary>
    public static XYZ CanonicalGridDirection(XYZ dir)
    {
        XYZ xy = new XYZ(dir.X, dir.Y, 0).Normalize();
        if (xy.X < -SegmentMergePredicate.AlmostEqualTolerance
            || (Math.Abs(xy.X) < SegmentMergePredicate.AlmostEqualTolerance && xy.Y < 0))
        {
            xy = xy.Negate();
        }

        return xy;
    }

    /// <summary>Ось плана для построения рамок и раскладки: канонический XY-вектор, при вырожденном входе — <see cref="XYZ.BasisX"/>.</summary>
    public static XYZ CanonicalPlanAxis(XYZ dir) => dir.IsZeroLength() ? XYZ.BasisX : CanonicalGridDirection(dir);
}
