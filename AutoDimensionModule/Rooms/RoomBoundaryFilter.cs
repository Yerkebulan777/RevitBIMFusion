using Autodesk.Revit.DB;
using AutoDimensionModule.Journal;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Merging;
using AutoDimensionModule.Selection;
using AutoDimensionModule.Settings;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Rooms;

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

    public static List<DimLine> MergeShiftedLines(IReadOnlyList<DimLine> lines, DimLineContext context)
    {
        List<DimLine> merged = RoomLineMerger.MergeInsideRoom(
            lines,
            context,
            DimensionThresholds.ContourCollinearPerpMm,
            DimensionThresholds.ContourCollinearPerpMm);

        // Снимок печатает причину сдвига только у выживших линий, поглощённые слиянием называются здесь.
        HashSet<int> kept = [.. merged.Select(static line => line.TraceId)];
        foreach (DimLine line in lines.Where(line => line.OffsetWhy.Length > 0 && !kept.Contains(line.TraceId)))
        {
            DimLineJournal.LogStageMessage(DimLineStyles.Rooms, $"merged #{line.TraceId} {line.OffsetWhy}");
        }

        return merged;
    }

    public static List<DimLine> DropShort(IReadOnlyList<DimLine> lines)
    {
        // Отсеянная линия не попадает ни в один снимок, поэтому журнал называет её здесь.
        foreach (DimLine line in lines.Where(static line => !line.MeetsMinimumLength))
        {
            DimLineJournal.LogStageMessage(DimLineStyles.Rooms, $"dropped #{line.TraceId} {DimLineSnapshots.FormatLineFacts(line)}");
        }

        return [.. lines.Where(static line => line.MeetsMinimumLength)];
    }

    public static List<DimLine> FilterSmallRoomLines(
        IReadOnlyList<DimLine> lines,
        DimLineContext context,
        Func<DimLine, bool>? occupiedOutsideRoom = null)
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

        List<DimLine> afterPairs = DropSmallPairs(lines, context, occupiedOutsideRoom);
        return [.. RoomLineMerger.MergeInsideRoom(
            afterPairs,
            context,
            DimensionThresholds.CollinearGapMm,
            DimensionThresholds.SmallRoomCollinearPerpMm,
            smallRoom: true, occupiedOutsideRoom: occupiedOutsideRoom)
            .Select(context.PrepareAndScoreLine)];
    }

    internal static double MaxRoomAreaM2(IReadOnlyList<DimLine> lines)
    {
        double maxFtSq = lines.SelectMany(static line => line.Rooms)
            .Select(static room => room.IsoperimetricAreaFtSq)
            .DefaultIfEmpty(double.NegativeInfinity)
            .Max();
        return double.IsNegativeInfinity(maxFtSq) ? double.MaxValue : UnitManager.FootSqToMeterSq(maxFtSq);
    }

    /// <summary>Scores all room and perimeter lines together (including cross-plan crowding).</summary>
    internal static (List<List<DimLine>> Rooms, List<DimLine> Perimeter) ScoreAllLines(
        IReadOnlyList<List<DimLine>> roomLines,
        IReadOnlyList<DimLine> perimeter,
        DimLineContext context)
    {
        List<DimLine> scored = context.Score([.. roomLines.SelectMany(static lines => lines), .. perimeter]);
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
        DimLineContext context,
        Func<DimLine, bool>? occupiedOutsideRoom)
    {
        DimLine[] candidates = lines.All(static line => line.Score is not null) ? [.. lines] : [.. context.Score(lines)];
        var drop = new bool[candidates.Length];
        int[] indices = [.. Enumerable.Range(0, candidates.Length)];
        DimLine? accepted = null;
        OppositePass.ResolveOpposingPairs(
            candidates.Length,
            _ => indices,
            (i, j) => i != j && IsSmallPair(candidates[i], candidates[j]),
            (i, j) => DimLine.CompareShiftDirection(candidates[i], candidates[j]),
            (winner, _) => candidates[winner] = accepted!,
            drop,
            i => candidates[i].Score!.Value.Total,
            CanTake);
        return [.. candidates.Where((_, index) => !drop[index])];

        bool CanTake(int winner, int loser)
        {
            DimLine won = candidates[winner];
            DimLine lost = candidates[loser];
            string? miss = RoomMergePair.GetOwnWallRejectionReason(won, lost, won.PerpOffset, context.Own, DimLineStyles.SmallRoom);
            if (miss is null)
            {
                accepted = context.PrepareAndScoreLine(AbsorbLineData(won, lost));
                miss = RoomMergePair.GetMeasuredSegmentRejection(accepted, context.Own);
            }

            if (miss is null)
            {
                DimLine[] neighbours = [.. candidates.Where((_, k) => !drop[k] && k != winner && k != loser)];
                if (!RoomLineMerger.TryCompleteAxis(accepted!, neighbours, TryAbsorb, out var steps)
                    || occupiedOutsideRoom?.Invoke(steps.Count == 0 ? accepted! : steps[^1].Joined) == true)
                {
                    miss = "occupied axis";
                }
                else
                {
                    foreach (var step in steps)
                    {
                        drop[Array.FindIndex(candidates, line => ReferenceEquals(line, step.Other))] = true;
                        accepted = step.Joined;
                    }
                }
            }

            if (miss is not null)
            {
                int firstTrace = Math.Min(won.TraceId, lost.TraceId);
                int secondTrace = Math.Max(won.TraceId, lost.TraceId);
                DimLineJournal.LogStageMessage(DimLineStyles.SmallRoom, "#" + firstTrace + "+#" + secondTrace + " small-room stay " + miss);
                return false;
            }

            DimLineJournal.LogStageMessage(DimLineStyles.SmallRoom, "#" + won.TraceId + ">#" + lost.TraceId
                + " small-room " + DimLineScore.FormatValue(won.Score!.Value.Total)
                + "/" + DimLineScore.FormatValue(lost.Score!.Value.Total)
                + " len " + DimLineScore.FormatValue(UnitManager.FootToWholeMm(won.Length))
                + "/" + DimLineScore.FormatValue(UnitManager.FootToWholeMm(lost.Length)));
            return true;
        }

        DimLine? TryAbsorb(DimLine won, DimLine lost, DimLine[] remaining)
        {
            if (!IsSmallPair(won, lost) || RoomMergePair.CompareSmallRoomPriority(won, lost) >= 0
                || RoomMergePair.GetOwnWallRejectionReason(won, lost, won.PerpOffset, context.Own, DimLineStyles.SmallRoom) is not null)
            {
                return null;
            }

            DimLine result = context.PrepareAndScoreLine(AbsorbLineData(won, lost));
            return RoomMergePair.GetMeasuredSegmentRejection(result, context.Own) is null ? result : null;
        }
    }

    private static bool IsSmallPair(DimLine line, DimLine sibling)
    {
        MergeFrame pair = MergeFrame.Create(line, sibling);
        return pair.AreParallelWithinGap(DimensionThresholds.SmallRoomCollinearPerpMm)
            && pair.HaveMatchingEnds(DimensionThresholds.CollinearGapMm);
    }

    private static DimLine AbsorbLineData(DimLine won, DimLine lost)
    {
        if (won.Length < lost.Length)
        {
            won = won.ExtendToCover(lost);
        }

        DimLine taken = won with
        {
            OpposingParents = won.MergeOpposingParents(lost),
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
}
