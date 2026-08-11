namespace GeometryUtils;

/// <summary>Линия в канонической системе (Direction × Perpendicular) для ParallelLineMerger.</summary>
public sealed record CanonicalLine<T>(
    TopologyPoint Direction,
    TopologyPoint Perpendicular,
    double AlongMin,
    double AlongMax,
    double PerpOffset,
    IReadOnlyList<T> Payloads);
