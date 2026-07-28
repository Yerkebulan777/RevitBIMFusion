using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace AutoDimensionModule.Models;

public sealed record RoomBoundarySegment(
    Room Room,
    ElementId BoundaryElementId,
    Line Segment,
    XYZ RoomCentroid);

public sealed record BoundarySegmentRef(
    Room Room,
    ElementId BoundaryElementId,
    Line Segment);

public sealed record RoomOffsetLineCandidate(
    Room Room,
    XYZ Direction,
    XYZ InwardNormal,
    double PerpOffset,
    double WallPerpCoord,
    double AlongMin,
    double AlongMax,
    BoundarySegmentRef Segment);

public sealed record RoomMergedOffsetLine(
    XYZ Direction,
    XYZ InwardNormal,
    double MergedPerpOffset,
    double AlongMin,
    double AlongMax,
    IReadOnlyList<BoundarySegmentRef> Segments,
    IReadOnlyList<Room> Rooms);
