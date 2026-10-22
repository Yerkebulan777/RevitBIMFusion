
namespace RevitUtils.Helpers;

public static class UnitManager
{
    private const double InchesPerFoot = 12.0;
    private const double MillimetersPerInch = 25.4;
    private const double MetersPerFoot = MillimetersPerFoot * 0.001;
    private const double MillimetersPerFoot = InchesPerFoot * MillimetersPerInch;
    private const double SquareMetersPerSquareFoot = MetersPerFoot * MetersPerFoot;


    public static double MmToFoot(double length) => length / MillimetersPerFoot;


    public static double FootSqToMeterSq(double areaSqFt) => areaSqFt * SquareMetersPerSquareFoot;


    public static double FootToMm(double length, int baseValue = 3) => Math.Round(length * MillimetersPerFoot, baseValue);

    public static double FootToWholeMm(double lengthFoot) =>
        Math.Round(lengthFoot * MillimetersPerFoot, MidpointRounding.AwayFromZero);

    public static bool WholeMmWithin(double aFoot, double bFoot, double limitMm) =>
        Math.Abs(FootToWholeMm(aFoot) - FootToWholeMm(bFoot)) <= limitMm;


}
