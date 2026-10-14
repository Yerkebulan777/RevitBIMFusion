using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Куда дотягивание (08) тянет концы линии и какие стены берёт в Id. Чистая геометрия: отдельно от сбора осей.
// До оси строго перпендикулярной цели. Стена в пределе важнее Grid; ровно порог берётся.
// Концы дотягиваются независимо. Квадрат ElementId — на оси цели, не на конце.
internal static class RoomLineReach
{
    // Id стен, которые дотягивание записало бы линии, но сама линия остаётся на месте. Шаг 09 берёт их заранее:
    // победитель малого помещения не остаётся без Id после снятия параллельных стен. Оси Grid не нужны: у стены приоритет.
    internal static List<long> Hosts(DimLine line, IReadOnlyList<PlanWallAxes.Axis> wallAxes)
        => Reaches(line)
            ? Resolve(line, new ReachTargets([], wallAxes), Limits.Current()).Hosts
            : [];

    // Хвост дотяга — участок между старым и новым концом. Помещение, внутрь которого вошла середина хвоста, попадает в EnteredRooms:
    // оно влияет только на счёт (a, c), а Rooms (владельцы) остаётся прежним. Периметр (Rooms пуст) помещений не получает.
    internal static (DimLine Line, IReadOnlyList<RoomRef> Entered) WithEnteredRooms(DimLine line, DimLine moved, IReadOnlyList<RoomOutline> outlines)
    {
        if (line.Rooms.Count == 0 || outlines.Count == 0)
        {
            return (moved, []);
        }

        List<RoomRef> entered = [];
        foreach (double along in TailMiddles(line, moved))
        {
            XYZ point = RoomLineCornerJoin.PointAt(moved.Span, along);
            foreach (RoomOutline outline in outlines)
            {
                RoomRef room = outline.Room;
                if (line.Rooms.All(own => own.Id != room.Id)
                    && entered.All(known => known.Id != room.Id)
                    && outline.Contains(point))
                {
                    entered.Add(room);
                }
            }
        }

        return entered.Count == 0 ? (moved, []) : (moved with { EnteredRooms = [.. line.EnteredRooms, .. entered] }, entered);
    }

    private static IEnumerable<double> TailMiddles(DimLine line, DimLine moved)
    {
        if (moved.AlongMin < line.AlongMin)
        {
            yield return (moved.AlongMin + line.AlongMin) / 2;
        }

        if (moved.AlongMax > line.AlongMax)
        {
            yield return (line.AlongMax + moved.AlongMax) / 2;
        }
    }

    internal static bool Reaches(DimLine line)
        => line.IsPerimeter
            || line.Weight is BoundaryWeight.RoomHole
            or BoundaryWeight.Insulation
            or BoundaryWeight.Brickwork
            or BoundaryWeight.Auxiliary;

    internal readonly record struct Limits(double MinHalfWidth, double MaxReach, double WallMaxReach, double PastWall, double HalfSquare, double PerimeterHalfSquare)
    {
        public static Limits Current() => new(
            UnitManager.MmToFoot(DimensionThresholds.ReachMinWidthMm) / 2.0,
            UnitManager.MmToFoot(DimensionThresholds.ReachMaxMm),
            UnitManager.MmToFoot(DimensionThresholds.ReachToWallMaxMm),
            UnitManager.MmToFoot(DimensionThresholds.ReachPastWallMm),
            UnitManager.MmToFoot(DimensionThresholds.RoomSquareMm) * 0.5,
            UnitManager.MmToFoot(DimensionThresholds.PerimeterSquareMm) * 0.5);
    }

