using RevitUtils.Helpers;

namespace AutoDimensionModule.Models;

// Изопериметрическая площадь: S × (4πS / P²). Единицы как у площади (коэффициент безразмерен). P ≤ 0 → 0.
internal static class RoomIsoperimetricArea
{
    // Нет помещений у линии — квадрат 5 м²: P = 4√S, iso = πS/4, в фт² как Room.Area.
    public static readonly double MissingSquareFtSq = Math.PI / 4.0 * 5 / UnitManager.FootSqToMeterSq(1);

    public static double From(double area, double perimeter)
        => perimeter > 0 ? 4.0 * Math.PI * area * area / (perimeter * perimeter) : 0.0;
}
