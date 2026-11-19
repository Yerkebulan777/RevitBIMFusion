namespace AutoDimensionModule.Models;

internal enum RoomSize
{
    Small,
    Medium,
    Large,
}

internal static class RoomIsoperimetricArea
{
    public static double Calculate(double area, double perimeter)
        => perimeter > 0 ? 4.0 * Math.PI * area * area / (perimeter * perimeter) : 0.0;

    internal static RoomSize Classify(double areaM2)
        => areaM2 < 5 ? RoomSize.Small : areaM2 < 10 ? RoomSize.Medium : RoomSize.Large;
}
