namespace GeometryUtils;

/// <summary>
/// Замыкает контур жадной сшивкой ближайших торцов (и пересечений осей в пределах ray).
/// Старт — только «чёрная» ось (валидная сторона Close), чтобы не строить кольцо
/// от красных висящих конструкций вне периметра.
/// </summary>
public static class WallContourTipStitcher
{
    private const double ParallelEpsilon = 1e-9;

    /// <summary>
    /// Строит одно замкнутое кольцо от оси из <paramref name="preferredStartSourceIds"/>.
    /// Участки дальше <paramref name="maxExtension"/> от текущей цепи игнорируются (не стартуют новое кольцо).
    /// Кандидат: tip↔tip или пересечение supporting lines в ±ray при <paramref name="minTurnSin"/>.
    /// </summary>
    public static WallContourBuildResult? TryStitch(
        IReadOnlyList<WallContourSourceSegment> segments,
        double maxExtension,
        double tolerance,
        IReadOnlyCollection<long>? preferredStartSourceIds = null,
        double minTurnSin = 0.5)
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
            StitchCandidate? candidate = FindBestCandidate(chain[^1], remaining, maxExtension, minTurnSin);
            if (candidate is null)
            {
                // Дальше ray — отдельная конструкция / красный остров; не начинаем новую цепь.
                break;
            }

            StitchCandidate pick = candidate.Value;
            WallContourSourceSegment source = remaining[pick.Index];
            remaining.RemoveAt(pick.Index);

            WallContourEdge previous = chain[^1];
            TopologyPoint previousMeeting = ProjectToAxis(pick.Meeting, previous.Start, previous.WallDirection);
            TopologyPoint sourceMeeting = ProjectToAxis(pick.Meeting, source.Start, source.WallDirection);

