using AutoDimensionModule.Core;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryCullPolicy
{
    public static bool ShouldCullSharedDuplicate(double lengthMm) =>
        lengthMm <= DimensionThresholds.SharedBoundaryKeepLengthMm;

    public static bool ShouldCullByWeight(double lengthMm, double minLengthMm) =>
        lengthMm < minLengthMm;

    public static bool IsNestedOffsetGapAllowed(double gapMm) =>
        gapMm <= DimensionThresholds.NestedOppositeMaxGapMm;

    public static bool LosesByRoomsThenLengthThenArea(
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
