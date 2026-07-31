namespace RevitUtils.Models;

/// <summary>
/// Позиция объединённой линии относительно параллельных смещённых линий группы.
/// Устарело: ParallelLineMerger всегда использует середину между min и max проекциями.
/// </summary>
public enum MergedLinePosition
{
    /// <summary>Минимальное перпендикулярное смещение (ближе к исходным границам).</summary>
    MinSide,

    /// <summary>Максимальное перпендикулярное смещение (дальше от исходных границ).</summary>
    MaxSide,

    /// <summary>Середина между min и max перпендикулярным смещением.</summary>
    Middle,
}
