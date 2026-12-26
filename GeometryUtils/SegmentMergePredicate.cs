using Autodesk.Revit.DB;

namespace GeometryUtils;

public static class SegmentMergePredicate
{
    public const double AlmostEqualTolerance = 1e-5;

    public static bool AreParallel(XYZ directionA, XYZ directionB, double parallelTolerance = AlmostEqualTolerance) =>
        Math.Abs(PlanarMath.CrossZ(directionA, directionB)) < parallelTolerance;

    public static bool ArePerpendicular(XYZ directionA, XYZ directionB, double tolerance = AlmostEqualTolerance) =>
        Math.Abs(directionA.DotProduct(directionB)) < tolerance;

    public static bool WithinPerpGap(double perpOffsetA, double perpOffsetB, double perpThreshold) => Math.Abs(perpOffsetA - perpOffsetB) <= perpThreshold;

    public static (double AlongMin, double AlongMax, double PerpOffset) ProjectInto(
        XYZ frameDirection,
        XYZ framePerpendicular,
        XYZ itemDirection,
        XYZ itemPerpendicular,
        double itemAlongMin,
        double itemAlongMax,
        double itemPerpOffset)
    {
        XYZ offset = itemPerpendicular * itemPerpOffset;
        XYZ start = (itemDirection * itemAlongMin) + offset;
        XYZ end = (itemDirection * itemAlongMax) + offset;

        double alongStart = start.DotProduct(frameDirection);
        double alongEnd = end.DotProduct(frameDirection);
        double perpOffset = (start + end).DotProduct(framePerpendicular) / 2.0;

        return alongStart <= alongEnd
            ? (alongStart, alongEnd, perpOffset)
            : (alongEnd, alongStart, perpOffset);
    }

    public static double WeightedPerpOffset(IEnumerable<(double PerpOffset, double Length)> members)
    {
        double weightedSum = 0;
        double totalWeight = 0;

        foreach ((double perpOffset, double length) in members)
        {
            double weight = Math.Max(length, 1e-9);
            weightedSum += perpOffset * weight;
            totalWeight += weight;
        }

        return weightedSum / totalWeight;
    }

    public static bool AlongConnected(double alongMinA, double alongMaxA, double alongMinB, double alongMaxB, double gapThreshold)
    {
        if (alongMaxA < alongMinB)
        {
            return alongMinB - alongMaxA <= gapThreshold;
        }

        return alongMaxB >= alongMinA || alongMinA - alongMaxB <= gapThreshold;
    }

}
