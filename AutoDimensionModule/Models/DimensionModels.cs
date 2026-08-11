using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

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

internal sealed record BoundarySegmentRef(Room Room, ElementId BoundaryElementId, Line Segment);

internal sealed record RoomLine(
    XYZ Direction,
    XYZ InwardNormal,
    double MergedPerpOffset,
    double OffsetMm,
    double AlongMin,
    double AlongMax,
    BoundaryWeight Weight,
    IReadOnlyList<BoundarySegmentRef> Segments,
    IReadOnlyList<Room> Rooms,
    BoundarySegmentRef Dominant);
