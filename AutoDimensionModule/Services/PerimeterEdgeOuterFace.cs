using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Периметральные рёбра — на наружную грань ДО сбора Id: сторона встаёт на наружную грань
// самой крайней наружу параллельной стены не тоньше порога (тоньше — обшивка и грань не задаёт)
// и не короче порога длины (все короче — самой длинной).
// Затем углы дотягиваются до точки пересечения. Знак «наружу» — flood-grid, fallback — центроид;
// он же задаёт знак DimLine.Perpendicular (OutwardNormal): отступ 02, штрих снимка и сдвиг текста.
internal static class PerimeterEdgeOuterFace
{
    private const double Tolerance = 1e-9;

    // RayCloser ставит соседям общую угловую точку; допуск ловит её после round-trip.
    private const double CornerJoinTolerance = DimensionThresholds.CornerJoinMm / 304.8;

    // Потолок проб вдоль стороны: знак решается большинством, сотни проб не нужны.
    private const int MaxOutwardSamples = 16;

    // Сторона на наружной грани, единичная нормаль наружу здания и все слои пирога стороны.
    internal readonly record struct OuterEdge(WallContourEdge Edge, XYZ Outward, IReadOnlyList<long> LayerIds);

    // Всё для выбора знака «наружу» — одно значение на прогон.
    private readonly record struct OutwardSide(GridFloodFill? Grid, double Reach, XYZ Centroid);

    internal static IReadOnlyList<OuterEdge> Apply(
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
            return [];
        }

        List<PackLayer> walls = PackLayers(wallSegments, minWallWidth, minWallLength);
        OutwardSide side = new(floodGrid, OutwardReach(walls, floodGrid, maxPerpendicularGap), Centroid(edges));

        List<OuterEdge> shifted = [.. edges.Select(edge => ShiftToOuterFace(edge, walls, side, maxPerpendicularGap))];

