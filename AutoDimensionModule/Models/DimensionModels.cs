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
    BoundarySegmentRef Dominant)
{
    /// <summary>Дедуп комнат по Id (первый экземпляр из группы), доминанта — первой (стабильный
    /// Rooms[0] для цвета в RoomDimensionService). Общая формула для сборки Rooms при merge
    /// (RoomLineMerger.BuildRoomLine) и при пересчёте после категориального отсева
    /// (RoomBoundaryFilter.RebuildFromSurvivors) — оба строят одну и ту же линию из разных наборов.</summary>
    public static IReadOnlyList<Room> DedupeRoomsDominantFirst(IEnumerable<Room> rooms, ElementId dominantRoomId) =>
    [
        .. rooms
            .GroupBy(static room => room.Id)
            .Select(static grouped => grouped.First())
            .OrderBy(room => room.Id == dominantRoomId ? 0 : 1),
    ];
}
