using GeometryUtils;

namespace AutoDimensionModule.Services;

/// <summary>Порядок кандидатов merge: бакеты направления и LengthKey.</summary>
internal static class RoomLineMergeOrdering
{
    internal const double BucketDegrees = 3.0;

    internal static int BucketCount { get; } = (int)Math.Round(180.0 / BucketDegrees);

    internal static int DirectionBucketIndex(TopologyPoint direction)
    {
        double degrees = Math.Atan2(direction.Y, direction.X) * (180.0 / Math.PI);
        while (degrees < 0)
        {
            degrees += 180.0;
        }

        while (degrees >= 180.0)
        {
            degrees -= 180.0;
        }

        int index = (int)Math.Floor(degrees / BucketDegrees);
        if (index >= BucketCount)
        {
            index = 0;
        }

        return index;
    }

    internal static (int Prev, int Self, int Next) NeighborBuckets(int bucket)
    {
        int n = BucketCount;
        int self = ((bucket % n) + n) % n;
        return ((self - 1 + n) % n, self, (self + 1) % n);
    }

    internal static double LengthKey(double minLength, bool preferShort) =>
        preferShort ? minLength : -minLength;
}
