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

    public (double Perp, RoomLineCornerJoin.AxisSpan Span) GetLowerPriorityAxis()
    {
        int order = RoomMergePair.CompareSmallRoomPriority(Frame, Item);
        bool frameLoses = order > 0;
        if (frameLoses)
        {
            double framePerp = Frame.PerpOffset;
            RoomLineCornerJoin.AxisSpan frameSpan = CreateSpanAtOffset(framePerp);
            return (framePerp, frameSpan);
        }

        double itemPerp = ItemPerpOffset;
        double flippedPerp = -itemPerp;
        RoomLineCornerJoin.AxisSpan itemSpan = new(Frame.Direction, Item.ShiftNormal, AlongMin, AlongMax, flippedPerp);
        return (itemPerp, itemSpan);
    }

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

internal static class RoomMergePair
{
    internal const double CollinearSameLineMm = 50;

    internal static IEnumerable<double> EnumeratePlanAxisOffsets(MergeFrame pair)
    {
        double lower = Math.Min(pair.Frame.PerpOffset, pair.ItemPerpOffset);
        double upper = Math.Max(pair.Frame.PerpOffset, pair.ItemPerpOffset);
        var seen = new List<double>();
        foreach (double offset in new[] { upper, pair.MidPerpOffset, lower })
        {
            if (!seen.Any(value => Math.Abs(value - offset) < SegmentMergePredicate.AlmostEqualTolerance))
            {
                seen.Add(offset);
                yield return offset;
            }
        }
    }

    internal static int CompareSmallRoomPriority(DimLine line, DimLine sibling)
    {
        double difference = SmallRoomScore(sibling) - SmallRoomScore(line);
        int byScore = Math.Abs(difference) < DimensionThresholds.DimLineScoreTieShare ? 0 : Math.Sign(difference);
        if (byScore != 0)
        {
            return byScore;
        }

        return DimLine.CompareShiftDirection(line, sibling);
    }

    internal static double SmallRoomScore(DimLine line)
        => line.Score!.Value.Total + line.ShiftScore;

    internal static RoomLineCornerJoin.AxisSpan GetPreferredInsideAxis(MergeFrame pair)
        => pair.Item.HasOpposingShift(pair.Frame)
            ? pair.GetLowerPriorityAxis().Span
            : pair.CreateSpanAtOffset(pair.AxisPerp);

    internal static (RoomLineCornerJoin.AxisSpan? Axis, bool Shifted, string Why) ChooseWallConstrainedAxis(
        MergeFrame pair,
        RoomLineCornerJoin.AxisSpan preferred,
        IReadOnlyList<PlanWallAxes.Axis> walls,
        ILookup<long, PlanWallAxes.Axis> own,
        bool allowShift)
    {
        if (pair.AreParallelWithinGap(CollinearSameLineMm))
        {
            return (preferred, false, string.Empty);
        }

        if (GetOwnWallRejectionReason(pair, preferred.PerpOffset, own) is string ownMiss)
        {
            return (null, false, ownMiss);
        }

        if (FindNearbyWallBlock(pair, preferred, walls) is not PlanWallAxes.ParallelWallBlock block)
        {
            return (preferred, false, string.Empty);
        }

        if (FindValidOriginalAxis(pair, walls, own) is RoomLineCornerJoin.AxisSpan onLine)
        {
            return (onLine, false, string.Empty);
        }

        (RoomLineCornerJoin.AxisSpan? shiftedAxis, string? shiftWhy) = allowShift
            ? TryShiftAwayFromWall(pair, block, walls, own)
            : (null, null);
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
        int? shiftSide = null)
    {
        if (UnitManager.FootToWholeMm(block.Gap) >= DimensionThresholds.MergeWallAxisMinMm)
        {
            return (null, null);
        }

        double wallPerp = block.Wall.Start.DotProduct(pair.Frame.ShiftNormal);
        double frameMm = UnitManager.FootToWholeMm(Math.Abs(pair.Frame.PerpOffset - wallPerp));
        double itemMm = UnitManager.FootToWholeMm(Math.Abs(pair.ItemPerpOffset - wallPerp));
        bool frameNear = PlanWallAxes.FacesLine(pair.Frame.Span, block.Wall) && frameMm < DimensionThresholds.MergeWallAxisMinMm;
        bool itemNear = PlanWallAxes.FacesLine(pair.ItemSpan, block.Wall) && itemMm < DimensionThresholds.MergeWallAxisMinMm;

        if (!(frameNear || itemNear))
        {
            return (null, null);
        }

        int side = shiftSide ?? (pair.Item.HasOpposingShift(pair.Frame)
            ? ChooseOpposingShiftSide(pair, walls)
            : pair.MidPerpOffset < wallPerp ? -1 : 1);
        double shiftedPerp = wallPerp + side * UnitManager.MmToFoot(DimensionThresholds.MergeWallAxisMinMm);
        RoomLineCornerJoin.AxisSpan shifted = pair.CreateSpanAtOffset(shiftedPerp);
        string? axisWhy = GetAxisRejectionReason(pair, shifted, walls, own);
        if (axisWhy is not null)
        {
            return (null, axisWhy);
        }

        if (FindNearbyParallelWall(shifted, pair.Frame.Span, pair.ItemSpan, wallPerp, walls) is PlanWallAxes.Axis other)
        {
            return (null, "other-wall " + other.HostId);
        }

        return (shifted, null);
    }

