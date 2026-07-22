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

    public static XYZ CalculateAverageDirection(IEnumerable<XYZ> directions)
    {
        XYZ[] directionsArray = directions as XYZ[] ?? directions.ToArray();
        double mxx = 0, mxy = 0, mxz = 0;
        double myy = 0, myz = 0, mzz = 0;

        foreach (XYZ vec in directionsArray)
        {
            if (!vec.IsZeroLength())
            {
                mxx += vec.X * vec.X;
                mxy += vec.X * vec.Y;
                mxz += vec.X * vec.Z;
                myy += vec.Y * vec.Y;
                myz += vec.Y * vec.Z;
                mzz += vec.Z * vec.Z;
            }
        }

        XYZ eigenvector = new XYZ(1, 1, 1).Normalize();

        for (int idx = 0; idx < directionsArray.Length; idx++)
        {
            double newX = (mxx * eigenvector.X) + (mxy * eigenvector.Y) + (mxz * eigenvector.Z);
            double newY = (mxy * eigenvector.X) + (myy * eigenvector.Y) + (myz * eigenvector.Z);
            double newZ = (mxz * eigenvector.X) + (myz * eigenvector.Y) + (mzz * eigenvector.Z);

            XYZ newEigenvector = new XYZ(newX, newY, newZ).Normalize();

            if (eigenvector.IsAlmostEqualTo(newEigenvector))
            {
                return newEigenvector;
            }

            eigenvector = newEigenvector;
        }

        return eigenvector;
    }

    public static bool IsPerpendicular(XYZ vectorA, XYZ vectorB, double tolerance) =>
        // Для перпендикулярных векторов скалярное произведение равно 0
        Math.Abs(vectorA.DotProduct(vectorB)) < tolerance;

    private const double ParallelToleranceRad = 5.0 * Math.PI / 180.0;

    // Векторы нормализованы у всех вызывающих, поэтому |a×b| = sin(угол между ними);
    // сравнение с sin(5°) заменяет прежний точный (IsZeroLength) допуск на угловой,
    // как сделано для кластеризации стен по направлению в WallCollinearClusterer.
    public static bool IsParallel(XYZ vectorA, XYZ vectorB) =>
        vectorA.CrossProduct(vectorB).GetLength() < Math.Sin(ParallelToleranceRad);

    /// <summary>Расстояние от точки до бесконечной прямой (направление должно быть нормализовано).</summary>
    public static double DistanceToLine(XYZ point, XYZ lineOrigin, XYZ lineDirection) =>
        (point - lineOrigin).CrossProduct(lineDirection).GetLength();

    /// <summary>Пересекаются ли два отрезка в плоскости XY (Z игнорируется; колинеарное наложение учитывается).</summary>
    public static bool SegmentsIntersect2D(XYZ a1, XYZ a2, XYZ b1, XYZ b2)
    {
        double d1 = Orient(b1, b2, a1);
        double d2 = Orient(b1, b2, a2);
        double d3 = Orient(a1, a2, b1);
        double d4 = Orient(a1, a2, b2);

        if (((d1 > Epsilon && d2 < -Epsilon) || (d1 < -Epsilon && d2 > Epsilon)) &&
            ((d3 > Epsilon && d4 < -Epsilon) || (d3 < -Epsilon && d4 > Epsilon)))
        {
            return true;
        }

        // Колинеарные случаи — проверяем наложение проекций на обе оси.
        if (Math.Abs(d1) <= Epsilon && OnBox(a1, a2, b1))
            return true;
        if (Math.Abs(d2) <= Epsilon && OnBox(a1, a2, b2))
            return true;
        if (Math.Abs(d3) <= Epsilon && OnBox(b1, b2, a1))
            return true;
        if (Math.Abs(d4) <= Epsilon && OnBox(b1, b2, a2))
            return true;

        return false;

        // WHY: 2D orientation test — знак векторного произведения в плоскости XY.
        static double Orient(XYZ p, XYZ q, XYZ r) =>
            (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);

        // WHY: точка r внутри габаритного прямоугольника отрезка pq — нужно при колинеарности.
        static bool OnBox(XYZ p, XYZ q, XYZ r) =>
            Math.Min(p.X, q.X) - Epsilon <= r.X && r.X <= Math.Max(p.X, q.X) + Epsilon &&
            Math.Min(p.Y, q.Y) - Epsilon <= r.Y && r.Y <= Math.Max(p.Y, q.Y) + Epsilon;
    }

    private const double Epsilon = 1e-9;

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
