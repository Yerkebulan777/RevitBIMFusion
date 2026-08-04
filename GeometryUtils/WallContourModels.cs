namespace GeometryUtils;

/// <summary>Готовый осевой участок найденной стены (центральная линия).</summary>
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

/// <summary>Статистика замыкания стенового контура лучами.</summary>
public sealed record WallContourStats(int NaturalConnections, int ExtensionConnections, double MaxExtensionLength);

/// <summary>Диагностика конца стенового участка без найденного угла пересечения лучей.</summary>
public sealed record WallContourHangInfo(long SourceId, TopologyPoint EndPoint, bool IsStartEnd, double NearestNonParallelDistance);

/// <summary>Результат построения сторон стенового контура (полное кольцо или только валидные стороны).</summary>
public sealed record WallContourBuildResult(
    IReadOnlyList<WallContourEdge> Edges,
    WallContourStats Stats,
    string? FailureReason,
    IReadOnlyList<WallContourHangInfo> Hangs);
