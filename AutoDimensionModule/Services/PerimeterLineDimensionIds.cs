using GeometryUtils;

namespace AutoDimensionModule.Services;

// Уникальные Id периметральной линии: BoundId ребра ∪ исходные оси стен и колонн,
// лежащие вдоль линии (параллель VectorHelper / AlmostEqualTolerance, Δperp ≤ ContourCollinearPerpMm,
// overlap along включая концы). Чистая геометрия без Revit API — линкуется в net8-тесты.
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
}
