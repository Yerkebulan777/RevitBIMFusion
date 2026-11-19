using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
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
        double maxM2 = MaxRoomAreaM2(lines);
        if (RoomIsoperimetricArea.Classify(maxM2) != RoomSize.Small)
        {
            if (maxM2 < double.MaxValue)
            {
                string skipM2 = maxM2.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
                DimLineJournal.LogStageMessage(DimLineStyles.SmallRoom, "skip-pairs " + skipM2 + " m2");
            }

            return [.. lines];
        }

        long[] roomIds = [.. lines
            .SelectMany(static line => line.Rooms)
            .Select(static room => ElementIdHelper.GetRaw(room.Id))
            .Distinct()
            .OrderBy(static id => id)];
        string areaM2 = maxM2.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        DimLineJournal.LogStageMessage(DimLineStyles.SmallRoom, "small-room " + string.Join(",", roomIds) + " " + areaM2 + " m2");

        List<DimLine> afterPairs = DropSmallPairs(lines, context);
        return [.. RoomLineMerger.MergeInsideRoom(
            afterPairs,
            context,
            DimensionThresholds.CollinearGapMm,
            DimensionThresholds.SmallRoomCollinearPerpMm,
            smallRoom: true)
            .Select(context.PrepareAndScoreLine)];
    }

    internal static double MaxRoomAreaM2(IReadOnlyList<DimLine> lines)
    {
        double maxFtSq = double.NegativeInfinity;
        foreach (DimLine line in lines)
        {
            foreach (RoomRef room in line.Rooms)
            {
                maxFtSq = Math.Max(maxFtSq, room.IsoperimetricAreaFtSq);
            }
        }

        return double.IsNegativeInfinity(maxFtSq) ? double.MaxValue : UnitManager.FootSqToMeterSq(maxFtSq);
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

        List<DimLine> scored = context.RefreshCrowding(combined);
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
        DimLineContext context)
    {
        List<DimLine> scored = context.RefreshCrowding([.. rooms, .. perimeter]);
        return (scored.GetRange(0, rooms.Count), scored.GetRange(rooms.Count, perimeter.Count));
    }

    private static List<DimLine> DropSmallPairs(
        IReadOnlyList<DimLine> lines,
        DimLineContext context)
    {
        IReadOnlyList<DimLine> scored = lines.All(static line => line.Score is not null)
            ? lines
            : context.RefreshCrowding([.. lines.Select(context.PrepareAndScoreLine)]);
        LineFacts[] facts = [.. scored.Select(static line => new LineFacts(line))];
        var drop = new bool[facts.Length];
        int[] indices = [.. Enumerable.Range(0, facts.Length)];
        OppositePass.ResolveOpposingPairs(
            facts.Length,
            _ => indices,
            (lineIndex, siblingIndex) => lineIndex != siblingIndex && IsSmallPair(facts[lineIndex].Line, facts[siblingIndex].Line),
            (lineIndex, siblingIndex) => DimLine.CompareShiftDirection(facts[lineIndex].Line, facts[siblingIndex].Line),
            (winner, loser) => facts[winner].Line = context.PrepareAndScoreLine(AbsorbLineData(facts[winner].Line, facts[loser].Line)),
            drop,
            i => facts[i].Line.Score!.Value.Total,
            CanTake);
        return CollectRetainedLines(facts, drop);

        bool CanTake(int winner, int loser)
        {
            DimLine won = facts[winner].Line;
            DimLine lost = facts[loser].Line;
            DimLineJournal.LogStageMessage(DimLineStyles.SmallRoom, "#" + won.TraceId + ">#" + lost.TraceId
                + " small-room score=" + DimLineScore.FormatValue(won.Score!.Value.Total)
                + "/" + DimLineScore.FormatValue(lost.Score!.Value.Total)
                + " " + won.Score?.ToCompactString() + " / " + lost.Score?.ToCompactString()
                + " len " + DimLineScore.FormatValue(UnitManager.FootToWholeMm(won.Length))
                + "/" + DimLineScore.FormatValue(UnitManager.FootToWholeMm(lost.Length)));
            return CanRetainAxis(won, lost, context.Own);
        }
    }

    private static bool IsSmallPair(DimLine line, DimLine sibling)
    {
        MergeFrame pair = MergeFrame.Create(line, sibling);
        return pair.AreParallelWithinGap(DimensionThresholds.SmallRoomCollinearPerpMm)
            && pair.HaveMatchingEnds(DimensionThresholds.CollinearGapMm);
    }

    private static bool CanRetainAxis(DimLine winner, DimLine loser, ILookup<long, PlanWallAxes.Axis> own)
    {
        string? miss = RoomMergePair.GetPairWallDistanceRejection(
            winner.BoundaryRawIds.SelectMany(id => own[id]),
            loser.BoundaryRawIds.SelectMany(id => own[id]),
            winner.ShiftNormal, winner.PerpOffset, winner.TraceId, loser.TraceId);
        if (miss is null)
        {
            return true;
        }

        int firstTrace = Math.Min(winner.TraceId, loser.TraceId);
        int secondTrace = Math.Max(winner.TraceId, loser.TraceId);
        DimLineJournal.LogStageMessage(DimLineStyles.SmallRoom, "#" + firstTrace + "+#" + secondTrace + " " + miss);
        return false;
    }

    private static DimLine AbsorbLineData(DimLine won, DimLine lost)
    {
        if (won.Length < lost.Length)
        {
            won = won.ExtendToCover(lost);
        }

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

    private static List<DimLine> CollectRetainedLines(LineFacts[] facts, bool[] drop)
        => [.. facts.Where((_, index) => !drop[index]).Select(static fact => fact.Line)];

    private sealed class LineFacts(DimLine scored)
    {
        public DimLine Line { get; internal set; } = scored;
    }
}
