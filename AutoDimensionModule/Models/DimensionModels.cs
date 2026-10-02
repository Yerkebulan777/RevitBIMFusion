using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Models;

// Снимок без сырой S: offset/фильтр читают только IsoperimetricAreaFtSq.
internal readonly record struct RoomRef(ElementId Id, double IsoperimetricAreaFtSq);

// Куда линия отодвигается от грани: комната — внутрь, периметр — наружу здания.
// PerpOffset растёт вдоль неё. Совпадение векторов — «в одну сторону», больший PerpOffset — «дальше».
// Rooms пусты — периметр. Первая комната — та, из чьей хорды линия выросла (у склейки — рамы).
internal sealed record DimLine(
    XYZ Direction,
    XYZ ShiftNormal,
    double AlongMin,
    double AlongMax,
    double PerpOffset,
    IReadOnlyList<RoomRef> Rooms)
{
    // При создании — из частей хорды; дописанные Id меняет WithBoundaryWeight.
    public BoundaryWeight Weight { get; init; }

    // Элемент веса линии и причина веса — для лога. 0 — без хоста (замыкание периметра, часть без Id).
    public long HostId { get; init; }

    public string WeightWhy { get; init; } = string.Empty;

    // BoundId и пробник угла ∪ Outline-полоса. До привязки пусто.
    public IReadOnlyList<long> DimensionElementIds { get; init; } = Array.Empty<long>();

    // Периметр: грань, затем отступ; после отступа ось совпадает с Geometry. Комнаты — null, чертёж через TryToLine.
    public Line? Geometry { get; init; }

    // Поперечный зазор до оси стены, целые мм. Нет стены по лучу — int.MaxValue.
    public int WallGapMm { get; init; }

    // Номер в логе прогона. Склейка получает новый; родителей помнит DimLineJournal.
    public int TraceId { get; init; }

    internal double Length => AlongMax - AlongMin;

    internal bool IsPerimeter => Rooms.Count == 0;

    // Finish-хорды комнат, из которых линия выросла: по их концам Attach ищет углы. У периметра пусто.
    internal IReadOnlyList<Line> Chords { get; init; } = [];

    // Id частей хорды. Их вес уже в Weight (проём знает только сбор), WithBoundaryWeight их не переразрешает.
    internal IReadOnlyList<ElementId> OwnBoundaryElementIds { get; init; } = [];

    // Принятый Id → причина для лога размера (`reach`, `corner`, `contour`, `probe`, `opposite`; пусто — «?»).
    // Не свои: цели дотягивания, Id Встречных, пробник угла; у периметра — все. Порядок — порядок приёма.
    internal IReadOnlyDictionary<long, string> Adopted { get; init; } = _emptyAdopted;

    private static readonly IReadOnlyDictionary<long, string> _emptyAdopted = new Dictionary<long, string>();

    internal HashSet<ElementId> BoundaryElementIds
        => [.. OwnBoundaryElementIds
            .Concat(Adopted.Keys.Select(ElementIdHelper.Create))
            .Where(static id => id != ElementId.InvalidElementId)];

    // Свои Id не переразрешаются. Комната начинает со своего веса, периметр — только с Id.
    // При равенстве остаётся прежний HostId, иначе меньший Id.
    internal DimLine WithBoundaryWeight(View view)
    {
        var known = new HashSet<long>(OwnBoundaryElementIds.Select(ElementIdHelper.GetRaw));
        bool chosen = !IsPerimeter;
        BoundaryWeight best = Weight;
        long host = chosen ? HostId : 0;
        string why = chosen ? WeightWhy : string.Empty;
        foreach (long raw in Adopted.Keys)
        {
            if (!known.Add(raw))
            {
                continue;
            }

            (BoundaryWeight weight, string reason) = BoundaryWeightResolver.ResolveWithWhy(view.Document.GetElement(ElementIdHelper.Create(raw)), view);
            BoundaryWeight combined = chosen ? best.Combine(weight) : weight;
            if (!chosen || combined != best
                || (weight == best && (host == 0 || raw == HostId || (host != HostId && raw < host))))
            {
                chosen = true;
                best = combined;
                host = raw;
                why = reason;
            }
        }

        return !chosen || (Weight == best && HostId == host && WeightWhy == why)
            ? this
            : this with { Weight = best, HostId = host, WeightWhy = why };
    }

    internal RoomLineCornerJoin.AxisSpan Span => new(Direction, ShiftNormal, AlongMin, AlongMax, PerpOffset);

    internal (double AlongMin, double AlongMax, double PerpOffset) ProjectInto(DimLine frame)
        => SegmentMergePredicate.ProjectInto(
            frame.Direction, frame.ShiftNormal, Direction, ShiftNormal, AlongMin, AlongMax, PerpOffset);

    // Скалярное произведение < 0. Ноль и совпадение — не пара.
    internal bool ShiftOpposes(DimLine other) => ShiftNormal.DotProduct(other.ShiftNormal) < 0;

    // |Δperp| в базисе frame, целые мм. Рама задаёт, кто проецируется.
    internal double PerpGapMm(DimLine frame)
    {
        (_, _, double projected) = ProjectInto(frame);
        return UnitManager.FootToWholeMm(Math.Abs(projected - frame.PerpOffset));
    }

    // Свои и уже принятые Id не дописываются.
    internal DimLine WithAdopted(IEnumerable<ElementId> ids, string why)
    {
        HashSet<ElementId> known = BoundaryElementIds;
        Dictionary<long, string>? adopted = null;
        foreach (ElementId id in ids)
        {
            if (Accepts(id) && known.Add(id))
            {
                adopted ??= Adopted.ToDictionary(static pair => pair.Key, static pair => pair.Value);
                adopted[ElementIdHelper.GetRaw(id)] = why;
            }
        }

        return adopted is null ? this : this with { Adopted = adopted };
    }

    // Склейка: принятые обеих, первая подпись побеждает. Свидетели (привязки периметра, дотягивание)
    // переживают склейку как принятые без причины: Attach комнат читает их отсюда.
    internal static Dictionary<long, string> UnionAdopted(IReadOnlyList<DimLine> lines)
    {
        var adopted = new Dictionary<long, string>();
        IEnumerable<KeyValuePair<long, string>> witnesses = UnionDimensionElementIds(lines)
            .Select(static raw => new KeyValuePair<long, string>(raw, string.Empty));
        foreach (KeyValuePair<long, string> pair in lines.SelectMany(static line => line.Adopted).Concat(witnesses))
        {
            if (pair.Key > 0 && !adopted.ContainsKey(pair.Key))
            {
                adopted.Add(pair.Key, pair.Value);
            }
        }

        return adopted;
    }

    private static bool Accepts(ElementId id) => ElementIdHelper.GetRaw(id) > 0;

    internal static long[] UnionDimensionElementIds(IReadOnlyList<DimLine> lines)
        => [.. lines.SelectMany(static line => line.DimensionElementIds).Distinct().OrderBy(static id => id)];

    internal Line? RebuildGeometry(double alongMin, double alongMax, double perpOffset)
        => Geometry is not Line geometry
            ? null
            : CanonicalLineBuilder.Build(Direction, ShiftNormal, alongMin, alongMax, perpOffset, geometry.GetEndPoint(0).Z);

    internal DimLineScore ScoreOf(int references) => DimLineScore.Of(
        WallGapMm,
        references,
        UnitManager.FootToWholeMm(Length),
        Rooms.Count > 0,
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
}
