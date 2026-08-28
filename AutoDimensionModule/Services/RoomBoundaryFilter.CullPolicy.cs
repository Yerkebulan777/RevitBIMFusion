using AutoDimensionModule.Core;

namespace AutoDimensionModule.Services;

internal static partial class RoomBoundaryFilter
{
    internal static bool ShouldCullSharedDuplicate(double lengthMm) =>
        lengthMm <= DimensionThresholds.SharedBoundaryKeepLengthMm;

    internal static bool ShouldCullByWeight(double lengthMm, double minLengthMm) =>
        lengthMm < minLengthMm;

    internal static bool IsNestedOffsetGapAllowed(double gapMm) =>
        gapMm <= DimensionThresholds.NestedOppositeMaxGapMm;

    internal static bool LosesByRoomsThenLengthThenArea(
        int roomCount,
        double lengthMm,
        double roomAreaSum,
        int otherRoomCount,
        double otherLengthMm,
        double otherRoomAreaSum) =>
        otherRoomCount != roomCount
            ? otherRoomCount > roomCount
            : otherLengthMm != lengthMm
                ? otherLengthMm > lengthMm
                : otherRoomAreaSum - roomAreaSum > 1e-9;
}
