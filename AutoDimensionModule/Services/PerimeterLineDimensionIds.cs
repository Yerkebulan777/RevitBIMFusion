using GeometryUtils;

namespace AutoDimensionModule.Services;

// Уникальные Id периметральной линии: старый сбор BoundId ∪ оси вдоль (Collect) остаётся;
// угловой Outline 100 мм на торцах (CollectCorners) дополняет перпендикулярные стены и колонны,
// не заменяет вдоль-набор. Чистая геометрия без Revit API — линкуется в net8-тесты.
internal static class PerimeterLineDimensionIds
{
    private const double ParallelEpsilon = 1e-9;

    internal readonly record struct SourceAxis(TopologyPoint Start, TopologyPoint Direction, double Length, long Id);

    internal static IReadOnlyList<long> Collect(
        RoomLineCornerJoin.AxisSpan line,
        IReadOnlyList<long> boundIds,
        IReadOnlyList<SourceAxis> sources,
        double maxPerpendicularGap)
    {
        var ids = new SortedSet<long>();
        foreach (long boundId in boundIds)
        {
            if (boundId == 0)
            {
                continue;
            }

            _ = ids.Add(boundId);
        }

        TopologyPoint origin = RoomLineCornerJoin.PointAt(line, line.AlongMin);
        double length = line.AlongMax - line.AlongMin;

        foreach (SourceAxis source in sources)
        {
            if (LiesAlong(line.Direction, origin, length, source, maxPerpendicularGap))
            {
                _ = ids.Add(source.Id);
            }
        }

        return [.. ids];
    }

    // Inclusive [0, length]: кусок на конце фасада тоже Id. Параллельность — |sin| угла осей,
    // тот же AlmostEqualTolerance, что у VectorHelper.IsParallel. Δperp — max |d| обоих концов до прямой линии.
    private static bool LiesAlong(
        TopologyPoint lineDirection,
        TopologyPoint origin,
        double length,
        SourceAxis source,
        double maxPerpendicularGap)
    {
        if (source.Length <= ParallelEpsilon)
        {
            return false;
        }

        if (!SegmentMergePredicate.AreParallel(lineDirection, source.Direction))
        {
            return false;
        }

        TopologyPoint sourceEnd = source.Start + (source.Direction * source.Length);
        TopologyPoint deltaStart = source.Start - origin;
        TopologyPoint deltaEnd = sourceEnd - origin;

        if (Math.Max(Math.Abs(deltaStart.Cross(lineDirection)), Math.Abs(deltaEnd.Cross(lineDirection)))
            > maxPerpendicularGap + ParallelEpsilon)
        {
            return false;
        }

        double alongStart = deltaStart.Dot(lineDirection);
        double alongEnd = deltaEnd.Dot(lineDirection);
        double alongMin = Math.Min(alongStart, alongEnd);
        double alongMax = Math.Max(alongStart, alongEnd);

        return alongMax >= -ParallelEpsilon && alongMin <= length + ParallelEpsilon;
    }

    // Квадрат PerimeterCornerOutlineMm на каждом торце, наружу от линии. Стена — только
    // строго перпендикулярная; колонна — любое пересечение bbox.
    internal static IReadOnlyList<long> CollectCorners(
        RoomLineCornerJoin.AxisSpan line,
        IReadOnlyList<DimensionIdSearchHost> hosts,
        double extension)
    {
        if (extension <= ParallelEpsilon || hosts.Count == 0)
        {
            return [];
        }

        var ids = new SortedSet<long>();
        TopologyPoint start = RoomLineCornerJoin.PointAt(line, line.AlongMin);
        TopologyPoint end = RoomLineCornerJoin.PointAt(line, line.AlongMax);
        foreach ((TopologyPoint origin, TopologyPoint outward) in (ReadOnlySpan<(TopologyPoint, TopologyPoint)>)
            [(start, line.Direction.Negate()), (end, line.Direction)])
        {
            if (outward.IsZeroLength())
            {
                continue;
            }

            TopologyPoint far = origin + (outward.Normalize() * extension);
            DimensionTextSearchArea area = DimensionTextSearchArea.FromLine(
                origin, far, alongMargin: 0, perpendicularMargin: extension * 0.5);
            foreach (DimensionIdSearchHost host in hosts)
            {
                if (host.Hits(area, line.Direction))
                {
                    _ = ids.Add(host.Id);
                }
            }
        }

        return [.. ids];
    }
}
