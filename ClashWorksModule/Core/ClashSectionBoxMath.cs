namespace ClashWorksModule.Core;

internal readonly record struct Box3D(double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ)
{
    public static Box3D FromPoints(ReadOnlySpan<(double X, double Y, double Z)> points)
    {
        if (points.IsEmpty)
        {
            throw new ArgumentException("At least one point is required to build a bounding box.", nameof(points));
        }

        Box3D? bounds = null;
        foreach ((double X, double Y, double Z) point in points)
        {
            bounds = IncludePoint(bounds, point);
        }

        return bounds!.Value;
    }

    public Box3D Union(Box3D other) => new(
        Math.Min(MinX, other.MinX),
        Math.Min(MinY, other.MinY),
        Math.Min(MinZ, other.MinZ),
        Math.Max(MaxX, other.MaxX),
        Math.Max(MaxY, other.MaxY),
        Math.Max(MaxZ, other.MaxZ));

    public Box3D Expand(double margin) => new(
        MinX - margin,
        MinY - margin,
        MinZ - margin,
        MaxX + margin,
        MaxY + margin,
        MaxZ + margin);

    public double SquaredDistanceTo(Box3D other)
    {
        double dx = AxisGap(MinX, MaxX, other.MinX, other.MaxX);
        double dy = AxisGap(MinY, MaxY, other.MinY, other.MaxY);
        double dz = AxisGap(MinZ, MaxZ, other.MinZ, other.MaxZ);
        return (dx * dx) + (dy * dy) + (dz * dz);
    }

    public bool Intersects(Box3D other, double tolerance = 0.0) =>
        Math.Min(MaxX, other.MaxX) >= Math.Max(MinX, other.MinX) - tolerance
        && Math.Min(MaxY, other.MaxY) >= Math.Max(MinY, other.MinY) - tolerance
        && Math.Min(MaxZ, other.MaxZ) >= Math.Max(MinZ, other.MinZ) - tolerance;

    public Box3D? TryIntersect(Box3D other, double tolerance = 0.0)
    {
        if (TryIntersectAxis((MinX, MaxX), (other.MinX, other.MaxX), tolerance) is not { } xRange
            || TryIntersectAxis((MinY, MaxY), (other.MinY, other.MaxY), tolerance) is not { } yRange
            || TryIntersectAxis((MinZ, MaxZ), (other.MinZ, other.MaxZ), tolerance) is not { } zRange)
        {
            return null;
        }

        return new Box3D(xRange.Min, yRange.Min, zRange.Min, xRange.Max, yRange.Max, zRange.Max);
    }

    public Box3D ClosestBridge(Box3D other)
    {
        (double minX, double maxX) = BridgeAxis(MinX, MaxX, other.MinX, other.MaxX);
        (double minY, double maxY) = BridgeAxis(MinY, MaxY, other.MinY, other.MaxY);
        (double minZ, double maxZ) = BridgeAxis(MinZ, MaxZ, other.MinZ, other.MaxZ);
        return new Box3D(minX, minY, minZ, maxX, maxY, maxZ);
    }

    private static Box3D IncludePoint(Box3D? current, (double X, double Y, double Z) point)
    {
        if (current is not { } box)
        {
            return new Box3D(point.X, point.Y, point.Z, point.X, point.Y, point.Z);
        }

        return new Box3D(
            Math.Min(box.MinX, point.X),
            Math.Min(box.MinY, point.Y),
            Math.Min(box.MinZ, point.Z),
            Math.Max(box.MaxX, point.X),
            Math.Max(box.MaxY, point.Y),
            Math.Max(box.MaxZ, point.Z));
    }

    private static double AxisGap(double aMin, double aMax, double bMin, double bMax)
    {
        if (aMax < bMin)
        {
            return bMin - aMax;
        }
        if (bMax < aMin)
        {
            return aMin - bMax;
        }

        return 0.0;
    }

    private static (double Min, double Max)? TryIntersectAxis((double Min, double Max) first, (double Min, double Max) second, double tolerance)
    {
        double min = Math.Max(first.Min, second.Min);
        double max = Math.Min(first.Max, second.Max);
        if (max < min - tolerance)
        {
            return null;
        }

        if (max < min)
        {
            double mid = (min + max) * 0.5;
            return (mid, mid);
        }

        return (min, max);
    }

    private static (double Min, double Max) BridgeAxis(double aMin, double aMax, double bMin, double bMax)
    {
        if (aMax >= bMin && bMax >= aMin)
        {
            return (Math.Max(aMin, bMin), Math.Min(aMax, bMax));
        }

        return (Math.Min(aMax, bMax), Math.Max(aMin, bMin));
    }
}

