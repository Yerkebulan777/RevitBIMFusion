using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

public static class UnitManager
{
    private const double MillimetersPerInch = 25.4;
    private const double MillimetersPerFoot = 12 * MillimetersPerInch;
    private const double MetersPerFoot = MillimetersPerFoot * 0.001;
    private const double SquareMetersPerSquareFoot = MetersPerFoot * MetersPerFoot;
    private const double CubicMetersPerCubicFoot = MetersPerFoot * SquareMetersPerSquareFoot;

    public static bool IsAlmostEqual(double left, double right, double eps = 0.005) => Math.Abs(left - right) <= eps;

    public static XYZ MmToFoot(XYZ vector) => vector.Divide(MillimetersPerFoot);

    public static double MmToFoot(double length) => length / MillimetersPerFoot;

    public static double FootToMt(double length, int baseValue = 3) => Math.Round(length * MetersPerFoot, baseValue);

    public static double FootToMm(double length, int baseValue = 3) => Math.Round(length * MillimetersPerFoot, baseValue);

    public static double CubicFootToCubicMeter(double volume) => volume * CubicMetersPerCubicFoot;

    public static double CubicMeterToCubicFoot(double volume) => volume / CubicMetersPerCubicFoot;

    public static double FootSqToMeterSq(double areaSqFt) => areaSqFt * SquareMetersPerSquareFoot;

    public static double MeterSqToFootSq(double areaSqM) => areaSqM / SquareMetersPerSquareFoot;

    public static string GetDisplayUnitType(Parameter? parameter)
    {
        if (parameter is null)
        {
            return string.Empty;
        }

#if REVIT2019
        if (parameter.Definition is InternalDefinition definition)
        {
            return definition.BuiltInParameter != BuiltInParameter.INVALID
                ? LabelUtils.GetLabelFor(definition.BuiltInParameter)
                : definition.Name;
        }

        return string.Empty;
#else
        return LabelUtils.GetLabelForSpec(parameter.GetUnitTypeId());
#endif
    }
}
