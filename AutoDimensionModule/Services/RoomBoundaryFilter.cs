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

    // Отверстия первыми: снятая дыра не должна потом выиграть пару стены.
    public static List<DimLine> DropOpposite(
        IReadOnlyList<DimLine> lines,
        DimensionReferenceCounter references)
    {
        LineFacts[] facts = Snapshot(lines, references.ScoreOf);
        var drop = new bool[facts.Length];
        Dictionary<ElementId, List<int>> byBoundaryElement = BuildBoundaryElementIndex(facts);
        foreach ((int winner, int loser) in RoomHolePairResolver.Winners(lines, [.. facts.Select(static fact => fact.Score)]))
        {
            TakeFrom(facts, drop, byBoundaryElement, winner, loser);
        }

        double coverPadFt = UnitManager.MmToFoot(DimensionThresholds.OppositePairMaxPerpMm);
        PlanXyIndex coverIndex = BuildCoverIndex(facts, coverPadFt);
        for (int lineIndex = 0; lineIndex < facts.Length; lineIndex++)
        {
            if (drop[lineIndex]
                || !TryFindOppositeWinner(byBoundaryElement, facts, drop, coverIndex, coverPadFt, lineIndex, out int winner, out int loser))
            {
                continue;
            }

            TakeFrom(facts, drop, byBoundaryElement, winner, loser);
        }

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
            shifted[frame] = RoomHolePairResolver.Measure(shifted[frame] with { PerpOffset = mid }, walls);
            shifted[item] = RoomHolePairResolver.Measure(shifted[item] with { PerpOffset = -mid }, walls);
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
        bool[] drop,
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

        drop[loser] = true;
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

    private static PlanXyIndex BuildCoverIndex(LineFacts[] facts, double padFt)
    {
        var index = new PlanXyIndex(padFt);
        for (int i = 0; i < facts.Length; i++)
        {
            index.Add(i, RoomLineMerger.Envelope(facts[i].Line, padFt));
        }

        return index;
    }

    private static bool TryFindOppositeWinner(
        Dictionary<ElementId, List<int>> byBoundaryElement,
        LineFacts[] facts,
        bool[] drop,
        PlanXyIndex coverIndex,
        double coverPadFt,
        int lineIndex,
        out int winner,
        out int loser)
    {
        LineFacts line = facts[lineIndex];
        winner = 0;
        loser = lineIndex;

        foreach (RoomBoundarySegment segment in line.Line.Segments)
        {
            if (!byBoundaryElement.TryGetValue(segment.BoundaryElementId, out List<int>? siblings))
            {
                continue;
            }

            foreach (int siblingIndex in siblings)
            {
                if (siblingIndex == lineIndex || drop[siblingIndex])
                {
                    continue;
                }

                LineFacts sibling = facts[siblingIndex];
                if (!sibling.Line.ShiftOpposes(line.Line)
                    || sibling.RoomId == line.RoomId
                    || !IsNear(sibling.Line, line.Line)
                    || !CoversAlong(sibling.Line, line.Line))
                {
                    continue;
                }

                if (SiblingWins(sibling, line))
                {
                    winner = siblingIndex;
                    return true;
                }
            }
        }

        if (!TryFindCover(facts, drop, coverIndex, coverPadFt, lineIndex, out int cover))
        {
            return false;
        }

        if (SiblingWins(facts[cover], line))
        {
            winner = cover;
            return true;
        }

        if (!SiblingWins(line, facts[cover]))
        {
            return false;
        }

        winner = lineIndex;
        loser = cover;
        return true;
    }

    // Победитель забирает только Id, не длину: снять можно лишь линию, лежащую внутри него вдоль оси.
    private static bool CoversAlong(DimLine cover, DimLine inner)
    {
        (double alongMin, double alongMax, _) = inner.ProjectInto(cover);
        return DimensionThresholds.IsInsideCoverAlongMm(
            UnitManager.FootToWholeMm(cover.AlongMin),
            UnitManager.FootToWholeMm(cover.AlongMax),
            UnitManager.FootToWholeMm(alongMin),
            UnitManager.FootToWholeMm(alongMax));
    }

    // Покрывающая не требует общего BoundaryElementId: отступы разводят линии с разных стен.
    private static bool TryFindCover(
        LineFacts[] facts,
        bool[] drop,
        PlanXyIndex coverIndex,
        double coverPadFt,
        int lineIndex,
        out int winner)
    {
        int found = -1;
        LineFacts line = facts[lineIndex];
        _ = coverIndex.Visit(RoomLineMerger.Envelope(line.Line, coverPadFt), coverIndexValue =>
        {
            if (coverIndexValue == lineIndex || drop[coverIndexValue] || found >= 0)
            {
                return found < 0;
            }

            DimLine lineGeom = line.Line;
            DimLine coverGeom = facts[coverIndexValue].Line;
            if (!VectorHelper.IsParallel(lineGeom.Direction, coverGeom.Direction) || !coverGeom.ShiftOpposes(lineGeom))
            {
                return true;
            }

            if (CoversAlong(coverGeom, lineGeom) && IsNear(coverGeom, lineGeom))
            {
                found = coverIndexValue;
                return false;
            }

            return true;
        });

        winner = found;
        return found >= 0;
    }

    // Встречная пара Opposite: зазор поперёк оси меньше OppositePairMaxPerpMm.
    private static bool IsNear(DimLine other, DimLine line)
        => line.PerpGapMm(other) < DimensionThresholds.OppositePairMaxPerpMm;

    // Ничья — строка с большим TraceId, чтобы пара не журналировалась дважды.
    private static bool SiblingWins(LineFacts sibling, LineFacts line)
    {
        int compare = DimLineScore.Compare(sibling.Score, line.Score);
        if (compare > 0 || (compare == 0 && sibling.Line.TraceId > line.Line.TraceId))
        {
            DimLineJournal.Note(DimLineScore.Trace(
                sibling.Line.TraceId, line.Line.TraceId, "opposite", sibling.Score, line.Score));
        }

        return compare > 0;
    }

    // Score — снимок исходной линии (Line после TakeFrom уже с чужими Id). Считается только для Встречных, у Вложенных default.
    private sealed class LineFacts(DimLine line, DimLineScore score)
    {
        public DimLine Line { get; internal set; } = line;
        public DimLineScore Score { get; } = score;
        public ElementId RoomId { get; } = line.IsPerimeter ? ElementId.InvalidElementId : line.Dominant.Room.Id;
    }
}
