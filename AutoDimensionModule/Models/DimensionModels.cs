using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Models;

// Меньшее значение — выше приоритет. Вес линии — лучший по всем BoundaryElementId.
// Вес сегмента не переразрешается. Insulation побеждает дыру, дыра — кладку. Чистый RoomHole (и дыра с Auxiliary/Invisible)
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

    public static double MergePerpGapMm(BoundaryWeight left, BoundaryWeight right) => (MergePerpMm(left) + MergePerpMm(right)) / 2.0;

    private static double MergePerpMm(BoundaryWeight weight) => weight switch
    {
        BoundaryWeight.Insulation => DimensionThresholds.InsulationMergePerpMm,
        BoundaryWeight.RoomHole => DimensionThresholds.RoomHoleMergePerpMm,
        BoundaryWeight.Brickwork => DimensionThresholds.BrickworkMergePerpMm,
        BoundaryWeight.Auxiliary => DimensionThresholds.AuxiliaryMergePerpMm,
        _ => throw new ArgumentOutOfRangeException(nameof(weight), weight, "Невидимая линия в склейку не входит."),
    };
}

// Снимок без сырой S: offset/фильтр читают только IsoperimetricAreaFtSq.
internal readonly record struct RoomRef(ElementId Id, double IsoperimetricAreaFtSq);

internal sealed record RoomBoundarySegment(RoomRef Room, ElementId BoundaryElementId, BoundaryWeight Weight, Line Segment, string WeightWhy = "");

