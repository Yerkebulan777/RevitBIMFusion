using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryFilter
{
    public static List<DimLine> MergeFinishChords(IReadOnlyList<DimLine> chords, DimLineContext context)
        => [.. chords
            .GroupBy(static chord => chord.Weight)
            .SelectMany(group => RoomLineMerger.MergeInsideRoom(
                [.. group],
                context,
                DimensionThresholds.FinishCollinearMergeMm,
                DimensionThresholds.FinishCollinearMergeMm))];

    public static List<DimLine> DropShort(IReadOnlyList<DimLine> lines)
        => [.. lines.Where(static line => line.MeetsMinimumLength)];

    public static List<DimLine> FilterSmallRoomLines(
        IReadOnlyList<DimLine> lines,
        DimLineContext context)
    {
        double maxM2 = lines
            .SelectMany(static line => line.Rooms)
            .Select(static room => UnitManager.FootSqToMeterSq(room.IsoperimetricAreaFtSq))
            .DefaultIfEmpty(double.MaxValue)
            .Max();
        if (maxM2 > DimensionThresholds.SmallRoomWinnerKeepIdsMaxAreaM2)
        {
            if (maxM2 < double.MaxValue)
            {
                string skipM2 = maxM2.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
                DimLineJournal.LogStageMessage(DimLineStyles.SmallRoom, "skip-pairs " + skipM2 + " m2");
            }

            return [.. lines
                .Select(line => line.IsPerimeter || line.Weight != BoundaryWeight.Insulation
                    ? line
                    : context.PrepareAndScoreLine(RemoveInsulationBoundaries(line, context.View)))];
        }

        bool stripParallel = maxM2 <= DimensionThresholds.SmallRoomWinnerMaxAreaM2;
        long[] roomIds = [.. lines
            .SelectMany(static line => line.Rooms)
            .Select(static room => ElementIdHelper.GetRaw(room.Id))
            .Distinct()
            .OrderBy(static id => id)];
        string areaM2 = maxM2.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        DimLineJournal.LogStageMessage(DimLineStyles.SmallRoom, "small-room " + string.Join(",", roomIds) + " " + areaM2 + " m2");

        List<DimLine> afterPairs = DropSmallPairs(lines, context, stripParallel);
        return [.. RoomLineMerger.MergeInsideRoom(
            afterPairs,
            context,
            DimensionThresholds.CollinearGapMm,
            DimensionThresholds.SmallRoomCollinearPerpMm,
            smallRoom: true)
            .Select(line => context.PrepareAndScoreLine(line.PerpendicularOnly ? line.WithoutShift() : line))];
    }

    /// <summary>Scores all room and perimeter lines together (including cross-plan crowding) and logs compact coefficients.</summary>
    internal static (List<List<DimLine>> Rooms, List<DimLine> Perimeter) ScoreAllLines(
        IReadOnlyList<List<DimLine>> roomLines,
        IReadOnlyList<DimLine> perimeter,
        DimLineContext context,
        bool logToSmallRoom)
    {
        var combined = new List<DimLine>(roomLines.Sum(static list => list.Count) + perimeter.Count);
        foreach (List<DimLine> lines in roomLines)
        {
            foreach (DimLine line in lines)
            {
                combined.Add(context.PrepareAndScoreLine(line));
            }
        }

        foreach (DimLine line in perimeter)
        {
            combined.Add(context.PrepareAndScoreLine(line));
        }

        List<DimLine> scored = DimLineCrowding.RecalculateCrowdingAndCrossings(combined, context.GapObstacles);
        if (logToSmallRoom)
        {
            foreach (DimLine line in scored)
            {
                if (line.TraceId != 0 && line.Score is DimLineScore score)
                {
                    DimLineJournal.LogStageMessage(DimLineStyles.SmallRoom, "#" + line.TraceId + " L=" + score.ToCompactString());
                }
            }
        }

        var scoredRooms = new List<List<DimLine>>(roomLines.Count);
        int offset = 0;
        for (int i = 0; i < roomLines.Count; i++)
        {
            int count = roomLines[i].Count;
            scoredRooms.Add(scored.GetRange(offset, count));
            offset += count;
        }

        return (scoredRooms, scored.GetRange(offset, perimeter.Count));
    }

    /// <summary>Refreshes crowding and crossing counts across all surviving room and perimeter lines.</summary>
    internal static (List<DimLine> Rooms, List<DimLine> Perimeter) RefreshCrossPlanCrowding(
        IReadOnlyList<DimLine> rooms,
        IReadOnlyList<DimLine> perimeter,
        IReadOnlyList<PlanWallAxes.Axis> gapObstacles)
    {
        List<DimLine> scored = DimLineCrowding.RecalculateCrowdingAndCrossings([.. rooms, .. perimeter], gapObstacles);
        return (scored.GetRange(0, rooms.Count), scored.GetRange(rooms.Count, perimeter.Count));
    }

    private static DimLine RemoveInsulationBoundaries(DimLine line, View view)
    {
        var removed = new HashSet<long>();
        BoundaryWeightSelection? selection = null;
        foreach (ElementId id in line.BoundaryElementIds)
        {
            long raw = ElementIdHelper.GetRaw(id);
            Element? element = view.Document.GetElement(id);
            if (element is Grid)
            {
                continue;
            }

            (BoundaryWeight weight, string reason) = BoundaryWeightResolver.ResolveWeightWithReason(element, view);
            if (weight == BoundaryWeight.Insulation)
            {
                removed.Add(raw);
                continue;
            }

            var candidate = new BoundaryWeightSelection(weight, raw, reason);
            selection = BoundaryWeightSelection.ChoosePreferredBoundary(selection, candidate, line.HostId);
        }

        BoundaryWeightSelection selected = selection ?? new(BoundaryWeight.Invisible, 0, string.Empty);
        DimLineJournal.LogStageMessage(DimLineStyles.SmallRoom, "#" + line.TraceId + " insulation "
            + string.Join(",", removed.OrderBy(static id => id)) + " weight=" + selected.Weight);
        return line with
        {
            OwnBoundaryElementIds = [.. line.OwnBoundaryElementIds.Where(id => !removed.Contains(ElementIdHelper.GetRaw(id)))],
            Adopted = line.Adopted.Where(pair => !removed.Contains(pair.Key)).ToDictionary(static pair => pair.Key, static pair => pair.Value),
            DimensionElementIds = [.. line.DimensionElementIds.Where(id => !removed.Contains(id))],
            Weight = selected.Weight,
            HostId = selected.HostId,
            WeightWhy = selected.Why,
        };
    }

    private static List<DimLine> DropSmallPairs(
        IReadOnlyList<DimLine> lines,
        DimLineContext context,
        bool stripParallel)
    {
        IReadOnlyList<DimLine> scored = lines.All(static line => line.Score is not null)
            ? lines
            : DimLineCrowding.RecalculateCrowdingAndCrossings([.. lines.Select(context.PrepareAndScoreLine)], context.GapObstacles);
        LineFacts[] facts = [.. scored.Select(static line => new LineFacts(line))];
        var drop = new bool[facts.Length];
        IReadOnlyList<int> GetOtherLineIndices(int lineIndex) => [.. Enumerable.Range(0, facts.Length).Where(other => other != lineIndex)];
        OppositePass.ResolveOpposingPairs(
            facts.Length,
            GetOtherLineIndices,
            (lineIndex, siblingIndex) => IsSmallPair(facts[lineIndex].Line, facts[siblingIndex].Line),
            (lineIndex, siblingIndex) => RoomMergePair.CompareSmallRoomPriority(facts[lineIndex].Line, facts[siblingIndex].Line),
            (winner, loser) => facts[winner].Line = stripParallel
                ? ToPerpendicularOnly(AbsorbAtLoserAxis(facts[winner].Line, facts[loser].Line))
                : context.PrepareAndScoreLine(AbsorbAtLoserAxis(facts[winner].Line, facts[loser].Line)),
            drop,
            i => RoomMergePair.SmallRoomScore(facts[i].Line),
            CanTake);
        if (!stripParallel)
        {
            return CollectRetainedLines(facts, drop);
        }

        return [.. CollectRetainedLines(facts, drop).Select(line => line.PerpendicularOnly ? line : ToPerpendicularOnly(line))];

        bool CanTake(int winner, int loser)
        {
            DimLine won = facts[winner].Line;
            DimLine lost = facts[loser].Line;
            DimLineJournal.LogStageMessage(DimLineStyles.SmallRoom, "#" + won.TraceId + ">#" + lost.TraceId
                + " small-room adjusted=" + DimLineScore.FormatValue(RoomMergePair.SmallRoomScore(won))
                + "/" + DimLineScore.FormatValue(RoomMergePair.SmallRoomScore(lost))
                + " " + won.Score?.ToCompactString() + " / " + lost.Score?.ToCompactString()
                + " len " + DimLineScore.FormatValue(UnitManager.FootToWholeMm(won.Length))
                + "/" + DimLineScore.FormatValue(UnitManager.FootToWholeMm(lost.Length)));
            return CanRetainAxis(won, lost, context.Own);
        }

        DimLine ToPerpendicularOnly(DimLine line)
        {
            DimLine reached = line.WithAdopted(
                RoomLineReach.CollectReachHosts(line, context.WallAxes).Select(ElementIdHelper.Create),
                "reach");
            DimLine filtered = KeepOnlyPerpendicular(reached, context.ById);
            if (!ReferenceEquals(filtered, reached))
            {
                DimLineJournal.LogStageMessage(DimLineStyles.SmallRoom, "#" + filtered.TraceId + " perp "
                    + string.Join(",", filtered.BoundaryElementIds.Select(ElementIdHelper.GetRaw).OrderBy(static id => id)));
            }

            return context.PrepareAndScoreLine(filtered with { PerpendicularOnly = true });
        }
    }

    private static bool IsSmallPair(DimLine line, DimLine sibling)
    {
        MergeFrame pair = MergeFrame.Create(line, sibling);
        double gapMm = pair.GetGapLimitForShift(DimensionThresholds.SmallRoomCollinearPerpMm);
        return GetGeometryRejectionReason(pair, gapMm, DimensionThresholds.CollinearGapMm) is null;
    }

    private static bool CanRetainAxis(DimLine winner, DimLine loser, ILookup<long, PlanWallAxes.Axis> own)
    {
        string? miss = GetRetainedAxisRejectionReason(MergeFrame.Create(winner, loser), loser, own);
        if (miss is null)
        {
            return true;
        }

        int firstTrace = Math.Min(winner.TraceId, loser.TraceId);
        int secondTrace = Math.Max(winner.TraceId, loser.TraceId);
        DimLineJournal.LogStageMessage(DimLineStyles.SmallRoom, "#" + firstTrace + "+#" + secondTrace + " " + miss);
        return false;
    }

    private static string? GetGeometryRejectionReason(MergeFrame pair, double perpMm, double endsMm)
    {
        if (!VectorHelper.IsParallel(pair.Frame.Direction, pair.Item.Direction))
        {
            return "angle";
        }

        if (!pair.AreParallelWithinGap(perpMm))
        {
            return "perp " + DimLineLogText.FormatFeetAsWholeMm(Math.Abs(pair.Frame.PerpOffset - pair.ItemPerpOffset)) + ">" + DimLineLogText.FormatMillimeters(perpMm);
        }

        return pair.HaveMatchingEnds(endsMm) ? null : "ends";
    }

    private static string? GetRetainedAxisRejectionReason(MergeFrame pair, DimLine loser, ILookup<long, PlanWallAxes.Axis> own)
    {
        double keptPerp = ReferenceEquals(loser, pair.Frame) ? pair.Frame.PerpOffset : pair.ItemPerpOffset;
        return RoomMergePair.GetOwnWallRejectionReason(pair, keptPerp, own);
    }

    private static DimLine AbsorbLineData(DimLine won, DimLine lost)
    {
        DimLine taken = won with
        {
            Rooms = DimLine.UnionRooms(won, lost),
            EnteredRooms = DimLine.UnionEnteredRooms(won, lost),
            RoomlessSpans = [.. won.RetainedRoomlessSpans(), .. lost.RetainedRoomlessSpans()],
            DimensionElementIds = DimLine.UnionDimensionElementIds([won, lost]),
        };
        taken = taken.WithAdopted(
            lost.BoundaryElementIds,
            DimLineLogText.FormatOppositeRoomReason(lost.Rooms.Select(static room => ElementIdHelper.GetRaw(room.Id))));
        return taken.WithAdopted(lost.DimensionElementIds.Select(ElementIdHelper.Create), string.Empty);
    }

    private static DimLine AbsorbAtLoserAxis(DimLine won, DimLine lost)
    {
        (_, _, double lostPerp) = lost.ProjectInto(won);
        XYZ shift = won.ShiftNormal;
        double perp = lostPerp;
        if (won.HasOpposingShift(lost))
        {
            shift = shift.Negate();
            perp = -perp;
        }

        return AbsorbLineData(won, lost) with { ShiftNormal = shift, PerpOffset = perp };
    }

    private static DimLine KeepOnlyPerpendicular(DimLine line, ILookup<long, PlanWallAxes.Axis> wallsById)
        => line.KeepBoundaryIds(raw => wallsById[raw].Any(wall => SegmentMergePredicate.ArePerpendicular(line.Direction, wall.Direction)));

    private static List<DimLine> CollectRetainedLines(LineFacts[] facts, bool[] drop)
        => [.. facts.Where((_, index) => !drop[index]).Select(static fact => fact.Line)];

    private sealed class LineFacts(DimLine scored)
    {
        public DimLine Line { get; internal set; } = scored;
    }
}
