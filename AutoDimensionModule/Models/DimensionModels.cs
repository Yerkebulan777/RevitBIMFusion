using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using GeometryUtils;

namespace AutoDimensionModule.Models;

internal enum BoundaryWeight
{
    RoomHole = 0,
    Insulation = 1,
    Wall = 2,
    Finish = 3,
    Auxiliary = 4,
    Invisible = 5,
}

// IsVisible — реальная видимость элемента на активном виде (BoundaryWeightResolver.Resolve /
// видимость дыры), определяется один раз вместе с Weight (2.5a) и переиспользуется отсевом
// невидимых стен/разделителей (шаг 3) без повторного IsElementVisibleInView.
internal sealed record RoomBoundarySegment(Room Room, ElementId BoundaryElementId, BoundaryWeight Weight, bool IsVisible, Line Segment);

// Стадии 2 → 4, из RoomBoundaryCollector.CollectBoundaryLines. CornerHits/CornerStubs — счётчики
// закрытия угла Г из локального merge (03), нужны оркестратору как стартовые значения для
// RoomLineMerger.MergeLines (05) — итоговый лог room-corners: считает сумму обоих этапов.
internal sealed record RoomEarlyStages(
    List<RoomLine> Finish,
    List<RoomLine> LocalMerged,
    List<RoomLine> Offset,
    int CornerHits,
    int CornerStubs);

// Полный результат конвейера помещений (стадии 2 → 6), собирается оркестратором
// (PlanDimensionCoordinator) из RoomEarlyStages + общий merge (05) + hole-пары/shared/вложенные (06).
// Стадия 7 (дотяг до стены + отсев по длине/весу) — отдельно, RoomLineWallExtender.Extend.
internal sealed record RoomCollectResult(
    List<RoomLine> Finish,
    List<RoomLine> LocalMerged,
    List<RoomLine> Offset,
    List<RoomLine> CrossMerged,
    List<RoomLine> Culled);


internal sealed record RoomLine(TopologyPoint Direction, TopologyPoint Perpendicular, double AlongMin, double AlongMax, double PerpOffset, IReadOnlyList<RoomBoundarySegment> Segments)
{
    public BoundaryWeight Weight => ResolveWeight(Segments);
    public RoomBoundarySegment Dominant => ResolveDominant(Segments);
    public IReadOnlyList<Room> Rooms => ResolveRooms(Segments, Dominant);
    internal double MaterialLength => ResolveMaterialLength(Segments);

    private static BoundaryWeight ResolveWeight(IReadOnlyList<RoomBoundarySegment> segments)
    {
        BoundaryWeight weight = segments[0].Weight;

        for (int index = 1; index < segments.Count; index++)
        {
            if (segments[index].Weight < weight)
            {
                weight = segments[index].Weight;
            }
        }

        return weight;
    }

    private static RoomBoundarySegment ResolveDominant(IReadOnlyList<RoomBoundarySegment> segments)
    {
        RoomBoundarySegment dominant = segments[0];

        for (int index = 1; index < segments.Count; index++)
        {
            if (segments[index].Segment.ApproximateLength > dominant.Segment.ApproximateLength)
            {
                dominant = segments[index];
            }
        }

        return dominant;
    }

    private static IReadOnlyList<Room> ResolveRooms(IReadOnlyList<RoomBoundarySegment> segments, RoomBoundarySegment dominant)
    {
        var rooms = new List<Room>(segments.Count) { dominant.Room };
        var knownRoomIds = new HashSet<ElementId> { dominant.Room.Id };

        foreach (RoomBoundarySegment segment in segments)
        {
            if (knownRoomIds.Add(segment.Room.Id))
            {
                rooms.Add(segment.Room);
            }
        }

        return rooms;
    }

    private static double ResolveMaterialLength(IReadOnlyList<RoomBoundarySegment> segments)
    {
        double length = 0;

        foreach (RoomBoundarySegment segment in segments)
        {
            length += segment.Segment.ApproximateLength;
        }

        return length;
    }
}
