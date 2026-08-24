namespace AutoDimensionModule.Services;

internal readonly record struct DimensionTextShiftSizing(double CharacterWidthFt, double ClearanceFt)
{
    private const double FontAspectRatio = 0.65;

    internal static DimensionTextShiftSizing FromTextProperties(double textSizeFt, double clearanceFt) =>
        new(textSizeFt * FontAspectRatio, clearanceFt);

    internal double MeasureWidth(string? valueString)
    {
        if (valueString is null || valueString.Length == 0)
        {
            return 0;
        }

        return (valueString.Length * CharacterWidthFt) + (ClearanceFt * 2);
    }
}
