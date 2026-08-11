using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using GeometryUtils;

namespace AutoDimensionModule.Models;

internal enum BoundaryWeight
{
    Insulation = 0,
    Wall = 1,
    Finish = 2,
    Auxiliary = 3,
    Column = 4,
    Invisible = 5,
}

internal sealed record RoomBoundarySegment(
    Room Room,
    ElementId BoundaryElementId,
    BoundaryWeight Weight,
    Line Segment);

internal sealed record RoomPayload(
    double OffsetMm,
    BoundaryWeight Weight,
    IReadOnlyList<RoomBoundarySegment> Segments,
    IReadOnlyList<Room> Rooms,
    RoomBoundarySegment Dominant);

// Офсетнутая room-линия: каноническая геометрия + Payloads (грани/группы).
internal sealed record RoomLine(
    TopologyPoint Direction,
    TopologyPoint Perpendicular,
    double AlongMin,
    double AlongMax,
    double PerpOffset,
    IReadOnlyList<RoomPayload> Payloads)
{
    public BoundaryWeight Weight => Payloads.Min(static p => p.Weight);
    public double OffsetMm => DominantPayload.OffsetMm;
    public IReadOnlyList<RoomBoundarySegment> Segments =>
        Payloads.SelectMany(static p => p.Segments).ToList();
    public IReadOnlyList<Room> Rooms => DominantPayload.Rooms; // после Build — агрегированный список в payload
    public RoomBoundarySegment Dominant => DominantPayload.Dominant;

    private RoomPayload DominantPayload =>
        Payloads.Count == 1
            ? Payloads[0]
            : Payloads.OrderByDescending(static p => p.Dominant.Segment.ApproximateLength).First();
}

internal static class RoomLineConversions
{
    public static CanonicalLine<RoomPayload> ToCanonical(this RoomLine line) =>
        new(line.Direction, line.Perpendicular, line.AlongMin, line.AlongMax, line.PerpOffset, line.Payloads);

    public static RoomLine ToRoomLine(this CanonicalLine<RoomPayload> line) =>
        new(line.Direction, line.Perpendicular, line.AlongMin, line.AlongMax, line.PerpOffset, line.Payloads);
}
