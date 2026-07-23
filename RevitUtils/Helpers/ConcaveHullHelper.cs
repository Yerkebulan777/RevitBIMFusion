using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

/// <summary>Вогнутый контур (concave hull) в плоскости XY по алгоритму k-nearest neighbours
/// (Moreira &amp; Santos) с пространственной сеткой для ускорения поиска соседей.</summary>
public static class ConcaveHullHelper
{
    private const double Epsilon = 1e-9;

    /// <summary>Выпуклая оболочка (Andrew's monotone chain) в XY. Z берётся у первой точки.
    /// Возвращает контур против часовой стрелки, без повтора последней точки.
    /// Свойство: любая внутренняя точка строго внутри, наружная — на границе.
    /// Применяется как фильтр периметра: внутренние стены отбрасываются автоматически.</summary>
    public static List<XYZ> BuildConvex2D(IReadOnlyList<XYZ> points)
    {
        if (points is null || points.Count < 3)
        {
            return points is null ? [] : [.. points];
        }

        // Сортировка по (X, Y); дубликаты убираем на ходу через cross-check.
        var sorted = new List<XYZ>(points.Count);
        sorted.AddRange(points);
        sorted.Sort((a, b) =>
        {
            int c = a.X.CompareTo(b.X);
            return c != 0 ? c : a.Y.CompareTo(b.Y);
        });

        var lower = new List<XYZ>();
        foreach (XYZ p in sorted)
        {
            while (lower.Count >= 2 && Cross2D(lower[^2], lower[^1], p) <= 0)
            {
                lower.RemoveAt(lower.Count - 1);
            }

            lower.Add(p);
        }

        var upper = new List<XYZ>();
        for (int i = sorted.Count - 1; i >= 0; i--)
        {
            XYZ p = sorted[i];
            while (upper.Count >= 2 && Cross2D(upper[^2], upper[^1], p) <= 0)
            {
                upper.RemoveAt(upper.Count - 1);
            }

            upper.Add(p);
        }

        var hull = new List<XYZ>(lower.Count + upper.Count);
        hull.AddRange(lower.GetRange(0, lower.Count - 1));
        hull.AddRange(upper.GetRange(0, upper.Count - 1));
        return hull;
    }

    /// <summary>Строит замкнутый concave hull по набору точек в XY. Z сохраняется у первой точки кластера.</summary>
    /// <param name="points">Исходные точки (минимум 3 после слияния).</param>
    /// <param name="mergeToleranceFt">Допуск слияния близких точек (футы).</param>
    /// <param name="k">Число ближайших соседей; null — адаптивно max(3, ⌊√n⌋).</param>
    public static List<XYZ> Build2D(IReadOnlyList<XYZ> points, double mergeToleranceFt, int? k = null)
    {
        if (points is null || points.Count == 0)
        {
            return [];
        }

        List<XYZ> merged = MergeNearbyPoints(points, mergeToleranceFt);
        if (merged.Count < 3)
        {
            return merged;
        }

        int neighborCount = k ?? Math.Max(3, (int)Math.Sqrt(merged.Count));
        neighborCount = Math.Min(neighborCount, merged.Count - 1);

        var index = new SpatialPointIndex(merged, mergeToleranceFt);
        XYZ start = FindStartPoint(merged);
        int startIdx = merged.IndexOf(start);

        List<int> hullIndices = [startIdx];
        int currentIdx = startIdx;
        int previousIdx = startIdx;
        XYZ virtualPrevious = new(start.X - 1.0, start.Y, start.Z);

        var visitedSteps = new HashSet<(int From, int To)>();
        int guard = merged.Count * neighborCount * 4;

        while (guard-- > 0)
        {
            XYZ current = merged[currentIdx];
            XYZ previous = currentIdx == startIdx && hullIndices.Count == 1
                ? virtualPrevious
                : merged[previousIdx];

            List<int> neighbors = index.FindKNearest(currentIdx, neighborCount);
            neighbors.Sort((a, b) => ComparePolarAngle(previous, current, merged[a], merged[b]));

            bool advanced = false;
            foreach (int nextIdx in neighbors)
            {
                if (nextIdx == currentIdx)
                {
                    continue;
                }

                if (nextIdx == startIdx)
                {
                    if (hullIndices.Count >= 3)
                    {
                        return ToHullPoints(merged, hullIndices);
                    }

                    continue;
                }

                if (!visitedSteps.Add((currentIdx, nextIdx)))
                {
                    continue;
                }

                XYZ next = merged[nextIdx];
                if (SegmentIntersectsHull(current, next, merged, hullIndices))
                {
                    continue;
                }

                if (!AllPointsOnLeft(current, next, merged))
                {
                    continue;
                }

                hullIndices.Add(nextIdx);
                previousIdx = currentIdx;
                currentIdx = nextIdx;
                advanced = true;
                break;
            }

            if (advanced)
            {
                continue;
            }

            // WHY: при тупике увеличиваем k — контур становится ближе к convex hull, но остаётся валидным.
            if (neighborCount < merged.Count - 1)
            {
                neighborCount++;
                continue;
            }

            break;
        }

        return hullIndices.Count >= 3 ? ToHullPoints(merged, hullIndices) : merged;
    }

