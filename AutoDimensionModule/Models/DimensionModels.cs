using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Models;

// Снимок без сырой S: offset/фильтр читают только IsoperimetricAreaFtSq.
internal readonly record struct RoomRef(ElementId Id, double IsoperimetricAreaFtSq);

internal sealed record RoomBoundarySegment(RoomRef Room, ElementId BoundaryElementId, BoundaryWeight Weight, Line Segment, string WeightWhy = "");

// Нормаль сдвига — направление, вдоль которого линия отодвигается от грани.
// У помещения — в комнату (RoomOffsetLineBuilder), у периметра — наружу здания
// (знак от PerimeterEdgeOuterFace). PerpOffset растёт вдоль неё. Штрих снимка — по ней.
// «В одну сторону» — векторы совпадают. «Самая дальняя» — больший PerpOffset.
internal sealed record DimLine(
    XYZ Direction,
    XYZ ShiftNormal,
    double AlongMin,
    double AlongMax,
    double PerpOffset,
    IReadOnlyList<RoomBoundarySegment> Segments)
{
    // Вес линии: при создании — из сегментов, дописанные Id — WithBoundaryWeight.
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

    // Стабильный номер линии в логе прогона. Склейка получает новый номер; родителей помнит DimLineJournal.
    public int TraceId { get; init; }

    internal double Length => AlongMax - AlongMin;

    // Периметр собирается без сегментов комнаты.
    internal bool IsPerimeter => Segments.Count == 0;

    public RoomBoundarySegment Dominant => ResolveDominant(Segments);
    public IReadOnlyList<RoomRef> Rooms => IsPerimeter ? [] : ResolveRooms(Segments, Dominant);

    // Id вне сегментов: цели дотягивания, Id, забранные на Встречных, и пробник угла.
    internal IReadOnlyList<ElementId> AdoptedBoundaryElementIds { get; init; } = [];

    // Почему Id попал в AdoptedBoundaryElementIds. В логе размера сегмент перекрывает эту подпись.
    internal IReadOnlyDictionary<long, string> AdoptedWhy { get; init; } = _emptyAdoptedWhy;

    internal static readonly IReadOnlyDictionary<long, string> _emptyAdoptedWhy = new Dictionary<long, string>();

    internal HashSet<ElementId> BoundaryElementIds
        => [.. Segments.Select(static segment => segment.BoundaryElementId)
            .Concat(AdoptedBoundaryElementIds)
            .Where(static id => id != ElementId.InvalidElementId)];

    // Комната: вес линии уже учитывает её сегменты и по ним не пересчитывается — только Id, которые шаг дописал,
    // разбором стены. Веса сводит BoundaryWeightExtensions.Combine.
    // При равенстве у периметра остаётся PerimeterHostId, иначе меньший Id.
    internal DimLine WithBoundaryWeight(View view)
    {
        var known = new HashSet<long>();
        BoundaryWeight best = BoundaryWeight.Invisible;
        long host = 0;
        bool chosen = false;
        if (!IsPerimeter)
        {
            Take(Weight, 0);
        }

        foreach (RoomBoundarySegment segment in Segments)
        {
            if (segment.BoundaryElementId != ElementId.InvalidElementId)
            {
                known.Add(ElementIdHelper.GetRaw(segment.BoundaryElementId));
            }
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
            BoundaryWeight combined = chosen ? best.Combine(weight) : weight;
            if (!chosen || combined != best)
            {
                chosen = true;
                best = combined;
                host = raw;
                return;
            }

            if (weight == best && raw != 0 && (host == 0 || raw == PerimeterHostId || (host != PerimeterHostId && raw < host)))
            {
                host = raw;
            }
        }
    }

    internal RoomLineCornerJoin.AxisSpan Span => new(Direction, ShiftNormal, AlongMin, AlongMax, PerpOffset);

    // Ось этой линии в базисе frame: along-интервал и поперечный отступ.
    internal (double AlongMin, double AlongMax, double PerpOffset) ProjectInto(DimLine frame)
        => SegmentMergePredicate.ProjectInto(
            frame.Direction, frame.ShiftNormal, Direction, ShiftNormal, AlongMin, AlongMax, PerpOffset);

    internal bool ParallelTo(DimLine other) => VectorHelper.IsParallel(Direction, other.Direction);

    internal bool SameShift(DimLine other) => VectorHelper.AreCoDirectional(ShiftNormal, other.ShiftNormal);

    // Нормали сдвига смотрят друг на друга. Ноль и совпадение — не пара.
    internal bool Faces(DimLine other) => ShiftNormal.DotProduct(other.ShiftNormal) < 0;

    // |Δperp| в базисе frame, целые мм. Рама задаёт, кто проецируется: у склейки — короткая в длинную, у покрывающей — внутренняя в неё.
    internal double PerpGapMm(DimLine frame)
    {
        (_, _, double projected) = ProjectInto(frame);
        return UnitManager.FootToWholeMm(Math.Abs(projected - frame.PerpOffset));
    }

    internal DimLine WithAdoptedBoundaryElementIds(HashSet<ElementId> otherIds, string why)
    {
        HashSet<ElementId> own = BoundaryElementIds;
        var adopted = new List<ElementId>(AdoptedBoundaryElementIds);
        Dictionary<long, string>? reasons = null;
        foreach (ElementId id in otherIds)
        {
            if (!own.Add(id))
            {
                continue;
            }

            adopted.Add(id);
            if (reasons is null)
            {
                reasons = new Dictionary<long, string>();
                foreach (KeyValuePair<long, string> pair in AdoptedWhy)
                {
                    reasons.Add(pair.Key, pair.Value);
                }
            }

            reasons[ElementIdHelper.GetRaw(id)] = why;
        }

        return reasons is null
            ? this
            : this with { AdoptedBoundaryElementIds = adopted, AdoptedWhy = reasons };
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

    // Первая подпись побеждает. Id без своей причины в логе размера — «?».
    internal static Dictionary<long, string> UnionAdoptedWhy(IReadOnlyList<DimLine> lines)
    {
        var why = new Dictionary<long, string>();
        foreach (DimLine line in lines)
        {
            foreach (KeyValuePair<long, string> pair in line.AdoptedWhy)
            {
                if (!why.ContainsKey(pair.Key))
                {
                    why.Add(pair.Key, pair.Value);
                }
            }
        }

        return why;
    }

    internal static long[] UnionDimensionElementIds(IReadOnlyList<DimLine> lines)
        => [.. lines.SelectMany(static line => line.DimensionElementIds).Distinct().OrderBy(static id => id)];

    internal Line? RebuildGeometry(double alongMin, double alongMax, double perpOffset)
        => Geometry is not Line geometry
            ? null
            : CanonicalLineBuilder.Build(Direction, ShiftNormal, alongMin, alongMax, perpOffset, geometry.GetEndPoint(0).Z);

    // References — число граней-свидетелей размера этой линии (PlanLineDimensioner.CollectReferences).
    internal DimLineScore ScoreOf(int references) => new(
        WallGapMm,
        references,
        UnitManager.FootToWholeMm(Length),
        Rooms.Count == 0 ? 0 : Rooms.Min(static room => room.IsoperimetricAreaFtSq));

    internal Line RequireGeometry()
        => Geometry
           ?? throw new InvalidOperationException("Perimeter DimLine must keep Geometry from CreateBound/CreateOffset.");

    internal Line? TryToLine(double cutZ)
    {
        double span = Length;
        return span < 1e-9
            ? null
            : CanonicalLineBuilder.Build(Direction, ShiftNormal, AlongMin, AlongMax, PerpOffset, cutZ);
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
