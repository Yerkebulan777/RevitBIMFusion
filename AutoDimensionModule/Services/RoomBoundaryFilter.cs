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

            int[] holes = [.. Enumerable.Range(0, lines.Count).Where(index => lines[index].Weight == BoundaryWeight.RoomHole)];
            DimLine[] keptLines = [.. lines];
            var dropped = new bool[lines.Count];
            if (holes.Length >= 2)
            {
                List<DimLine> scoredHoles = [.. holes.Select(index => DimLineCrowding.RecalculateCrowdingAndCrossings(
                    context.PrepareAndScoreLine(lines[index]),
                    lines,
                    context.GapWalls))];
                LineFacts[] facts = [.. scoredHoles.Select(static line => new LineFacts(line))];
                var holeDrop = new bool[holes.Length];
                DropRoomHoleDuplicates(facts, holeDrop, context.Own);
                for (int hole = 0; hole < holes.Length; hole++)
                {
                    dropped[holes[hole]] = holeDrop[hole];
                    keptLines[holes[hole]] = facts[hole].Line;
                }
            }

            return [.. keptLines
                .Where((_, index) => !dropped[index])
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
            .Select(context.PrepareAndScoreLine)];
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
            StrippedIds = [.. line.StrippedIds.Where(id => !removed.Contains(id))],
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
        LineFacts[] facts = [.. DimLineCrowding
            .RecalculateCrowdingAndCrossings([.. lines.Select(context.PrepareAndScoreLine)], context.GapWalls)
            .Select(static line => new LineFacts(line))];
        var drop = new bool[facts.Length];
        IReadOnlyList<int> GetOtherLineIndices(int lineIndex) => [.. Enumerable.Range(0, facts.Length).Where(other => other != lineIndex)];
        DropRoomHoleDuplicates(facts, drop, context.Own);
        OppositePass.ResolveOpposingPairs(
            facts.Length,
            GetOtherLineIndices,
            (lineIndex, siblingIndex) => IsSmallPair(facts[lineIndex].Line, facts[siblingIndex].Line),
            (lineIndex, siblingIndex) => RoomMergePair.CompareSmallRoomPriority(facts[lineIndex].Line, facts[siblingIndex].Line),
            (winner, loser) => facts[winner].Line = stripParallel
                ? ToPerpendicularOnly(AbsorbAtLoserAxis(facts[winner].Line, facts[loser].Line))
                : context.PrepareAndScoreLine(AbsorbAtLoserAxis(facts[winner].Line, facts[loser].Line)),
            drop,
            i => facts[i].Line.Score!.Value.Total,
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
            DimLineJournal.LogStageMessage(DimLineStyles.SmallRoom, DimLineScore.FormatComparison(
                won.TraceId, lost.TraceId, "small-room", won.Score!.Value, lost.Score!.Value,
                UnitManager.FootToWholeMm(won.Length), UnitManager.FootToWholeMm(lost.Length)));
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

    private static void DropRoomHoleDuplicates(LineFacts[] facts, bool[] drop, ILookup<long, PlanWallAxes.Axis> own)
    {
        for (int lineIndex = 0; lineIndex < facts.Length; lineIndex++)
        {
            for (int siblingIndex = lineIndex + 1; siblingIndex < facts.Length; siblingIndex++)
            {
                DimLine line = facts[lineIndex].Line;
                DimLine sibling = facts[siblingIndex].Line;
                if (!drop[lineIndex] && !drop[siblingIndex]
                    && GetOpeningPairRejectionReason(line, sibling) is string miss
                    && (line.Weight == BoundaryWeight.RoomHole || sibling.Weight == BoundaryWeight.RoomHole))
                {
                    int firstTrace = Math.Min(line.TraceId, sibling.TraceId);
                    int secondTrace = Math.Max(line.TraceId, sibling.TraceId);
                    DimLineJournal.LogStageMessage(DimLineStyles.SmallRoom,
                        "#" + firstTrace + "+#" + secondTrace + " roomhole-skip " + miss);
                }
            }
        }

        OppositePass.ResolveOpposingPairs(
            facts.Length,
            index => [.. Enumerable.Range(0, facts.Length).Where(other => other != index)],
            (line, sibling) => GetOpeningPairRejectionReason(facts[line].Line, facts[sibling].Line) is null,
            (line, sibling) => CompareOpeningLines(facts[line].Line, facts[sibling].Line),
            (winner, loser) =>
            {
                facts[winner].Line = facts[winner].Line with { Oppose = "roomhole-dup #" + facts[loser].Line.TraceId };
                double loserCrowding = facts[loser].Line.Score!.Value.Crowding;
                double winnerCrowding = facts[winner].Line.Score!.Value.Crowding;
                DimLineJournal.LogStageMessage(DimLineStyles.SmallRoom,
                    "#" + facts[loser].Line.TraceId + "→#" + facts[winner].Line.TraceId + " roomhole-dup"
                    + (loserCrowding > 0 || winnerCrowding > 0
                        ? " crowd " + DimLineScore.FormatValue(loserCrowding) + "/" + DimLineScore.FormatValue(winnerCrowding)
                        : string.Empty));
            },
            drop,
            i => facts[i].Line.Score!.Value.Total,
            (winner, loser) => CanRetainAxis(facts[winner].Line, facts[loser].Line, own));
    }

    private static bool IsSmallPair(DimLine line, DimLine sibling)
    {
        MergeFrame pair = MergeFrame.Create(line, sibling);
        double gapMm = pair.GetGapLimitForShift(DimensionThresholds.SmallRoomCollinearPerpMm);
        return GetGeometryRejectionReason(pair, gapMm, DimensionThresholds.CollinearGapMm) is null;
    }

    private static string? GetOpeningPairRejectionReason(DimLine line, DimLine sibling)
    {
        if (line.Weight != BoundaryWeight.RoomHole || sibling.Weight != BoundaryWeight.RoomHole)
        {
            return "weight=" + line.Weight + "/" + sibling.Weight;
        }

        if (!line.HasOpposingShift(sibling))
        {
            return "normals";
        }

        MergeFrame pair = MergeFrame.Create(line, sibling);
        return GetGeometryRejectionReason(pair, DimensionThresholds.SmallRoomCollinearPerpMm, DimensionThresholds.CollinearGapMm);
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
        string kind = winner.Weight == BoundaryWeight.RoomHole && loser.Weight == BoundaryWeight.RoomHole ? " roomhole-skip " : " ";
        DimLineJournal.LogStageMessage(DimLineStyles.SmallRoom, "#" + firstTrace + "+#" + secondTrace + kind + miss);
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

    private static int CompareOpeningLines(DimLine line, DimLine sibling)
    {
        int byScore = DimLineScore.Compare(sibling.Score!.Value, line.Score!.Value);
        return byScore != 0 ? byScore : DimLine.CompareShiftDirection(line, sibling);
    }

    private static DimLine AbsorbLineData(DimLine won, DimLine lost)
    {
        DimLine taken = won with
        {
            Rooms = DimLine.UnionRooms(won, lost),
            EnteredRooms = DimLine.UnionEnteredRooms(won, lost),
            DimensionElementIds = DimLine.UnionDimensionElementIds([won, lost]),
            StrippedIds = [.. won.StrippedIds.Union(lost.StrippedIds)],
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
