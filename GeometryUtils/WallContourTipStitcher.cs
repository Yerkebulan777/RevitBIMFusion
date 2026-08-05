namespace GeometryUtils;

/// <summary>
/// Замыкает контур жадной сшивкой ближайших торцов. Старт — только «чёрная» ось
/// (валидная сторона Close), чтобы не строить кольцо от красных висящих конструкций вне периметра.
/// </summary>
public static class WallContourTipStitcher
{
    /// <summary>
    /// Строит одно замкнутое кольцо от оси из <paramref name="preferredStartSourceIds"/>.
    /// Участки дальше <paramref name="maxExtension"/> от текущей цепи игнорируются (не стартуют новое кольцо).
    /// </summary>
    public static WallContourBuildResult? TryStitch(
        IReadOnlyList<WallContourSourceSegment> segments,
        double maxExtension,
        double tolerance,
        IReadOnlyCollection<long>? preferredStartSourceIds = null)
    {
        if (segments is null)
        {
            throw new ArgumentNullException(nameof(segments));
        }

        List<WallContourSourceSegment> remaining = segments
            .Where(segment => segment.Start.DistanceTo(segment.End) > tolerance)
            .ToList();
        if (remaining.Count < 3)
        {
            return null;
        }

        int startIndex = FindPreferredStartIndex(remaining, preferredStartSourceIds);
        if (startIndex < 0)
        {
            return null;
        }

        WallContourSourceSegment first = remaining[startIndex];
        remaining.RemoveAt(startIndex);
        var chain = new List<WallContourEdge> { CreateEdge(first, first.Start, first.End) };

        while (remaining.Count > 0)
        {
            TipCandidate candidate = FindClosestTip(chain[^1].End, remaining);
            if (candidate.Distance > maxExtension)
            {
                // Дальше ray — отдельная конструкция / красный остров; не начинаем новую цепь.
                break;
            }

            WallContourSourceSegment source = remaining[candidate.Index];
            remaining.RemoveAt(candidate.Index);

            WallContourEdge previous = chain[^1];
            TopologyPoint meeting = (previous.End + candidate.TargetTip) / 2;
            TopologyPoint previousMeeting = ProjectToAxis(meeting, previous.Start, previous.WallDirection);
            TopologyPoint sourceMeeting = ProjectToAxis(meeting, source.Start, source.WallDirection);

            chain[^1] = previous with { End = previousMeeting };
            AddGapConnector(chain, previousMeeting, sourceMeeting, tolerance);
            chain.Add(CreateEdge(source, sourceMeeting, candidate.OtherTip));
        }

        return CloseRing(chain, maxExtension, tolerance);
    }

    private static int FindPreferredStartIndex(
        IReadOnlyList<WallContourSourceSegment> remaining,
        IReadOnlyCollection<long>? preferredStartSourceIds)
    {
        if (preferredStartSourceIds is null)
        {
            // Юнит-тесты без seed: старт с первого отрезка.
            return 0;
        }

        if (preferredStartSourceIds.Count == 0)
        {
            // Wire передал пустой набор чёрных сторон Close — стартовать не с чего.
            return -1;
        }

        for (int i = 0; i < remaining.Count; i++)
        {
            if (preferredStartSourceIds.Contains(remaining[i].SourceId))
            {
                return i;
            }
        }

        return -1;
    }

    private static TipCandidate FindClosestTip(TopologyPoint currentEnd, IReadOnlyList<WallContourSourceSegment> remaining)
    {
        var closest = new TipCandidate(0, remaining[0].Start, remaining[0].End, currentEnd.DistanceTo(remaining[0].Start));
        for (int i = 0; i < remaining.Count; i++)
        {
            WallContourSourceSegment source = remaining[i];
            double startDistance = currentEnd.DistanceTo(source.Start);
            if (startDistance < closest.Distance)
            {
                closest = new TipCandidate(i, source.Start, source.End, startDistance);
            }

            double endDistance = currentEnd.DistanceTo(source.End);
            if (endDistance < closest.Distance)
            {
                closest = new TipCandidate(i, source.End, source.Start, endDistance);
            }
        }

        return closest;
    }

    private static WallContourBuildResult? CloseRing(List<WallContourEdge> chain, double maxExtension, double tolerance)
    {
        if (chain.Count < 3 || chain[^1].End.DistanceTo(chain[0].Start) > maxExtension)
        {
            return null;
        }

        WallContourEdge last = chain[^1];
        WallContourEdge first = chain[0];
        TopologyPoint meeting = (last.End + first.Start) / 2;
        TopologyPoint lastMeeting = ProjectToAxis(meeting, last.Start, last.WallDirection);
        TopologyPoint firstMeeting = ProjectToAxis(meeting, first.End, first.WallDirection);

        chain[^1] = last with { End = lastMeeting };
        chain[0] = first with { Start = firstMeeting };
        AddGapConnector(chain, lastMeeting, firstMeeting, tolerance);

        for (int i = 0; i < chain.Count; i++)
        {
            if (chain[i].End.DistanceTo(chain[(i + 1) % chain.Count].Start) > tolerance)
            {
                return null;
            }
        }

        return new WallContourBuildResult(chain, new WallContourStats(0, 0, 0), FailureReason: null, [], []);
    }

    private static WallContourEdge CreateEdge(WallContourSourceSegment source, TopologyPoint start, TopologyPoint end) =>
        new(start, end, WallContourEdgeKind.Wall, source.SourceId, source.WallDirection);

    private static TopologyPoint ProjectToAxis(TopologyPoint point, TopologyPoint origin, TopologyPoint wallDirection)
    {
        TopologyPoint direction = wallDirection.Normalize();
        double parameter = (point - origin).Dot(direction);
        return origin + (direction * parameter);
    }

    private static void AddGapConnector(List<WallContourEdge> edges, TopologyPoint start, TopologyPoint end, double tolerance)
    {
        if (start.DistanceTo(end) <= tolerance)
        {
            return;
        }

        edges.Add(new WallContourEdge(start, end, WallContourEdgeKind.GapConnector, SourceId: 0, WallDirection: default));
    }

    private readonly record struct TipCandidate(int Index, TopologyPoint TargetTip, TopologyPoint OtherTip, double Distance);
}
