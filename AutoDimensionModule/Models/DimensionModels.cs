using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace AutoDimensionModule.Models;

/// <summary>Сырая finish-грань: один элемент, одна комната (тесселляция, до offset/merge).</summary>
public sealed record RoomBoundarySegment(
    Room Room,
    ElementId BoundaryElementId,
    Line Segment,
    IReadOnlyList<Room> Rooms);

public sealed record BoundarySegmentRef(Room Room, ElementId BoundaryElementId, Line Segment);

/// <summary><paramref name="Dominant"/> — представитель линии (самый длинный исходный сегмент): источник
/// Room/BoundaryElementId для геометрического отсева (short/sharedSmall), считается один раз при merge.</summary>
public sealed record RoomLine(
    XYZ Direction,
    XYZ InwardNormal,
    double MergedPerpOffset,
    double AlongMin,
    double AlongMax,
    IReadOnlyList<BoundarySegmentRef> Segments,
    IReadOnlyList<Room> Rooms,
    BoundarySegmentRef Dominant);
