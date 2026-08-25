namespace AutoDimensionModule.Services;

internal static class DimensionTextWidthPolicy
{
    internal static double Resolve(string? valueString, double estimatedWidth, double measuredThreeDigitWidth) =>
        IsThreeDigitNumber(valueString) ? measuredThreeDigitWidth : estimatedWidth;

    internal static bool IsThreeDigitNumber(string? valueString) =>
        valueString is { Length: 3 }
        && valueString[0] is >= '0' and <= '9'
        && valueString[1] is >= '0' and <= '9'
        && valueString[2] is >= '0' and <= '9';
}
