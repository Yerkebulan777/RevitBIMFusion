using Autodesk.Revit.DB;

namespace GeometryUtils;

public sealed record WallContourSourceSegment(
    long SourceId,
    XYZ Start,
    XYZ End,
    XYZ WallDirection,
    double Width = 0);

public enum WallContourEdgeKind
{
    Wall,
    GapConnector
}

public sealed record WallContourEdge(XYZ Start, XYZ End, WallContourEdgeKind Kind, long SourceId, XYZ WallDirection);

public sealed record WallContourHangInfo(
    long SourceId,
    XYZ EndPoint,
    bool IsStartEnd,
    double NearestNonParallelDistance);

public sealed record WallContourDroppedInfo(long SourceId);

public sealed record WallContourBuildResult(
    IReadOnlyList<WallContourEdge> Edges,
    string? FailureReason,
    IReadOnlyList<WallContourHangInfo> Hangs,
    IReadOnlyList<WallContourDroppedInfo> Dropped);
