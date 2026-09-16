namespace AutoDimensionModule.Services.TextLayout;
internal static class LabelGeometry
{
    private const double Tolerance = 1e-9;
    internal static bool IntersectsObstacle(LabelCandidate candidate, LabelBox obstacle) => candidate.TextQuad.Overlaps(LabelQuad.FromBox(obstacle)) || (candidate.HasLeader && (SegmentHitsBox(candidate.Origin, candidate.Elbow, obstacle) || SegmentHitsBox(candidate.Elbow, candidate.End, obstacle)));

    internal static bool IntersectsObstacle(LabelCandidate candidate, LabelQuad textQuad, LabelBox obstacle) => textQuad.Overlaps(LabelQuad.FromBox(obstacle)) || (candidate.HasLeader && (SegmentHitsBox(candidate.Origin, candidate.Elbow, obstacle) || SegmentHitsBox(candidate.Elbow, candidate.End, obstacle)));
    internal static bool Blocks(LabelCandidate first, LabelCandidate second) => ViolatesChainOrder(first, second) || Conflicts(first, second);
    internal static bool ViolatesChainOrder(LabelCandidate first, LabelCandidate second)
    {
        if (first.ChainId != second.ChainId || first.Sequence == second.Sequence)
        {
            return false;
        }

        LabelCandidate earlier = first.Sequence < second.Sequence ? first : second;
        LabelCandidate later = first.Sequence < second.Sequence ? second : first;
        double gap = Math.Max(first.OrderTolerance, second.OrderTolerance);
        return later.AlongCoordinate + Tolerance < earlier.AlongCoordinate + gap;
    }

    internal static bool Conflicts(LabelCandidate first, LabelCandidate second)
    {
        if (!first.Envelope.Expand(Tolerance).Intersects(second.Envelope))
        {
            return false;
        }

        LabelQuad firstQuad = first.TextQuad;
        LabelQuad secondQuad = second.TextQuad;
        if (firstQuad.Overlaps(secondQuad))
        {
            return true;
        }

        if (first.HasLeader && (SegmentHitsQuad(first.Origin, first.Elbow, secondQuad) || SegmentHitsQuad(first.Elbow, first.End, secondQuad)))
        {
            return true;
        }

        if (second.HasLeader && (SegmentHitsQuad(second.Origin, second.Elbow, firstQuad) || SegmentHitsQuad(second.Elbow, second.End, firstQuad)))
        {
            return true;
        }

        if (!first.HasLeader || !second.HasLeader)
        {
            return false;
        }

        LabelPoint? sharedOrigin = first.Origin == second.Origin ? first.Origin : null;
        return LeadersConflict(first.Origin, first.Elbow, second.Origin, second.Elbow, sharedOrigin) || LeadersConflict(first.Origin, first.Elbow, second.Elbow, second.End, sharedOrigin) || LeadersConflict(first.Elbow, first.End, second.Origin, second.Elbow, sharedOrigin) || LeadersConflict(first.Elbow, first.End, second.Elbow, second.End, sharedOrigin);
    }

    internal static bool SegmentHitsBox(LabelPoint start, LabelPoint end, LabelBox box)
    {
        double minimum = 0;
        double maximum = 1;
        return Clip(start.X, end.X - start.X, (box.MinX, box.MaxX), ref minimum, ref maximum) && Clip(start.Y, end.Y - start.Y, (box.MinY, box.MaxY), ref minimum, ref maximum);
    }

    internal static bool SegmentHitsQuad(LabelPoint start, LabelPoint end, LabelQuad quad)
    {
        LabelPoint axisX = quad.B - quad.A;
        LabelPoint axisY = quad.D - quad.A;
        double width = axisX.Length;
        double height = axisY.Length;
        if (width <= Tolerance || height <= Tolerance)
        {
            return false;
        }

        LabelPoint unitX = axisX * (1 / width);
        LabelPoint unitY = axisY * (1 / height);
        return SegmentHitsBox(ToLocal(start, quad.A, unitX, unitY), ToLocal(end, quad.A, unitX, unitY), new LabelBox(0, 0, width, height));
    }

    private static LabelPoint ToLocal(LabelPoint point, LabelPoint origin, LabelPoint unitX, LabelPoint unitY)
    {
        LabelPoint relative = point - origin;
        return new LabelPoint(relative.Dot(unitX), relative.Dot(unitY));
    }

    internal static bool SegmentsIntersect(LabelPoint firstStart, LabelPoint firstEnd, LabelPoint secondStart, LabelPoint secondEnd)
    {
        if (!LabelBox.Between(firstStart, firstEnd).Expand(Tolerance).BoundsOverlap(LabelBox.Between(secondStart, secondEnd)))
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

        // Общая начальная точка разрешена; общий участок выносок — нет.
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

    private static bool OnSegment(LabelPoint point, LabelPoint start, LabelPoint end) => point.X >= Math.Min(start.X, end.X) - Tolerance && point.X <= Math.Max(start.X, end.X) + Tolerance && point.Y >= Math.Min(start.Y, end.Y) - Tolerance && point.Y <= Math.Max(start.Y, end.Y) + Tolerance;
    private static bool Clip(double start, double direction, (double Minimum, double Maximum) bounds, ref double minimum, ref double maximum)
    {
        if (Math.Abs(direction) <= Tolerance)
        {
            return start >= bounds.Minimum - Tolerance && start <= bounds.Maximum + Tolerance;
        }

        double first = (bounds.Minimum - Tolerance - start) / direction;
        double second = (bounds.Maximum + Tolerance - start) / direction;
        minimum = Math.Max(minimum, Math.Min(first, second));
        maximum = Math.Min(maximum, Math.Max(first, second));
        return minimum <= maximum;
    }
}