    internal static (DimLine Moved, List<long> Hosts) Resolve(
        DimLine line,
        ReachTargets targets,
        Limits limits)
    {
        (Reach min, Reach max) = ResolveEnds(
            line.Span,
            targets,
            limits.MinHalfWidth,
            limits.MaxReach,
            limits.WallMaxReach);
        DimLine moved = line with
        {
            AlongMin = line.AlongMin - Shift(min),
            AlongMax = line.AlongMax + Shift(max),
        };
        var hosts = new List<long>();
        if (min.Target == ReachTarget.CrossingGrid && min.HostId != 0)
        {
            hosts.Add(min.HostId);
        }

        if (max.Target == ReachTarget.CrossingGrid && max.HostId != 0 && !hosts.Contains(max.HostId))
        {
            hosts.Add(max.HostId);
        }

        AppendCrossingWallHosts(
            moved.Span, targets.Walls, UnitManager.MmToFoot(DimensionThresholds.WallAxisMinWidthMm) / 2.0, hosts);
        XYZ? minPoint = Probe(min, line.AlongMin, -1);
        XYZ? maxPoint = Probe(max, line.AlongMax, +1);
        if (minPoint is not null || maxPoint is not null)
        {
            AppendEndHosts(
                (minPoint ?? maxPoint)!,
                (maxPoint ?? minPoint)!,
                line.IsPerimeter ? limits.PerimeterHalfSquare : limits.HalfSquare,
                targets,
                limits.MinHalfWidth,
                hosts);
        }

        return (moved, hosts);

        double Shift(Reach reach)
            => reach.Distance + (reach.Target == ReachTarget.Wall ? limits.PastWall : 0);

        XYZ? Probe(Reach reach, double along, int sign)
            => reach.Target is ReachTarget.None or ReachTarget.CrossingGrid
                ? null
                : RoomLineCornerJoin.PointAt(line.Span, along + (sign * reach.Distance));
    }

    // Цели дотягивания: оси Grid и оси стен (они же — пересекаемые стены для Id).
    internal readonly record struct ReachTargets(IReadOnlyList<PlanWallAxes.Axis> Grids, IReadOnlyList<PlanWallAxes.Axis> Walls);

    internal enum ReachTarget
    {
        None = 0,
        Grid,
        Wall,
        CrossingGrid,
    }

    internal readonly record struct Reach(double Distance, ReachTarget Target, long HostId = 0);

    internal static (Reach Min, Reach Max) ResolveEnds(
        RoomLineCornerJoin.AxisSpan line,
        ReachTargets targets,
        double minWallHalfWidth,
        double maxReach,
        double wallMaxReach)
    {
        Reach min = WallOrGridReach(
            line, line.AlongMin, line.Direction.Negate(), targets.Walls, targets.Grids, minWallHalfWidth, maxReach, wallMaxReach);
        Reach max = WallOrGridReach(
            line, line.AlongMax, line.Direction, targets.Walls, targets.Grids, minWallHalfWidth, maxReach, wallMaxReach);
        return (min, max);
    }

    private static Reach WallOrGridReach(
        RoomLineCornerJoin.AxisSpan line,
        double along,
        XYZ rayDirection,
        IReadOnlyList<PlanWallAxes.Axis> walls,
        IReadOnlyList<PlanWallAxes.Axis> grids,
        double minHalfWidth,
        double maxReach,
        double wallMaxReach)
    {
        PlanWallAxes.AxisHit? wall = PlanWallAxes.NearestAlongRay(line, along, rayDirection, walls, minHalfWidth, padEnds: true, includeOrigin: true);
        if (wall is { } hitWall && hitWall.Distance <= wallMaxReach)
        {
            return new Reach(hitWall.Distance, ReachTarget.Wall, hitWall.HostId);
        }

        PlanWallAxes.AxisHit? grid = PlanWallAxes.NearestAlongRay(line, along, rayDirection, grids, minHalfWidth: null, padEnds: true, includeOrigin: true);
        PlanWallAxes.AxisHit? crossing = PlanWallAxes.NearestAlongRay(line, along, rayDirection.Negate(), grids, minHalfWidth: null, padEnds: true, includeOrigin: true);
        if (crossing is { } hitCrossing
            && hitCrossing.Distance <= line.Length
            && hitCrossing.Distance <= maxReach
            && (grid is null || hitCrossing.Distance < grid.Value.Distance))
        {
            return new Reach(0, ReachTarget.CrossingGrid, hitCrossing.HostId);
        }

        if (grid is { } hitGrid && hitGrid.Distance <= maxReach)
        {
            return new Reach(hitGrid.Distance, ReachTarget.Grid, hitGrid.HostId);
        }

        return new Reach(0, ReachTarget.None);
    }

