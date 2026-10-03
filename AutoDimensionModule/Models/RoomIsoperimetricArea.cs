namespace AutoDimensionModule.Models;

// Изопериметрическая площадь: S × (4πS / P²). Единицы как у площади (коэффициент безразмерен). P ≤ 0 → 0.
internal static class RoomIsoperimetricArea
{
    public static double From(double area, double perimeter)
        => perimeter > 0 ? 4.0 * Math.PI * area * area / (perimeter * perimeter) : 0.0;
}
