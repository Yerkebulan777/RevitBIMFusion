using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace AutoDimensionModule.Models;

/// <summary>Finish-грань (или merged-линия из нескольких граней): представитель (Room/элемент) + все комнаты и элементы группы.</summary>
public sealed record RoomBoundarySegment(
    Room Room,
    ElementId BoundaryElementId,
    Line Segment,
    IReadOnlyList<Room> Rooms,
    IReadOnlyList<ElementId> BoundaryElementIds);

public sealed record BoundarySegmentRef(Room Room, ElementId BoundaryElementId, Line Segment);

public sealed record RoomLine(
    XYZ Direction,
    XYZ InwardNormal,
    double MergedPerpOffset,
    double AlongMin,
    double AlongMax,
    IReadOnlyList<BoundarySegmentRef> Segments,
    IReadOnlyList<Room> Rooms);
