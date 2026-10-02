using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryFilter
{
    public static List<DimLine> MergeNested(IReadOnlyList<DimLine> lines, IReadOnlyList<RoomHoleGridReach.Axis> walls)
        => RoomLineMerger.MergeGreedy(
            lines.Select(line => line.WithWallAxis(walls)).ToList(),
            UnitManager.MmToFoot(DimensionThresholds.FilterPairMaxPerpMm),
            (left, right) => RoomLineMerger.TryMergeNested(left, right, walls));

    public static List<DimLine> DropShort(IReadOnlyList<DimLine> lines)
        => [.. lines.Where(static line => line.Weight != BoundaryWeight.Invisible
            && UnitManager.FootToWholeMm(line.Length) >= line.Weight.MinLengthMm(DimLineLogText.IsCardinal(line.Direction)))];

    // Вложенный охват, нормали сдвига друг на друга.
    // Общий BoundaryElementId — полный поперечный порог; без него — втрое меньше.
    // Зазор меряется здесь: перестановка 07–11 иначе оставляет периметру WallGapMm = 0.
    public static List<DimLine> DropOpposite(
        IReadOnlyList<DimLine> lines,
        DimensionReferenceCounter references,
        IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        DimLine[] measured = [.. lines.Select(line => line with
        {
            WallGapMm = RoomHoleGridReach.AxisGapMm(line.Span, walls),
        })];
        LineFacts[] facts = Snapshot(measured, references.ScoreOf);
        var drop = new bool[facts.Length];
        Dictionary<ElementId, List<int>> byBoundaryElement = BuildBoundaryElementIndex(facts);
        int[][] unshared = UnsharedClose(facts);
        OppositePass.Run(
            facts.Length,
            lineIndex => Candidates(byBoundaryElement, facts[lineIndex].Line, lineIndex, unshared[lineIndex]),
            (lineIndex, siblingIndex) => IsOppositePair(facts[lineIndex].Line, facts[siblingIndex].Line, walls),
            (lineIndex, siblingIndex) =>
            {
                LineFacts line = facts[lineIndex];
                LineFacts sibling = facts[siblingIndex];
                DimLineJournal.Note(DimLineStyles.Opposite, DimLineScore.Trace(
                    sibling.Line.TraceId, line.Line.TraceId, "opposite", sibling.Score, line.Score));
                return DimLineScore.Compare(sibling.Score, line.Score);
            },
            (winner, loser) => TakeFrom(facts, byBoundaryElement, winner, loser),
            drop);
        return Kept(facts, drop);
    }

    // Сначала однонаправленные, потом и встречные — в одну ось посередине. Зазор до стены пару не решает.
    public static List<DimLine> MergeContinuations(IReadOnlyList<DimLine> lines, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        double padFt = UnitManager.MmToFoot(Math.Max(
            DimensionThresholds.CollinearGapMm,
            DimensionThresholds.MaxContinueCollinearPerpMm));
        List<DimLine> stamped = [.. lines.Select(line => line.WithWallAxis(walls))];
        List<DimLine> sameShift = RoomLineMerger.MergeGreedy(stamped, padFt, (left, right) => TryContinue(left, right, walls, allowOpposite: false));
        return RoomLineMerger.MergeGreedy(sameShift, padFt, (left, right) => TryContinue(left, right, walls, allowOpposite: true));
    }

    private static DimLine? TryContinue(DimLine left, DimLine right, IReadOnlyList<RoomHoleGridReach.Axis> walls, bool allowOpposite)
    {
        RoomLineMerger.MergeFrame pair = RoomLineMerger.MergeFrame.Of(left, right);
        return IsContinuation(pair) && (allowOpposite || !pair.Item.ShiftOpposes(pair.Frame))
            ? RoomLineMerger.TryBuildAwayFromWall(pair, pair.MidPerpOffset, walls, minGapMm: null)
            : null;
    }

    private static bool IsContinuation(RoomLineMerger.MergeFrame pair)
    {
        DimLine frame = pair.Frame;
        DimLine item = pair.Item;
        double perpMm = BoundaryWeightExtensions.JoinPerpMm(
            RoomLineMerger.SharesRoom(frame, item)
                ? DimensionThresholds.MaxContinueCollinearPerpMm
                : DimensionThresholds.ContinueCollinearPerpMm,
            frame.Weight,
            item.Weight);

        return VectorHelper.IsParallel(frame.Direction, item.Direction)
            && UnitManager.FootToWholeMm(Math.Abs(frame.PerpOffset - pair.ItemPerpOffset)) < perpMm
            && pair.AlongConnected(UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm));
    }

    private static void TakeFrom(
        LineFacts[] facts,
        Dictionary<ElementId, List<int>> index,
        int winner,
        int loser)
    {
        HashSet<ElementId> takenIds = facts[loser].Line.BoundaryElementIds;
        facts[winner].Line = facts[winner].Line.WithAdopted(
            takenIds,
            DimLineLogText.OppositeWhy(facts[loser].Line.Rooms.Select(static room => ElementIdHelper.GetRaw(room.Id))));
        foreach (ElementId id in takenIds)
        {
            AddBoundaryIndex(index, id, winner);
        }
    }

    private static List<DimLine> Kept(LineFacts[] facts, bool[] drop)
        => [.. facts.Where((_, index) => !drop[index]).Select(static fact => fact.Line)];

    private static LineFacts[] Snapshot(IReadOnlyList<DimLine> lines, Func<DimLine, DimLineScore> score)
        => [.. lines.Select(line => new LineFacts(line, score(line)))];

    private static Dictionary<ElementId, List<int>> BuildBoundaryElementIndex(LineFacts[] facts)
    {
        var index = new Dictionary<ElementId, List<int>>();
        for (int lineIndex = 0; lineIndex < facts.Length; lineIndex++)
        {
            foreach (ElementId id in facts[lineIndex].Line.BoundaryElementIds)
            {
                AddBoundaryIndex(index, id, lineIndex);
            }
        }

        return index;
    }

    private static void AddBoundaryIndex(Dictionary<ElementId, List<int>> index, ElementId id, int lineIndex)
    {
        if (id == ElementId.InvalidElementId)
        {
            return;
        }

        if (!index.TryGetValue(id, out List<int>? bucket))
        {
            bucket = [];
            index[id] = bucket;
        }

        if (!bucket.Contains(lineIndex))
        {
            bucket.Add(lineIndex);
        }
    }

    private static List<int> Candidates(
        Dictionary<ElementId, List<int>> byBoundaryElement,
        DimLine line,
        int lineIndex,
        int[] unshared)
    {
        List<int> siblings = Shared(byBoundaryElement, line, lineIndex);
        foreach (int other in unshared)
        {
            if (!siblings.Contains(other))
            {
                siblings.Add(other);
            }
        }

        return siblings;
    }

    // Без общего Id и уже внутри урезанного порога. После чужих Id полный порог даёт Shared.
    private static int[][] UnsharedClose(LineFacts[] facts)
    {
        double perpMax = UnitManager.MmToFoot(DimensionThresholds.OppositeUnsharedPerpMm);
        var near = new List<int>[facts.Length];
        for (int index = 0; index < facts.Length; index++)
        {
            near[index] = [];
        }

        for (int index = 0; index < facts.Length; index++)
        {
            DimLine line = facts[index].Line;
            for (int other = index + 1; other < facts.Length; other++)
            {
                DimLine sibling = facts[other].Line;
                if (SharesBoundaryElement(line, sibling)
                    || !RoomLineMerger.MergeFrame.Of(line, sibling).OppositeShiftWithin(perpMax))
                {
                    continue;
                }

                near[index].Add(other);
                near[other].Add(index);
            }
        }

        return [.. near.Select(static list => list.ToArray())];
    }

    private static bool SharesBoundaryElement(DimLine line, DimLine other)
    {
        HashSet<ElementId> ids = line.BoundaryElementIds;
        foreach (ElementId id in other.BoundaryElementIds)
        {
            if (ids.Contains(id))
            {
                return true;
            }
        }

        return false;
    }

    private static List<int> Shared(
        Dictionary<ElementId, List<int>> byBoundaryElement,
        DimLine line,
        int lineIndex)
    {
        var siblings = new SortedSet<int>();
        foreach (ElementId id in line.BoundaryElementIds)
        {
            if (!byBoundaryElement.TryGetValue(id, out List<int>? bucket))
            {
                continue;
            }

            foreach (int siblingIndex in bucket)
            {
                if (siblingIndex != lineIndex)
                {
                    _ = siblings.Add(siblingIndex);
                }
            }
        }

        return [.. siblings];
    }

    private static bool IsOppositePair(DimLine line, DimLine other, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        double perpMm = BoundaryWeightExtensions.JoinPerpMm(
            SharesBoundaryElement(line, other)
                ? DimensionThresholds.FilterPairMaxPerpMm
                : DimensionThresholds.OppositeUnsharedPerpMm,
            line.Weight,
            other.Weight);
        return RoomLineMerger.IsNestedSpan(
            RoomLineMerger.MergeFrame.Of(line, other), walls, sameDirection: false, perpMm);
    }

    // Score — снимок до снятий. Line после TakeFrom уже с чужими Id, счёт от этого не меняется.
    private sealed class LineFacts(DimLine line, DimLineScore score)
    {
        public DimLine Line { get; internal set; } = line;
        public DimLineScore Score { get; } = score;
    }
}
