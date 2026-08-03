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
public sealed record WallContourBuildResult(IReadOnlyList<WallContourEdge> Edges, WallContourStats Stats, string? FailureReason)
{
    /// <summary>Диагностика точек обрыва каждой попытки (пусто, если контур построен).</summary>
    public IReadOnlyList<WallContourBreakInfo> Breaks { get; init; } = [];
}

/// <summary>Причина отказа добавления кандидата в строящийся контур.</summary>
public enum WallContourBreakReason
{
    /// <summary>Не осталось неиспользованных сегментов, но контур не замкнут.</summary>
    NoCandidates,
    /// <summary>Все кандидаты отклонены проверкой самопересечения (PlanarMath.SegmentsIntersect).</summary>
    AllIntersect,
    /// <summary>Все кандидаты отклонены проверкой коллинеарности на смежных сторонах.</summary>
    AllCollinear
}

/// <summary>Точка и причина обрыва одной попытки построения контура.</summary>
public sealed record WallContourBreakInfo(
    int StartIndex,
    bool Reverse,
    int Connected,
    TopologyPoint CurrentPoint,
    double MinGap,
    int NearestIndex,
    WallContourBreakReason Reason);
