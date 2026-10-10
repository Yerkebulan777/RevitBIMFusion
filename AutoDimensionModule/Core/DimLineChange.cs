namespace AutoDimensionModule.Core;

// Порог изменения линии между снимками, мм. Не настраивается в Settings: один на весь алгоритм.
internal static class DimLineChange
{
    internal const double MinMm = 3;

    // Сравнение по целым мм, как в логе.
    internal static bool Large(double mm) => Math.Abs(mm) >= MinMm;
}
