namespace AutoDimensionModule.Models;

internal static class RoomIsoperimetricArea
{
    public static double Calculate(double area, double perimeter)
        => perimeter > 0 ? 4.0 * Math.PI * area * area / (perimeter * perimeter) : 0.0;
}
