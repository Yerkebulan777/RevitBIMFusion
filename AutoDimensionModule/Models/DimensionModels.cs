using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Services;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Models;

internal readonly record struct FaceKey(long HostId, double X, double Y, double Z);

internal readonly record struct RoomRef(ElementId Id, double IsoperimetricAreaFtSq, XYZ Center)
{
    public double ShapeComplexity { get; init; }
}

internal sealed record DimLine(
    XYZ Direction,
    XYZ ShiftNormal,
    double AlongMin,
    double AlongMax,
    double PerpOffset,
    IReadOnlyList<RoomRef> Rooms)
{
    public BoundaryWeight Weight { get; init; }

    public long HostId { get; init; }

    public string WeightWhy { get; init; } = string.Empty;

    public IReadOnlyList<long> DimensionElementIds { get; init; } = Array.Empty<long>();

    public int WallAxisGapMm { get; init; }

    internal int ScoreGapMm { get; init; }

    internal double? OwnWall { get; init; }

    internal IReadOnlyList<double>? WallAxes { get; init; }

    public int TraceId { get; init; }

    internal int DuplicateFaces { get; init; }

    internal int ReferenceFaceCount { get; init; }

    internal IReadOnlyList<int> DuplicateWith { get; init; } = [];

    internal IReadOnlyList<string> CrossingFaceReferences { get; init; } = [];
    internal IReadOnlyList<string> CornerFaceReferences { get; init; } = [];

    internal bool AllFacesDuplicated => DuplicateFaces > 0 && DuplicateFaces == ReferenceFaceCount;

    internal DimLineScore? Score { get; init; }

    internal IReadOnlyList<double> ReferenceAlongFt { get; init; } = [];

    internal IReadOnlyList<FaceKey> ReferenceFaces { get; init; } = [];

    internal IReadOnlyList<Services.TextLayout.LabelQuad> TextForecast { get; init; } = [];

    internal PairTextPacking.Result? TextPacking { get; init; }

    internal string? Oppose { get; init; }

    internal string OffsetWhy { get; init; } = string.Empty;

    internal double Length => AlongMax - AlongMin;

    internal bool MeetsMinimumLength => Weight != BoundaryWeight.Invisible
        && UnitManager.FootToWholeMm(Length) >= Weight.GetMinLengthMm(DimLineLogText.IsCardinal(Direction));

    internal double? CalculateMeanIsoperimetricAreaFtSq()
        => Rooms.Count == 0 ? null : Rooms.Average(static room => room.IsoperimetricAreaFtSq);

    internal bool IsPerimeter => Rooms.Count == 0;

    internal IReadOnlyList<RoomRef> EnteredRooms { get; init; } = [];

    internal IReadOnlyList<Line> Chords { get; init; } = [];

    internal IReadOnlyList<ElementId> OwnBoundaryElementIds { get; init; } = [];

    internal bool PerpendicularOnly { get; init; }

    internal IReadOnlyList<long> StrippedIds { get; init; } = [];

    internal IReadOnlyDictionary<long, string> Adopted { get; init; } = _emptyAdopted;

    private static readonly IReadOnlyDictionary<long, string> _emptyAdopted = new Dictionary<long, string>();

    internal HashSet<ElementId> BoundaryElementIds
        => [.. OwnBoundaryElementIds
            .Concat(Adopted.Keys.Select(ElementIdHelper.Create))
            .Where(static id => id != ElementId.InvalidElementId)];

    internal HashSet<long> BoundaryRawIds
        => [.. OwnBoundaryElementIds.Select(ElementIdHelper.GetRaw), .. Adopted.Keys];

    internal DimLine WithBoundaryWeight(View view)
    {
        var known = new HashSet<long>(OwnBoundaryElementIds.Select(ElementIdHelper.GetRaw));
        BoundaryWeightSelection? selection = IsPerimeter ? null : new(Weight, HostId, WeightWhy);
        foreach (long raw in Adopted.Keys)
        {
            if (!known.Add(raw))
            {
                continue;
            }

            Element? element = view.Document.GetElement(ElementIdHelper.Create(raw));
            if (element is Grid)
            {
                continue;
            }

            (BoundaryWeight weight, string reason) = BoundaryWeightResolver.ResolveWeightWithReason(element, view);
            var candidate = new BoundaryWeightSelection(weight, raw, reason);
            selection = BoundaryWeightSelection.ChoosePreferredBoundary(selection, candidate, HostId);
        }

        return selection is not { } selected || (Weight == selected.Weight && HostId == selected.HostId && WeightWhy == selected.Why)
            ? this
            : this with { Weight = selected.Weight, HostId = selected.HostId, WeightWhy = selected.Why };
    }

    internal RoomLineCornerJoin.AxisSpan Span => new(Direction, ShiftNormal, AlongMin, AlongMax, PerpOffset);

    internal (double AlongMin, double AlongMax, double PerpOffset) ProjectInto(DimLine frame)
        => SegmentMergePredicate.ProjectInto(
            frame.Direction, frame.ShiftNormal, Direction, ShiftNormal, AlongMin, AlongMax, PerpOffset);

    internal bool HasOpposingShift(DimLine other) => ShiftNormal.DotProduct(other.ShiftNormal) < 0;

    internal DimLine WithWallAxis(IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        if (WallAxes is not null)
        {
            return this;
        }

        double? axis = PlanWallAxes.FindNearestParallelAxisOffset(Span, walls);
        return this with { WallAxes = axis is double value ? [value] : [] };
    }

    internal DimLine WithWallAxisGap(IReadOnlyList<PlanWallAxes.Axis> walls)
        => this with
        {
            WallAxisGapMm = PlanWallAxes.MeasureAxisGapMm(Span, walls),
            ScoreGapMm = PlanWallAxes.MeasureFaceGapMm(Span, walls),
        };

    internal DimLine KeepBoundaryIds(Func<long, bool> keep)
    {
        ElementId[] ownKept = [.. OwnBoundaryElementIds.Where(id => keep(ElementIdHelper.GetRaw(id)))];
        var adopted = Adopted.Where(pair => keep(pair.Key)).ToDictionary(static pair => pair.Key, static pair => pair.Value);
        if (ownKept.Length == OwnBoundaryElementIds.Count && adopted.Count == Adopted.Count)
        {
            return this;
        }

        long[] removed = [.. OwnBoundaryElementIds.Select(ElementIdHelper.GetRaw).Concat(Adopted.Keys).Where(raw => !keep(raw))];
        return this with { OwnBoundaryElementIds = ownKept, Adopted = adopted, StrippedIds = [.. StrippedIds.Union(removed)] };
    }

    internal DimLine WithPerpendicularWallsOnly(Func<long, XYZ[]> axesOf)
        => KeepBoundaryIds(raw => IsPerpendicularOrAxisless(axesOf(raw)));

    internal DimLine WithoutParallelWalls(ILookup<long, PlanWallAxes.Axis> own)
        => PerpendicularOnly ? WithPerpendicularWallsOnly(raw => GetParallelAxisDirections(own[raw])) : this;

    private bool IsPerpendicularOrAxisless(XYZ[] axes)
        => axes.Length == 0 || axes.Any(axis => SegmentMergePredicate.ArePerpendicular(Direction, axis));

    private static XYZ[] GetParallelAxisDirections(IEnumerable<PlanWallAxes.Axis> axes)
    {
        XYZ[] directions = [.. axes.Select(static axis => axis.Direction)];
        return directions.All(direction => VectorHelper.IsParallel(directions[0], direction)) ? directions : [];
    }

    internal DimLine WithAdopted(IEnumerable<ElementId> ids, string why)
    {
        HashSet<ElementId> known = BoundaryElementIds;
        Dictionary<long, string>? adopted = null;
        foreach (ElementId id in ids)
        {
            if (IsValidElementId(id) && known.Add(id))
            {
                adopted ??= Adopted.ToDictionary(static pair => pair.Key, static pair => pair.Value);
                adopted[ElementIdHelper.GetRaw(id)] = why;
            }
        }

        return adopted is null ? this : this with { Adopted = adopted };
    }

    internal static Dictionary<long, string> UnionAdopted(IReadOnlyList<DimLine> lines)
    {
        var adopted = new Dictionary<long, string>();

        IEnumerable<KeyValuePair<long, string>> witnesses = UnionDimensionElementIds(lines).Select(static raw => new KeyValuePair<long, string>(raw, string.Empty));

        foreach (KeyValuePair<long, string> pair in lines.SelectMany(static line => line.Adopted).Concat(witnesses))
        {
            if (pair.Key > 0 && !adopted.ContainsKey(pair.Key))
            {
                adopted.Add(pair.Key, pair.Value);
            }
        }

        return adopted;
    }

    private static bool IsValidElementId(ElementId id) => ElementIdHelper.GetRaw(id) > 0;

    internal static long[] UnionDimensionElementIds(IReadOnlyList<DimLine> lines)
        => [.. lines.SelectMany(static line => line.DimensionElementIds).Distinct().OrderBy(static id => id)];

    internal DimLine WithScore(IReadOnlyList<double> alongMm, int collisionCount)
    {
        IReadOnlyList<RoomRef> scored = EnteredRooms.Count == 0 ? Rooms : DistinctRooms(Rooms.Concat(EnteredRooms));
        // shortcut: Crowding and LineCrossings from the last DimLineCrowding.Apply are kept, not re-measured; Apply again after the line set changes.
        var score = DimLineScore.Calculate(
            ScoreGapMm,
            scored.Count == 0 ? null : scored.Average(static room => room.IsoperimetricAreaFtSq),
            scored.Count == 0 ? DimLineScore.Neutral : scored.Average(room => DimLineScore.CalculateCenterShare(CalculateCenterGapMm(room.Center))),
            DimensionReferenceDensity.MeasureSpacing(alongMm)) with { CollisionCount = collisionCount, OwnWall = OwnWall, Crowding = Score?.Crowding ?? 0, LineCrossings = Score?.LineCrossings ?? 0 };
        return this with { Score = score };
    }

    internal static List<RoomRef> UnionRooms(DimLine left, DimLine right)
    {
        var seen = new HashSet<long>();
        var rooms = new List<RoomRef>();
        AddUniqueRooms(left);
        AddUniqueRooms(right);
        return rooms;

        void AddUniqueRooms(DimLine line)
        {
            foreach (RoomRef room in line.Rooms)
            {
                if (seen.Add(ElementIdHelper.GetRaw(room.Id)))
                {
                    rooms.Add(room);
                }
            }
        }
    }

    internal static List<RoomRef> UnionEnteredRooms(DimLine left, DimLine right)
        => DistinctRooms(left.EnteredRooms.Concat(right.EnteredRooms));

    internal static int CompareShiftDirection(DimLine line, DimLine sibling)
        => CompareShiftDirection(line.ShiftNormal, sibling.ShiftNormal);

    internal static int CompareShiftDirection(XYZ line, XYZ sibling)
    {
        double difference = (sibling.Y - sibling.X) - (line.Y - line.X);
        return Math.Abs(difference) < SegmentMergePredicate.AlmostEqualTolerance ? 0 : Math.Sign(difference);
    }

    internal static int CompareTieBreak(DimLine line, DimLine sibling)
    {
        int byDirection = CompareShiftDirection(line, sibling);
        return byDirection != 0 ? byDirection : line.TraceId.CompareTo(sibling.TraceId);
    }

    private static List<RoomRef> DistinctRooms(IEnumerable<RoomRef> rooms)
    {
        var seen = new HashSet<long>();
        return [.. rooms.Where(room => seen.Add(ElementIdHelper.GetRaw(room.Id)))];
    }

    private double CalculateCenterGapMm(XYZ center) => UnitManager.FootToWholeMm(Math.Abs(center.DotProduct(ShiftNormal) - PerpOffset));

    internal Line? TryToLine(double cutZ, double minLength)
    {
        double span = Length;
        return span < minLength ? null
            : CanonicalLineBuilder.Build(Direction, ShiftNormal, AlongMin, AlongMax, PerpOffset, cutZ);
    }
}
