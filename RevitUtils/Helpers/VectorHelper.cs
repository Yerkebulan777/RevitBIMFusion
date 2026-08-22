using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

public class VectorHelper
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

    // WHY: a×b ≈ 0 ⇔ параллельны, в том числе встречные; допуск IsAlmostEqualTo (1e-9). Ось элемента, не линия размера.
    public static bool IsParallel(XYZ vectorA, XYZ vectorB) =>
        vectorA.CrossProduct(vectorB).IsAlmostEqualTo(XYZ.Zero);

    /// <summary>Перпендикулярность с допуском IsAlmostEqualTo (1e-9) — для нормализованных векторов.</summary>
    public static bool IsPerpendicular(XYZ vectorA, XYZ vectorB) =>
        Math.Abs(vectorA.DotProduct(vectorB)) < 1e-9;

    /// <summary>Каноническая форма направления оси в XY: (x,y,0) с x≥0; при x≈0 — y≥0. Оси двунаправленные.</summary>
    public static XYZ CanonicalGridDirection(XYZ dir)
    {
        XYZ xy = new XYZ(dir.X, dir.Y, 0).Normalize();
        if (xy.X < -1e-9 || (Math.Abs(xy.X) < 1e-9 && xy.Y < 0))
        {
            xy = xy.Negate();
        }

        return xy;
    }
}
