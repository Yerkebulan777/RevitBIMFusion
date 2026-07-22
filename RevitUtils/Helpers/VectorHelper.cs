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
    // как уже сделано для кластеризации осей в GridDirectionClusterer.
    public static bool IsParallel(XYZ vectorA, XYZ vectorB) =>
        vectorA.CrossProduct(vectorB).GetLength() < Math.Sin(ParallelToleranceRad);

    /// <summary>Расстояние от точки до бесконечной прямой (направление должно быть нормализовано).</summary>
    public static double DistanceToLine(XYZ point, XYZ lineOrigin, XYZ lineDirection) =>
        (point - lineOrigin).CrossProduct(lineDirection).GetLength();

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
