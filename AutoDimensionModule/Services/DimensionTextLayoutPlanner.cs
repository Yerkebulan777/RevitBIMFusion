using GeometryUtils;

namespace AutoDimensionModule.Services;

internal enum DimensionTextChainKind
{
    Perimeter,
    Room,
}

internal readonly record struct DimensionTextLayoutSegment(int Index, double Length, TopologyPoint Center);

internal readonly record struct DimensionTextLayoutLine(TopologyPoint Along, TopologyPoint Perpendicular, DimensionTextChainKind Kind, IReadOnlyList<DimensionTextLayoutSegment> Segments);

internal readonly record struct DimensionTextLayoutTarget(int SegmentIndex, bool IsTerminal, bool IsShort, int GroupSize, int RankFromEdge, int AlongSign);

internal readonly record struct DimensionTextLayoutDecision(int SegmentIndex, bool IsPlaced, TopologyPoint Position, TextOutline Outline, bool RequiresLeader, int ParallelAttempts, int PerpendicularAttempts);

internal static class DimensionTextLayoutPlanner
{
    private static readonly int[] PerpendicularMultipliers = [1, -2, 3, -4, 5];

    internal static IReadOnlyList<int> GroupOrder(int groupSize)
    {
        var order = new List<int>(groupSize);
        int left = 0;
        int right = groupSize - 1;

        while (left <= right)
        {
            order.Add(left++);
            if (left <= right)
            {
                order.Add(right--);
            }
        }

        return order;
    }

    internal static int ParallelStepCount(int groupSize, int rankFromEdge) => groupSize - rankFromEdge;

    internal static double AlongShiftModule(double referenceWidth, IReadOnlyList<DimensionTextLayoutSegment> segments)
    {
        int count = segments.Count;
        if (count == 0)
        {
            return 0;
        }

        double totalLength = 0;
        foreach (DimensionTextLayoutSegment segment in segments)
        {
            totalLength += segment.Length;
        }

        double module = (referenceWidth + (totalLength / count)) / 4;
        return Math.Min(module, referenceWidth);
    }

    internal static IReadOnlyList<int> PerpendicularRetryMultipliers() => PerpendicularMultipliers;

    internal static IReadOnlyList<DimensionTextLayoutTarget> CreateTargets(DimensionTextLayoutLine line, TextOutlineSizing sizing)
    {
        if (line.Segments.Count == 0)
        {
            return [];
        }

        TopologyPoint along = CanonicalAlong(line.Along);
        List<DimensionTextLayoutSegment> ordered = new(line.Segments);
        ordered.Sort((a, b) => a.Center.Dot(along).CompareTo(b.Center.Dot(along)));
        double chainCentre = (ordered[0].Center.Dot(along) + ordered[^1].Center.Dot(along)) / 2;
        var targets = new List<DimensionTextLayoutTarget>(ordered.Count);
        int i = 0;
        while (i < ordered.Count)
        {
            if (ordered[i].Length >= sizing.Width)
            {
                targets.Add(LongTarget(ordered, i));
                i++;
                continue;
            }

            int start = i;
            while (i < ordered.Count && ordered[i].Length < sizing.Width)
            {
                i++;
            }

            AppendGroup(start, i - start);
        }

        return targets;

        void AppendGroup(int start, int groupSize)
        {
            foreach (int local in GroupOrder(groupSize))
            {
                int sortedIndex = start + local;
                DimensionTextLayoutSegment segment = ordered[sortedIndex];
                bool isFirst = sortedIndex == 0;
                bool isLast = sortedIndex == ordered.Count - 1;
                int rankFromEdge = Math.Min(local + 1, groupSize - local);
                int alongSign = AlongSign(isFirst, isLast, groupSize, local, segment.Center.Dot(along), chainCentre);
                targets.Add(new DimensionTextLayoutTarget(segment.Index, isFirst || isLast, true, groupSize, rankFromEdge, alongSign));
            }
        }
    }

