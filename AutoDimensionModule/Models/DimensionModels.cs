using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Models;

// Меньшее значение — выше приоритет. Вес комнаты считается по сегментам.
// Insulation побеждает дыру, дыра — кладку. Чистый RoomHole (и дыра с Auxiliary/Invisible)
// остаётся RoomHole для hole-пар (pure-проверка по сегментам).
internal enum BoundaryWeight
{
    Insulation = 1,
    RoomHole = 2,
    Brickwork = 3,
    Auxiliary = 4,
    Invisible = 5,
}

internal static class BoundaryWeightExtensions
{
    public static double MinLengthMmForWeight(this BoundaryWeight weight)
        => weight switch
        {
            BoundaryWeight.Insulation => 0, // не снимает
            BoundaryWeight.RoomHole => DimensionThresholds.RoomHoleMinLengthMm,
            BoundaryWeight.Brickwork => DimensionThresholds.BrickworkMinLengthMm,
            BoundaryWeight.Auxiliary => DimensionThresholds.AuxiliaryMinLengthMm,
            _ => double.PositiveInfinity, // Invisible — всегда
        };
}

// Снимок без сырой S: offset/фильтр читают только IsoperimetricAreaFtSq.
internal readonly record struct RoomRef(ElementId Id, double IsoperimetricAreaFtSq);

internal sealed record RoomBoundarySegment(RoomRef Room, ElementId BoundaryElementId, BoundaryWeight Weight, Line Segment);

internal sealed record DimLine(
    XYZ Direction,
    XYZ Perpendicular,
    double AlongMin,
    double AlongMax,
    double PerpOffset,
    IReadOnlyList<RoomBoundarySegment> Segments)
{
    // Только периметр. У комнаты вес всегда берётся из сегментов.
    public BoundaryWeight PerimeterWeight { get; init; } = BoundaryWeight.Insulation;

    // После отсева по длине: BoundId ∪ перпендикулярные finish-стыки на концах ∪
    // любое пересечение Outline-полосы. SortedSet — без дублей. До привязки Id пусто.
    public IReadOnlyList<long> DimensionElementIds { get; init; } = Array.Empty<long>();

    // Периметр: CreateBound на грани, Id с этой оси, затем CreateOffset. После отступа ось
    // совпадает с Geometry. Комнаты: null, чертёж только через TryToLine.
    public Line? Geometry { get; init; }

    public XYZ OutwardNormal { get; init; } = XYZ.Zero;

    // Поперечный зазор до оси стены, целые мм. Нет стены по лучу — int.MaxValue.
    public int WallGapMm { get; init; }

    // Стабильный номер линии в логе прогона. Склейка получает новый номер и TraceFrom родителей.
    public int TraceId { get; init; }

    public IReadOnlyList<int> TraceFrom { get; init; } = [];

    internal double Length => AlongMax - AlongMin;

    // Периметр собирается без сегментов комнаты.
    internal bool IsPerimeter => Segments.Count == 0;

    public BoundaryWeight Weight => IsPerimeter ? PerimeterWeight : ResolveWeight(Segments);

    public RoomBoundarySegment Dominant => ResolveDominant(Segments);
    public IReadOnlyList<RoomRef> Rooms => IsPerimeter ? [] : ResolveRooms(Segments, Dominant);
    internal double MaterialLength => ResolveMaterialLength(Segments);

    // Диагональ поднимает порог веса, если 500 мм строже. Ось ±X / ±Y — только порог веса.
    internal double MinLengthMm()
    {
        double byWeight = Weight.MinLengthMmForWeight();
        return DimLineLogText.IsCardinal(Direction) ? byWeight
            : Math.Max(byWeight, DimensionThresholds.DiagonalMinLengthMm);
    }

    // Id стен, которые Shared забрал у снятых дублей. На сегментах их нет.
    internal IReadOnlyList<ElementId> AdoptedBoundaryElementIds { get; init; } = [];

    internal HashSet<ElementId> BoundaryElementIds
    {
        get
        {
            HashSet<ElementId> ids = ResolveBoundaryElementIds(Segments);
            foreach (ElementId id in AdoptedBoundaryElementIds)
            {
                if (id != ElementId.InvalidElementId)
                {
                    _ = ids.Add(id);
                }
            }

            return ids;
        }
    }

    internal DimLine WithAdoptedBoundaryElementIds(HashSet<ElementId> otherIds)
    {
        HashSet<ElementId> own = BoundaryElementIds;
        var adopted = new List<ElementId>(AdoptedBoundaryElementIds);
        foreach (ElementId id in otherIds)
        {
            if (own.Add(id))
            {
                adopted.Add(id);
            }
        }

        return adopted.Count == AdoptedBoundaryElementIds.Count
            ? this
            : this with { AdoptedBoundaryElementIds = adopted };
    }

    // Пересборка линии (склейка, Nested) теряет init-поле, если его не перенести.
    internal static IReadOnlyList<ElementId> UnionAdoptedBoundaryElementIds(IReadOnlyList<DimLine> lines)
    {
        var ids = new HashSet<ElementId>();
        foreach (DimLine line in lines)
        {
            foreach (ElementId id in line.AdoptedBoundaryElementIds)
            {
                _ = ids.Add(id);
            }
        }

        return ids.Count == 0 ? [] : [.. ids];
    }

    internal DimLineScore Score => new(
        (int)BoundaryWeight.Invisible + 1 - (int)Weight,
        WallGapMm,
        BoundaryElementIds.Count,
        UnitManager.FootToWholeMm(Length),
        Rooms.Max(static room => room.IsoperimetricAreaFtSq));

    internal Line RequireGeometry()
        => Geometry
           ?? throw new InvalidOperationException("Perimeter DimLine must keep Geometry from CreateBound/CreateOffset.");

    internal Line? TryToLine(double cutZ)
    {
        double span = Length;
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

    private static HashSet<ElementId> ResolveBoundaryElementIds(IReadOnlyList<RoomBoundarySegment> segments)
    {
        var ids = new HashSet<ElementId>();

        foreach (RoomBoundarySegment segment in segments)
        {
            if (segment.BoundaryElementId != ElementId.InvalidElementId)
            {
                _ = ids.Add(segment.BoundaryElementId);
            }
        }

        return ids;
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
