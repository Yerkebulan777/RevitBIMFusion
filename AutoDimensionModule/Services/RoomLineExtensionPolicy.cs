namespace AutoDimensionModule.Services;

internal static class RoomLineExtensionPolicy
{
    public static double ResolveWallReach(double? wallFaceDistance, double maxReach) =>
        wallFaceDistance is not null && wallFaceDistance.Value <= maxReach
            ? wallFaceDistance.Value
            : 0;
}
