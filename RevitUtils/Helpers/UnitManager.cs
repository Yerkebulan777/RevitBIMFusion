using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

public static class UnitManager
{
    private const double InchesPerFoot = 12.0;
    private const double MillimetersPerInch = 25.4;
    private const double MetersPerFoot = MillimetersPerFoot * 0.001;
    private const double MillimetersPerFoot = InchesPerFoot * MillimetersPerInch;
    private const double SquareMetersPerSquareFoot = MetersPerFoot * MetersPerFoot;
    private const double CubicMetersPerCubicFoot = MetersPerFoot * SquareMetersPerSquareFoot;


    public static double MmToFoot(double length) => length / MillimetersPerFoot;

    public static double CubicFootToCubicMeter(double volume) => volume * CubicMetersPerCubicFoot;

    public static double CubicMeterToCubicFoot(double volume) => volume / CubicMetersPerCubicFoot;

    public static double FootSqToMeterSq(double areaSqFt) => areaSqFt * SquareMetersPerSquareFoot;

    public static double MeterSqToFootSq(double areaSqM) => areaSqM / SquareMetersPerSquareFoot;

    public static double FootToMt(double length, int baseValue = 3) => Math.Round(length * MetersPerFoot, baseValue);

    public static double FootToMm(double length, int baseValue = 3) => Math.Round(length * MillimetersPerFoot, baseValue);

    /// <summary>
    /// Футы → целые миллиметры (округление от нуля) — специальный метод округления мм для сравнений
    /// с порогами (толщина стен, длины room-линий): двойная точность в футах даёт 99.99… мм для размера,
    /// который Revit показывает целыми мм, и строгое сравнение без округления такое значение не пропускает.
    /// FootToMm (3 знака) — только для вывода в лог.
    /// </summary>
    public static double FootToWholeMm(double lengthFoot) =>
        Math.Round(lengthFoot * MillimetersPerFoot, MidpointRounding.AwayFromZero);


    public static string GetDisplayUnitType(Parameter parameter)
    {
#if REVIT2019
        if (parameter.Definition is InternalDefinition definition)
        {
            return definition.BuiltInParameter != BuiltInParameter.INVALID
                ? LabelUtils.GetLabelFor(definition.BuiltInParameter)
                : definition.Name;
        }

        // WHY: Definition может быть не InternalDefinition — возвращаем имя как fallback.
        return parameter.Definition?.Name ?? string.Empty;
#else
        return LabelUtils.GetLabelForSpec(parameter.GetUnitTypeId());
#endif
    }



}
