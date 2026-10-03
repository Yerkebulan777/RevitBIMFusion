using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryFilter
{
    public static List<DimLine> DropShort(IReadOnlyList<DimLine> lines)
        => [.. lines.Where(static line => line.Weight != BoundaryWeight.Invisible
            && UnitManager.FootToWholeMm(line.Length) >= line.Weight.MinLengthMm(DimLineLogText.IsCardinal(line.Direction)))];

    // Вложенный охват, нормали сдвига друг на друга.
    // Общий BoundaryElementId — полный поперечный порог; без него — втрое меньше.
    // Зазор и счёт меряются здесь: перестановка 07–12 иначе оставляет периметру WallGapMm = 0.
    public static List<DimLine> DropOpposite(
        IReadOnlyList<DimLine> lines,
        DimensionReferenceCounter references,
        IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        LineFacts[] facts = [.. lines.Select(line => new LineFacts(references.Scored(line with
        {
            WallGapMm = RoomHoleGridReach.AxisGapMm(line.Span, walls),
        })))];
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
                DimLineJournal.Note(DimLineStyles.Winner, DimLineScore.Trace(
                    sibling.Line.TraceId, line.Line.TraceId, "winner", sibling.Score, line.Score));
                return DimLineScore.Compare(sibling.Score, line.Score);
            },
            (winner, loser) => TakeFrom(facts, byBoundaryElement, winner, loser),
            drop);
        return Kept(facts, drop);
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
        return RoomLineMerger.IsNestedSpan(RoomLineMerger.MergeFrame.Of(line, other), walls, perpMm);
    }

    // Score — снимок до снятий. Line после TakeFrom уже с чужими Id, счёт от этого не меняется.
    private sealed class LineFacts(DimLine scored)
    {
        public DimLine Line { get; internal set; } = scored;
        public DimLineScore Score { get; } = scored.Score!.Value;
    }
}
