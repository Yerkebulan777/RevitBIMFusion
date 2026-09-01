using Autodesk.Revit.DB;
using GeometryUtils;

namespace AutoDimensionModule.Services;

internal enum LineDimensionWitnessKind
{
    Along,
    Crossing,
    Skew,
}

// Ось элемента относительно размерной линии: тот же AlmostEqualTolerance, что у сбора Id.
internal static class LineDimensionWitness
{
    internal static LineDimensionWitnessKind Classify(XYZ lineDirection, XYZ wallDirection)
    {
        if (lineDirection.IsZeroLength() || wallDirection.IsZeroLength())
        {
            return LineDimensionWitnessKind.Skew;
        }

        XYZ line = lineDirection.Normalize();
        XYZ wall = wallDirection.Normalize();
        double sin = Math.Abs(line.CrossProduct(wall).Z);
        double cos = Math.Abs(line.DotProduct(wall));
        if (sin < SegmentMergePredicate.AlmostEqualTolerance)
        {
            return LineDimensionWitnessKind.Along;
        }

        if (cos < SegmentMergePredicate.AlmostEqualTolerance)
        {
            return LineDimensionWitnessKind.Crossing;
        }

        return LineDimensionWitnessKind.Skew;
    }

    internal static bool IncludesHost(XYZ lineDirection, XYZ hostDirection)
    {
        if (lineDirection.IsZeroLength() || hostDirection.IsZeroLength())
        {
            return false;
        }

        XYZ line = lineDirection.Normalize();
        XYZ host = hostDirection.Normalize();
        const double orientationTolerance = 1e-9;
        double crossAbs = Math.Abs(line.CrossProduct(host).Z);
        double dotAbs = Math.Abs(line.DotProduct(host));
        return crossAbs < orientationTolerance || dotAbs < orientationTolerance;
    }
}
