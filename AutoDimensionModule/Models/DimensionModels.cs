using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using GeometryUtils;

namespace AutoDimensionModule.Models;

// Порядок = приоритет при мерже: вес группы — минимум по сегментам (RoomLine.ResolveWeight).
// RoomHole после Finish: грань реальной стены/отделки в смерженной группе побеждает дыру;
// чистые дыры (и дыра с Auxiliary/Invisible) остаются RoomHole для hole-пар (шаг 7, pure-проверка по сегментам).
internal enum BoundaryWeight
{
    Insulation = 0,
    Wall = 1,
    Finish = 2,
    RoomHole = 3,
    Auxiliary = 4,
    Invisible = 5,
}

internal static class BoundaryWeightExtensions
{
    public static double MinLengthMmForWeight(this BoundaryWeight weight)
        => weight switch
        {
            BoundaryWeight.Insulation => DimensionThresholds.InsulationMinLengthMm,
            BoundaryWeight.Wall => DimensionThresholds.WallMinLengthMm,
            BoundaryWeight.Finish => DimensionThresholds.FinishMinLengthMm,
            BoundaryWeight.RoomHole => DimensionThresholds.RoomHoleMinLengthMm,
            BoundaryWeight.Auxiliary => DimensionThresholds.AuxiliaryMinLengthMm,
            _ => double.PositiveInfinity, // Invisible — всегда
        };
}

internal sealed record RoomBoundarySegment(Room Room, ElementId BoundaryElementId, BoundaryWeight Weight, Line Segment);

// Полный результат конвейера помещений: LocalMerged (02) → Offset + дотяг (03, Extended)
// → CrossMerge (06) → Cull (07: дубли, затем длина/вес) → уникальные DimensionElementIds на финальных линиях.
// Собирается целиком в PlanDimensionCoordinator.CollectRoomBoundaries.
internal sealed record RoomCollectResult(
    List<RoomLine> LocalMerged,
    List<RoomLine> Extended,
    List<RoomLine> CrossMerged,
    List<RoomLine> Culled);


internal sealed record RoomLine(TopologyPoint Direction, TopologyPoint Perpendicular, double AlongMin, double AlongMax, double PerpOffset, IReadOnlyList<RoomBoundarySegment> Segments)
{
    // Стадия 07, после cull: BoundId ∪ поперечные стены. Пусто на шагах 2–6.
    public IReadOnlyList<long> DimensionElementIds { get; init; } = Array.Empty<long>();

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
