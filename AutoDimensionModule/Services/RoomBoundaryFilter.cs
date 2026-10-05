using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryFilter
{
    public static List<DimLine> DropShort(IReadOnlyList<DimLine> lines)
        => [.. lines.Where(static line => line.Weight != BoundaryWeight.Invisible
            && UnitManager.FootToWholeMm(line.Length) >= line.Weight.MinLengthMm(DimLineLogText.IsCardinal(line.Direction)))];

    // Вложенный охват. Нормали сдвига любые.
    // Общий BoundaryElementId — полный поперечный порог; без него — втрое меньше.
    public static List<DimLine> DropOpposite(
        IReadOnlyList<DimLine> lines,
        DimensionReferenceCounter references,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        View view)
    {
        LineFacts[] facts = [.. lines.Select(line => new LineFacts(line.WithFresh(view, references, walls)))];
        var drop = new bool[facts.Length];
        Dictionary<ElementId, List<int>> byBoundaryElement = BuildBoundaryElementIndex(facts);
        int[][] unshared = UnsharedClose(facts);
        OppositePass.Run(
            facts.Length,
            lineIndex => Candidates(byBoundaryElement, facts[lineIndex].Line, lineIndex, unshared[lineIndex]),
            (lineIndex, siblingIndex) => IsOppositePair(facts[lineIndex].Line, facts[siblingIndex].Line),
            (lineIndex, siblingIndex) =>
            {
                LineFacts line = facts[lineIndex];
                LineFacts sibling = facts[siblingIndex];
                DimLineJournal.Note(DimLineStyles.Winner, DimLineScore.Trace(
                    sibling.Line.TraceId, line.Line.TraceId, "winner", sibling.Line.Score!.Value, line.Line.Score!.Value));
                return DimLineScore.Compare(sibling.Line.Score!.Value, line.Line.Score!.Value);
            },
            (winner, loser) => TakeFrom(facts, byBoundaryElement, winner, loser, view, references, walls),
            drop);
        return Kept(facts, drop);
    }

    private static void TakeFrom(
        LineFacts[] facts,
        Dictionary<ElementId, List<int>> index,
        int winner,
        int loser,
        View view,
        DimensionReferenceCounter references,
        IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        DimLine won = facts[winner].Line;
        DimLine lost = facts[loser].Line;
        HashSet<ElementId> takenIds = lost.BoundaryElementIds;
        DimLine taken = won with
        {
            Rooms = DimLine.UnionRooms(won, lost),
            DimensionElementIds = DimLine.UnionDimensionElementIds([won, lost]),
        };
        taken = taken.WithAdopted(
            takenIds,
            DimLineLogText.OppositeWhy(lost.Rooms.Select(static room => ElementIdHelper.GetRaw(room.Id))));
        taken = taken.WithAdopted(lost.DimensionElementIds.Select(ElementIdHelper.Create), string.Empty);
        facts[winner].Line = taken.WithFresh(view, references, walls);
        foreach (ElementId id in facts[winner].Line.BoundaryElementIds)
        {
            AddBoundaryIndex(index, id, winner);
        }
    }

    private static List<DimLine> Kept(LineFacts[] facts, bool[] drop)
        => [.. facts.Where((_, index) => !drop[index]).Select(static fact => fact.Line)];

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
        SortedSet<int> seen = Shared(byBoundaryElement, line, lineIndex);
        List<int> siblings = [.. seen];
        foreach (int other in unshared)
        {
            if (seen.Add(other))
            {
                siblings.Add(other);
            }
        }

        return siblings;
    }

    // Без общего Id и уже внутри урезанного порога. После чужих Id полный порог даёт Shared.
    private static int[][] UnsharedClose(LineFacts[] facts)
    {
        double perpMax = UnitManager.MmToFoot(DimensionThresholds.WinnerUnsharedMaxPerpMm);
        var near = new List<int>[facts.Length];
        // До прохода Id не меняются: множество каждой линии строится один раз, а не на каждую пару.
        var ids = new HashSet<ElementId>[facts.Length];
        for (int index = 0; index < facts.Length; index++)
        {
            near[index] = [];
            ids[index] = facts[index].Line.BoundaryElementIds;
        }

        for (int index = 0; index < facts.Length; index++)
        {
            DimLine line = facts[index].Line;
            for (int other = index + 1; other < facts.Length; other++)
            {
                DimLine sibling = facts[other].Line;
                if (ids[index].Overlaps(ids[other])
                    || !RoomLineMerger.MergeFrame.Of(line, sibling).ParallelWithin(perpMax))
                {
                    continue;
                }

                near[index].Add(other);
                near[other].Add(index);
            }
        }

        return [.. near.Select(static list => list.ToArray())];
    }

    private static SortedSet<int> Shared(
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

        return siblings;
    }

    private static bool IsOppositePair(DimLine line, DimLine other)
    {
        double perpMm = BoundaryWeightExtensions.JoinPerpMm(
            line.BoundaryElementIds.Overlaps(other.BoundaryElementIds)
                ? DimensionThresholds.WinnerNestedMaxPerpMm
                : DimensionThresholds.WinnerUnsharedMaxPerpMm,
            line.Weight,
            other.Weight);
        return RoomLineMerger.IsNestedSpan(RoomLineMerger.MergeFrame.Of(line, other), perpMm);
    }

    // После TakeFrom Score — уже с забранными помещениями и Id: следующая пара читает его.
    private sealed class LineFacts(DimLine scored)
    {
        public DimLine Line { get; internal set; } = scored;
    }
}
