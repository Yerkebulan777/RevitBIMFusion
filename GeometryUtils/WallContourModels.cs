namespace GeometryUtils;

/// <summary>Осевой участок периметральной стены (центральная линия Location). Width — толщина, 0 у колонн.</summary>
public sealed record WallContourSourceSegment(
    long SourceId,
    TopologyPoint Start,
    TopologyPoint End,
    TopologyPoint WallDirection,
    double Width = 0);

/// <summary>Происхождение стороны итогового контура.</summary>
public enum WallContourEdgeKind
{
    Wall,
    GapConnector
}

/// <summary>Сторона контура после сопряжения углов.</summary>
public sealed record WallContourEdge(TopologyPoint Start, TopologyPoint End, WallContourEdgeKind Kind, long SourceId, TopologyPoint WallDirection);

/// <summary>Конец участка без найденного угла сопряжения (для отрисовки Hang).
/// NearestNonParallelDistance — дистанция до ближайшей непараллельной оси (+∞ если нет).</summary>
public sealed record WallContourHangInfo(
    long SourceId,
    TopologyPoint EndPoint,
    bool IsStartEnd,
    double NearestNonParallelDistance);

/// <summary>Участок, отброшенный до сопряжения углов (T-стык или избыточный параллельный stub).</summary>
public sealed record WallContourDroppedInfo(long SourceId);

/// <summary>
/// Результат построения контура: валидные рёбра, опциональная причина незамыкания, висящие концы, отброшенные участки.
/// </summary>
public sealed record WallContourBuildResult(
    IReadOnlyList<WallContourEdge> Edges,
    string? FailureReason,
    IReadOnlyList<WallContourHangInfo> Hangs,
    IReadOnlyList<WallContourDroppedInfo> Dropped);