            chain[^1] = previous with { End = previousMeeting };
            AddGapConnector(chain, previousMeeting, sourceMeeting, tolerance);
            chain.Add(CreateEdge(source, sourceMeeting, pick.OtherTip));
        }

        return CloseRing(chain, maxExtension, tolerance, minTurnSin);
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

    private static StitchCandidate? FindBestCandidate(
        WallContourEdge previous,
        IReadOnlyList<WallContourSourceSegment> remaining,
        double maxExtension,
        double minTurnSin)
    {
        StitchCandidate? best = null;
        TopologyPoint currentEnd = previous.End;

        for (int i = 0; i < remaining.Count; i++)
        {
            WallContourSourceSegment source = remaining[i];

            ConsiderTip(ref best, i, currentEnd, source.Start, source.End, maxExtension);
            ConsiderTip(ref best, i, currentEnd, source.End, source.Start, maxExtension);

            if (TryRayMeeting(previous, source, maxExtension, minTurnSin, out TopologyPoint meeting, out TopologyPoint otherTip, out double cost)
                && cost <= maxExtension
                && (best is null || cost < best.Value.Cost))
            {
                best = new StitchCandidate(i, meeting, otherTip, cost);
            }
        }

        return best;
    }

    private static void ConsiderTip(
        ref StitchCandidate? best,
        int index,
        TopologyPoint currentEnd,
        TopologyPoint targetTip,
        TopologyPoint otherTip,
        double maxExtension)
    {
        double cost = currentEnd.DistanceTo(targetTip);
        if (cost > maxExtension || (best is not null && cost >= best.Value.Cost))
        {
            return;
        }

        TopologyPoint meeting = (currentEnd + targetTip) / 2;
        best = new StitchCandidate(index, meeting, otherTip, cost);
    }

    private static bool TryRayMeeting(
        WallContourEdge previous,
        WallContourSourceSegment source,
        double maxExtension,
        double minTurnSin,
        out TopologyPoint meeting,
        out TopologyPoint otherTip,
        out double cost)
    {
        meeting = default;
        otherTip = default;
        cost = double.PositiveInfinity;

        TopologyPoint prevDir = previous.WallDirection.Normalize();
        TopologyPoint srcDir = source.WallDirection.Normalize();
        if (Math.Abs(prevDir.Cross(srcDir)) < minTurnSin)
        {
            return false;
        }

        TopologyPoint? hit = PlanarMath.LineIntersection(
            previous.Start,
            prevDir,
            source.Start,
            srcDir,
            ParallelEpsilon);
        if (hit is null)
        {
            return false;
        }

        TopologyPoint point = hit.Value;

        double prevLength = previous.Start.DistanceTo(previous.End);
        TopologyPoint prevAlong = (previous.End - previous.Start).Normalize();
        double onPrev = (point - previous.Start).Dot(prevAlong);
        if (!PlanarMath.IsWithinSegmentBand(onPrev, prevLength, maxExtension)
            || onPrev < prevLength - maxExtension)
        {
            // Hit должен быть у торца currentEnd (конец текущего ребра), не у противоположного.
            return false;
        }

        double srcLength = source.Start.DistanceTo(source.End);
        TopologyPoint srcAlong = (source.End - source.Start).Normalize();
        double onSrc = (point - source.Start).Dot(srcAlong);
        if (!PlanarMath.IsWithinSegmentBand(onSrc, srcLength, maxExtension)
            || !PlanarMath.IsNearEndpoint(onSrc, srcLength, maxExtension))
        {
            return false;
        }

        TopologyPoint nearerTip = onSrc <= srcLength * 0.5 ? source.Start : source.End;
        otherTip = onSrc <= srcLength * 0.5 ? source.End : source.Start;

        double prevExtension = previous.End.DistanceTo(point);
        double srcExtension = nearerTip.DistanceTo(point);
        if (prevExtension > maxExtension || srcExtension > maxExtension)
        {
            return false;
        }

        meeting = point;
        cost = Math.Max(prevExtension, srcExtension);
        return true;
    }

    private static WallContourBuildResult? CloseRing(
        List<WallContourEdge> chain,
        double maxExtension,
        double tolerance,
        double minTurnSin)
    {
        if (chain.Count < 3)
        {
            return null;
        }

        WallContourEdge last = chain[^1];
        WallContourEdge first = chain[0];
        TopologyPoint meeting;
        if (last.End.DistanceTo(first.Start) <= maxExtension)
        {
            meeting = (last.End + first.Start) / 2;
        }
        else if (!TryCloseRingRayMeeting(last, first, maxExtension, minTurnSin, out meeting))
        {
            return null;
        }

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

    private static bool TryCloseRingRayMeeting(
        WallContourEdge last,
        WallContourEdge first,
        double maxExtension,
        double minTurnSin,
        out TopologyPoint meeting)
    {
        meeting = default;
        TopologyPoint lastDir = last.WallDirection.Normalize();
        TopologyPoint firstDir = first.WallDirection.Normalize();
        if (Math.Abs(lastDir.Cross(firstDir)) < minTurnSin)
        {
            return false;
        }

        TopologyPoint? hit = PlanarMath.LineIntersection(
            last.Start,
            lastDir,
            first.Start,
            firstDir,
            ParallelEpsilon);
        if (hit is null)
        {
            return false;
        }

        TopologyPoint point = hit.Value;
        double lastLength = last.Start.DistanceTo(last.End);
        TopologyPoint lastAlong = (last.End - last.Start).Normalize();
        double onLast = (point - last.Start).Dot(lastAlong);
        if (!PlanarMath.IsWithinSegmentBand(onLast, lastLength, maxExtension)
            || onLast < lastLength - maxExtension)
        {
            return false;
        }

        double firstLength = first.Start.DistanceTo(first.End);
        TopologyPoint firstAlong = (first.End - first.Start).Normalize();
        double onFirst = (point - first.Start).Dot(firstAlong);
        if (!PlanarMath.IsWithinSegmentBand(onFirst, firstLength, maxExtension)
            || onFirst > maxExtension)
        {
            return false;
        }

        if (last.End.DistanceTo(point) > maxExtension || first.Start.DistanceTo(point) > maxExtension)
        {
            return false;
        }

        meeting = point;
        return true;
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

    private readonly record struct StitchCandidate(int Index, TopologyPoint Meeting, TopologyPoint OtherTip, double Cost);
}
