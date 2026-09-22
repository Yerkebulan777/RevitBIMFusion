using Autodesk.Revit.DB;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Дотяг конца линии RoomHole (шаги 7 и 3) к строго перпендикулярной цели. Grid первична:
// в пределах gridPriority побеждает любую стену; дальше — ближайшая из Grid и стены,
// стена дальше Grid → Grid. Порога дальности нет — дыра привязывается к ближайшей цели.
// Чистая геометрия — файл линкуется в net8-тесты (AutoDimensionModule.Tests.csproj).
internal static class RoomHoleGridReach
{
    // «Строго перпендикулярна» лучу: |DotProduct| < SegmentMergePredicate.AlmostEqualTolerance.
    private const double ParallelEpsilon = 1e-9;

    internal readonly record struct Axis(XYZ Start, XYZ Direction, double Length, double HalfWidth);

    internal readonly record struct HoleTargets(IReadOnlyList<Axis> Grids, IReadOnlyList<Axis> Walls);

    internal enum ReachTarget
    {
        None = 0,
        Grid,
        Wall,
    }

    internal readonly record struct Reach(double Distance, ReachTarget Target);

    // Строго перпендикулярная Grid пересекает вдоль-интервал линии → линия уже привязана к оси,
    // концы не дотягиваются. Ближайший вперёд от AlongMin hit дальше длины → ни одна не пересекает.
    internal static bool CrossesPerpendicularGrid(RoomLineCornerJoin.AxisSpan line, HoleTargets targets)
    {
        double? hit = NearestHit(line, line.AlongMin, line.Direction, targets.Grids);
        double length = line.AlongMax - line.AlongMin;
        bool crosses = hit is { } distance && distance > ParallelEpsilon && distance < length - ParallelEpsilon;
        return crosses;
    }

    internal static (Reach Min, Reach Max) ResolveEnds(
        RoomLineCornerJoin.AxisSpan line, HoleTargets targets, double gridPriority)
    {
        if (CrossesPerpendicularGrid(line, targets))
        {
            return default;
        }

        XYZ minDirection = line.Direction.Negate();
        Reach min = ResolveReach(line, line.AlongMin, minDirection, targets, gridPriority);
        Reach max = ResolveReach(line, line.AlongMax, line.Direction, targets, gridPriority);
        return (min, max);
    }

    internal static Reach ResolveReach(RoomLineCornerJoin.AxisSpan line, double along, XYZ rayDirection, HoleTargets targets, double gridPriority)
    {
        double? nearestGrid = NearestHit(line, along, rayDirection, targets.Grids);

        if (nearestGrid is { } gridDistance && gridDistance <= gridPriority)
        {
            return new Reach(gridDistance, ReachTarget.Grid);
        }

        double? nearestWall = NearestHit(line, along, rayDirection, targets.Walls);

        return nearestWall is { } wallDistance && (nearestGrid is null || wallDistance < nearestGrid)
            ? new Reach(wallDistance, ReachTarget.Wall)
            : nearestGrid is { } farGrid ? new Reach(farGrid, ReachTarget.Grid) : default;
    }

    // Ближайшая строго перпендикулярная цель по лучу из точки конца; для стены — ближняя грань
    // (ось − полутолщина). null — перпендикулярных целей по лучу нет.
    internal static double? NearestHit(RoomLineCornerJoin.AxisSpan line, double along, XYZ rayDirection, IReadOnlyList<Axis> targets)
        => NearestAlongRay(line, along, rayDirection, targets, toFace: true);

    // Поперечный зазор пары отверстий: луч из середины линии, расстояние до оси стены.
    internal static double? NearestAxisHit(RoomLineCornerJoin.AxisSpan line, double along, XYZ rayDirection, IReadOnlyList<Axis> targets)
        => NearestAlongRay(line, along, rayDirection, targets, toFace: false);

    // Целые мм от середины линии по её перпендикуляру до оси стены. Нет стены — int.MaxValue.
    internal static int AxisGapMm(RoomLineCornerJoin.AxisSpan line, IReadOnlyList<Axis> walls)
    {
        double mid = (line.AlongMin + line.AlongMax) * 0.5;
        double? feet = NearestAxisHit(line, mid, line.Perpendicular, walls);
        return feet is null ? int.MaxValue : (int)UnitManager.FootToWholeMm(feet.Value);
    }

    private static double? NearestAlongRay(
        RoomLineCornerJoin.AxisSpan line,
        double along,
        XYZ rayDirection,
        IReadOnlyList<Axis> targets,
        bool toFace)
    {
        XYZ rayOrigin = RoomLineCornerJoin.PointAt(line, along);
        double? nearest = null;

        foreach (Axis target in targets)
        {
            double alignment = Math.Abs(rayDirection.DotProduct(target.Direction));
            if (alignment >= SegmentMergePredicate.AlmostEqualTolerance)
            {
                continue;
            }

            double? distance = PlanarMath.RayHitDistance(
                rayOrigin,
                rayDirection,
                target.Start,
                target.Direction,
                target.Length,
                ParallelEpsilon);

            if (distance is null)
            {
                continue;
            }

            double hit = toFace ? Math.Max(0, distance.Value - target.HalfWidth) : distance.Value;

            if (nearest is null || hit < nearest)
            {
                nearest = hit;
            }
        }

        return nearest;
    }
}
