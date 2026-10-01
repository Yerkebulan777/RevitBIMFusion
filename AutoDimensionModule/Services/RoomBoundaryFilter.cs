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
            lines,
            UnitManager.MmToFoot(DimensionThresholds.FilterPairMaxPerpMm),
            (left, right) => RoomLineMerger.TryMergeNested(left, right, walls));

    public static List<DimLine> DropShort(IReadOnlyList<DimLine> lines)
        => [.. lines.Where(static line => line.Weight != BoundaryWeight.Invisible
            && UnitManager.FootToWholeMm(line.Length) >= line.Weight.MinLengthMm(DimLineLogText.IsCardinal(line.Direction)))];

    // Общий BoundaryElementId, нормали друг на друга, торцы вдоль ±OppositeAlongMm.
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
        OppositePass.Run(
            facts.Length,
            lineIndex => Shared(byBoundaryElement, facts[lineIndex].Line, lineIndex),
            (lineIndex, siblingIndex) => IsOppositePair(facts[lineIndex].Line, facts[siblingIndex].Line),
            (lineIndex, siblingIndex) =>
            {
                LineFacts line = facts[lineIndex];
                LineFacts sibling = facts[siblingIndex];
                DimLineJournal.Note(DimLineScore.Trace(
                    sibling.Line.TraceId, line.Line.TraceId, "opposite", sibling.Score, line.Score));
                return DimLineScore.Compare(sibling.Score, line.Score);
            },
            (winner, loser) => TakeFrom(facts, byBoundaryElement, winner, loser),
            drop);
        return Kept(facts, drop);
    }

    // Сначала однонаправленные в одну ось. Потом встречные: обе на середину и больше не склеиваются.
    public static List<DimLine> MergeContinuations(IReadOnlyList<DimLine> lines, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        List<DimLine> merged = RoomLineMerger.MergeGreedy(
            lines,
            UnitManager.MmToFoot(Math.Max(DimensionThresholds.CollinearGapMm, DimensionThresholds.ContinueCollinearPerpMm)),
            (left, right) =>
            {
                RoomLineMerger.MergeFrame pair = RoomLineMerger.MergeFrame.Of(left, right);
                return IsContinuation(pair) && !pair.Item.ShiftOpposes(pair.Frame)
                    ? RoomLineMerger.TryMergeMidpoint(pair, walls)
                    : null;
            });
        return ShiftOppositeContinuations(merged, walls);
    }

    // Линия входит в одну пару, ближайшую поперёк. Середина — в базисе более длинной; у второй PerpOffset = −середина.
    private static List<DimLine> ShiftOppositeContinuations(
        IReadOnlyList<DimLine> lines,
        IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        var shifted = new List<DimLine>(lines);
        var pairs = new List<(int Left, int Right, double Gap, int Frame, double Mid)>();
        for (int left = 0; left < shifted.Count; left++)
        {
            for (int right = left + 1; right < shifted.Count; right++)
            {
                RoomLineMerger.MergeFrame pair = RoomLineMerger.MergeFrame.Of(shifted[left], shifted[right]);
                if (!IsContinuation(pair) || !pair.Item.ShiftOpposes(pair.Frame))
                {
                    continue;
                }

                int frame = ReferenceEquals(pair.Frame, shifted[left]) ? left : right;
                pairs.Add((left, right, Math.Abs(pair.Frame.PerpOffset - pair.ItemPerpOffset), frame, (pair.Frame.PerpOffset + pair.ItemPerpOffset) / 2.0));
            }
        }

        pairs.Sort(static (a, b) =>
        {
            int gap = a.Gap.CompareTo(b.Gap);
            if (gap != 0)
            {
                return gap;
            }

            int left = a.Left.CompareTo(b.Left);
            return left != 0 ? left : a.Right.CompareTo(b.Right);
        });
        var used = new bool[shifted.Count];
        foreach ((int left, int right, _, int frame, double mid) in pairs)
        {
            if (used[left] || used[right])
            {
                continue;
            }

            int item = frame == left ? right : left;
            shifted[frame] = shifted[frame] with
            {
                PerpOffset = mid,
                WallGapMm = RoomHoleGridReach.AxisGapMm(shifted[frame].Span with { PerpOffset = mid }, walls),
            };
            shifted[item] = shifted[item] with
            {
                PerpOffset = -mid,
                WallGapMm = RoomHoleGridReach.AxisGapMm(shifted[item].Span with { PerpOffset = -mid }, walls),
            };
            used[left] = true;
            used[right] = true;
        }

        return shifted;
    }

    private static bool IsContinuation(RoomLineMerger.MergeFrame pair)
    {
        DimLine frame = pair.Frame;
        DimLine item = pair.Item;
        return VectorHelper.IsParallel(frame.Direction, item.Direction)
            && UnitManager.FootToWholeMm(Math.Abs(frame.PerpOffset - pair.ItemPerpOffset)) < DimensionThresholds.ContinueCollinearPerpMm
            && pair.AlongConnected(UnitManager.MmToFoot(DimensionThresholds.CollinearGapMm));
    }

    private static void TakeFrom(
        LineFacts[] facts,
        Dictionary<ElementId, List<int>> index,
        int winner,
        int loser)
    {
        HashSet<ElementId> takenIds = facts[loser].Line.BoundaryElementIds;
        facts[winner].Line = facts[winner].Line.WithAdoptedBoundaryElementIds(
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

    private static bool IsOppositePair(DimLine line, DimLine other)
    {
        if (!line.ShiftOpposes(other) || !VectorHelper.IsParallel(line.Direction, other.Direction))
        {
            return false;
        }

        (double alongMin, double alongMax, _) = other.ProjectInto(line);
        return DimensionThresholds.OverlapsAlongMm(
            UnitManager.FootToWholeMm(line.AlongMin),
            UnitManager.FootToWholeMm(line.AlongMax),
            UnitManager.FootToWholeMm(alongMin),
            UnitManager.FootToWholeMm(alongMax));
    }

    // Score — снимок до снятий. Line после TakeFrom уже с чужими Id, счёт от этого не меняется.
    private sealed class LineFacts(DimLine line, DimLineScore score)
    {
        public DimLine Line { get; internal set; } = line;
        public DimLineScore Score { get; } = score;
    }
}
