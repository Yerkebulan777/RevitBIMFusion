namespace AutoDimensionModule.Services;

internal readonly record struct DimensionTextShiftSizing(double CharacterWidthFt, double ClearanceFt)
{
    private const double FontAspectRatio = 0.65;

    internal static DimensionTextShiftSizing FromTextProperties(double textSizeFt, double clearanceFt, int viewScale) =>
        new(textSizeFt * FontAspectRatio * viewScale, clearanceFt * viewScale);

    internal double MeasureWidth(string? valueString)
    {
        if (valueString is null || valueString.Length == 0)
        {
            return 0;
        }

        return (valueString.Length * CharacterWidthFt) + (ClearanceFt * 2);
    }

    internal double TextHeightFt => (CharacterWidthFt / FontAspectRatio) + (ClearanceFt * 2);
}
