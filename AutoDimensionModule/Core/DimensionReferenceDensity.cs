namespace AutoDimensionModule.Core;

// Грани-свидетели NewDimension на погонный метр. Нулевая длина — 0.
internal static class DimensionReferenceDensity
{
    internal static double PerMetre(int references, double lengthMm)
        => lengthMm <= 0 ? 0 : references * 1000 / lengthMm;

    // Граней на метр при заданном шаге между ними.
    internal static double OfSpacing(double spacingMm) => 1000 / spacingMm;
}