// Compare distances measured in each link's own axes. Rotating its box into
// host axes would enlarge the box and could make an unrelated instance win.
internal sealed class NearestClashInstance<T>(double tolerance) where T : class
{
    private const double TieToleranceFeet = 1e-6;
    private double _nearest = double.PositiveInfinity;
    private double _second = double.PositiveInfinity;
    private T? _candidate;

    public T? Match => _second - _nearest >= TieToleranceFeet ? _candidate : null;

    // The stand-in for a reported element: one clashing at the point, an alike one first. With nothing clashing, as once
    // the opening is cut, one that stands clear, a task only when no service does. Two as near as each other leave none.
    public sealed record Checks(Func<T, bool> Clashes, Func<T, bool> StandsClear, Func<T, bool> StandsClearAsTask);

    public static T? Substitute(IReadOnlyList<(T Candidate, bool Alike, double Distance)> near, Checks checks, bool unusedType)
    {
        var (clashes, standsClear, standsClearAsTask) = checks;
        var alike = near.Where(item => item.Alike).ToArray();
        T? preferred = Nearest(alike, clashes);
        // A tie among preferred crossings must not fall through to an unrelated type.
        if (preferred is not null || alike.Any(item => clashes(item.Candidate)))
        {
            return preferred;
        }
        T? clashing = Nearest(near.Where(item => !item.Alike), clashes);
        if (clashing is not null || near.Any(item => clashes(item.Candidate)))
        {
            return clashing;
        }

        // Without a crossing, proximity alone does not identify the reported service.
        var clear = unusedType ? near : alike;
        return Nearest(clear, clear.Any(item => standsClear(item.Candidate)) ? standsClear : standsClearAsTask);

        static T? Nearest(IEnumerable<(T Candidate, bool Alike, double Distance)> items, Func<T, bool> passes) =>
            NearestPassing(items.Select(item => (item.Candidate, item.Distance)), passes);
    }

    // For a test too costly to run on everything: the nearest candidate that passes it, none when another passes as near.
    public static T? NearestPassing(IEnumerable<(T Candidate, double Distance)> candidates, Func<T, bool> passes)
    {
        T? nearest = null;
        double nearestDistance = 0;
        foreach ((T candidate, double distance) in candidates.OrderBy(item => item.Distance))
        {
            if (nearest is not null && distance - nearestDistance >= TieToleranceFeet)
            {
                break;
            }
            if (!passes(candidate))
            {
                continue;
            }
            if (nearest is not null)
            {
                return null;
            }
            (nearest, nearestDistance) = (candidate, distance);
        }
        return nearest;
    }

    /// <returns>Distance from the point to the bounds, also for candidates beyond the tolerance.</returns>
    public double Consider(T candidate, Box3D point, Box3D bounds)
    {
        double squaredDistance = point.SquaredDistanceTo(bounds);
        double distance = Math.Sqrt(squaredDistance);
        if (squaredDistance > tolerance * tolerance)
        {
            return distance;
        }
        if (distance < _nearest)
        {
            _second = _nearest;
            _nearest = distance;
            _candidate = candidate;
        }
        else if (distance < _second)
        {
            _second = distance;
        }
        return distance;
    }
}

internal enum PointIntersection { Clear, AtPoint, Elsewhere, Unknown }

