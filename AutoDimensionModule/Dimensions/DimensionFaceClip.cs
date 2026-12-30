using Autodesk.Revit.DB;
using AutoDimensionModule.Walls;
using GeometryUtils;

namespace AutoDimensionModule.Dimensions;

internal static class DimensionFaceClip
{
    private const double Epsilon = 1e-9;

    internal readonly record struct ClipSpan(double AlongMin, double AlongMax, double PerpMin, double PerpMax);

    internal static ClipSpan ProjectFaceCorners(XYZ origin, XYZ direction, XYZ[] corners)
    {
        double alongMin = double.PositiveInfinity;
        double alongMax = double.NegativeInfinity;
        double perpMin = double.PositiveInfinity;
        double perpMax = double.NegativeInfinity;
        foreach (XYZ corner in corners)
        {
            XYZ offset = corner - origin;
            double along = offset.DotProduct(direction);
            double perp = PlanarMath.CrossZ(offset, direction);
            alongMin = Math.Min(alongMin, along);
            alongMax = Math.Max(alongMax, along);
            perpMin = Math.Min(perpMin, perp);
            perpMax = Math.Max(perpMax, perp);
        }

        return new ClipSpan(alongMin, alongMax, perpMin, perpMax);
    }

    internal static bool IntersectsClip(ClipSpan span, double clipLength)
        => IntersectsClip(span.AlongMin, span.AlongMax, span.PerpMin, span.PerpMax, clipLength);

    internal static double GetPickPosition(ClipSpan span, double clipLength)
        => GetPickPosition(span.AlongMin, span.AlongMax, clipLength);

    internal static bool IntersectsClip(
        double alongMin,
        double alongMax,
        double signedPerpMin,
        double signedPerpMax,
        double clipLength)
    {
        if (alongMax < -Epsilon || alongMin > clipLength + Epsilon)
        {
            return false;
        }

        return PlanWallAxes.IsWithinWallAxisLimit(CalculateDistanceToClip(signedPerpMin, signedPerpMax));
    }

    internal static double CalculateDistanceToClip(double signedPerpMin, double signedPerpMax)
    {
        if (signedPerpMax < 0)
        {
            return -signedPerpMax;
        }

        if (signedPerpMin > 0)
        {
            return signedPerpMin;
        }

        return 0;
    }

    internal static double GetPickPosition(double alongMin, double alongMax, double clipLength)
    {
        double overlapMin = Math.Max(alongMin, 0);
        double overlapMax = Math.Min(alongMax, clipLength);
        return overlapMin <= overlapMax
            ? 0.5 * (overlapMin + overlapMax)
            : 0.5 * (alongMin + alongMax);
    }
}