    internal static DimensionTextLayoutDecision TryPlace(DimensionTextLayoutLine line, DimensionTextLayoutTarget target, TextOutlineSizing sizing, IReadOnlyList<PlanElementOutline> elementObstacles, IReadOnlyList<TextOutline> textObstacles)
    {
        DimensionTextLayoutSegment segment = line.Segments.First(item => item.Index == target.SegmentIndex);
        TopologyPoint along = CanonicalAlong(line.Along);
        TopologyPoint perpendicular = line.Perpendicular.IsZeroLength()
            ? new TopologyPoint(-along.Y, along.X)
            : line.Perpendicular.Normalize();
        double alongStep = AlongShiftModule(sizing.Width, line.Segments);
        double parallel = target.IsShort ? ParallelStepCount(target.GroupSize, target.RankFromEdge) * alongStep : 0;
        double basePerp = target.IsShort && !target.IsTerminal ? target.RankFromEdge * sizing.Height : 0;
        TopologyPoint origin = segment.Center + (along * (target.AlongSign * parallel)) + (perpendicular * basePerp);

        if (TryCandidate(origin, along, sizing, elementObstacles, textObstacles, out TextOutline outline))
        {
            return Placed(target.SegmentIndex, origin, outline, basePerp != 0, parallelAttempts: 0, perpendicularAttempts: 0);
        }

        for (int step = 1; step <= 3; step++)
        {
            TopologyPoint shifted = origin + (along * (target.AlongSign * step * alongStep));
            if (TryCandidate(shifted, along, sizing, elementObstacles, textObstacles, out outline))
            {
                return Placed(target.SegmentIndex, shifted, outline, basePerp != 0, step, perpendicularAttempts: 0);
            }
        }

        if (target.IsTerminal)
        {
            return Missed(target.SegmentIndex, parallelAttempts: 3, perpendicularAttempts: 0);
        }

        TopologyPoint alongLimit = origin + (along * (target.AlongSign * 3 * alongStep));
        for (int i = 0; i < PerpendicularMultipliers.Length; i++)
        {
            int multiplier = PerpendicularMultipliers[i];
            TopologyPoint shifted = alongLimit + (perpendicular * (multiplier * sizing.Height));
            if (TryCandidate(shifted, along, sizing, elementObstacles, textObstacles, out outline))
            {
                return Placed(target.SegmentIndex, shifted, outline, (basePerp + (multiplier * sizing.Height)) != 0, 3, i + 1);
            }
        }

        return Missed(target.SegmentIndex, parallelAttempts: 3, perpendicularAttempts: 5);
    }

    private static DimensionTextLayoutTarget LongTarget(IReadOnlyList<DimensionTextLayoutSegment> ordered, int sortedIndex)
    {
        bool isFirst = sortedIndex == 0;
        bool isLast = sortedIndex == ordered.Count - 1;
        int alongSign = isFirst && !isLast ? -1 : 1;
        return new DimensionTextLayoutTarget(ordered[sortedIndex].Index, isFirst || isLast, false, 1, 1, alongSign);
    }

    private static int AlongSign(bool isFirst, bool isLast, int groupSize, int local, double projection, double chainCentre)
    {
        if (isFirst || isLast)
        {
            return isFirst && !isLast ? -1 : 1;
        }

        if (groupSize % 2 == 1 && local == groupSize / 2)
        {
            return projection < chainCentre ? -1 : 1;
        }

        return local < groupSize / 2 ? -1 : 1;
    }

    private static TopologyPoint CanonicalAlong(TopologyPoint along)
    {
        TopologyPoint unit = along.IsZeroLength() ? new TopologyPoint(1, 0) : along.Normalize();
        return unit.X < 0 || (Math.Abs(unit.X) < 1e-9 && unit.Y < 0) ? unit.Negate() : unit;
    }

    private static bool TryCandidate(TopologyPoint position, TopologyPoint along, TextOutlineSizing sizing, IReadOnlyList<PlanElementOutline> elementObstacles, IReadOnlyList<TextOutline> textObstacles, out TextOutline outline)
    {
        outline = new TextOutline(position, along, sizing.Width, sizing.Height);
        foreach (PlanElementOutline element in elementObstacles)
        {
            if (outline.Intersects(element))
            {
                return false;
            }
        }

        foreach (TextOutline text in textObstacles)
        {
            if (outline.Intersects(text))
            {
                return false;
            }
        }

        return true;
    }

    private static DimensionTextLayoutDecision Placed(int segmentIndex, TopologyPoint position, TextOutline outline, bool requiresLeader, int parallelAttempts, int perpendicularAttempts) =>
        new(segmentIndex, true, position, outline, requiresLeader, parallelAttempts, perpendicularAttempts);

    private static DimensionTextLayoutDecision Missed(int segmentIndex, int parallelAttempts, int perpendicularAttempts) =>
        new(segmentIndex, false, default, default, false, parallelAttempts, perpendicularAttempts);
}
