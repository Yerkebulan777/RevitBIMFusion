using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;

namespace AutoDimensionModule.Services;

// По UV-коробке, не по центру: длинная поперечная стена пересекает линию у края.
internal static class DimensionFaceClip
{
    private const double Epsilon = 1e-9;

    internal readonly record struct ClipSpan(double AlongMin, double AlongMax, double PerpMin, double PerpMax);

    internal static ClipSpan Of(XYZ origin, XYZ direction, IEnumerable<XYZ> corners)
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

    internal static bool Hits(ClipSpan span, double clipLength)
        => Hits(span.AlongMin, span.AlongMax, span.PerpMin, span.PerpMax, clipLength);

    internal static double AlongForPick(ClipSpan span, double clipLength)
        => AlongForPick(span.AlongMin, span.AlongMax, clipLength);

    internal static bool Hits(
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

        return RoomHoleGridReach.WithinWallAxis(DistanceToClip(signedPerpMin, signedPerpMax));
    }

    internal static double DistanceToClip(double signedPerpMin, double signedPerpMax)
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

    internal static double AlongForPick(double alongMin, double alongMax, double clipLength)
    {
        double overlapMin = Math.Max(alongMin, 0);
        double overlapMax = Math.Min(alongMax, clipLength);
        return overlapMin <= overlapMax
            ? 0.5 * (overlapMin + overlapMax)
            : 0.5 * (alongMin + alongMax);
    }
}
