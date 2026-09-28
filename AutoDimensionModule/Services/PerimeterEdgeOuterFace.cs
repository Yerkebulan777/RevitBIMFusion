using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Периметральные рёбра — на наружную грань ДО сбора Id: сторона встаёт на наружную грань
// самой крайней наружу параллельной стены не тоньше порога (тоньше — обшивка и грань не задаёт)
// и не короче порога длины (все короче — самой длинной).
// Затем углы дотягиваются до точки пересечения. Знак «наружу» — flood-grid, fallback — центроид.
internal static class PerimeterEdgeOuterFace
{
    private const double Tolerance = 1e-9;

    // RayCloser ставит соседям общую угловую точку; допуск ловит её после round-trip.
    private const double CornerJoinTolerance = DimensionThresholds.CornerJoinMm / 304.8;

    internal static IReadOnlyList<WallContourEdge> Apply(
        IReadOnlyList<WallContourEdge> edges,
        IReadOnlyList<WallContourSourceSegment> wallSegments,
        GridFloodFill? floodGrid,
        double maxPerpendicularGap,
        double minTurnSin,
        double minWallWidth,
        double minWallLength)
    {
        if (edges is null || edges.Count == 0)
        {
            return edges ?? [];
        }

        XYZ centroid = Centroid(edges);

        List<WallContourEdge> shifted =
            [.. edges.Select(edge => ShiftToOuterFace(edge, wallSegments, floodGrid, centroid, maxPerpendicularGap, minWallWidth, minWallLength))];

        CloseCorners(edges, shifted, minTurnSin);
        return shifted;
    }

    // Грань — самая дальняя наружу среди параллельных стен не тоньше порога, перекрывающих
    // сторону и не короче порога длины. Все короче — грань самой длинной, при равной длине —
    // дальше наружу. Сдвиг от оси стороны до этой грани, не половина толщины от смешанной оси.
    private static WallContourEdge ShiftToOuterFace(
        WallContourEdge edge,
        IReadOnlyList<WallContourSourceSegment> wallSegments,
        GridFloodFill? floodGrid,
        XYZ centroid,
        double maxPerpendicularGap,
        double minWallWidth,
        double minWallLength)
    {
        XYZ delta = edge.End - edge.Start;
        double length = delta.GetLength();
        if (length <= Tolerance)
        {
            return edge;
        }

        XYZ direction = delta / length;
        XYZ perpendicular = XYZ.BasisZ.CrossProduct(direction);
        if (perpendicular.IsZeroLength())
        {
            return edge;
        }

        perpendicular = perpendicular.Normalize();
        XYZ midpoint = (edge.Start + edge.End) * 0.5;
        double probe = Math.Max(minWallWidth * 0.5, Tolerance);
        XYZ outward = ResolveOutward(midpoint, perpendicular, probe, centroid, floodGrid);
        if (!TryOuterFaceShift(edge.Start, direction, length, outward, wallSegments, maxPerpendicularGap, minWallWidth, minWallLength, out double shift))
        {
            return edge;
        }

        XYZ offset = outward * shift;
        return edge with { Start = edge.Start + offset, End = edge.End + offset };
    }

    private static bool TryOuterFaceShift(
        XYZ origin,
        XYZ direction,
        double length,
        XYZ outward,
        IReadOnlyList<WallContourSourceSegment> wallSegments,
        double maxPerpendicularGap,
        double minWallWidth,
        double minWallLength,
        out double shift)
    {
        double outermostFace = double.NegativeInfinity;
        double longestFace = double.NegativeInfinity;
        double longestLength = 0;

        foreach (WallContourSourceSegment segment in wallSegments)
        {
            if (segment.Width < minWallWidth)
            {
                continue;
            }

            XYZ segmentDelta = segment.End - segment.Start;
            double segmentLength = segmentDelta.GetLength();
            if (segmentLength <= Tolerance)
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

            double face = (segment.Start - origin).DotProduct(outward) + (segment.Width * 0.5);
            if (segmentLength >= minWallLength - Tolerance)
            {
                outermostFace = Math.Max(outermostFace, face);
            }

            bool longer = segmentLength > longestLength + Tolerance;
            bool sameLengthFurtherOut = segmentLength >= longestLength - Tolerance && face > longestFace;
            if (longer || sameLengthFurtherOut)
            {
                longestLength = segmentLength;
                longestFace = face;
            }
        }

        shift = double.IsNegativeInfinity(outermostFace) ? longestFace : outermostFace;
        return !double.IsNegativeInfinity(shift);
    }

    // Δperp обоих концов ≤ порога и перекрытие вдоль оси ненулевой длины: стена, лишь касающаяся
    // конца стороны, грань не задаёт (иначе соседний уступ фасада выносит всю сторону).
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

        return Math.Min(alongMax, length) - Math.Max(alongMin, 0) > Tolerance;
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

                if (Intersect(shifted[first], shifted[second], minTurnSin) is not XYZ corner)
                {
                    continue;
                }

                shifted[first] = WithTip(shifted[first], a, corner);
                shifted[second] = WithTip(shifted[second], b, corner);
                return;
            }
        }
    }

    private static XYZ? Intersect(
        WallContourEdge first,
        WallContourEdge second,
        double minTurnSin)
    {
        XYZ firstDelta = first.End - first.Start;
        XYZ secondDelta = second.End - second.Start;
        double firstLength = firstDelta.GetLength();
        double secondLength = secondDelta.GetLength();
        if (firstLength <= Tolerance || secondLength <= Tolerance)
        {
            return null;
        }

        XYZ firstDirection = firstDelta / firstLength;
        XYZ secondDirection = secondDelta / secondLength;

        double cross = PlanarMath.CrossZ(firstDirection, secondDirection);
        if (Math.Abs(cross) < minTurnSin)
        {
            return null;
        }

        XYZ between = second.Start - first.Start;
        double along = PlanarMath.CrossZ(between, secondDirection) / cross;
        XYZ point = first.Start + (firstDirection * along);

        var corner = new XYZ(point.X, point.Y, first.Start.Z);
        return XYZ.IsWithinLengthLimits(corner) ? corner : null;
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
