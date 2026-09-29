using AutoDimensionModule.Core;

namespace AutoDimensionModule.Services;

// Грань попадает на размерную линию по UV-коробке, не по центру: длинная поперечная
// стена пересекает линию у края, а геометрический центр лежит далеко за FaceOffsetReachFactor × offset.
internal static class DimensionFaceClip
{
    private const double Epsilon = 1e-9;

    internal static bool Hits(
        double alongMin,
        double alongMax,
        double signedPerpMin,
        double signedPerpMax,
        double clipLength,
        double offset)
    {
        if (alongMax < -Epsilon || alongMin > clipLength + Epsilon)
        {
            return false;
        }

        return DimensionThresholds.FaceIsWithinOffsetReach(
            DistanceToClip(signedPerpMin, signedPerpMax),
            offset);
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
