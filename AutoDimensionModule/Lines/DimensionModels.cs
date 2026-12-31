using Autodesk.Revit.DB;
using AutoDimensionModule.Dimensions;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Rooms;
using AutoDimensionModule.Selection;
using AutoDimensionModule.Walls;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Lines;

internal readonly record struct FaceKey(long HostId, double X, double Y, double Z);

internal readonly record struct RoomRef(ElementId Id, double IsoperimetricAreaFtSq)
{
    // Центроид внешнего контура в плане; null — неизвестен (Rooms у разных помещений тогда без поправки на расстояние).
    public XYZ? Center { get; init; }

    internal XYZ? CenterWithHoles { get; init; }

    internal XYZ? DirectionCenter => CenterWithHoles ?? Center;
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

    // Вес и причина каждого элемента списка (голоса): пишутся при создании и склейках, дополняются при пересчёте.
    internal IReadOnlyDictionary<long, BoundaryWeightVote> ElementWeights { get; init; } = _emptyVotes;

    public IReadOnlyList<long> DimensionElementIds { get; init; } = Array.Empty<long>();

    // Keep the two sets of hosts, not the parent lines, when a later merge or placement can move their axis.
    internal readonly record struct OpposingWalls(HashSet<long> Frame, HashSet<long> Item);

    internal OpposingWalls[] OpposingParents { get; init; } = [];

    internal OpposingWalls[] MergeOpposingParents(DimLine other, IEnumerable<long>? transferred = null)
    {
        if (!HasOpposingShift(other))
        {
            return other.OpposingParents.Length == 0 ? OpposingParents : [.. OpposingParents, .. other.OpposingParents];
        }

        OpposingWalls pair = transferred is null
            ? new(MergeHostIds, other.MergeHostIds)
            : new(BoundaryRawIds, [.. transferred]);
        return [.. OpposingParents, .. other.OpposingParents, pair];
    }

    internal HashSet<long> MergeHostIds
    {
        get
        {
            HashSet<long> ids = BoundaryRawIds;
            ids.UnionWith(DimensionElementIds);
            return ids;
        }
    }

    public int WallAxisGapMm { get; init; }

    internal int ScoreGapMm { get; init; }

    internal double? OwnWall { get; init; }

    internal IReadOnlyList<double>? WallAxes { get; init; }

    public int TraceId { get; init; }

    internal int DuplicateFaces { get; init; }

    internal IReadOnlyList<int> DuplicateWith { get; init; } = [];

    internal IReadOnlyList<string> CrossingFaceReferences { get; init; } = [];
    internal IReadOnlyList<string> CornerFaceReferences { get; init; } = [];

    // Инвариант «оценённая линия ⇒ источники границ разрешены»: методы ниже, меняющие идентификаторы границ, голоса или вес,
    // сбрасывают Score — оценка по чужим источникам невыполнима, EnsureScored пересчитает её на следующей границе.
    // Исключения, работающие после оценки: WithCrossingWalls и DimensionReferenceSelection.AdoptDuplicateIds.
    internal DimLineScore? Score { get; init; }

    internal IReadOnlyList<double> ReferenceAlongFt { get; init; } = [];

    // Элемент и вес каждой грани из ReferenceAlongFt в том же порядке; пусто, если неизвестны.
    internal IReadOnlyList<FaceDuplicates.Owner> ReferenceOwners { get; init; } = [];

    internal IReadOnlyList<FaceKey> ReferenceFaces { get; init; } = [];

    // Stable keys of the faces the line is dimensioned on, in chain order; the Revit references live in the run's FaceTable.
    internal IReadOnlyList<string> ReferenceKeys { get; init; } = [];

    // Stable keys of faces DimStep.Dimensions removed from this line; its pairing still counts them as coinciding faces.
    internal IReadOnlyList<string> RemovedReferenceKeys { get; init; } = [];

    // Why candidate hosts of this line have no face (host Id -> reason); diagnostics only.
    internal IReadOnlyDictionary<long, string> ReferenceMiss { get; init; } = NoMiss;

    private static readonly Dictionary<long, string> NoMiss = [];

    internal string? Oppose { get; init; }

    internal string OffsetWhy { get; init; } = string.Empty;

    internal double Length => AlongMax - AlongMin;

    public XYZ CenterPoint => (Direction * ((AlongMin + AlongMax) / 2.0)) + (ShiftNormal * PerpOffset);

    internal bool MeetsMinimumLength => Weight != BoundaryWeight.Invisible
        && UnitManager.FootToWholeMm(Length) >= Weight.GetMinLengthMm();

    internal bool IsPerimeter { get; init; } = Rooms.Count == 0;

    internal IReadOnlyList<AxisSpan> RoomlessSpans { get; init; } = [];

    internal IReadOnlyList<RoomRef> EnteredRooms { get; init; } = [];

    internal IReadOnlyList<ElementId> OwnBoundaryElementIds { get; init; } = [];

    internal bool PerpendicularOnly { get; init; }

    internal XYZ? BuildingCenter { get; init; }

    internal int ShiftScore => ShiftDirectionScore(
        FindLargestRoomWithCenter()?.DirectionCenter ?? BuildingCenter, ShiftNormal, PerpOffset);

    private RoomRef? FindLargestRoomWithCenter()
    {
        RoomRef? largest = null;
        foreach (RoomRef room in Rooms)
        {
            if (room.DirectionCenter is null || RoomIsoperimetricArea.Classify(UnitManager.FootSqToMeterSq(room.IsoperimetricAreaFtSq)) != RoomSize.Large)
            {
                continue;
            }

            if (largest is not RoomRef current || room.IsoperimetricAreaFtSq > current.IsoperimetricAreaFtSq
                || (room.IsoperimetricAreaFtSq == current.IsoperimetricAreaFtSq
                    && ElementIdHelper.GetRaw(room.Id) < ElementIdHelper.GetRaw(current.Id)))
            {
                largest = room;
            }
        }

        return largest;
    }

    internal IReadOnlyDictionary<long, string> Adopted { get; init; } = _emptyAdopted;

    private static readonly IReadOnlyDictionary<long, string> _emptyAdopted = new Dictionary<long, string>();

    private static readonly IReadOnlyDictionary<long, BoundaryWeightVote> _emptyVotes = new Dictionary<long, BoundaryWeightVote>();

    internal HashSet<ElementId> BoundaryElementIds
        => [.. OwnBoundaryElementIds
            .Concat(Adopted.Keys.Select(ElementIdHelper.Create))
            .Where(static id => id != ElementId.InvalidElementId)];

    internal HashSet<long> BoundaryRawIds
        => [.. OwnBoundaryElementIds.Select(ElementIdHelper.GetRaw), .. Adopted.Keys];

    // Вес линии: голосование всех элементов списка, везде одинаково (Docs/AutoDimension-Model.md, «Вес грани»).
    internal DimLine WithBoundaryWeight(View view)
    {
        var votes = new Dictionary<long, BoundaryWeightVote>(ElementWeights.Count);
        foreach (KeyValuePair<long, BoundaryWeightVote> pair in ElementWeights)
        {
            votes.Add(pair.Key, pair.Value);
        }
        foreach (long raw in BoundaryRawIds)
        {
            if (votes.ContainsKey(raw))
            {
                continue;
            }

            Element? element = view.Document.GetElement(ElementIdHelper.Create(raw));
            if (element is Grid)
            {
                continue;
            }

            (BoundaryWeight weight, string reason) = BoundaryWeightResolver.ResolveWeightWithReason(element, view);
            votes[raw] = new BoundaryWeightVote(weight, reason);
        }

        (BoundaryWeight Weight, long HostId, string Why)? elected = BoundaryWeightExtensions.ElectLineWeight(votes, HostId);
        return elected is not { } selected || (selected.Weight == Weight && selected.HostId == HostId
                && selected.Why == WeightWhy && votes.Count == ElementWeights.Count)
            ? this
            : this with { Weight = selected.Weight, HostId = selected.HostId, WeightWhy = selected.Why, ElementWeights = votes, Score = null };
    }

    internal AxisSpan Span => new(Direction, ShiftNormal, AlongMin, AlongMax, PerpOffset);

    internal (double AlongMin, double AlongMax, double PerpOffset) ProjectInto(DimLine frame)
        => SegmentMergePredicate.ProjectInto(
            frame.Direction, frame.ShiftNormal, Direction, ShiftNormal, AlongMin, AlongMax, PerpOffset);

    internal DimLine ExtendToCover(DimLine other)
    {
        (double min, double max, _) = other.ProjectInto(this);
        return this with { AlongMin = Math.Min(AlongMin, min), AlongMax = Math.Max(AlongMax, max) };
    }

    // Face positions given from this line's start (mm), re-expressed along another direction (mm).
    internal double[] ProjectFacePositionsMm(double[] fromStartMm, XYZ axis)
        => [.. fromStartMm.Select(mm => ProjectFacePositionMm(mm, axis))];

    internal double ProjectFacePositionMm(double fromStartMm, XYZ axis)
        => UnitManager.FootToMm(
            (AlongMin + UnitManager.MmToFoot(fromStartMm)) * Direction.DotProduct(axis)
            + PerpOffset * ShiftNormal.DotProduct(axis));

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

    internal DimLine KeepBoundaryIds(Func<long, bool> keep)
    {
        ElementId[] ownKept = [.. OwnBoundaryElementIds.Where(id => keep(ElementIdHelper.GetRaw(id)))];
        var adopted = Adopted.Where(pair => keep(pair.Key)).ToDictionary(static pair => pair.Key, static pair => pair.Value);
        var votes = ElementWeights.Where(pair => keep(pair.Key)).ToDictionary(static pair => pair.Key, static pair => pair.Value);
        if (ownKept.Length == OwnBoundaryElementIds.Count && adopted.Count == Adopted.Count && votes.Count == ElementWeights.Count)
        {
            return this;
        }

        return this with { OwnBoundaryElementIds = ownKept, Adopted = adopted, ElementWeights = votes, Score = null };
    }

    // Пересекающие стены только добавляют грани уже оценённой линии, голоса и вес прежние: Score остаётся, выбор граней обновит в нём плотность.
    internal DimLine WithCrossingWalls(IEnumerable<long> crossings, IReadOnlyDictionary<long, XYZ> wallDirections)
    {
        DimLine adopted = WithAdopted(crossings.Where(id => wallDirections.TryGetValue(id, out XYZ? axis)
            && LineDimensionWitness.ClassifyHostDirection(Direction, axis) == WitnessHost.Crossing)
            .Select(ElementIdHelper.Create), "crossing");
        return ReferenceEquals(adopted, this) ? this : adopted with { Score = Score };
    }

    internal DimLine WithPerpendicularWallsOnly(Func<long, XYZ[]> axesOf)
        => KeepBoundaryIds(raw => IsPerpendicularOrAxisless(axesOf(raw)));

    internal DimLine WithoutParallelWalls(ILookup<long, PlanWallAxes.Axis> own)
        => PerpendicularOnly ? WithPerpendicularWallsOnly(raw => GetParallelAxisDirections(own[raw])) : this;

    internal DimLine WithoutFarAuxiliaryWalls(ILookup<long, PlanWallAxes.Axis> own)
    {
        bool Keep(long raw) => !PlanWallAxes.IsFarAuxiliaryHost(own, raw, this);
        DimLine kept = KeepBoundaryIds(Keep);
        if (kept.DimensionElementIds.Count == 0)
        {
            return kept;
        }

        long[] keptDimIds = [.. kept.DimensionElementIds.Where(Keep)];
        return keptDimIds.Length == kept.DimensionElementIds.Count
            ? kept
            : kept with { DimensionElementIds = keptDimIds };
    }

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

        return adopted is null ? this : this with { Adopted = adopted, Score = null };
    }

    // The ids come with the donor's votes; on a conflict the receiver's own vote stays.
    internal DimLine WithAdoptedVotes(IEnumerable<long> ids, DimLine donor, string why)
    {
        long[] idList = [.. ids];
        DimLine adopted = WithAdopted(idList.Select(ElementIdHelper.Create), why);
        Dictionary<long, BoundaryWeightVote>? votes = null;
        foreach (long id in idList)
        {
            if (donor.ElementWeights.TryGetValue(id, out BoundaryWeightVote vote) && !adopted.ElementWeights.ContainsKey(id))
            {
                votes ??= adopted.ElementWeights.ToDictionary(static pair => pair.Key, static pair => pair.Value);
                votes[id] = vote;
            }
        }

        return votes is null ? adopted : adopted with { ElementWeights = votes };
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

    internal static Dictionary<long, BoundaryWeightVote> UnionVotes(IReadOnlyList<DimLine> lines)
    {
        var votes = new Dictionary<long, BoundaryWeightVote>();
        foreach (KeyValuePair<long, BoundaryWeightVote> pair in lines.SelectMany(static line => line.ElementWeights))
        {
            if (!votes.ContainsKey(pair.Key))
            {
                votes.Add(pair.Key, pair.Value);
            }
        }

        return votes;
    }

    private static bool IsValidElementId(ElementId id) => ElementIdHelper.GetRaw(id) > 0;

    internal static long[] UnionDimensionElementIds(IReadOnlyList<DimLine> lines)
        => [.. lines.SelectMany(static line => line.DimensionElementIds).Distinct().OrderBy(static id => id)];

    internal IEnumerable<AxisSpan> RetainedRoomlessSpans()
    {
        if (Rooms.Count == 0)
        {
            yield return Span;
            yield break;
        }

        foreach (AxisSpan span in RoomlessSpans)
        {
            (double min, double max, _) = SegmentMergePredicate.ProjectInto(
                Direction, ShiftNormal, span.Direction, span.ShiftNormal, span.AlongMin, span.AlongMax, span.PerpOffset);
            min = Math.Max(min, AlongMin);
            max = Math.Min(max, AlongMax);
            if (min < max)
            {
                yield return Span with { AlongMin = min, AlongMax = max };
            }
        }
    }

    internal DimLine WithScore(IReadOnlyList<double> alongMm, int collisionCount)
    {
        IReadOnlyList<RoomRef> scored = EnteredRooms.Count == 0 ? Rooms : DistinctRooms(Rooms.Concat(EnteredRooms));
        DimLineScore shares = DimLineScore.Calculate(
            ScoreGapMm,
            [.. scored.Select(static room => room.IsoperimetricAreaFtSq)],
            DimensionReferenceDensity.MeasureSpacing(alongMm),
            RetainedRoomlessSpans().Any());
        // shortcut: Crowding and LineCrossings from the last DimLineCrowding.Apply are kept, not re-measured; Apply again after the line set changes.
        var score = shares with
        {
            CollisionCount = collisionCount,
            OwnWall = OwnWall,
            Crowding = Score?.Crowding ?? 0,
            LineCrossings = Score?.LineCrossings ?? 0,
            OutlineHeightFt = Score?.OutlineHeightFt ?? 0,
            CrossingWalls = Score?.CrossingWalls ?? 0,
        };
        return this with { Score = score };
    }

    internal static List<RoomRef> UnionRooms(DimLine left, DimLine right)
        => DistinctRooms(left.Rooms.Concat(right.Rooms));

    internal static List<RoomRef> UnionEnteredRooms(DimLine left, DimLine right)
        => DistinctRooms(left.EnteredRooms.Concat(right.EnteredRooms));

    internal static IReadOnlyList<RoomRef> FilterRoomsForSpan(
        IReadOnlyList<RoomRef> rooms, AxisSpan span, IReadOnlyDictionary<long, RoomOutline>? outlines, bool keepWhenEmpty)
    {
        if (outlines is null || outlines.Count == 0 || rooms.Count == 0)
        {
            return rooms;
        }

        List<RoomRef> kept = [.. rooms.Where(room => !outlines.TryGetValue(ElementIdHelper.GetRaw(room.Id), out RoomOutline? outline) || outline.Intersects(span))];
        return kept.Count == 0 && keepWhenEmpty ? rooms : kept;
    }

    internal static int CompareShiftDirection(DimLine line, DimLine sibling)
        => sibling.ShiftScore.CompareTo(line.ShiftScore);

    private static int ShiftDirectionScore(XYZ? center, XYZ normal, double offset)
    {
        if (center is null)
        {
            return 0;
        }

        double value = center.X * normal.X + center.Y * normal.Y - offset;
        return Math.Abs(value) < SegmentMergePredicate.AlmostEqualTolerance ? 0 : Math.Sign(value);
    }

    internal static List<RoomRef> DistinctRooms(IEnumerable<RoomRef> rooms)
    {
        var seen = new HashSet<long>();
        return [.. rooms.Where(room => seen.Add(ElementIdHelper.GetRaw(room.Id)))];
    }

    internal Line? TryToLine(double cutZ, double minLength)
    {
        double span = Length;
        return span < minLength ? null
            : CanonicalLineBuilder.Build(Direction, ShiftNormal, AlongMin, AlongMax, PerpOffset, cutZ);
    }
}
