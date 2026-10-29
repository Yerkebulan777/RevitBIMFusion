using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

/// <summary>
/// Допуски переноса размеров. Независимы от порогов AutoDIM: перенос принимает только точное совпадение.
/// </summary>
internal readonly record struct DimensionCopyTolerances(
    double PositionFt,
    double SegmentFt,
    double WidthFt,
    double AngleSin)
{
    /// <summary>Пилотные допуски T00: 0.5 мм по позиции/сегменту/толщине, 0.1° по углу.</summary>
    internal static DimensionCopyTolerances Default { get; } = new(
        UnitManager.MmToFoot(0.5),
        UnitManager.MmToFoot(0.5),
        UnitManager.MmToFoot(0.5),
        Math.Sin(0.1 * Math.PI / 180.0));

    internal const double MinimumSegmentFt = 1e-5;

    internal const double SemanticEpsilon = 1e-9;
}
