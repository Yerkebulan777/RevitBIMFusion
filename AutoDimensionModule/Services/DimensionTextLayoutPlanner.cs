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

    // Порядок TryPlace: длинные сегменты по длине убыванию, затем короткие группы по сумме длин
    // возрастанию; внутри группы — от краёв к центру. Геометрия группы (ранг, знак вдоль) от оси цепочки.
    internal static IReadOnlyList<DimensionTextLayoutTarget> CreateTargets(DimensionTextLayoutLine line, TextOutlineSizing sizing)
    {
        if (line.Segments.Count == 0)
        {
            return [];
        }

        ChainFrame frame = ChainFrame.From(line);
        List<DimensionTextLayoutSegment> ordered = new(line.Segments);
        ordered.Sort((left, right) => frame.Project(left.Center).CompareTo(frame.Project(right.Center)));
        PlacementRuns runs = CollectRuns(ordered, sizing.Width);
        runs.LongIndices.Sort((left, right) =>
        {
            int byLength = ordered[right].Length.CompareTo(ordered[left].Length);
            return byLength != 0 ? byLength : left.CompareTo(right);
        });
        runs.ShortGroups.Sort(static (left, right) =>
        {
            int byLength = left.Length.CompareTo(right.Length);
            return byLength != 0 ? byLength : left.Start.CompareTo(right.Start);
        });

        return EmitTargets(
            ordered,
            runs.LongIndices,
            runs.ShortGroups,
            frame,
            (frame.Project(ordered[0].Center) + frame.Project(ordered[^1].Center)) / 2);
    }

    private static PlacementRuns CollectRuns(IReadOnlyList<DimensionTextLayoutSegment> ordered, double width)
    {
        var longIndices = new List<int>();
        var shortGroups = new List<ShortGroup>();
        int i = 0;
        while (i < ordered.Count)
        {
            if (ordered[i].Length >= width)
            {
                longIndices.Add(i);
                i++;
                continue;
            }

            int start = i;
            double length = 0;
            while (i < ordered.Count && ordered[i].Length < width)
            {
                length += ordered[i].Length;
                i++;
            }

            shortGroups.Add(new ShortGroup(start, i - start, length));
        }

        return new PlacementRuns(longIndices, shortGroups);
    }

    private static IReadOnlyList<DimensionTextLayoutTarget> EmitTargets(
        IReadOnlyList<DimensionTextLayoutSegment> ordered,
        IReadOnlyList<int> longIndices,
        IReadOnlyList<ShortGroup> shortGroups,
        ChainFrame frame,
        double chainCentre)
    {
        var targets = new List<DimensionTextLayoutTarget>(ordered.Count);
        foreach (int sortedIndex in longIndices)
        {
            targets.Add(LongTarget(ordered, sortedIndex));
        }

        foreach (ShortGroup group in shortGroups)
        {
            foreach (int local in GroupOrder(group.Size))
            {
                int sortedIndex = group.Start + local;
                DimensionTextLayoutSegment segment = ordered[sortedIndex];
                bool isFirst = sortedIndex == 0;
                bool isLast = sortedIndex == ordered.Count - 1;
                int rankFromEdge = Math.Min(local + 1, group.Size - local);
                int alongSign = AlongSign(isFirst, isLast, group.Size, local, frame.Project(segment.Center), chainCentre);
                targets.Add(new DimensionTextLayoutTarget(segment.Index, isFirst || isLast, true, group.Size, rankFromEdge, alongSign));
            }
        }

        return targets;
    }

    internal static DimensionTextLayoutDecision TryPlace(DimensionTextLayoutLine line, DimensionTextLayoutTarget target, TextOutlineSizing sizing, IReadOnlyList<PlanElementOutline> elementObstacles, IReadOnlyList<TextOutline> textObstacles) =>
        TryPlaceAt(line, target, sizing, elementObstacles, WorldBoxes(textObstacles), AlongShiftModule(sizing.Width, line.Segments));

    internal static DimensionTextLayoutDecision TryPlaceAt(
        DimensionTextLayoutLine line,
        DimensionTextLayoutTarget target,
        TextOutlineSizing sizing,
        IReadOnlyList<PlanElementOutline> elementObstacles,
        IReadOnlyList<PlanElementOutline> textBoxes,
        double alongStep)
    {
        DimensionTextLayoutSegment segment = line.Segments[target.SegmentIndex];
        ChainFrame frame = ChainFrame.From(line);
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
                if (TryCandidate(position, frame.Along, sizing, elementObstacles, textBoxes, out TextOutline outline))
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

    private static PlanElementOutline[] WorldBoxes(IReadOnlyList<TextOutline> texts)
    {
        var boxes = new PlanElementOutline[texts.Count];
        for (int i = 0; i < texts.Count; i++)
        {
            boxes[i] = texts[i].ToWorldBox();
        }

        return boxes;
    }

    private static bool TryCandidate(TopologyPoint position, TopologyPoint along, TextOutlineSizing sizing, IReadOnlyList<PlanElementOutline> elementObstacles, IReadOnlyList<PlanElementOutline> textBoxes, out TextOutline outline)
    {
        outline = new TextOutline(position, along, sizing.Width, sizing.Height);
        PlanElementOutline box = outline.ToWorldBox();
        foreach (PlanElementOutline element in elementObstacles)
        {
            if (box.Intersects(element))
            {
                return false;
            }
        }

        foreach (PlanElementOutline text in textBoxes)
        {
            if (box.Intersects(text))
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

    private readonly record struct ShortGroup(int Start, int Size, double Length);

    private readonly record struct PlacementRuns(List<int> LongIndices, List<ShortGroup> ShortGroups);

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
