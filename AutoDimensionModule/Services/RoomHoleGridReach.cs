using GeometryUtils;

namespace AutoDimensionModule.Services;

// Дотяг конца линии RoomHole (шаги 7 и 3) к строго перпендикулярной цели. Grid первична:
// в пределах gridPriority побеждает любую стену; дальше — ближайшая из Grid и стены,
// стена дальше Grid → Grid. Порога дальности нет — дыра привязывается к ближайшей цели.
// Чистая геометрия без Revit API — файл линкуется в net8-тесты (AutoDimensionModule.Tests.csproj).
internal static class RoomHoleGridReach
{
    // «Строго перпендикулярна» лучу: |cos угла| < sin(MergePairDegrees).
    private static readonly double PerpendicularTolerance = RoomLineAngleTolerance.MergePairParallelSin;
    private const double ParallelEpsilon = 1e-9;

    internal readonly record struct Axis(TopologyPoint Start, TopologyPoint Direction, double Length, double HalfWidth);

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

        return hit is { } distance && distance > ParallelEpsilon && distance < length - ParallelEpsilon;
    }

    internal static (Reach Min, Reach Max) ResolveEnds(
        RoomLineCornerJoin.AxisSpan line, HoleTargets targets, double gridPriority) =>
        CrossesPerpendicularGrid(line, targets)
            ? default
            : (ResolveReach(line, line.AlongMin, line.Direction.Negate(), targets, gridPriority),
                ResolveReach(line, line.AlongMax, line.Direction, targets, gridPriority));

    internal static Reach ResolveReach(RoomLineCornerJoin.AxisSpan line, double along, TopologyPoint rayDirection, HoleTargets targets, double gridPriority)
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
    internal static double? NearestHit(RoomLineCornerJoin.AxisSpan line, double along, TopologyPoint rayDirection, IReadOnlyList<Axis> targets)
    {
        TopologyPoint rayOrigin = (line.Direction * along) + (line.Perpendicular * line.PerpOffset);
        double? nearest = null;

        foreach (Axis target in targets)
        {
            if (Math.Abs(rayDirection.Dot(target.Direction)) >= PerpendicularTolerance)
            {
                continue;
            }

            double? distance = PlanarMath.RayHitDistance(rayOrigin, rayDirection, target.Start, target.Direction, target.Length, ParallelEpsilon);

            if (distance is null)
            {
                continue;
            }

            double faceDistance = Math.Max(0, distance.Value - target.HalfWidth);

            if (nearest is null || faceDistance < nearest)
            {
                nearest = faceDistance;
            }
        }

        return nearest;
    }
}
