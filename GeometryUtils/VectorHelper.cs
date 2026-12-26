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

    public const double ParallelAngle = Math.PI / 1800.0;

    public static bool IsParallel(XYZ vectorA, XYZ vectorB) =>
        SegmentMergePredicate.AreParallel(vectorA, vectorB, Math.Sin(ParallelAngle));

    public static bool IsPerpendicular(XYZ vectorA, XYZ vectorB) =>
        SegmentMergePredicate.ArePerpendicular(vectorA, vectorB, Math.Sin(ParallelAngle));

    public static XYZ MeanDirection(XYZ left, XYZ right)
    {
        XYZ aligned = right.DotProduct(left) < 0 ? right.Negate() : right;
        XYZ sum = left + aligned;
        return sum.IsZeroLength() ? left : sum.Normalize();
    }

    public static XYZ ShiftToward(XYZ direction, XYZ toward)
    {
        XYZ perpendicular = XYZ.BasisZ.CrossProduct(direction);
        return perpendicular.DotProduct(toward) < 0 ? perpendicular.Negate() : perpendicular;
    }

    public static XYZ CanonicalGridDirection(XYZ dir)
    {
        XYZ xy = PlanarMath.Flatten(dir).Normalize();
        if (xy.X < -SegmentMergePredicate.AlmostEqualTolerance
            || (Math.Abs(xy.X) < SegmentMergePredicate.AlmostEqualTolerance && xy.Y < 0))
        {
            xy = xy.Negate();
        }

        return xy;
    }

    public static XYZ CanonicalPlanAxis(XYZ dir) => dir.IsZeroLength() ? XYZ.BasisX : CanonicalGridDirection(dir);
}
