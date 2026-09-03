using Autodesk.Revit.DB;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Периметральные рёбра — на наружную грань ДО сбора Id: сдвиг на половину толщины самой
// длинной параллельной стены, затем углы дотягиваются до точки пересечения (замкнутый контур).
// Знак «наружу» — flood-grid шага 2, fallback — центроид контура.
internal static class PerimeterEdgeOuterFace
{
    private const double Tolerance = 1e-9;

    // 1 мм: RayCloser ставит соседям общую угловую точку; допуск ловит её после round-trip.
    private const double CornerJoinTolerance = 1.0 / 304.8;

    internal static IReadOnlyList<WallContourEdge> Apply(
        IReadOnlyList<WallContourEdge> edges,
        IReadOnlyList<WallContourSourceSegment> wallSegments,
        GridFloodFill? floodGrid,
        double maxPerpendicularGap,
        double minTurnSin)
    {
        if (edges is null || edges.Count == 0)
        {
            return edges ?? [];
        }

        XYZ centroid = Centroid(edges);

        var shifted = new List<WallContourEdge>(edges.Count);
        foreach (WallContourEdge edge in edges)
        {
            shifted.Add(ShiftToOuterFace(edge, wallSegments, floodGrid, centroid, maxPerpendicularGap));
        }

        CloseCorners(edges, shifted, minTurnSin);
        return shifted;
    }

    // Толщина — у самой длинной параллельной и перекрывающейся стены (обшивка короче не задаёт грань).
    private static WallContourEdge ShiftToOuterFace(
        WallContourEdge edge,
        IReadOnlyList<WallContourSourceSegment> wallSegments,
        GridFloodFill? floodGrid,
        XYZ centroid,
        double maxPerpendicularGap)
    {
        XYZ delta = edge.End - edge.Start;
        double length = delta.GetLength();
        if (length <= Tolerance)
        {
            return edge;
        }

        XYZ direction = delta / length;
        double width = LongestParallelWidth(edge.Start, direction, length, wallSegments, maxPerpendicularGap);
        if (width <= Tolerance)
        {
            return edge;
        }

        XYZ perpendicular = XYZ.BasisZ.CrossProduct(direction);
        if (perpendicular.IsZeroLength())
        {
            return edge;
        }

        perpendicular = perpendicular.Normalize();

        double half = width * 0.5;
        XYZ midpoint = (edge.Start + edge.End) * 0.5;
        XYZ outward = ResolveOutward(midpoint, perpendicular, half, centroid, floodGrid);
        XYZ shift = outward * half;

        return edge with { Start = edge.Start + shift, End = edge.End + shift };
    }

    private static double LongestParallelWidth(
        XYZ origin,
        XYZ direction,
        double length,
        IReadOnlyList<WallContourSourceSegment> wallSegments,
        double maxPerpendicularGap)
    {
        double bestLength = 0;
        double bestWidth = 0;

        foreach (WallContourSourceSegment segment in wallSegments)
        {
            if (segment.Width <= Tolerance)
            {
                continue;
            }

            XYZ segmentDelta = segment.End - segment.Start;
            double segmentLength = segmentDelta.GetLength();
            if (segmentLength <= Tolerance || segmentLength <= bestLength)
            {
                continue;
            }

            XYZ segmentDirection = segmentDelta / segmentLength;
            if (Math.Abs(PlanarMath.CrossZ(direction, segmentDirection)) >= SegmentMergePredicate.AlmostEqualTolerance)
            {
                continue;
            }

            if (!Overlaps(origin, direction, length, segment.Start, segment.End, maxPerpendicularGap))
            {
                continue;
            }

            bestLength = segmentLength;
            bestWidth = segment.Width;
        }

        return bestWidth;
    }

    // Δperp обоих концов ≤ порога и перекрытие вдоль оси, включая концы.
    private static bool Overlaps(
        XYZ origin,
        XYZ direction,
        double length,
        XYZ segmentStart,
        XYZ segmentEnd,
        double maxPerpendicularGap)
    {
        XYZ deltaStart = segmentStart - origin;
        XYZ deltaEnd = segmentEnd - origin;

        double startGap = Math.Abs(PlanarMath.CrossZ(deltaStart, direction));
        double endGap = Math.Abs(PlanarMath.CrossZ(deltaEnd, direction));
        if (Math.Max(startGap, endGap) > maxPerpendicularGap + Tolerance)
        {
            return false;
        }

        double alongStart = deltaStart.DotProduct(direction);
        double alongEnd = deltaEnd.DotProduct(direction);
        double alongMin = Math.Min(alongStart, alongEnd);
        double alongMax = Math.Max(alongStart, alongEnd);

        return alongMax >= -Tolerance && alongMin <= length + Tolerance;
    }

