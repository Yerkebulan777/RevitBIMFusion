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
    IReadOnlyList<RoomPayload> Payloads) : IParallelLineSegment<RoomPayload>
{
    public static RoomLine Create(
        TopologyPoint direction,
        TopologyPoint perpendicular,
        double alongMin,
        double alongMax,
        double perpOffset,
        IReadOnlyList<RoomPayload> payloads) =>
        new(direction, perpendicular, alongMin, alongMax, perpOffset, payloads);

    public BoundaryWeight Weight => Payloads.Min(static p => p.Weight);
    public double OffsetMm => DominantPayload.OffsetMm;
    public IReadOnlyList<RoomBoundarySegment> Segments =>
        Payloads.SelectMany(static p => p.Segments).ToList();
    public IReadOnlyList<Room> Rooms => DominantPayload.Rooms; // после Build — агрегированный список в payload
    public RoomBoundarySegment Dominant => DominantPayload.Dominant;

    private RoomPayload DominantPayload =>
        Payloads.Count == 1
            ? Payloads[0]
            : Payloads.OrderByDescending(static p => p.Dominant.Segment.Length).First();
}
