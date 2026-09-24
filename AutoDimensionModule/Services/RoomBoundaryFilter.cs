using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryFilter
{
    // Один проход. Зазор до стены считает вызывающий: здесь только ось и сегменты.
    public static List<DimLine> MergeNested(IReadOnlyList<DimLine> lines)
    {
        LineFacts[] facts = Snapshot(lines);
        var drop = new bool[facts.Length];
        double nestedPadFt = UnitManager.MmToFoot(DimensionThresholds.FilterPairMaxPerpMm);

        MergeNestedSameSide(facts, drop, BuildNestedIndex(facts, nestedPadFt), nestedPadFt);
        return Kept(facts, drop);
    }

    // После локальной склейки. Равная порогу тоже снимается: кусок, который слился, уже внутри длинной линии.
    public static List<DimLine> DropBelowPreMerge(IReadOnlyList<DimLine> lines)
        => Keep(lines, static line => LengthMm(line) > DimensionThresholds.PreMergeMinSegmentLengthMm);

    public static List<DimLine> DropShort(IReadOnlyList<DimLine> lines)
        => Keep(lines, static line => LengthMm(line) >= line.MinLengthMm());

    private static double LengthMm(DimLine line) => UnitManager.FootToWholeMm(line.Length);

    private static List<DimLine> Keep(IReadOnlyList<DimLine> lines, Func<DimLine, bool> keep)
    {
        var kept = new List<DimLine>(lines.Count);
        foreach (DimLine line in lines)
        {
            if (keep(line))
            {
                kept.Add(line);
            }
        }

        return kept;
    }

    // Отверстия первыми: снятая дыра не должна потом выиграть пару стены.
    public static List<DimLine> DropOpposite(IReadOnlyList<DimLine> lines)
    {
        lines = MergeOppositeContinuations(lines);
        LineFacts[] facts = Snapshot(lines);
        var drop = new bool[facts.Length];
        Dictionary<ElementId, List<int>> byBoundaryElement = BuildBoundaryElementIndex(facts);
        foreach ((int winner, int loser) in RoomHolePairResolver.Winners(lines))
        {
            TakeFrom(facts, drop, byBoundaryElement, winner, loser);
        }

        double coverPadFt = UnitManager.MmToFoot(DimensionThresholds.OppositePairMaxPerpMm);
        PlanXyIndex coverIndex = BuildNestedIndex(facts, coverPadFt);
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

    private static List<DimLine> MergeOppositeContinuations(IReadOnlyList<DimLine> lines)
    {
        var current = new List<DimLine>(lines);
        int count = current.Count;
        if (count < 2)
        {
            return current;
        }

        var alive = new bool[count];
        for (int i = 0; i < count; i++)
        {
            alive[i] = true;
        }

        double padFt = UnitManager.MmToFoot(Math.Max(
            DimensionThresholds.HoleCollinearMergeGap,
            DimensionThresholds.OppositeCollinearPerpMm));
        var near = new List<int>();
        bool mergedAny = true;
        while (mergedAny)
        {
            mergedAny = false;
            PlanXyIndex index = new(padFt);
            for (int i = 0; i < count; i++)
            {
                if (alive[i])
                {
                    index.Add(i, Envelope(current[i], padFt));
                }
            }

            for (int idx = 0; idx < count; idx++)
            {
                if (!alive[idx])
                {
                    continue;
                }

                int last = idx;
                while (TryTake(index, idx, last, out int other))
                {
                    current[idx] = RoomLineMerger.MergeMidline(current[idx], current[other]);
                    alive[other] = false;
                    mergedAny = true;
                    last = other;
                }
            }
        }

        var merged = new List<DimLine>(count);
        for (int i = 0; i < count; i++)
        {
            if (alive[i])
            {
                merged.Add(current[i]);
            }
        }

        return merged;

        bool TryTake(PlanXyIndex index, int idx, int last, out int other)
        {
            near.Clear();
            index.Visit(Envelope(current[idx], padFt), candidate =>
            {
                if (candidate > idx && alive[candidate])
                {
                    near.Add(candidate);
                }
            });
            near.Sort();
            for (int i = 0; i < near.Count; i++)
            {
                int candidate = near[i];
                if (candidate > last && alive[candidate] && IsOppositeContinuation(current[idx], current[candidate]))
                {
                    other = candidate;
                    return true;
                }
            }

            other = 0;
            return false;
        }
    }

    private static bool IsOppositeContinuation(DimLine left, DimLine right)
    {
        if (left.Weight == BoundaryWeight.Invisible || right.Weight == BoundaryWeight.Invisible)
        {
            return false;
        }

        DimLine frame = left;
        DimLine item = right;
        if (right.Length > left.Length)
        {
            frame = right;
            item = left;
        }

        if (!VectorHelper.IsParallel(frame.Direction, item.Direction)
            || item.Perpendicular.DotProduct(frame.Perpendicular) >= 0)
        {
            return false;
        }

        (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = SegmentMergePredicate.ProjectInto(
            frame.Direction,
            frame.Perpendicular,
            item.Direction,
            item.Perpendicular,
            item.AlongMin,
            item.AlongMax,
            item.PerpOffset);
        double perpGapMm = UnitManager.FootToWholeMm(Math.Abs(frame.PerpOffset - itemPerpOffset));
        return perpGapMm < DimensionThresholds.OppositeCollinearPerpMm
            && SegmentMergePredicate.ContinuesAlong(
                frame.AlongMin,
                frame.AlongMax,
                itemAlongMin,
                itemAlongMax,
                RoomLineMerger.ResolveCollinearGapFt(left, right));
    }

    private static void TakeFrom(
        LineFacts[] facts,
        bool[] drop,
        Dictionary<ElementId, List<int>> index,
        int winner,
        int loser)
    {
        HashSet<ElementId> takenIds = facts[loser].Line.BoundaryElementIds;
        facts[winner].Line = facts[winner].Line.WithAdoptedBoundaryElementIds(takenIds);
        foreach (ElementId id in takenIds)
        {
            AddBoundaryIndex(index, id, winner);
        }

        drop[loser] = true;
    }

    private static List<DimLine> Kept(LineFacts[] facts, bool[] drop)
    {
        var kept = new List<DimLine>();
        for (int index = 0; index < facts.Length; index++)
        {
            if (!drop[index])
            {
                kept.Add(facts[index].Line);
            }
        }

        return kept;
    }

    private static LineFacts[] Snapshot(IReadOnlyList<DimLine> lines)
    {
        var facts = new LineFacts[lines.Count];
        for (int index = 0; index < lines.Count; index++)
        {
            facts[index] = new LineFacts(lines[index]);
        }

        return facts;
    }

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

    private static PlanXyIndex BuildNestedIndex(LineFacts[] facts, double padFt)
    {
        var index = new PlanXyIndex(padFt);
        for (int i = 0; i < facts.Length; i++)
        {
            index.Add(i, Envelope(facts[i].Line, padFt));
        }

        return index;
    }

    private static XyBox Envelope(DimLine line, double padFt)
    {
        var span = new RoomLineCornerJoin.AxisSpan(
            line.Direction, line.Perpendicular, line.AlongMin, line.AlongMax, line.PerpOffset);
        return RoomLineCornerJoin.PaddedEnvelope(span, padFt);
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
                if (sibling.Line.Perpendicular.DotProduct(line.Line.Perpendicular) >= 0
                    || sibling.RoomId == line.RoomId
                    || !IsNear(sibling.Line, line.Line))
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

    // Nested: короткую поглощает самая длинная линия, которая сама её покрывает (зазор ≤ 1500 мм).
    // Если эта линия поглощена более длинной, которая короткую не покрывает, короткая остаётся.
    private static void MergeNestedSameSide(
        LineFacts[] facts,
        bool[] drop,
        PlanXyIndex nestedIndex,
        double nestedPadFt)
    {
        int count = facts.Length;
        var host = new int[count];
        for (int index = 0; index < count; index++)
        {
            host[index] = index;
        }

        for (int lineIndex = 0; lineIndex < count; lineIndex++)
        {
            if (drop[lineIndex])
            {
                continue;
            }

            int cover = lineIndex;
            _ = nestedIndex.Visit(Envelope(facts[lineIndex].Line, nestedPadFt), other =>
            {
                if (other != lineIndex
                    && !drop[other]
                    && Covers(facts[other], facts[lineIndex])
                    && IsBetterCover(facts, other, cover))
                {
                    cover = other;
                }

                return true;
            });
            host[lineIndex] = cover;
        }

        var groups = new Dictionary<int, List<int>>();
        for (int index = 0; index < count; index++)
        {
            if (drop[index])
            {
                continue;
            }

            int keeper = host[index];
            if (host[keeper] != keeper)
            {
                keeper = index;
            }

            if (!groups.TryGetValue(keeper, out List<int>? group))
            {
                group = [];
                groups[keeper] = group;
            }

            group.Add(index);
        }

        foreach (KeyValuePair<int, List<int>> entry in groups)
        {
            List<int> group = entry.Value;
            if (group.Count < 2)
            {
                continue;
            }

            int keeper = entry.Key;
            var lines = new List<DimLine>(group.Count) { facts[keeper].Line };
            foreach (int index in group)
            {
                if (index != keeper)
                {
                    lines.Add(facts[index].Line);
                }
            }

            facts[keeper] = new LineFacts(MergeNestedGroup(lines));
            foreach (int index in group)
            {
                if (index != keeper)
                {
                    drop[index] = true;
                }
            }
        }
    }

    private static bool Covers(LineFacts cover, LineFacts inner)
    {
        DimLine coverGeom = cover.Line;
        DimLine innerGeom = inner.Line;
        if (!VectorHelper.IsParallel(coverGeom.Direction, innerGeom.Direction)
            || innerGeom.Perpendicular.DotProduct(coverGeom.Perpendicular) < 0)
        {
            return false;
        }

        (double alongMin, double alongMax, double perpOffset) = SegmentMergePredicate.ProjectInto(
            coverGeom.Direction,
            coverGeom.Perpendicular,
            innerGeom.Direction,
            innerGeom.Perpendicular,
            innerGeom.AlongMin,
            innerGeom.AlongMax,
            innerGeom.PerpOffset);

        double perpGapMm = UnitManager.FootToWholeMm(Math.Abs(perpOffset - coverGeom.PerpOffset));
        return IsInsideCoverAlong(coverGeom.AlongMin, coverGeom.AlongMax, alongMin, alongMax)
            && perpGapMm <= DimensionThresholds.FilterPairMaxPerpMm;
    }

    private static bool IsInsideCoverAlong(
        double coverAlongMinFt,
        double coverAlongMaxFt,
        double innerAlongMinFt,
        double innerAlongMaxFt) =>
        DimensionThresholds.IsInsideCoverAlongMm(
            UnitManager.FootToWholeMm(coverAlongMinFt),
            UnitManager.FootToWholeMm(coverAlongMaxFt),
            UnitManager.FootToWholeMm(innerAlongMinFt),
            UnitManager.FootToWholeMm(innerAlongMaxFt));

    // Длиннее. При той же длине — меньший индекс, чтобы равные взаимно вложенные линии не зациклились.
    private static bool IsBetterCover(LineFacts[] facts, int candidate, int current)
    {
        double candidateLength = facts[candidate].Score.LengthMm;
        double currentLength = facts[current].Score.LengthMm;
        if (candidateLength != currentLength)
        {
            return candidateLength > currentLength;
        }

        return candidate < current;
    }

    // Рама — покрывающая линия (lines[0]). Отступ — максимальный среди поглощённых, дальше от стены этой стороны.
    private static DimLine MergeNestedGroup(IReadOnlyList<DimLine> lines)
    {
        DimLine frame = lines[0];
        double alongMin = frame.AlongMin;
        double alongMax = frame.AlongMax;
        double perpOffset = frame.PerpOffset;
        var segments = new List<RoomBoundarySegment>(frame.Segments.Count);
        var elementIds = new SortedSet<long>();

        foreach (DimLine item in lines)
        {
            (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = SegmentMergePredicate.ProjectInto(
                frame.Direction,
                frame.Perpendicular,
                item.Direction,
                item.Perpendicular,
                item.AlongMin,
                item.AlongMax,
                item.PerpOffset);
            alongMin = Math.Min(alongMin, itemAlongMin);
            alongMax = Math.Max(alongMax, itemAlongMax);
            perpOffset = Math.Max(perpOffset, itemPerpOffset);
            segments.AddRange(item.Segments);
            foreach (long elementId in item.DimensionElementIds)
            {
                _ = elementIds.Add(elementId);
            }
        }

        var from = new int[lines.Count];
        for (int index = 0; index < lines.Count; index++)
        {
            from[index] = lines[index].TraceId;
        }

        return new DimLine(frame.Direction, frame.Perpendicular, alongMin, alongMax, perpOffset, segments)
        {
            OutwardNormal = frame.OutwardNormal,
            DimensionElementIds = elementIds.Count == 0 ? [] : [.. elementIds],
            TraceId = DimLineJournal.NextId(),
            TraceFrom = from,
            AdoptedBoundaryElementIds = DimLine.UnionAdoptedBoundaryElementIds(lines),
        };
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
        _ = coverIndex.Visit(Envelope(line.Line, coverPadFt), coverIndexValue =>
        {
            if (coverIndexValue == lineIndex || drop[coverIndexValue] || found >= 0)
            {
                return found < 0;
            }

            DimLine lineGeom = line.Line;
            DimLine coverGeom = facts[coverIndexValue].Line;
            if (!VectorHelper.IsParallel(lineGeom.Direction, coverGeom.Direction)
                || coverGeom.Perpendicular.DotProduct(lineGeom.Perpendicular) >= 0)
            {
                return true;
            }

            (double alongMin, double alongMax, _) = Project(coverGeom, lineGeom);
            if (IsInsideCoverAlong(coverGeom.AlongMin, coverGeom.AlongMax, alongMin, alongMax)
                && IsNear(coverGeom, lineGeom))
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
        => UnitManager.FootToWholeMm(Math.Abs(Project(other, line).PerpOffset - other.PerpOffset))
            < DimensionThresholds.OppositePairMaxPerpMm;

    private static (double AlongMin, double AlongMax, double PerpOffset) Project(DimLine target, DimLine line)
        => SegmentMergePredicate.ProjectInto(
            target.Direction,
            target.Perpendicular,
            line.Direction,
            line.Perpendicular,
            line.AlongMin,
            line.AlongMax,
            line.PerpOffset);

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

    private sealed class LineFacts
    {
        public LineFacts(DimLine line)
        {
            Line = line;
            Score = line.Score;
            RoomRef dominantRoom = line.Dominant.Room;
            RoomId = dominantRoom.Id;
        }

        public DimLine Line { get; internal set; }
        public DimLineScore Score { get; }
        public ElementId RoomId { get; }
    }
}
