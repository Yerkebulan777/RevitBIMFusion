using Autodesk.Revit.DB;

namespace GeometryUtils;

internal readonly record struct InteriorTStub(bool AtStart, bool AtEnd);

internal sealed record CornerParams(double?[] StartParam, double?[] EndParam, bool CloseRing);

internal sealed record EdgeBuildResult(
    List<WallContourEdge> Edges,
    List<WallContourHangInfo> Hangs,
    List<WallContourDroppedInfo> Dropped);

internal sealed record OrientedSegment(
    WallContourSourceSegment Source,
    XYZ Start,
    XYZ End,
    XYZ Direction,
    double Length)
{
    public XYZ Vector => End - Start;
}
