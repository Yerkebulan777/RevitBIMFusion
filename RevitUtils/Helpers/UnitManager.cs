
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

    /// <summary>
    /// Футы → целые миллиметры (округление от нуля) — специальный метод округления мм для сравнений
    /// с порогами (толщина стен, длины room-линий): двойная точность в футах даёт 99.99… мм для размера,
    /// который Revit показывает целыми мм, и строгое сравнение без округления такое значение не пропускает.
    /// FootToMm (3 знака) — только для вывода в лог.
    /// </summary>
    public static double FootToWholeMm(double lengthFoot) =>
        Math.Round(lengthFoot * MillimetersPerFoot, MidpointRounding.AwayFromZero);

    // |a−b| по целым мм каждой координаты. Ровно порог берётся: разность футов чуть больше MmToFoot(порог)
    // иначе отсекает пару, чьи координаты в логе стоят ровно на границе.
    public static bool WholeMmWithin(double aFoot, double bFoot, double limitMm) =>
        Math.Abs(FootToWholeMm(aFoot) - FootToWholeMm(bFoot)) <= limitMm;


}
