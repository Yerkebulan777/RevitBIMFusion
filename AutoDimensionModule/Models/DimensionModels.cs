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

internal sealed record RoomLine
{
    public RoomLine(TopologyPoint direction, TopologyPoint perpendicular, double alongMin, double alongMax, double perpOffset, IReadOnlyList<RoomBoundarySegment> segments)
    {
        Direction = direction;
        Perpendicular = perpendicular;
        AlongMin = alongMin;
        AlongMax = alongMax;
        PerpOffset = perpOffset;
        Segments = segments;
        Weight = ResolveWeight(segments);
        Dominant = ResolveDominant(segments);
        Rooms = ResolveRooms(segments, Dominant);
        MaterialLength = ResolveMaterialLength(segments);
        MergePerpOffset = perpOffset;
    }

    public TopologyPoint Direction { get; init; }
    public TopologyPoint Perpendicular { get; init; }
    public double AlongMin { get; init; }
    public double AlongMax { get; init; }
    public double PerpOffset { get; init; }
    public IReadOnlyList<RoomBoundarySegment> Segments { get; init; }
    public BoundaryWeight Weight { get; }
    public RoomBoundarySegment Dominant { get; }
    public IReadOnlyList<Room> Rooms { get; }
    internal double MaterialLength { get; }
    internal double MergePerpOffset { get; init; }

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