    // Оба конца: сначала стены, потом оси Grid. Стена пишется раньше Grid.
    internal static void AppendEndHosts(
        XYZ minEnd,
        XYZ maxEnd,
        double halfSize,
        ReachTargets targets,
        double minWallHalfWidth,
        List<long> hosts)
    {
        foreach (PlanWallAxes.Axis wall in targets.Walls)
        {
            if (wall.HalfWidth >= minWallHalfWidth)
            {
                TryAdd(wall);
            }
        }

        foreach (PlanWallAxes.Axis grid in targets.Grids)
        {
            TryAdd(grid);
        }

        void TryAdd(PlanWallAxes.Axis axis)
        {
            if (axis.HostId != 0
                && !hosts.Contains(axis.HostId)
                && (OverlapsSquare(axis, minEnd, halfSize) || OverlapsSquare(axis, maxEnd, halfSize)))
            {
                hosts.Add(axis.HostId);
            }
        }
    }

    // Ось стены пересекает отрезок линии: перпендикулярна ей, не тоньше порога. Ровно порог берётся.
    // Торцы стены удлинены на полутолщину, как у луча дотягивания.
    internal static void AppendCrossingWallHosts(
        RoomLineCornerJoin.AxisSpan line,
        IReadOnlyList<PlanWallAxes.Axis> walls,
        double minWallHalfWidth,
        List<long> hosts)
    {
        XYZ origin = RoomLineCornerJoin.PointAt(line, line.AlongMin);
        double length = line.Length;

        foreach (PlanWallAxes.Axis wall in walls)
        {
            if (wall.HostId == 0 || wall.HalfWidth < minWallHalfWidth || hosts.Contains(wall.HostId))
            {
                continue;
            }

            if (!SegmentMergePredicate.ArePerpendicular(line.Direction, wall.Direction))
            {
                continue;
            }

            if (PlanarMath.RayHitDistance(
                    origin,
                    line.Direction,
                    wall.Start,
                    wall.Direction,
                    wall.Length,
                    PlanWallAxes.ParallelEpsilon,
                    wall.HalfWidth,
                    includeOrigin: true) is double distance
                && distance <= length)
            {
                hosts.Add(wall.HostId);
            }
        }
    }

    // Торцы удлинены на полутолщину: луч дотягивания ловит торец так же, и конец садится на эту ось.
    private static bool OverlapsSquare(PlanWallAxes.Axis axis, XYZ squareCenter, double halfSize)
    {
        if (axis.Length <= 1e-9)
        {
            return false;
        }

        XYZ dir = axis.Direction;
        XYZ perp = new(-dir.Y, dir.X, 0);
        double halfAlong = (axis.Length * 0.5) + axis.HalfWidth;
        XYZ center = axis.Start + (dir * (axis.Length * 0.5));
        return !Separated(dir) && !Separated(perp) && !Separated(XYZ.BasisX) && !Separated(XYZ.BasisY);

        bool Separated(XYZ probe)
        {
            double wallRadius = (Math.Abs(probe.DotProduct(dir)) * halfAlong) + (Math.Abs(probe.DotProduct(perp)) * axis.HalfWidth);
            double squareRadius = (Math.Abs(probe.X) + Math.Abs(probe.Y)) * halfSize;
            double distance = Math.Abs(((center.X - squareCenter.X) * probe.X) + ((center.Y - squareCenter.Y) * probe.Y));
            return distance > wallRadius + squareRadius;
        }
    }
}
