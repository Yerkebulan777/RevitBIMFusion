namespace AutoDimensionModule.Services;

internal static class RoomLineExtensionPolicy
{
    public static double ResolveWallReach(double lineLength, double? wallFaceDistance) =>
        wallFaceDistance is not null && wallFaceDistance.Value <= lineLength / 2.0
            ? wallFaceDistance.Value
            : 0;
}
