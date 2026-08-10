namespace GeometryUtils;

/// <summary>Осевой участок периметральной стены (центральная линия Location).</summary>
public sealed record WallContourSourceSegment(long SourceId, TopologyPoint Start, TopologyPoint End, TopologyPoint WallDirection);

/// <summary>Происхождение стороны итогового контура.</summary>
public enum WallContourEdgeKind
{
    Wall,
    GapConnector
}

/// <summary>Сторона контура после сопряжения углов.</summary>
public sealed record WallContourEdge(TopologyPoint Start, TopologyPoint End, WallContourEdgeKind Kind, long SourceId, TopologyPoint WallDirection);

/// <summary>Статистика удлинений при сопряжении углов.</summary>
public sealed record WallContourStats(int NaturalConnections, int ExtensionConnections, double MaxExtensionLength);

/// <summary>Почему ближайшая непараллельная ось не дала угол conjugacy (диагностика Hang).</summary>
public enum WallContourHangRejectKind
{
    /// <summary>Нет кандидата с |sin| ≥ порога.</summary>
    NoNonParallel,

    /// <summary>Прямые не пересекаются (параллель после порога sin).</summary>
    NoIntersection,

    /// <summary>Пересечение вне ±ray полосы своей оси.</summary>
    SelfOutsideBand,

    /// <summary>Пересечение вне ±ray полосы чужой оси.</summary>
    OtherOutsideBand,

    /// <summary>Пересечение не у торца своей оси (при L &gt; 2×ray).</summary>
    SelfNotEndpoint,

    /// <summary>Пересечение в mid чужой оси (не у торца в пределах ray).</summary>
    OtherNotEndpoint,

    /// <summary>Геометрия угла валидна, но параметр не назначен (перебит ближайшим другим углом).</summary>
    ValidButUnassigned
}

/// <summary>Конец участка без найденного угла сопряжения (для диагностики).
/// NearestNonParallelSourceId — id ближайшей непараллельной оси (0 если нет);
/// RejectKind — причина отказа conjugacy с этой осью; SelfAlong/OtherAlong — параметр пересечения
/// вдоль своей/чужой оси (от Start), если есть hit; OtherLength — длина чужой оси, если есть кандидат.</summary>
public sealed record WallContourHangInfo(
    long SourceId,
    TopologyPoint EndPoint,
    bool IsStartEnd,
    double NearestNonParallelDistance,
    long NearestNonParallelSourceId,
    WallContourHangRejectKind RejectKind,
    double? SelfAlong,
    double? OtherAlong,
    double? OtherLength);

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
