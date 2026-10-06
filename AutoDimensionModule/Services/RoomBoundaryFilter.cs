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

    // Вложенный охват и свои стены — условия пары. Нормали сдвига любые.
    // Общий BoundaryElementId — полный поперечный порог; без него — втрое меньше.
    // Свои стены смотрят ось линии с большим счётом до сравнения. Дальше порога пары нет.
    public static List<DimLine> DropOpposite(
        IReadOnlyList<DimLine> lines,
        DimensionReferenceCounter references,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        IReadOnlyList<RoomHoleGridReach.Axis> ownWalls,
        View view)
    {
        ILookup<long, RoomHoleGridReach.Axis> own = ownWalls.ToLookup(static wall => wall.HostId);
        LineFacts[] facts = [.. lines.Select(line => new LineFacts(line.WithFresh(view, references, walls, own)))];
        var drop = new bool[facts.Length];
        Dictionary<ElementId, List<int>> byBoundaryElement = BuildBoundaryElementIndex(facts);
        int[][] unshared = UnsharedClose(facts);
        OppositePass.Run(
            facts.Length,
            lineIndex => Candidates(byBoundaryElement, facts[lineIndex].Line, lineIndex, unshared[lineIndex]),
            (lineIndex, siblingIndex) => IsOppositePair(facts[lineIndex].Line, facts[siblingIndex].Line, own),
            (lineIndex, siblingIndex) => Judge(facts[lineIndex].Line, facts[siblingIndex].Line),
            (winner, loser) => TakeFrom(facts, byBoundaryElement, winner, loser, view, references, walls, own),
            drop);
        return Kept(facts, drop);
    }

    // Свои стены уже пропустили пару. Здесь только счёт: кто снимает кого.
    private static int Judge(DimLine line, DimLine sibling)
    {
        DimLineJournal.Note(DimLineStyles.Winner, DimLineScore.Trace(
            sibling.TraceId, line.TraceId, "winner", sibling.Score!.Value, line.Score!.Value));
        return DimLineScore.Compare(sibling.Score!.Value, line.Score!.Value);
    }

    // Ось не двигается, порог меряем от оси линии, которая останется, в базисе рамы.
    // ItemPerpOffset уже там: сырой PerpOffset при встречных нормалях смотрит в другую сторону.
    private static string? KeptAxisMiss(
        DimLine line, DimLine sibling, DimLine winner, ILookup<long, RoomHoleGridReach.Axis> own)
    {
        RoomLineMerger.MergeFrame pair = RoomLineMerger.MergeFrame.Of(line, sibling);
        double keptPerp = ReferenceEquals(winner, pair.Frame) ? pair.Frame.PerpOffset : pair.ItemPerpOffset;
        return RoomLineMerger.OwnWallMiss(pair, keptPerp, own);
    }

    private static void TakeFrom(
        LineFacts[] facts,
        Dictionary<ElementId, List<int>> index,
        int winner,
        int loser,
        View view,
        DimensionReferenceCounter references,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        ILookup<long, RoomHoleGridReach.Axis> own)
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
        facts[winner].Line = taken.WithFresh(view, references, walls, own);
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
        double perpMax = DimensionThresholds.WinnerUnsharedMaxPerpMm;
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

    // Пара: вложенность и свои стены. Стены смотрят ось линии с большим счётом — ось не двигается.
    // Дальше порога пары нет: сравнение и снятие не вызываются. Ничья оставляемой оси не имеет и идёт в сравнение.
    private static bool IsOppositePair(DimLine line, DimLine sibling, ILookup<long, RoomHoleGridReach.Axis> own)
    {
        double perpMm = BoundaryWeightExtensions.JoinPerpMm(
            line.BoundaryElementIds.Overlaps(sibling.BoundaryElementIds)
                ? DimensionThresholds.WinnerNestedMaxPerpMm
                : DimensionThresholds.WinnerUnsharedMaxPerpMm,
            line.Weight,
            sibling.Weight);
        if (!RoomLineMerger.IsNestedSpan(RoomLineMerger.MergeFrame.Of(line, sibling), perpMm))
        {
            return false;
        }

        int compare = DimLineScore.Compare(sibling.Score!.Value, line.Score!.Value);
        if (compare == 0)
        {
            return true;
        }

        if (KeptAxisMiss(line, sibling, compare > 0 ? sibling : line, own) is string miss)
        {
            DimLineJournal.Note(DimLineStyles.Winner, "#" + sibling.TraceId + "+#" + line.TraceId + " " + miss);
            return false;
        }

        return true;
    }

    // После TakeFrom Score — уже с забранными помещениями и Id: следующая пара читает его.
    private sealed class LineFacts(DimLine scored)
    {
        public DimLine Line { get; internal set; } = scored;
    }
}
