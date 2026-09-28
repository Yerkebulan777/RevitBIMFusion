using Autodesk.Revit.DB;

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
    /// Строит одно замкнутое кольцо от оси из preferredStartSourceIds.
    /// Участки дальше maxExtension от текущей цепи игнорируются (не стартуют новое кольцо).
    /// Кандидат: tip↔tip или пересечение supporting lines в ±ray при minTurnSin.
    /// </summary>
    public static WallContourBuildResult? TryStitch(
        IReadOnlyList<WallContourSourceSegment> segments,
        double maxExtension,
        double tolerance,
        IReadOnlyCollection<long> preferredStartSourceIds,
        double minTurnSin)
    {
        if (segments is null)
        {
            throw new ArgumentNullException(nameof(segments));
        }

        var remaining = segments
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
            XYZ entryTip = source.Start.DistanceTo(pick.OtherTip) <= tolerance ? source.End : source.Start;
            XYZ meeting = AxisCorner(pick.Meeting, previous, entryTip, pick.OtherTip, maxExtension, tolerance, minTurnSin);
            XYZ previousMeeting = ProjectToAxis(meeting, previous.Start, previous.WallDirection);
            XYZ sourceMeeting = ProjectToAxis(meeting, source.Start, source.WallDirection);

            chain[^1] = previous with { End = previousMeeting };
            AddGapConnector(chain, previousMeeting, sourceMeeting, tolerance);
            chain.Add(CreateEdge(source, sourceMeeting, pick.OtherTip));
        }

        return CloseRing(chain, maxExtension, tolerance, minTurnSin);
    }

    private static int FindPreferredStartIndex(
        IReadOnlyList<WallContourSourceSegment> remaining,
        IReadOnlyCollection<long> preferredStartSourceIds)
    {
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
        XYZ currentEnd = previous.End;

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
                    out XYZ meeting,
                    out XYZ otherTip,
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
        XYZ currentEnd,
        XYZ targetTip,
        XYZ otherTip,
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
        XYZ partnerStart,
        XYZ partnerEnd,
        XYZ partnerWallDirection,
        double maxExtension,
        double minTurnSin,
        bool partnerMustMeetNearStart,
        out XYZ meeting,
        out XYZ partnerExitTip,
        out double cost)
    {
        meeting = XYZ.Zero;
        partnerExitTip = XYZ.Zero;
        cost = double.PositiveInfinity;

        if (outgoing.WallDirection.IsZeroLength() || partnerWallDirection.IsZeroLength())
        {
            return false;
        }

        XYZ outDir = outgoing.WallDirection.Normalize();
        XYZ partnerDir = partnerWallDirection.Normalize();
        if (Math.Abs(PlanarMath.CrossZ(outDir, partnerDir)) < minTurnSin)
        {
            return false;
        }

        XYZ? hit = PlanarMath.LineIntersection(
            outgoing.Start,
            outDir,
            partnerStart,
            partnerDir,
            ParallelEpsilon);
        if (hit is null)
        {
            return false;
        }

        XYZ point = hit;
        XYZ outDelta = outgoing.End - outgoing.Start;
        XYZ partnerDelta = partnerEnd - partnerStart;
        if (outDelta.IsZeroLength() || partnerDelta.IsZeroLength())
        {
            return false;
        }

        double outLength = outgoing.Start.DistanceTo(outgoing.End);
        XYZ outAlong = outDelta.Normalize();
        double onOut = (point - outgoing.Start).DotProduct(outAlong);
        if (!PlanarMath.IsWithinSegmentBand(onOut, outLength, maxExtension)
            || onOut < outLength - maxExtension)
        {
            return false;
        }

        double partnerLength = partnerStart.DistanceTo(partnerEnd);
        XYZ partnerAlong = partnerDelta.Normalize();
        double onPartner = (point - partnerStart).DotProduct(partnerAlong);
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
            XYZ partnerEntryTip = nearerIsStart ? partnerStart : partnerEnd;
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

        XYZ entryTip = partnerStart;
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
        XYZ meeting;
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

        meeting = AxisCorner(meeting, last, first.Start, first.End, maxExtension, tolerance, minTurnSin);
        XYZ lastMeeting = ProjectToAxis(meeting, last.Start, last.WallDirection);
        XYZ firstMeeting = ProjectToAxis(meeting, first.End, first.WallDirection);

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

        return new WallContourBuildResult(chain, FailureReason: null, [], []);
    }

    /// <summary>
    /// Встреча торец↔торец непараллельных осей — их пересечение: проекции середины зазора
    /// на две оси не совпадают, стороны не доходят до угла и между ними встаёт косой GapConnector.
    /// Угол принимается, только если ни одна сторона не разворачивается (угол не за её дальним концом)
    /// и сдвигаемый торец уходит не дальше maxExtension. Иначе, как и у параллельных осей, — встреча как есть.
    /// </summary>
    private static XYZ AxisCorner(
        XYZ meeting,
        WallContourEdge previous,
        XYZ partnerEntry,
        XYZ partnerExit,
        double maxExtension,
        double tolerance,
        double minTurnSin)
    {
        XYZ previousDelta = previous.End - previous.Start;
        XYZ partnerDelta = partnerExit - partnerEntry;
        if (previousDelta.IsZeroLength() || partnerDelta.IsZeroLength())
        {
            return meeting;
        }

        XYZ previousDirection = previousDelta.Normalize();
        XYZ partnerDirection = partnerDelta.Normalize();
        if (Math.Abs(PlanarMath.CrossZ(previousDirection, partnerDirection)) < minTurnSin)
        {
            return meeting;
        }

        XYZ? corner = PlanarMath.LineIntersection(
            previous.Start,
            previousDirection,
            partnerEntry,
            partnerDirection,
            ParallelEpsilon);
        if (corner is null)
        {
            return meeting;
        }

        bool previousKept = (corner - previous.Start).DotProduct(previousDirection) > tolerance
            && corner.DistanceTo(previous.End) <= maxExtension;
        bool partnerKept = (partnerExit - corner).DotProduct(partnerDirection) > tolerance
            && corner.DistanceTo(partnerEntry) <= maxExtension;

        return previousKept && partnerKept ? corner : meeting;
    }

    private static WallContourEdge CreateEdge(WallContourSourceSegment source, XYZ start, XYZ end) =>
        new(start, end, WallContourEdgeKind.Wall, source.SourceId, source.WallDirection);

    private static XYZ ProjectToAxis(XYZ point, XYZ origin, XYZ wallDirection)
    {
        if (wallDirection.IsZeroLength())
        {
            return origin;
        }

        XYZ direction = wallDirection.Normalize();
        double parameter = (point - origin).DotProduct(direction);
        return origin + (direction * parameter);
    }

    private static void AddGapConnector(List<WallContourEdge> edges, XYZ start, XYZ end, double tolerance)
    {
        if (start.DistanceTo(end) <= tolerance)
        {
            return;
        }

        edges.Add(new WallContourEdge(start, end, WallContourEdgeKind.GapConnector, SourceId: 0, WallDirection: XYZ.Zero));
    }

    private readonly record struct StitchCandidate(int Index, XYZ Meeting, XYZ OtherTip, double Cost);
}