internal static class ClashSectionBoxMath
{
    // Test disjoint pieces separately. A combined box can span an empty gap.
    public static PointIntersection LocateIntersection(Box3D point, IEnumerable<Box3D?> pieces, double reach)
    {
        PointIntersection status = PointIntersection.Clear;
        foreach (Box3D? box in pieces)
        {
            if (box is not { } bounds)
            {
                status = PointIntersection.Unknown;
            }
            else if (point.SquaredDistanceTo(bounds) <= reach * reach)
            {
                return PointIntersection.AtPoint;
            }
            else if (status == PointIntersection.Clear)
            {
                status = PointIntersection.Elsewhere;
            }
        }
        return status;
    }


    // shortcut: axis-aligned extents, so an element turned off the axes does not match; compare solids if that happens.
    public static bool SameSize(Box3D first, Box3D second, double tolerance)
    {
        static double[] Extents(Box3D box)
        {
            double[] extents = [box.MaxX - box.MinX, box.MaxY - box.MinY, box.MaxZ - box.MinZ];
            Array.Sort(extents);
            return extents;
        }

        return Extents(first).Zip(Extents(second), (a, b) => Math.Abs(a - b)).All(gap => gap <= tolerance);
    }

    public static Box3D ComputeFocusBox(Box3D primaryBox, Box3D? secondaryBox, Box3D? solidIntersectionBox, double margin, double maxClearanceGap)
    {
        if (solidIntersectionBox is { } exact)
        {
            return exact.Expand(margin);
        }

        if (secondaryBox is { } second)
        {
            if (primaryBox.TryIntersect(second) is { } overlap)
            {
                return overlap.Expand(margin);
            }

            if (primaryBox.SquaredDistanceTo(second) <= maxClearanceGap * maxClearanceGap)
            {
                return primaryBox.ClosestBridge(second).Expand(margin);
            }
        }

        return primaryBox.Expand(margin);
    }

    /// <summary>
    /// Picks between shared-transformed and raw internal clash-point candidates: nearest to any box in
    /// <paramref name="anchorBoxes"/> when non-empty, otherwise the first with nearby model geometry
    /// (shared wins ties and is the default).
    /// </summary>
    public static Box3D PickPointCandidate(
        Box3D sharedPoint,
        Box3D internalPoint,
        IReadOnlyList<Box3D> anchorBoxes,
        Func<Box3D, bool>? hasNearbyModel = null)
    {
        if (sharedPoint == internalPoint)
        {
            return sharedPoint;
        }

        if (anchorBoxes.Count > 0)
        {
            double sharedDistance = MinSquaredDistance(sharedPoint, anchorBoxes);
            double internalDistance = MinSquaredDistance(internalPoint, anchorBoxes);
            return sharedDistance <= internalDistance ? sharedPoint : internalPoint;
        }

        if (hasNearbyModel is not null && !hasNearbyModel(sharedPoint) && hasNearbyModel(internalPoint))
        {
            return internalPoint;
        }

        return sharedPoint;
    }

    private static double MinSquaredDistance(Box3D point, IReadOnlyList<Box3D> boxes)
    {
        double best = double.PositiveInfinity;
        for (int i = 0; i < boxes.Count; i++)
        {
            double distance = point.SquaredDistanceTo(boxes[i]);
            if (distance < best)
            {
                best = distance;
            }
        }
        return best;
    }

    public static int PickClosestBoxIndex(Box3D targetBox, IReadOnlyList<Box3D> candidates)
    {
        int bestIndex = -1;
        double bestDistanceSq = double.PositiveInfinity;

        for (int i = 0; i < candidates.Count; i++)
        {
            double distanceSq = targetBox.SquaredDistanceTo(candidates[i]);
            if (distanceSq < bestDistanceSq)
            {
                bestDistanceSq = distanceSq;
                bestIndex = i;
                if (distanceSq == 0.0)
                {
                    break;
                }
            }
        }

        return bestIndex;
    }
}
