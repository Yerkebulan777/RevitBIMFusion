using AutoDimensionModule.Settings;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Copy;

/// <summary>
/// Допуски переноса размеров. Грани цели принимаются в пределах FaceFt = 3 × FaceMatchMm; прочие допуски переноса независимы.
/// </summary>
internal readonly record struct DimensionCopyTolerances(
    double PositionFt,
    double SegmentFt,
    double WidthFt,
    double AngleSin,
    double NearbyFt,
    double TextFt)
{
    internal double FaceFt { get; } = UnitManager.MmToFoot(DimensionThresholds.FaceMatchMm * 3);

    internal const double PositionMm = 150;

    /// <summary>
    /// Допуски: 45 мм по грани цели (FaceFt), 150 мм по позиции (хосты, тождество цепочки,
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
