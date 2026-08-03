namespace GeometryUtils;

/// <summary>Готовый наружный участок найденной стены.</summary>
public sealed record WallContourSourceSegment(long SourceId, TopologyPoint Start, TopologyPoint End, TopologyPoint WallDirection);

/// <summary>Происхождение стороны итогового контура.</summary>
public enum WallContourEdgeKind
{
    Wall,
    NaturalConnector,
    GapConnector,
    FallbackConnector
}

/// <summary>Ориентированная сторона итогового контура.</summary>
public sealed record WallContourEdge(TopologyPoint Start, TopologyPoint End, WallContourEdgeKind Kind, long SourceId, TopologyPoint WallDirection);

/// <summary>Статистика соединения стеновых участков.</summary>
public sealed record WallContourStats(int NaturalConnections, int GapConnections, int FallbackConnections, double MaxConnectorLength);

/// <summary>Результат построения одного замкнутого стенового контура.</summary>
public sealed record WallContourBuildResult(IReadOnlyList<WallContourEdge> Edges, WallContourStats Stats, string? FailureReason);