    /// <summary>Оба конца отрезка не дальше tolerance от замкнутого контура hull (расстояние до ребра).</summary>
    public static bool SegmentNearBoundary2D(XYZ segStart, XYZ segEnd, IReadOnlyList<XYZ> hull, double toleranceFt) => hull.Count >= 2 && DistanceToBoundary2D(segStart, hull) <= toleranceFt && DistanceToBoundary2D(segEnd, hull) <= toleranceFt;

    /// <summary>Минимальное расстояние от точки до замкнутого контура hull в XY.</summary>
    public static double DistanceToBoundary2D(XYZ point, IReadOnlyList<XYZ> hull)
    {
        if (hull.Count < 2)
        {
            return double.MaxValue;
        }

        double min = double.MaxValue;
        for (int i = 0; i < hull.Count; i++)
        {
            XYZ edgeStart = hull[i];
            XYZ edgeEnd = hull[(i + 1) % hull.Count];
            min = Math.Min(min, DistancePointToSegment2D(point, edgeStart, edgeEnd));
        }

        return min;
    }

    /// <summary>Лежит ли отрезок на границе concave hull (параллелен ребру и имеет значимое перекрытие).</summary>
    public static bool SegmentOnBoundary2D(XYZ segStart, XYZ segEnd, IReadOnlyList<XYZ> hull, double toleranceFt)
    {
        if (hull.Count < 2)
        {
            return false;
        }

        var segDir = new XYZ(segEnd.X - segStart.X, segEnd.Y - segStart.Y, 0);
        double segLength = segDir.GetLength();
        if (segLength < Epsilon)
        {
            return false;
        }

        segDir /= segLength;
        // WHY: абсолютный порог overlap (toleranceFt = 300 мм), без доли от длины сегмента.
        // Доля 15%×length роняла короткие угловые стены: у них абсолютный overlap мал,
        // хотя ось может быть целиком на ребре hull. Параллельность + DistanceToLine ≤ tol
        // уже отсекают не-периметр; дополнительно требуем значимого перекрытия по длине.
        double minOverlap = toleranceFt;

        for (int i = 0; i < hull.Count; i++)
        {
            XYZ edgeStart = hull[i];
            XYZ edgeEnd = hull[(i + 1) % hull.Count];
            var edgeDir = new XYZ(edgeEnd.X - edgeStart.X, edgeEnd.Y - edgeStart.Y, 0);
            double edgeLength = edgeDir.GetLength();
            if (edgeLength < Epsilon)
            {
                continue;
            }

            edgeDir /= edgeLength;
            if (!VectorHelper.IsParallel(segDir, edgeDir))
            {
                continue;
            }

            if (VectorHelper.DistanceToLine(segStart, edgeStart, edgeDir) > toleranceFt ||
                VectorHelper.DistanceToLine(segEnd, edgeStart, edgeDir) > toleranceFt)
            {
                continue;
            }

            double overlap = SegmentOverlap1D(segStart, segEnd, edgeStart, edgeEnd, edgeDir);
            if (overlap >= minOverlap)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Строго внутри замкнутого полигона hull (на границе — false).</summary>
    public static bool ContainsPointStrictlyInside2D(XYZ point, IReadOnlyList<XYZ> hull)
    {
        if (hull.Count < 3)
        {
            return false;
        }

        bool inside = false;
        for (int i = 0, j = hull.Count - 1; i < hull.Count; j = i++)
        {
            XYZ pi = hull[i];
            XYZ pj = hull[j];
            bool intersects = ((pi.Y > point.Y) != (pj.Y > point.Y)) &&
                (point.X < ((pj.X - pi.X) * (point.Y - pi.Y) / (pj.Y - pi.Y + Epsilon)) + pi.X);
            if (intersects)
            {
                inside = !inside;
            }
        }

        if (!inside)
        {
            return false;
        }

        // WHY: точки на ребре не считаем «внутри» — иначе отсекаются стены в углах.
        double boundaryTolerance = 1e-6;
        for (int i = 0; i < hull.Count; i++)
        {
            XYZ edgeStart = hull[i];
            XYZ edgeEnd = hull[(i + 1) % hull.Count];
            var edgeDir = new XYZ(edgeEnd.X - edgeStart.X, edgeEnd.Y - edgeStart.Y, 0);
            double edgeLength = edgeDir.GetLength();
            if (edgeLength < Epsilon)
            {
                continue;
            }

            edgeDir /= edgeLength;
            if (VectorHelper.DistanceToLine(point, edgeStart, edgeDir) > boundaryTolerance)
            {
                continue;
            }

            double projection = (point - edgeStart).DotProduct(edgeDir);
            if (projection >= -boundaryTolerance && projection <= edgeLength + boundaryTolerance)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Нормаль wall.Orientation указывает наружу полигона — пробная точка mid + orient·dist не внутри hull.</summary>
    public static bool IsOutwardFacing2D(XYZ mid, XYZ orient, IReadOnlyList<XYZ> hull, double probeDistanceFt)
    {
        if (hull.Count < 3 || orient.IsZeroLength() || probeDistanceFt <= 0)
        {
            return false;
        }

        var probe = new XYZ(
            mid.X + (orient.X * probeDistanceFt),
            mid.Y + (orient.Y * probeDistanceFt),
            mid.Z);

        return !ContainsPointStrictlyInside2D(probe, hull);
    }

    private static List<XYZ> ToHullPoints(IReadOnlyList<XYZ> points, List<int> hullIndices)
    {
        var hull = new List<XYZ>(hullIndices.Count);
        foreach (int idx in hullIndices)
        {
            hull.Add(points[idx]);
        }

        return hull;
    }

    private static XYZ FindStartPoint(IReadOnlyList<XYZ> points)
    {
        XYZ best = points[0];
        for (int i = 1; i < points.Count; i++)
        {
            XYZ candidate = points[i];
            if (candidate.X < best.X - Epsilon ||
                (Math.Abs(candidate.X - best.X) <= Epsilon && candidate.Y < best.Y - Epsilon))
            {
                best = candidate;
            }
        }

        return best;
    }

    private static List<XYZ> MergeNearbyPoints(IReadOnlyList<XYZ> points, double toleranceFt)
    {
        if (points.Count == 0)
        {
            return [];
        }

        double cellSize = Math.Max(toleranceFt, 1e-6);
        double invCell = 1.0 / cellSize;
        var grid = new Dictionary<(long X, long Y), List<XYZ>>();

        foreach (XYZ point in points)
        {
            (long X, long Y) key = ((long)Math.Floor(point.X * invCell), (long)Math.Floor(point.Y * invCell));
            if (!grid.TryGetValue(key, out List<XYZ>? bucket))
            {
                grid[key] = bucket = [];
            }

            bool merged = false;
            foreach (XYZ existing in bucket)
            {
                if (Distance2D(existing, point) <= toleranceFt)
                {
                    merged = true;
                    break;
                }
            }

            if (!merged)
            {
                bucket.Add(point);
            }
        }

        var result = new List<XYZ>();
        foreach (List<XYZ> bucket in grid.Values)
        {
            result.AddRange(bucket);
        }

        return result;
    }

    private static bool AllPointsOnLeft(XYZ from, XYZ to, IReadOnlyList<XYZ> points)
    {
        foreach (XYZ point in points)
        {
            if (Cross2D(from, to, point) < -Epsilon)
            {
                return false;
            }
        }

        return true;
    }

    private static bool SegmentIntersectsHull(XYZ from, XYZ to, IReadOnlyList<XYZ> points, List<int> hullIndices)
    {
        if (hullIndices.Count < 2)
        {
            return false;
        }

        for (int i = 0; i < hullIndices.Count - 1; i++)
        {
            XYZ a = points[hullIndices[i]];
            XYZ b = points[hullIndices[i + 1]];

            if (SharesEndpoint(from, to, a, b))
            {
                continue;
            }

            if (VectorHelper.SegmentsIntersect2D(from, to, a, b))
            {
                return true;
            }
        }

        return false;
    }

    private static bool SharesEndpoint(XYZ a1, XYZ a2, XYZ b1, XYZ b2) => PointsEqual2D(a1, b1) || PointsEqual2D(a1, b2) || PointsEqual2D(a2, b1) || PointsEqual2D(a2, b2);

    private static bool PointsEqual2D(XYZ first, XYZ second) =>
        Math.Abs(first.X - second.X) <= Epsilon && Math.Abs(first.Y - second.Y) <= Epsilon;

    private static int ComparePolarAngle(XYZ previous, XYZ origin, XYZ a, XYZ b)
    {
        double angleA = PolarAngle(previous, origin, a);
        double angleB = PolarAngle(previous, origin, b);
        return angleA.CompareTo(angleB);
    }

    private static double PolarAngle(XYZ previous, XYZ origin, XYZ point)
    {
        double anglePrevious = Math.Atan2(previous.Y - origin.Y, previous.X - origin.X);
        double anglePoint = Math.Atan2(point.Y - origin.Y, point.X - origin.X);
        double diff = anglePoint - anglePrevious;
        while (diff <= 0)
        {
            diff += Math.PI * 2.0;
        }

        return diff;
    }

    private static double Cross2D(XYZ origin, XYZ end, XYZ point) =>
        ((end.X - origin.X) * (point.Y - origin.Y)) - ((end.Y - origin.Y) * (point.X - origin.X));

    private static double DistancePointToSegment2D(XYZ point, XYZ segStart, XYZ segEnd)
    {
        double abX = segEnd.X - segStart.X;
        double abY = segEnd.Y - segStart.Y;
        double lenSq = (abX * abX) + (abY * abY);
        if (lenSq < Epsilon)
        {
            return Distance2D(point, segStart);
        }

        double t = (((point.X - segStart.X) * abX) + ((point.Y - segStart.Y) * abY)) / lenSq;
        t = Math.Max(0.0, Math.Min(1.0, t));
        var projection = new XYZ(segStart.X + (abX * t), segStart.Y + (abY * t), point.Z);
        return Distance2D(point, projection);
    }

    private static double Distance2D(XYZ first, XYZ second)
    {
        double dx = first.X - second.X;
        double dy = first.Y - second.Y;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }

    private static double SegmentOverlap1D(XYZ segStart, XYZ segEnd, XYZ edgeStart, XYZ edgeEnd, XYZ axis)
    {
        double seg0 = segStart.DotProduct(axis);
        double seg1 = segEnd.DotProduct(axis);
        double edge0 = edgeStart.DotProduct(axis);
        double edge1 = edgeEnd.DotProduct(axis);

        double segMin = Math.Min(seg0, seg1);
        double segMax = Math.Max(seg0, seg1);
        double edgeMin = Math.Min(edge0, edge1);
        double edgeMax = Math.Max(edge0, edge1);

        return Math.Min(segMax, edgeMax) - Math.Max(segMin, edgeMin);
    }

    /// <summary>Пространственный индекс для k-NN в 2D; ячейки расширяются кольцами до набора k кандидатов.</summary>
    private sealed class SpatialPointIndex
    {
        private readonly IReadOnlyList<XYZ> _points;
        private readonly Dictionary<(long X, long Y), List<int>> _cells = [];
        private readonly double _invCellSize;

        public SpatialPointIndex(IReadOnlyList<XYZ> points, double cellSize)
        {
            _points = points;
            _invCellSize = 1.0 / Math.Max(cellSize, 1e-6);

            for (int i = 0; i < points.Count; i++)
            {
                (long X, long Y) key = Snap(points[i]);
                if (!_cells.TryGetValue(key, out List<int>? bucket))
                {
                    _cells[key] = bucket = [];
                }

                bucket.Add(i);
            }
        }

        public List<int> FindKNearest(int originIndex, int k)
        {
            XYZ origin = _points[originIndex];
            (long cx, long cy) = Snap(origin);
            var best = new List<(int Index, double DistSq)>(k + 1);
            int radius = 0;
            int maxRadius = 64;

            while (best.Count < k + 1 && radius <= maxRadius)
            {
                CollectRing(cx, cy, radius, originIndex, origin, best);
                radius++;
            }

            if (best.Count <= 1)
            {
                for (int i = 0; i < _points.Count; i++)
                {
                    if (i == originIndex)
                    {
                        continue;
                    }

                    double distSq = Distance2DSquared(origin, _points[i]);
                    InsertCandidate(best, i, distSq, k + 1);
                }
            }

            _ = best.RemoveAll(c => c.Index == originIndex);
            best.Sort((a, b) => a.DistSq.CompareTo(b.DistSq));

            var result = new List<int>(Math.Min(k, best.Count));
            for (int i = 0; i < best.Count && result.Count < k; i++)
            {
                result.Add(best[i].Index);
            }

            return result;
        }

        private void CollectRing(long cx, long cy, int radius, int originIndex, XYZ origin, List<(int Index, double DistSq)> best)
        {
            for (long dx = -radius; dx <= radius; dx++)
            {
                for (long dy = -radius; dy <= radius; dy++)
                {
                    if (radius > 0 && Math.Abs(dx) != radius && Math.Abs(dy) != radius)
                    {
                        continue;
                    }

                    if (!_cells.TryGetValue((cx + dx, cy + dy), out List<int>? bucket))
                    {
                        continue;
                    }

                    foreach (int idx in bucket)
                    {
                        if (idx == originIndex)
                        {
                            continue;
                        }

                        double distSq = Distance2DSquared(origin, _points[idx]);
                        InsertCandidate(best, idx, distSq, k: int.MaxValue);
                    }
                }
            }
        }

        private static void InsertCandidate(List<(int Index, double DistSq)> best, int index, double distSq, int k)
        {
            for (int i = 0; i < best.Count; i++)
            {
                if (best[i].Index == index)
                {
                    if (distSq < best[i].DistSq)
                    {
                        best[i] = (index, distSq);
                    }

                    return;
                }
            }

            best.Add((index, distSq));
            best.Sort((a, b) => a.DistSq.CompareTo(b.DistSq));
            if (best.Count > k)
            {
                best.RemoveAt(best.Count - 1);
            }
        }

        private (long X, long Y) Snap(XYZ point) => (
            (long)Math.Floor(point.X * _invCellSize),
            (long)Math.Floor(point.Y * _invCellSize));

        private static double Distance2DSquared(XYZ first, XYZ second)
        {
            double dx = first.X - second.X;
            double dy = first.Y - second.Y;
            return (dx * dx) + (dy * dy);
        }
    }
}
