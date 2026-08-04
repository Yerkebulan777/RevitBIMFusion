namespace GeometryUtils;

/// <summary>Осевой участок периметральной стены (центральная линия Location).</summary>
public sealed record WallContourSourceSegment(long SourceId, TopologyPoint Start, TopologyPoint End, TopologyPoint WallDirection);

/// <summary>Происхождение стороны итогового контура.</summary>
public enum WallContourEdgeKind
{
    Wall,
    NaturalConnector,
    GapConnector,
    FallbackConnector
}

/// <summary>Сторона контура после сопряжения углов.</summary>
public sealed record WallContourEdge(TopologyPoint Start, TopologyPoint End, WallContourEdgeKind Kind, long SourceId, TopologyPoint WallDirection);

/// <summary>Статистика удлинений при сопряжении углов.</summary>
public sealed record WallContourStats(int NaturalConnections, int ExtensionConnections, double MaxExtensionLength);

/// <summary>Конец участка без найденного угла сопряжения (для диагностики).</summary>
public sealed record WallContourHangInfo(long SourceId, TopologyPoint EndPoint, bool IsStartEnd, double NearestNonParallelDistance);

/// <summary>Участок, отброшенный до сопряжения углов (T-стык или избыточный параллельный stub) — для диагностики.</summary>
public sealed record WallContourDroppedInfo(long SourceId, string Reason);

/// <summary>
/// Результат построения контура: валидные рёбра, статистика, опциональная причина незамыкания, висящие концы, отброшенные участки.
/// </summary>
public sealed record WallContourBuildResult(
    IReadOnlyList<WallContourEdge> Edges,
    WallContourStats Stats,
    string? FailureReason,
    IReadOnlyList<WallContourHangInfo> Hangs,
    IReadOnlyList<WallContourDroppedInfo> Dropped);
