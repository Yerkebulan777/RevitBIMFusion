using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Периметральные рёбра — на наружную грань ДО сбора Id: сторона встаёт на наружную грань
// самой крайней наружу параллельной стены не короче порога длины (все короче — самой длинной
// не тоньше порога толщины). Обшивка тоньше порога грань задаёт, только если не короче порога длины.
// Затем углы дотягиваются до точки пересечения. Знак «наружу» — flood-grid, fallback — центроид.
internal static class PerimeterEdgeOuterFace
{
    private const double Tolerance = 1e-9;

    // RayCloser ставит соседям общую угловую точку; допуск ловит её после round-trip.
    private const double CornerJoinTolerance = DimensionThresholds.CornerJoinMm / 304.8;

    // Потолок проб вдоль стороны: знак решается большинством, сотни проб не нужны.
    private const int MaxOutwardSamples = 16;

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
        double probe = Math.Max(minWallWidth * 0.5, Tolerance);
        List<FaceWall> walls = FaceWalls(wallSegments, minWallWidth, minWallLength);
        double reach = OutwardReach(walls, floodGrid, maxPerpendicularGap);

        List<WallContourEdge> shifted =
            [.. edges.Select(edge => ShiftToOuterFace(edge, walls, floodGrid, centroid, maxPerpendicularGap, probe, reach))];

