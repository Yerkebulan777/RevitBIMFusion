using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Рёбра на наружную грань до сбора Id: крайняя параллельная стена не тоньше и не короче порога
// (все короче — самая длинная; тоньше грань не задаёт). Углы — до пересечения.
// Знак «наружу» — flood-grid, иначе центроид; он же задаёт нормаль сдвига.
internal static class PerimeterEdgeOuterFace
{
    private const double Tolerance = 1e-9;

    // Общая угловая точка после round-trip.
    private static double CornerJoinTolerance => UnitManager.MmToFoot(DimensionThresholds.CornerJoinMm);

    // Знак решается большинством.
    private const int MaxOutwardSamples = 16;

    internal readonly record struct OuterEdge(
        WallContourEdge Edge,
        XYZ Outward,
        IReadOnlyList<long> LayerIds,
        IReadOnlyList<long> Behind);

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

    // IsFace — не тоньше порога: тоньше грань не задаёт, но в Id входит.
    private readonly record struct PackLayer(long Id, XYZ Start, XYZ End, XYZ Direction, double Length, double HalfWidth, bool IsLong, bool IsFace);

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

    // Самая дальняя наружу среди подходящих. Все короче — самая длинная, при равной длине дальше наружу.
    // Сдвиг до этой грани, не половина толщины от оси.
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
            return new OuterEdge(edge, XYZ.Zero, [], []);
        }

        XYZ direction = delta / length;
        XYZ perpendicular = XYZ.BasisZ.CrossProduct(direction);
        XYZ outward = ResolveOutward(edge.Start, edge.End, perpendicular, side);
        var overlapping = new List<PackLayer>(walls.Count);
        foreach (PackLayer wall in walls)
        {
            if (VectorHelper.IsParallel(direction, wall.Direction)
                && Overlaps(edge.Start, edge.End, direction, wall, maxPerpendicularGap))
            {
                overlapping.Add(wall);
            }
        }

        List<PackLayer> pack = DropBehindBearing(overlapping, edge.Start, outward);

        // Пробник видит только ближайший слой: остальные Id стороны — отсюда.
        // Первое вхождение Id, как у Distinct: повтор сегмента той же стены не добавляет Id.
        var layerIds = new List<long>();
        var kept = new HashSet<long>();
        var faces = new List<PackLayer>();
        foreach (PackLayer wall in pack)
        {
            if (kept.Add(wall.Id))
            {
                layerIds.Add(wall.Id);
            }

            if (wall.IsFace)
            {
                faces.Add(wall);
            }
        }

        var behind = new List<long>();
        var behindSeen = new HashSet<long>();
        foreach (PackLayer wall in overlapping)
        {
            if (!kept.Contains(wall.Id) && behindSeen.Add(wall.Id))
            {
                behind.Add(wall.Id);
            }
        }

        if (OuterFaceShift(edge.Start, outward, faces) is not double shift)
        {
            return new OuterEdge(edge, outward, layerIds, behind);
        }

        XYZ offset = outward * shift;
        return new OuterEdge(edge with { Start = edge.Start + offset, End = edge.End + offset }, outward, layerIds, behind);
    }

    // Самая наружная толстая стена оставляет себя и слои снаружи; всё глубже в здании отбрасывается.
    // Пакет глобален по Id стены и без направления «наружу»; здесь — отсечка для конкретной стороны.
    private static List<PackLayer> DropBehindBearing(List<PackLayer> pack, XYZ origin, XYZ outward)
    {
        var along = new double[pack.Count];
        double limit = double.NegativeInfinity;
        for (int i = 0; i < pack.Count; i++)
        {
            along[i] = (pack[i].Start - origin).DotProduct(outward);
            if (DimensionThresholds.IsBearingWallWidth(pack[i].HalfWidth * 2))
            {
                limit = Math.Max(limit, along[i]);
            }
        }

        var kept = new List<PackLayer>(pack.Count);
        for (int i = 0; i < pack.Count; i++)
        {
            if (along[i] >= limit - Tolerance)
            {
                kept.Add(pack[i]);
            }
        }

        return kept;
    }

    private static double? OuterFaceShift(XYZ origin, XYZ outward, List<PackLayer> walls)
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

    // Касание конца грань не задаёт: соседний уступ вынес бы всю сторону.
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

    // Ось лежит в штампе стен: проба в пол-толщины сетку не видит.
    private static double OutwardReach(List<PackLayer> walls, GridFloodFill? floodGrid, double maxPerpendicularGap)
    {
        if (floodGrid is null)
        {
            return 0;
        }

        double maxHalfWidth = 0;
        foreach (PackLayer wall in walls)
        {
            if (wall.IsFace)
            {
                maxHalfWidth = Math.Max(maxHalfWidth, wall.HalfWidth);
            }
        }
        return maxPerpendicularGap + floodGrid.ProbeOffset(maxHalfWidth);
    }

    // Нет сетки или голоса поровну — центроид; на уступе знак переворачивается.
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

    // Соседи с общими концами до сдвига дотягиваются до пересечения.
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
