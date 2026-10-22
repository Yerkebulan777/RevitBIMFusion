using AutoDimensionModule.Services;

namespace AutoDimensionModule.Services.TextLayout;

internal static class LabelGeometry
{
    private const double Tolerance = 1e-9;

    internal static bool Conflicts(LabelCandidate first, LabelCandidate second)
    {
        if (!first.Envelope.Expand(Tolerance).Intersects(second.Envelope))
        {
            return false;
        }

        if (first.Frame.Intersects(second.Frame))
        {
            return true;
        }

        if (!first.HasLeader || !second.HasLeader)
        {
            return false;
        }

        LabelPoint? sharedOrigin = first.Origin == second.Origin ? first.Origin : null;
        return LeadersConflict(first.Origin, first.Elbow, second.Origin, second.Elbow, sharedOrigin)
            || LeadersConflict(first.Origin, first.Elbow, second.Elbow, second.End, sharedOrigin)
            || LeadersConflict(first.Elbow, first.End, second.Origin, second.Elbow, sharedOrigin)
            || LeadersConflict(first.Elbow, first.End, second.Elbow, second.End, sharedOrigin);
    }

    internal static int ConflictCount(IReadOnlyList<LabelCandidate> labels, Func<int, LabelCandidate, int> obstacleHits)
    {
        int conflicts = 0;
        for (int i = 0; i < labels.Count; i++)
        {
            for (int j = i + 1; j < labels.Count; j++)
            {
                conflicts += Conflicts(labels[i], labels[j]) ? 1 : 0;
            }

            conflicts += obstacleHits(i, labels[i]);
        }

        return conflicts;
    }

    internal static int ObstacleHits(LabelQuad frame, IEnumerable<LabelQuad> obstacles) => obstacles.Count(frame.Intersects);

    internal static bool SegmentsIntersect(LabelPoint firstStart, LabelPoint firstEnd, LabelPoint secondStart, LabelPoint secondEnd)
    {
        if (!XyBox.FromCorners(firstStart.X, firstStart.Y, firstEnd.X, firstEnd.Y).Expand(Tolerance)
            .Overlaps(XyBox.FromCorners(secondStart.X, secondStart.Y, secondEnd.X, secondEnd.Y).Expand(Tolerance)))
        {
            return false;
        }

        int firstSide = Side(firstStart, firstEnd, secondStart);
        int secondSide = Side(firstStart, firstEnd, secondEnd);
        int thirdSide = Side(secondStart, secondEnd, firstStart);
        int fourthSide = Side(secondStart, secondEnd, firstEnd);
        if (firstSide == 0 && OnSegment(secondStart, firstStart, firstEnd))
        {
            return true;
        }

        if (secondSide == 0 && OnSegment(secondEnd, firstStart, firstEnd))
        {
            return true;
        }

        if (thirdSide == 0 && OnSegment(firstStart, secondStart, secondEnd))
        {
            return true;
        }

        if (fourthSide == 0 && OnSegment(firstEnd, secondStart, secondEnd))
        {
            return true;
        }

        return firstSide * secondSide < 0 && thirdSide * fourthSide < 0;
    }

    private static bool LeadersConflict(LabelPoint firstStart, LabelPoint firstEnd, LabelPoint secondStart, LabelPoint secondEnd, LabelPoint? sharedOrigin)
    {
        if (!SegmentsIntersect(firstStart, firstEnd, secondStart, secondEnd))
        {
            return false;
        }

        if (sharedOrigin is not { } origin)
        {
            return true;
        }

        if ((firstStart != origin && firstEnd != origin) || (secondStart != origin && secondEnd != origin))
        {
            return true;
        }

        LabelPoint firstOther = firstStart == origin ? firstEnd : firstStart;
        LabelPoint secondOther = secondStart == origin ? secondEnd : secondStart;
        if (firstOther == origin || secondOther == origin)
        {
            return false;
        }

        return Side(origin, firstOther, secondOther) == 0 && (firstOther - origin).Dot(secondOther - origin) > 0;
    }

    private static int Side(LabelPoint start, LabelPoint end, LabelPoint point)
    {
        LabelPoint direction = end - start;
        LabelPoint relative = point - start;
        double cross = (direction.X * relative.Y) - (direction.Y * relative.X);
        double tolerance = Tolerance * Math.Max(1, direction.Length);
        return cross > tolerance ? 1 : cross < -tolerance ? -1 : 0;
    }

    private static bool OnSegment(LabelPoint point, LabelPoint start, LabelPoint end) =>
        point.X >= Math.Min(start.X, end.X) - Tolerance
        && point.X <= Math.Max(start.X, end.X) + Tolerance
        && point.Y >= Math.Min(start.Y, end.Y) - Tolerance
        && point.Y <= Math.Max(start.Y, end.Y) + Tolerance;
}
