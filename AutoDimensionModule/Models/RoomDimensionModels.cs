using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace AutoDimensionModule.Models;

public sealed record RoomBoundarySegment(Room Room, ElementId BoundaryElementId, Line Segment, XYZ RoomCentroid);

public sealed record BoundarySegmentRef(Room Room, ElementId BoundaryElementId, Line Segment);

public sealed record RoomMergedLine(
    XYZ Direction,
    XYZ InwardNormal,
    double MergedPerpOffset,
    double AlongMin,
    double AlongMax,
    IReadOnlyList<BoundarySegmentRef> Segments,
    IReadOnlyList<Room> Rooms);
