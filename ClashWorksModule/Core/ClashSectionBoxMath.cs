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

internal static class ClashSectionBoxMath
{
    // A type ID can represent many floors or several placements of the same link.
    public static int PickUniqueInstance(Box3D point, IReadOnlyList<Box3D> boxes, double tolerance)
    {
        int best = -1;
        double nearest = double.PositiveInfinity;
        for (int i = 0; i < boxes.Count; i++)
        {
            double distance = Math.Sqrt(point.SquaredDistanceTo(boxes[i]));
            if (distance > tolerance)
            {
                continue;
            }

            if (Math.Abs(distance - nearest) < 1e-6)
            {
                best = -1;
            }
            else if (distance < nearest)
            {
                nearest = distance;
                best = i;
            }
        }
        return best;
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