    internal static string? GetPlanAxisRejectionReason(MergeFrame pair, RoomLineCornerJoin.AxisSpan axis,
        IReadOnlyList<PlanWallAxes.Axis> walls, ILookup<long, PlanWallAxes.Axis> own, bool checkCollinearOwnWalls = false)
        => pair.AreParallelWithinGap(CollinearSameLineMm)
            ? (checkCollinearOwnWalls ? GetOwnWallRejectionReason(pair, axis.PerpOffset, own) : null)
            : GetAxisRejectionReason(pair, axis, walls, own);

    internal static bool PassesSharedMergeScore(double score, double minimum) => score > 1 && score >= minimum;

    internal static bool PassesShortMergeScore(double score, double minimum) => PassesSharedMergeScore(score, minimum);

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
            if (shifted is RoomLineCornerJoin.AxisSpan axis && GetPlanAxisRejectionReason(pair, axis, walls, own) is null)
            {
                return (axis, null);
            }

            why = miss ?? why;
        }

        return (null, why);
    }

    internal static string? GetOwnWallRejectionReason(MergeFrame pair, double newPerp, ILookup<long, PlanWallAxes.Axis> own)
        => GetPairWallDistanceRejection(
            pair.Frame.BoundaryRawIds.SelectMany(id => own[id]),
            pair.Item.BoundaryRawIds.SelectMany(id => own[id]),
            pair.Frame.ShiftNormal,
            newPerp,
            pair.Frame.TraceId,
            pair.Item.TraceId);

    internal static string? GetPairWallDistanceRejection(
        IEnumerable<PlanWallAxes.Axis> frameWalls,
        IEnumerable<PlanWallAxes.Axis> itemWalls,
        XYZ shiftNormal,
        double newPerp,
        int frameTraceId,
        int itemTraceId)
    {
        double limitMm = DimensionThresholds.OwnWallMaxMm;
        PlanWallAxes.WallDistanceSummary frameSummary = PlanWallAxes.InspectWallDistance(frameWalls, shiftNormal, newPerp, limitMm);
        if (frameSummary.BeyondLimit is var (frameWall, frameGap))
        {
            return FormatWallDistanceRejection(frameWall, frameGap, limitMm, frameTraceId);
        }

        PlanWallAxes.WallDistanceSummary itemSummary = PlanWallAxes.InspectWallDistance(itemWalls, shiftNormal, newPerp, limitMm);
        if (itemSummary.BeyondLimit is var (itemWall, itemGap))
        {
            return FormatWallDistanceRejection(itemWall, itemGap, limitMm, itemTraceId);
        }

        (double maxPos, PlanWallAxes.Axis posWall, int posTraceId) = frameSummary.MaxPos >= itemSummary.MaxPos
            ? (frameSummary.MaxPos, frameSummary.PosWall, frameTraceId)
            : (itemSummary.MaxPos, itemSummary.PosWall, itemTraceId);
        (double maxNeg, PlanWallAxes.Axis negWall, int negTraceId) = frameSummary.MaxNeg >= itemSummary.MaxNeg
            ? (frameSummary.MaxNeg, frameSummary.NegWall, frameTraceId)
            : (itemSummary.MaxNeg, itemSummary.NegWall, itemTraceId);
        double span = PlanWallAxes.OppositeSpan(maxPos, maxNeg);
        if (span > 0 && !PlanWallAxes.IsWithinWallAxisLimit(span, limitMm))
        {
            (PlanWallAxes.Axis wall, int traceId) = maxPos > maxNeg ? (posWall, posTraceId) : (negWall, negTraceId);
            return FormatWallDistanceRejection(wall, span, limitMm, traceId);
        }

        return null;
    }

    private static string FormatWallDistanceRejection(PlanWallAxes.Axis wall, double gap, double limitMm, int traceId)
        => "wall-axis #" + traceId + " " + wall.HostId + " " + DimLineLogText.FormatFeetAsWholeMm(Math.Abs(gap)) + ">" + DimLineLogText.FormatMillimeters(limitMm);

    // Share of the farthest own parallel wall (or wall-to-wall span when own parallel walls lie on both sides);
    // the full bonus if there are only perpendicular own walls; null (0) otherwise.
    internal static double? FindFarthestOwnWallGap(DimLine line, ILookup<long, PlanWallAxes.Axis> own)
    {
        double maxPos = 0;
        double maxNeg = 0;
        bool anyParallel = false;
        bool anyPerpendicular = false;
        foreach (long id in line.BoundaryRawIds)
        {
            foreach (PlanWallAxes.Axis wall in own[id])
            {
                if (!SegmentMergePredicate.ArePerpendicular(line.ShiftNormal, wall.Direction))
                {
                    // Not parallel to the line: counts only if truly perpendicular (a diagonal wall is neither).
                    anyPerpendicular |= SegmentMergePredicate.ArePerpendicular(line.Direction, wall.Direction);
                    continue;
                }

                anyParallel = true;
                PlanWallAxes.UpdateSideExtremes(wall.Start.DotProduct(line.ShiftNormal) - line.PerpOffset, ref maxPos, ref maxNeg);
            }
        }

        if (anyParallel)
        {
            return DimLineScore.OwnWallShare(UnitManager.FootToWholeMm(maxPos + maxNeg));
        }

        return anyPerpendicular ? DimLineScore.OwnWallFullBonus : null;
    }

    private static RoomLineCornerJoin.AxisSpan? FindValidOriginalAxis(
        MergeFrame pair,
        IReadOnlyList<PlanWallAxes.Axis> walls,
        ILookup<long, PlanWallAxes.Axis> own)
        => FindValidAxisAtOffset(pair, Math.Max(pair.Frame.PerpOffset, pair.ItemPerpOffset), walls, own)
            ?? FindValidAxisAtOffset(pair, Math.Min(pair.Frame.PerpOffset, pair.ItemPerpOffset), walls, own);

    private static RoomLineCornerJoin.AxisSpan? FindValidAxisAtOffset(
        MergeFrame pair,
        double perp,
        IReadOnlyList<PlanWallAxes.Axis> walls,
        ILookup<long, PlanWallAxes.Axis> own)
    {
        RoomLineCornerJoin.AxisSpan axis = pair.CreateSpanAtOffset(perp);
        return GetAxisRejectionReason(pair, axis, walls, own) is null ? axis : null;
    }

    private static PlanWallAxes.ParallelWallBlock? FindNearbyWallBlock(
        MergeFrame pair, RoomLineCornerJoin.AxisSpan axis, IReadOnlyList<PlanWallAxes.Axis> walls)
        => PlanWallAxes.FindBlockingParallelWall(axis, pair.Frame.Span, pair.ItemSpan, walls, DimensionThresholds.MergeWallAxisMinMm);

    private static int ChooseOpposingShiftSide(MergeFrame pair, IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        RoomLineCornerJoin.AxisSpan middle = pair.CreateSpanAtOffset(pair.MidPerpOffset);
        return PlanWallAxes.MeasureScoreGapMm(middle.Reversed, walls) > PlanWallAxes.MeasureScoreGapMm(middle, walls) ? -1 : 1;
    }

    private static string? GetAxisRejectionReason(MergeFrame pair, RoomLineCornerJoin.AxisSpan axis, IReadOnlyList<PlanWallAxes.Axis> walls, ILookup<long, PlanWallAxes.Axis> own)
    {
        if (GetOwnWallRejectionReason(pair, axis.PerpOffset, own) is string ownMiss)
        {
            return ownMiss;
        }

        if (FindNearbyWallBlock(pair, axis, walls) is PlanWallAxes.ParallelWallBlock block)
        {
            return DescribeNearbyWallBlock(block);
        }

        return null;
    }

    private static string DescribeNearbyWallBlock(PlanWallAxes.ParallelWallBlock block)
        => "near-wall " + block.Wall.HostId + " " + DimLineLogText.FormatFeetAsWholeMm(Math.Abs(block.Gap)) + "<" + block.BoundMm;

    private static PlanWallAxes.Axis? FindNearbyParallelWall(
        RoomLineCornerJoin.AxisSpan shifted,
        RoomLineCornerJoin.AxisSpan frame,
        RoomLineCornerJoin.AxisSpan item,
        double wallPerp,
        IReadOnlyList<PlanWallAxes.Axis> walls)
    {
        foreach (PlanWallAxes.Axis wall in walls)
        {
            if (!SegmentMergePredicate.ArePerpendicular(shifted.ShiftNormal, wall.Direction))
            {
                continue;
            }

            double perp = wall.Start.DotProduct(shifted.ShiftNormal);
            if (UnitManager.FootToWholeMm(Math.Abs(perp - wallPerp)) == 0)
            {
                continue;
            }

            if (UnitManager.FootToWholeMm(Math.Abs(perp - shifted.PerpOffset)) < DimensionThresholds.MergeWallAxisMinMm
                && PlanWallAxes.FacesPair(frame, item, wall))
            {
                return wall;
            }
        }

        return null;
    }

}
