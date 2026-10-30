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
    /// <summary>Допуски: 3 мм по позиции (лог TEST_AR1_M3: суб-мм/мм-отклонения граней рубили цепочки), 0.5 мм по сегменту/толщине, 0.1° по углу.</summary>
    internal static DimensionCopyTolerances Default { get; } = new(
        UnitManager.MmToFoot(3),
        UnitManager.MmToFoot(0.5),
        UnitManager.MmToFoot(0.5),
        Math.Sin(0.1 * Math.PI / 180.0));

    /// <summary>Радиус «рядом»: параллельный размер в пределах ±1000 мм от планируемой линии считается уже стоящим.</summary>
    internal static readonly double NearbyFt = UnitManager.MmToFoot(1000);

    /// <summary>Допустимое расхождение длины сегмента созданного размера с расчётной: главное, чтобы размер создался.</summary>
    internal static readonly double CreatedSegmentFt = UnitManager.MmToFoot(300);

    internal const double MinimumSegmentFt = 1e-5;

    internal const double SemanticEpsilon = 1e-9;
}
