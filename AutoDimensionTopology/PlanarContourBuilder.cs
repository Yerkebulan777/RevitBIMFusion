namespace AutoDimensionTopology;

/// <summary>Строит и проверяет замкнутый контур по упорядоченным опорным линиям.</summary>
public static class PlanarContourBuilder
{
    private const double GeometryEpsilon = 1e-9;
    private const double IntersectionTolerance = 1e-7;

    public static IReadOnlyList<TopologyPoint> Build(IReadOnlyList<PlanarContourSide> sourceSides, double mergeTolerance, double minimumLength)
    {
        if (sourceSides.Count < 3)
        {
            return [];
        }

        List<PlanarContourSide> sides = MergeCollinearSides(sourceSides, mergeTolerance);

        if (sides.Count < 3)
        {
            return [];
        }

        var corners = new List<TopologyPoint>(sides.Count);

        for (int index = 0; index < sides.Count; index++)
        {
            PlanarContourSide previous = sides[(index - 1 + sides.Count) % sides.Count];
            PlanarContourSide current = sides[index];

            if (!TryGetCorner(previous, current, mergeTolerance, out TopologyPoint corner))
            {
                return [];
            }

            corners.Add(corner);
        }

        for (int index = 0; index < corners.Count; index++)
        {
            TopologyPoint start = corners[index];
            TopologyPoint end = corners[(index + 1) % corners.Count];

            if (!IsFinite(start) || !IsFinite(end) || start.DistanceTo(end) < minimumLength)
            {
                return [];
            }
        }

        return HasSelfIntersection(corners) ? [] : corners;
    }

    private static List<PlanarContourSide> MergeCollinearSides(IReadOnlyList<PlanarContourSide> sides, double tolerance)
    {
        var merged = new List<PlanarContourSide>(sides.Count);

        foreach (PlanarContourSide side in sides)
        {
            if (merged.Count > 0 && CanMerge(merged[^1], side, tolerance))
            {
                PlanarContourSide previous = merged[^1];
                merged[^1] = previous with { GraphEnd = side.GraphEnd };
            }
            else
            {
                merged.Add(side);
            }
        }

        if (merged.Count > 1 && CanMerge(merged[^1], merged[0], tolerance))
        {
            PlanarContourSide last = merged[^1];
            merged[0] = merged[0] with { GraphStart = last.GraphStart };
            merged.RemoveAt(merged.Count - 1);
        }

        return merged;
    }

    private static bool CanMerge(PlanarContourSide left, PlanarContourSide right, double tolerance)
    {
        if (left.Direction.Dot(right.Direction) < 1 - GeometryEpsilon)
        {
            return false;
        }

        TopologyPoint perpendicular = new(-left.Direction.Y, left.Direction.X);
        return Math.Abs((right.Origin - left.Origin).Dot(perpendicular)) <= tolerance;
    }

    private static bool TryGetCorner(PlanarContourSide previous, PlanarContourSide current, double tolerance, out TopologyPoint corner)
    {
        double denominator = previous.Direction.Cross(current.Direction);

        if (Math.Abs(denominator) < GeometryEpsilon)
        {
            TopologyPoint perpendicular = new(-current.Direction.Y, current.Direction.X);

            if (Math.Abs((previous.Origin - current.Origin).Dot(perpendicular)) > tolerance)
            {
                corner = default;
                return false;
            }

            double projection = (current.GraphStart - current.Origin).Dot(current.Direction);
            corner = current.Origin + (current.Direction * projection);
            return true;
        }

        TopologyPoint delta = current.Origin - previous.Origin;
        double parameter = delta.Cross(current.Direction) / denominator;
        corner = previous.Origin + (previous.Direction * parameter);
        return true;
    }

    private static bool HasSelfIntersection(IReadOnlyList<TopologyPoint> corners)
    {
        for (int leftIndex = 0; leftIndex < corners.Count; leftIndex++)
        {
            TopologyPoint leftStart = corners[leftIndex];
            TopologyPoint leftEnd = corners[(leftIndex + 1) % corners.Count];

            for (int rightIndex = leftIndex + 1; rightIndex < corners.Count; rightIndex++)
            {
                TopologyPoint rightStart = corners[rightIndex];
                TopologyPoint rightEnd = corners[(rightIndex + 1) % corners.Count];
                bool adjacent = rightIndex == leftIndex + 1
                    || (leftIndex == 0 && rightIndex == corners.Count - 1);

                if (adjacent)
                {
                    if (HasAdjacentOverlap(leftStart, leftEnd, rightStart, rightEnd))
                    {
                        return true;
                    }

                    continue;
                }

                if (SegmentsIntersect(leftStart, leftEnd, rightStart, rightEnd, IntersectionTolerance))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool HasAdjacentOverlap(TopologyPoint leftStart, TopologyPoint leftEnd, TopologyPoint rightStart, TopologyPoint rightEnd)
    {
        TopologyPoint leftDirection = (leftEnd - leftStart).Normalize();
        TopologyPoint rightDirection = (rightEnd - rightStart).Normalize();
        return Math.Abs(leftDirection.Cross(rightDirection)) <= GeometryEpsilon
            && leftDirection.Dot(rightDirection) < 0;
    }

    private static bool SegmentsIntersect(TopologyPoint leftStart, TopologyPoint leftEnd, TopologyPoint rightStart, TopologyPoint rightEnd, double tolerance)
    {
        TopologyPoint leftVector = leftEnd - leftStart;
        TopologyPoint rightVector = rightEnd - rightStart;
        double denominator = leftVector.Cross(rightVector);

        if (Math.Abs(denominator) < GeometryEpsilon)
        {
            TopologyPoint direction = leftVector.Normalize();

            if (DistanceToLine(rightStart, leftStart, direction) > tolerance)
            {
                return false;
            }

            double rightStartProjection = (rightStart - leftStart).Dot(direction);
            double rightEndProjection = (rightEnd - leftStart).Dot(direction);
            double overlapStart = Math.Max(0, Math.Min(rightStartProjection, rightEndProjection));
            double overlapEnd = Math.Min(leftVector.Length, Math.Max(rightStartProjection, rightEndProjection));
            return overlapStart <= overlapEnd + tolerance;
        }

        TopologyPoint delta = rightStart - leftStart;
        double leftParameter = delta.Cross(rightVector) / denominator;
        double rightParameter = delta.Cross(leftVector) / denominator;
        double leftTolerance = tolerance / leftVector.Length;
        double rightTolerance = tolerance / rightVector.Length;
        return leftParameter >= -leftTolerance
            && leftParameter <= 1 + leftTolerance
            && rightParameter >= -rightTolerance
            && rightParameter <= 1 + rightTolerance;
    }

    private static bool IsFinite(TopologyPoint point) =>
        !double.IsNaN(point.X)
        && !double.IsNaN(point.Y)
        && !double.IsInfinity(point.X)
        && !double.IsInfinity(point.Y);

    private static double DistanceToLine(TopologyPoint point, TopologyPoint origin, TopologyPoint direction) =>
        Math.Abs((point - origin).Cross(direction));
}
