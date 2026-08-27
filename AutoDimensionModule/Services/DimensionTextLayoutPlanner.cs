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

internal readonly record struct OffsetCandidate(int AlongSteps, int PerpMultiplier, int PerpendicularAttempts)
{
    internal int ParallelAttempts => AlongSteps;
}

internal static class DimensionTextLayoutPlanner
{
    private static readonly OffsetCandidate[] AlongCandidates =
    [
        new(0, 0, 0),
        new(1, 0, 0),
        new(2, 0, 0),
        new(3, 0, 0),
    ];

    private static readonly OffsetCandidate[] PerpendicularCandidates =
    [
        new(3, 1, 1),
        new(3, -2, 2),
        new(3, 3, 3),
        new(3, -4, 4),
        new(3, 5, 5),
    ];

    internal static IReadOnlyList<OffsetCandidate> Candidates(bool isTerminal)
    {
        if (isTerminal)
        {
            return AlongCandidates;
        }

        var rows = new OffsetCandidate[AlongCandidates.Length + PerpendicularCandidates.Length];
        AlongCandidates.CopyTo(rows, 0);
        PerpendicularCandidates.CopyTo(rows, AlongCandidates.Length);
        return rows;
    }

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

    internal static IReadOnlyList<DimensionTextLayoutTarget> CreateTargets(DimensionTextLayoutLine line, TextOutlineSizing sizing)
    {
        if (line.Segments.Count == 0)
        {
            return [];
        }

        ChainFrame frame = ChainFrame.From(line);
        List<DimensionTextLayoutSegment> ordered = new(line.Segments);
        ordered.Sort((left, right) => frame.Project(left.Center).CompareTo(frame.Project(right.Center)));
        double chainCentre = (frame.Project(ordered[0].Center) + frame.Project(ordered[^1].Center)) / 2;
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
                int alongSign = AlongSign(isFirst, isLast, groupSize, local, frame.Project(segment.Center), chainCentre);
                targets.Add(new DimensionTextLayoutTarget(segment.Index, isFirst || isLast, true, groupSize, rankFromEdge, alongSign));
            }
        }
    }

    internal static DimensionTextLayoutDecision TryPlace(DimensionTextLayoutLine line, DimensionTextLayoutTarget target, TextOutlineSizing sizing, IReadOnlyList<PlanElementOutline> elementObstacles, IReadOnlyList<TextOutline> textObstacles)
    {
        DimensionTextLayoutSegment segment = line.Segments.First(item => item.Index == target.SegmentIndex);
        ChainFrame frame = ChainFrame.From(line);
        double alongStep = AlongShiftModule(sizing.Width, line.Segments);
        double baseAlong = target.IsShort ? (target.GroupSize - target.RankFromEdge) * alongStep : 0;
        double basePerp = target.IsShort && !target.IsTerminal ? target.RankFromEdge * sizing.Height : 0;
        TopologyPoint origin = segment.Center + (frame.Along * (target.AlongSign * baseAlong)) + (frame.Perpendicular * basePerp);

        if (TryRows(AlongCandidates, out DimensionTextLayoutDecision decision))
        {
            return decision;
        }

        if (!target.IsTerminal && TryRows(PerpendicularCandidates, out decision))
        {
            return decision;
        }

        return Missed(target.SegmentIndex, parallelAttempts: 3, perpendicularAttempts: target.IsTerminal ? 0 : 5);

        bool TryRows(OffsetCandidate[] rows, out DimensionTextLayoutDecision placed)
        {
            foreach (OffsetCandidate candidate in rows)
            {
                TopologyPoint position = origin
                    + (frame.Along * (target.AlongSign * candidate.AlongSteps * alongStep))
                    + (frame.Perpendicular * (candidate.PerpMultiplier * sizing.Height));
                if (TryCandidate(position, frame.Along, sizing, elementObstacles, textObstacles, out TextOutline outline))
                {
                    placed = Placed(
                        target.SegmentIndex,
                        position,
                        outline,
                        (basePerp + (candidate.PerpMultiplier * sizing.Height)) != 0,
                        candidate.ParallelAttempts,
                        candidate.PerpendicularAttempts);
                    return true;
                }
            }

            placed = default;
            return false;
        }
    }

    private static IReadOnlyList<int> GroupOrder(int groupSize)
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

    private readonly record struct ChainFrame(TopologyPoint Along, TopologyPoint Perpendicular)
    {
        internal static ChainFrame From(DimensionTextLayoutLine line)
        {
            TopologyPoint along = Canonical(line.Along);
            TopologyPoint perpendicular = line.Perpendicular.IsZeroLength()
                ? new TopologyPoint(-along.Y, along.X)
                : line.Perpendicular.Normalize();
            return new ChainFrame(along, perpendicular);
        }

        internal double Project(TopologyPoint point) => point.Dot(Along);

        private static TopologyPoint Canonical(TopologyPoint along)
        {
            TopologyPoint unit = along.IsZeroLength() ? new TopologyPoint(1, 0) : along.Normalize();
            return unit.X < 0 || (Math.Abs(unit.X) < 1e-9 && unit.Y < 0) ? unit.Negate() : unit;
        }
    }
}
