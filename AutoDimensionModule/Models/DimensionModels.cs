using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Models;

// Порядок = приоритет при мерже: вес группы — минимум по сегментам (DimLine.ResolveWeight).
// Insulation → RoomHole → Wall: утеплитель и дыра в смерженной группе побеждают стену;
// чистые дыры (и дыра с Auxiliary/Invisible) остаются RoomHole для hole-пар (шаг 7, pure-проверка по сегментам).
internal enum BoundaryWeight
{
    Insulation = 0,
    RoomHole = 1,
    Wall = 2,
    Auxiliary = 3,
    Invisible = 4,
}

internal static class BoundaryWeightExtensions
{
    public static double MinLengthMmForWeight(this BoundaryWeight weight)
        => weight switch
        {
            BoundaryWeight.Insulation => 0, // 5.5 не снимает
            BoundaryWeight.RoomHole => DimensionThresholds.RoomHoleMinLengthMm,
            BoundaryWeight.Wall => DimensionThresholds.WallMinLengthMm,
            BoundaryWeight.Auxiliary => DimensionThresholds.AuxiliaryMinLengthMm,
            _ => double.PositiveInfinity, // Invisible — всегда
        };

    public static Color StageDebugColor(this BoundaryWeight weight)
        => weight switch
        {
            BoundaryWeight.Insulation => new Color(0, 200, 255),
            BoundaryWeight.RoomHole => new Color(255, 140, 0),
            BoundaryWeight.Wall => new Color(0, 90, 220),
            BoundaryWeight.Auxiliary => new Color(170, 80, 255),
            _ => new Color(255, 0, 0),
        };
}

// Снимок без сырой S: offset/фильтр читают только IsoperimetricAreaFtSq.
internal readonly record struct RoomRef(ElementId Id, double IsoperimetricAreaFtSq);

internal sealed record RoomBoundarySegment(RoomRef Room, ElementId BoundaryElementId, BoundaryWeight Weight, Line Segment);

internal sealed record DimLine(XYZ Direction, XYZ Perpendicular, double AlongMin, double AlongMax, double PerpOffset, IReadOnlyList<RoomBoundarySegment> Segments)
{
    // Стадия 07, после cull: BoundId ∪ перпендикулярные finish-стыки на концах ∪
    // любое пересечение Outline-полосы. SortedSet — без дублей. Пусто на шагах 2–6.
    public IReadOnlyList<long> DimensionElementIds { get; init; } = Array.Empty<long>();

    // Периметр: CreateBound, затем CreateOffset. После offset ось (Along/PerpOffset) — та же,
    // что при сборе Id, не смещённая линия. Комнаты: null, чертёж только через TryToLine.
    public Line? Geometry { get; init; }

    public XYZ OutwardNormal { get; init; } = XYZ.Zero;

    // Поперечный зазор от середины линии до оси ближайшей стены, целые мм.
    // Нет стены по лучу — int.MaxValue. Пишется после общего merge и после дотяга пары отверстий.
    public int WallGapMm { get; init; }

    public BoundaryWeight Weight => ResolveWeight(Segments);
    public RoomBoundarySegment Dominant => ResolveDominant(Segments);
    public IReadOnlyList<RoomRef> Rooms => ResolveRooms(Segments, Dominant);
    internal double MaterialLength => ResolveMaterialLength(Segments);

    internal Line RequireGeometry()
        => Geometry
           ?? throw new InvalidOperationException("Perimeter DimLine must keep Geometry from CreateBound/CreateOffset.");

    internal Line? TryToLine(double cutZ)
    {
        double span = AlongMax - AlongMin;
        return span < 1e-9
            ? null
            : CanonicalLineBuilder.Build(Direction, Perpendicular, AlongMin, AlongMax, PerpOffset, cutZ);
    }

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

    private static IReadOnlyList<RoomRef> ResolveRooms(IReadOnlyList<RoomBoundarySegment> segments, RoomBoundarySegment dominant)
    {
        var rooms = new List<RoomRef>(segments.Count) { dominant.Room };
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
