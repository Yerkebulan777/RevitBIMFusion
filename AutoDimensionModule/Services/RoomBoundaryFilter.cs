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
                DimLine[] source = [.. lines];
                List<DimLine> scoredHoles = [.. holes.Select(index => DimLineCrowding.Apply(
                    context.PrepareAndScoreLine(source[index]),
                    source,
                    context.GapWalls))];
                LineFacts[] facts = [.. scoredHoles.Select(static line => new LineFacts(line))];
                var holeDrop = new bool[holes.Length];
                DropRoomHoleDuplicates(facts, holeDrop, context.Own);
                for (int hole = 0; hole < holes.Length; hole++)
                {
                    dropped[holes[hole]] = holeDrop[hole];
                    keptLines[holes[hole]] = lines[holes[hole]] with { Oppose = facts[hole].Line.Oppose };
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
            .Apply([.. lines.Select(context.PrepareAndScoreLine)], context.GapWalls)
            .Select(static line => new LineFacts(line))];
        var drop = new bool[facts.Length];
        IReadOnlyList<int> GetOtherLineIndices(int lineIndex) => [.. Enumerable.Range(0, facts.Length).Where(other => other != lineIndex)];
        DropRoomHoleDuplicates(facts, drop, context.Own);
        OppositePass.ResolveOpposingPairs(
            facts.Length,
            GetOtherLineIndices,
            (lineIndex, siblingIndex) => IsSmallPair(facts[lineIndex].Line, facts[siblingIndex].Line, context.Own),
            (lineIndex, siblingIndex) => CompareSmallRoomLines(facts[lineIndex].Line, facts[siblingIndex].Line),
            (winner, loser) => facts[winner].Line = stripParallel
                ? ToPerpendicularOnly(AbsorbAtLoserAxis(facts[winner].Line, facts[loser].Line))
                : context.PrepareAndScoreLine(AbsorbAtLoserAxis(facts[winner].Line, facts[loser].Line)),
            drop);
        if (!stripParallel)
        {
            return CollectRetainedLines(facts, drop);
        }

        return [.. CollectRetainedLines(facts, drop).Select(line => line.PerpendicularOnly ? line : ToPerpendicularOnly(line))];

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
                if (drop[lineIndex] || drop[siblingIndex])
                {
                    continue;
                }

                DimLine line = facts[lineIndex].Line;
                DimLine sibling = facts[siblingIndex].Line;
                if (GetOpeningPairRejectionReason(line, sibling, own) is string miss)
                {
                    if (line.Weight == BoundaryWeight.RoomHole || sibling.Weight == BoundaryWeight.RoomHole)
                    {
                        (int first, int second) = line.TraceId < sibling.TraceId ? (lineIndex, siblingIndex) : (siblingIndex, lineIndex);
                        DimLineJournal.LogStageMessage(DimLineStyles.SmallRoom,
                            "#" + facts[first].Line.TraceId + "+#" + facts[second].Line.TraceId + " roomhole-skip " + miss);
                    }

                    continue;
                }

                int compare = CompareOpeningLines(line, sibling);
                if (compare == 0)
                {
                    continue;
                }

                int loser = compare > 0 ? lineIndex : siblingIndex;
                int winner = compare > 0 ? siblingIndex : lineIndex;
                drop[loser] = true;
                facts[winner].Line = facts[winner].Line with { Oppose = "roomhole-dup #" + facts[loser].Line.TraceId };
                double loserCrowding = facts[loser].Line.Score!.Value.Crowding;
                double winnerCrowding = facts[winner].Line.Score!.Value.Crowding;
                DimLineJournal.LogStageMessage(DimLineStyles.SmallRoom,
                    "#" + facts[loser].Line.TraceId + "→#" + facts[winner].Line.TraceId + " roomhole-dup"
                    + (loserCrowding > 0 || winnerCrowding > 0
                        ? " crowd " + DimLineScore.FormatValue(loserCrowding) + "/" + DimLineScore.FormatValue(winnerCrowding)
                        : string.Empty));
            }
        }
    }

    private static bool IsSmallPair(DimLine line, DimLine sibling, ILookup<long, PlanWallAxes.Axis> own)
    {
        MergeFrame pair = MergeFrame.Create(line, sibling);
        if (GetGeometryRejectionReason(pair, pair.GetGapLimitForShift(DimensionThresholds.SmallRoomCollinearPerpMm), DimensionThresholds.CollinearGapMm) is not null)
        {
            return false;
        }

        DimLine loser = RoomMergePair.CompareSmallRoomPriority(line, sibling) > 0 ? line : sibling;
        if (GetRetainedAxisRejectionReason(pair, loser, own) is string miss)
        {
            int firstTrace = Math.Min(line.TraceId, sibling.TraceId);
            int secondTrace = Math.Max(line.TraceId, sibling.TraceId);
            DimLineJournal.LogStageMessage(DimLineStyles.SmallRoom, "#" + firstTrace + "+#" + secondTrace + " " + miss);
            return false;
        }

        return true;
    }

    private static string? GetOpeningPairRejectionReason(DimLine line, DimLine sibling, ILookup<long, PlanWallAxes.Axis> own)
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
        if (GetGeometryRejectionReason(pair, DimensionThresholds.SmallRoomCollinearPerpMm, DimensionThresholds.CollinearGapMm) is string miss)
        {
            return miss;
        }

        DimLine loser = CompareOpeningLines(line, sibling) > 0 ? line : sibling;
        return GetRetainedAxisRejectionReason(pair, loser, own);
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
        return byScore != 0 ? byScore : DimLine.CompareTieBreak(line, sibling);
    }

    private static int CompareSmallRoomLines(DimLine line, DimLine sibling)
    {
        DimLineJournal.LogStageMessage(DimLineStyles.SmallRoom, DimLineScore.FormatComparison(
            sibling.TraceId, line.TraceId, "small-room", sibling.Score!.Value, line.Score!.Value,
            UnitManager.FootToWholeMm(sibling.Length), UnitManager.FootToWholeMm(line.Length)));
        return RoomMergePair.CompareSmallRoomPriority(line, sibling);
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
