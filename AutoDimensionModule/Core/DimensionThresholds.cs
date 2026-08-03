namespace AutoDimensionModule.Core;

/// <summary>Пороги поиска наружного периметра в миллиметрах, кроме отмеченных.</summary>
public static class DimensionThresholds
{
    public const double PerimeterGridMarginMm = 1000.0;
    public const double PerimeterGridCellMm = 300.0;
    public const double PerimeterMinFacadeLengthMm = 500.0;
    public const double PerimeterFacadeRatio = 0.5;
    public const double ContourVertexMergeMm = 300.0;
    public const double ContourGapBridgeMm = 1500.0;
}
