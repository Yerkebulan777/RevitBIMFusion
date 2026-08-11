namespace GeometryUtils;

/// <summary>Отрезок в канонической системе Direction × Perpendicular для ParallelLineMerger.</summary>
public interface IParallelLineSegment<out TPayload>
{
    TopologyPoint Direction { get; }
    TopologyPoint Perpendicular { get; }
    double AlongMin { get; }
    double AlongMax { get; }
    double PerpOffset { get; }
    IReadOnlyList<TPayload> Payloads { get; }
}
