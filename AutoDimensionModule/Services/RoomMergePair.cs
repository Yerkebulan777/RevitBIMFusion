using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal readonly record struct MergeFrame(DimLine Frame, DimLine Item, double ItemAlongMin, double ItemAlongMax, double ItemPerpOffset)
{
    public double AlongMin => Math.Min(Frame.AlongMin, ItemAlongMin);
    public double AlongMax => Math.Max(Frame.AlongMax, ItemAlongMax);
    public double AlongOverlap => Math.Min(Frame.AlongMax, ItemAlongMax) - Math.Max(Frame.AlongMin, ItemAlongMin);
    public double ItemLength => ItemAlongMax - ItemAlongMin;
    public double MidPerpOffset => (Frame.PerpOffset + ItemPerpOffset) / 2.0;

    public double AxisPerp => Item.HasOpposingShift(Frame)
        ? MidPerpOffset
        : Math.Max(Frame.PerpOffset, ItemPerpOffset);

    public RoomLineCornerJoin.AxisSpan CreateSpanAtOffset(double perpOffset)
        => new(Frame.Direction, Frame.ShiftNormal, AlongMin, AlongMax, perpOffset);

    public RoomLineCornerJoin.AxisSpan ItemSpan
        => new(Frame.Direction, Frame.ShiftNormal, ItemAlongMin, ItemAlongMax, ItemPerpOffset);

    public bool AreParallelWithinGap(double perpMaxMm)
        => VectorHelper.IsParallel(Frame.Direction, Item.Direction)
            && UnitManager.WholeMmWithin(Frame.PerpOffset, ItemPerpOffset, perpMaxMm);

    public bool HaveSameShiftWithinGap(double perpMaxMm) => AreParallelWithinGap(perpMaxMm) && !Item.HasOpposingShift(Frame);

    public bool CoversItem(double slackMm)
        => CoversShortLine(Frame.AlongMin, Frame.AlongMax, ItemAlongMin, ItemAlongMax, slackMm);

    public bool HaveMatchingEnds(double slackMm)
        => CoversItem(slackMm) && CoversShortLine(ItemAlongMin, ItemAlongMax, Frame.AlongMin, Frame.AlongMax, slackMm);

    public bool AreAlongRangesConnected(double gapFt)
        => SegmentMergePredicate.AlongConnected(Frame.AlongMin, Frame.AlongMax, ItemAlongMin, ItemAlongMax, gapFt);

    // При равных длинах берём меньший зазор по двум осям, чтобы порядок пары не влиял на касание.
    public double EndsGapMm()
    {
        double gap = OppositeEndsGap(Frame, ItemAlongMin, ItemAlongMax);
        if (Frame.Length == Item.Length && PlanarMath.CrossZ(Frame.Direction, Item.Direction) != 0)
        {
            (double alongMin, double alongMax, _) = Frame.ProjectInto(Item);
            gap = Math.Min(gap, OppositeEndsGap(Item, alongMin, alongMax));
        }

        return UnitManager.FootToMm(gap);

        static double OppositeEndsGap(DimLine axis, double alongMin, double alongMax) =>
            Math.Min(Math.Abs(alongMin - axis.AlongMax), Math.Abs(axis.AlongMin - alongMax));
    }

    // Стык концов в пределах допуска: единый признак пары без общей грани для склейки (12) и фактора Common (11).
    public bool AreEndsMetMm(double toleranceMm) => EndsGapMm() <= toleranceMm + 1e-9;

    private static bool CoversShortLine(double wallMin, double wallMax, double shortAlongMin, double shortAlongMax, double slackMm)
    {
        double overlap = Math.Min(shortAlongMax, wallMax) - Math.Max(shortAlongMin, wallMin);
        return overlap > 0
            && UnitManager.FootToWholeMm(wallMin - shortAlongMin) <= slackMm
            && UnitManager.FootToWholeMm(shortAlongMax - wallMax) <= slackMm;
    }

    public static MergeFrame Create(DimLine left, DimLine right)
    {
        (DimLine frame, DimLine item) = right.Length > left.Length ? (right, left) : (left, right);
        (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = item.ProjectInto(frame);
        return new MergeFrame(frame, item, itemAlongMin, itemAlongMax, itemPerpOffset);
    }
}

internal readonly record struct ColumnCenter(long HostId, XYZ Point, double HalfX = 0, double HalfY = 0);

internal static class RoomMergePair
{
    internal const double InheritAxisNormalLengthMm = 1500;

    internal static IEnumerable<double> EnumeratePlanAxisOffsets(MergeFrame pair)
    {
        yield return pair.MidPerpOffset;
        double lower = Math.Min(pair.Frame.PerpOffset, pair.ItemPerpOffset);
        double upper = Math.Max(pair.Frame.PerpOffset, pair.ItemPerpOffset);
        if (upper - pair.MidPerpOffset > SegmentMergePredicate.AlmostEqualTolerance)
        {
            yield return upper;
            yield return lower;
        }
    }

    internal static bool IsExtraOffset(MergeFrame pair, double offset)
        => Math.Abs(offset - pair.MidPerpOffset) > SegmentMergePredicate.AlmostEqualTolerance
            && Math.Abs(offset - pair.Frame.PerpOffset) > SegmentMergePredicate.AlmostEqualTolerance
            && Math.Abs(offset - pair.ItemPerpOffset) > SegmentMergePredicate.AlmostEqualTolerance;

    // A fallback axis must be within reach of each wall independently, even after a front shift.
    internal readonly record struct WallRange(double Low, double High, double WallCentre)
    {
        // Null means no own walls. An empty intersection rules out every interior trial.
        internal static WallRange Empty => new(1, 0, 0);
        internal bool IsEmpty => Low > High;

        public bool Contains(double offset) => offset >= Low && offset <= High;

        public IEnumerable<double> Candidates()
        {
            if (IsEmpty)
            {
                yield break;
            }

            double middle = (Low + High) / 2;
            if (Contains(WallCentre) && Math.Abs(WallCentre - middle) > SegmentMergePredicate.AlmostEqualTolerance)
            {
                yield return WallCentre;
            }

            yield return middle;
            if (High <= Low)
            {
                yield break;
            }
            yield return Low;
            yield return High;
        }
    }

    internal static WallRange? FindWallRange(MergeFrame pair, ILookup<long, PlanWallAxes.Axis> own)
    {
        XYZ normal = pair.Frame.ShiftNormal;
        double limit = UnitManager.MmToFoot(DimensionThresholds.OwnWallMaxMm);
        double low = double.NegativeInfinity;
        double high = double.PositiveInfinity;
        foreach (long id in pair.Frame.MergeHostIds.Concat(pair.Item.MergeHostIds))
        {
            foreach (PlanWallAxes.Axis wall in own[id])
            {
                if (wall.IsAuxiliary)
                {
                    continue;
                }
                double a = wall.Start.DotProduct(normal);
                double b = a;
                if (!PlanWallAxes.IsParallelToLine(wall, normal))
                {
                    if (!SegmentMergePredicate.AreParallel(normal, wall.Direction))
                    {
                        continue;
                    }
                    b += wall.Direction.DotProduct(normal) * wall.Length;
                }

                low = Math.Max(low, Math.Min(a, b) - limit);
                high = Math.Min(high, Math.Max(a, b) + limit);
                if (low > high + SegmentMergePredicate.AlmostEqualTolerance)
                {
                    return WallRange.Empty;
                }
            }
        }

        if (double.IsInfinity(low))
        {
            return null;
        }

        // Never pull both parents away from their original strip to reach a distant wall.
        double centre = (low + high) / 2;
        low = Math.Max(low, Math.Min(pair.Frame.PerpOffset, pair.ItemPerpOffset));
        high = Math.Min(high, Math.Max(pair.Frame.PerpOffset, pair.ItemPerpOffset));
        return low > high + SegmentMergePredicate.AlmostEqualTolerance ? WallRange.Empty : new WallRange(low, Math.Max(low, high), centre);
    }

    internal static int CompareSmallRoomPriority(DimLine line, DimLine sibling)
    {
        double difference = sibling.Score!.Value.Total - line.Score!.Value.Total;
        int byScore = Math.Abs(difference) < DimensionThresholds.DimLineScoreTieShare ? 0 : Math.Sign(difference);
        if (byScore != 0)
        {
            return byScore;
        }

        return DimLine.CompareShiftDirection(line, sibling);
    }

    internal static (RoomLineCornerJoin.AxisSpan? Axis, bool Shifted, string Why) ChooseWallConstrainedAxis(
        MergeFrame pair,
        RoomLineCornerJoin.AxisSpan preferred,
        IReadOnlyList<PlanWallAxes.Axis> walls,
        ILookup<long, PlanWallAxes.Axis> own,
        string logSection = DimLineStyles.CrossMerge)
    {
        if (GetOwnWallRejectionReason(pair, preferred.PerpOffset, own, logSection) is string ownMiss)
        {
            return (null, false, ownMiss);
        }

        if (FindNearbyWallBlock(pair, preferred, walls) is not PlanWallAxes.ParallelWallBlock block)
        {
            return (preferred, false, string.Empty);
        }

        if (FindValidOriginalAxis(pair, walls, own, logSection) is RoomLineCornerJoin.AxisSpan onLine)
        {
            return (onLine, false, string.Empty);
        }

        (RoomLineCornerJoin.AxisSpan? shiftedAxis, string? shiftWhy) = TryShiftAwayFromWall(pair, block, walls, own, logSection: logSection);
        if (shiftedAxis is RoomLineCornerJoin.AxisSpan shifted)
        {
            return (shifted, true, string.Empty);
        }

        string text = DescribeNearbyWallBlock(block);
        return (null, false, shiftWhy is null ? text : text + ", shift " + shiftWhy);
    }

    internal static (RoomLineCornerJoin.AxisSpan? Axis, string? Why) TryShiftAwayFromWall(
        MergeFrame pair,
        PlanWallAxes.ParallelWallBlock block,
        IReadOnlyList<PlanWallAxes.Axis> walls,
        ILookup<long, PlanWallAxes.Axis> own,
        int? shiftSide = null,
        string logSection = DimLineStyles.CrossMerge)
    {
        if (UnitManager.FootToWholeMm(block.Gap) >= Math.Max(DimensionThresholds.RoomOffsetBaseRightOrBelowMm, DimensionThresholds.RoomOffsetBaseLeftOrAboveMm))
        {
            return (null, null);
        }

        double wallPerp = block.Wall.Start.DotProduct(pair.Frame.ShiftNormal);
        double frameMm = UnitManager.FootToWholeMm(PlanWallAxes.WallFaceGap(pair.Frame.PerpOffset, wallPerp, block.Wall.HalfWidth));
        double itemMm = UnitManager.FootToWholeMm(PlanWallAxes.WallFaceGap(pair.ItemPerpOffset, wallPerp, block.Wall.HalfWidth));
        bool frameNear = PlanWallAxes.FacesLine(pair.Frame.Span, block.Wall)
            && frameMm < DimensionThresholds.ResolveMergeAxisClearanceMm(pair.Frame.ShiftNormal.X, pair.Frame.ShiftNormal.Y, pair.Frame.PerpOffset, wallPerp);
        bool itemNear = PlanWallAxes.FacesLine(pair.ItemSpan, block.Wall)
            && itemMm < DimensionThresholds.ResolveMergeAxisClearanceMm(pair.Frame.ShiftNormal.X, pair.Frame.ShiftNormal.Y, pair.ItemPerpOffset, wallPerp);

        if (!(frameNear || itemNear))
        {
            return (null, null);
        }

        int side = shiftSide ?? (pair.Item.HasOpposingShift(pair.Frame)
            ? ChooseOpposingShiftSide(pair, walls)
            : pair.MidPerpOffset < wallPerp ? -1 : 1);
        // The axis lands on one side of the wall: keep the clearance required on that side past the wall face (ahead or text side = 500 mm, behind on non-text side = 250 mm).
        double clearanceMm = DimensionThresholds.ResolveMergeAxisClearanceMm(pair.Frame.ShiftNormal.X, pair.Frame.ShiftNormal.Y, wallPerp + side, wallPerp);
        double shiftedPerp = wallPerp + side * (block.Wall.HalfWidth + UnitManager.MmToFoot(clearanceMm));
        RoomLineCornerJoin.AxisSpan shifted = pair.CreateSpanAtOffset(shiftedPerp);
        string? axisWhy = GetAxisRejectionReason(pair, shifted, walls, own, logSection: logSection);
        if (axisWhy is not null)
        {
            return (null, axisWhy);
        }

        if (FindNearbyParallelWall(shifted, pair.Frame.Span, pair.ItemSpan, SameWallLine(pair.Frame.ShiftNormal, wallPerp), walls) is PlanWallAxes.Axis other)
        {
            return (null, "other-wall " + other.HostId);
        }

        return (shifted, null);
    }

    // The near-parents rule: a wall stands between two parents that both run along it and already stand inside its limit. The merged axis is then
    // never closer to that wall face than MergeWallFloorMm (capped by the side limit; PlanWallAxes enforces it and owns the near test, see IsNearParentGap); when the farther parent is closer
    // than that, the rule adds one more axis candidate at the floor on its side, unless another parallel wall facing the pair is closer than the
    // floor there (Why). The candidate then goes through the same wall check and score as the parent and midpoint axes. Applies is false for every other pair.
    internal static (bool Applies, double? Perp, string? Why) FindWallFloorOffset(MergeFrame pair, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        XYZ normal = pair.Frame.ShiftNormal;
        foreach (PlanWallAxes.Axis wall in walls)
        {
            if (!SegmentMergePredicate.ArePerpendicular(normal, wall.Direction)
                || !PlanWallAxes.FacesLine(pair.Frame.Span, wall)
                || !PlanWallAxes.FacesLine(pair.ItemSpan, wall))
            {
                continue;
            }

            double wallPerp = wall.Start.DotProduct(normal);
            int frameSide = Math.Sign(pair.Frame.PerpOffset - wallPerp);
            int itemSide = Math.Sign(pair.ItemPerpOffset - wallPerp);
            if (frameSide == 0 || itemSide == 0 || frameSide == itemSide)
            {
                continue;
            }

            int frameMm = (int)UnitManager.FootToWholeMm(PlanWallAxes.WallFaceGap(pair.Frame.PerpOffset, wallPerp, wall.HalfWidth));
            int itemMm = (int)UnitManager.FootToWholeMm(PlanWallAxes.WallFaceGap(pair.ItemPerpOffset, wallPerp, wall.HalfWidth));
            (int farMm, int side) = frameMm >= itemMm ? (frameMm, frameSide) : (itemMm, itemSide);
            // The side limit also depends on the direction the merged line takes (opposing parents may reverse it), which is not known yet:
            // the larger limit of both directions makes the candidate, and PlanWallAxes.FindBlockingParallelWall judges it with the real one.
            int limitMm = (int)Math.Round(Math.Max(
                DimensionThresholds.ResolveMergeAxisClearanceMm(normal.X, normal.Y, wallPerp + side, wallPerp),
                DimensionThresholds.ResolveMergeAxisClearanceMm(normal.X, normal.Y, wallPerp + side, wallPerp, -1)), MidpointRounding.AwayFromZero);
            // Not the near-parents rule, or the farther parent's axis already keeps the bound.
            int boundMm = PlanWallAxes.NearParentsBoundMm(farMm, limitMm);
            if (!PlanWallAxes.IsNearParentGap(frameMm, limitMm) || !PlanWallAxes.IsNearParentGap(itemMm, limitMm) || boundMm <= farMm)
            {
                continue;
            }

            double perp = wallPerp + side * (wall.HalfWidth + UnitManager.MmToFoot(boundMm));
            return FindNearbyParallelWall(pair.CreateSpanAtOffset(perp), pair.Frame.Span, pair.ItemSpan, SameWallLine(normal, wallPerp), walls, boundMm) is PlanWallAxes.Axis other
                ? (true, null, "other-wall " + other.HostId)
                : (true, perp, null);
        }

        return (false, null, null);
    }

    // Overlap (feet) of other's endpoints span with the axis along the line, and other's signed distance ahead along the shift normal.
    internal static (double Overlap, double Ahead) AheadAndOverlap(RoomLineCornerJoin.AxisSpan span, DimLine other)
    {
        XYZ start = RoomLineCornerJoin.GetPointAt(other.Span, other.AlongMin);
        XYZ end = RoomLineCornerJoin.GetPointAt(other.Span, other.AlongMax);
        double u1 = start.DotProduct(span.Direction);
        double u2 = end.DotProduct(span.Direction);
        return (
            Math.Min(span.AlongMax, Math.Max(u1, u2)) - Math.Max(span.AlongMin, Math.Min(u1, u2)),
            start.DotProduct(span.ShiftNormal) - span.PerpOffset);
    }

    // Gap (feet) from the axis to a dimension line ahead that the front floor protects: parallel, facing the opposite way, at least MergeFrontFloorMinLengthMm long
    // and overlapping the axis along more than MergeFrontFloorOverlapShare of its length. Null for every other line and for a gap that already keeps the floor.
    internal static double? FindFrontFloorGap(RoomLineCornerJoin.AxisSpan span, DimLine other)
    {
        if (other.Length < UnitManager.MmToFoot(DimensionThresholds.MergeFrontFloorMinLengthMm)
            || !VectorHelper.IsParallel(span.Direction, other.Direction)
            || other.ShiftNormal.DotProduct(span.ShiftNormal) >= 0)
        {
            return null;
        }

        (double overlap, double ahead) = AheadAndOverlap(span, other);
        // A gap within the tolerance of the floor keeps it: a moved axis stands at the floor only up to rounding and must not be flagged again when it is re-measured.
        return ahead > SegmentMergePredicate.AlmostEqualTolerance
            && ahead < UnitManager.MmToFoot(DimensionThresholds.MergeFrontFloorMm) - SegmentMergePredicate.AlmostEqualTolerance
            && overlap > DimensionThresholds.MergeFrontFloorOverlapShare * (span.AlongMax - span.AlongMin)
                ? ahead
                : null;
    }

    private static double? FindFrontFloorGap(RoomLineCornerJoin.AxisSpan span, IReadOnlyList<DimLine> neighbours)
    {
        double? nearest = null;
        foreach (DimLine neighbour in neighbours)
        {
            if (FindFrontFloorGap(span, neighbour) is double gap && gap < (nearest ?? double.MaxValue))
            {
                nearest = gap;
            }
        }

        return nearest;
    }

    // The axis moved back (against its shift normal) so that the line ahead at aheadFt stands exactly MergeFrontFloorMm away; same direction as the axis.
    // PerpInFrame is its offset along the frame's own normal, the form MergeFrame.CreateSpanAtOffset and the wall checks take.
    internal static (RoomLineCornerJoin.AxisSpan Axis, double PerpInFrame) ShiftBackFromFrontLine(MergeFrame pair, RoomLineCornerJoin.AxisSpan axis, double aheadFt)
    {
        double perp = axis.PerpOffset + aheadFt - UnitManager.MmToFoot(DimensionThresholds.MergeFrontFloorMm);
        double perpInFrame = axis.ShiftNormal.DotProduct(pair.Frame.ShiftNormal) < 0 ? -perp : perp;
        RoomLineCornerJoin.AxisSpan inFrame = pair.CreateSpanAtOffset(perpInFrame);
        return (inFrame.ShiftNormal.DotProduct(axis.ShiftNormal) < 0 ? inFrame.Reversed : inFrame, perpInFrame);
    }

    // Another wall faces the pair closer than exactly MergeWallFloorMm to the moved axis. A wall a parent already stands within that distance of is left to the
    // ordinary near-wall check (the moved axis may not go closer to it than the parent was): it is the pair's own wall, not a new obstacle.
    internal static string? GetFrontShiftWallRejection(MergeFrame pair, RoomLineCornerJoin.AxisSpan moved, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        XYZ normal = pair.Frame.ShiftNormal;
        bool ParentAlreadyNear(PlanWallAxes.Axis wall)
        {
            double wallPerp = wall.Start.DotProduct(normal);
            return (PlanWallAxes.FacesLine(pair.Frame.Span, wall) && IsWithinFloor(pair.Frame.PerpOffset))
                || (PlanWallAxes.FacesLine(pair.ItemSpan, wall) && IsWithinFloor(pair.ItemPerpOffset));

            bool IsWithinFloor(double perp)
                => UnitManager.FootToWholeMm(PlanWallAxes.WallFaceGap(perp, wallPerp, wall.HalfWidth)) < DimensionThresholds.MergeWallFloorMm;
        }

        return FindNearbyParallelWall(moved, pair.Frame.Span, pair.ItemSpan, ParentAlreadyNear, walls, fixedClearanceMm: DimensionThresholds.MergeWallFloorMm) is PlanWallAxes.Axis other
            ? "other-wall " + other.HostId
            : null;
    }

    internal static (RoomLineCornerJoin.AxisSpan? Axis, string? Why) TryShiftPlanAxis(
        MergeFrame pair, RoomLineCornerJoin.AxisSpan middle, IReadOnlyList<PlanWallAxes.Axis> walls,
        ILookup<long, PlanWallAxes.Axis> own, int side)
    {
        string? why = null;
        double far = side > 0 ? Math.Max(pair.Frame.PerpOffset, pair.ItemPerpOffset) : Math.Min(pair.Frame.PerpOffset, pair.ItemPerpOffset);
        double near = side > 0 ? Math.Min(pair.Frame.PerpOffset, pair.ItemPerpOffset) : Math.Max(pair.Frame.PerpOffset, pair.ItemPerpOffset);
        foreach (double perp in new[] { far, middle.PerpOffset, near }.Distinct())
        {
            if (FindNearbyWallBlock(pair, pair.CreateSpanAtOffset(perp), walls) is not PlanWallAxes.ParallelWallBlock block)
            {
                continue;
            }

            (RoomLineCornerJoin.AxisSpan? shifted, string? miss) = TryShiftAwayFromWall(pair, block, walls, own, side);
            if (shifted is RoomLineCornerJoin.AxisSpan axis && GetAxisRejectionReason(pair, axis, walls, own) is null)
            {
                return (axis, null);
            }

            why = miss ?? why;
        }

        return (null, why);
    }

    private static string? GetOwnWallRejectionReason(MergeFrame pair, double newPerp, ILookup<long, PlanWallAxes.Axis> own, string logSection)
        => GetPairWallDistanceRejection(
            pair.Frame.MergeHostIds.SelectMany(id => own[id]),
            pair.Item.MergeHostIds.SelectMany(id => own[id]),
            pair.Frame.ShiftNormal,
            newPerp,
            pair.Frame.TraceId,
            pair.Item.TraceId,
            logSection,
            pair.Frame.HasOpposingShift(pair.Item),
            pair.Frame.OpposingParents,
            pair.Item.OpposingParents);

    internal static string? GetPlacementWallRejection(DimLine line, PlanWallAxes.Axis[] walls)
    {
        double limit = DimensionThresholds.OwnWallMaxMm;
        if (PlanWallAxes.FindOwnWallBeyondLimit(walls, line.ShiftNormal, line.PerpOffset, limit) is var (wall, gap))
        {
            return FormatWallDistanceRejection(wall, gap, limit, line.TraceId);
        }

        return line.OpposingParents.Length > 0
            && FindShortOppositeSegment(walls, [], line.ShiftNormal, line.PerpOffset, false, line.OpposingParents, null) is var (a, b, mm)
            && IsShortSegment(mm) ? FormatSegmentRejection(a, b, mm) : null;
    }

    private static string FormatSegmentRejection(long first, long second, double mm) =>
        "side-segment " + first + "/" + second + " " + DimLineLogText.FormatMillimeters(mm)
        + "<" + DimLineLogText.FormatMillimeters(DimensionThresholds.DuplicateShortSegmentMaxMm);

    internal static string? GetPairWallDistanceRejection(
        IEnumerable<PlanWallAxes.Axis> frameWalls,
        IEnumerable<PlanWallAxes.Axis> itemWalls,
        XYZ shiftNormal,
        double newPerp,
        int frameTraceId,
        int itemTraceId,
        string logSection = DimLineStyles.CrossMerge,
        bool opposing = true,
        DimLine.OpposingWalls[]? frameParents = null,
        DimLine.OpposingWalls[]? itemParents = null)
    {
        PlanWallAxes.Axis[] frame = frameWalls as PlanWallAxes.Axis[] ?? [.. frameWalls];
        PlanWallAxes.Axis[] item = itemWalls as PlanWallAxes.Axis[] ?? [.. itemWalls];
        double limitMm = DimensionThresholds.OwnWallMaxMm;
        double segmentLimitMm = DimensionThresholds.DuplicateShortSegmentMaxMm;
        var segment = opposing || frameParents is { Length: > 0 } || itemParents is { Length: > 0 }
            ? FindShortOppositeSegment(frame, item, shiftNormal, newPerp, opposing, frameParents, itemParents)
            : null;
        string? miss = PlanWallAxes.FindOwnWallBeyondLimit(frame, shiftNormal, newPerp, limitMm) is var (frameWall, frameGap)
            ? FormatWallDistanceRejection(frameWall, frameGap, limitMm, frameTraceId)
            : PlanWallAxes.FindOwnWallBeyondLimit(item, shiftNormal, newPerp, limitMm) is var (itemWall, itemGap)
                ? FormatWallDistanceRejection(itemWall, itemGap, limitMm, itemTraceId)
                : segment is var (first, second, segmentMm) && IsShortSegment(segmentMm)
                    ? FormatSegmentRejection(first, second, segmentMm)
                    : null;

        // Lines without own walls have nothing to check and stay out of the journal.
        if (DimLineJournal.IsStageLogEnabled(logSection) && frame.Concat(item).Any(static wall => !wall.IsAuxiliary))
        {
            DimLineJournal.LogStageMessageOnce(logSection, "#" + frameTraceId + "+#" + itemTraceId + " own-wall-check perp="
                + DimLineLogText.FormatFeetAsWholeMm(newPerp)
                + " own-max=" + FormatFarthestOwnWall(frame, shiftNormal, newPerp) + "/" + FormatFarthestOwnWall(item, shiftNormal, newPerp)
                + "<=" + DimLineLogText.FormatMillimeters(limitMm)
                + " side-min=" + (segment is var (_, _, closestMm) ? DimLineLogText.FormatMillimeters(closestMm) : "none")
                + ">=" + DimLineLogText.FormatMillimeters(segmentLimitMm)
                + " -> " + (miss ?? "ok"));
        }

        return miss;
    }

    // Signed gap (mm, + ahead of the normal) to the farthest non-auxiliary own wall, for the journal.
    private static string FormatFarthestOwnWall(PlanWallAxes.Axis[] walls, XYZ shiftNormal, double newPerp)
    {
        double farthest = 0;
        long hostId = 0;
        foreach (PlanWallAxes.Axis wall in walls)
        {
            double gap = wall.IsAuxiliary ? 0 : PlanWallAxes.CalculateSignedWallGap(wall, shiftNormal, newPerp);
            if (Math.Abs(gap) > Math.Abs(farthest))
            {
                (farthest, hostId) = (gap, wall.HostId);
            }
        }

        return hostId == 0 ? "none" : DimLineLogText.FormatFeetAsWholeMm(farthest) + "(" + hostId + ")";
    }

    // Faces of own perpendicular walls on opposite sides of the axis, one line's next to the other's, must be at least
    // DuplicateShortSegmentMaxMm apart along the line, as for faces adopted from a duplicate. An item face within FaceGeometryMm
    // of a frame face is the same reference and drops out (as matched duplicate faces do); walls that cross the axis and auxiliary
    // walls take no part; pairs within one line are not blamed on the merge.
    private static (long First, long Second, double SegmentMm)? FindShortOppositeSegment(
        PlanWallAxes.Axis[] frameWalls, PlanWallAxes.Axis[] itemWalls, XYZ shiftNormal, double newPerp,
        bool opposing, DimLine.OpposingWalls[]? frameParents, DimLine.OpposingWalls[]? itemParents)
    {
        XYZ along = new(-shiftNormal.Y, shiftNormal.X, 0);
        List<SidedFace> faces = [];
        Collect(frameWalls, false);
        Collect(itemWalls, true);
        return ClosestOppositeSegment(faces, opposing, frameParents, itemParents);

        void Collect(PlanWallAxes.Axis[] walls, bool isItem)
        {
            foreach (PlanWallAxes.Axis wall in walls)
            {
                if (wall.IsAuxiliary || !SegmentMergePredicate.AreParallel(shiftNormal, wall.Direction))
                {
                    continue;
                }

                double gap = PlanWallAxes.CalculateSignedWallGap(wall, shiftNormal, newPerp);
                if (Math.Abs(gap) <= PlanWallAxes.ParallelEpsilon)
                {
                    continue;
                }

                double center = UnitManager.FootToMm(wall.Start.DotProduct(along));
                double half = UnitManager.FootToMm(wall.HalfWidth);
                faces.Add(new SidedFace(center - half, Math.Sign(gap), isItem, wall.HostId));
                faces.Add(new SidedFace(center + half, Math.Sign(gap), isItem, wall.HostId));
            }
        }
    }

    internal readonly record struct SidedFace(double Mm, int Side, bool Item = false, long HostId = 0);

    internal static bool IsShortSegment(double mm) =>
        mm < DimensionThresholds.DuplicateShortSegmentMaxMm - DuplicateLineFilter.MmEpsilon;

    // Both duplicate selection and wall-axis trials use the same ordered chain. Only adjacent faces can form a segment.
    internal static (long First, long Second, double SegmentMm)? ClosestOppositeSegment(
        List<SidedFace> faces, bool opposing = true, DimLine.OpposingWalls[]? frameParents = null, DimLine.OpposingWalls[]? itemParents = null)
    {
        faces.Sort(static (a, b) => a.Mm.CompareTo(b.Mm));
        (long First, long Second, double SegmentMm)? closest = null;
        SidedFace? previous = null;
        for (int k = 0; k < faces.Count; k++)
        {
            SidedFace face = faces[k];
            if (IsDuplicate(k, face))
            {
                continue;
            }

            if (previous is SidedFace prior && prior.Side != face.Side)
            {
                double gap = face.Mm - prior.Mm;
                if (gap < (closest?.SegmentMm ?? double.MaxValue))
                {
                    if (FromDifferentParents(prior, face))
                    {
                        closest = (prior.HostId, face.HostId, gap);
                    }
                    else if (FromDifferentParents(face, prior))
                    {
                        closest = (face.HostId, prior.HostId, gap);
                    }
                }
            }
            previous = face;
        }
        return closest;

        // The frame wins geometric ties, including those inherited from a previous merge.
        bool FromDifferentParents(SidedFace frame, SidedFace item)
        {
            if (frame.Item != item.Item)
            {
                return opposing && item.Item;
            }

            foreach (var pair in (frame.Item ? itemParents : frameParents) ?? [])
            {
                if (pair.Frame.Contains(frame.HostId) && pair.Item.Contains(item.HostId) && !pair.Frame.Contains(item.HostId))
                {
                    return true;
                }
            }
            return false;
        }

        bool IsDuplicate(int index, SidedFace face)
        {
            if (!face.Item && frameParents is not { Length: > 0 })
            {
                return false;
            }

            int start = index;
            while (start > 0 && FaceDuplicateRule.IsGeometric(faces[start - 1].Mm - face.Mm))
            {
                start--;
            }
            for (int i = start; i < faces.Count && FaceDuplicateRule.IsGeometric(faces[i].Mm - face.Mm); i++)
            {
                if (i != index && (face.Item != faces[i].Item ? face.Item : FromDifferentParents(faces[i], face)))
                {
                    return true;
                }
            }
            return false;
        }
    }

    private static string FormatWallDistanceRejection(PlanWallAxes.Axis wall, double gap, double limitMm, int traceId)
        => "wall-axis #" + traceId + " " + wall.HostId + " " + DimLineLogText.FormatFeetAsWholeMm(Math.Abs(gap)) + ">" + DimLineLogText.FormatMillimeters(limitMm)
            + " @" + FormatWallPoint(wall.Start) + "-" + FormatWallPoint(wall.Start + (wall.Direction * wall.Length));

    private static string FormatWallPoint(XYZ point)
        => "(" + DimLineLogText.FormatFeetAsWholeMm(point.X) + "," + DimLineLogText.FormatFeetAsWholeMm(point.Y) + ")";

    // Share of the farthest own parallel wall (either side of the axis);
    // the full bonus if there are only perpendicular own walls; null (0) otherwise.
    internal static double? FindFarthestOwnWallGap(DimLine line, ILookup<long, PlanWallAxes.Axis> own)
    {
        double farthest = 0;
        bool anyParallel = false;
        bool anyPerpendicular = false;
        foreach (long id in line.BoundaryRawIds)
        {
            foreach (PlanWallAxes.Axis wall in own[id])
            {
                if (wall.IsAuxiliary)
                {
                    continue;
                }

                if (!PlanWallAxes.IsParallelToLine(wall, line.ShiftNormal))
                {
                    // Not parallel to the line: counts only if truly perpendicular (a diagonal wall is neither).
                    anyPerpendicular |= SegmentMergePredicate.ArePerpendicular(line.Direction, wall.Direction);
                    continue;
                }

                anyParallel = true;
                farthest = Math.Max(farthest, Math.Abs(wall.Start.DotProduct(line.ShiftNormal) - line.PerpOffset));
            }
        }

        if (anyParallel)
        {
            return DimLineScore.OwnWallShare(UnitManager.FootToWholeMm(farthest));
        }

        return anyPerpendicular ? DimLineScore.OwnWallFullBonus : null;
    }

    private static RoomLineCornerJoin.AxisSpan? FindValidOriginalAxis(
        MergeFrame pair,
        IReadOnlyList<PlanWallAxes.Axis> walls,
        ILookup<long, PlanWallAxes.Axis> own,
        string logSection)
        => FindValidAxisAtOffset(pair, Math.Max(pair.Frame.PerpOffset, pair.ItemPerpOffset), walls, own, logSection)
            ?? FindValidAxisAtOffset(pair, Math.Min(pair.Frame.PerpOffset, pair.ItemPerpOffset), walls, own, logSection);

    private static RoomLineCornerJoin.AxisSpan? FindValidAxisAtOffset(
        MergeFrame pair,
        double perp,
        IReadOnlyList<PlanWallAxes.Axis> walls,
        ILookup<long, PlanWallAxes.Axis> own,
        string logSection)
    {
        RoomLineCornerJoin.AxisSpan axis = pair.CreateSpanAtOffset(perp);
        return GetAxisRejectionReason(pair, axis, walls, own, logSection: logSection) is null ? axis : null;
    }

    private static PlanWallAxes.ParallelWallBlock? FindNearbyWallBlock(
        MergeFrame pair, RoomLineCornerJoin.AxisSpan axis, IReadOnlyList<PlanWallAxes.Axis> walls, int normalSign = 1)
        => PlanWallAxes.FindBlockingParallelWall(
            axis, pair.Frame.Span, pair.ItemSpan, walls, DimensionThresholds.RoomOffsetBaseRightOrBelowMm, DimensionThresholds.RoomOffsetBaseLeftOrAboveMm, normalSign);

    private static int ChooseOpposingShiftSide(MergeFrame pair, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        RoomLineCornerJoin.AxisSpan middle = pair.CreateSpanAtOffset(pair.MidPerpOffset);
        return ChoosePlanMergeAxis(pair, middle, walls, []).ShiftNormal.DotProduct(middle.ShiftNormal) < 0 ? -1 : 1;
    }

    // normalSign is the side the merged line will shift to relative to the pair frame normal (-1 = reversed); it decides which side of a wall is ahead.
    internal static string? GetAxisRejectionReason(MergeFrame pair, RoomLineCornerJoin.AxisSpan axis, IReadOnlyList<PlanWallAxes.Axis> walls, ILookup<long, PlanWallAxes.Axis> own, int normalSign = 1, WallRange? range = null,
        string logSection = DimLineStyles.CrossMerge)
    {
        if (range is WallRange allowed && !allowed.Contains(axis.PerpOffset))
        {
            return "outside own wall range";
        }

        // The range only pre-filters wall distance: the full check (with the opposite-side 500 mm rule) runs on every axis.
        if (GetOwnWallRejectionReason(pair, axis.PerpOffset, own, logSection) is string ownMiss)
        {
            return ownMiss;
        }

        if (FindNearbyWallBlock(pair, axis, walls, normalSign) is PlanWallAxes.ParallelWallBlock block)
        {
            return DescribeNearbyWallBlock(block);
        }

        return null;
    }

    // Like a parallel wall: the axis keeps the ahead/behind/text-side distance from the face of a column it runs past, unless a parent line already stood that close (then no closer).
    internal static string? GetColumnRejectionReason(MergeFrame pair, RoomLineCornerJoin.AxisSpan axis, IReadOnlyList<ColumnCenter> columns, int normalSign = 1)
    {
        foreach (ColumnCenter column in columns)
        {
            if (!IsAlong(column.Point, axis.Direction, axis.AlongMin, axis.AlongMax))
            {
                continue;
            }

            double columnPerp = column.Point.DotProduct(axis.ShiftNormal);
            double gapMm = ColumnGapMm(column, axis.ShiftNormal, axis.PerpOffset);
            double limitMm = DimensionThresholds.ResolveMergeAxisClearanceMm(axis.ShiftNormal.X, axis.ShiftNormal.Y, axis.PerpOffset, columnPerp, normalSign);
            if (gapMm >= limitMm)
            {
                continue;
            }

            double parentMm = Math.Min(
                PriorColumnGapMm(column, axis, pair.Frame.AlongMin, pair.Frame.AlongMax, pair.Frame.PerpOffset),
                PriorColumnGapMm(column, axis, pair.ItemAlongMin, pair.ItemAlongMax, pair.ItemPerpOffset));
            if (gapMm < parentMm)
            {
                return "near-column " + column.HostId + " " + gapMm + "<" + limitMm;
            }
        }

        return null;

        static double PriorColumnGapMm(ColumnCenter col, RoomLineCornerJoin.AxisSpan span, double alongMin, double alongMax, double perp)
        {
            double prior = IsAlong(col.Point, span.Direction, alongMin, alongMax) ? ColumnGapMm(col, span.ShiftNormal, perp) : 0;
            return prior > 0 ? prior : double.MaxValue;
        }
    }

    private static bool IsAlong(XYZ point, XYZ direction, double alongMin, double alongMax)
    {
        double along = point.DotProduct(direction);
        return along >= alongMin && along <= alongMax;
    }

    private static double ColumnGapMm(ColumnCenter column, XYZ shiftNormal, double perpOffset)
    {
        double halfExtent = (Math.Abs(shiftNormal.X) * column.HalfX) + (Math.Abs(shiftNormal.Y) * column.HalfY);
        return UnitManager.FootToWholeMm(Math.Max(0, Math.Abs(column.Point.DotProduct(shiftNormal) - perpOffset) - halfExtent));
    }

    private static string DescribeNearbyWallBlock(PlanWallAxes.ParallelWallBlock block)
        => "near-wall " + block.Wall.HostId + " " + DimLineLogText.FormatFeetAsWholeMm(Math.Abs(block.Gap)) + "<" + block.BoundMm;

    // The wall the shift was made for: any wall on the same line (within 1 mm across the normal).
    private static Func<PlanWallAxes.Axis, bool> SameWallLine(XYZ normal, double wallPerp)
        => wall => UnitManager.FootToWholeMm(Math.Abs(wall.Start.DotProduct(normal) - wallPerp)) == 0;

    // skip: walls the caller does not count (the wall the shift was made for, the pair's own wall). fixedClearanceMm replaces the side limit; minClearanceMm only raises it.
    private static PlanWallAxes.Axis? FindNearbyParallelWall(
        RoomLineCornerJoin.AxisSpan shifted,
        RoomLineCornerJoin.AxisSpan frame,
        RoomLineCornerJoin.AxisSpan item,
        Func<PlanWallAxes.Axis, bool>? skip,
        IReadOnlyList<PlanWallAxes.Axis> walls,
        double minClearanceMm = 0,
        double? fixedClearanceMm = null)
    {
        foreach (PlanWallAxes.Axis wall in walls)
        {
            if (!SegmentMergePredicate.ArePerpendicular(shifted.ShiftNormal, wall.Direction))
            {
                continue;
            }

            double perp = wall.Start.DotProduct(shifted.ShiftNormal);
            if (skip?.Invoke(wall) == true)
            {
                continue;
            }

            double faceGapMm = UnitManager.FootToWholeMm(PlanWallAxes.WallFaceGap(shifted.PerpOffset, perp, wall.HalfWidth));
            double clearanceMm = fixedClearanceMm ?? Math.Max(minClearanceMm,
                DimensionThresholds.ResolveMergeAxisClearanceMm(shifted.ShiftNormal.X, shifted.ShiftNormal.Y, shifted.PerpOffset, perp));
            if (faceGapMm < clearanceMm && PlanWallAxes.FacesPair(frame, item, wall))
            {
                return wall;
            }
        }

        return null;
    }


    internal static bool ShouldReverseWinner(DimLine winner, DimLineContext context)
        => context.MeasureGapMm(winner.Span.Reversed) > context.MeasureGapMm(winner.Span);

    // Trials keep the frame normal. The only reverse check is for the selected coordinate.
    internal static (RoomLineCornerJoin.AxisSpan Axis, double FrameOffset, string? Rejection) EvaluatePlanMergeAxis(
        MergeFrame pair, double offset, DimLineContext context, IReadOnlyList<DimLine> neighbours,
        WallRange? range = null, bool reverse = false, string logSection = DimLineStyles.CrossMerge)
    {
        RoomLineCornerJoin.AxisSpan frameAxis = pair.CreateSpanAtOffset(offset);
        RoomLineCornerJoin.AxisSpan axis = reverse ? frameAxis.Reversed : frameAxis;
        double? frontGap = FindFrontFloorGap(axis, neighbours);
        if (frontGap is double aheadFt)
        {
            if (reverse)
            {
                return (axis, offset, "front-floor");
            }

            (axis, offset) = ShiftBackFromFrontLine(pair, axis, aheadFt);
            frameAxis = axis;
        }

        int sign = reverse ? -1 : 1;
        string? rejection = GetAxisRejectionReason(pair, frameAxis, context.GapWalls, context.Own, sign, range, logSection)
            ?? GetColumnRejectionReason(pair, frameAxis, context.ColumnCenters, sign)
            ?? (frontGap.HasValue && FindFrontFloorGap(axis, neighbours) is not null ? "front-floor" : null)
            ?? (frontGap.HasValue ? GetFrontShiftWallRejection(pair, frameAxis, context.GapWalls) : null);
        return (axis, offset, rejection);
    }

    internal static RoomLineCornerJoin.AxisSpan ChoosePlanMergeAxis(
        MergeFrame pair, RoomLineCornerJoin.AxisSpan frameAxis, IReadOnlyList<PlanWallAxes.Axis> obstacles, IReadOnlyList<DimLine> neighbours,
        double? startOffset = null)
    {
        double frameDistance = Math.Abs(frameAxis.PerpOffset - pair.Frame.PerpOffset);
        double itemDistance = Math.Abs(frameAxis.PerpOffset - pair.ItemPerpOffset);
        bool sameDistance = Math.Abs(frameDistance - itemDistance) <= 1e-9;
        DimLine source = sameDistance ? LongerParent(pair) : itemDistance < frameDistance ? pair.Item : pair.Frame;
        double distance = Math.Min(frameDistance, itemDistance);
        bool keepsLongAxis = distance <= SegmentMergePredicate.AlmostEqualTolerance
            && UnitManager.FootToMm(source.Length) >= InheritAxisNormalLengthMm - 1e-9;
        bool opposing = pair.Frame.HasOpposingShift(pair.Item);
        double shift = startOffset is double from ? Math.Max(distance, Math.Abs(frameAxis.PerpOffset - from)) : distance;
        bool shifted = UnitManager.FootToMm(shift) > 1e-9;
        RoomLineCornerJoin.AxisSpan preferred = frameAxis.ShiftNormal.DotProduct(source.ShiftNormal) < 0 ? frameAxis.Reversed : frameAxis;
        if (keepsLongAxis || (!opposing && !shifted))
        {
            return preferred;
        }

        DimLine line = CreateOrientationProbe(pair, preferred);
        DimLine oriented = DimLineCrowding.OrientForText(line, neighbours, obstacles, stopAtSufficientGap: !opposing);
        return ReferenceEquals(oriented, line) ? preferred : preferred.Reversed;

        static DimLine LongerParent(MergeFrame pair)
        {
            DimLine frame = pair.Frame;
            DimLine item = pair.Item;
            if (Math.Abs(frame.Length - item.Length) <= 1e-9 && frame.HasOpposingShift(item))
            {
                return DimensionThresholds.IsRightOrBelowNormal(frame.ShiftNormal.X, frame.ShiftNormal.Y) ? item : frame;
            }

            return item.Length > frame.Length ? item : frame;
        }
    }

    private static double MeasurePairCenterMm(MergeFrame pair)
    {
        // MergeFrame.Create projects the shorter line onto the longer line's axes.
        double target = (pair.ItemAlongMin + pair.ItemAlongMax) / 2 - pair.Frame.AlongMin;
        double along = target - NearestPartCenter(pair.Frame.Length, pair.Item.Length, target);
        double across = pair.ItemPerpOffset - pair.Frame.PerpOffset;
        return UnitManager.FootToWholeMm(Math.Sqrt(along * along + across * across));
    }

    private static double NearestPartCenter(double length, double size, double target)
    {
        const double partToleranceMm = 1000;
        if (size <= 0 || UnitManager.FootToWholeMm(length - size) <= partToleranceMm)
        {
            return length / 2;
        }

        // Only the two counts bracketing the length ratio can give the closest fit.
        double upper = Math.Ceiling(length / size);
        double lower = Math.Max(2, upper - 1);
        double count = length / lower - size <= size - length / upper ? lower : upper;
        double part = length / count;
        if (UnitManager.FootToWholeMm(Math.Abs(part - size)) > partToleranceMm)
        {
            // Cover both ends with evenly overlapping parts when an exact partition cannot fit.
            count = upper;
            part = size;
        }

        double step = (length - part) / (count - 1);
        double index = Math.Round((target - part / 2) / step);
        return part / 2 + Math.Max(0, Math.Min(count - 1, index)) * step;
    }

    internal static (DimPairScore BasePair, double FacesShare) CalculateBasePairScore(DimLine left, DimLine right, MergeFrame pair, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        bool opposingShift = left.HasOpposingShift(right);
        double perpGapMm = UnitManager.FootToWholeMm(Math.Abs(pair.ItemPerpOffset - pair.Frame.PerpOffset));
        bool sharesRoom = SharesRoom(left, right);
        double? roomCenterMm = sharesRoom ? null : MeasureRoomCenterDistanceMm(left, right);
        double rooms = DimPairScore.RoomsShare(left.Rooms.Count > 0, right.Rooms.Count > 0, sharesRoom, roomCenterMm);
        double shift = DimPairScore.ShiftShare(left.Weight, right.Weight, opposingShift);
        double facesShare = DimPairScore.SharedFacesShare(left.ReferenceFaces, right.ReferenceFaces);
        PlanWallAxes.WallCoverage wallBetween = PlanWallAxes.MeasureWallsBetween(pair.Frame.Span, pair.ItemSpan, walls);
        double centerDistanceMm = MeasurePairCenterMm(pair);
        double endGapMm = UnitManager.FootToWholeMm(Math.Max(0, -pair.AlongOverlap));
        DimPairScore basePair = new DimPairScore(rooms, shift) with
        {
            Overlap = DimPairScore.OverlapShare(pair.AlongOverlap, pair.ItemLength),
            Collinearity = DimPairScore.CollinearityShare(perpGapMm),
            Inputs = FormatRoomsInput(left, right, sharesRoom, roomCenterMm)
                + $" overlap={UnitManager.FootToWholeMm(Math.Max(0, pair.AlongOverlap))}/{UnitManager.FootToWholeMm(pair.ItemLength)}"
                + $" shift={(opposingShift ? "opposite" : "same")} weights={left.Weight}/{right.Weight} perp={DimLineLogText.FormatMillimeters(perpGapMm)}"
                + $" WallBetween({wallBetween.Describe()}) refs={left.ReferenceAlongFt.Count}/{right.ReferenceAlongFt.Count} center={centerDistanceMm} gap={endGapMm} mm",
            EndGap = DimPairScore.EndGapShare(endGapMm),
            WallBetween = wallBetween.Score,
            Duplicates = DimPairScore.DuplicatesShare(ReferencePlaced(left, left), ReferencePlaced(right, left)),
            Center = DimPairScore.CenterShare(centerDistanceMm),
        };
        return (basePair, facesShare);
    }

    internal static DimPairScore CompletePairScore(DimPairScore basePair, double facesShare, MergeFrame pair, DimLine left, DimLine right, SupportUsage supportUsage,
        bool includeDetails = true)
    {
        // Common is a maximum. Once one factor is 1, live support counts cannot improve it.
        if (!includeDetails && facesShare >= 1)
        {
            return basePair with { Common = facesShare };
        }

        // Касание торцов — тот же вдоль-осевой признак пары, что и отбор кандидатов на этапе 12 (SharedFaceMerger.EndsMeet): +1 в Common, иначе −1 (нейтрально для максимума).
        bool endsTouch = VectorHelper.IsParallel(left.Direction, right.Direction) && pair.AreEndsMetMm(DimensionThresholds.CommonEndTouchMm);
        if (!includeDetails && endsTouch)
        {
            return basePair with { Common = 1 };
        }

        (double supportShare, string supportDetails) = supportUsage.MeasureSharedSupports(left, right, includeDetails);
        return basePair with
        {
            Common = DimPairScore.CommonShare(facesShare, supportShare, endsTouch ? 1 : -1),
            CommonDetails = !includeDetails ? null : "faces=" + DimLineScore.FormatValue(facesShare) + " bonus=" + DimLineScore.FormatValue(supportShare) + " " + supportDetails
                + " geo=" + DimLineLogText.FormatMillimeters(pair.EndsGapMm()) + "mm",
        };
    }

    internal static StayReason? GetGapRejectionReason(MergeFrame pair, double perpMm)
    {
        double gapMm = DimensionThresholds.CollinearGapMm;
        if (!pair.AreParallelWithinGap(perpMm))
        {
            return StayReason.PerpOver(DimLineLogText.FormatFeetAsWholeMm(Math.Abs(pair.ItemPerpOffset - pair.Frame.PerpOffset)), DimLineLogText.FormatMillimeters(perpMm));
        }

        // Allow for rounding when subtracting two coordinates converted to feet.
        return pair.AreAlongRangesConnected(UnitManager.MmToFoot(gapMm + 1e-9))
            ? null
            : StayReason.AlongOver(DimLineLogText.FormatFeetAsWholeMm(Math.Abs(Math.Max(pair.ItemAlongMin - pair.Frame.AlongMax, pair.Frame.AlongMin - pair.ItemAlongMax))), DimLineLogText.FormatMillimeters(gapMm));
    }

    // Минимум между центрами в плане. Для линии без помещений берётся её середина.
    internal static double? MeasureRoomCenterDistanceMm(DimLine left, DimLine right)
    {
        if (left.Rooms.Count == 0 && right.Rooms.Count == 0)
        {
            return null;
        }

        if (left.Rooms.Count == 0 || right.Rooms.Count == 0)
        {
            DimLine roomLine = left.Rooms.Count > 0 ? left : right;
            XYZ lineCenter = (left.Rooms.Count == 0 ? left : right).CenterPoint;
            double nearestFt = double.PositiveInfinity;
            foreach (RoomRef room in roomLine.Rooms)
            {
                if (room.Center is not XYZ center)
                {
                    return null;
                }

                nearestFt = Math.Min(nearestFt, PlanarMath.DistanceXy(center, lineCenter));
            }

            return UnitManager.FootToMm(nearestFt);
        }

        double bestFt = double.PositiveInfinity;
        foreach (RoomRef room in left.Rooms)
        {
            foreach (RoomRef other in right.Rooms)
            {
                if (room.Center is not XYZ a || other.Center is not XYZ b)
                {
                    return null;
                }

                bestFt = Math.Min(bestFt, PlanarMath.DistanceXy(a, b));
            }
        }

        return UnitManager.FootToMm(bestFt);
    }

    private static bool SharesRoom(DimLine left, DimLine right)
    {
        IReadOnlyList<RoomRef> leftRooms = left.Rooms;
        IReadOnlyList<RoomRef> rightRooms = right.Rooms;
        foreach (RoomRef room in leftRooms)
        {
            foreach (RoomRef other in rightRooms)
            {
                if (room.Id == other.Id)
                {
                    return true;
                }
            }
        }

        return false;
    }

    internal static DimLine WithPerimeterWallAxes(DimLine line, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        DimLine bare = line with { WallAxes = null };
        return line.IsPerimeter ? bare.WithWallAxis(walls) : bare;
    }

    internal static DimLine CreateOrientationProbe(MergeFrame pair, RoomLineCornerJoin.AxisSpan target, bool preserveAxis = false)
    {
        RoomLineCornerJoin.AxisSpan span = ResolveAxisSpan(pair, target, preserveAxis);
        return new DimLine(span.Direction, span.ShiftNormal, span.AlongMin, span.AlongMax, span.PerpOffset, [])
        {
            OwnBoundaryElementIds = [.. pair.Frame.BoundaryElementIds.Concat(pair.Item.BoundaryElementIds)],
        };
    }

    internal static DimLine BuildMergedLine(MergeFrame pair, RoomLineCornerJoin.AxisSpan target, bool preserveAxis = false)
    {
        DimLine frame = pair.Frame;
        DimLine item = pair.Item;
        RoomLineCornerJoin.AxisSpan span = ResolveAxisSpan(pair, target, preserveAxis);
        DimLine[] lines = [frame, item];
        Dictionary<long, BoundaryWeightVote> votes = DimLine.UnionVotes(lines);
        (BoundaryWeight weight, long hostId, string why) = BoundaryWeightExtensions.ElectLineWeight(votes, frame.HostId)
            ?? (frame.Weight, frame.HostId, frame.WeightWhy);
        IReadOnlyList<ElementId> own = [.. frame.OwnBoundaryElementIds.Union(item.OwnBoundaryElementIds)];
        Dictionary<long, string> adopted = DimLine.UnionAdopted(lines);
        foreach (ElementId id in own)
        {
            adopted.Remove(ElementIdHelper.GetRaw(id));
        }

        return new DimLine(span.Direction, span.ShiftNormal, span.AlongMin, span.AlongMax, span.PerpOffset, DimLine.UnionRooms(frame, item))
        {
            Weight = weight,
            HostId = hostId,
            WeightWhy = why,
            BuildingCenter = frame.BuildingCenter ?? item.BuildingCenter,
            ElementWeights = votes,
            EnteredRooms = DimLine.UnionEnteredRooms(frame, item),
            RoomlessSpans = [.. frame.RetainedRoomlessSpans(), .. item.RetainedRoomlessSpans()],
            DimensionElementIds = DimLine.UnionDimensionElementIds(lines),
            Chords = UnionDistinctChords(frame.Chords, item.Chords),
            OpposingParents = frame.MergeOpposingParents(item),
            OwnBoundaryElementIds = own,
            Adopted = adopted,
            PerpendicularOnly = frame.PerpendicularOnly && item.PerpendicularOnly,
            CrossingFaceReferences = [.. frame.CrossingFaceReferences.Union(item.CrossingFaceReferences)],
            CornerFaceReferences = [.. frame.CornerFaceReferences.Union(item.CornerFaceReferences)],
            Oppose = frame.Oppose ?? item.Oppose,
        };
    }

    private static RoomLineCornerJoin.AxisSpan ResolveAxisSpan(MergeFrame pair, RoomLineCornerJoin.AxisSpan target, bool preserveAxis)
    {
        if (preserveAxis)
        {
            return target;
        }

        XYZ direction = VectorHelper.MeanDirection(pair.Frame.Direction, pair.Item.Direction);
        XYZ shiftNormal = VectorHelper.ShiftToward(direction, target.ShiftNormal);
        (double alongMin, double alongMax, double perp) = SegmentMergePredicate.ProjectInto(
            direction,
            shiftNormal,
            target.Direction,
            target.ShiftNormal,
            target.AlongMin,
            target.AlongMax,
            target.PerpOffset);
        return new(direction, shiftNormal, alongMin, alongMax, perp);
    }

    private static string FormatRoomsInput(DimLine left, DimLine right, bool sharesRoom, double? roomCenterMm)
        => $"rooms=[{DimLineSnapshots.FormatRoomIds(left)}]/[{DimLineSnapshots.FormatRoomIds(right)}]"
            + (sharesRoom ? " shared" : " separate")
            + (roomCenterMm is double distance ? " room-dist=" + DimLineLogText.FormatMillimeters(distance) : string.Empty);

    // Позиции граней line вдоль оси frame, мм, по возрастанию; проекция та же, что у DimLine.ProjectInto.
    // Линия без владельцев граней даёт default: её грани сравниваются только по расстоянию (FaceDuplicateRule.IsDuplicate).
    private static FaceDuplicates.Placed[] ReferencePlaced(DimLine line, DimLine frame)
    {
        bool owned = line.ReferenceOwners.Count == line.ReferenceAlongFt.Count;
        var placed = new FaceDuplicates.Placed[line.ReferenceAlongFt.Count];
        for (int k = 0; k < placed.Length; k++)
        {
            double feet = line.ReferenceAlongFt[k];
            double mm = UnitManager.FootToMm(ReferenceEquals(line, frame)
                ? feet
                : SegmentMergePredicate.ProjectInto(frame.Direction, frame.ShiftNormal, line.Direction, line.ShiftNormal, feet, feet, line.PerpOffset).AlongMin);
            placed[k] = new(mm, owned ? line.ReferenceOwners[k] : default);
        }

        Array.Sort(placed, static (a, b) => a.Mm.CompareTo(b.Mm));
        return placed;
    }

    private static List<Line> UnionDistinctChords(IReadOnlyList<Line> left, IReadOnlyList<Line> right)
    {
        var chords = new List<Line>(left);
        foreach (Line chord in right)
        {
            if (!chords.Exists(have => ReferenceEquals(have, chord)))
            {
                chords.Add(chord);
            }
        }

        return chords;
    }
}
