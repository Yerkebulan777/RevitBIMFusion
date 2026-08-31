using Autodesk.Revit.DB;

namespace GeometryUtils;

/// <summary>Закрытие разрывов ломаной петли: угол — всегда дотяг, иначе вставка ребра или середина коллинеарных.</summary>
public readonly record struct LoopGapCloseResult(
    IReadOnlyList<PlanarSegment> Segments,
    int Inserted,
    int Corners,
    int Collinear);

/// <summary>Разрывы между концом сегмента i и началом i+1 (включая стык последней с первой).</summary>
public static class LoopGapCloser
{
    /// <summary>Закрывает разрывы петли и возвращает новую ломаную со счётчиками правок.</summary>
    public static LoopGapCloseResult Close(
        IReadOnlyList<PlanarSegment> segments,
        double gapLimit,
        double connectedEpsilon,
        double parallelTolerance,
        double collinearPerp,
        double intersectionEpsilon)
    {
        if (segments.Count == 0)
        {
            return new LoopGapCloseResult(Array.Empty<PlanarSegment>(), 0, 0, 0);
        }

        int count = segments.Count;
        var starts = new XYZ[count];
        var ends = new XYZ[count];

        for (int idx = 0; idx < count; idx++)
        {
            starts[idx] = segments[idx].Start;
            ends[idx] = segments[idx].End;
        }

        var insertsAfter = new PlanarSegment?[count];
        int inserted = 0;
        int corners = 0;
        int collinear = 0;

        for (int idx = 0; idx < count; idx++)
        {
            if (count == 1)
            {
                break;
            }

            int next = (idx + 1) % count;
            double gap = ends[idx].DistanceTo(starts[next]);

            if (gap <= connectedEpsilon)
            {
                continue;
            }

            if (gap <= gapLimit
                && TryCollinearMid(
                    starts[idx],
                    ends[idx],
                    starts[next],
                    ends[next],
                    parallelTolerance,
                    collinearPerp,
                    out XYZ mid))
            {
                ends[idx] = mid;
                starts[next] = mid;
                collinear++;
                continue;
            }

            if (TryCornerHit(
                    starts[idx],
                    ends[idx],
                    starts[next],
                    ends[next],
                    intersectionEpsilon,
                    out XYZ hit))
            {
                ends[idx] = hit;
                starts[next] = hit;
                corners++;
                continue;
            }

            if (gap > gapLimit)
            {
                insertsAfter[idx] = new PlanarSegment(ends[idx], starts[next]);
                inserted++;
            }
        }

        var result = new List<PlanarSegment>(count + inserted);

        for (int idx = 0; idx < count; idx++)
        {
            if (starts[idx].DistanceTo(ends[idx]) > connectedEpsilon)
            {
                result.Add(new PlanarSegment(starts[idx], ends[idx]));
            }

            PlanarSegment? extra = insertsAfter[idx];
            if (extra is not null && extra.Value.Start.DistanceTo(extra.Value.End) > connectedEpsilon)
            {
                result.Add(extra.Value);
            }
        }

        return new LoopGapCloseResult(result, inserted, corners, collinear);
    }

    private static bool TryCollinearMid(
        XYZ startA,
        XYZ endA,
        XYZ startB,
        XYZ endB,
        double parallelTolerance,
        double collinearPerp,
        out XYZ mid)
    {
        mid = XYZ.Zero;
        if (!TryUnit(startA, endA, out XYZ directionA) || !TryUnit(startB, endB, out XYZ directionB))
        {
            return false;
        }

        if (!SegmentMergePredicate.AreParallel(directionA, directionB, parallelTolerance))
        {
            return false;
        }

        if (PlanarMath.DistanceToLine(startB, startA, directionA) > collinearPerp)
        {
            return false;
        }

        mid = (endA + startB) / 2.0;
        return true;
    }

    private static bool TryCornerHit(
        XYZ startA,
        XYZ endA,
        XYZ startB,
        XYZ endB,
        double intersectionEpsilon,
        out XYZ hit)
    {
        hit = XYZ.Zero;
        if (!TryUnit(startA, endA, out XYZ directionA) || !TryUnit(startB, endB, out XYZ directionB))
        {
            return false;
        }

        XYZ? intersection = PlanarMath.LineIntersection(
            startA, directionA, startB, directionB, intersectionEpsilon);

        if (intersection is null)
        {
            return false;
        }

        hit = intersection;
        double gapA = GapToSpan(startA, endA, directionA, hit);
        double gapB = GapToSpan(startB, endB, directionB, hit);

        return gapA > intersectionEpsilon && gapB > intersectionEpsilon;
    }

    private static double GapToSpan(
        XYZ start, XYZ end, XYZ direction, XYZ hit)
    {
        double alongStart = start.DotProduct(direction);
        double alongEnd = end.DotProduct(direction);
        double alongHit = hit.DotProduct(direction);
        double alongMin = Math.Min(alongStart, alongEnd);
        double alongMax = Math.Max(alongStart, alongEnd);

        return alongHit < alongMin ? alongMin - alongHit : alongHit > alongMax ? alongHit - alongMax : 0;
    }

    private static bool TryUnit(XYZ start, XYZ end, out XYZ direction)
    {
        XYZ delta = end - start;
        if (delta.IsZeroLength())
        {
            direction = XYZ.Zero;
            return false;
        }

        direction = delta.Normalize();
        return true;
    }
}