        CloseCorners(edges, shifted, minTurnSin);
        return shifted;
    }

    // Слой пакета: направление, длина и полутолщина считаются один раз на прогон, не на сторону.
    // IsFace — не тоньше порога: тоньше (обшивка) грань не задаёт, но в Id стороны входит.
    private readonly record struct PackLayer(long Id, XYZ Start, XYZ End, XYZ Direction, double Length, double HalfWidth, bool IsLong, bool IsFace);

    // Вырожденные отрезки отсеиваются до перебора сторон.
    private static List<PackLayer> PackLayers(
        IReadOnlyList<WallContourSourceSegment> wallSegments,
        double minWallWidth,
        double minWallLength)
    {
        var walls = new List<PackLayer>(wallSegments.Count);
        foreach (WallContourSourceSegment segment in wallSegments)
        {
            XYZ delta = segment.End - segment.Start;
            double length = delta.GetLength();
            if (length <= Tolerance)
            {
                continue;
            }

            bool isLong = length >= minWallLength - Tolerance;
            walls.Add(new PackLayer(segment.SourceId, segment.Start, segment.End, delta / length, length, segment.Width * 0.5, isLong, segment.Width >= minWallWidth));
        }

        return walls;
    }

    // Грань — самая дальняя наружу среди параллельных стен не тоньше порога, перекрывающих
    // сторону и не короче порога длины. Все короче — грань самой длинной, при равной длине —
    // дальше наружу. Сдвиг от оси стороны до этой грани, не половина толщины от смешанной оси.
    private static OuterEdge ShiftToOuterFace(
        WallContourEdge edge,
        List<PackLayer> walls,
        OutwardSide side,
        double maxPerpendicularGap)
    {
        XYZ delta = edge.End - edge.Start;
        double length = delta.GetLength();
        if (length <= Tolerance)
        {
            return new OuterEdge(edge, XYZ.Zero, []);
        }

        XYZ direction = delta / length;
        XYZ perpendicular = XYZ.BasisZ.CrossProduct(direction);
        XYZ outward = ResolveOutward(edge.Start, edge.End, perpendicular, side);
        List<PackLayer> pack = [.. walls.Where(wall =>
            SegmentMergePredicate.AreParallel(direction, wall.Direction)
            && Overlaps(edge.Start, edge.End, direction, wall, maxPerpendicularGap))];

        // Пробник на наружной грани (RoomBoundaryElementProbe.Pieces) видит только ближайший слой:
        // утеплитель и несущая стороны — отсюда, любой толщины.
        long[] layerIds = [.. pack.Select(static wall => wall.Id).Distinct()];
        if (OuterFaceShift(edge.Start, outward, pack.Where(static wall => wall.IsFace)) is not double shift)
        {
            return new OuterEdge(edge, outward, layerIds);
        }

        XYZ offset = outward * shift;
        return new OuterEdge(edge with { Start = edge.Start + offset, End = edge.End + offset }, outward, layerIds);
    }

    private static double? OuterFaceShift(XYZ origin, XYZ outward, IEnumerable<PackLayer> walls)
    {
        double? outermostFace = null;
        double? longestFace = null;
        double longestLength = 0;

        foreach (PackLayer wall in walls)
        {
            double face = (wall.Start - origin).DotProduct(outward) + wall.HalfWidth;
            if (wall.IsLong)
            {
                outermostFace = Math.Max(outermostFace ?? face, face);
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
        PackLayer wall,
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
    private static double OutwardReach(List<PackLayer> walls, GridFloodFill? floodGrid, double maxPerpendicularGap)
    {
        if (floodGrid is null)
        {
            return 0;
        }

        double maxHalfWidth = walls.Where(static wall => wall.IsFace).Select(static wall => wall.HalfWidth).DefaultIfEmpty(0).Max();
        return maxPerpendicularGap + floodGrid.ProbeOffset(maxHalfWidth);
    }

    // Perpendicular стороны периметра — от грани к размерной линии, т. е. наружу здания.
    // Только знак берётся из outward: вектор остаётся точно Z × direction или обратным ему.
    internal static XYZ OutwardNormal(XYZ direction, XYZ outward)
    {
        XYZ perpendicular = XYZ.BasisZ.CrossProduct(direction);
        return perpendicular.DotProduct(outward) < 0 ? perpendicular.Negate() : perpendicular;
    }

    // Сетка не решила (нет сетки или голоса поровну) — центроид; он верен только для выпуклого
    // контура: на уступе фасада знак переворачивается.
    private static XYZ ResolveOutward(XYZ start, XYZ end, XYZ perpendicular, OutwardSide side)
    {
        int vote = side.Grid?.OutsideSideVote(start, end, side.Reach, MaxOutwardSamples) ?? 0;
        if (vote == 0)
        {
            XYZ midpoint = (start + end) * 0.5;
            vote = (midpoint - side.Centroid).DotProduct(perpendicular) >= 0 ? 1 : -1;
        }

        return vote > 0 ? perpendicular : perpendicular.Negate();
    }

    // Сдвиг развёл общие углы: соседи (совпадавшие концы ДО сдвига) дотягиваются до пересечения.
    private static void CloseCorners(
        IReadOnlyList<WallContourEdge> original,
        List<OuterEdge> shifted,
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
        List<OuterEdge> shifted,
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

                if (Intersect(shifted[first].Edge, shifted[second].Edge, minTurnSin) is not XYZ corner)
                {
                    continue;
                }

                shifted[first] = shifted[first] with { Edge = WithTip(shifted[first].Edge, a, corner) };
                shifted[second] = shifted[second] with { Edge = WithTip(shifted[second].Edge, b, corner) };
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

    // Apply отсёк пустой список: делитель не ноль.
    private static XYZ Centroid(IReadOnlyList<WallContourEdge> edges)
    {
        double sumX = 0;
        double sumY = 0;

        foreach (WallContourEdge edge in edges)
        {
            sumX += edge.Start.X + edge.End.X;
            sumY += edge.Start.Y + edge.End.Y;
        }

        double count = edges.Count * 2;
        return new XYZ(sumX / count, sumY / count, 0);
    }

    private static double Distance2d(XYZ left, XYZ right)
    {
        double dx = left.X - right.X;
        double dy = left.Y - right.Y;
        return Math.Sqrt((dx * dx) + (dy * dy));
    }
}
