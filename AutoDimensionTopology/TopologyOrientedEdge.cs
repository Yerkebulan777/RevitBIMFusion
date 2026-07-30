namespace AutoDimensionTopology;

/// <summary>Ребро topology-цикла с направлением обхода.</summary>
public sealed class TopologyOrientedEdge
{
    internal TopologyOrientedEdge(TopologySegment segment, TopologyPoint start, TopologyPoint end)
    {
        Segment = segment;
        Start = start;
        End = end;
    }

    /// <summary>Исходный сегмент, из которого построено ребро.</summary>
    public TopologySegment Segment { get; }

    /// <summary>Начальная точка ориентированного ребра.</summary>
    public TopologyPoint Start { get; }

    /// <summary>Конечная точка ориентированного ребра.</summary>
    public TopologyPoint End { get; }
}
