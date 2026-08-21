using AutoDimensionModule.Core;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryCullPolicy
{
    public static bool ShouldCullSharedDuplicate(double lengthMm) =>
        lengthMm <= DimensionThresholds.SharedBoundaryKeepLengthMm;

    public static bool IsNestedOffsetGapAllowed(double gapMm) =>
        gapMm <= DimensionThresholds.NestedOppositeMaxGapMm;

    public static bool LosesByRoomsThenLength(int roomCount, double lengthMm, int otherRoomCount, double otherLengthMm) =>
        otherRoomCount != roomCount
            ? otherRoomCount > roomCount
            : otherLengthMm > lengthMm;
}
