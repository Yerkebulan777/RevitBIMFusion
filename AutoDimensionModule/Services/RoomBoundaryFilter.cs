using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class RoomBoundaryFilter
{
    // Один проход. Вложенная, чей сдвиг к общей оси перескакивает стену, остаётся отдельной.
    public static List<DimLine> MergeNested(IReadOnlyList<DimLine> lines, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        LineFacts[] facts = Snapshot(lines, static _ => default);
        var drop = new bool[facts.Length];
        double nestedPadFt = UnitManager.MmToFoot(DimensionThresholds.FilterPairMaxPerpMm);

        MergeNestedSameSide(facts, drop, BuildNestedIndex(facts, nestedPadFt), nestedPadFt, walls);
        return Kept(facts, drop);
    }

    public static List<DimLine> DropShort(IReadOnlyList<DimLine> lines)
        => Keep(lines, static line => LengthMm(line) >= line.MinLengthMm());

    private static double LengthMm(DimLine line) => UnitManager.FootToWholeMm(line.Length);

    private static List<DimLine> Keep(IReadOnlyList<DimLine> lines, Func<DimLine, bool> keep) => [.. lines.Where(keep)];

    // Отверстия первыми: снятая дыра не должна потом выиграть пару стены.
    public static List<DimLine> DropOpposite(
        IReadOnlyList<DimLine> lines,
        IReadOnlyList<RoomHoleGridReach.Axis> walls,
        DimensionReferenceCounter references)
    {
        lines = MergeOppositeContinuations(lines, walls);
        LineFacts[] facts = Snapshot(lines, references.ScoreOf);
        var drop = new bool[facts.Length];
        Dictionary<ElementId, List<int>> byBoundaryElement = BuildBoundaryElementIndex(facts);
        foreach ((int winner, int loser) in RoomHolePairResolver.Winners(lines, [.. facts.Select(static fact => fact.Score)]))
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

    // Ось — самая дальняя по нормали рамы. Склейка только при WallGapMm новой оси ≥ MergeMinWallGapMm.
    private static List<DimLine> MergeOppositeContinuations(IReadOnlyList<DimLine> lines, IReadOnlyList<RoomHoleGridReach.Axis> walls)
        => RoomLineMerger.MergeGreedy(
            lines,
            UnitManager.MmToFoot(Math.Max(DimensionThresholds.OppositeHoleAlongGapMm, DimensionThresholds.OppositeCollinearPerpMm)),
            (left, right) =>
            {
                RoomLineMerger.MergeFrame pair = RoomLineMerger.MergeFrame.Of(left, right);
                return IsOppositeContinuation(pair) ? RoomLineMerger.TryMergeFarthest(pair, walls) : null;
            });

    private static bool IsOppositeContinuation(RoomLineMerger.MergeFrame pair)
    {
        DimLine frame = pair.Frame;
        DimLine item = pair.Item;
        if (frame.Weight == BoundaryWeight.Invisible
            || item.Weight == BoundaryWeight.Invisible
            || !VectorHelper.IsParallel(frame.Direction, item.Direction)
            || item.Perpendicular.DotProduct(frame.Perpendicular) >= 0)
        {
            return false;
        }

        double perpGapMm = UnitManager.FootToWholeMm(Math.Abs(frame.PerpOffset - pair.ItemPerpOffset));
        return perpGapMm < DimensionThresholds.OppositeCollinearPerpMm
            && SegmentMergePredicate.ContinuesAlong(
                frame.AlongMin,
                frame.AlongMax,
                pair.ItemAlongMin,
                pair.ItemAlongMax,
                OppositeAlongGapFt(frame, item));
    }

    // RoomHole продолжает прямую с зазором OppositeHoleAlongGapMm.
    private static double OppositeAlongGapFt(DimLine left, DimLine right)
        => UnitManager.MmToFoot(left.Weight == BoundaryWeight.RoomHole || right.Weight == BoundaryWeight.RoomHole
            ? DimensionThresholds.OppositeHoleAlongGapMm
            : DimensionThresholds.CollinearGapMm);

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

    private static PlanXyIndex BuildNestedIndex(LineFacts[] facts, double padFt)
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
                if (sibling.Line.Perpendicular.DotProduct(line.Line.Perpendicular) >= 0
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

    // Nested: короткую поглощает самая длинная линия, которая сама её покрывает (зазор ≤ 1500 мм).
    // Если эта линия поглощена более длинной, которая короткую не покрывает, короткая остаётся.
    private static void MergeNestedSameSide(
        LineFacts[] facts,
        bool[] drop,
        PlanXyIndex nestedIndex,
        double nestedPadFt,
        IReadOnlyList<RoomHoleGridReach.Axis> walls)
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
            _ = nestedIndex.Visit(RoomLineMerger.Envelope(facts[lineIndex].Line, nestedPadFt), other =>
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

            List<DimLine> lines = AbsorbAwayFromWalls(facts, drop, entry.Key, group, walls);
            if (lines.Count > 1)
            {
                facts[entry.Key] = new LineFacts(RoomHolePairResolver.Measure(MergeNestedGroup(lines), walls), default);
            }
        }
    }

    // По возрастанию PerpOffset в базисе рамы: меньший сдвиг оси первым, дальняя, что утащила бы ось за стену,
    // остаётся отдельной. Ось рамы на месте — вложенная лишь не перескакивает стену; ось сдвигается — каждая
    // сдвинутая ещё на MergeMinWallGapMm не доходит до стены, а WallGapMm новой оси ≥ MergeMinWallGapMm.
    // Своя WallGapMm каждой линии меряется один раз.
    private static List<DimLine> AbsorbAwayFromWalls(
        LineFacts[] facts, bool[] drop, int keeper, List<int> group, IReadOnlyList<RoomHoleGridReach.Axis> walls)
    {
        DimLine frame = facts[keeper].Line;
        var lines = new List<DimLine>(group.Count) { frame };
        var accepted = new List<(double PerpOffset, int WallGapMm)>(group.Count)
        {
            (frame.PerpOffset, RoomHoleGridReach.AxisGapMm(frame.Span, walls)),
        };
        double alongMin = frame.AlongMin;
        double alongMax = frame.AlongMax;
        foreach ((int index, (double AlongMin, double AlongMax, double PerpOffset) item) in group
            .Where(index => index != keeper)
            .Select(index => (index, facts[index].Line.ProjectInto(frame)))
            .OrderBy(static member => member.Item2.PerpOffset))
        {
            var itemSpan = new RoomLineCornerJoin.AxisSpan(
                frame.Direction, frame.Perpendicular, item.AlongMin, item.AlongMax, item.PerpOffset);
            int itemGapMm = RoomHoleGridReach.AxisGapMm(itemSpan, walls);
            double perpOffset = Math.Max(frame.PerpOffset, item.PerpOffset);
            double newAlongMin = Math.Min(alongMin, item.AlongMin);
            double newAlongMax = Math.Max(alongMax, item.AlongMax);
            bool axisMoves = UnitManager.FootToWholeMm(perpOffset - frame.PerpOffset) > 0;
            double marginMm = axisMoves ? DimensionThresholds.MergeMinWallGapMm : 0;
            if (!AxisStaysClear([.. accepted, (item.PerpOffset, itemGapMm)], perpOffset, marginMm)
                || (axisMoves
                    && RoomHoleGridReach.AxisGapMm(
                        new RoomLineCornerJoin.AxisSpan(frame.Direction, frame.Perpendicular, newAlongMin, newAlongMax, perpOffset),
                        walls) < DimensionThresholds.MergeMinWallGapMm))
            {
                continue;
            }

            accepted.Add((item.PerpOffset, itemGapMm));
            lines.Add(facts[index].Line);
            alongMin = newAlongMin;
            alongMax = newAlongMax;
            drop[index] = true;
        }

        return lines;
    }

    private static bool AxisStaysClear(
        IEnumerable<(double PerpOffset, int WallGapMm)> lines, double perpOffset, double marginMm)
        => lines.All(line => UnitManager.FootToWholeMm(perpOffset - line.PerpOffset) <= 0
            || RoomLineMerger.ShiftAllowed(perpOffset - line.PerpOffset, line.WallGapMm, marginMm));

    private static bool Covers(LineFacts cover, LineFacts inner)
    {
        DimLine coverGeom = cover.Line;
        DimLine innerGeom = inner.Line;
        if (coverGeom.Weight == BoundaryWeight.Invisible
            || innerGeom.Weight == BoundaryWeight.Invisible
            || !VectorHelper.IsParallel(coverGeom.Direction, innerGeom.Direction)
            || !VectorHelper.AreCoDirectional(coverGeom.Perpendicular, innerGeom.Perpendicular))
        {
            return false;
        }

        (double alongMin, double alongMax, double perpOffset) = innerGeom.ProjectInto(coverGeom);

        return IsInsideCoverAlong(coverGeom.AlongMin, coverGeom.AlongMax, alongMin, alongMax)
            && UnitManager.FootToWholeMm(Math.Abs(perpOffset - coverGeom.PerpOffset)) <= DimensionThresholds.FilterPairMaxPerpMm;
    }

    // Победитель забирает только Id, не длину: снять можно лишь линию, лежащую внутри него вдоль оси.
    private static bool CoversAlong(DimLine cover, DimLine inner)
    {
        (double alongMin, double alongMax, _) = inner.ProjectInto(cover);
        return IsInsideCoverAlong(cover.AlongMin, cover.AlongMax, alongMin, alongMax);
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
        double candidateLength = LengthMm(facts[candidate].Line);
        double currentLength = LengthMm(facts[current].Line);
        if (candidateLength != currentLength)
        {
            return candidateLength > currentLength;
        }

        return candidate < current;
    }

    // Рама — покрывающая линия (lines[0]). Отступ — максимальный среди принятых (стены уже проверены).
    // Идёт после Attach: полоса Outline остаётся в DimensionElementIds и в принятые Id не переходит.
    private static DimLine MergeNestedGroup(IReadOnlyList<DimLine> lines)
    {
        DimLine frame = lines[0];
        double alongMin = frame.AlongMin;
        double alongMax = frame.AlongMax;
        double perpOffset = frame.PerpOffset;
        var segments = new List<RoomBoundarySegment>(frame.Segments.Count);

        foreach (DimLine item in lines)
        {
            (double itemAlongMin, double itemAlongMax, double itemPerpOffset) = item.ProjectInto(frame);
            alongMin = Math.Min(alongMin, itemAlongMin);
            alongMax = Math.Max(alongMax, itemAlongMax);
            perpOffset = Math.Max(perpOffset, itemPerpOffset);
            segments.AddRange(item.Segments);
        }

        return new DimLine(frame.Direction, frame.Perpendicular, alongMin, alongMax, perpOffset, segments)
        {
            Weight = lines.Select(static line => line.Weight).Combine(),
            DimensionElementIds = DimLine.UnionDimensionElementIds(lines),
            Geometry = segments.Count == 0 ? frame.RebuildGeometry(alongMin, alongMax, perpOffset) : null,
            TraceId = DimLineJournal.NextId([.. lines.Select(static line => line.TraceId)]),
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
        _ = coverIndex.Visit(RoomLineMerger.Envelope(line.Line, coverPadFt), coverIndexValue =>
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
        => UnitManager.FootToWholeMm(Math.Abs(line.ProjectInto(other).PerpOffset - other.PerpOffset))
            < DimensionThresholds.OppositePairMaxPerpMm;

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
