using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

/// <summary>
/// Допуски переноса размеров. Независимы от порогов AutoDIM; позиция грани цели принимается в пределах PositionFt.
/// </summary>
internal readonly record struct DimensionCopyTolerances(
    double PositionFt,
    double SegmentFt,
    double WidthFt,
    double AngleSin,
    double NearbyFt,
    double TextFt)
{
    internal const double PositionMm = 150;

    /// <summary>
    /// Допуски: 150 мм по позиции (поиск грани цели вдоль линии и поперёк неё, хосты, тождество цепочки,
    /// стандартное положение текста) и по длине сегмента,
    /// 0.5 мм по толщине, 0.1° по углу; «рядом» — ±1000 мм; 30 мм (TextFt) — текст и выноска: совпадение с текущим положением копии и смещение вдоль линии, которым пренебрегаем.
    /// </summary>
    internal static DimensionCopyTolerances Default { get; } = new(
        UnitManager.MmToFoot(PositionMm),
        UnitManager.MmToFoot(PositionMm),
        UnitManager.MmToFoot(0.5),
        Math.Sin(0.1 * Math.PI / 180.0),
        UnitManager.MmToFoot(1000),
        UnitManager.MmToFoot(30));

    internal const double MinimumSegmentFt = 1e-5;

    internal const double SemanticEpsilon = 1e-9;
}