// Perpendicular — от измеряемой грани к размерной линии: у помещения — в комнату (RoomOffsetLineBuilder),
// у периметра — наружу здания (знак от PerimeterEdgeOuterFace). Отступ, штрих снимка и текст — по нему;
// PerpOffset растёт от грани, «самая дальняя по нормали» — дальше от грани у обоих.
internal sealed record DimLine(
    XYZ Direction,
    XYZ Perpendicular,
    double AlongMin,
    double AlongMax,
    double PerpOffset,
    IReadOnlyList<RoomBoundarySegment> Segments)
{
    // Лучший вес текущего списка BoundaryElementId. Пересчёт — WithBoundaryWeight.
    public BoundaryWeight Weight { get; init; }

    // Стена этого веса у периметра. 0 — замыкание без хоста.
    public long PerimeterHostId { get; init; }

    // Attach: BoundId (включая Id пробника угла) ∪ Outline-полоса. SortedSet — без дублей. До привязки Id пусто.
    public IReadOnlyList<long> DimensionElementIds { get; init; } = Array.Empty<long>();

    // Периметр: CreateBound на грани, Id с этой оси, затем CreateOffset. После отступа ось
    // совпадает с Geometry. Комнаты: null, чертёж только через TryToLine.
    public Line? Geometry { get; init; }

    // Поперечный зазор до оси стены, целые мм. Нет стены по лучу — int.MaxValue.
    public int WallGapMm { get; init; }

    // Стабильный номер линии в логе прогона. Склейка получает новый номер и TraceFrom родителей.
    public int TraceId { get; init; }

    public IReadOnlyList<int> TraceFrom { get; init; } = [];

    internal double Length => AlongMax - AlongMin;

    // Периметр собирается без сегментов комнаты.
    internal bool IsPerimeter => Segments.Count == 0;

    public RoomBoundarySegment Dominant => ResolveDominant(Segments);
    public IReadOnlyList<RoomRef> Rooms => IsPerimeter ? [] : ResolveRooms(Segments, Dominant);
    internal double MaterialLength => Segments.Sum(static segment => segment.Segment.ApproximateLength);

    // Диагональ поднимает порог веса, если 500 мм строже. Ось ±X / ±Y — только порог веса.
    internal double MinLengthMm()
    {
        double byWeight = Weight.MinLengthMmForWeight();
        return DimLineLogText.IsCardinal(Direction) ? byWeight
            : Math.Max(byWeight, DimensionThresholds.DiagonalMinLengthMm);
    }

    // Id вне сегментов: цели дотяга, Id, забранные на Встречных, и пробник угла.
    internal IReadOnlyList<ElementId> AdoptedBoundaryElementIds { get; init; } = [];

    internal HashSet<ElementId> BoundaryElementIds
        => [.. Segments.Select(static segment => segment.BoundaryElementId)
            .Concat(AdoptedBoundaryElementIds)
            .Where(static id => id != ElementId.InvalidElementId)];

    // Весь список: вес сегмента как есть, прочий Id — разбор стены. Меньшее значение побеждает.
    // При равенстве у периметра остаётся PerimeterHostId, иначе меньший Id.
    internal DimLine WithBoundaryWeight(View view)
    {
        var known = new HashSet<long>();
        BoundaryWeight best = BoundaryWeight.Invisible;
        long host = 0;
        bool chosen = false;
        foreach (RoomBoundarySegment segment in Segments)
        {
            long raw = segment.BoundaryElementId == ElementId.InvalidElementId
                ? 0
                : ElementIdHelper.GetRaw(segment.BoundaryElementId);
            if (raw != 0)
            {
                known.Add(raw);
            }

            Take(segment.Weight, raw);
        }

        foreach (ElementId id in AdoptedBoundaryElementIds)
        {
            if (id == ElementId.InvalidElementId)
            {
                continue;
            }

            long raw = ElementIdHelper.GetRaw(id);
            if (raw == 0 || !known.Add(raw))
            {
                continue;
            }

            Take(BoundaryWeightResolver.ResolveWithWhy(view.Document.GetElement(id), view).Weight, raw);
        }

        if (!chosen)
        {
            return this;
        }

        long perimeterHost = IsPerimeter ? host : PerimeterHostId;
        return Weight == best && PerimeterHostId == perimeterHost
            ? this
            : this with { Weight = best, PerimeterHostId = perimeterHost };

        void Take(BoundaryWeight weight, long raw)
        {
            if (!chosen || weight < best)
            {
                chosen = true;
                best = weight;
                host = raw;
                return;
            }

            if (weight == best && raw != 0 && (host == 0 || raw == PerimeterHostId || (host != PerimeterHostId && raw < host)))
            {
                host = raw;
            }
        }
    }

    internal RoomLineCornerJoin.AxisSpan Span => new(Direction, Perpendicular, AlongMin, AlongMax, PerpOffset);

    // Ось этой линии в базисе frame: along-интервал и поперечный отступ.
    internal (double AlongMin, double AlongMax, double PerpOffset) ProjectInto(DimLine frame)
        => SegmentMergePredicate.ProjectInto(
            frame.Direction, frame.Perpendicular, Direction, Perpendicular, AlongMin, AlongMax, PerpOffset);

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
        => [.. lines.SelectMany(static line => line.AdoptedBoundaryElementIds).Distinct()];

    // Id размерных привязок переживают склейку: Attach комнат читает их из принятых Id.
    internal static IReadOnlyList<ElementId> UnionAdoptedAndDimensionIds(IReadOnlyList<DimLine> lines)
    {
        List<ElementId> adopted = [.. UnionAdoptedBoundaryElementIds(lines)];
        var known = new HashSet<ElementId>(adopted);
        foreach (long raw in UnionDimensionElementIds(lines))
        {
            if (raw == 0)
            {
                continue;
            }

            ElementId id = ElementIdHelper.Create(raw);
            if (known.Add(id))
            {
                adopted.Add(id);
            }
        }

        return adopted;
    }

    internal static long[] UnionDimensionElementIds(IReadOnlyList<DimLine> lines)
        => [.. lines.SelectMany(static line => line.DimensionElementIds).Distinct().OrderBy(static id => id)];

    internal Line? RebuildGeometry(double alongMin, double alongMax, double perpOffset)
        => Geometry is not Line geometry
            ? null
            : CanonicalLineBuilder.Build(Direction, Perpendicular, alongMin, alongMax, perpOffset, geometry.GetEndPoint(0).Z);

    internal DimLineScore Score => new(
        (int)BoundaryWeight.Invisible + 1 - (int)Weight,
        WallGapMm,
        BoundaryElementIds.Count,
        UnitManager.FootToWholeMm(Length),
        Rooms.Count == 0 ? 0 : Rooms.Max(static room => room.IsoperimetricAreaFtSq));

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

    // При равной длине — первый сегмент.
    private static RoomBoundarySegment ResolveDominant(IReadOnlyList<RoomBoundarySegment> segments)
        => segments.Aggregate((dominant, segment) =>
            segment.Segment.ApproximateLength > dominant.Segment.ApproximateLength ? segment : dominant);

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
}
