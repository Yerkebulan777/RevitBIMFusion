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

    // a×b ≈ 0 ⇔ параллельны, в том числе встречные; допуск IsAlmostEqualTo (1e-9). Ось элемента, не линия размера.
    public static bool IsParallel(XYZ vectorA, XYZ vectorB) =>
        vectorA.CrossProduct(vectorB).IsAlmostEqualTo(XYZ.Zero);

    // «В одну сторону»: векторы совпадают. CrossProduct считает параллельными и противоположные направления, поэтому здесь IsAlmostEqualTo.
    public static bool AreCoDirectional(XYZ vectorA, XYZ vectorB) => vectorA.IsAlmostEqualTo(vectorB);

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