        CloseCorners(edges, shifted, minTurnSin);
        return shifted;
    }

    // Стена-кандидат грани: направление, длина и полутолщина считаются один раз на прогон, не на сторону.
    private readonly record struct FaceWall(XYZ Start, XYZ End, XYZ Direction, double Length, double HalfWidth, bool IsLong, bool IsThin);

    // Вырожденные отрезки отсеиваются до перебора сторон; обшивка тоньше порога помечается.
    private static List<FaceWall> FaceWalls(
        IReadOnlyList<WallContourSourceSegment> wallSegments,
        double minWallWidth,
        double minWallLength)
    {
        var walls = new List<FaceWall>(wallSegments.Count);
        foreach (WallContourSourceSegment segment in wallSegments)
        {
            if (segment.Width <= Tolerance)
            {
                continue;
            }

            XYZ delta = segment.End - segment.Start;
            double length = delta.GetLength();
            if (length <= Tolerance)
            {
                continue;
            }

            bool isLong = length >= minWallLength - Tolerance;
            bool isThin = segment.Width < minWallWidth;
            walls.Add(new FaceWall(segment.Start, segment.End, delta / length, length, segment.Width * 0.5, isLong, isThin));
        }

        return walls;
    }

    // Грань — самая дальняя наружу среди параллельных стен, перекрывающих сторону и не короче
    // порога длины (обшивка тоньше порога толщины — тоже). Все короче — грань самой длинной
    // не тоньше порога, при равной длине — дальше наружу: короткий обрезок обшивки грань не задаёт.
    // Сдвиг от оси стороны до этой грани, не половина толщины от смешанной оси.
    private static WallContourEdge ShiftToOuterFace(
        WallContourEdge edge,
        List<FaceWall> walls,
        GridFloodFill? floodGrid,
        XYZ centroid,
        double maxPerpendicularGap,
        double probe,
        double reach)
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
        XYZ outward = ResolveOutward(edge.Start, edge.End, perpendicular, probe, reach, centroid, floodGrid);
        if (OuterFaceShift(edge.Start, edge.End, direction, outward, walls, maxPerpendicularGap) is not double shift)
        {
            return edge;
        }

        XYZ offset = outward * shift;
        return edge with { Start = edge.Start + offset, End = edge.End + offset };
    }

    private static double? OuterFaceShift(
        XYZ origin,
        XYZ end,
        XYZ direction,
        XYZ outward,
        List<FaceWall> walls,
        double maxPerpendicularGap)
    {
        double? outermostFace = null;
        double? longestFace = null;
        double longestLength = 0;

        foreach (FaceWall wall in walls)
        {
            if (Math.Abs(PlanarMath.CrossZ(direction, wall.Direction)) >= SegmentMergePredicate.AlmostEqualTolerance
                || !Overlaps(origin, end, direction, wall, maxPerpendicularGap))
            {
                continue;
            }

            double face = (wall.Start - origin).DotProduct(outward) + wall.HalfWidth;
            if (wall.IsLong)
            {
                outermostFace = Math.Max(outermostFace ?? face, face);
            }

            if (wall.IsThin)
            {
                continue;
            }

            bool longer = wall.Length > longestLength + Tolerance;
            bool sameLengthFurtherOut = wall.Length >= longestLength - Tolerance && face > longestFace;
            if (longer || sameLengthFurtherOut)
            {
                longestLength = wall.Length;
                longestFace = face;
            }
        }

        return outermostFace ?? longestFace;
    }

    // Δperp обоих концов ≤ порога и перекрытие вдоль оси ненулевой длины: стена, лишь касающаяся
    // конца стороны, грань не задаёт (иначе соседний уступ фасада выносит всю сторону).
    private static bool Overlaps(
        XYZ origin,
        XYZ end,
        XYZ direction,
        FaceWall wall,
        double maxPerpendicularGap)
    {
        double gap = Math.Max(
            PlanarMath.DistanceToLine(wall.Start, origin, direction),
            PlanarMath.DistanceToLine(wall.End, origin, direction));

        return gap <= maxPerpendicularGap + Tolerance
            && PlanarMath.SegmentsHaveAlongOverlap(wall.Start, wall.End, origin, end, direction, Tolerance);
    }

    // Дальность проб «наружу»: ось стороны лежит в штампе стен (≥ ячейки от оси, пакет слоёв —
    // шире), проба в пол-толщины сетку не видит. Предел — поперечный допуск + штамп самой толстой + ячейка.
    private static double OutwardReach(List<FaceWall> walls, GridFloodFill? floodGrid, double maxPerpendicularGap)
    {
        if (floodGrid is null)
        {
            return 0;
        }

        double maxHalfWidth = walls.Count == 0 ? 0 : walls.Max(static wall => wall.HalfWidth);
        return maxPerpendicularGap + floodGrid.ProbeOffset(maxHalfWidth);
    }

    private static XYZ ResolveOutward(
        XYZ start,
        XYZ end,
        XYZ perpendicular,
        double probe,
        double reach,
        XYZ centroid,
        GridFloodFill? floodGrid)
    {
        if (floodGrid is not null)
        {
            int vote = OutwardVote(floodGrid, start, end, perpendicular, reach);
            if (vote != 0)
            {
                return vote > 0 ? perpendicular : perpendicular.Negate();
            }
        }

        // Центроид верен только для выпуклого контура: на уступе фасада знак переворачивается.
        XYZ midpoint = (start + end) * 0.5;
        XYZ plus = midpoint + (perpendicular * probe);
        double baseDistance = Distance2d(midpoint, centroid);
        return Distance2d(plus, centroid) >= baseDistance ? perpendicular : perpendicular.Negate();
    }

    // Пробы вдоль стороны: с каждой точки шагом ячейки в обе стороны до наружной ячейки.
    // Голос — сторона, где «снаружи» ближе; > 0 — plus, < 0 — minus, 0 — сетка не решила.
    private static int OutwardVote(GridFloodFill grid, XYZ start, XYZ end, XYZ perpendicular, double reach)
    {
        XYZ segment = end - start;
        double step = grid.CellSize;
        int samples = Math.Min(MaxOutwardSamples, Math.Max(1, (int)(segment.GetLength() / step)));
        int vote = 0;

        for (int index = 0; index < samples; index++)
        {
            XYZ point = start + (segment * ((index + 0.5) / samples));
            double plus = OutsideDistance(grid, point, perpendicular, step, reach);
            double minus = OutsideDistance(grid, point, perpendicular.Negate(), step, reach);

            if (plus < minus)
            {
                vote++;
            }
            else if (minus < plus)
            {
                vote--;
            }
        }

        return vote;
    }

    private static double OutsideDistance(GridFloodFill grid, XYZ point, XYZ direction, double step, double reach)
    {
        for (double distance = step; distance <= reach + Tolerance; distance += step)
        {
            if (grid.IsOutside(point.X + (direction.X * distance), point.Y + (direction.Y * distance)))
            {
                return distance;
            }
        }

        return double.PositiveInfinity;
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
