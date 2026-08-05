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
            return 0;
        }

        if (preferredStartSourceIds.Count == 0)
        {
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

            if (TryAxisIntersectionMeeting(
                    previous,
                    source.Start,
                    source.End,
                    source.WallDirection,
                    maxExtension,
                    minTurnSin,
                    partnerMustMeetNearStart: false,
                    out TopologyPoint meeting,
                    out TopologyPoint otherTip,
                    out double cost)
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

        best = new StitchCandidate(index, (currentEnd + targetTip) / 2, otherTip, cost);
    }

    /// <summary>
    /// Пересечение supporting lines: hit у End исходящего ребра и у tip партнёра (или только у Start при замыкании кольца).
    /// </summary>
    private static bool TryAxisIntersectionMeeting(
        WallContourEdge outgoing,
        TopologyPoint partnerStart,
        TopologyPoint partnerEnd,
        TopologyPoint partnerWallDirection,
        double maxExtension,
        double minTurnSin,
        bool partnerMustMeetNearStart,
        out TopologyPoint meeting,
        out TopologyPoint partnerExitTip,
        out double cost)
    {
        meeting = default;
        partnerExitTip = default;
        cost = double.PositiveInfinity;

        TopologyPoint outDir = outgoing.WallDirection.Normalize();
        TopologyPoint partnerDir = partnerWallDirection.Normalize();
        if (Math.Abs(outDir.Cross(partnerDir)) < minTurnSin)
        {
            return false;
        }

        TopologyPoint? hit = PlanarMath.LineIntersection(
            outgoing.Start,
            outDir,
            partnerStart,
            partnerDir,
            ParallelEpsilon);
        if (hit is null)
        {
            return false;
        }

        TopologyPoint point = hit.Value;
        double outLength = outgoing.Start.DistanceTo(outgoing.End);
        TopologyPoint outAlong = (outgoing.End - outgoing.Start).Normalize();
        double onOut = (point - outgoing.Start).Dot(outAlong);
        if (!PlanarMath.IsWithinSegmentBand(onOut, outLength, maxExtension)
            || onOut < outLength - maxExtension)
        {
            return false;
        }

        double partnerLength = partnerStart.DistanceTo(partnerEnd);
        TopologyPoint partnerAlong = (partnerEnd - partnerStart).Normalize();
        double onPartner = (point - partnerStart).Dot(partnerAlong);
        if (!PlanarMath.IsWithinSegmentBand(onPartner, partnerLength, maxExtension))
        {
            return false;
        }

        if (partnerMustMeetNearStart)
        {
            if (onPartner > maxExtension)
            {
                return false;
            }

            partnerExitTip = partnerEnd;
        }
        else
        {
            if (!PlanarMath.IsNearEndpoint(onPartner, partnerLength, maxExtension))
            {
                return false;
            }

            bool nearerIsStart = onPartner <= partnerLength * 0.5;
            partnerExitTip = nearerIsStart ? partnerEnd : partnerStart;
            TopologyPoint partnerEntryTip = nearerIsStart ? partnerStart : partnerEnd;
            double outExtension = outgoing.End.DistanceTo(point);
            double partnerExtension = partnerEntryTip.DistanceTo(point);
            if (outExtension > maxExtension || partnerExtension > maxExtension)
            {
                return false;
            }

            meeting = point;
            cost = Math.Max(outExtension, partnerExtension);
            return true;
        }

        TopologyPoint entryTip = partnerStart;
        double outExt = outgoing.End.DistanceTo(point);
        double partnerExt = entryTip.DistanceTo(point);
        if (outExt > maxExtension || partnerExt > maxExtension)
        {
            return false;
        }

        meeting = point;
        cost = Math.Max(outExt, partnerExt);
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
        else if (!TryAxisIntersectionMeeting(
                     last,
                     first.Start,
                     first.End,
                     first.WallDirection,
                     maxExtension,
                     minTurnSin,
                     partnerMustMeetNearStart: true,
                     out meeting,
                     out _,
                     out _))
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
