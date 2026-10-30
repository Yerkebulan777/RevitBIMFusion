using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

/// <summary>
/// Допуски переноса размеров. Независимы от порогов AutoDIM: перенос принимает только точное совпадение.
/// </summary>
internal readonly record struct DimensionCopyTolerances(
    double PositionFt,
    double SegmentFt,
    double WidthFt,
    double AngleSin,
    double NearbyFt,
    double CreatedSegmentFt)
{
    /// <summary>
    /// Допуски: 3 мм по позиции и сегменту (мм-отклонения граней между этажами не должны рубить цепочки),
    /// 0.5 мм по толщине, 0.1° по углу; «рядом» — ±1000 мм; расхождение сегмента созданного размера — до 300 мм.
    /// </summary>
    internal static DimensionCopyTolerances Default { get; } = new(
        UnitManager.MmToFoot(3),
        UnitManager.MmToFoot(3),
        UnitManager.MmToFoot(0.5),
        Math.Sin(0.1 * Math.PI / 180.0),
        UnitManager.MmToFoot(1000),
        UnitManager.MmToFoot(300));

    internal const double MinimumSegmentFt = 1e-5;

    internal const double SemanticEpsilon = 1e-9;
}