    private static XYZ ResolveOutward(
        XYZ midpoint,
        XYZ perpendicular,
        double distance,
        XYZ centroid,
        GridFloodFill? floodGrid)
    {
        XYZ plus = midpoint + (perpendicular * distance);
        XYZ minus = midpoint - (perpendicular * distance);

        if (floodGrid is not null)
        {
            bool plusOutside = floodGrid.IsOutside(plus.X, plus.Y);
            bool minusOutside = floodGrid.IsOutside(minus.X, minus.Y);

            if (plusOutside && !minusOutside)
            {
                return perpendicular;
            }

            if (minusOutside && !plusOutside)
            {
                return perpendicular.Negate();
            }
        }

        double baseDistance = Distance2d(midpoint, centroid);
        return Distance2d(plus, centroid) >= baseDistance ? perpendicular : perpendicular.Negate();
    }

    // Сдвиг развёл общие углы: соседи (совпадавшие концы ДО сдвига) дотягиваются до пересечения.
    private static void CloseCorners(
        IReadOnlyList<WallContourEdge> original,
        List<WallContourEdge> shifted,
        double minTurnSin)
    {
        for (int i = 0; i < original.Count; i++)
        {
            for (int j = i + 1; j < original.Count; j++)
            {
                TryJoinPair(original, shifted, i, j, minTurnSin);
            }
        }
    }

    private static void TryJoinPair(
        IReadOnlyList<WallContourEdge> original,
        List<WallContourEdge> shifted,
        int first,
        int second,
        double minTurnSin)
    {
        for (int a = 0; a < 2; a++)
        {
            for (int b = 0; b < 2; b++)
            {
                XYZ firstTip = a == 0 ? original[first].Start : original[first].End;
                XYZ secondTip = b == 0 ? original[second].Start : original[second].End;
                if (Distance2d(firstTip, secondTip) > CornerJoinTolerance)
                {
                    continue;
                }

                if (!TryIntersect(shifted[first], shifted[second], minTurnSin, out XYZ? corner) || corner is null)
                {
                    continue;
                }

                shifted[first] = WithTip(shifted[first], a, corner);
                shifted[second] = WithTip(shifted[second], b, corner);
                return;
            }
        }
    }

    private static bool TryIntersect(
        WallContourEdge first,
        WallContourEdge second,
        double minTurnSin,
        out XYZ? corner)
    {
        corner = null;

        XYZ firstDelta = first.End - first.Start;
        XYZ secondDelta = second.End - second.Start;
        double firstLength = firstDelta.GetLength();
        double secondLength = secondDelta.GetLength();
        if (firstLength <= Tolerance || secondLength <= Tolerance)
        {
            return false;
        }

        XYZ firstDirection = firstDelta / firstLength;
        XYZ secondDirection = secondDelta / secondLength;

        double cross = PlanarMath.CrossZ(firstDirection, secondDirection);
        if (Math.Abs(cross) < minTurnSin)
        {
            return false;
        }

        XYZ between = second.Start - first.Start;
        double along = PlanarMath.CrossZ(between, secondDirection) / cross;
        XYZ point = first.Start + (firstDirection * along);

        corner = new XYZ(point.X, point.Y, first.Start.Z);
        return XYZ.IsWithinLengthLimits(corner);
    }

    private static WallContourEdge WithTip(WallContourEdge edge, int tip, XYZ point) =>
        tip == 0 ? edge with { Start = point } : edge with { End = point };

    private static XYZ Centroid(IReadOnlyList<WallContourEdge> edges)
    {
        double sumX = 0;
        double sumY = 0;
        int count = 0;

        foreach (WallContourEdge edge in edges)
        {
            sumX += edge.Start.X + edge.End.X;
            sumY += edge.Start.Y + edge.End.Y;
            count += 2;
        }

        return count == 0 ? XYZ.Zero : new XYZ(sumX / count, sumY / count, 0);
    }

    private static double Distance2d(XYZ left, XYZ right)
    {
        double dx = left.X - right.X;
        double dy = left.Y - right.Y;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }
}
